import { sampleDay } from 'shared-ui';
export const PAGE_TITLE = 'Calendar Engine – Working Calendar';
export const PAGE_SUBTITLE = 'Define business working days, hours, shifts and exceptions for the organization, sites and teams.';

export const INNER_TABS = ['Working Days & Hours', 'Breaks', 'Applicability', 'Exceptions', 'Linked Shifts', 'Audit History'] as const;
export type InnerTab = (typeof INNER_TABS)[number];

/** The design opens on November 2026 with the 27th selected */
export const START_MONTH = { year: 2026, month0: 10 };
export const START_DAY = sampleDay(31);

export const LEGEND = [
  { cls: 'sw-working', label: 'Working Day' },
  { cls: 'sw-off', label: 'Non-Working Day (Weekend)' },
  { cls: 'sw-sel', label: 'Selected Day' },
  { cls: 'sw-holiday', label: 'Holiday' },
  { cls: 'sw-exception', label: 'Exception / Special Day' }
];

export const BREAK_DAYS = ['Daily', 'Mon – Fri', 'Mon – Thu', 'Mon – Sat', 'Fri', 'Sat – Sun'];
