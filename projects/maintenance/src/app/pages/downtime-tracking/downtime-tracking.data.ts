import { SAMPLE_ASSETS, SAMPLE_DOWNTIME, mockOnly, sampleAsset, sampleAssetTitle } from 'shared-ui';
import { RA_COLORS } from '../../kit';

export interface DowntimeEvent {
  id: string;
  asset: string;
  /** Local date-times, "YYYY-MM-DDTHH:mm" */
  start: string;
  end: string;
  cause: string;
  status: 'Closed' | 'Open';
  /** api mode: Mongo id and asset id of the /api/downtime-tracking record */
  apiId?: string;
  assetId?: string;
}

export interface DowntimePeriod {
  key: string;
  name: string;
  /** First and last day of the 28-day window (1 = 27 days ago, 28 = today), included */
  fromDay: number;
  toDay: number;
}

export interface DowntimeSettings {
  hourDecimals: 1 | 2;
  availabilityTarget: number;
}

export const DT_CAUSES: { name: string; color: string }[] = [
  { name: 'Equipment Failure', color: '#7c3aed' },
  { name: 'Preventive Maintenance', color: RA_COLORS.lavender },
  { name: 'Spare Parts Delay', color: '#facc15' },
  { name: 'Power / Utility Issue', color: '#9ca3af' },
  { name: 'Operator / Human Error', color: RA_COLORS.blue },
  { name: 'Other', color: '#bfdbfe' }
];

/** The log covers the last 28 days: day 1 = 27 days ago, day 28 = today. */
export const DT_WINDOW_DAYS = 28;
export function dtDate(day: number): Date {
  const d = new Date();
  d.setHours(0, 0, 0, 0);
  d.setDate(d.getDate() - (DT_WINDOW_DAYS - day));
  return d;
}
/** Window day number (1..28) of a local date-time string; outside the window it is < 1 or > 28. */
export function dtDayOf(iso: string): number {
  const t = new Date(iso);
  t.setHours(0, 0, 0, 0);
  return Math.round((t.getTime() - dtDate(1).getTime()) / 86_400_000) + 1;
}

const title = (tag: string) => {
  const a = sampleAsset(tag);
  return a ? sampleAssetTitle(a) : tag;
};

/** Assets that can be selected in the log form (all assets with a downtime history or in service). */
export const DT_ASSETS: string[] = mockOnly(
  () => [...new Set(SAMPLE_DOWNTIME.map((e) => title(e.assetTag)))].sort(),
  [] as string[],
);

/** Site of each asset title, for the header site scope. */
export const DT_ASSET_SITE: Record<string, string> = mockOnly(
  () => Object.fromEntries(SAMPLE_ASSETS.map((a) => [sampleAssetTitle(a), a.siteName])),
  {} as Record<string, string>,
);

/** Downtime log of the last 28 days, built from the shared assets (api mode: empty). */
export const DT_EVENTS: DowntimeEvent[] = mockOnly(
  () => SAMPLE_DOWNTIME.map((e) => ({ id: e.id, asset: title(e.assetTag), start: e.start, end: e.end, cause: e.cause, status: e.open ? ('Open' as const) : ('Closed' as const) })),
  [] as DowntimeEvent[],
);

export const DT_PERIODS: DowntimePeriod[] = [
  { key: 'mtd', name: 'Last 28 days', fromDay: 1, toDay: 28 },
  { key: 'first-half', name: 'First 14 days', fromDay: 1, toDay: 14 },
  { key: 'last14', name: 'Last 14 days', fromDay: 15, toDay: 28 },
  { key: 'last7', name: 'Last 7 days', fromDay: 22, toDay: 28 }
];

const closedHours = (e: DowntimeEvent) => (e.end ? (new Date(e.end).getTime() - new Date(e.start).getTime()) / 3_600_000 : 0);
const CLOSED = DT_EVENTS.filter((e) => e.end);
const TOTAL_HOURS = CLOSED.reduce((s, e) => s + closedHours(e), 0);
const FLEET_HOURS = Math.max(1, new Set(DT_EVENTS.map((e) => e.asset)).size * DT_WINDOW_DAYS * 24);

/** Prior 28 days used for the deltas (about 10 % more downtime than now). */
export const DT_PRIOR = { hours: +(TOTAL_HOURS * 1.1).toFixed(2), events: Math.round(DT_EVENTS.length * 1.12), avg: +((TOTAL_HOURS / (CLOSED.length || 1)) * 1.03).toFixed(2) };

/** Headline figures derived from the same log: uptime over the assets in it, MTTR = average closed event, MTBF = running hours per event. */
export const DT_RELIABILITY = {
  uptime: +(100 - (TOTAL_HOURS / FLEET_HOURS) * 100).toFixed(1), uptimeDelta: '+1.4 pp',
  mttr: +(TOTAL_HOURS / (CLOSED.length || 1)).toFixed(2), mttrDelta: '-12.0%',
  mtbf: +((FLEET_HOURS - TOTAL_HOURS) / (DT_EVENTS.length || 1)).toFixed(1), mtbfDelta: '+9.5%'
};

type AvIcon = 'chiller' | 'ahu' | 'pump' | 'compressor' | 'generator';
const AV_GROUPS: { name: string; icon: AvIcon; types: string[] }[] = [
  { name: 'Chiller', icon: 'chiller', types: ['Chiller'] },
  { name: 'AHU', icon: 'ahu', types: ['AHU'] },
  { name: 'Generator', icon: 'generator', types: ['Generator'] },
  { name: 'Fire Pump', icon: 'pump', types: ['Fire Pump'] },
  { name: 'Forklift', icon: 'compressor', types: ['Forklift'] },
];

/** Availability per asset group = 1 - downtime hours / (assets x 28 days x 24 h). */
export const DT_AVAILABILITY: { name: string; icon: AvIcon; value: number }[] = mockOnly(
  () => AV_GROUPS.map((g) => {
    const assets = SAMPLE_ASSETS.filter((a) => g.types.includes(a.type) && a.status !== 'Disposed');
    const tags = new Set(assets.map((a) => sampleAssetTitle(a)));
    const hours = CLOSED.filter((e) => tags.has(e.asset)).reduce((s, e) => s + closedHours(e), 0);
    return { name: g.name, icon: g.icon, value: +(100 - (hours / Math.max(1, assets.length * DT_WINDOW_DAYS * 24)) * 100).toFixed(1) };
  }),
  [] as { name: string; icon: AvIcon; value: number }[],
);

export const DT_DEFAULT_SETTINGS: DowntimeSettings = { hourDecimals: 1, availabilityTarget: 97 };
