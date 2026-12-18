/** Design headline figures minus what the seeded closure records contribute */
export const CLOSURE_KPI_BASE = { total: 307, closed: 246, pending: 33 };
export const AVG_CLOSURE_TIME = '3.8 days';
export const SLA_CLOSURE_RATE = '96.2%';
export const REOPENED = '6';
export const REOPENED_SHARE = '(2.4%)';

export type ClosureDetailTab = 'resolution' | 'approvals' | 'info' | 'history';
export const CLOSURE_DETAIL_TABS: { key: ClosureDetailTab; label: string }[] = [
  { key: 'resolution', label: 'Resolution & Verification' },
  { key: 'approvals', label: 'Approvals' },
  { key: 'info', label: 'Closure Info' },
  { key: 'history', label: 'History' }
];

/** Status filter: "To Close" = Ready to Close + Pending Closure (the design's default) */
export const CLOSURE_FILTERS = ['To Close', 'All', 'Ready to Close', 'Pending Closure', 'Closed'];

export const CLOSURE_WORKFLOW = [
  { label: 'Resolution', sub: 'Completed' },
  { label: 'Verify', sub: '(field/test evidence)' },
  { label: 'Approve', sub: '(owner / manager)' },
  { label: 'Close', sub: '(update & record)' }
];

export interface ResolutionForm {
  summary: string;
  method: string;
  verifiedBy: string;
  verifiedOn: string;
  remarks: string;
}
