using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PulseTrack.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAlertChannelsAndDispatchLogs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AlertChannels",
                schema: "telemetry",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    ChannelType = table.Column<string>(type: "nvarchar(24)", maxLength: 24, nullable: false),
                    TargetUrl = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    SigningSecret = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    MinSeverity = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    CooldownMinutes = table.Column<int>(type: "int", nullable: false),
                    IsEnabled = table.Column<bool>(type: "bit", nullable: false),
                    LastNotifiedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AlertChannels", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AlertDispatchLogs",
                schema: "telemetry",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AlertChannelId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    IncidentId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    EventType = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    PayloadJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    SignatureHeader = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    HttpStatusCode = table.Column<int>(type: "int", nullable: true),
                    Succeeded = table.Column<bool>(type: "bit", nullable: false),
                    DurationMs = table.Column<double>(type: "float", nullable: false),
                    DispatchedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AlertDispatchLogs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AlertDispatchLogs_AlertChannels_AlertChannelId",
                        column: x => x.AlertChannelId,
                        principalSchema: "telemetry",
                        principalTable: "AlertChannels",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_AlertDispatchLogs_Incidents_IncidentId",
                        column: x => x.IncidentId,
                        principalSchema: "telemetry",
                        principalTable: "Incidents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AlertChannels_IsEnabled_MinSeverity",
                schema: "telemetry",
                table: "AlertChannels",
                columns: new[] { "IsEnabled", "MinSeverity" });

            migrationBuilder.CreateIndex(
                name: "IX_AlertDispatchLogs_AlertChannelId_DispatchedAtUtc",
                schema: "telemetry",
                table: "AlertDispatchLogs",
                columns: new[] { "AlertChannelId", "DispatchedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_AlertDispatchLogs_IncidentId",
                schema: "telemetry",
                table: "AlertDispatchLogs",
                column: "IncidentId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AlertDispatchLogs",
                schema: "telemetry");

            migrationBuilder.DropTable(
                name: "AlertChannels",
                schema: "telemetry");
        }
    }
}
