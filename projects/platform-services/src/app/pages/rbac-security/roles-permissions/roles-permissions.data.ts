/** Design figures for the Roles & Permissions screen; roles and the permission catalogue live in ../rbac-common.data.ts */

export const ROLE_KPIS = {
  totalRoles: 24,
  activeRoles: 22,
  inactiveRoles: 2,
  roleAssignments: 1248,
  permissionItems: 586,
  securedModules: 24
};

export const ROLES_PAGE_SIZE = 7;
export const ROLE_TABS = ['Permissions', 'Module Access', 'Data Access', 'Action Rights', 'Field Rules', 'User Assignments'] as const;
export type RoleTab = (typeof ROLE_TABS)[number];

export const ORG_SCOPES = ['All Sites', 'Assigned Sites', 'Own Site Only'];
export const DATA_SCOPES = ['All Data', 'Operational Data', 'Maintenance Data', 'Financial Data', 'HR Data', 'Inventory Data', 'Non-confidential Data', 'Own Records'];
export const IP_RESTRICTIONS = ['Not Configured', 'Office network only', 'Office network + VPN'];
export const TIME_ACCESS = ['24 × 7', 'Business hours', 'Shift hours only'];

/** Special rights outside the module × action matrix */
export const ACTION_RIGHTS = [
  { key: 'bulk-import', label: 'Bulk import records', note: 'Upload CSV/Excel files into any permitted module' },
  { key: 'override-approval', label: 'Override approvals', note: 'Approve on behalf of an absent approver' },
  { key: 'export-personal', label: 'Export personal data', note: 'Include personal fields in exports' },
  { key: 'reopen-closed', label: 'Re-open closed records', note: 'Re-open closed incidents, work orders and visits' },
  { key: 'emergency-unlock', label: 'Emergency door unlock', note: 'Trigger a site-wide door release' },
  { key: 'manage-watchlist', label: 'Manage visitor watch list', note: 'Add or remove people on the watch list' }
];
/** Rights granted by default per role id (others start empty) */
export const ROLE_RIGHTS: Record<string, string[]> = {
  R01: ACTION_RIGHTS.map((r) => r.key),
  R02: ['bulk-import', 'override-approval', 'reopen-closed'],
  R03: ['reopen-closed'],
  R05: ['emergency-unlock', 'manage-watchlist'],
  R08: ['bulk-import', 'export-personal']
};

export type FieldRuleMode = 'Visible' | 'Read-only' | 'Masked' | 'Hidden';
export const FIELD_RULE_MODES: FieldRuleMode[] = ['Visible', 'Read-only', 'Masked', 'Hidden'];
export interface FieldRule { field: string; module: string; mode: FieldRuleMode }
export const FIELD_RULES: FieldRule[] = [
  { field: 'Emirates ID Number', module: 'People & Identity Management', mode: 'Masked' },
  { field: 'Mobile Number', module: 'People & Identity Management', mode: 'Read-only' },
  { field: 'Basic Salary', module: 'People & Identity Management', mode: 'Hidden' },
  { field: 'Visitor Passport Number', module: 'Visitor Management', mode: 'Masked' },
  { field: 'Card Number', module: 'Physical Access Control', mode: 'Read-only' },
  { field: 'Overtime Hours', module: 'Time & Attendance', mode: 'Visible' }
];
