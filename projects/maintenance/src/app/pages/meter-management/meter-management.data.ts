import { SAMPLE_ASSETS, mockOnly, sampleDay } from 'shared-ui';
/** Seed data and types for the Meter Management screen. */

export type MeterKind = 'Hour' | 'kWh' | 'Count' | 'km';
export type MeterStatus = 'Active' | 'Due for Reading' | 'Overdue' | 'Inactive';
export type AssetIcon = 'chiller' | 'generator' | 'pump' | 'compressor' | 'vehicle' | 'other';

export interface ReadingPoint {
  /** ISO date (yyyy-mm-dd) */
  date: string;
  value: number;
}

export interface Meter {
  /** api mode: asset + meter name (an asset can have several meters); mock mode uses `asset` */
  key?: string;
  asset: string;
  assetName: string;
  icon: AssetIcon;
  meterName: string;
  type: MeterKind;
  current: number;
  lastReading: number;
  lastDate: string;
  status: MeterStatus;
  usedFor: string[];
  /** Daily readings, oldest first; the last point equals `current` */
  series: ReadingPoint[];
}

export interface MeterTask {
  id: string;
  asset: string;
  task: string;
  icon: 'wrench' | 'filter' | 'droplet' | 'cog';
  interval: number;
  /** Meter value at which the task was last done; next due = lastDone + interval */
  lastDone: number;
  status: 'Scheduled' | 'Planned';
}

export const METER_TYPES: { type: MeterKind; label: string; unit: string }[] = [
  { type: 'Hour', label: 'Hour (Runtime)', unit: 'h' },
  { type: 'kWh', label: 'Energy (kWh)', unit: 'kWh' },
  { type: 'Count', label: 'Count (Cycles)', unit: 'cycles' },
  { type: 'km', label: 'Distance (km)', unit: 'km' }
];

export const USED_FOR_OPTIONS = ['Preventive Maintenance', 'Condition-based Rules', 'Warranty Tracking', 'Energy Reporting'];

/** Meters that are not in the list below (the list shows the first page only) */
const METERED = SAMPLE_ASSETS.filter((a) => a.status !== 'Disposed').length - 5;
export const OTHER_METERS = mockOnly(
  () => ({ total: METERED, active: METERED - 4, due: 3, overdue: 1 }),
  { total: 0, active: 0, due: 0, overdue: 0 },
);

/** "Today" for the seed data */
export const TODAY = sampleDay(0);

/** Builds `days` daily readings ending at `current` on `end`, rising by about `rate` a day */
export function buildSeries(current: number, rate: number, days = 90, end = TODAY): ReadingPoint[] {
  const endDate = new Date(`${end}T00:00:00`);
  const points: ReadingPoint[] = [];
  let value = current;
  for (let i = 0; i < days; i++) {
    const d = new Date(endDate);
    d.setDate(endDate.getDate() - i);
    points.unshift({ date: isoDate(d), value: Math.round(value) });
    // Small, repeatable day-to-day variation so the line is not perfectly straight
    value -= rate * (0.85 + ((i * 37) % 10) / 33);
  }
  return points;
}

export function isoDate(d: Date): string {
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
}

export const SEED_METERS: Meter[] = mockOnly<Meter[]>(() => [
  {
    asset: 'AST-0004', assetName: 'HVAC Chiller 120 TR', icon: 'chiller', meterName: 'Run Hours', type: 'Hour',
    current: 12_580, lastReading: 12_420, lastDate: sampleDay(-7), status: 'Active',
    usedFor: ['Preventive Maintenance (every 1,000 hours)', 'Condition-based Rules (e.g., performance drop)'],
    series: buildSeries(12_580, 5.3)
  },
  {
    asset: 'AST-0001', assetName: 'Diesel Generator 250 kVA', icon: 'generator', meterName: 'Energy', type: 'kWh',
    current: 245_320, lastReading: 241_900, lastDate: sampleDay(-7), status: 'Active',
    usedFor: ['Energy Reporting', 'Preventive Maintenance (every 50,000 kWh)'],
    series: buildSeries(245_320, 480)
  },
  {
    asset: 'AST-0025', assetName: 'Fire Pump', icon: 'pump', meterName: 'Runtime', type: 'Hour',
    current: 3_860, lastReading: 3_710, lastDate: sampleDay(-7), status: 'Active',
    usedFor: ['Preventive Maintenance (every 500 hours)'],
    series: buildSeries(3_860, 21)
  },
  {
    asset: 'AST-0011', assetName: 'UPS', icon: 'compressor', meterName: 'Cycles', type: 'Count',
    current: 1_254, lastReading: 1_198, lastDate: sampleDay(-7), status: 'Active',
    usedFor: ['Preventive Maintenance (every 250 cycles)', 'Warranty Tracking'],
    series: buildSeries(1_254, 8)
  },
  {
    asset: 'AST-0012', assetName: 'Forklift', icon: 'vehicle', meterName: 'Distance', type: 'km',
    current: 68_420, lastReading: 67_610, lastDate: sampleDay(-7), status: 'Active',
    usedFor: ['Preventive Maintenance (every 10,000 km)'],
    series: buildSeries(68_420, 115)
  }
], [] as Meter[]);

export const SEED_TASKS: MeterTask[] = mockOnly(() => [
  { id: 'MT-001', asset: 'AST-0004', task: 'PM – Chiller Service', icon: 'wrench', interval: 1_000, lastDone: 12_000, status: 'Scheduled' },
  { id: 'MT-002', asset: 'AST-0004', task: 'Condenser Cleaning', icon: 'filter', interval: 3_000, lastDone: 12_000, status: 'Planned' },
  { id: 'MT-003', asset: 'AST-0004', task: 'Oil Change', icon: 'droplet', interval: 5_000, lastDone: 12_000, status: 'Planned' },
  { id: 'MT-004', asset: 'AST-0004', task: 'Performance Check', icon: 'cog', interval: 10_000, lastDone: 12_000, status: 'Planned' },
  { id: 'MT-005', asset: 'AST-0001', task: 'PM – Generator Service', icon: 'wrench', interval: 50_000, lastDone: 200_000, status: 'Scheduled' },
  { id: 'MT-006', asset: 'AST-0001', task: 'Load Bank Test', icon: 'cog', interval: 100_000, lastDone: 200_000, status: 'Planned' },
  { id: 'MT-007', asset: 'AST-0025', task: 'Pump Bearing Lubrication', icon: 'droplet', interval: 500, lastDone: 3_500, status: 'Scheduled' },
  { id: 'MT-008', asset: 'AST-0025', task: 'Seal Inspection', icon: 'filter', interval: 2_000, lastDone: 2_000, status: 'Planned' },
  { id: 'MT-009', asset: 'AST-0011', task: 'Air Filter Replacement', icon: 'filter', interval: 250, lastDone: 1_000, status: 'Scheduled' },
  { id: 'MT-010', asset: 'AST-0011', task: 'Valve Overhaul', icon: 'cog', interval: 1_000, lastDone: 1_000, status: 'Planned' },
  { id: 'MT-011', asset: 'AST-0012', task: 'Vehicle Service', icon: 'wrench', interval: 10_000, lastDone: 60_000, status: 'Scheduled' },
  { id: 'MT-012', asset: 'AST-0012', task: 'Oil Change', icon: 'droplet', interval: 5_000, lastDone: 65_000, status: 'Planned' }
], [] as MeterTask[]);

export const RANGE_OPTIONS = [
  { days: 7, label: 'Last 7 Days' },
  { days: 30, label: 'Last 30 Days' },
  { days: 90, label: 'Last 90 Days' }
];
