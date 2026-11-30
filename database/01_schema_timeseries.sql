/* ============================================================================
   PulseTrack Telemetry Engine
   Script 01: Idempotent Time-Series Schema, Constraints & High-Throughput Indexes
   Target Engine: Microsoft SQL Server 2022+ (T-SQL)
   ============================================================================ */

SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF DB_ID(N'PulseTrackDb') IS NULL
BEGIN
    CREATE DATABASE [PulseTrackDb];
END
GO

USE [PulseTrackDb];
GO

SET ANSI_NULLS ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET QUOTED_IDENTIFIER ON;
SET NUMERIC_ROUNDABORT OFF;
GO

IF NOT EXISTS (SELECT 1 FROM sys.schemas WHERE name = N'telemetry')
    EXEC(N'CREATE SCHEMA [telemetry]');
GO

/* ----------------------------------------------------------------------------
   1. Monitored Endpoints Registry (HTTP, HTTPS & Raw TCP Targets)
   ---------------------------------------------------------------------------- */
IF OBJECT_ID(N'telemetry.MonitoredEndpoints', N'U') IS NULL
BEGIN
    CREATE TABLE [telemetry].[MonitoredEndpoints] (
        [Id]                          UNIQUEIDENTIFIER NOT NULL CONSTRAINT [PK_MonitoredEndpoints] PRIMARY KEY,
        [Code]                        NVARCHAR(32)     NOT NULL,
        [Name]                        NVARCHAR(150)    NOT NULL,
        [Protocol]                    NVARCHAR(16)     NOT NULL,
        [Target]                      NVARCHAR(500)    NOT NULL,
        [Port]                        INT              NULL,
        [ExpectedStatusCode]          INT              NULL,
        [TimeoutMs]                   INT              NOT NULL CONSTRAINT [DF_Endpoints_Timeout] DEFAULT (5000),
        [IntervalSeconds]             INT              NOT NULL CONSTRAINT [DF_Endpoints_Interval] DEFAULT (15),
        [DegradedThresholdMs]         INT              NOT NULL CONSTRAINT [DF_Endpoints_DegradedMs] DEFAULT (400),
        [ConsecutiveFailureThreshold] INT              NOT NULL CONSTRAINT [DF_Endpoints_FailThreshold] DEFAULT (3),
        [EnvironmentTag]              NVARCHAR(40)     NOT NULL CONSTRAINT [DF_Endpoints_Env] DEFAULT (N'Production'),
        [RegionTag]                   NVARCHAR(40)     NOT NULL CONSTRAINT [DF_Endpoints_Region] DEFAULT (N'us-west-2'),
        [IsEnabled]                   BIT              NOT NULL CONSTRAINT [DF_Endpoints_Enabled] DEFAULT (1),
        [CurrentHealthState]          NVARCHAR(24)     NOT NULL CONSTRAINT [DF_Endpoints_Health] DEFAULT (N'Unknown'),
        [ConsecutiveFailures]         INT              NOT NULL CONSTRAINT [DF_Endpoints_ConsFail] DEFAULT (0),
        [LastProbedAtUtc]             DATETIME2(3)     NULL,
        [LastLatencyMs]               FLOAT            NULL,
        [CreatedAtUtc]                DATETIME2(3)     NOT NULL CONSTRAINT [DF_Endpoints_Created] DEFAULT (SYSUTCDATETIME()),
        [UpdatedAtUtc]                DATETIME2(3)     NULL,
        CONSTRAINT [UQ_MonitoredEndpoints_Code] UNIQUE ([Code]),
        CONSTRAINT [CK_Endpoints_Protocol] CHECK ([Protocol] IN (N'Http', N'Https', N'Tcp')),
        CONSTRAINT [CK_Endpoints_Health] CHECK ([CurrentHealthState] IN (N'Unknown', N'Healthy', N'Degraded', N'Down')),
        CONSTRAINT [CK_Endpoints_Intervals] CHECK ([TimeoutMs] BETWEEN 200 AND 60000 AND [IntervalSeconds] BETWEEN 5 AND 3600)
    );
END
GO

/* ----------------------------------------------------------------------------
   2. ProbeSamples — Time-Series Table Optimized for Concurrent Batch Inserts
      Clustered on (RecordedAtUtc, EndpointId, Id) for append-only writes & fast range scans.
   ---------------------------------------------------------------------------- */
IF OBJECT_ID(N'telemetry.ProbeSamples', N'U') IS NULL
BEGIN
    CREATE TABLE [telemetry].[ProbeSamples] (
        [Id]             BIGINT           IDENTITY(1,1) NOT NULL,
        [EndpointId]     UNIQUEIDENTIFIER NOT NULL,
        [RecordedAtUtc]  DATETIME2(3)     NOT NULL,
        [Protocol]       NVARCHAR(16)     NOT NULL,
        [IsSuccess]      BIT              NOT NULL,
        [StatusCode]     INT              NULL,
        [DnsLookupMs]    FLOAT            NOT NULL CONSTRAINT [DF_Samples_Dns] DEFAULT (0),
        [TcpConnectMs]   FLOAT            NOT NULL CONSTRAINT [DF_Samples_Tcp] DEFAULT (0),
        [TtfbMs]         FLOAT            NOT NULL CONSTRAINT [DF_Samples_Ttfb] DEFAULT (0),
        [TotalLatencyMs] FLOAT            NOT NULL,
        [ResponseBytes]  INT              NOT NULL CONSTRAINT [DF_Samples_Bytes] DEFAULT (0),
        [ErrorCategory]  NVARCHAR(40)     NOT NULL CONSTRAINT [DF_Samples_ErrCat] DEFAULT (N'None'),
        [ErrorMessage]   NVARCHAR(500)    NULL,
        [WorkerNode]     NVARCHAR(80)     NOT NULL CONSTRAINT [DF_Samples_Worker] DEFAULT (N'worker-01'),
        CONSTRAINT [PK_ProbeSamples] PRIMARY KEY NONCLUSTERED ([Id]),
        CONSTRAINT [FK_ProbeSamples_Endpoint] FOREIGN KEY ([EndpointId]) REFERENCES [telemetry].[MonitoredEndpoints]([Id]) ON DELETE CASCADE
    );

    CREATE CLUSTERED INDEX [CIX_ProbeSamples_TimeSeries]
        ON [telemetry].[ProbeSamples] ([RecordedAtUtc] ASC, [EndpointId] ASC, [Id] ASC)
        WITH (DATA_COMPRESSION = PAGE);
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ProbeSamples_Endpoint_Time' AND object_id = OBJECT_ID(N'telemetry.ProbeSamples'))
BEGIN
    CREATE NONCLUSTERED INDEX [IX_ProbeSamples_Endpoint_Time]
        ON [telemetry].[ProbeSamples] ([EndpointId], [RecordedAtUtc] DESC)
        INCLUDE ([IsSuccess], [TotalLatencyMs], [TcpConnectMs], [TtfbMs], [StatusCode], [ErrorCategory])
        WITH (DATA_COMPRESSION = PAGE);
END
GO

-- Non-clustered Columnstore Index for fast analytical P50/P95/P99 & SLA rollups
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'NCCI_ProbeSamples_Analytics' AND object_id = OBJECT_ID(N'telemetry.ProbeSamples'))
BEGIN
    CREATE NONCLUSTERED COLUMNSTORE INDEX [NCCI_ProbeSamples_Analytics]
        ON [telemetry].[ProbeSamples] ([EndpointId], [RecordedAtUtc], [IsSuccess], [TotalLatencyMs], [TcpConnectMs], [TtfbMs], [StatusCode]);
END
GO

/* ----------------------------------------------------------------------------
   3. Hourly Pre-Aggregated Rollups (Updated Atomically During Batch Ingestion)
   ---------------------------------------------------------------------------- */
IF OBJECT_ID(N'telemetry.EndpointHourlyRollups', N'U') IS NULL
BEGIN
    CREATE TABLE [telemetry].[EndpointHourlyRollups] (
        [BucketHourUtc]  DATETIME2(0)     NOT NULL,
        [EndpointId]     UNIQUEIDENTIFIER NOT NULL,
        [TotalSamples]   INT              NOT NULL CONSTRAINT [DF_Rollup_Total] DEFAULT (0),
        [SuccessCount]   INT              NOT NULL CONSTRAINT [DF_Rollup_Success] DEFAULT (0),
        [FailureCount]   INT              NOT NULL CONSTRAINT [DF_Rollup_Fail] DEFAULT (0),
        [SumLatencyMs]   FLOAT            NOT NULL CONSTRAINT [DF_Rollup_SumLat] DEFAULT (0),
        [MaxLatencyMs]   FLOAT            NOT NULL CONSTRAINT [DF_Rollup_MaxLat] DEFAULT (0),
        [MinLatencyMs]   FLOAT            NOT NULL CONSTRAINT [DF_Rollup_MinLat] DEFAULT (0),
        CONSTRAINT [PK_EndpointHourlyRollups] PRIMARY KEY CLUSTERED ([BucketHourUtc] DESC, [EndpointId]),
        CONSTRAINT [FK_HourlyRollups_Endpoint] FOREIGN KEY ([EndpointId]) REFERENCES [telemetry].[MonitoredEndpoints]([Id]) ON DELETE CASCADE
    );
END
GO

/* ----------------------------------------------------------------------------
   4. Incident Audit Log
   ---------------------------------------------------------------------------- */
IF OBJECT_ID(N'telemetry.Incidents', N'U') IS NULL
BEGIN
    CREATE TABLE [telemetry].[Incidents] (
        [Id]                      UNIQUEIDENTIFIER NOT NULL CONSTRAINT [PK_Incidents] PRIMARY KEY,
        [EndpointId]              UNIQUEIDENTIFIER NOT NULL,
        [Severity]                NVARCHAR(20)     NOT NULL,
        [Status]                  NVARCHAR(20)     NOT NULL,
        [Title]                   NVARCHAR(240)    NOT NULL,
        [RootCauseSummary]        NVARCHAR(1000)   NOT NULL,
        [TriggeredByFailureCount] INT              NOT NULL CONSTRAINT [DF_Incidents_FailCount] DEFAULT (1),
        [PeakLatencyMs]           FLOAT            NULL,
        [OpenedAtUtc]             DATETIME2(3)     NOT NULL CONSTRAINT [DF_Incidents_Opened] DEFAULT (SYSUTCDATETIME()),
        [AcknowledgedAtUtc]       DATETIME2(3)     NULL,
        [AcknowledgedBy]          NVARCHAR(120)    NULL,
        [ResolvedAtUtc]           DATETIME2(3)     NULL,
        CONSTRAINT [CK_Incidents_Severity] CHECK ([Severity] IN (N'Warning', N'Critical')),
        CONSTRAINT [CK_Incidents_Status] CHECK ([Status] IN (N'Open', N'Acknowledged', N'Resolved')),
        CONSTRAINT [FK_Incidents_Endpoint] FOREIGN KEY ([EndpointId]) REFERENCES [telemetry].[MonitoredEndpoints]([Id]) ON DELETE CASCADE
    );
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Incidents_Active' AND object_id = OBJECT_ID(N'telemetry.Incidents'))
BEGIN
    CREATE NONCLUSTERED INDEX [IX_Incidents_Active]
        ON [telemetry].[Incidents] ([EndpointId], [Status], [OpenedAtUtc] DESC)
        WHERE [Status] IN (N'Open', N'Acknowledged');
END
GO

/* ----------------------------------------------------------------------------
   5. Alert Channels (Slack, Discord & Generic HMAC-SHA256 Webhooks)
   ---------------------------------------------------------------------------- */
IF OBJECT_ID(N'telemetry.AlertChannels', N'U') IS NULL
BEGIN
    CREATE TABLE [telemetry].[AlertChannels] (
        [Id]                UNIQUEIDENTIFIER NOT NULL CONSTRAINT [PK_AlertChannels] PRIMARY KEY,
        [Name]              NVARCHAR(120)    NOT NULL,
        [ChannelType]       NVARCHAR(24)     NOT NULL,
        [TargetUrl]         NVARCHAR(500)    NOT NULL,
        [SigningSecret]     NVARCHAR(128)    NOT NULL,
        [MinSeverity]       NVARCHAR(20)     NOT NULL CONSTRAINT [DF_AlertChannels_MinSeverity] DEFAULT (N'Warning'),
        [CooldownMinutes]   INT              NOT NULL CONSTRAINT [DF_AlertChannels_Cooldown] DEFAULT (5),
        [IsEnabled]         BIT              NOT NULL CONSTRAINT [DF_AlertChannels_Enabled] DEFAULT (1),
        [LastNotifiedAtUtc] DATETIME2(3)     NULL,
        [CreatedAtUtc]      DATETIME2(3)     NOT NULL CONSTRAINT [DF_AlertChannels_Created] DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT [CK_AlertChannels_Type] CHECK ([ChannelType] IN (N'Slack', N'Discord', N'GenericWebhook')),
        CONSTRAINT [CK_AlertChannels_MinSeverity] CHECK ([MinSeverity] IN (N'Warning', N'Critical')),
        CONSTRAINT [CK_AlertChannels_Cooldown] CHECK ([CooldownMinutes] BETWEEN 0 AND 1440)
    );
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_AlertChannels_Enabled' AND object_id = OBJECT_ID(N'telemetry.AlertChannels'))
BEGIN
    CREATE NONCLUSTERED INDEX [IX_AlertChannels_Enabled]
        ON [telemetry].[AlertChannels] ([IsEnabled], [MinSeverity])
        WHERE [IsEnabled] = 1;
END
GO

/* ----------------------------------------------------------------------------
   6. Alert Dispatch Audit Logs (Webhook Payloads, HMAC Signatures & Latency)
   ---------------------------------------------------------------------------- */
IF OBJECT_ID(N'telemetry.AlertDispatchLogs', N'U') IS NULL
BEGIN
    CREATE TABLE [telemetry].[AlertDispatchLogs] (
        [Id]              BIGINT           IDENTITY(1,1) NOT NULL CONSTRAINT [PK_AlertDispatchLogs] PRIMARY KEY,
        [AlertChannelId]  UNIQUEIDENTIFIER NOT NULL,
        [IncidentId]      UNIQUEIDENTIFIER NULL,
        [EventType]       NVARCHAR(40)     NOT NULL,
        [PayloadJson]     NVARCHAR(MAX)    NOT NULL,
        [SignatureHeader] NVARCHAR(128)    NOT NULL,
        [HttpStatusCode]  INT              NULL,
        [Succeeded]       BIT              NOT NULL,
        [DurationMs]      FLOAT            NOT NULL CONSTRAINT [DF_AlertDispatchLogs_Duration] DEFAULT (0),
        [DispatchedAtUtc] DATETIME2(3)     NOT NULL CONSTRAINT [DF_AlertDispatchLogs_Dispatched] DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT [CK_AlertDispatchLogs_EventType] CHECK ([EventType] IN (N'incident.opened', N'incident.resolved', N'alert.test')),
        CONSTRAINT [FK_AlertDispatchLogs_Channel] FOREIGN KEY ([AlertChannelId]) REFERENCES [telemetry].[AlertChannels]([Id]) ON DELETE CASCADE,
        CONSTRAINT [FK_AlertDispatchLogs_Incident] FOREIGN KEY ([IncidentId]) REFERENCES [telemetry].[Incidents]([Id]) ON DELETE SET NULL
    );
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_AlertDispatchLogs_Channel_Dispatched' AND object_id = OBJECT_ID(N'telemetry.AlertDispatchLogs'))
BEGIN
    CREATE NONCLUSTERED INDEX [IX_AlertDispatchLogs_Channel_Dispatched]
        ON [telemetry].[AlertDispatchLogs] ([AlertChannelId], [DispatchedAtUtc] DESC)
        INCLUDE ([EventType], [HttpStatusCode], [Succeeded], [DurationMs]);
END
GO

/* ----------------------------------------------------------------------------
   7. SLO Policies (Availability & P95 Latency Objectives with Burn-Rate Guards)
   ---------------------------------------------------------------------------- */
IF OBJECT_ID(N'telemetry.SloPolicies', N'U') IS NULL
BEGIN
    CREATE TABLE [telemetry].[SloPolicies] (
        [Id]                    UNIQUEIDENTIFIER NOT NULL CONSTRAINT [PK_SloPolicies] PRIMARY KEY,
        [EndpointId]            UNIQUEIDENTIFIER NOT NULL,
        [Name]                  NVARCHAR(140)    NOT NULL,
        [TargetAvailabilityPct] FLOAT            NOT NULL CONSTRAINT [DF_SloPolicies_TargetAvail] DEFAULT (99.9),
        [TargetP95LatencyMs]    INT              NOT NULL CONSTRAINT [DF_SloPolicies_TargetP95] DEFAULT (300),
        [WindowDays]            INT              NOT NULL CONSTRAINT [DF_SloPolicies_WindowDays] DEFAULT (30),
        [FastBurnThreshold]     FLOAT            NOT NULL CONSTRAINT [DF_SloPolicies_FastBurn] DEFAULT (6.0),
        [SlowBurnThreshold]     FLOAT            NOT NULL CONSTRAINT [DF_SloPolicies_SlowBurn] DEFAULT (2.0),
        [IsEnabled]             BIT              NOT NULL CONSTRAINT [DF_SloPolicies_Enabled] DEFAULT (1),
        [CreatedAtUtc]          DATETIME2(3)     NOT NULL CONSTRAINT [DF_SloPolicies_Created] DEFAULT (SYSUTCDATETIME()),
        [UpdatedAtUtc]          DATETIME2(3)     NULL,
        CONSTRAINT [UQ_SloPolicies_EndpointId] UNIQUE ([EndpointId]),
        CONSTRAINT [CK_SloPolicies_Availability] CHECK ([TargetAvailabilityPct] > 90.0 AND [TargetAvailabilityPct] <= 99.999),
        CONSTRAINT [CK_SloPolicies_Latency] CHECK ([TargetP95LatencyMs] BETWEEN 10 AND 60000),
        CONSTRAINT [CK_SloPolicies_WindowDays] CHECK ([WindowDays] BETWEEN 1 AND 90),
        CONSTRAINT [CK_SloPolicies_BurnThresholds] CHECK ([SlowBurnThreshold] > 0 AND [FastBurnThreshold] > [SlowBurnThreshold]),
        CONSTRAINT [FK_SloPolicies_Endpoint] FOREIGN KEY ([EndpointId]) REFERENCES [telemetry].[MonitoredEndpoints]([Id]) ON DELETE CASCADE
    );
END
GO

/* ----------------------------------------------------------------------------
   8. Maintenance Windows (Global & Per-Endpoint Alert Suppression Schedules)
   ---------------------------------------------------------------------------- */
IF OBJECT_ID(N'telemetry.MaintenanceWindows', N'U') IS NULL
BEGIN
    CREATE TABLE [telemetry].[MaintenanceWindows] (
        [Id]           UNIQUEIDENTIFIER NOT NULL CONSTRAINT [PK_MaintenanceWindows] PRIMARY KEY,
        [EndpointId]   UNIQUEIDENTIFIER NULL,
        [Title]        NVARCHAR(160)    NOT NULL,
        [Reason]       NVARCHAR(500)    NOT NULL,
        [StartsAtUtc]  DATETIME2(3)     NOT NULL,
        [EndsAtUtc]    DATETIME2(3)     NOT NULL,
        [CreatedBy]    NVARCHAR(120)    NOT NULL,
        [IsCancelled]  BIT              NOT NULL CONSTRAINT [DF_MaintenanceWindows_Cancelled] DEFAULT (0),
        [CreatedAtUtc] DATETIME2(3)     NOT NULL CONSTRAINT [DF_MaintenanceWindows_Created] DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT [CK_MaintenanceWindows_Range] CHECK ([EndsAtUtc] > [StartsAtUtc]),
        CONSTRAINT [FK_MaintenanceWindows_Endpoint] FOREIGN KEY ([EndpointId]) REFERENCES [telemetry].[MonitoredEndpoints]([Id]) ON DELETE CASCADE
    );
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_MaintenanceWindows_Active' AND object_id = OBJECT_ID(N'telemetry.MaintenanceWindows'))
BEGIN
    CREATE NONCLUSTERED INDEX [IX_MaintenanceWindows_Active]
        ON [telemetry].[MaintenanceWindows] ([EndpointId], [StartsAtUtc], [EndsAtUtc])
        WHERE [IsCancelled] = 0;
END
GO

PRINT N'[PulseTrack] 01_schema_timeseries.sql applied successfully.';
GO
