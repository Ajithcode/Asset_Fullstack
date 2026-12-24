import { mockOnly, sampleDMY, sampleDay } from 'shared-ui';
/** Seed data shared by the RBAC & Security pages (users, roles, permission catalogues, audit entries). */
import {
  Box, Clock, DoorOpen, Eye, IdCard, LayoutGrid, Landmark, LucideIconData, ScanFace, Shield, ShieldUser, UserCog, Users, Wrench
} from 'lucide-angular';

export type UserStatus = 'Active' | 'Inactive' | 'Locked';
export type RoleStatus = 'Active' | 'Inactive';
/** Colour family of a role pill (see .rp--* in rbac-common.css) */
export type RoleTone = 'pink' | 'blue' | 'amber' | 'rose' | 'teal' | 'purple' | 'green' | 'grey';

export interface RbacUser {
  /** Server only: its id, and the roles held (codes and names) */
  id?: string;
  roleCodes?: string[];
  roleNames?: string[];
  username: string;
  fullName: string;
  email: string;
  department: string;
  role: string;
  status: UserStatus;
  lastLogin: string;
  designation: string;
  mobile: string;
  timeZone: string;
  created: string;
  /** ISO date the account was created (drives "New Users (Last 30 Days)") */
  createdOn: string;
  mfa: boolean;
  avatar: string;
}

/** Permission level used to fill a role's matrix row */
export type Level = 'full' | 'manage' | 'operate' | 'view' | 'viewExport' | 'none';

export interface RbacRole {
  id: string;
  name: string;
  description: string;
  users: number;
  status: RoleStatus;
  updated: string;
  tone: RoleTone;
  icon: LucideIconData;
  orgScope: string;
  dataScope: string;
  ipRestriction: string;
  timeAccess: string;
  /** Total granted permission items out of PERMISSION_ITEMS (design figure) */
  granted: number;
  /** One level per module, used for both permission matrices */
  levels: Level[];
}

export const PERMISSION_ITEMS = 586;
export const TIME_ZONES = ['(UTC+05:30) Pune, Mumbai', '(UTC+00:00) London'];
export const DEPARTMENTS = ['IT', 'Operations', 'Maintenance', 'HR', 'Finance', 'Security', 'Stores', 'Procurement'];

/** Stand-in while there are no roles (api mode), so pages that look a role up do not crash. */
export const NO_ROLE: RbacRole = {
  id: '', name: '', description: '', users: 0, status: 'Active', updated: '', tone: 'grey', icon: Shield,
  orgScope: '', dataScope: '', ipRestriction: '', timeAccess: '', granted: 0, levels: []
};

export const ROLES: RbacRole[] = mockOnly<RbacRole[]>(() => [
  { id: 'R01', name: 'System Admin', description: 'Full administrative access to every module, configuration and security setting.', users: 12, status: 'Active', updated: `${sampleDMY(-25)}, 09:10`, tone: 'pink', icon: UserCog,
    orgScope: 'All Sites', dataScope: 'All Data', ipRestriction: 'Office network only', timeAccess: '24 × 7', granted: 586, levels: ['full', 'full', 'full', 'full', 'full', 'full'] },
  { id: 'R02', name: 'Operations Manager', description: 'Oversees daily operations, approves requests and reviews performance.', users: 46, status: 'Active', updated: `${sampleDMY(-7)}, 14:28`, tone: 'blue', icon: Users,
    orgScope: 'All Sites', dataScope: 'Operational Data', ipRestriction: 'Not Configured', timeAccess: '24 × 7', granted: 214, levels: ['manage', 'full', 'full', 'manage', 'full', 'viewExport'] },
  { id: 'R03', name: 'Maintenance Lead', description: 'Plans and supervises maintenance work, technicians and spare parts.', users: 28, status: 'Active', updated: `${sampleDMY(-15)}, 11:05`, tone: 'amber', icon: Wrench,
    orgScope: 'Assigned Sites', dataScope: 'Maintenance Data', ipRestriction: 'Not Configured', timeAccess: '24 × 7', granted: 168, levels: ['view', 'view', 'none', 'manage', 'view', 'viewExport'] },
  { id: 'R04', name: 'Finance User', description: 'Works with costs, invoices, budgets and financial reports.', users: 18, status: 'Active', updated: `${sampleDMY(-19)}, 16:40`, tone: 'teal', icon: Landmark,
    orgScope: 'All Sites', dataScope: 'Financial Data', ipRestriction: 'Office network only', timeAccess: 'Business hours', granted: 96, levels: ['view', 'none', 'none', 'view', 'none', 'viewExport'] },
  { id: 'R05', name: 'Security Operator', description: 'Manages access control, visitor processing, monitoring and security operations.', users: 64, status: 'Active', updated: `${sampleDMY(-8)}, 14:22`, tone: 'purple', icon: ShieldUser,
    orgScope: 'All Sites', dataScope: 'Operational Data', ipRestriction: 'Not Configured', timeAccess: '24 × 7', granted: 42, levels: ['viewExport', 'operate', 'operate', 'manage', 'manage', 'viewExport'] },
  { id: 'R06', name: 'Inventory User', description: 'Handles stock, store issues, receipts and transfers.', users: 32, status: 'Active', updated: `${sampleDMY(-12)}, 10:12`, tone: 'green', icon: Box,
    orgScope: 'Assigned Sites', dataScope: 'Inventory Data', ipRestriction: 'Not Configured', timeAccess: 'Business hours', granted: 74, levels: ['view', 'none', 'none', 'none', 'none', 'viewExport'] },
  { id: 'R07', name: 'Viewer (Read Only)', description: 'Read-only access to dashboards and records.', users: 720, status: 'Active', updated: `${sampleDMY(-57)}, 08:00`, tone: 'grey', icon: Eye,
    orgScope: 'All Sites', dataScope: 'Non-confidential Data', ipRestriction: 'Not Configured', timeAccess: '24 × 7', granted: 62, levels: ['view', 'view', 'view', 'view', 'view', 'view'] },
  { id: 'R08', name: 'HR Admin', description: 'Maintains employee master data, credentials and attendance.', users: 9, status: 'Active', updated: `${sampleDMY(-22)}, 13:30`, tone: 'rose', icon: IdCard,
    orgScope: 'All Sites', dataScope: 'HR Data', ipRestriction: 'Office network only', timeAccess: 'Business hours', granted: 138, levels: ['full', 'none', 'view', 'full', 'none', 'viewExport'] },
  { id: 'R09', name: 'Store User', description: 'Legacy store role, replaced by Inventory User.', users: 0, status: 'Inactive', updated: `${sampleDMY(-7)}, 13:59`, tone: 'grey', icon: Box,
    orgScope: 'Assigned Sites', dataScope: 'Inventory Data', ipRestriction: 'Not Configured', timeAccess: 'Business hours', granted: 40, levels: ['none', 'none', 'none', 'none', 'none', 'view'] },
  { id: 'R10', name: 'Vendor Portal User', description: 'External vendor access to assigned work orders (disabled).', users: 0, status: 'Inactive', updated: `${sampleDMY(-30)}, 09:45`, tone: 'grey', icon: Users,
    orgScope: 'Assigned Sites', dataScope: 'Own Records', ipRestriction: 'Not Configured', timeAccess: 'Business hours', granted: 22, levels: ['none', 'none', 'none', 'none', 'none', 'view'] }
], []);

export function roleByName(name: string): RbacRole | undefined {
  return ROLES.find((r) => r.name === name);
}

export const USERS: RbacUser[] = mockOnly<RbacUser[]>(() => [
  { username: 'demo.admin', fullName: 'Demo Admin', email: 'demo.admin@example.com', department: 'IT', role: 'System Admin', status: 'Active', lastLogin: `${sampleDMY(-7)}, 10:32`, designation: 'Senior Solution Architect', mobile: '+91 50 123 4567', timeZone: TIME_ZONES[0], created: `${sampleDMY(-1061)}, 09:30`, createdOn: sampleDay(-1030), mfa: true, avatar: '#3b1fd6' },
  { username: 'isha.verma', fullName: 'Rohan Desai', email: 'isha.verma@example.com', department: 'Operations', role: 'Operations Manager', status: 'Active', lastLogin: `${sampleDMY(-7)}, 09:18`, designation: 'Operations Manager', mobile: '+91 50 234 7781', timeZone: TIME_ZONES[0], created: `${sampleDMY(-988)}, 11:02`, createdOn: sampleDay(-957), mfa: true, avatar: '#0ea5e9' },
  { username: 'rohan.desai', fullName: 'Isha Verma V', email: 'rohan.desai@example.com', department: 'Maintenance', role: 'Maintenance Lead', status: 'Active', lastLogin: `${sampleDMY(-8)}, 17:05`, designation: 'Maintenance Supervisor', mobile: '+91 55 410 2290', timeZone: TIME_ZONES[0], created: `${sampleDMY(-908)}, 08:45`, createdOn: sampleDay(-877), mfa: true, avatar: '#7c3aed' },
  { username: 'neha.kulkarni', fullName: 'Neha Kulkarni', email: 'neha.kulkarni@example.com', department: 'HR', role: 'HR Admin', status: 'Active', lastLogin: `${sampleDMY(-8)}, 14:22`, designation: 'HR Business Partner', mobile: '+91 52 778 1043', timeZone: TIME_ZONES[0], created: `${sampleDMY(-828)}, 10:15`, createdOn: sampleDay(-797), mfa: true, avatar: '#0891b2' },
  { username: 'gaurang.p', fullName: 'Neha Kulkarni P', email: 'gaurang.p@example.com', department: 'Finance', role: 'Finance User', status: 'Active', lastLogin: `${sampleDMY(-8)}, 11:47`, designation: 'Finance Analyst', mobile: '+91 50 661 2087', timeZone: TIME_ZONES[0], created: `${sampleDMY(-660)}, 09:00`, createdOn: sampleDay(-629), mfa: false, avatar: '#9333ea' },
  { username: 'kabir.shah', fullName: 'Nurull M', email: 'kabir.shah@example.com', department: 'Security', role: 'Security Operator', status: 'Locked', lastLogin: `${sampleDMY(-9)}, 16:20`, designation: 'Security Supervisor', mobile: '+91 56 309 4412', timeZone: TIME_ZONES[0], created: `${sampleDMY(-595)}, 07:30`, createdOn: sampleDay(-564), mfa: true, avatar: '#0ea5e9' },
  { username: 'prasad.l', fullName: 'Kabir Shah L', email: 'prasad.l@example.com', department: 'Stores', role: 'Inventory User', status: 'Inactive', lastLogin: `${sampleDMY(-17)}, 09:12`, designation: 'Store Keeper', mobile: '+91 50 902 3318', timeZone: TIME_ZONES[0], created: `${sampleDMY(-434)}, 12:10`, createdOn: sampleDay(-403), mfa: false, avatar: '#a21caf' },
  { username: 'ali.hassan', fullName: 'Rohan Desai', email: 'ali.hassan@example.com', department: 'Security', role: 'Security Operator', status: 'Active', lastLogin: `${sampleDMY(-7)}, 10:05`, designation: 'Security Officer', mobile: '+91 55 120 8834', timeZone: TIME_ZONES[0], created: `${sampleDMY(-15)}, 09:00`, createdOn: sampleDay(16), mfa: true, avatar: '#2563eb' },
  { username: 'nour.m', fullName: 'Nour M', email: 'nour.m@example.com', department: 'Operations', role: 'Security Operator', status: 'Active', lastLogin: `${sampleDMY(-7)}, 08:41`, designation: 'Control Room Operator', mobile: '+91 52 400 7719', timeZone: TIME_ZONES[0], created: `${sampleDMY(-9)}, 10:20`, createdOn: sampleDay(22), mfa: true, avatar: '#16a34a' },
  { username: 'ahmad.h', fullName: 'Ahmad H', email: 'ahmad.h@example.com', department: 'Stores', role: 'Inventory User', status: 'Active', lastLogin: `${sampleDMY(-7)}, 15:02`, designation: 'Store Assistant', mobile: '+91 50 377 5521', timeZone: TIME_ZONES[0], created: `${sampleDMY(-7)}, 14:15`, createdOn: sampleDay(24), mfa: false, avatar: '#d97706' },
  { username: 'fatima.r', fullName: 'Fatima R', email: 'fatima.r@example.com', department: 'Finance', role: 'Finance User', status: 'Active', lastLogin: `${sampleDMY(-9)}, 12:30`, designation: 'Accounts Payable Lead', mobile: '+91 56 812 0034', timeZone: TIME_ZONES[0], created: `${sampleDMY(-634)}, 09:40`, createdOn: sampleDay(-603), mfa: true, avatar: '#db2777' },
  { username: 'omar.s', fullName: 'Omar S', email: 'omar.s@example.com', department: 'Operations', role: 'Viewer (Read Only)', status: 'Active', lastLogin: `${sampleDMY(-10)}, 08:15`, designation: 'Shift Coordinator', mobile: '+966 55 230 1189', timeZone: TIME_ZONES[1], created: `${sampleDMY(-488)}, 13:05`, createdOn: sampleDay(-457), mfa: true, avatar: '#4f46e5' },
  { username: 'deepa.n', fullName: 'Deepa N', email: 'deepa.n@example.com', department: 'Maintenance', role: 'Maintenance Lead', status: 'Active', lastLogin: `${sampleDMY(-11)}, 18:22`, designation: 'Planning Engineer', mobile: '+91 50 554 8820', timeZone: TIME_ZONES[0], created: `${sampleDMY(-687)}, 08:00`, createdOn: sampleDay(-656), mfa: true, avatar: '#059669' },
  { username: 'kabir.s', fullName: 'Kabir S', email: 'kabir.s@example.com', department: 'Security', role: 'Security Operator', status: 'Active', lastLogin: `${sampleDMY(-7)}, 06:58`, designation: 'Patrol Officer', mobile: '+973 3612 4470', timeZone: TIME_ZONES[2], created: `${sampleDMY(-401)}, 07:45`, createdOn: sampleDay(-370), mfa: true, avatar: '#0284c7' }
], []);

/** Roles screen matrix: 6 modules × 6 actions */
export interface CatalogModule { name: string; icon: LucideIconData; subs?: string[] }

export const ROLE_ACTIONS = ['View', 'Create', 'Edit', 'Delete', 'Approve', 'Export'] as const;
export const ROLE_MODULES: CatalogModule[] = [
  { name: 'People & Identity Management', icon: Users },
  { name: 'Physical Access Control', icon: DoorOpen },
  { name: 'Visitor Management', icon: ScanFace },
  { name: 'Time & Attendance', icon: Clock },
  { name: 'Patrol & Guard Management', icon: Shield },
  { name: 'Reports & Dashboards', icon: LayoutGrid }
];

/** Module Access screen matrix: modules with sub-modules × 6 actions */
export const ACCESS_ACTIONS = ['View', 'Create', 'Edit', 'Delete', 'Configure', 'Approve'] as const;
export const ACCESS_MODULES: CatalogModule[] = [
  { name: 'People360 – People & Identity', icon: Box, subs: ['People Master', 'Biometric & Credentials'] },
  { name: 'Time & Attendance', icon: Box, subs: ['Shifts & Rosters', 'Attendance Logs'] },
  { name: 'Physical Access Control', icon: Box, subs: ['Access Zones', 'Door Controllers'] },
  { name: 'Visitor Management', icon: Box, subs: ['Visitor Registration', 'Visitor Passes'] },
  { name: 'Asset360 – Asset Management', icon: Box, subs: ['Asset Register', 'Asset Transfers'] },
  { name: 'Environment360 – Monitoring', icon: Box, subs: ['Sensors & Readings', 'Environment Alerts'] }
];

export type Matrix = boolean[][];

const B = (s: string) => s.split('').map((c) => c === '1');

/** Row of 6 flags for a permission level */
export function levelRow(level: Level): boolean[] {
  switch (level) {
    case 'full': return B('111111');
    case 'manage': return B('111001');
    case 'operate': return B('111011');
    case 'viewExport': return B('100001');
    case 'view': return B('100000');
    default: return B('000000');
  }
}

/** Design matrices for the Security Operator role (everything else is derived from levels) */
const SECURITY_OPERATOR_ROLE_MATRIX = ['100001', '111011', '111011', '101001', '111001', '100001'].map(B);
const SECURITY_OPERATOR_ACCESS: { row: string; subs: string[] }[] = [
  { row: '111010', subs: ['111000', '110010'] },
  { row: '111011', subs: ['111010', '100000'] },
  { row: '111011', subs: ['111011', '100010'] },
  { row: '111111', subs: ['111011', '110000'] },
  { row: '111010', subs: ['100000', '101000'] },
  { row: '100010', subs: ['100000', '100010'] }
];

export function roleMatrix(role: RbacRole): Matrix {
  if (role.id === 'R05') return SECURITY_OPERATOR_ROLE_MATRIX.map((r) => [...r]);
  return role.levels.map(levelRow);
}

/** Module Access matrix per role: one entry per module with its own row and its sub-module rows */
export interface AccessEntry { row: boolean[]; subs: boolean[][] }

export function accessMatrix(role: RbacRole): AccessEntry[] {
  if (role.id === 'R05') return SECURITY_OPERATOR_ACCESS.map((e) => ({ row: B(e.row), subs: e.subs.map(B) }));
  return ACCESS_MODULES.map((m, i) => {
    const level = role.levels[i] ?? 'none';
    // Configure is an admin-only right; swap the Export slot of the level pattern for it
    const row = levelRow(level).map((v, j) => (j === 4 ? level === 'full' : j === 5 ? level === 'full' || level === 'operate' : v));
    return { row, subs: (m.subs ?? []).map(() => [...row]) };
  });
}

export interface OrgSite { id?: string; name: string; checked: boolean }
export interface OrgGroup { name: string; open: boolean; sites: OrgSite[] }

export const ORG_TREE: OrgGroup[] = [
  { name: 'Demo Manufacturing Co.', open: true, sites: [
    { name: 'Riverside Plant', checked: true }, { name: 'Central Warehouse', checked: true }, { name: 'Tech Park Office', checked: false }
  ] }
];

export type AuditResult = 'Success' | 'Denied' | 'Failed';

export interface AuditEntry {
  id: string;
  /** Server only: its number, what changed, whom or what it is about, the browser */
  number?: number;
  changes?: { field: string; before: string | null; after: string | null }[];
  about?: string;
  agent?: string;
  /** ISO timestamp, local time */
  at: string;
  user: string;
  system?: boolean;
  action: string;
  module: string;
  details: string;
  ip: string;
  result: AuditResult;
}

export const AUDIT_LOGS: AuditEntry[] = mockOnly<AuditEntry[]>(() => [
  { id: 'AL-01', at: `${sampleDay(24)}T14:32`, user: 'demo.admin', action: 'Login', module: 'Authentication', details: 'User login successful (MFA)', ip: '10.20.30.14', result: 'Success' },
  { id: 'AL-02', at: `${sampleDay(24)}T14:28`, user: 'isha.verma', action: 'Update', module: 'Roles & Permissions', details: "Modified role 'Operations Manager' (added 3 permissions)", ip: '10.20.30.18', result: 'Success' },
  { id: 'AL-03', at: `${sampleDay(24)}T14:15`, user: 'neha.kulkarni', action: 'Create', module: 'Users', details: "Created new user 'ahmad.h' and assigned role 'Inventory User'", ip: '10.20.31.22', result: 'Success' },
  { id: 'AL-04', at: `${sampleDay(24)}T13:59`, user: 'rohan.desai', action: 'Delete', module: 'Module Access', details: "Removed access to 'Financial' module for role 'Store User'", ip: '10.20.30.17', result: 'Success' },
  { id: 'AL-05', at: `${sampleDay(24)}T13:41`, user: 'kabir.shah', action: 'Access Denied', module: 'Maintenance', details: "User attempted to access 'Maintenance' (insufficient permission)", ip: '10.20.32.10', result: 'Denied' },
  { id: 'AL-06', at: `${sampleDay(24)}T12:36`, user: 'system', system: true, action: 'Policy Change', module: 'Access Policy', details: 'Updated IP restriction policy for all users', ip: '-', result: 'Success' },
  { id: 'AL-07', at: `${sampleDay(24)}T11:20`, user: 'gaurang.p', action: 'Export', module: 'Reporting Engine', details: "Exported report 'Asset Utilization' (CSV)", ip: '10.20.30.25', result: 'Success' },
  { id: 'AL-08', at: `${sampleDay(24)}T10:05`, user: 'ali.hassan', action: 'Login Failed', module: 'Authentication', details: 'Invalid credentials (3rd attempt)', ip: '10.20.31.44', result: 'Failed' },
  { id: 'AL-09', at: `${sampleDay(24)}T09:18`, user: 'isha.verma', action: 'Login', module: 'Authentication', details: 'User login successful (MFA)', ip: '10.20.30.18', result: 'Success' },
  { id: 'AL-10', at: `${sampleDay(23)}T17:05`, user: 'rohan.desai', action: 'Login', module: 'Authentication', details: 'User login successful (MFA)', ip: '10.20.30.17', result: 'Success' },
  { id: 'AL-11', at: `${sampleDay(23)}T16:12`, user: 'demo.admin', action: 'Update', module: 'Security Settings', details: 'Session timeout changed from 60 to 30 minutes', ip: '10.20.30.14', result: 'Success' },
  { id: 'AL-12', at: `${sampleDay(23)}T14:22`, user: 'neha.kulkarni', action: 'Login', module: 'Authentication', details: 'User login successful (MFA)', ip: '10.20.31.22', result: 'Success' },
  { id: 'AL-13', at: `${sampleDay(23)}T14:22`, user: 'demo.admin', action: 'Update', module: 'Roles & Permissions', details: "Updated access scope for role 'Security Operator'", ip: '10.20.30.14', result: 'Success' },
  { id: 'AL-14', at: `${sampleDay(23)}T11:47`, user: 'gaurang.p', action: 'View', module: 'Financial', details: "Viewed 'Budget vs Actual' dashboard", ip: '10.20.30.25', result: 'Success' },
  { id: 'AL-15', at: `${sampleDay(22)}T16:20`, user: 'kabir.shah', action: 'Login Failed', module: 'Authentication', details: 'Account locked after 5 failed attempts', ip: '10.20.32.10', result: 'Failed' },
  { id: 'AL-16', at: `${sampleDay(22)}T10:20`, user: 'demo.admin', action: 'Create', module: 'Users', details: "Created new user 'nour.m' and assigned role 'Security Operator'", ip: '10.20.30.14', result: 'Success' },
  { id: 'AL-17', at: `${sampleDay(21)}T08:15`, user: 'omar.s', action: 'Login', module: 'Authentication', details: 'Login from new device (Pune)', ip: '10.40.12.8', result: 'Success' },
  { id: 'AL-18', at: `${sampleDay(19)}T19:44`, user: 'unknown', action: 'Access Denied', module: 'Authentication', details: 'Login attempt from blocked IP range', ip: '185.22.14.90', result: 'Denied' },
  { id: 'AL-19', at: `${sampleDay(16)}T09:00`, user: 'demo.admin', action: 'Create', module: 'Users', details: "Created new user 'ali.hassan' and assigned role 'Security Operator'", ip: '10.20.30.14', result: 'Success' },
  { id: 'AL-20', at: `${sampleDay(14)}T09:12`, user: 'prasad.l', action: 'Login', module: 'Authentication', details: 'User login successful', ip: '10.20.33.6', result: 'Success' },
  { id: 'AL-21', at: `${sampleDay(1)}T09:45`, user: 'demo.admin', action: 'Update', module: 'Roles & Permissions', details: "Deactivated role 'Vendor Portal User'", ip: '10.20.30.14', result: 'Success' },
  { id: 'AL-22', at: `${sampleDay(-13)}T15:30`, user: 'system', system: true, action: 'Policy Change', module: 'Security Settings', details: 'Audit log retention set to 365 days', ip: '-', result: 'Success' }
], []);

/** "20 Nov 2026, 14:32:18" */
export function auditTime(iso: string): string {
  const d = new Date(iso);
  const date = d.toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' });
  return `${date}, ${d.toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit', second: '2-digit' })}`;
}

/** Page buttons: [1, 2, 3, 4, 5, '…', 179] */
export function pageList(current: number, total: number): (number | '…')[] {
  if (total <= 7) return Array.from({ length: total }, (_, i) => i + 1);
  const start = Math.max(1, Math.min(current - 2, total - 5));
  const pages: (number | '…')[] = Array.from({ length: 5 }, (_, i) => start + i);
  if (start + 4 < total - 1) pages.push('…');
  pages.push(total);
  return pages;
}

/* ===== In-page tabs: Access Policy, Authentication, Security Settings ===== */

export type PolicyType = 'IP Restriction' | 'Time Access' | 'Data Scope' | 'Session' | 'Device';
/** `key`: its id at the server */
export interface PolicyRule { key?: string; id: string; name: string; type: PolicyType; appliesTo: string; effect: 'Allow' | 'Deny'; enabled: boolean }

export const POLICY_TYPES: PolicyType[] = ['IP Restriction', 'Time Access', 'Data Scope', 'Session', 'Device'];
export const POLICY_RULES: PolicyRule[] = mockOnly<PolicyRule[]>(() => [
  { id: 'PR-01', name: 'Office network only for admins', type: 'IP Restriction', appliesTo: 'System Admin', effect: 'Allow', enabled: true },
  { id: 'PR-02', name: 'Block access from outside GCC', type: 'IP Restriction', appliesTo: 'All Roles', effect: 'Deny', enabled: true },
  { id: 'PR-03', name: 'Finance access in business hours', type: 'Time Access', appliesTo: 'Finance User', effect: 'Allow', enabled: true },
  { id: 'PR-04', name: 'Restrict salary fields to HR', type: 'Data Scope', appliesTo: 'HR Admin', effect: 'Allow', enabled: true },
  { id: 'PR-05', name: 'Single active session per user', type: 'Session', appliesTo: 'All Roles', effect: 'Allow', enabled: false },
  { id: 'PR-06', name: 'Approve new devices before use', type: 'Device', appliesTo: 'Security Operator', effect: 'Deny', enabled: true },
  { id: 'PR-07', name: 'Viewer cannot export personal data', type: 'Data Scope', appliesTo: 'Viewer (Read Only)', effect: 'Deny', enabled: true }
], []);

export interface AuthSettings {
  mfaRequired: boolean;
  authenticatorApp: boolean;
  smsOtp: boolean;
  emailOtp: boolean;
  biometric: boolean;
  sso: string;
  sessionTimeout: number;
  minLength: number;
  complexity: boolean;
  expiryDays: number;
  lockoutAttempts: number;
  lockoutMinutes: number;
}

export const SSO_PROVIDERS = ['None', 'Microsoft Entra ID', 'Okta', 'Google Workspace'];
export const AUTH_SETTINGS: AuthSettings = {
  mfaRequired: true, authenticatorApp: true, smsOtp: true, emailOtp: false, biometric: false, sso: 'Microsoft Entra ID',
  sessionTimeout: 30, minLength: 12, complexity: true, expiryDays: 90, lockoutAttempts: 5, lockoutMinutes: 15
};

export interface SecuritySettings {
  allowlist: string[];
  approveNewDevices: boolean;
  notifyPrivilegeChange: boolean;
  maskPersonalData: boolean;
  concurrentSessions: number;
  retentionDays: string;
}

export const RETENTION_OPTIONS = ['90', '180', '365', '730', '2555'];
export const SECURITY_SETTINGS: SecuritySettings = {
  allowlist: ['10.20.0.0/16', '10.40.12.0/24', '192.168.10.0/24'],
  approveNewDevices: true, notifyPrivilegeChange: true, maskPersonalData: true, concurrentSessions: 2, retentionDays: '365'
};
