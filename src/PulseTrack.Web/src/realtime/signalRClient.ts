import { HubConnection, HubConnectionBuilder, LogLevel } from "@microsoft/signalr";
import type { BatchFlushEventDto, IncidentDto, LiveProbeEventDto } from "../types/telemetry";

export type StreamConnectionStatus = "connecting" | "connected" | "reconnecting" | "disconnected";

export interface TelemetryStreamHandlers {
  onProbeSample: (sample: LiveProbeEventDto) => void;
  onIncidentUpdate: (incident: IncidentDto) => void;
  onBatchFlush: (stats: BatchFlushEventDto) => void;
  onStatusChange: (status: StreamConnectionStatus) => void;
}

const HUB_BASE = (import.meta.env.VITE_API_BASE_URL as string | undefined)?.replace(/\/$/, "") ?? "";

export function createTelemetryStream(handlers: TelemetryStreamHandlers): HubConnection {
  const connection = new HubConnectionBuilder()
    .withUrl(`${HUB_BASE}/hubs/telemetry`)
    .withAutomaticReconnect([0, 1500, 3000, 5000, 10000])
    .configureLogging(LogLevel.Warning)
    .build();

  connection.on("ReceiveProbeSample", handlers.onProbeSample);
  connection.on("ReceiveIncidentUpdate", handlers.onIncidentUpdate);
  connection.on("ReceiveBatchFlushStats", handlers.onBatchFlush);

  connection.onreconnecting(() => handlers.onStatusChange("reconnecting"));
  connection.onreconnected(() => handlers.onStatusChange("connected"));
  connection.onclose(() => handlers.onStatusChange("disconnected"));

  return connection;
}
