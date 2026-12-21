/**
 * Analytics & Insights view model, built from GET /api/real-time-location/analytics (ZoneVisit, TagLocationState, IoTAlert and the
 * gateway data gaps). Figures the data cannot supply are null and shown as '—' / "not available".
 */
import { AnalyticsInsightsDto, InsightsLowBattery } from './analytics-api';

export type Health = 'Online' | 'Idle' | 'Offline';
export type Conn = 'Online' | 'Warning' | 'Offline';

export interface Filters { site: string; from: string; to: string; assetType: string; tech: string }

export const HEALTHS: Health[] = ['Online', 'Idle', 'Offline'];
/** Battery % below which tags are flagged for replacement (same threshold as the server). */
export const LOW_BATTERY = 20;

export function isoOf(d: Date): string {
  const p = (n: number) => String(n).padStart(2, '0');
  return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())}`;
}

export const TODAY = isoOf(new Date());

export interface Kpis {
  uptime: number | null;
  uptimeDelta: number | null;
  coverage: number | null;
  coverageDelta: number | null;
  events: number | null;
  eventsDelta: number | null;
  resolution: number | null;
  resolutionDelta: number | null;
}

export interface Analytics {
  days: string[];
  /** Plotted, active gateways / repeaters in the selection (devices not in use are not counted). */
  deviceCount: number;
  notInUse: number;
  kpi: Kpis;
  /** Per-day connectivity of the last `uptimeDays` days (days[] of its own: the data-gap scan is limited to 7 days). */
  connectivity: { days: string[]; online: number[]; warning: number[]; offline: number[]; now: Record<Conn, number> };
  heat: number[][];
  health: Record<Health, number>;
  alerts: { category: string; count: number }[];
  sites: { name: string; uptime: number | null; devices: number; alerts: number }[];
  offlineRise: { site: string; pct: number; device: string } | null;
  lowBattery: InsightsLowBattery[];
  data: AnalyticsInsightsDto | null;
}

export function emptyAnalytics(): Analytics {
  return {
    days: [], deviceCount: 0, notInUse: 0,
    kpi: { uptime: null, uptimeDelta: null, coverage: null, coverageDelta: null, events: null, eventsDelta: null, resolution: null, resolutionDelta: null },
    connectivity: { days: [], online: [], warning: [], offline: [], now: { Online: 0, Warning: 0, Offline: 0 } },
    heat: Array.from({ length: 12 }, () => [0, 0, 0, 0, 0, 0, 0]),
    health: { Online: 0, Idle: 0, Offline: 0 },
    alerts: [], sites: [], offlineRise: null, lowBattery: [], data: null,
  };
}

export function fromServer(d: AnalyticsInsightsDto | null): Analytics {
  if (!d) return emptyAnalytics();
  const k = d.kpis;
  return {
    days: d.dayKeys,
    deviceCount: d.devices.online + d.devices.idle + d.devices.offline,
    notInUse: d.devices.notInUse,
    kpi: {
      uptime: k.avgUptimePercent, uptimeDelta: null, coverage: k.coveragePercent, coverageDelta: k.coverageDelta,
      events: k.events, eventsDelta: k.eventsDeltaPercent, resolution: k.resolutionPercent, resolutionDelta: k.resolutionDelta,
    },
    connectivity: {
      days: d.connectivity.map((c) => c.date), online: d.connectivity.map((c) => c.online), warning: d.connectivity.map((c) => c.warning), offline: d.connectivity.map((c) => c.offline),
      now: { Online: d.devices.online, Warning: d.devices.idle, Offline: d.devices.offline },
    },
    heat: d.heat,
    health: { Online: d.devices.online, Idle: d.devices.idle, Offline: d.devices.offline },
    alerts: d.alertCategories.slice(0, 4),
    sites: d.sites.map((s) => ({ name: s.name, uptime: s.uptimePercent, devices: s.devices, alerts: s.alerts })),
    offlineRise: d.offlineRise ? { site: d.offlineRise.site, pct: d.offlineRise.percent, device: d.offlineRise.device } : null,
    lowBattery: d.lowBattery,
    data: d,
  };
}
