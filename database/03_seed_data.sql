/* ============================================================================
   PulseTrack Telemetry Engine
   Script 03: Idempotent Seed Data (Endpoints, Historical Time-Series & Incidents)
   Target Engine: Microsoft SQL Server 2022+ (T-SQL)
   ============================================================================ */

USE [PulseTrackDb];
GO

SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET QUOTED_IDENTIFIER ON;
SET NUMERIC_ROUNDABORT OFF;
GO

DECLARE @EpCoreApi UNIQUEIDENTIFIER = 'A1000000-0000-0000-0000-000000000001';
DECLARE @EpPayApi  UNIQUEIDENTIFIER = 'A1000000-0000-0000-0000-000000000002';
DECLARE @EpSqlTcp  UNIQUEIDENTIFIER = 'A1000000-0000-0000-0000-000000000003';
DECLARE @EpAuthApi UNIQUEIDENTIFIER = 'A1000000-0000-0000-0000-000000000004';
DECLARE @EpEdgeTcp UNIQUEIDENTIFIER = 'A1000000-0000-0000-0000-000000000005';

BEGIN TRANSACTION;

MERGE [telemetry].[MonitoredEndpoints] AS target
USING (VALUES
    (@EpCoreApi, N'API-CORE-01', N'Core Gateway Health API',     N'Http',  N'http://localhost:5150/api/v1/diagnostics/ping?service=core-gateway',  NULL, 200, 3000, 15, 250, 3, N'Production', N'us-west-2', 1, N'Healthy',  0, 34.2),
    (@EpPayApi,  N'API-PAY-02',  N'Payments Settlement Engine',  N'Http',  N'http://localhost:5150/api/v1/diagnostics/ping?service=payments&jitterMs=90', NULL, 200, 4000, 15, 320, 3, N'Production', N'us-east-1', 1, N'Healthy',  0, 118.6),
    (@EpAuthApi, N'API-AUTH-03', N'Identity OAuth2 Token Edge',  N'Http',  N'http://localhost:5150/api/v1/diagnostics/ping?service=identity-edge', NULL, 200, 3000, 20, 200, 2, N'Production', N'eu-west-1', 1, N'Healthy',  0, 42.1),
    (@EpSqlTcp,  N'TCP-SQL-01',  N'Primary SQL Server Socket',   N'Tcp',   N'127.0.0.1',                                                           1433, NULL, 2500, 20, 120, 2, N'Production', N'us-west-2', 1, N'Healthy',  0, 4.8),
    (@EpEdgeTcp, N'TCP-GW-02',   N'Internal Ingress TCP Socket', N'Tcp',   N'127.0.0.1',                                                           5150, NULL, 2500, 20, 100, 3, N'Staging',    N'us-west-2', 1, N'Healthy',  0, 2.1)
) AS src ([Id], [Code], [Name], [Protocol], [Target], [Port], [ExpectedStatusCode], [TimeoutMs], [IntervalSeconds], [DegradedThresholdMs], [ConsecutiveFailureThreshold], [EnvironmentTag], [RegionTag], [IsEnabled], [CurrentHealthState], [ConsecutiveFailures], [LastLatencyMs])
ON target.[Id] = src.[Id]
WHEN NOT MATCHED THEN
    INSERT ([Id], [Code], [Name], [Protocol], [Target], [Port], [ExpectedStatusCode], [TimeoutMs], [IntervalSeconds], [DegradedThresholdMs], [ConsecutiveFailureThreshold], [EnvironmentTag], [RegionTag], [IsEnabled], [CurrentHealthState], [ConsecutiveFailures], [LastProbedAtUtc], [LastLatencyMs])
    VALUES (src.[Id], src.[Code], src.[Name], src.[Protocol], src.[Target], src.[Port], src.[ExpectedStatusCode], src.[TimeoutMs], src.[IntervalSeconds], src.[DegradedThresholdMs], src.[ConsecutiveFailureThreshold], src.[EnvironmentTag], src.[RegionTag], src.[IsEnabled], src.[CurrentHealthState], src.[ConsecutiveFailures], SYSUTCDATETIME(), src.[LastLatencyMs]);

COMMIT TRANSACTION;

-- Seed 45 historical time-series samples via the TVP Batch Ingestion Stored Procedure (only if empty)
IF NOT EXISTS (SELECT 1 FROM [telemetry].[ProbeSamples])
BEGIN
    DECLARE @Batch [telemetry].[ProbeSampleBatchType];
    DECLARE @i INT = 0;
    DECLARE @NowUtc DATETIME2(3) = SYSUTCDATETIME();

    WHILE @i < 15
    BEGIN
        DECLARE @ts DATETIME2(3) = DATEADD(MINUTE, -(@i * 4), @NowUtc);
        INSERT INTO @Batch VALUES
            (@EpCoreApi, @ts, N'Http', 1, 200, 1.2, 4.5, 22.0 + (@i % 7) * 3.1, 28.0 + (@i % 7) * 4.2, 248, N'None', NULL, N'seed-worker-01'),
            (@EpPayApi,  @ts, N'Http', CASE WHEN @i = 6 THEN 0 ELSE 1 END, CASE WHEN @i = 6 THEN 503 ELSE 200 END, 2.1, 8.4, 85.0 + (@i % 5) * 18.0, 102.0 + (@i % 5) * 24.5, 312, CASE WHEN @i = 6 THEN N'HttpStatusMismatch' ELSE N'None' END, CASE WHEN @i = 6 THEN N'Upstream 503 transient burst' ELSE NULL END, N'seed-worker-01'),
            (@EpSqlTcp,  @ts, N'Tcp',  1, NULL, 0.4, 3.2 + (@i % 4) * 0.9, 0.0, 3.6 + (@i % 4) * 0.9, 0, N'None', NULL, N'seed-worker-02');
        SET @i += 1;
    END

    EXEC [telemetry].[usp_IngestProbeBatch] @Samples = @Batch;
END
GO

-- Seed one resolved historical incident for audit visibility
DECLARE @Inc1 UNIQUEIDENTIFIER = 'B2000000-0000-0000-0000-000000000001';
IF NOT EXISTS (SELECT 1 FROM [telemetry].[Incidents] WHERE [Id] = @Inc1)
BEGIN
    INSERT INTO [telemetry].[Incidents] (
        [Id], [EndpointId], [Severity], [Status], [Title], [RootCauseSummary],
        [TriggeredByFailureCount], [PeakLatencyMs], [OpenedAtUtc], [AcknowledgedAtUtc], [AcknowledgedBy], [ResolvedAtUtc]
    )
    VALUES (
        @Inc1,
        'A1000000-0000-0000-0000-000000000002',
        N'Warning',
        N'Resolved',
        N'Transient 503 Latency Spike on Payments Settlement Engine',
        N'Short upstream saturation burst exceeded 320 ms SLA threshold; automatically recovered on subsequent healthy probes.',
        2,
        482.5,
        DATEADD(MINUTE, -42, SYSUTCDATETIME()),
        DATEADD(MINUTE, -39, SYSUTCDATETIME()),
        N'On-Call SRE',
        DATEADD(MINUTE, -34, SYSUTCDATETIME())
    );
END
GO

-- Seed default simulator alert channels (Slack + GenericWebhook) idempotently
DECLARE @ChSlack UNIQUEIDENTIFIER = 'C3000000-0000-0000-0000-000000000001';
DECLARE @ChHook  UNIQUEIDENTIFIER = 'C3000000-0000-0000-0000-000000000002';

MERGE [telemetry].[AlertChannels] AS target
USING (VALUES
    (@ChSlack, N'SRE Slack Simulator (#incidents)',      N'Slack',          N'http://localhost:5150/api/v1/alerts/simulator/slack',   N'pt_sim_slack_secret_2026',   N'Warning',  5, 1),
    (@ChHook,  N'Pager / Ops Webhook Simulator',         N'GenericWebhook', N'http://localhost:5150/api/v1/alerts/simulator/webhook', N'pt_sim_webhook_secret_2026', N'Critical', 5, 1)
) AS src ([Id], [Name], [ChannelType], [TargetUrl], [SigningSecret], [MinSeverity], [CooldownMinutes], [IsEnabled])
ON target.[Id] = src.[Id]
WHEN NOT MATCHED THEN
    INSERT ([Id], [Name], [ChannelType], [TargetUrl], [SigningSecret], [MinSeverity], [CooldownMinutes], [IsEnabled], [CreatedAtUtc])
    VALUES (src.[Id], src.[Name], src.[ChannelType], src.[TargetUrl], src.[SigningSecret], src.[MinSeverity], src.[CooldownMinutes], src.[IsEnabled], SYSUTCDATETIME());
GO

-- Seed realistic SLO Policies for default endpoints idempotently
DECLARE @SloCore UNIQUEIDENTIFIER = 'E4000000-0000-0000-0000-000000000001';
DECLARE @SloPay  UNIQUEIDENTIFIER = 'E4000000-0000-0000-0000-000000000002';
DECLARE @SloSql  UNIQUEIDENTIFIER = 'E4000000-0000-0000-0000-000000000003';
DECLARE @SloAuth UNIQUEIDENTIFIER = 'E4000000-0000-0000-0000-000000000004';
DECLARE @SloGw   UNIQUEIDENTIFIER = 'E4000000-0000-0000-0000-000000000005';

MERGE [telemetry].[SloPolicies] AS target
USING (VALUES
    (@SloCore, 'A1000000-0000-0000-0000-000000000001', N'Core Gateway 30d Tier-1 SLO',        99.9,  250, 30, 6.0, 2.0, 1),
    (@SloPay,  'A1000000-0000-0000-0000-000000000002', N'Payments Settlement 30d Tier-0 SLO', 99.95, 320, 30, 6.0, 2.0, 1),
    (@SloSql,  'A1000000-0000-0000-0000-000000000003', N'Primary SQL Socket 30d Tier-0 SLO',  99.99, 100, 30, 6.0, 2.0, 1),
    (@SloAuth, 'A1000000-0000-0000-0000-000000000004', N'Identity Edge 7d Fast-Feedback SLO', 99.9,  200,  7, 6.0, 2.0, 1),
    (@SloGw,   'A1000000-0000-0000-0000-000000000005', N'Staging Ingress 7d Baseline SLO',    99.5,  120,  7, 6.0, 2.0, 1)
) AS src ([Id], [EndpointId], [Name], [TargetAvailabilityPct], [TargetP95LatencyMs], [WindowDays], [FastBurnThreshold], [SlowBurnThreshold], [IsEnabled])
ON target.[EndpointId] = src.[EndpointId]
WHEN NOT MATCHED THEN
    INSERT ([Id], [EndpointId], [Name], [TargetAvailabilityPct], [TargetP95LatencyMs], [WindowDays], [FastBurnThreshold], [SlowBurnThreshold], [IsEnabled], [CreatedAtUtc])
    VALUES (src.[Id], src.[EndpointId], src.[Name], src.[TargetAvailabilityPct], src.[TargetP95LatencyMs], src.[WindowDays], src.[FastBurnThreshold], src.[SlowBurnThreshold], src.[IsEnabled], SYSUTCDATETIME());
GO

PRINT N'[PulseTrack] 03_seed_data.sql applied successfully.';
GO
