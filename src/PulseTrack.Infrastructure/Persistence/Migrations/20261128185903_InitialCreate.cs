using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PulseTrack.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "telemetry");

            migrationBuilder.CreateTable(
                name: "MonitoredEndpoints",
                schema: "telemetry",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    Protocol = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    Target = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    Port = table.Column<int>(type: "int", nullable: true),
                    ExpectedStatusCode = table.Column<int>(type: "int", nullable: true),
                    TimeoutMs = table.Column<int>(type: "int", nullable: false),
                    IntervalSeconds = table.Column<int>(type: "int", nullable: false),
                    DegradedThresholdMs = table.Column<int>(type: "int", nullable: false),
                    ConsecutiveFailureThreshold = table.Column<int>(type: "int", nullable: false),
                    EnvironmentTag = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    RegionTag = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    IsEnabled = table.Column<bool>(type: "bit", nullable: false),
                    CurrentHealthState = table.Column<string>(type: "nvarchar(24)", maxLength: 24, nullable: false),
                    ConsecutiveFailures = table.Column<int>(type: "int", nullable: false),
                    LastProbedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LastLatencyMs = table.Column<double>(type: "float", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MonitoredEndpoints", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Incidents",
                schema: "telemetry",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EndpointId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Severity = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Title = table.Column<string>(type: "nvarchar(240)", maxLength: 240, nullable: false),
                    RootCauseSummary = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    TriggeredByFailureCount = table.Column<int>(type: "int", nullable: false),
                    PeakLatencyMs = table.Column<double>(type: "float", nullable: true),
                    OpenedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    AcknowledgedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    AcknowledgedBy = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    ResolvedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Incidents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Incidents_MonitoredEndpoints_EndpointId",
                        column: x => x.EndpointId,
                        principalSchema: "telemetry",
                        principalTable: "MonitoredEndpoints",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ProbeSamples",
                schema: "telemetry",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    EndpointId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RecordedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Protocol = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    IsSuccess = table.Column<bool>(type: "bit", nullable: false),
                    StatusCode = table.Column<int>(type: "int", nullable: true),
                    DnsLookupMs = table.Column<double>(type: "float", nullable: false),
                    TcpConnectMs = table.Column<double>(type: "float", nullable: false),
                    TtfbMs = table.Column<double>(type: "float", nullable: false),
                    TotalLatencyMs = table.Column<double>(type: "float", nullable: false),
                    ResponseBytes = table.Column<int>(type: "int", nullable: false),
                    ErrorCategory = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    ErrorMessage = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    WorkerNode = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProbeSamples", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProbeSamples_MonitoredEndpoints_EndpointId",
                        column: x => x.EndpointId,
                        principalSchema: "telemetry",
                        principalTable: "MonitoredEndpoints",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Incidents_EndpointId_Status_OpenedAtUtc",
                schema: "telemetry",
                table: "Incidents",
                columns: new[] { "EndpointId", "Status", "OpenedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_MonitoredEndpoints_Code",
                schema: "telemetry",
                table: "MonitoredEndpoints",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProbeSamples_EndpointId_RecordedAtUtc",
                schema: "telemetry",
                table: "ProbeSamples",
                columns: new[] { "EndpointId", "RecordedAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Incidents",
                schema: "telemetry");

            migrationBuilder.DropTable(
                name: "ProbeSamples",
                schema: "telemetry");

            migrationBuilder.DropTable(
                name: "MonitoredEndpoints",
                schema: "telemetry");
        }
    }
}
