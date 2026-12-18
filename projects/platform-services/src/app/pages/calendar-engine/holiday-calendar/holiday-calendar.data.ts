export const PAGE_TITLE = 'Calendar Engine – Holiday Calendar';
export const PAGE_SUBTITLE = 'Manage organizational, country and site-wise holidays, including public, optional and organizational holidays.';

export const BOTTOM_TABS = ['Applicability', 'Linked Calendars', 'Audit History'] as const;
export type BottomTab = (typeof BOTTOM_TABS)[number];

/** The design opens with Eid Al Adha (Day 1) selected */
export const START_HOLIDAY = 'HOL-0005';

/** Applicable To options besides the country-wide one */
export const APPLICABLE_SCOPES = ['Organization', 'Site', 'Department', 'Team'];

export const TYPE_PILL: Record<string, string> = { Public: 'pill--green', Organization: 'pill--purple', Optional: 'pill--amber' };
