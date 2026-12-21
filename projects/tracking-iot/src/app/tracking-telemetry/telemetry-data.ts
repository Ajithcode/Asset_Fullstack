/**
 * DEMO MODE: Tracking & Telemetry data. Map geometry (buildings, geofences, gateways, asset positions, the forklift's
 * patrol route) lives in campus.geo.json; this file holds the tracked assets, their linked devices, thresholds, seeded
 * telemetry history and recent events. Series are generated from fixed seeds so the page looks the same on every load.
 */
import { SAMPLE_ASSETS, mockOnly } from 'shared-ui';
import CAMPUS from './campus.geo.json';
import { IOT_ALERTS } from '../shared/iot-alerts.data';

export type Status = 'online' | 'warning' | 'offline';
export type MarkerIcon = 'forklift' | 'pump' | 'cold' | 'generator' | 'sensor';
export type Metric = 'temp' | 'vib' | 'battery';
export type Severity = 'Info' | 'Warning' | 'Critical';
export type Range = '1h' | '24h' | '7d';

export interface CampusFeature {
  type: 'Feature';
  properties: { kind: string; id: string; name?: string; [k: string]: unknown };
  geometry: { type: 'Point' | 'LineString' | 'Polygon'; coordinates: unknown };
}

export interface AlertItem { id: string; title: string; detail: string; severity: Severity; minsAgo: number; acknowledged: boolean }
export interface HistoryItem { minsAgo: number; text: string; by: string }

export interface TrackedAsset {
  id: string;
  name: string;
  type: string;
  icon: MarkerIcon;
  kind: 'asset' | 'device';
  status: Status;
  health: 'Healthy' | 'Attention' | 'Critical';
  building: string;
  device: { id: string; type: string; model: string; firmware: string; protocol: string; gateway: string; serial: string; installed: string };
  /** Latest live values (null when the device sends nothing). */
  live: { temp: number | null; vib: number | null; battery: number | null; rssi: number | null };
  thresholds: { temp: number; vib: number; battery: number };
  alerts: AlertItem[];
  history: HistoryItem[];
  /** Minutes since the last payload for offline devices. */
  silentMins?: number;
}

export interface TelemetryEvent {
  /** Seconds before "now". */
  secsAgo: number;
  assetId: string;
  deviceId: string;
  icon: 'pin' | 'warn' | 'temp' | 'battery';
  event: string;
  reading: string;
  severity: Severity;
  configurable: boolean;
}

export const CAMPUS_GEO = CAMPUS as unknown as { type: 'FeatureCollection'; name: string; features: CampusFeature[] };
export const CAMPUS_NAME = 'Riverside Plant';
export const SITE_OPTIONS = [CAMPUS_NAME];

export const BUILDINGS: { id: string; name: string }[] = CAMPUS_GEO.features
  .filter((f) => f.properties.kind === 'building')
  .map((f) => ({ id: f.properties.id, name: String(f.properties.name) }));

export function buildingName(id: string): string {
  return BUILDINGS.find((b) => b.id === id)?.name ?? id;
}

/** "09 Apr 2026" style date, `days` before today. */
const installedOn = (days: number) => new Date(Date.now() - days * 86_400_000).toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' });

/** The featured assets: real entries of the shared sample register and the devices registered for them (see iot-devices.data.ts). */
export const ASSETS: TrackedAsset[] = mockOnly(() => [
  {
    id: 'AST-0012', name: 'Electric Forklift 2 Ton', type: 'Forklift', icon: 'forklift', kind: 'asset', status: 'online', health: 'Healthy', building: 'WH-B',
    device: { id: 'TAG-0012', type: 'BLE Asset Tag', model: 'Asset Tag 2', firmware: 'v4.2.1', protocol: 'BLE 5.0', gateway: 'GW-01', serial: 'KTAG2-000012', installed: installedOn(228) },
    live: { temp: 24.6, vib: 1.8, battery: 78, rssi: -61 }, thresholds: { temp: 35, vib: 7.1, battery: 20 },
    alerts: [{ id: 'AL-5521', title: 'High temperature', detail: '35.8 °C at 02:14 (threshold 35 °C)', severity: 'Warning', minsAgo: 738, acknowledged: false }],
    history: [
      { minsAgo: 0.5, text: 'Entered geofence Warehouse Zone B', by: 'System' },
      { minsAgo: 738, text: 'High temperature alert raised (35.8 °C)', by: 'Rule: High temperature' },
      { minsAgo: 1980, text: 'Battery replaced on TAG-0012 (100%)', by: 'Isha Verma' },
      { minsAgo: 8700, text: 'Firmware updated v4.1.0 → v4.2.1', by: 'OTA service' },
    ],
  },
  {
    id: 'AST-0025', name: 'Fire Pump', type: 'Fire Pump', icon: 'pump', kind: 'asset', status: 'warning', health: 'Attention', building: 'MFG',
    device: { id: 'VIB-4001', type: 'Vibration Sensor', model: 'WISE-2410', firmware: 'v2.2.1', protocol: 'LoRaWAN', gateway: 'GW-01', serial: 'AKW0000401', installed: installedOn(410) },
    live: { temp: 41.2, vib: 6.4, battery: 67, rssi: -89 }, thresholds: { temp: 55, vib: 5.0, battery: 20 },
    alerts: [{ id: 'AL-5530', title: 'Vibration threshold exceeded', detail: '6.4 mm/s (threshold 5.0 mm/s)', severity: 'Critical', minsAgo: 74, acknowledged: false }],
    history: [
      { minsAgo: 74, text: 'Vibration threshold exceeded (6.4 mm/s)', by: 'Rule: Vibration > 5.0' },
      { minsAgo: 2880, text: 'Bearing inspection completed', by: 'Summit Service Partners' },
      { minsAgo: 12960, text: 'Sensor channel re-mapped to pump bearing', by: 'Rohan Desai' },
    ],
  },
  {
    id: 'AST-0005', name: 'HVAC Chiller 120 TR', type: 'Chiller', icon: 'cold', kind: 'asset', status: 'online', health: 'Healthy', building: 'WH-A',
    device: { id: 'TMP-3003', type: 'Temperature & Humidity', model: 'EM300-TH', firmware: 'v1.2.0', protocol: 'LoRaWAN', gateway: 'GW-01', serial: 'EM300-3003-61', installed: installedOn(452) },
    live: { temp: 7.3, vib: 0.3, battery: 72, rssi: -91 }, thresholds: { temp: 12, vib: 2, battery: 20 },
    alerts: [],
    history: [
      { minsAgo: 105, text: 'Supply water temperature 7.3 °C', by: 'TMP-3003' },
      { minsAgo: 4320, text: 'High temperature alert cleared after 3 min', by: 'System' },
    ],
  },
  {
    id: 'AST-0001', name: 'Diesel Generator 250 kVA', type: 'Diesel Generator', icon: 'generator', kind: 'asset', status: 'warning', health: 'Attention', building: 'FUEL',
    device: { id: 'TMP-3005', type: 'Temperature Sensor', model: 'EM300-TH', firmware: 'v1.1.0', protocol: 'LoRaWAN', gateway: 'GW-01', serial: 'EM300-3005-44', installed: installedOn(505) },
    live: { temp: 41.6, vib: null, battery: 41, rssi: -104 }, thresholds: { temp: 55, vib: 9, battery: 20 }, silentMins: 38,
    alerts: [{ id: 'AL-5502', title: 'Late heartbeat', detail: 'No uplink from TMP-3005 for 38 minutes (expected every 10)', severity: 'Warning', minsAgo: 55, acknowledged: false }],
    history: [
      { minsAgo: 55, text: 'Late heartbeat: no uplink from TMP-3005', by: 'System' },
      { minsAgo: 20160, text: 'Load test completed (85% for 2 h)', by: 'Kabir Shah' },
    ],
  },
  {
    id: 'TMP-3004', name: 'Sensor TMP-3004', type: 'Temperature Sensor', icon: 'sensor', kind: 'device', status: 'online', health: 'Healthy', building: 'ADM',
    device: { id: 'TMP-3004', type: 'Temperature Sensor', model: 'EM300-TH', firmware: 'v1.3.2', protocol: 'LoRaWAN', gateway: 'GW-02', serial: 'EM300-3004-77', installed: installedOn(150) },
    live: { temp: 62.7, vib: 0.1, battery: 54, rssi: -99 }, thresholds: { temp: 85, vib: 2, battery: 20 },
    alerts: [],
    history: [
      { minsAgo: 381, text: 'Winding temperature 62.7 °C', by: 'Rule: Winding temperature' },
      { minsAgo: 52560, text: 'Calibrated (±0.3 °C)', by: 'Calibration lab' },
    ],
  },
], []);

export const EVENTS: TelemetryEvent[] = mockOnly(() => [
  { secsAgo: 20, assetId: 'AST-0012', deviceId: 'TAG-0012', icon: 'pin', event: 'Entered geofence', reading: 'Warehouse Zone B', severity: 'Info', configurable: false },
  { secsAgo: 4436, assetId: 'AST-0025', deviceId: 'VIB-4001', icon: 'warn', event: 'Vibration threshold exceeded', reading: '6.4 mm/s (threshold 5.0)', severity: 'Critical', configurable: true },
  { secsAgo: 6308, assetId: 'AST-0005', deviceId: 'TMP-3003', icon: 'temp', event: 'Temperature reading', reading: '7.3 °C', severity: 'Info', configurable: false },
  { secsAgo: 15004, assetId: 'AST-0001', deviceId: 'TMP-3005', icon: 'warn', event: 'Late heartbeat', reading: 'No uplink for 38 min', severity: 'Warning', configurable: true },
  { secsAgo: 22872, assetId: 'TMP-3004', deviceId: 'TMP-3004', icon: 'temp', event: 'Temperature reading', reading: '62.7 °C', severity: 'Info', configurable: false },
] as TelemetryEvent[], []);

const TRACKED = SAMPLE_ASSETS.filter((x) => x.device);
const pctOf = (n: number, d: number) => (d ? `${Math.round((n / d) * 100)}%` : '0%');
/** Header tiles: computed from the shared sample register (25 tracked assets, 16 online). */
export const KPIS = [
  { key: 'tracked', label: 'Tracked Assets', value: String(mockOnly(() => TRACKED.length, 0)), note: '', delta: '6%', up: true, good: true, color: '#22c55e' },
  { key: 'online', label: 'Devices Online', value: String(mockOnly(() => TRACKED.filter((x) => x.device!.network === 'Online').length, 0)), note: mockOnly(() => `${pctOf(TRACKED.filter((x) => x.device!.network === 'Online').length, TRACKED.length)} of ${TRACKED.length}`, ''), delta: '3%', up: true, good: true, color: '#22c55e' },
  { key: 'alerts', label: 'Active Alerts', value: String(mockOnly(() => IOT_ALERTS.filter((x) => x.status !== 'Resolved').length, 0)), note: '', delta: '2', up: true, good: false, color: '#ef4444' },
  { key: 'points', label: 'Telemetry Points', value: mockOnly(() => '1.2M', '0'), note: '', delta: '12%', up: true, good: true, color: '#6366f1' },
] as const;

// ===== seeded series =====

export function mulberry32(seed: number): () => number {
  let a = seed >>> 0;
  return () => {
    a = (a + 0x6d2b79f5) >>> 0;
    let t = a;
    t = Math.imul(t ^ (t >>> 15), t | 1);
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

function hash(s: string): number {
  let h = 2166136261;
  for (let i = 0; i < s.length; i++) h = Math.imul(h ^ s.charCodeAt(i), 16777619);
  return h >>> 0;
}

/** Smooth random walk around `base` with amplitude `amp`, clamped to [lo, hi]. */
export function walk(seed: string, n: number, base: number, amp: number, lo: number, hi: number): number[] {
  const rng = mulberry32(hash(seed));
  const out: number[] = [];
  let v = base;
  let drift = 0;
  for (let i = 0; i < n; i++) {
    drift = drift * 0.82 + (rng() - 0.5) * amp * 0.5;
    v = v + drift + (base - v) * 0.08;
    out.push(Math.round(Math.min(hi, Math.max(lo, v)) * 10) / 10);
  }
  return out;
}

export const RANGE_SPEC: Record<Range, { label: string; mins: number; step: number }> = {
  '1h': { label: 'Last 1 hour', mins: 60, step: 1 },
  '24h': { label: 'Last 24 hours', mins: 1440, step: 15 },
  '7d': { label: 'Last 7 days', mins: 10080, step: 120 },
};

const BASE: Record<string, { temp: number; vib: number; battery: number }> = {
  'AST-0012': { temp: 23.8, vib: 1.8, battery: 84 },
  'AST-0025': { temp: 40.5, vib: 5.2, battery: 66 },
  'AST-0005': { temp: 4.1, vib: 0.3, battery: 92 },
  'AST-0001': { temp: 52, vib: 3.1, battery: 40 },
  'TMP-3004': { temp: 62.7, vib: 0.1, battery: 54 },
};

export interface Series { metric: Metric; mins: number[]; values: (number | null)[] }

/**
 * History for one metric over a range, oldest first. `mins` are minutes before now. The forklift's temperature has a
 * real spike at the most recent 02:14 (the alert shown on the chart); offline devices have no data after they went silent.
 */
export function seriesFor(asset: TrackedAsset, metric: Metric, range: Range, now: Date): Series {
  const spec = RANGE_SPEC[range];
  const n = Math.floor(spec.mins / spec.step) + 1;
  const mins = Array.from({ length: n }, (_, i) => spec.mins - i * spec.step);
  const b = BASE[asset.id];
  const amp = metric === 'temp' ? Math.max(0.6, b.temp * 0.05) : metric === 'vib' ? Math.max(0.08, b.vib * 0.12) : 1.2;
  const lo = metric === 'battery' ? 0 : 0;
  const hi = metric === 'battery' ? 100 : 200;
  let values: (number | null)[] = walk(`${asset.id}|${metric}|${range}`, n, b[metric], amp, lo, hi);
  if (metric === 'battery') {
    // batteries drain slowly towards the current level
    const end = asset.live.battery ?? b.battery;
    values = (values as number[]).map((v, i) => Math.round(Math.min(100, end + (n - 1 - i) * (spec.mins / 1440) * 0.15 + (v - b.battery) * 0.2) * 10) / 10);
  }
  if (asset.id === 'AST-0012' && metric === 'temp' && range !== '1h') {
    const spike = spikeMinsAgo(now);
    const i = mins.reduce((best, m, k) => (Math.abs(m - spike) < Math.abs(mins[best] - spike) ? k : best), 0);
    mins[i] = spike;
    values[i] = 35.8;
    if (i > 0 && values[i - 1] !== null) values[i - 1] = Math.round(((values[i - 1] as number) + 6) * 10) / 10;
    if (i < n - 1 && values[i + 1] !== null) values[i + 1] = Math.round(((values[i + 1] as number) + 3) * 10) / 10;
  }
  if (asset.silentMins) values = values.map((v, k) => (mins[k] < asset.silentMins! ? null : v));
  // the last point is the live value
  const live = asset.live[metric];
  if (live !== null && values.length) values[values.length - 1] = live;
  return { metric, mins, values };
}

/** Minutes since the most recent 02:14 (the forklift's temperature alert). */
export function spikeMinsAgo(now: Date): number {
  const t = new Date(now);
  t.setHours(2, 14, 0, 0);
  if (t.getTime() > now.getTime()) t.setDate(t.getDate() - 1);
  return Math.floor((now.getTime() - t.getTime()) / 60000);
}

/** Short history for the live tiles' sparklines. */
export function sparkSeed(id: string, metric: 'temp' | 'vib' | 'battery' | 'rssi', current: number, n = 24): number[] {
  const amp = metric === 'temp' ? Math.max(0.4, Math.abs(current) * 0.03) : metric === 'vib' ? Math.max(0.1, current * 0.15) : metric === 'rssi' ? 2.5 : 0.6;
  const v = walk(`${id}|spark|${metric}`, n, current, amp, -200, 200);
  v[n - 1] = current;
  return v;
}

/** Seeded sparkline for a KPI card. */
export function kpiSpark(key: string, rising: boolean): number[] {
  const v = walk(`kpi|${key}`, 26, 50, 8, 0, 100);
  return v.map((x, i) => x + (rising ? i * 0.9 : 0));
}
