using System.Data;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PulseTrack.Application.Abstractions;
using PulseTrack.Domain.Entities;
using PulseTrack.Infrastructure.Persistence;

namespace PulseTrack.Infrastructure.Ingestion;

/// <summary>
/// High-throughput time-series batch writer.
/// Uses SQL Server Table-Valued Parameter (telemetry.usp_IngestProbeBatch) for single-roundtrip
/// concurrent batch inserts + hourly rollup updates, with transactional Dapper batching on SQLite.
/// </summary>
public sealed class SqlServerBatchSampleStore(PulseTrackDbContext dbContext) : IProbeSampleStore
{
    public async Task<int> BulkInsertAsync(IReadOnlyList<ProbeSample> samples, CancellationToken cancellationToken = default)
    {
        if (samples.Count == 0)
        {
            return 0;
        }

        var connection = dbContext.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(cancellationToken);
        }

        if (dbContext.Database.IsSqlServer() && connection is SqlConnection sqlConnection)
        {
            return await InsertViaSqlServerTvpAsync(sqlConnection, samples, cancellationToken);
        }

        return await InsertViaDapperTransactionAsync(connection, samples, cancellationToken);
    }

    private static async Task<int> InsertViaSqlServerTvpAsync(
        SqlConnection sqlConnection,
        IReadOnlyList<ProbeSample> samples,
        CancellationToken cancellationToken)
    {
        var table = BuildTvpDataTable(samples);
        try
        {
            await using var cmd = new SqlCommand("[telemetry].[usp_IngestProbeBatch]", sqlConnection)
            {
                CommandType = CommandType.StoredProcedure,
                CommandTimeout = 30
            };

            var param = cmd.Parameters.AddWithValue("@Samples", table);
            param.SqlDbType = SqlDbType.Structured;
            param.TypeName = "telemetry.ProbeSampleBatchType";

            var result = await cmd.ExecuteScalarAsync(cancellationToken);
            return result is int count ? count : samples.Count;
        }
        catch (SqlException ex) when (ex.Number == 2812 || ex.Number == 2715)
        {
            // Fallback to SqlBulkCopy if database was initialized purely via EF Core EnsureCreated without script 02
            using var bulk = new SqlBulkCopy(sqlConnection)
            {
                DestinationTableName = "telemetry.ProbeSamples",
                BatchSize = 1000,
                BulkCopyTimeout = 30
            };

            foreach (DataColumn col in table.Columns)
            {
                bulk.ColumnMappings.Add(col.ColumnName, col.ColumnName);
            }

            await bulk.WriteToServerAsync(table, cancellationToken);
            return samples.Count;
        }
    }

    private static async Task<int> InsertViaDapperTransactionAsync(
        IDbConnection connection,
        IReadOnlyList<ProbeSample> samples,
        CancellationToken cancellationToken)
    {
        const string sql = """
            INSERT INTO ProbeSamples (
                EndpointId, RecordedAtUtc, Protocol, IsSuccess, StatusCode,
                DnsLookupMs, TcpConnectMs, TtfbMs, TotalLatencyMs, ResponseBytes,
                ErrorCategory, ErrorMessage, WorkerNode
            ) VALUES (
                @EndpointId, @RecordedAtUtc, @Protocol, @IsSuccess, @StatusCode,
                @DnsLookupMs, @TcpConnectMs, @TtfbMs, @TotalLatencyMs, @ResponseBytes,
                @ErrorCategory, @ErrorMessage, @WorkerNode
            );
            """;

        using var tx = connection.BeginTransaction();
        var parameters = samples.Select(s => new
        {
            EndpointId = s.EndpointId.ToString().ToUpperInvariant(),
            s.RecordedAtUtc,
            Protocol = s.Protocol.ToString(),
            IsSuccess = s.IsSuccess ? 1 : 0,
            s.StatusCode,
            s.DnsLookupMs,
            s.TcpConnectMs,
            s.TtfbMs,
            s.TotalLatencyMs,
            s.ResponseBytes,
            ErrorCategory = s.ErrorCategory.ToString(),
            s.ErrorMessage,
            s.WorkerNode
        });

        var affected = await connection.ExecuteAsync(
            new CommandDefinition(sql, parameters, transaction: tx, cancellationToken: cancellationToken));

        tx.Commit();
        return affected;
    }

    private static DataTable BuildTvpDataTable(IReadOnlyList<ProbeSample> samples)
    {
        var table = new DataTable();
        table.Columns.Add("EndpointId", typeof(Guid));
        table.Columns.Add("RecordedAtUtc", typeof(DateTime));
        table.Columns.Add("Protocol", typeof(string));
        table.Columns.Add("IsSuccess", typeof(bool));
        table.Columns.Add("StatusCode", typeof(int));
        table.Columns.Add("DnsLookupMs", typeof(double));
        table.Columns.Add("TcpConnectMs", typeof(double));
        table.Columns.Add("TtfbMs", typeof(double));
        table.Columns.Add("TotalLatencyMs", typeof(double));
        table.Columns.Add("ResponseBytes", typeof(int));
        table.Columns.Add("ErrorCategory", typeof(string));
        table.Columns.Add("ErrorMessage", typeof(string));
        table.Columns.Add("WorkerNode", typeof(string));

        foreach (var s in samples)
        {
            table.Rows.Add(
                s.EndpointId,
                s.RecordedAtUtc,
                s.Protocol.ToString(),
                s.IsSuccess,
                s.StatusCode.HasValue ? s.StatusCode.Value : DBNull.Value,
                s.DnsLookupMs,
                s.TcpConnectMs,
                s.TtfbMs,
                s.TotalLatencyMs,
                s.ResponseBytes,
                s.ErrorCategory.ToString(),
                string.IsNullOrWhiteSpace(s.ErrorMessage) ? DBNull.Value : s.ErrorMessage,
                s.WorkerNode);
        }

        return table;
    }
}
