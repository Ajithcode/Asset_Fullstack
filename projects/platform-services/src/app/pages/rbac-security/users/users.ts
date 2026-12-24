import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { FormsModule } from '@angular/forms';
import {
  Briefcase, Building2, Calendar, ChevronLeft, ChevronRight, CircleCheck, CirclePause, Clock, Download, EllipsisVertical, Globe, KeyRound, Lock,
  LucideAngularModule, Pencil, Phone, Plus, Search, ShieldUser, Upload, User, UserPlus, Users, X
} from 'lucide-angular';
import { Kpi, MkKpis, MkPageHead, MkToast, Toast, dateTimeLabel, downloadCsv, initials, num, pct } from '../../../kit';
import { parseCsv } from '../../checklist-engine/checklist-common';
import { RbacExtra, RbacSitePicker, RbacTab, RbacTabs, isInPageTab } from '../rbac-common';
import {
  AUDIT_LOGS, DEPARTMENTS, RbacUser, ROLES, ROLE_MODULES, TIME_ZONES, USERS, UserStatus, auditTime, pageList, roleByName
} from '../rbac-common.data';
import {
  ApiAuditRow, ApiBulk, ApiDevice, ApiEffective, ApiHeldRole, ApiPage, ApiUser, ApiUserDetail, ApiUserOptions, ApiUserRow, ApiUserSummary, DATA_SCOPE_NAMES, RbacStore, bulkText, orgScopeText,
  toEntry, toUser, toneOf, when, words
} from '../rbac-store';
import { DETAIL_TABS, DetailTab, IMPORT_HEADERS, NEW_USER_CUTOFF, USERS_PAGE_SIZE, USER_KPIS, USER_STATUSES } from './users.data';

interface UserForm {
  username: string;
  fullName: string;
  email: string;
  department: string;
  role: string;
  designation: string;
  mobile: string;
  timeZone: string;
  mfa: boolean;
  sendInvite: boolean;
  /** api mode: every role held, and the sites (all, or those chosen) */
  roleCodes: string[];
  allSites: boolean;
  siteIds: string[];
}

/** api mode: users of a file waiting for a yes, and users to lock, for whom a reason is asked */
interface ImportFile { name: string; rows: { userName: string; fullName: string; email: string; department: string; role: string }[]; invite: boolean }
interface Locking { ids: string[]; label: string; detail: boolean }

const AVATAR_COLORS = ['#3b1fd6', '#0ea5e9', '#7c3aed', '#0891b2', '#9333ea', '#16a34a', '#d97706', '#db2777'];

const countBy = (rows: RbacUser[], test: (u: RbacUser) => boolean) => rows.filter(test).length;
const isNew = (u: RbacUser) => u.createdOn >= NEW_USER_CUTOFF;

// KPI baselines: design figure minus what the seed rows contribute, so edits on the page move the KPIs
const BASE = {
  total: USER_KPIS.total - USERS.length,
  active: USER_KPIS.active - countBy(USERS, (u) => u.status === 'Active'),
  inactive: USER_KPIS.inactive - countBy(USERS, (u) => u.status === 'Inactive'),
  locked: USER_KPIS.locked - countBy(USERS, (u) => u.status === 'Locked'),
  newLast30: USER_KPIS.newLast30 - countBy(USERS, isNew),
  mfa: USER_KPIS.mfa - countBy(USERS, (u) => u.mfa)
};

@Component({
  selector: 'sps-rbac-security-users',
  standalone: true,
  imports: [FormsModule, NgTemplateOutlet, LucideAngularModule, MkPageHead, MkKpis, MkToast, RbacTabs, RbacExtra, RbacSitePicker],
  templateUrl: './users.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../rbac-common.css', './users.css'],
  host: { '(document:click)': 'menuFor.set(null)' }
})
export class UsersPage {
  private readonly toast = inject(Toast);
  protected readonly store = inject(RbacStore);
  protected readonly api = this.store.api;
  protected readonly I = {
    ShieldUser, Users, Plus, Upload, Download, Search, EllipsisVertical, Pencil, CircleCheck, CirclePause, Lock, ChevronLeft, ChevronRight, X,
    User, Building2, Briefcase, Phone, Globe, Calendar, Clock, KeyRound, UserPlus
  };
  protected readonly crumbs = [
    { label: 'Shared Platform Services', link: '/platform-services' },
    { label: 'RBAC & Security', link: '/platform-services/rbac-security' },
    { label: 'Users' }
  ];

  protected readonly tab = signal<RbacTab>('users');
  protected readonly inPageTab = computed(() => {
    const t = this.tab();
    return isInPageTab(t) ? t : null;
  });
  protected onTab(t: RbacTab): void {
    this.tab.set(t);
  }

  protected readonly roles = ROLES;
  /** Roles to filter by and to choose from */
  protected readonly roleChoices = computed(() => this.api
    ? this.store.roles().map((r) => ({ value: r.code, name: r.name, inactive: r.status !== 'Active' })) : ROLES.map((r) => ({ value: r.name, name: r.name, inactive: r.status === 'Inactive' })));
  protected readonly roleModules = ROLE_MODULES;
  protected readonly departments = DEPARTMENTS;
  protected readonly timeZones = TIME_ZONES;
  protected readonly statuses = USER_STATUSES;
  protected readonly detailTabs = DETAIL_TABS;
  protected readonly initials = initials;
  protected readonly roleByName = roleByName;

  protected readonly users = signal<RbacUser[]>(this.api ? [] : USERS.map((u) => ({ ...u })));

  /* ----- api mode: what the server answered ----- */
  private readonly summary = signal<ApiUserSummary | null>(null);
  private readonly total = signal(0);
  private readonly shown = signal<RbacUser | null>(null);
  protected readonly detail = signal<ApiUserDetail | null>(null);
  protected readonly access = signal<ApiEffective[]>([]);
  private readonly recent = signal<{ items: ApiAuditRow[]; failedOrDenied30Days: number }>({ items: [], failedOrDenied30Days: 0 });
  protected readonly options = signal<ApiUserOptions>({ departments: [], roles: [], timeZones: [], defaultTimeZone: 'UTC' });
  /** Ids of the users seen, by user name (the checkboxes keep names) */
  private readonly ids = new Map<string, string>();

  constructor() {
    if (!this.api) return;
    this.store.readRoles();
    this.store.readSites();
    this.loadSummary();
    this.store.read<ApiUserOptions>('user-options', 'users/options', (o) => this.options.set(o));
    effect(() => {
      const query = { search: this.search().trim(), status: this.statusFilter(), role: this.roleFilter(), page: this.page(), pageSize: USERS_PAGE_SIZE, sort: 'full_name' };
      untracked(() => this.loadUsers(query));
    });
  }

  private filters(): Record<string, string> {
    return Object.fromEntries(Object.entries({ search: this.search().trim(), status: this.statusFilter(), role: this.roleFilter() }).filter(([, v]) => v));
  }

  private loadUsers(query: Record<string, string | number>): void {
    this.store.read<ApiPage<ApiUserRow>>('users', 'users', (p) => {
      p.items.forEach((u) => this.ids.set(u.userName, u.id));
      this.total.set(p.total);
      this.users.set(p.items.map(toUser));
      if (!p.items.length && p.total && this.page() > 1) this.page.set(this.pageCount());
      if (!this.shown() && this.users()[0]) this.select(this.users()[0]);
    }, Object.fromEntries(Object.entries(query).filter(([, v]) => v !== '')));
  }

  private loadSummary(): void {
    this.store.read<ApiUserSummary>('user-summary', 'users/summary', (s) => this.summary.set(s));
  }

  private loadDetail(id: string): void {
    this.store.read<ApiUserDetail>('user', `users/${id}`, (d) => {
      this.detail.set(d);
      this.shown.set(this.rowOf(d));
      this.rolesDraft.set(d.user.roleCodes);
    });
    this.store.read<{ modules: ApiEffective[] }>('user-access', `users/${id}/access`, (a) => this.access.set(a.modules));
    this.store.read<{ items: ApiAuditRow[]; failedOrDenied30Days: number }>('user-activity', `users/${id}/activity`, (a) => this.recent.set(a), { limit: 6 });
  }

  private rowOf(d: ApiUserDetail): RbacUser {
    const names = new Map(d.roles.map((r) => [r.code, r.name]));
    return toUser({ ...d.user, designation: d.user.jobTitle, roleNames: d.user.roleCodes.map((c) => names.get(c) ?? c) });
  }

  /** After a change: the list, the tiles and the user shown */
  private refresh(): void {
    this.loadUsers({ ...this.filters(), page: this.page(), pageSize: USERS_PAGE_SIZE, sort: 'full_name' });
    this.loadSummary();
    const id = this.shown()?.id;
    if (id) this.loadDetail(id);
  }

  protected readonly deviceName = (d: ApiDevice): string => d.userAgent ?? d.id;
  protected readonly when = when;
  protected readonly toneOf = toneOf;
  protected readonly rolesOf = (u: RbacUser): string[] => u.roleNames ?? [u.role];
  protected readonly scopeOf = (r: ApiHeldRole) => ({ sites: orgScopeText(r.accessScope.organizationScope, r.accessScope.siteIds), data: DATA_SCOPE_NAMES[r.accessScope.dataScope] ?? r.accessScope.dataScope });

  protected accessText(m: ApiEffective): string {
    if (!m.enabled) return 'Module switched off';
    if (m.fullAccess) return 'Full Access';
    return Object.keys(m.actions).map((a) => words(a.charAt(0).toUpperCase() + a.slice(1)).replace(/-/g, ' ')).join(', ') || 'No Access';
  }

  /* Several roles per user */
  protected readonly rolesDraft = signal<string[]>([]);
  protected readonly rolesChanged = computed(() => [...this.rolesDraft()].sort().join() !== [...(this.shown()?.roleCodes ?? [])].sort().join());
  protected readonly toggled = (list: string[], code: string): string[] => (list.includes(code) ? list.filter((c) => c !== code) : [...list, code]);

  protected saveRoles(u: RbacUser): void {
    this.store.save(this.store.put(`users/${u.id}/roles`, { roleCodes: this.rolesDraft() }), () => this.toast.show(`Roles of ${u.fullName} saved`), () => this.refresh());
  }

  /* Lock: with a reason */
  protected readonly locking = signal<Locking | null>(null);
  protected lockReason = '';

  protected askLock(ids: string[], label: string, detail: boolean): void {
    this.lockReason = '';
    this.locking.set({ ids, label, detail });
  }

  protected lock(): void {
    const l = this.locking();
    if (!l || !this.lockReason.trim()) return;
    this.locking.set(null);
    this.bulk(l.ids, 'Lock', 'locked', this.lockReason.trim());
  }

  private bulk(userIds: string[], action: string, did: string, remarks?: string): void {
    this.store.save(this.store.post<ApiBulk>('users/bulk', { userIds, action, remarks }), (r) => { this.toast.show(bulkText(r, did)); this.checked.set(new Set()); }, () => this.refresh());
  }

  protected device(u: RbacUser, d: ApiDevice, approve: boolean): void {
    const path = `users/${u.id}/devices/${encodeURIComponent(d.id)}`;
    this.store.save(approve ? this.store.post(`${path}/approve`) : this.store.remove(path), () => this.toast.show(approve ? 'Device approved' : 'Device removed'), () => this.refresh());
  }

  /* Import: shown before it is done */
  protected readonly importing = signal<ImportFile | null>(null);

  protected runImport(f: ImportFile): void {
    this.store.save(this.store.post<{ added: number; refused: number; results: { row: number; userName: string | null; ok: boolean; message: string | null }[] }>('users/import', {
      rows: f.rows, sendInvitation: f.invite
    }), (r) => {
      this.importing.set(null);
      const no = r.results.find((x) => !x.ok);
      this.page.set(1);
      this.toast.show(`${r.added} user(s) imported` + (no ? `; ${r.refused} refused – ${no.userName || `line ${no.row}`}: ${no.message}` : ''));
    }, () => this.refresh());
  }

  /* ----- KPIs ----- */
  protected readonly kpis = computed<Kpi[]>(() => {
    if (this.api) {
      const s = this.summary();
      const n = (v: number | undefined) => (v === undefined ? '—' : num(v));
      return [
        { label: 'Total Users', value: n(s?.total), icon: Users, tone: 'purple' }, { label: 'Active Users', value: n(s?.active), icon: CircleCheck, tone: 'green' },
        { label: 'Inactive Users', value: n(s?.inactive), icon: CirclePause, tone: 'amber' }, { label: 'Locked Users', value: n(s?.locked), icon: Lock, tone: 'red' },
        { label: 'New Users (Last 30 Days)', value: n(s?.newLast30Days), icon: UserPlus, tone: 'purple' },
        { label: 'MFA Enabled', value: n(s?.mfaRequired), ...(s?.total ? { suffix: `(${pct((s.mfaRequired / s.total) * 100)})` } : {}), icon: KeyRound, tone: 'green' }
      ];
    }
    const rows = this.users();
    const total = BASE.total + rows.length;
    const mfa = BASE.mfa + countBy(rows, (u) => u.mfa);
    return [
      { label: 'Total Users', value: num(total), icon: Users, tone: 'purple' },
      { label: 'Active Users', value: num(BASE.active + countBy(rows, (u) => u.status === 'Active')), icon: CircleCheck, tone: 'green' },
      { label: 'Inactive Users', value: num(BASE.inactive + countBy(rows, (u) => u.status === 'Inactive')), icon: CirclePause, tone: 'amber' },
      { label: 'Locked Users', value: num(BASE.locked + countBy(rows, (u) => u.status === 'Locked')), icon: Lock, tone: 'red' },
      { label: 'New Users (Last 30 Days)', value: num(BASE.newLast30 + countBy(rows, isNew)), icon: UserPlus, tone: 'purple' },
      { label: 'MFA Enabled', value: num(mfa), suffix: `(${pct(total ? (mfa / total) * 100 : 0)})`, icon: KeyRound, tone: 'green' }
    ];
  });

  /* ----- Filters + paging ----- */
  protected readonly search = signal('');
  protected readonly statusFilter = signal('');
  protected readonly roleFilter = signal('');
  protected readonly page = signal(1);

  protected readonly filtered = computed(() => {
    if (this.api) return this.users();
    const q = this.search().trim().toLowerCase();
    const status = this.statusFilter();
    const role = this.roleFilter();
    return this.users().filter((u) =>
      (!status || u.status === status) && (!role || u.role === role) &&
      (!q || `${u.username} ${u.fullName} ${u.email} ${u.department}`.toLowerCase().includes(q)));
  });
  protected readonly count = computed(() => (this.api ? this.total() : this.filtered().length));
  protected readonly pageCount = computed(() => Math.max(1, Math.ceil(this.count() / USERS_PAGE_SIZE)));
  protected readonly pageRows = computed(() => {
    if (this.api) return this.users();
    const p = Math.min(this.page(), this.pageCount());
    return this.filtered().slice((p - 1) * USERS_PAGE_SIZE, p * USERS_PAGE_SIZE);
  });
  protected readonly pages = computed(() => pageList(Math.min(this.page(), this.pageCount()), this.pageCount()));
  protected readonly showing = computed(() => {
    const n = this.count();
    if (!n) return 'No users found';
    const p = Math.min(this.page(), this.pageCount());
    return `Showing ${(p - 1) * USERS_PAGE_SIZE + 1} – ${Math.min(p * USERS_PAGE_SIZE, n)} of ${num(n)}`;
  });

  protected setFilter(which: 'search' | 'status' | 'role', value: string): void {
    ({ search: this.search, status: this.statusFilter, role: this.roleFilter })[which].set(value);
    this.page.set(1);
  }

  protected goTo(p: number | '…'): void {
    if (p !== '…') this.page.set(Math.max(1, Math.min(p, this.pageCount())));
  }

  /* ----- Row checkboxes ----- */
  protected readonly checked = signal<ReadonlySet<string>>(new Set(this.api ? [] : ['rex.kumar']));
  protected readonly allPageChecked = computed(() => this.pageRows().length > 0 && this.pageRows().every((u) => this.checked().has(u.username)));

  protected toggleCheck(username: string): void {
    const next = new Set(this.checked());
    if (next.has(username)) next.delete(username); else next.add(username);
    this.checked.set(next);
  }

  protected togglePage(): void {
    const next = new Set(this.checked());
    const all = this.allPageChecked();
    this.pageRows().forEach((u) => (all ? next.delete(u.username) : next.add(u.username)));
    this.checked.set(next);
  }

  protected clearChecked(): void {
    this.checked.set(new Set());
  }

  protected bulkStatus(status: UserStatus): void {
    const names = this.checked();
    if (this.api) {
      const ids = [...names].map((n) => this.ids.get(n)!);
      if (status === 'Locked') this.askLock(ids, `${ids.length} user(s)`, false);
      else this.bulk(ids, status === 'Active' ? 'Activate' : 'Deactivate', status === 'Active' ? 'activated' : 'deactivated');
      return;
    }
    this.users.update((list) => list.map((u) => (names.has(u.username) ? { ...u, status } : u)));
    this.toast.show(`${names.size} user(s) set to ${status}`);
    this.checked.set(new Set());
  }

  protected exportUsers(): void {
    const names = this.checked();
    if (this.api) {
      this.store.file('users/export', 'rbac-users.csv', names.size ? { ids: [...names].map((n) => this.ids.get(n)).join(',') } : this.filters());
      return;
    }
    const rows = names.size ? this.users().filter((u) => names.has(u.username)) : this.filtered();
    downloadCsv('rbac-users', ['User Name', 'Full Name', 'Email', 'Department', 'Role', 'Status', 'Last Login', 'MFA'],
      rows.map((u) => [u.username, u.fullName, u.email, u.department, u.role, u.status, u.lastLogin, u.mfa ? 'Yes' : 'No']));
  }

  /* ----- Selection / detail panel ----- */
  protected readonly selectedName = signal('rex.kumar');
  protected readonly selected = computed<RbacUser | null>(() => this.api ? this.shown() : this.users().find((u) => u.username === this.selectedName()) ?? this.users()[0] ?? null);
  protected readonly detailTab = signal<DetailTab>('Profile');
  protected readonly activity = computed(() => {
    if (this.api) return this.recent().items.map(toEntry);
    const u = this.selected();
    return u ? AUDIT_LOGS.filter((l) => l.user === u.username).slice(0, 6) : [];
  });
  protected readonly failedLogins = computed(() => (this.api ? this.recent().failedOrDenied30Days : this.activity().filter((l) => l.result !== 'Success').length));
  protected readonly auditTime = auditTime;
  protected roleDraft = USERS[0]?.role ?? '';

  protected select(u: RbacUser): void {
    if (this.api) {
      if (u.id !== this.shown()?.id) {
        this.detail.set(null);
        this.access.set([]);
        this.recent.set({ items: [], failedOrDenied30Days: 0 });
        this.locking.set(null);
      }
      this.shown.set(u);
      this.rolesDraft.set(u.roleCodes ?? []);
      this.menuFor.set(null);
      this.loadDetail(u.id!);
      return;
    }
    this.selectedName.set(u.username);
    this.roleDraft = u.role;
    this.menuFor.set(null);
  }

  /** Level of a role on one of the catalogue modules, as text */
  protected levelText(role: string, i: number): string {
    const level = roleByName(role)?.levels[i] ?? 'none';
    return { full: 'Full Access', manage: 'Manage', operate: 'Operate', view: 'View', viewExport: 'View & Export', none: 'No Access' }[level];
  }

  private patch(username: string, change: Partial<RbacUser>): void {
    this.users.update((list) => list.map((u) => (u.username === username ? { ...u, ...change } : u)));
  }

  protected changeRole(u: RbacUser): void {
    if (!this.roleDraft || this.roleDraft === u.role) return;
    this.patch(u.username, { role: this.roleDraft });
    this.toast.show(`${u.fullName} is now ${this.roleDraft}`);
  }

  protected toggleMfa(u: RbacUser): void {
    if (this.api) {
      this.store.save(this.store.put(`users/${u.id}/mfa`, { required: !u.mfa }), () => this.toast.show(`MFA ${u.mfa ? 'disabled' : 'enabled'} for ${u.fullName}`), () => this.refresh());
      return;
    }
    this.patch(u.username, { mfa: !u.mfa });
    this.toast.show(`MFA ${u.mfa ? 'disabled' : 'enabled'} for ${u.fullName}`);
  }

  /* ----- Row / detail menus ----- */
  protected readonly menuFor = signal<string | null>(null);
  protected readonly confirmDelete = signal<string | null>(null);

  protected openMenu(key: string, ev: Event): void {
    ev.stopPropagation();
    this.confirmDelete.set(null);
    this.menuFor.set(this.menuFor() === key ? null : key);
  }

  protected setStatus(u: RbacUser, status: UserStatus): void {
    if (this.api) {
      const detail = this.menuFor() === 'detail' || this.menuFor() === null;
      this.menuFor.set(null);
      if (status === 'Locked') this.askLock([u.id!], u.fullName, detail);
      else if (status === 'Active' && u.status === 'Locked') this.bulk([u.id!], 'Unlock', 'unlocked');
      else this.bulk([u.id!], status === 'Active' ? 'Activate' : 'Deactivate', status === 'Active' ? 'activated' : 'deactivated');
      return;
    }
    this.patch(u.username, { status });
    this.menuFor.set(null);
    const verb = status === 'Locked' ? 'locked' : status === 'Inactive' ? 'deactivated' : u.status === 'Locked' ? 'unlocked' : 'activated';
    this.toast.show(`${u.fullName} ${verb}`);
  }

  protected sendLink(u: RbacUser, what: 'invite' | 'reset' | 'sessions'): void {
    this.menuFor.set(null);
    if (this.api) {
      const path = { invite: 'invitation', reset: 'password-reset', sessions: 'sessions/end' }[what];
      const did = { invite: `Invitation sent to ${u.email}`, reset: `Password reset link sent to ${u.email}`, sessions: `All sessions of ${u.fullName} signed out` }[what];
      this.store.save(this.store.post(`users/${u.id}/${path}`), () => this.toast.show(did), () => this.refresh());
      return;
    }
    const msg = { invite: `Invitation re-sent to ${u.email}`, reset: `Password reset link sent to ${u.email}`, sessions: `All sessions of ${u.fullName} signed out` }[what];
    this.toast.show(msg);
  }

  protected remove(u: RbacUser): void {
    if (this.confirmDelete() !== u.username) { this.confirmDelete.set(u.username); return; }
    if (this.api) {
      this.menuFor.set(null);
      this.confirmDelete.set(null);
      this.store.save(this.store.remove(`users/${u.id}`), () => {
        this.toast.show(`User ${u.username} deleted`);
        this.checked.update((c) => new Set([...c].filter((n) => n !== u.username)));
        if (this.shown()?.id === u.id) { this.shown.set(null); this.detail.set(null); }
      }, () => this.refresh());
      return;
    }
    this.users.update((list) => list.filter((x) => x.username !== u.username));
    const next = new Set(this.checked());
    next.delete(u.username);
    this.checked.set(next);
    this.menuFor.set(null);
    this.confirmDelete.set(null);
    if (this.selectedName() === u.username) this.selectedName.set(this.users()[0]?.username ?? '');
    this.toast.show(`User ${u.username} deleted`);
  }

  /* ----- Add / edit drawer ----- */
  protected readonly drawerOpen = signal(false);
  protected editing: string | null = null;
  protected form: UserForm = this.blankForm();
  protected tried = false;

  private blankForm(): UserForm {
    return { username: '', fullName: '', email: '', department: '', role: '', designation: '', mobile: '', timeZone: this.api ? this.options().defaultTimeZone : TIME_ZONES[0], mfa: true, sendInvite: true,
      roleCodes: [], allSites: false, siteIds: [] };
  }

  protected openAdd(): void {
    this.editing = null;
    this.form = this.blankForm();
    this.tried = false;
    this.drawerOpen.set(true);
  }

  /** api mode: the user as loaded for the form; what the form doesn't show is saved as it was */
  private original: ApiUser | null = null;

  protected openEdit(u: RbacUser): void {
    this.menuFor.set(null);
    if (this.api) {
      this.store.read<ApiUserDetail>('edit-user', `users/${u.id}`, ({ user }) => {
        this.original = user;
        this.editing = user.userName;
        this.form = {
          username: user.userName, fullName: user.fullName, email: user.email, department: user.department ?? '', role: '', designation: user.jobTitle ?? '', mobile: user.phone ?? '',
          timeZone: user.timeZone ?? this.options().defaultTimeZone, mfa: user.mfaRequired, sendInvite: false, roleCodes: user.roleCodes, allSites: user.allSites, siteIds: user.siteIds
        };
        this.tried = false;
        this.drawerOpen.set(true);
      });
      return;
    }
    this.editing = u.username;
    this.form = { username: u.username, fullName: u.fullName, email: u.email, department: u.department, role: u.role, designation: u.designation,
      mobile: u.mobile, timeZone: u.timeZone, mfa: u.mfa, sendInvite: false, roleCodes: [], allSites: false, siteIds: [] };
    this.tried = false;
    this.drawerOpen.set(true);
  }

  protected errors(): Partial<Record<keyof UserForm, string>> {
    const f = this.form;
    const e: Partial<Record<keyof UserForm, string>> = {};
    if (this.api) {
      if (!f.username.trim() || /\s/.test(f.username.trim())) e.username = 'A user name without spaces is required';
    } else if (!this.editing) {
      if (!/^[a-z0-9._-]{3,}$/.test(f.username.trim())) e.username = 'Use 3+ lowercase letters, digits, dot or dash';
      else if (this.users().some((u) => u.username === f.username.trim())) e.username = 'This user name is already taken';
    }
    if (!f.fullName.trim()) e.fullName = 'Full name is required';
    if (!/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(f.email.trim())) e.email = 'Enter a valid email address';
    if (!f.department) e.department = 'Select a department';
    if (this.api ? !f.roleCodes.length : !f.role) e.role = 'Select a role';
    return e;
  }

  protected save(): void {
    this.tried = true;
    if (Object.keys(this.errors()).length) return;
    const f = this.form;
    if (this.api) { this.saveUser(f); return; }
    const data = { fullName: f.fullName.trim(), email: f.email.trim(), department: f.department, role: f.role, designation: f.designation.trim(),
      mobile: f.mobile.trim(), timeZone: f.timeZone, mfa: f.mfa };
    if (this.editing) {
      this.patch(this.editing, data);
      this.toast.show(`User ${this.editing} updated`);
    } else {
      const now = new Date();
      const user: RbacUser = {
        ...data, username: f.username.trim(), status: 'Active', lastLogin: '–', created: dateTimeLabel(now),
        createdOn: now.toISOString().slice(0, 10), avatar: AVATAR_COLORS[this.users().length % AVATAR_COLORS.length]
      };
      this.users.update((list) => [user, ...list]);
      this.selectedName.set(user.username);
      this.page.set(1);
      this.toast.show(f.sendInvite ? `User ${user.username} created, invitation sent to ${user.email}` : `User ${user.username} created`);
    }
    this.drawerOpen.set(false);
  }

  private saveUser(f: UserForm): void {
    const before = this.editing ? this.original : null;
    const body = {
      userName: f.username.trim(), fullName: f.fullName.trim(), email: f.email.trim(), phone: f.mobile.trim() || null, department: f.department.trim() || null, jobTitle: f.designation.trim() || null,
      externalRef: before?.externalRef ?? null, validFrom: before?.validFrom ?? null, validUntil: before?.validUntil ?? null, roleCodes: f.roleCodes, siteIds: f.siteIds, allSites: f.allSites,
      mfaRequired: f.mfa, timeZone: f.timeZone, ...(before ? {} : { sendInvitation: f.sendInvite })
    };
    this.store.save(before ? this.store.put<ApiUser>(`users/${before.id}`, body) : this.store.post<ApiUser>('users', body), (user) => {
      this.drawerOpen.set(false);
      if (before) this.toast.show(`User ${user.userName} updated`);
      else {
        this.page.set(1);
        this.select(this.rowOf({ user, roles: [], invitation: null, devices: [], blocked: null }));
        this.toast.show(f.sendInvite ? `User ${user.userName} created, invitation sent to ${user.email}` : `User ${user.userName} created`);
      }
      this.refresh();
      this.store.read<ApiUserOptions>('user-options', 'users/options', (o) => this.options.set(o));
    });
  }

  /* ----- Import ----- */
  protected importCsv(input: HTMLInputElement): void {
    const file = input.files?.[0];
    if (!file) return;
    file.text().then((text) => {
      if (this.api) {
        input.value = '';
        // The parser leaves the first line out: give it one when the file has no headings
        const rows = parseCsv(/^\W*user\s*name/i.test(text) ? text : `-\n${text}`)
          .map(([userName = '', fullName = '', email = '', department = '', role = '']) => ({ userName, fullName, email, department, role }));
        if (!rows.length || rows.length > 500) this.toast.show(rows.length ? 'A file can have at most 500 users' : `No users found (expected columns: ${IMPORT_HEADERS.join(', ')})`);
        else this.importing.set({ name: file.name, rows, invite: false });
        return;
      }
      const lines = text.split(/\r?\n/).map((l) => l.trim()).filter(Boolean);
      if (lines.length && /user\s*name/i.test(lines[0])) lines.shift();
      const known = new Set(this.users().map((u) => u.username));
      const added: RbacUser[] = [];
      for (const line of lines) {
        const [username = '', fullName = '', email = '', department = '', role = ''] = line.split(',').map((c) => c.trim().replace(/^"|"$/g, ''));
        if (!username || !email || known.has(username)) continue;
        known.add(username);
        added.push({
          username, fullName: fullName || username, email, department: department || 'Operations', role: roleByName(role) ? role : 'Viewer (Read Only)',
          status: 'Active', lastLogin: '–', designation: '', mobile: '', timeZone: TIME_ZONES[0], created: dateTimeLabel(), createdOn: new Date().toISOString().slice(0, 10),
          mfa: false, avatar: AVATAR_COLORS[(this.users().length + added.length) % AVATAR_COLORS.length]
        });
      }
      this.users.update((list) => [...added, ...list]);
      this.page.set(1);
      this.toast.show(added.length ? `${added.length} user(s) imported` : `No new users found (expected columns: ${IMPORT_HEADERS.join(', ')})`);
      input.value = '';
    });
  }

  protected statusIcon(s: UserStatus) {
    return s === 'Active' ? CircleCheck : s === 'Locked' ? Lock : CirclePause;
  }

  protected statusTone(s: UserStatus): string {
    return s === 'Active' ? 'green' : s === 'Locked' ? 'red' : 'grey';
  }
}
