/* ============================================================================
   PulseTrack Telemetry Engine
   Script 02: Table-Valued Parameter (TVP), Concurrent Batch Ingestion & Percentile SPs
   Target Engine: Microsoft SQL Server 2022+ (T-SQL)
   ============================================================================ */

USE [PulseTrackDb];
GO

SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

/* ----------------------------------------------------------------------------
   1. Table-Valued Parameter Type for High-Throughput Batch Ingestion
   ---------------------------------------------------------------------------- */
IF TYPE_ID(N'telemetry.ProbeSampleBatchType') IS NULL
BEGIN
    CREATE TYPE [telemetry].[ProbeSampleBatchType] AS TABLE (
        [EndpointId]     UNIQUEIDENTIFIER NOT NULL,
        [RecordedAtUtc]  DATETIME2(3)     NOT NULL,
        [Protocol]       NVARCHAR(16)     NOT NULL,
        [IsSuccess]      BIT              NOT NULL,
        [StatusCode]     INT              NULL,
        [DnsLookupMs]    FLOAT            NOT NULL,
        [TcpConnectMs]   FLOAT            NOT NULL,
        [TtfbMs]         FLOAT            NOT NULL,
        [TotalLatencyMs] FLOAT            NOT NULL,
        [ResponseBytes]  INT              NOT NULL,
        [ErrorCategory]  NVARCHAR(40)     NOT NULL,
        [ErrorMessage]   NVARCHAR(500)    NULL,
        [WorkerNode]     NVARCHAR(80)     NOT NULL
    );
END
GO

/* ----------------------------------------------------------------------------
   2. telemetry.usp_IngestProbeBatch
      Inserts an entire batch of concurrent probe samples in a single round-trip
      and atomically maintains telemetry.EndpointHourlyRollups.
   ---------------------------------------------------------------------------- */
CREATE OR ALTER PROCEDURE [telemetry].[usp_IngestProbeBatch]
    @Samples [telemetry].[ProbeSampleBatchType] READONLY
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @InsertedCount INT = 0;

    BEGIN TRY
        BEGIN TRANSACTION;

        INSERT INTO [telemetry].[ProbeSamples] (
            [EndpointId], [RecordedAtUtc], [Protocol], [IsSuccess], [StatusCode],
            [DnsLookupMs], [TcpConnectMs], [TtfbMs], [TotalLatencyMs], [ResponseBytes],
            [ErrorCategory], [ErrorMessage], [WorkerNode]
        )
        SELECT
            s.[EndpointId], s.[RecordedAtUtc], s.[Protocol], s.[IsSuccess], s.[StatusCode],
            s.[DnsLookupMs], s.[TcpConnectMs], s.[TtfbMs], s.[TotalLatencyMs], s.[ResponseBytes],
            s.[ErrorCategory], s.[ErrorMessage], s.[WorkerNode]
        FROM @Samples AS s
        INNER JOIN [telemetry].[MonitoredEndpoints] AS e ON e.[Id] = s.[EndpointId];

        SET @InsertedCount = @@ROWCOUNT;

        ;WITH AggregatedBatch AS (
            SELECT
                DATEADD(HOUR, DATEDIFF(HOUR, 0, s.[RecordedAtUtc]), 0) AS [BucketHourUtc],
                s.[EndpointId],
                COUNT(*) AS [TotalSamples],
                SUM(CASE WHEN s.[IsSuccess] = 1 THEN 1 ELSE 0 END) AS [SuccessCount],
                SUM(CASE WHEN s.[IsSuccess] = 0 THEN 1 ELSE 0 END) AS [FailureCount],
                SUM(s.[TotalLatencyMs]) AS [SumLatencyMs],
                MAX(s.[TotalLatencyMs]) AS [MaxLatencyMs],
                MIN(s.[TotalLatencyMs]) AS [MinLatencyMs]
            FROM @Samples AS s
            INNER JOIN [telemetry].[MonitoredEndpoints] AS e ON e.[Id] = s.[EndpointId]
            GROUP BY
                DATEADD(HOUR, DATEDIFF(HOUR, 0, s.[RecordedAtUtc]), 0),
                s.[EndpointId]
        )
        MERGE [telemetry].[EndpointHourlyRollups] WITH (HOLDLOCK) AS target
        USING AggregatedBatch AS src
           ON target.[BucketHourUtc] = src.[BucketHourUtc]
          AND target.[EndpointId]    = src.[EndpointId]
        WHEN MATCHED THEN
            UPDATE SET
                target.[TotalSamples] = target.[TotalSamples] + src.[TotalSamples],
                target.[SuccessCount] = target.[SuccessCount] + src.[SuccessCount],
                target.[FailureCount] = target.[FailureCount] + src.[FailureCount],
                target.[SumLatencyMs] = target.[SumLatencyMs] + src.[SumLatencyMs],
                target.[MaxLatencyMs] = CASE WHEN src.[MaxLatencyMs] > target.[MaxLatencyMs] THEN src.[MaxLatencyMs] ELSE target.[MaxLatencyMs] END,
                target.[MinLatencyMs] = CASE WHEN src.[MinLatencyMs] < target.[MinLatencyMs] THEN src.[MinLatencyMs] ELSE target.[MinLatencyMs] END
        WHEN NOT MATCHED THEN
            INSERT ([BucketHourUtc], [EndpointId], [TotalSamples], [SuccessCount], [FailureCount], [SumLatencyMs], [MaxLatencyMs], [MinLatencyMs])
            VALUES (src.[BucketHourUtc], src.[EndpointId], src.[TotalSamples], src.[SuccessCount], src.[FailureCount], src.[SumLatencyMs], src.[MaxLatencyMs], src.[MinLatencyMs]);

        COMMIT TRANSACTION;

        SELECT @InsertedCount AS [InsertedSamples];
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0
            ROLLBACK TRANSACTION;
        THROW;
    END CATCH
END
GO

/* ----------------------------------------------------------------------------
   3. telemetry.usp_GetEndpointPercentiles
      Computes exact P50, P95, P99 latencies, TCP connect average, and SLA %
      over a sliding window using SQL Server PERCENTILE_CONT window functions.
   ---------------------------------------------------------------------------- */
CREATE OR ALTER PROCEDURE [telemetry].[usp_GetEndpointPercentiles]
    @WindowMinutes INT = 60,
    @EndpointId    UNIQUEIDENTIFIER = NULL
AS
BEGIN
    SET NOCOUNT ON;

    DECLARE @CutoffUtc DATETIME2(3) = DATEADD(MINUTE, -ABS(@WindowMinutes), SYSUTCDATETIME());

    ;WITH Windowed AS (
        SELECT
            s.[EndpointId],
            s.[IsSuccess],
            s.[TotalLatencyMs],
            s.[TcpConnectMs],
            PERCENTILE_CONT(0.50) WITHIN GROUP (ORDER BY s.[TotalLatencyMs]) OVER (PARTITION BY s.[EndpointId]) AS [P50Ms],
            PERCENTILE_CONT(0.95) WITHIN GROUP (ORDER BY s.[TotalLatencyMs]) OVER (PARTITION BY s.[EndpointId]) AS [P95Ms],
            PERCENTILE_CONT(0.99) WITHIN GROUP (ORDER BY s.[TotalLatencyMs]) OVER (PARTITION BY s.[EndpointId]) AS [P99Ms]
        FROM [telemetry].[ProbeSamples] AS s
        WHERE s.[RecordedAtUtc] >= @CutoffUtc
          AND (@EndpointId IS NULL OR s.[EndpointId] = @EndpointId)
    )
    SELECT
        e.[Id]                 AS [EndpointId],
        e.[Code],
        e.[Name],
        e.[Protocol],
        e.[EnvironmentTag],
        e.[CurrentHealthState],
        COUNT(w.[EndpointId])  AS [TotalSamples],
        SUM(CASE WHEN w.[IsSuccess] = 1 THEN 1 ELSE 0 END) AS [SuccessCount],
        CASE WHEN COUNT(w.[EndpointId]) = 0 THEN 100.0
             ELSE ROUND(CAST(SUM(CASE WHEN w.[IsSuccess] = 1 THEN 1 ELSE 0 END) AS FLOAT) * 100.0 / COUNT(w.[EndpointId]), 2)
        END AS [AvailabilityPct],
        ISNULL(ROUND(AVG(w.[TotalLatencyMs]), 2), 0) AS [AvgLatencyMs],
        ISNULL(ROUND(AVG(w.[TcpConnectMs]), 2), 0)   AS [AvgTcpConnectMs],
        ISNULL(ROUND(MAX(w.[P50Ms]), 2), 0)          AS [P50LatencyMs],
        ISNULL(ROUND(MAX(w.[P95Ms]), 2), 0)          AS [P95LatencyMs],
        ISNULL(ROUND(MAX(w.[P99Ms]), 2), 0)          AS [P99LatencyMs],
        ISNULL(ROUND(MAX(w.[TotalLatencyMs]), 2), 0) AS [MaxLatencyMs]
    FROM [telemetry].[MonitoredEndpoints] AS e
    LEFT JOIN Windowed AS w ON w.[EndpointId] = e.[Id]
    WHERE (@EndpointId IS NULL OR e.[Id] = @EndpointId)
    GROUP BY
        e.[Id], e.[Code], e.[Name], e.[Protocol], e.[EnvironmentTag], e.[CurrentHealthState]
    ORDER BY e.[Code];
END
GO

PRINT N'[PulseTrack] 02_stored_procedures_and_tvp.sql applied successfully.';
GO
