/**
 * Figures shared by the overview boards, computed from the shared sample dataset (shared-ui sample-data.ts) so every board
 * agrees with the Asset List, Maintenance, Inspection and Disposal pages. Boards only hold what is NOT in the dataset.
 */
import {
  SAMPLE_ASSETS, SAMPLE_COMPANY, SAMPLE_COUNTS, SAMPLE_DISPOSALS, SAMPLE_INSPECTIONS, SAMPLE_INSPECTION_COUNTS, SAMPLE_PEOPLE, SAMPLE_SITES,
  SAMPLE_WORK_ORDERS, SAMPLE_WORK_ORDER_COUNTS, sampleAssetByTag, sampleDay,
} from 'shared-ui';
import { demoAlertsSince } from '../services/dashboard/dashboard.data';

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
/** "Diesel Generator 250 kVA (AST-0001)" */
export const assetLabel = (tag: string): string => {
  const a = sampleAssetByTag(tag);
  return a ? `${a.name} (${a.tag})` : tag;
};

const S = SAMPLE_COUNTS.byStatus;
const total = SAMPLE_COUNTS.assets;
const woOpenList = SAMPLE_WORK_ORDERS.filter((w) => w.status !== 'Completed');
const alerts30 = demoAlertsSince(30).filter((a) => a.status !== 'Resolved');
const pm = SAMPLE_WORK_ORDERS.filter((w) => w.kind === 'Preventive');

export const FIG = {
  company: SAMPLE_COMPANY.name,
  sites: SAMPLE_SITES.map((s) => s.name),
  orgs: [SAMPLE_COMPANY.name],
  // assets
  total,
  active: S.Active,
  underMaintenance: S['Under Maintenance'],
  inRepair: S['In Repair'],
  inStorage: S['In Storage'],
  checkedOut: S['Checked Out'],
  disposed: S.Disposed,
  /** Active + Checked Out */
  inService: S.Active + S['Checked Out'],
  /** Under Maintenance + In Repair */
  withIssues: S['Under Maintenance'] + S['In Repair'],
  critical: SAMPLE_ASSETS.filter((a) => a.criticality === 'Critical').length,
  utilization: r1(SAMPLE_ASSETS.filter((a) => a.status === 'Active').reduce((s, a) => s + a.utilization, 0) / (S.Active || 1)),
  avgHealth: r1(SAMPLE_ASSETS.filter((a) => a.status !== 'Disposed').reduce((s, a) => s + a.health, 0) / (total - S.Disposed || 1)),
  tracked: SAMPLE_COUNTS.tracked,
  bookValue: Math.round(SAMPLE_ASSETS.filter((a) => a.status !== 'Disposed').reduce((s, a) => s + a.cost * Math.max(0.1, 1 - (Date.now() - Date.parse(a.purchaseDate)) / (365.25 * 86_400_000 * 8)), 0)),
  assetValue: SAMPLE_ASSETS.filter((a) => a.status !== 'Disposed').reduce((s, a) => s + a.cost, 0),
  // work orders
  wo: SAMPLE_WORK_ORDER_COUNTS,
  woOpen: woOpenList.length,
  woCountByKind: (k: string) => SAMPLE_WORK_ORDERS.filter((w) => w.kind === k).length,
  woOpenByKind: (k: string) => woOpenList.filter((w) => w.kind === k).length,
  woCost: (status?: string) => SAMPLE_WORK_ORDERS.filter((w) => !status || w.status === status).reduce((s, w) => s + w.cost, 0),
  woCostByKind: (k: string) => SAMPLE_WORK_ORDERS.filter((w) => w.kind === k).reduce((s, w) => s + w.cost, 0),
  pmTotal: pm.length,
  pmCompleted: pm.filter((w) => w.status === 'Completed').length,
  pmOverdue: pm.filter((w) => w.overdue).length,
  // inspections
  insp: SAMPLE_INSPECTION_COUNTS,
  inspPassed: SAMPLE_INSPECTIONS.filter((i) => i.result === 'Pass').length,
  inspRemarks: SAMPLE_INSPECTIONS.filter((i) => i.result === 'Pass with remarks').length,
  // disposals
  disp: {
    total: SAMPLE_DISPOSALS.length,
    pending: SAMPLE_DISPOSALS.filter((d) => d.status === 'Pending').length,
    approved: SAMPLE_DISPOSALS.filter((d) => d.status === 'Approved').length,
    completed: SAMPLE_DISPOSALS.filter((d) => d.status === 'Completed').length,
  },
  // IoT alerts raised in the last 30 days that are not resolved yet (same list as the IoT & Tracking overview)
  alerts: {
    high: alerts30.filter((a) => a.severity === 'Critical').length,
    medium: alerts30.filter((a) => a.severity === 'Warning').length,
    low: alerts30.filter((a) => a.severity === 'Info').length,
  },
  /** The 5 open work orders due soonest (or most overdue). */
  upcomingWo: woOpenList.slice().sort((a, b) => a.due.localeCompare(b.due)).slice(0, 5),
  /** Assets with the highest work order cost, highest first. */
  topCostAssets: [...new Set(SAMPLE_WORK_ORDERS.map((w) => w.assetTag))]
    .map((tag) => ({ tag, cost: SAMPLE_WORK_ORDERS.filter((w) => w.assetTag === tag).reduce((s, w) => s + w.cost, 0) }))
    .sort((a, b) => b.cost - a.cost)
    .slice(0, 5),
  inspFail: SAMPLE_INSPECTIONS.filter((i) => i.result === 'Fail').length,
  /** Inspections per kind ("Safety", "Condition", "Preventive", "Statutory"), most first. */
  inspByKind: [...new Set(SAMPLE_INSPECTIONS.map((i) => i.title.split(' - ')[0].replace(' inspection', '')))]
    .map((k) => ({ name: k, count: SAMPLE_INSPECTIONS.filter((i) => i.title.startsWith(`${k} inspection`)).length }))
    .sort((a, b) => b.count - a.count),
  inspByCategory: [...new Set(SAMPLE_INSPECTIONS.map((i) => sampleAssetByTag(i.assetTag)?.category ?? 'Other'))]
    .map((c) => ({ name: c, count: SAMPLE_INSPECTIONS.filter((i) => (sampleAssetByTag(i.assetTag)?.category ?? 'Other') === c).length }))
    .sort((a, b) => b.count - a.count),
  /** Inspections not completed that are due in the next 7 days (or overdue), soonest first. */
  inspUpcoming: SAMPLE_INSPECTIONS.filter((i) => i.status !== 'Completed' && i.dayOffset <= 7)
    .sort((a, b) => a.dayOffset - b.dayOffset).slice(0, 5)
    .map((i) => ({ ...i, due: sampleDay(i.dayOffset), priority: sampleAssetByTag(i.assetTag)?.criticality ?? 'Medium' })),
  inspDue7: SAMPLE_INSPECTIONS.filter((i) => i.status === 'Scheduled' && i.dayOffset <= 7).length,
  // groupings
  bySite: SAMPLE_SITES.map((s) => {
    const list = SAMPLE_ASSETS.filter((a) => a.siteId === s.id);
    return { name: s.name, city: s.city, total: list.length, issues: list.filter((a) => a.status === 'Under Maintenance' || a.status === 'In Repair').length };
  }),
  byCategory: [...new Set(SAMPLE_ASSETS.map((a) => a.category))]
    .map((c) => ({ name: c, count: SAMPLE_ASSETS.filter((a) => a.category === c).length }))
    .sort((a, b) => b.count - a.count),
  people: SAMPLE_PEOPLE,
};

/** Axis labels ("12 Dec") for `count` points ending today, `step` days apart. */
export const lastDays = (count: number, step: number): string[] =>
  Array.from({ length: count }, (_, i) => new Date(Date.now() - (count - 1 - i) * step * 86_400_000).toLocaleDateString('en-GB', { day: 'numeric', month: 'short' }));
/** Last 12 months, oldest first, ending with the current month. */
export const lastMonths = (count: number): string[] =>
  Array.from({ length: count }, (_, i) => new Date(new Date().getFullYear(), new Date().getMonth() - (count - 1 - i), 1).toLocaleDateString('en-GB', { month: 'short' }));
