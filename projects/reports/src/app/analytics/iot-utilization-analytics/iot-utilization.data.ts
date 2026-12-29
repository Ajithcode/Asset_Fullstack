import { PageData, axisLabels, chartValues, orDash } from '../shared/analytics-api.service';
import { LIVE, RA_PERIODS } from '../shared/analytics-common';

// IoT / Utilization page data. Every KPI, chart, map pin and table is aggregated from the assets and alerts: in api mode
// those of api/iot-utilization-analytics (mapIot), in demo mode IOT_ASSETS / IOT_ALERTS, which are empty.

export type Connectivity = 'Online' | 'Intermittent' | 'Offline' | 'Never Connected';
export type SensorHealth = 'Healthy' | 'Warning' | 'Failed';
export type AlertSeverity = 'Critical' | 'Warning';

export interface IotSite {
  name: string;
  code: string;
  org: string;
  /** null when the site has no position; it then has no pin */
  lat: number | null;
  lng: number | null;
  /** Connected assets at the site */
  count: number;
}

export interface IotAsset {
  id: string;
  name: string;
  category: string;
  site: string;
  org: string;
  deviceType: string;
  deviceId: string;
  /** '—' for an alert's asset without a monitored device */
  status: Connectivity | '—';
  /** '—' until the device has a health record */
  health: SensorHealth | '—';
  /** Utilization % for the reporting period (null: never reported) */
  utilization: number | null;
  /** 0: no target */
  target: number;
  /** Telemetry availability % (null: never reported) */
  availability: number | null;
  /** Average signal strength in dBm */
  signal: number | null;
  /** Minutes since the last telemetry message */
  lastSeenMin: number | null;
  /** Utilization % of the last 12 weeks, oldest first */
  history?: number[];
}

export interface IotAlert {
  id: string;
  asset: IotAsset;
  type: string;
  severity: AlertSeverity;
  reading: string;
  raisedMin: number;
}

/** Sites with IoT coverage (populated from the API). */
export const IOT_SITES: IotSite[] = [];

export const DEVICE_TYPES = ['Asset Tags', 'Telematics', 'Environment Sensors', 'Power Meters', 'Vibration Sensors', 'CCTV Cameras'];
export const CONNECTIVITY: Connectivity[] = ['Online', 'Intermittent', 'Offline', 'Never Connected'];

const MONTHS_SHORT = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];

export const IOT_ASSETS: IotAsset[] = [];
export const IOT_ALERTS: IotAlert[] = [];

// ===== Period handling =====

export interface PeriodWindow {
  labels: string[];
  /** Index into the telemetry timeline for each label */
  months: number[];
  weekly: boolean;
}

/** Timeline labels come with the telemetry API data; none are generated here. */
export function periodWindow(period: string): PeriodWindow {
  const weekly = [1, 3].includes(RA_PERIODS.indexOf(period));
  return { labels: [], months: [], weekly };
}

export function telemetryTime(minutesAgo: number | null): string {
  if (minutesAgo === null) return 'Never';
  // Api mode shows Gulf time (UTC+4)
  const d = new Date(Date.now() - minutesAgo * 60000 + (LIVE ? 4 * 3_600_000 : 0));
  const hh = String(d.getUTCHours()).padStart(2, '0');
  const mm = String(d.getUTCMinutes()).padStart(2, '0');
  return `${d.getUTCDate()} ${MONTHS_SHORT[d.getUTCMonth()]} ${d.getUTCFullYear()} ${hh}:${mm}`;
}

export function agoText(minutes: number | null): string {
  if (minutes === null) return 'Never reported';
  if (minutes < 1) return 'Just now';
  if (minutes < 60) return `${minutes} min ago`;
  if (minutes < 48 * 60) return `${Math.floor(minutes / 60)} h ago`;
  return `${Math.floor(minutes / 1440)} days ago`;
}

// ===== API =====

interface TrendDto {
  name: string;
  values: (number | null)[];
}

type Texts = 'category' | 'site' | 'org';
type IotAssetDto = Omit<IotAsset, Texts | 'health' | 'history'> & Record<Texts, string | null> & { health: SensorHealth | null; history: (number | null)[] };

/** `view` of GET api/iot-utilization-analytics/overview */
export interface IotViewDto {
  labels: string[];
  sites: (Omit<IotSite, 'code' | 'org'> & { code: string | null; org: string | null })[];
  assets: IotAssetDto[];
  alerts: { id: string; asset: IotAssetDto | null; assetName: string; site: string | null; type: string; severity: AlertSeverity; reading: string; raisedMin: number }[];
  utilizationTrend: TrendDto[];
  telemetryTrend: TrendDto[];
  eventTrend: TrendDto[];
}

export interface IotLive {
  labels: string[];
  sites: IotSite[];
  assets: IotAsset[];
  alerts: IotAlert[];
  utilization: { name: string; values: number[] }[];
  telemetry: { name: string; values: number[] }[];
  events: { name: string; values: number[] }[];
}

export function mapIot(d: PageData<IotViewDto>): IotLive {
  const v = d.view;
  const assets = v.assets.map((a): IotAsset => ({
    ...a, category: orDash(a.category), site: orDash(a.site), org: orDash(a.org), health: a.health ?? '—', history: a.history.filter((x) => x !== null)
  }));
  const byDevice = new Map(assets.map((a) => [a.deviceId, a]));
  const unmonitored = (name: string, site: string | null): IotAsset => ({
    id: '—', name, category: '—', site: orDash(site), org: '—', deviceType: '—', deviceId: '—', status: '—', health: '—',
    utilization: null, target: 0, availability: null, signal: null, lastSeenMin: null
  });
  const trend = (list: TrendDto[]) => list.map((t) => ({ name: t.name, values: chartValues(t.values) }));
  return {
    labels: axisLabels(v.labels),
    sites: v.sites.map((s) => ({ ...s, code: orDash(s.code), org: orDash(s.org) })),
    assets,
    alerts: v.alerts.map((a) => ({
      id: a.id, type: a.type, severity: a.severity, reading: a.reading, raisedMin: a.raisedMin,
      asset: (a.asset && byDevice.get(a.asset.deviceId)) || unmonitored(a.assetName, a.site)
    })),
    utilization: trend(v.utilizationTrend),
    // The chart's axis is 0–100%: message counts become a share of the busiest point
    telemetry: trend(v.telemetryTrend).map((t) => {
      if (t.name !== 'Messages') return t;
      const peak = Math.max(0, ...t.values.filter((x) => Number.isFinite(x)));
      return { name: 'Messages (% of peak)', values: t.values.map((x) => (peak ? Math.round((x / peak) * 1000) / 10 : 0)) };
    }),
    events: trend(v.eventTrend)
  };
}
