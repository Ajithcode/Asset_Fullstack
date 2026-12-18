export type GroupStatus = 'Active' | 'Inactive';

export interface UserGroup {
  id: string;
  name: string;
  users: number;
  status: GroupStatus;
  description: string;
}

export const PERMISSIONS = ['View / Read', 'Upload', 'Edit / Update', 'Approve / Reject', 'Delete', 'Manage Permissions'] as const;
export const SCOPES = ['All Documents', 'HR', 'Maintenance', 'Assets', 'Compliance', 'Projects'] as const;

/** matrix[permission][scope] */
export type Matrix = boolean[][];

export const KPI_SEED = { policies: 36, controlledFolders: 420, compliantAccess: 100 };

const g = (n: number, name: string, users: number, description = '', status: GroupStatus = 'Active'): UserGroup =>
  ({ id: `GRP-${String(n).padStart(3, '0')}`, name, users, status, description });

/** 24 groups, 1,248 users in total (first seven are the design's) */
export const SEED_GROUPS: UserGroup[] = [
  g(1, 'System Administrators', 8, 'Full control of the document repository'),
  g(2, 'Document Managers', 24, 'Manage folders, uploads and versions'),
  g(3, 'Approvers', 36, 'Approve or reject document versions'),
  g(4, 'HR Team', 72, 'HR policies and employee records'),
  g(5, 'Maintenance Team', 58, 'Maintenance SOPs, work orders and manuals'),
  g(6, 'Finance Team', 32, 'Financial statements and contracts'),
  g(7, 'Read Only Users', 810, 'View published documents'),
  g(8, 'Asset Managers', 18, 'Asset registers and datasheets'),
  g(9, 'Compliance Officers', 9, 'Certificates and audit evidence'),
  g(10, 'Project Engineers', 22, 'Project drawings and reports'),
  g(11, 'Inspectors', 14, 'Inspection checklists and reports'),
  g(12, 'Procurement Team', 12, 'Vendor and purchase documents'),
  g(13, 'Security Team', 16, 'Access control and visitor records'),
  g(14, 'Facility Managers', 11, 'Site and building documents'),
  g(15, 'HSE Team', 13, 'Safety plans, permits and training'),
  g(16, 'IT Administrators', 6, 'IT policies and system documents'),
  g(17, 'Contractors', 28, 'Restricted contractor access'),
  g(18, 'Auditors (External)', 5, 'Time-bound audit access', 'Inactive'),
  g(19, 'Legal Team', 4, 'Contracts and legal notices'),
  g(20, 'Store Keepers', 10, 'Inventory documents'),
  g(21, 'Supervisors', 15, 'Team documents and approvals'),
  g(22, 'Visitors Desk', 7, 'Visitor NDAs and passes'),
  g(23, 'Training Coordinators', 8, 'Training material'),
  g(24, 'Executive Management', 10, 'Board and management reports')
];

const row = (...v: number[]) => v.map(Boolean);
const fill = (perms: number[][]): Matrix => perms.map((r) => row(...r));
const viewOnly = (): Matrix => PERMISSIONS.map((_, p) => SCOPES.map(() => p === 0));

/** Seed matrices; groups not listed get view-only access */
export const SEED_MATRIX: Record<string, Matrix> = {
  'GRP-001': PERMISSIONS.map(() => SCOPES.map(() => true)),
  'GRP-002': fill([
    [1, 1, 1, 1, 1, 1],
    [1, 1, 1, 1, 0, 1],
    [1, 1, 1, 0, 0, 1],
    [0, 1, 1, 0, 1, 0],
    [0, 0, 0, 0, 0, 0],
    [1, 0, 0, 0, 0, 0]
  ]),
  'GRP-003': fill([[1, 1, 1, 1, 1, 1], [0, 0, 0, 0, 0, 0], [0, 0, 0, 0, 0, 0], [1, 1, 1, 1, 1, 1], [0, 0, 0, 0, 0, 0], [0, 0, 0, 0, 0, 0]]),
  'GRP-004': fill([[0, 1, 0, 0, 0, 0], [0, 1, 0, 0, 0, 0], [0, 1, 0, 0, 0, 0], [0, 0, 0, 0, 0, 0], [0, 0, 0, 0, 0, 0], [0, 0, 0, 0, 0, 0]]),
  'GRP-005': fill([[0, 0, 1, 1, 0, 0], [0, 0, 1, 1, 0, 0], [0, 0, 1, 0, 0, 0], [0, 0, 0, 0, 0, 0], [0, 0, 0, 0, 0, 0], [0, 0, 0, 0, 0, 0]]),
  'GRP-006': fill([[0, 0, 0, 0, 1, 1], [0, 0, 0, 0, 0, 1], [0, 0, 0, 0, 0, 0], [0, 0, 0, 0, 0, 0], [0, 0, 0, 0, 0, 0], [0, 0, 0, 0, 0, 0]])
};

export function matrixFor(id: string): Matrix {
  return (SEED_MATRIX[id] ?? viewOnly()).map((r) => [...r]);
}

export type ScopeKind = 'folder' | 'module' | 'group' | 'metadata';

export const SCOPE_KINDS: { key: ScopeKind; label: string }[] = [
  { key: 'folder', label: 'By Folder / Document Type' },
  { key: 'module', label: 'By Module' },
  { key: 'group', label: 'By User / Group' },
  { key: 'metadata', label: 'By Metadata (Tag / Category)' }
];

export const SCOPE_OPTIONS: Record<Exclude<ScopeKind, 'group'>, string[]> = {
  folder: ['Maintenance', 'SOPs', 'Work Orders', 'Policies', 'Assets', 'Inspection', 'Projects', 'Compliance & Certificates', 'Shared'],
  module: ['Asset360', 'People360', 'Maintenance', 'Inventory', 'Financial', 'Shared Platform Services'],
  metadata: ['Manual', 'Warranty', 'SOP', 'Policy', 'Certificate', 'Training', 'Template', 'Report']
};

export interface PolicyForm {
  name: string;
  description: string;
  appliesTo: string;
  status: GroupStatus;
  scopeKind: ScopeKind;
  scopes: string[];
}

export const INITIAL_POLICY: PolicyForm = {
  name: 'Maintenance Documents Access',
  description: 'Access policy for maintenance team documents with view, upload and edit permissions.',
  appliesTo: 'Maintenance Team',
  status: 'Active',
  scopeKind: 'folder',
  scopes: ['Maintenance', 'SOPs', 'Work Orders']
};

export const GROUPS_PER_PAGE = 7;
