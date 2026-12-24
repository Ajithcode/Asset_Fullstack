import type { SampleAsset, SampleSite, SampleWorkOrder } from 'shared-ui';
import { Filters } from '../../../ov/board/board.model';
import { FIG, lastDays } from '../../figures';

export { FIG, assetLabel, fmtDate, inr, n, p } from '../../figures';

/** X-axis labels of the 30-day trend charts */
export const DAYS = lastDays(10, 3);

/** Banner filters: period, site / scope select and Refresh */
export function bannerFilters(siteIcon: 'pin' | 'user', siteOptions: string[], siteLabel?: string): Filters {
  return { period: 'Last 30 Days', siteIcon, siteOptions, siteLabel, refresh: true };
}

export const ALL_SITES = ['All Sites', ...FIG.sites];

const r1 = (v: number) => Math.round(v * 10) / 10;

/** Sources of the role boards. Empty until the dashboard APIs are connected (no sample data). */
export const ASSETS: SampleAsset[] = [];
export const SITES: SampleSite[] = [];
export const WORK_ORDERS: SampleWorkOrder[] = [];

/** Per-site figures. */
export function siteStats(siteId: string) {
  const assets = ASSETS.filter((a) => a.siteId === siteId);
  const live = assets.filter((a) => a.status !== 'Disposed');
  const wos = WORK_ORDERS.filter((w) => ASSETS.find((a) => a.tag === w.assetTag)?.siteId === siteId);
  const open = wos.filter((w) => w.status !== 'Completed');
  const active = assets.filter((a) => a.status === 'Active');
  return {
    assets: assets.length,
    live,
    wos,
    open: open.length,
    pmDue: open.filter((w) => w.kind === 'Preventive').length,
    overdue: wos.filter((w) => w.overdue).length,
    util: r1(active.reduce((t, a) => t + a.utilization, 0) / (active.length || 1)),
    health: r1(live.reduce((t, a) => t + a.health, 0) / (live.length || 1)),
    issues: assets.filter((a) => a.status === 'Under Maintenance' || a.status === 'In Repair').length,
  };
}

/** Technicians with their work orders (assigned / completed), most first. */
export function technicianRows() {
  return [...new Set(WORK_ORDERS.map((w) => w.assignee))]
    .map((name) => {
      const mine = WORK_ORDERS.filter((w) => w.assignee === name);
      return { name, assigned: mine.length, completed: mine.filter((w) => w.status === 'Completed').length, wos: mine };
    })
    .sort((a, b) => b.assigned - a.assigned);
}

export const initialsOf = (name: string): string => name.split(/\s+/).map((x) => x[0]).join('').slice(0, 2).toUpperCase();
export const PEOPLE = FIG.people;
export const pct1 = (a: number, b: number): number => (b ? r1((a / b) * 100) : 0);
