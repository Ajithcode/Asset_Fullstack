import { HttpClient } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { ShieldUser } from 'lucide-angular';
import { Observable } from 'rxjs';
import { isMockMode } from 'shared-ui';
import { Toast, dateTimeLabel } from '../../kit';
import { platformApi, platformError } from '../../shared/platform-api';
import { AuditEntry, AuditResult, Matrix, RbacRole, RbacUser, RoleStatus, RoleTone, UserStatus } from './rbac-common.data';

export const RBAC_API = platformApi('rbac-engine');

/* ===== What the server answers ===== */

export interface ApiPage<T> { items: T[]; total: number; page: number; pageSize: number }

export interface ApiUserRow {
  id: string;
  userName: string;
  fullName: string;
  email: string;
  department: string | null;
  designation: string | null;
  phone: string | null;
  timeZone: string | null;
  roleCodes: string[];
  roleNames: string[];
  status: string | null;
  mfaRequired: boolean;
  lastLoginAt: string | null;
  createdAt: string | null;
}

/** The whole user: saving sends all of it, so what the form doesn't show is sent as it was */
export interface ApiUser {
  id: string;
  userName: string;
  fullName: string;
  email: string;
  phone: string | null;
  department: string | null;
  jobTitle: string | null;
  externalRef: string | null;
  status: string | null;
  roleCodes: string[];
  siteIds: string[];
  allSites: boolean;
  validFrom: string | null;
  validUntil: string | null;
  mfaRequired: boolean;
  timeZone: string | null;
  lastLoginAt: string | null;
  createdAt: string | null;
  sessionsEndedAt: string | null;
}

export interface ApiScope { organizationScope: string; siteIds: string[]; dataScope: string; ipRestriction: string; timeAccess: string }
export interface ApiHeldRole { id: string; code: string; name: string; status: string; fullAccess: boolean; accessScope: ApiScope }
export interface ApiDevice {
  id: string; userAgent: string | null; ipAddresses: string[]; firstSeenAt: string; lastSeenAt: string; approved: boolean; approvedBy: string | null; canApprove: boolean;
}
export interface ApiUserDetail { user: ApiUser; roles: ApiHeldRole[]; invitation: string | null; devices: ApiDevice[]; blocked: string | null }
export interface ApiUserSummary { total: number; active: number; inactive: number; locked: number; pendingInvitations: number; mfaRequired: number; newLast30Days: number }
export interface ApiUserOptions {
  departments: string[];
  roles: { code: string; name: string; conflictingRoleCodes: string[] }[];
  timeZones: { id: string; name: string }[];
  defaultTimeZone: string;
}
/** actions: each action allowed with its scope */
export interface ApiEffective { moduleKey: string; moduleName: string; enabled: boolean; actions: Record<string, string>; fullAccess: boolean }
export interface ApiBulk { succeeded: number; failed: number; results: { id: string; ok: boolean; message: string | null; userName: string | null }[] }

export interface ApiRoleRow {
  id: string;
  code: string;
  name: string;
  description: string | null;
  status: string;
  isSystem: boolean;
  fullAccess: boolean;
  users: number;
  permissions: { granted: number; total: number };
  updatedAt: string | null;
}

/** mode: Always, BusinessHours or Custom; days: 0 (Sunday) to 6 */
export interface ApiHours { mode: string; days: number[]; start: string | null; end: string | null; timeZone: string | null }
export interface ApiDataAccess { organizationScope: string; siteIds: string[]; dataScope: string; ipRanges: string[]; timeAccess: ApiHours }
export interface ApiRole { id: string; code: string; name: string; description: string | null; status: string; isSystem: boolean; fullAccess: boolean; dataAccess: ApiDataAccess | null }
export interface ApiRoleDetail { role: ApiRole; users: number; permissions: { granted: number; total: number }; lastUpdated: string | null; accessScope: ApiScope }

interface ApiSite { id: string; code: string | null; name: string }
export interface ApiSiteGroup { id: string | null; name: string; sites: ApiSite[] }

export interface ApiAuditRow {
  id: string;
  sequence: number;
  timestamp: string;
  user: string;
  actorIsService: boolean;
  action: string;
  outcome: string;
  area: string;
  entityName: string | null;
  details: string | null;
  changes: { field: string; before: string | null; after: string | null }[] | null;
  ipAddress: string | null;
  userAgent: string | null;
}

/* ===== Texts ===== */

export const when = (iso: string | null | undefined): string => (iso ? dateTimeLabel(new Date(iso)) : '–');

/** "LoginFailed" → "Login Failed" */
export const words = (action: string): string => action.replace(/([a-z])([A-Z])/g, '$1 $2').replace(/^Mfa\b/, 'MFA');

const AVATARS = ['#3b1fd6', '#0ea5e9', '#7c3aed', '#0891b2', '#9333ea', '#16a34a', '#d97706', '#db2777'];
const TONES: RoleTone[] = ['blue', 'amber', 'rose', 'teal', 'purple', 'green', 'pink'];
/** The same name always gets the same colour */
const pick = <T>(of: T[], name: string): T => of[[...name].reduce((n, c) => (n * 31 + c.charCodeAt(0)) >>> 0, 7) % of.length];
export const avatarOf = (name: string): string => pick(AVATARS, name);
export const toneOf = (name: string): RoleTone => pick(TONES, name);

export const ORG_SCOPE_NAMES: Record<string, string> = { AllSites: 'All Sites', AssignedSites: "Each user's assigned sites", SpecificSites: 'Specific Sites' };
export const DATA_SCOPE_NAMES: Record<string, string> = {
  AllData: 'All Data', OperationalData: 'Operational Data', MaintenanceData: 'Maintenance Data', FinancialData: 'Financial Data', HrData: 'HR Data', InventoryData: 'Inventory Data',
  PersonalData: 'Personal Data', NonConfidentialData: 'Non-confidential Data', OwnData: 'Own Records'
};
export const HOURS_NAMES: Record<string, string> = { Always: '24 × 7', BusinessHours: 'Business hours', Custom: 'Chosen days and hours' };

export const orgScopeText = (scope: string, siteIds: string[]): string =>
  scope === 'SpecificSites' ? `${siteIds.length} site${siteIds.length === 1 ? '' : 's'}` : ORG_SCOPE_NAMES[scope] ?? scope;

/** "10.0.0.0/8, 192.168.1.5" → its parts */
export const parts = (text: string): string[] => text.split(/[\s,;]+/).filter(Boolean);

/** "2 users assigned; 1 refused – ann: …" */
export const bulkText = (r: ApiBulk, did: string): string => {
  const no = r.results.find((x) => !x.ok);
  return `${r.succeeded} user${r.succeeded === 1 ? '' : 's'} ${did}` + (no ? `; ${r.failed} refused – ${no.userName ? `${no.userName}: ` : ''}${no.message ?? 'not possible'}` : '');
};

/* ===== Server rows as the pages show them ===== */

export function toUser(u: ApiUserRow): RbacUser {
  return {
    id: u.id, username: u.userName, fullName: u.fullName, email: u.email, department: u.department ?? '–', role: u.roleNames.join(', '), roleCodes: u.roleCodes, roleNames: u.roleNames,
    status: (u.status ?? 'Active') as UserStatus, lastLogin: when(u.lastLoginAt), designation: u.designation ?? '', mobile: u.phone ?? '', timeZone: u.timeZone ?? '–', created: when(u.createdAt),
    createdOn: u.createdAt ?? '', mfa: u.mfaRequired, avatar: avatarOf(u.userName)
  };
}

export function toRole(r: ApiRoleRow): RbacRole {
  return {
    id: r.id, name: r.name, description: r.description ?? '', users: r.users, status: r.status as RoleStatus, updated: when(r.updatedAt), tone: toneOf(r.name), icon: ShieldUser,
    orgScope: '–', dataScope: '–', ipRestriction: '–', timeAccess: '–', granted: r.permissions.granted, levels: []
  };
}

export function toEntry(a: ApiAuditRow): AuditEntry {
  const changes = a.changes ?? [];
  return {
    id: a.id, number: a.sequence, at: a.timestamp, user: a.user, system: a.actorIsService, action: words(a.action), module: a.area,
    details: a.details ?? [a.entityName, changes.length ? `changed ${changes.slice(0, 3).map((c) => words(c.field)).join(', ')}${changes.length > 3 ? ' …' : ''}` : ''].filter(Boolean).join(': ') ?? '',
    ip: a.ipAddress ?? '-', result: a.outcome as AuditResult, changes, about: a.entityName ?? undefined, agent: a.userAgent ?? undefined
  };
}

/* ===== Permission grids ===== */

/** A module, or a sub-module (`parent`) under it; `available`: which columns it has */
export interface GridRow { key: string; name: string; parent: string | null; available: boolean[] }

/** Sets a cell; a module's cell sets those of its sub-modules too */
export function setCell(rows: GridRow[], matrix: Matrix, row: number, col: number, on: boolean): Matrix {
  return matrix.map((cells, i) => (i === row || rows[i].parent === rows[row].key) && rows[i].available[col] ? cells.map((v, c) => (c === col ? on : v)) : cells);
}

/** The rows to send: those changed, and every sub-module of a changed module (otherwise it would follow the module) */
export function rowsToSend(rows: GridRow[], saved: Matrix, draft: Matrix): number[] {
  const changed = rows.map((_, i) => JSON.stringify(saved[i]) !== JSON.stringify(draft[i]));
  const parents = new Set(rows.filter((r, i) => !r.parent && changed[i]).map((r) => r.key));
  return rows.map((_, i) => i).filter((i) => changed[i] || parents.has(rows[i].parent ?? ''));
}

/**
 * Reading from and saving to the server for the RBAC & Security pages (api mode). Mock mode doesn't use it: the pages
 * then change their sample data themselves.
 */
@Injectable({ providedIn: 'root' })
export class RbacStore {
  readonly http = inject(HttpClient);
  private readonly toast = inject(Toast);
  readonly api = !isMockMode();

  /** Every role, for lists */
  readonly roles = signal<ApiRoleRow[]>([]);
  readonly sites = signal<ApiSiteGroup[]>([]);
  readonly saving = signal(false);
  private readonly reading = signal<Record<string, number>>({});
  private readonly errors = signal<Record<string, string>>({});
  private reads = 0;

  emptyText(key: string, none: string): string {
    return this.errors()[key] ?? (this.reading()[key] ? 'Loading…' : none);
  }

  /** A later read of the same `key` replaces this one */
  read<T>(key: string, path: string, ok: (value: T) => void, params: Record<string, string | number | boolean> = {}): void {
    if (!this.api || typeof window === 'undefined') return;
    const mine = ++this.reads;
    this.reading.update((r) => ({ ...r, [key]: mine }));
    const last = () => this.reading()[key] === mine;
    const done = (error?: string) => {
      this.reading.update((r) => ({ ...r, [key]: 0 }));
      this.errors.update(({ [key]: _, ...rest }) => (error ? { ...rest, [key]: error } : rest));
    };
    this.http.get<T>(`${RBAC_API}/${path}`, { params }).subscribe({
      next: (value) => { if (last()) { done(); ok(value); } },
      error: (e) => { if (last()) { done(platformError(e)); this.toast.show(platformError(e)); } }
    });
  }

  /** One change at a time. `ok` when it was saved; `again` (reading what it touches) also after a refusal. */
  save<T>(call: Observable<T>, ok: (value: T) => void, again?: () => void): void {
    if (this.saving()) { this.toast.show('Still saving the last change – try again in a moment'); again?.(); return; }
    this.saving.set(true);
    call.subscribe({
      next: (value) => { this.saving.set(false); ok(value); again?.(); },
      error: (e) => { this.saving.set(false); this.toast.show(platformError(e)); again?.(); }
    });
  }

  post<T>(path: string, body: unknown = {}): Observable<T> { return this.http.post<T>(`${RBAC_API}/${path}`, body); }
  put<T>(path: string, body: unknown): Observable<T> { return this.http.put<T>(`${RBAC_API}/${path}`, body); }
  remove<T = unknown>(path: string): Observable<T> { return this.http.delete<T>(`${RBAC_API}/${path}`); }

  /** Downloads a file the server makes */
  file(path: string, name: string, params: Record<string, string | number | boolean>): void {
    if (this.saving()) { this.toast.show('Still working on the last change – try again in a moment'); return; }
    this.saving.set(true);
    this.http.get(`${RBAC_API}/${path}`, { params, responseType: 'blob' }).subscribe({
      next: (blob) => {
        this.saving.set(false);
        const link = URL.createObjectURL(blob);
        const a = document.createElement('a');
        a.href = link;
        a.download = name;
        a.click();
        URL.revokeObjectURL(link);
        this.toast.show(`${name} downloaded`);
      },
      error: (e) => { this.saving.set(false); this.toast.show(platformError(e)); }
    });
  }

  readRoles(ok?: (roles: ApiRoleRow[]) => void): void {
    this.read<ApiPage<ApiRoleRow>>('all-roles', 'roles', (p) => { this.roles.set(p.items); ok?.(p.items); }, { pageSize: 500 });
  }

  readSites(): void { this.read<ApiSiteGroup[]>('sites', 'access/sites', (s) => this.sites.set(s)); }

  siteName(id: string): string { return this.sites().flatMap((g) => g.sites).find((s) => s.id === id)?.name ?? 'Unknown site'; }
}
