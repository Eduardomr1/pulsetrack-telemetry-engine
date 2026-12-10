import type { LiveProbeEventDto, TimeSeriesPointDto } from "../types/telemetry";

export function formatLatency(ms: number | null | undefined): string {
  if (ms === null || ms === undefined || Number.isNaN(ms)) {
    return "—";
  }
  return ms >= 1000 ? `${(ms / 1000).toFixed(2)} s` : `${ms.toFixed(1)} ms`;
}

export function classifyApdex(score: number): "Excellent" | "Good" | "Fair" | "Poor" {
  if (score >= 0.94) return "Excellent";
  if (score >= 0.85) return "Good";
  if (score >= 0.7) return "Fair";
  return "Poor";
}

export function buildPolylinePoints(
  points: TimeSeriesPointDto[],
  selector: (pt: TimeSeriesPointDto) => number,
  width: number,
  height: number,
  maxValue: number
): string {
  if (points.length === 0) return "";
  const safeMax = Math.max(1, maxValue);
  const padX = 16;
  const padY = 14;
  const usableW = Math.max(1, width - padX * 2);
  const usableH = Math.max(1, height - padY * 2);

  return points
    .map((pt, idx) => {
      const ratioX = points.length === 1 ? 0.5 : idx / (points.length - 1);
      const x = padX + ratioX * usableW;
      const val = Math.max(0, selector(pt));
      const y = padY + usableH - Math.min(1, val / safeMax) * usableH;
      return `${x.toFixed(1)},${y.toFixed(1)}`;
    })
    .join(" ");
}

export function buildAreaPolygonPoints(polylinePoints: string, height: number): string {
  const trimmed = polylinePoints.trim();
  if (!trimmed) return "";
  const coords = trimmed.split(/\s+/);
  if (coords.length < 2) return "";
  const firstX = coords[0].split(",")[0];
  const lastX = coords[coords.length - 1].split(",")[0];
  const baselineY = (height - 14).toFixed(1);
  return `${firstX},${baselineY} ${trimmed} ${lastX},${baselineY}`;
}

export function filterLiveSamples(
  samples: LiveProbeEventDto[],
  protocolFilter: string,
  onlyFailures: boolean,
  search: string
): LiveProbeEventDto[] {
  const term = search.trim().toLowerCase();
  return samples.filter((s) => {
    if (protocolFilter && s.protocol.toLowerCase() !== protocolFilter.toLowerCase()) {
      return false;
    }
    if (onlyFailures && s.isSuccess) {
      return false;
    }
    if (term) {
      const hay = `${s.endpointCode} ${s.endpointName} ${s.workerNode} ${s.errorCategory} ${s.errorMessage ?? ""}`.toLowerCase();
      if (!hay.includes(term)) {
        return false;
      }
    }
    return true;
  });
}
