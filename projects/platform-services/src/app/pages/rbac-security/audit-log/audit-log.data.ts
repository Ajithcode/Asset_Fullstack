import { sampleDay } from 'shared-ui';
/** Design figures for the Audit Logs screen; log rows live in ../rbac-common.data.ts */

export const AUDIT_KPIS = {
  total: 1248560,
  success: 1213402,
  successPct: '97.3%',
  failed: 35158,
  failedPct: '2.7%',
  uniqueUsers: 642,
  adminActions: 5432,
  securityEvents: 428
};

export const LOG_INSIGHTS = { total: 182560, change: '12%', successPct: '97.3%', success: 177612, failed: 4948 };

export const TOP_ACTIVITIES = [
  { label: 'Login', pct: 38.2 },
  { label: 'View', pct: 24.6 },
  { label: 'Update', pct: 14.1 },
  { label: 'Create', pct: 9.8 },
  { label: 'Delete', pct: 6.1 }
];

export type SecurityEventKey = 'failed' | 'denied' | 'privilege' | 'device';
export const SECURITY_EVENTS: { key: SecurityEventKey; count: number; label: string; tone: 'red' | 'amber' | 'blue' }[] = [
  { key: 'failed', count: 5, label: 'Multiple failed logins', tone: 'amber' },
  { key: 'denied', count: 3, label: 'Access policy violations', tone: 'amber' },
  { key: 'privilege', count: 4, label: 'Privilege changes (role/permission)', tone: 'amber' },
  { key: 'device', count: 2, label: 'New device / IP access', tone: 'blue' }
];

export const TIME_RANGES = [
  { value: 'all', label: 'All Time', days: 0 },
  { value: 'today', label: 'Today', days: 1 },
  { value: '7d', label: 'Last 7 Days', days: 7 },
  { value: '30d', label: 'Last 30 Days', days: 30 }
];
/** Ranges count back from the newest log entry (the sample data ends on 20 Nov 2026) */
export const LOG_AS_OF = `${sampleDay(24)}T23:59`;
export const LOG_PAGE_SIZE = 8;

export interface RetentionPolicy { days: string; archive: boolean; archiveAfter: number }
export const RETENTION: RetentionPolicy = { days: '365', archive: true, archiveAfter: 90 };
export const RETENTION_DAYS = ['90', '180', '365', '730', '2555'];
