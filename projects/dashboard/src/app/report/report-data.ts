/**
 * Display config of the Reports dashboard (module colours, chart series). Every figure, list and dropdown value comes from
 * GET {dashboardApiUrl}api/dashboards/reports… (see reports-api.ts).
 */

/** Colour per module name; modules the API returns that are not listed here take a colour from MODULE_PALETTE. */
export const MODULES: { name: string; color: string }[] = [
  { name: 'Dashboard', color: '#2f6fe4' },
  { name: 'Assets', color: '#7c5cff' },
  { name: 'Maintenance', color: '#16a34a' },
  { name: 'Inspection', color: '#f5b324' },
  { name: 'Inventory', color: '#ef4b5f' },
  { name: 'IoT & Tracking', color: '#14b8c4' },
  { name: 'Financial', color: '#a855f7' },
  { name: 'Compliance', color: '#a3adbd' },
];
export const MODULE_PALETTE = ['#0ea5e9', '#f97316', '#84cc16', '#ec4899', '#6366f1', '#64748b', '#0d9488', '#b45309'];

export interface ActivityPoint {
  /** Bucket label from the API, e.g. "Dec 18" or "Week 49". */
  label: string;
  from: string;
  to: string;
  generated: number;
  viewed: number;
  exported: number;
  scheduled: number;
}

export type SeriesKey = 'generated' | 'viewed' | 'exported' | 'scheduled';

export const SERIES: { key: SeriesKey; label: string; color: string }[] = [
  { key: 'generated', label: 'Generated', color: '#1d8cf8' },
  { key: 'viewed', label: 'Viewed', color: '#8b5cf6' },
  { key: 'exported', label: 'Exported', color: '#16b67a' },
  { key: 'scheduled', label: 'Scheduled', color: '#f59e0b' },
];

/** Colour of a delivery channel ring, by the API's channel key. */
export const CHANNEL_COLORS: Record<string, string> = { pdf: '#dc2626', xlsx: '#15803d', csv: '#1d4ed8', api: '#8b5cf6', email: '#f59e0b' };

export function isoDate(d: Date): string {
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
}
