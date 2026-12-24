import type { SampleInspection, SampleWorkOrder } from 'shared-ui';

const r1 = (v: number) => Math.round(v * 10) / 10;

/** 12580 -> "12,580" */
export const n = (v: number): string => Math.round(v).toLocaleString('en-US');
/** share of a total as "95.6%" (one decimal) */
export const p = (part: number, total: number): string => `${total ? r1((part / total) * 100) : 0}%`;
export const pNum = (part: number, total: number): number => (total ? r1((part / total) * 100) : 0);
/** INR amount as "INR 12.4M" / "INR 620K" / "INR 8,400" */
export const inr = (v: number): string => (v >= 1e6 ? `INR ${r1(v / 1e6)}M` : v >= 1e4 ? `INR ${Math.round(v / 1e3)}K` : `INR ${n(v)}`);

/** "2026-12-15" -> "15 Dec 2026" */
export const fmtDate = (iso: string): string => new Date(`${iso}T00:00:00`).toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' });
/** Asset label for a tag; the asset name is added once asset data comes from the API. */
export const assetLabel = (tag: string): string => tag;

/**
 * Figures shared by the overview boards. Empty until the dashboard APIs are connected: every board shows zeros and
 * empty lists instead of sample data.
 */
export const FIG = {
  company: '',
  sites: [] as string[],
  orgs: [] as string[],
  // assets
  total: 0,
  active: 0,
  underMaintenance: 0,
  inRepair: 0,
  inStorage: 0,
  checkedOut: 0,
  disposed: 0,
  /** Active + Checked Out */
  inService: 0,
  /** Under Maintenance + In Repair */
  withIssues: 0,
  critical: 0,
  utilization: 0,
  avgHealth: 0,
  tracked: 0,
  bookValue: 0,
  assetValue: 0,
  // work orders
  wo: { total: 0, open: 0, inProgress: 0, onHold: 0, completed: 0, overdue: 0 },
  woOpen: 0,
  woCountByKind: (_k: string): number => 0,
  woOpenByKind: (_k: string): number => 0,
  woCost: (_status?: string): number => 0,
  woCostByKind: (_k: string): number => 0,
  pmTotal: 0,
  pmCompleted: 0,
  pmOverdue: 0,
  // inspections
  insp: { total: 0, scheduled: 0, inProgress: 0, completed: 0, overdue: 0 },
  inspPassed: 0,
  inspRemarks: 0,
  // disposals
  disp: { total: 0, pending: 0, approved: 0, completed: 0 },
  // IoT alerts raised in the last 30 days that are not resolved yet
  alerts: { high: 0, medium: 0, low: 0 },
  /** The 5 open work orders due soonest (or most overdue). */
  upcomingWo: [] as SampleWorkOrder[],
  /** Assets with the highest work order cost, highest first. */
  topCostAssets: [] as { tag: string; cost: number }[],
  inspFail: 0,
  /** Inspections per kind, most first. */
  inspByKind: [] as { name: string; count: number }[],
  inspByCategory: [] as { name: string; count: number }[],
  /** Inspections not completed that are due in the next 7 days (or overdue), soonest first. */
  inspUpcoming: [] as (SampleInspection & { due: string; priority: string })[],
  inspDue7: 0,
  // groupings
  bySite: [] as { name: string; city: string; total: number; issues: number }[],
  byCategory: [] as { name: string; count: number }[],
  people: [] as { name: string; department: string; role: string }[],
};

/** Axis labels ("12 Dec") for `count` points ending today, `step` days apart. */
export const lastDays = (count: number, step: number): string[] =>
  Array.from({ length: count }, (_, i) => new Date(Date.now() - (count - 1 - i) * step * 86_400_000).toLocaleDateString('en-GB', { day: 'numeric', month: 'short' }));
/** Last 12 months, oldest first, ending with the current month. */
export const lastMonths = (count: number): string[] =>
  Array.from({ length: count }, (_, i) => new Date(new Date().getFullYear(), new Date().getMonth() - (count - 1 - i), 1).toLocaleDateString('en-GB', { month: 'short' }));
