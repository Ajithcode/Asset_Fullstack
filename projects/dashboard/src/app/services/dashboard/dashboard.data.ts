/**
 * Dashboard alert / asset shapes used by the overview boards. The static demo register was removed: every list is
 * empty until the Dashboard APIs feed the overviews, so the widgets show their empty states.
 */
import type { SampleAsset, SampleSite } from 'shared-ui';

export type NetworkStatus = 'Online' | 'Idle' | 'Offline' | 'Unknown';

/** A site (name, code, city, map colour, gateways, repeaters, zones). */
export type DemoSite = SampleSite;

/** An asset; `device` is the IoT tag, null when the asset has no tracker. */
export type DemoAsset = SampleAsset;

export const DEMO_SITES: DemoSite[] = [];

export const DEMO_ASSETS: DemoAsset[] = [];

export const siteOf = (a: DemoAsset): DemoSite | undefined => DEMO_SITES.find((s) => s.id === a.siteId);
export const locationPath = (a: DemoAsset) => [siteOf(a)?.name, a.building, a.floor, a.zone, a.room].filter(Boolean).join(' / ');
export const networkOf = (a: DemoAsset): NetworkStatus => a.device?.network ?? 'Unknown';

// ===== IoT alerts =====

export type DemoAlertSeverity = 'Critical' | 'Warning' | 'Info';
export type DemoAlertStatus = 'Open' | 'Acknowledged' | 'In Progress' | 'Resolved';
export interface DemoAlert {
  id: string;
  /** yyyy-MM-ddTHH:mm, local time */
  at: string;
  tag: string;
  event: string;
  severity: DemoAlertSeverity;
  status: DemoAlertStatus;
}

export const DEMO_ALERTS: DemoAlert[] = [];

/** Alerts raised in the last `days` days (empty until an alerts API is connected). */
export function demoAlertsSince(_days: number): DemoAlert[] {
  return [];
}

/** ISO date-time the asset's tag last reported; null when unknown. */
export function demoLastSeenIso(_a: DemoAsset): string | null {
  return null;
}
