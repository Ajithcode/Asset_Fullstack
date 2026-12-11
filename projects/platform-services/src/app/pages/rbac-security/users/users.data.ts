import { sampleDay } from 'shared-ui';
/** Design figures for the Users screen; row data lives in ../rbac-common.data.ts */

/** KPI headline figures from the design (the on-page rows are a sample of these) */
export const USER_KPIS = {
  total: 1248,
  active: 1196,
  inactive: 32,
  locked: 8,
  newLast30: 56,
  mfa: 1102
};

/** Accounts created on/after this date count as "new" (30 days before 1 Dec 2026) */
export const NEW_USER_CUTOFF = sampleDay(5);
export const USERS_PAGE_SIZE = 7;
export const USER_STATUSES = ['Active', 'Inactive', 'Locked'] as const;
export const DETAIL_TABS = ['Profile', 'Access & Roles', 'Security', 'Activity'] as const;
export type DetailTab = (typeof DETAIL_TABS)[number];

export const IMPORT_HEADERS = ['User Name', 'Full Name', 'Email', 'Department', 'Role'];
