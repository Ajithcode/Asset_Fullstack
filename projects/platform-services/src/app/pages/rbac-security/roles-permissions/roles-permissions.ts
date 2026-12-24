import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import {
  Building2, Calendar, ChevronLeft, ChevronRight, CircleCheck, CirclePause, Clock, Copy, Database, Download, EllipsisVertical, Eye, KeyRound, Layers,
  LayoutGrid, Lock, LucideAngularModule, MapPin, Pencil, Plus, RotateCcw, Save, Search, ShieldCheck, ShieldUser, SlidersHorizontal, SquarePen,
  Target, Trash2, User, Users, X
} from 'lucide-angular';
import { ChartSlice, DonutChart, Kpi, MkKpis, MkPageHead, MkToast, RA_COLORS, Toast, dateTimeLabel, nextId, num } from '../../../kit';
import { RbacExtra, RbacHours, RbacSitePicker, RbacTab, RbacTabs, customHours, isInPageTab } from '../rbac-common';
import {
  ACCESS_MODULES, Matrix, NO_ROLE, PERMISSION_ITEMS, ROLES, ROLE_ACTIONS, ROLE_MODULES, RbacRole, RoleStatus, USERS, accessMatrix, pageList, roleMatrix
} from '../rbac-common.data';
import {
  ApiDataAccess, ApiPage, ApiRole, ApiRoleDetail, ApiRoleRow, DATA_SCOPE_NAMES, GridRow, HOURS_NAMES, ORG_SCOPE_NAMES, RbacStore, orgScopeText, parts, rowsToSend, setCell, toRole, when
} from '../rbac-store';
import {
  ACTION_RIGHTS, DATA_SCOPES, FIELD_RULES, FIELD_RULE_MODES, FieldRule, IP_RESTRICTIONS, ORG_SCOPES, ROLES_PAGE_SIZE, ROLE_KPIS, ROLE_RIGHTS,
  ROLE_TABS, RoleTab, TIME_ACCESS
} from './roles-permissions.data';

interface RoleForm { name: string; description: string; status: RoleStatus; copyFrom: string }
interface ScopeForm { orgScope: string; dataScope: string; ipRestriction: string; timeAccess: string }

/* What the server answers for the tabs of a role (api mode) */
interface ApiPermissionRow { key: string; name: string; parentKey: string | null; moduleEnabled: boolean; actions: Record<string, { available: boolean; granted: boolean }> }
interface ApiAccessRow { key: string; name: string; parentKey: string | null; moduleEnabled: boolean; granted: boolean }
interface ApiRightModule { key: string; name: string; parentKey: string | null; rights: { action: string; label: string; note: string | null; granted: boolean }[] }
interface ApiFieldRules { rules: { moduleKey: string; field: string; access: string }[]; modules: { key: string; name: string; fields: { key: string; label: string }[] }[] }
interface ApiRoleUser { id: string; userName: string; fullName: string; department: string | null; status: string; lastLoginAt: string | null }
interface RightRow { module: string; parent: string | null; action: string; label: string; note: string; on: boolean }
interface FieldRow { module: string; moduleName: string; field: string; label: string; access: string }

/** Field rules as the page names them; '' is no rule: as the permissions allow */
const FIELD_ACCESS = [{ value: '', name: 'As permitted' }, { value: 'Editable', name: 'Visible' }, { value: 'ReadOnly', name: 'Read-only' }, { value: 'Masked', name: 'Masked' }, { value: 'Hidden', name: 'Hidden' }];
const choices = (names: Record<string, string>) => Object.entries(names).map(([value, name]) => ({ value, name }));

const countTrue = (m: Matrix) => m.reduce((n, row) => n + row.filter(Boolean).length, 0);
const cloneMatrix = (m: Matrix): Matrix => m.map((r) => [...r]);
const sameMatrix = (a: Matrix | undefined, b: Matrix | undefined) => JSON.stringify(a) === JSON.stringify(b);
const byId = <T>(make: (r: RbacRole) => T): Record<string, T> => Object.fromEntries(ROLES.map((r) => [r.id, make(r)]));

// KPI baselines: design figure minus what the seed roles contribute
const BASE = {
  total: ROLE_KPIS.totalRoles - ROLES.length,
  active: ROLE_KPIS.activeRoles - ROLES.filter((r) => r.status === 'Active').length,
  inactive: ROLE_KPIS.inactiveRoles - ROLES.filter((r) => r.status === 'Inactive').length,
  assignments: ROLE_KPIS.roleAssignments - ROLES.reduce((n, r) => n + r.users, 0)
};

@Component({
  selector: 'sps-rbac-security-roles-permissions',
  standalone: true,
  imports: [FormsModule, RouterLink, LucideAngularModule, MkPageHead, MkKpis, MkToast, DonutChart, RbacTabs, RbacExtra, RbacHours, RbacSitePicker],
  templateUrl: './roles-permissions.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../rbac-common.css', './roles-permissions.css'],
  host: { '(document:click)': 'menuFor.set(null)' }
})
export class RolesPermissionsPage {
  private readonly toast = inject(Toast);
  protected readonly store = inject(RbacStore);
  protected readonly api = this.store.api;
  protected readonly I = {
    ShieldUser, Layers, Plus, Search, EllipsisVertical, Copy, Pencil, Trash2, Users, CircleCheck, CirclePause, Calendar, Lock, SlidersHorizontal,
    Database, SquarePen, User, Eye, Download, Save, RotateCcw, ShieldCheck, Target, Building2, MapPin, Clock, ChevronLeft, ChevronRight, X, LayoutGrid
  };
  protected readonly crumbs = [
    { label: 'Shared Platform Services', link: '/platform-services' },
    { label: 'RBAC & Security', link: '/platform-services/rbac-security' },
    { label: 'Roles & Permissions' }
  ];

  protected readonly tab = signal<RbacTab>('roles');
  protected readonly inPageTab = computed(() => {
    const t = this.tab();
    return isInPageTab(t) ? t : null;
  });

  protected readonly roleTabs = ROLE_TABS;
  protected readonly roleModules = ROLE_MODULES;
  protected readonly accessModules = ACCESS_MODULES;
  protected readonly actions = ROLE_ACTIONS;
  protected readonly actionIcons = [Eye, Plus, Pencil, Trash2, CircleCheck, Download];
  protected readonly actionRights = ACTION_RIGHTS;
  protected readonly fieldModes = FIELD_RULE_MODES;
  protected readonly orgScopes = ORG_SCOPES;
  protected readonly dataScopes = DATA_SCOPES;
  protected readonly ipRestrictions = IP_RESTRICTIONS;
  protected readonly timeAccess = TIME_ACCESS;

  protected readonly roles = signal<RbacRole[]>(this.api ? [] : ROLES.map((r) => ({ ...r })));

  /* ----- api mode: what the server answered ----- */
  private readonly summary = signal<{ totalRoles: number; activeRoles: number; inactiveRoles: number; roleAssignments: number; permissionItems: number; securedModules: number } | null>(null);
  private readonly total = signal(0);
  private readonly shown = signal<RbacRole | null>(null);
  protected readonly detail = signal<ApiRoleDetail | null>(null);
  protected readonly fullAccess = computed(() => this.api && !!this.detail()?.role.fullAccess);
  private readonly gridModules = signal<(GridRow & { off: boolean })[]>([]);
  /** The rows of the permission grid */
  protected readonly gridRows = computed(() => this.api
    ? this.gridModules().map((m) => ({ ...m, icon: Layers })) : ROLE_MODULES.map((m) => ({ key: m.name, name: m.name, icon: m.icon, parent: null, off: false, available: ROLE_ACTIONS.map(() => true) })));
  private readonly accessRows = signal<ApiAccessRow[]>([]);
  protected readonly moduleRows = computed(() => {
    if (!this.api) return ACCESS_MODULES.map((m, i) => ({ key: m.name, name: m.name, subs: (m.subs ?? []).join(', '), on: !!this.moduleOn()[this.selectedId()]?.[i], off: false }));
    const all = this.accessRows();
    return all.filter((m) => !m.parentKey).map((m) => ({ key: m.key, name: m.name, subs: all.filter((s) => s.parentKey === m.key).map((s) => s.name).join(', '), on: m.granted, off: !m.moduleEnabled }));
  });
  protected readonly rightRows = signal<RightRow[]>([]);
  private savedRights = '';
  protected readonly fieldRows = signal<FieldRow[]>([]);
  protected readonly fieldAccess = FIELD_ACCESS;
  private readonly holders = signal<ApiRoleUser[]>([]);
  protected dataAccess: ApiDataAccess = this.dataOf(null);
  protected ranges = '';
  protected readonly orgChoices = choices(ORG_SCOPE_NAMES);
  protected readonly dataChoices = choices(DATA_SCOPE_NAMES);
  protected readonly hoursChoices = choices(HOURS_NAMES);

  constructor() {
    if (!this.api) return;
    this.store.readRoles();
    this.store.readSites();
    this.loadSummary();
    effect(() => {
      this.search(); this.page();
      untracked(() => this.loadRoles());
    });
    effect(() => {
      this.selectedId(); this.roleTab();
      untracked(() => this.loadTab());
    });
  }

  private loadRoles(): void {
    const search = this.search().trim();
    this.store.read<ApiPage<ApiRoleRow>>('roles', 'roles', (p) => {
      this.total.set(p.total);
      this.roles.set(p.items.map(toRole));
      if (!p.items.length && p.total && this.page() > 1) this.page.set(this.pageCount());
      if (!this.shown() && this.roles()[0]) this.select(this.roles()[0]);
    }, { page: this.page(), pageSize: ROLES_PAGE_SIZE, ...(search ? { search } : {}) });
  }

  private loadSummary(): void { this.store.read('role-summary', 'roles/summary', (s: NonNullable<ReturnType<typeof this.summary>>) => this.summary.set(s)); }

  private loadDetail(): void {
    const id = this.selectedId();
    this.store.read<ApiRoleDetail>('role', `roles/${id}`, (d) => {
      this.detail.set(d);
      this.shown.set({
        ...toRole({ ...d.role, users: d.users, permissions: d.permissions, updatedAt: d.lastUpdated }), orgScope: orgScopeText(d.accessScope.organizationScope, d.accessScope.siteIds),
        dataScope: DATA_SCOPE_NAMES[d.accessScope.dataScope] ?? d.accessScope.dataScope, ipRestriction: d.accessScope.ipRestriction, timeAccess: d.accessScope.timeAccess
      });
      this.resetScope();
    });
  }

  /** What the open tab shows; changes not saved yet stay */
  private loadTab(): void {
    const id = this.selectedId();
    if (!id) return;
    const path = `roles/${id}`;
    switch (this.roleTab()) {
      case 'Permissions':
        if (this.dirty() && this.gridModules().length) return;
        this.store.read<{ rows: ApiPermissionRow[] }>('grid', `${path}/permissions`, (p) => {
          const m = p.rows.map((r) => ROLE_ACTIONS.map((a) => !!r.actions[a.toLowerCase()]?.granted));
          this.gridModules.set(p.rows.map((r) => ({ key: r.key, name: r.name, parent: r.parentKey, off: !r.moduleEnabled, available: ROLE_ACTIONS.map((a) => !!r.actions[a.toLowerCase()]?.available) })));
          const keep = this.dirty();
          this.saved.update((s) => ({ ...s, [id]: m }));
          if (!keep) this.draft.update((d) => ({ ...d, [id]: cloneMatrix(m) }));
        });
        break;
      case 'Module Access':
        this.store.read<{ modules: ApiAccessRow[] }>('grid', `${path}/module-access`, (p) => this.accessRows.set(p.modules));
        break;
      case 'Action Rights':
        this.store.read<{ modules: ApiRightModule[] }>('grid', `${path}/action-rights`, (p) => {
          const names = new Map(p.modules.map((m) => [m.key, m.name]));
          this.rightRows.set(p.modules.flatMap((m) => m.rights.map((r) => ({
            module: m.key, parent: m.parentKey, action: r.action, label: r.label, on: r.granted, note: [m.parentKey ? `${names.get(m.parentKey) ?? ''} › ${m.name}` : m.name, r.note].filter(Boolean).join(' · ')
          }))));
          this.savedRights = JSON.stringify(this.rightRows());
        });
        break;
      case 'Field Rules':
        this.store.read<ApiFieldRules>('grid', `${path}/field-rules`, (p) => this.fieldRows.set(p.modules.flatMap((m) => m.fields.map((f) => ({
          module: m.key, moduleName: m.name, field: f.key, label: f.label, access: p.rules.find((r) => r.moduleKey === m.key && r.field === f.key)?.access ?? ''
        })))));
        break;
      case 'User Assignments':
        this.store.read<ApiRoleUser[]>('grid', `${path}/users`, (u) => this.holders.set(u));
        break;
    }
  }

  /** After a change of the role */
  private refresh(): void {
    this.loadRoles();
    this.loadSummary();
    this.store.readRoles();
    if (!this.selectedId()) return;
    this.loadDetail();
    this.loadTab();
  }

  private dataOf(d: ApiDataAccess | null): ApiDataAccess {
    const time = d?.timeAccess;
    return {
      organizationScope: d?.organizationScope ?? 'AllSites', siteIds: d?.siteIds ?? [], dataScope: d?.dataScope ?? 'AllData', ipRanges: d?.ipRanges ?? [],
      timeAccess: time?.mode === 'Custom' ? { ...time, timeZone: time.timeZone ?? 'UTC' } : { ...customHours(), mode: time?.mode ?? 'Always' }
    };
  }

  protected toggleRightRow(row: RightRow): void {
    const on = !row.on;
    this.rightRows.update((list) => list.map((r) => (r.action === row.action && (r.module === row.module || r.parent === row.module) ? { ...r, on } : r)));
  }

  protected setFieldAccess(row: FieldRow, access: string): void {
    this.fieldRows.update((list) => list.map((f) => (f === row ? { ...f, access } : f)));
  }

  private sendRights(id: string, name: string): void {
    if (this.roleTab() === 'Field Rules') {
      const rules = this.fieldRows().filter((f) => f.access).map((f) => ({ moduleKey: f.module, field: f.field, access: f.access }));
      this.store.save(this.store.put(`roles/${id}/field-rules`, { rules }), () => this.toast.show(`Field rules saved for ${name}`), () => this.refresh());
      return;
    }
    // Modules with a change, and the sub-modules of those (they would follow otherwise)
    const before = JSON.parse(this.savedRights || '[]') as RightRow[];
    const changed = new Set(this.rightRows().filter((r, i) => r.on !== before[i]?.on).map((r) => r.module));
    if (!changed.size) { this.toast.show('Nothing changed'); return; }
    const rows = this.rightRows().filter((r) => changed.has(r.module) || changed.has(r.parent ?? ''));
    const rights = [...new Set(rows.map((r) => r.module))].map((moduleKey) => ({ moduleKey, actions: rows.filter((r) => r.module === moduleKey && r.on).map((r) => r.action) }));
    this.store.save(this.store.put(`roles/${id}/action-rights`, { rights }), () => this.toast.show(`Action rights saved for ${name}`), () => this.refresh());
  }

  /* ----- Per-role state ----- */
  private readonly hidden: Record<string, number> = byId((r) => Math.max(0, r.granted - countTrue(roleMatrix(r))));
  protected readonly saved = signal<Record<string, Matrix>>(byId(roleMatrix));
  protected readonly draft = signal<Record<string, Matrix>>(byId(roleMatrix));
  protected readonly moduleOn = signal<Record<string, boolean[]>>(byId((r) => accessMatrix(r).map((e) => e.row.some(Boolean))));
  protected readonly rights = signal<Record<string, string[]>>(byId((r) => ROLE_RIGHTS[r.id] ?? []));
  protected readonly fieldRules = signal<Record<string, FieldRule[]>>(byId((r) =>
    FIELD_RULES.map((f) => ({ ...f, mode: r.levels.every((l) => l === 'full') ? 'Visible' : f.mode }))));

  /* ----- KPIs ----- */
  protected readonly kpis = computed<Kpi[]>(() => {
    if (this.api) {
      const s = this.summary();
      const n = (v: number | undefined) => (v === undefined ? '—' : num(v));
      return [
        { label: 'Total Roles', value: n(s?.totalRoles), icon: Users, tone: 'purple' }, { label: 'Active Roles', value: n(s?.activeRoles), icon: CircleCheck, tone: 'green' },
        { label: 'Inactive Roles', value: n(s?.inactiveRoles), icon: CirclePause, tone: 'amber' }, { label: 'Role Assignments', value: n(s?.roleAssignments), icon: Users, tone: 'purple' },
        { label: 'Permission Items', value: n(s?.permissionItems), icon: KeyRound, tone: 'purple' }, { label: 'Secured Modules', value: n(s?.securedModules), icon: Layers, tone: 'purple' }
      ];
    }
    const rows = this.roles();
    const active = rows.filter((r) => r.status === 'Active').length;
    return [
      { label: 'Total Roles', value: num(BASE.total + rows.length), icon: Users, tone: 'purple' },
      { label: 'Active Roles', value: num(BASE.active + active), icon: CircleCheck, tone: 'green' },
      { label: 'Inactive Roles', value: num(BASE.inactive + rows.length - active), icon: CirclePause, tone: 'amber' },
      { label: 'Role Assignments', value: num(BASE.assignments + rows.reduce((n, r) => n + r.users, 0)), icon: Users, tone: 'purple' },
      { label: 'Permission Items', value: num(ROLE_KPIS.permissionItems), icon: KeyRound, tone: 'purple' },
      { label: 'Secured Modules', value: num(ROLE_KPIS.securedModules), icon: Layers, tone: 'purple' }
    ];
  });

  /* ----- Role list ----- */
  protected readonly search = signal('');
  protected readonly page = signal(1);
  protected readonly filtered = computed(() => {
    if (this.api) return this.roles();
    const q = this.search().trim().toLowerCase();
    return this.roles().filter((r) => !q || `${r.name} ${r.description}`.toLowerCase().includes(q));
  });
  protected readonly count = computed(() => (this.api ? this.total() : this.filtered().length));
  protected readonly pageCount = computed(() => Math.max(1, Math.ceil(this.count() / ROLES_PAGE_SIZE)));
  protected readonly pageRows = computed(() => {
    if (this.api) return this.roles();
    const p = Math.min(this.page(), this.pageCount());
    return this.filtered().slice((p - 1) * ROLES_PAGE_SIZE, p * ROLES_PAGE_SIZE);
  });
  protected readonly pages = computed(() => pageList(Math.min(this.page(), this.pageCount()), this.pageCount()));
  protected readonly showing = computed(() => {
    const n = this.count();
    if (!n) return 'No roles found';
    const p = Math.min(this.page(), this.pageCount());
    return `Showing ${(p - 1) * ROLES_PAGE_SIZE + 1} – ${Math.min(p * ROLES_PAGE_SIZE, n)} of ${n}`;
  });

  protected setSearch(v: string): void {
    this.search.set(v);
    this.page.set(1);
  }

  protected goTo(p: number | '…'): void {
    if (p !== '…') this.page.set(Math.max(1, Math.min(p, this.pageCount())));
  }

  /* ----- Selected role ----- */
  protected readonly selectedId = signal(this.api ? '' : 'R05');
  protected readonly selected = computed<RbacRole | null>(() => this.api ? this.shown() : this.roles().find((r) => r.id === this.selectedId()) ?? this.roles()[0] ?? null);
  protected readonly roleTab = signal<RoleTab>('Permissions');
  protected scope: ScopeForm = this.scopeOf(ROLES.find((r) => r.id === 'R05') ?? NO_ROLE);

  protected select(r: RbacRole): void {
    if (this.api) {
      this.confirmDelete.set(null);
      if (r.id === this.selectedId()) return;
      this.shown.set(r);
      this.detail.set(null);
      this.gridModules.set([]);
      this.accessRows.set([]);
      this.rightRows.set([]);
      this.fieldRows.set([]);
      this.holders.set([]);
      this.selectedId.set(r.id);
      this.loadDetail();
      return;
    }
    this.selectedId.set(r.id);
    this.scope = this.scopeOf(r);
    this.confirmDelete.set(null);
  }

  private scopeOf(r: RbacRole | undefined): ScopeForm {
    return { orgScope: r?.orgScope ?? '', dataScope: r?.dataScope ?? '', ipRestriction: r?.ipRestriction ?? '', timeAccess: r?.timeAccess ?? '' };
  }

  private patch(id: string, change: Partial<RbacRole>): void {
    this.roles.update((list) => list.map((r) => (r.id === id ? { ...r, ...change } : r)));
  }

  /* ----- Permissions matrix ----- */
  protected readonly matrix = computed<Matrix>(() => this.draft()[this.selectedId()] ?? []);
  protected readonly permissionItems = computed(() => (this.api ? this.detail()?.permissions.total ?? 0 : PERMISSION_ITEMS));
  protected readonly granted = computed(() => this.api
    ? (this.detail()?.permissions.granted ?? 0) + countTrue(this.matrix()) - countTrue(this.saved()[this.selectedId()] ?? []) : (this.hidden[this.selectedId()] ?? 0) + countTrue(this.matrix()));
  protected readonly slices = computed<ChartSlice[]>(() => [
    { name: 'Granted', value: this.granted(), color: RA_COLORS.green },
    { name: 'Not Granted', value: this.permissionItems() - this.granted(), color: '#e5e7eb' }
  ]);
  protected readonly dirty = computed(() => !sameMatrix(this.draft()[this.selectedId()], this.saved()[this.selectedId()]));

  protected toggleCell(row: number, col: number): void {
    const id = this.selectedId();
    if (this.api) {
      this.draft.update((d) => ({ ...d, [id]: setCell(this.gridRows(), this.matrix(), row, col, !this.matrix()[row][col]) }));
      return;
    }
    const m = cloneMatrix(this.matrix());
    m[row][col] = !m[row][col];
    this.draft.update((d) => ({ ...d, [id]: m }));
  }

  /** Header click: grant the action on every module, or revoke it if all already have it */
  protected toggleColumn(col: number): void {
    const id = this.selectedId();
    const m = cloneMatrix(this.matrix());
    const rows = this.gridRows();
    if (this.fullAccess()) return;
    const all = m.every((r, i) => r[col] || !rows[i].available[col]);
    m.forEach((r, i) => (r[col] = !all && rows[i].available[col]));
    this.draft.update((d) => ({ ...d, [id]: m }));
  }

  protected savePermissions(): void {
    const id = this.selectedId();
    if (this.api) {
      const rows = this.gridRows();
      const m = this.matrix();
      const permissions = rowsToSend(rows, this.saved()[id] ?? [], m).map((i) => ({ moduleKey: rows[i].key, actions: ROLE_ACTIONS.filter((_, c) => m[i][c]).map((a) => a.toLowerCase()) }));
      this.store.save(this.store.put(`roles/${id}/permissions`, { permissions }), () => {
        this.saved.update((s) => ({ ...s, [id]: cloneMatrix(m) }));
        this.toast.show(`Permissions saved for ${this.selected()?.name}`);
        this.refresh();
      });
      return;
    }
    this.saved.update((s) => ({ ...s, [id]: cloneMatrix(this.matrix()) }));
    this.patch(id, { updated: dateTimeLabel() });
    this.toast.show(`Permissions saved for ${this.selected()?.name} (${this.granted()} / ${this.permissionItems()} granted)`);
  }

  protected resetPermissions(): void {
    const id = this.selectedId();
    this.draft.update((d) => ({ ...d, [id]: cloneMatrix(this.saved()[id] ?? []) }));
  }

  /* ----- Other role tabs ----- */
  protected toggleModule(i: number): void {
    const id = this.selectedId();
    if (this.api) {
      const m = this.moduleRows()[i];
      this.store.save(this.store.put(`roles/${id}/module-access`, { modules: [{ moduleKey: m.key, enabled: !m.on }] }),
        () => { this.saved.update(({ [id]: _, ...rest }) => rest); this.draft.update(({ [id]: _, ...rest }) => rest); this.toast.show(`${m.name}: access ${m.on ? 'removed' : 'granted'}`); }, () => this.refresh());
      return;
    }
    const list = [...(this.moduleOn()[id] ?? [])];
    list[i] = !list[i];
    this.moduleOn.update((m) => ({ ...m, [id]: list }));
    this.patch(id, { updated: dateTimeLabel() });
    this.toast.show(`${ACCESS_MODULES[i].name}: access ${list[i] ? 'granted' : 'removed'}`);
  }

  protected hasRight(key: string): boolean {
    return (this.rights()[this.selectedId()] ?? []).includes(key);
  }

  protected toggleRight(key: string): void {
    const id = this.selectedId();
    const list = this.rights()[id] ?? [];
    this.rights.update((m) => ({ ...m, [id]: list.includes(key) ? list.filter((k) => k !== key) : [...list, key] }));
  }

  protected readonly selectedFieldRules = computed<FieldRule[]>(() => this.fieldRules()[this.selectedId()] ?? []);

  protected setFieldMode(i: number, mode: FieldRule['mode']): void {
    const id = this.selectedId();
    this.fieldRules.update((m) => ({ ...m, [id]: (m[id] ?? []).map((f, j) => (j === i ? { ...f, mode } : f)) }));
  }

  protected saveScope(): void {
    const r = this.selected();
    if (!r) return;
    if (this.api) {
      const d = this.dataAccess;
      const body = { ...d, siteIds: d.organizationScope === 'SpecificSites' ? d.siteIds : [], ipRanges: parts(this.ranges), timeAccess: d.timeAccess.mode === 'Custom' ? d.timeAccess : { mode: d.timeAccess.mode, days: [] } };
      this.store.save(this.store.put(`roles/${r.id}/data-access`, body), () => { this.toast.show(`Data access saved for ${r.name}`); this.refresh(); });
      return;
    }
    this.patch(r.id, { ...this.scope, updated: dateTimeLabel() });
    this.toast.show(`Data access saved for ${r.name}`);
  }

  protected resetScope(): void {
    if (this.api) {
      this.dataAccess = this.dataOf(this.detail()?.role.dataAccess ?? null);
      this.ranges = this.dataAccess.ipRanges.join(', ');
      return;
    }
    const r = this.selected();
    if (r) this.scope = this.scopeOf(r);
  }

  protected readonly assignedUsers = computed(() => {
    if (this.api) return this.holders().map((u) => ({ username: u.userName, fullName: u.fullName, department: u.department ?? '–', status: u.status, lastLogin: when(u.lastLoginAt) }));
    const r = this.selected();
    return r ? USERS.filter((u) => u.role === r.name) : [];
  });

  protected saveRights(): void {
    if (this.api) { this.sendRights(this.selectedId(), this.selected()?.name ?? ''); return; }
    this.toast.show(`Action rights and field rules saved for ${this.selected()?.name}`);
  }

  /* ----- Role actions ----- */
  protected readonly menuFor = signal<string | null>(null);
  protected readonly confirmDelete = signal<string | null>(null);

  protected openMenu(id: string, ev: Event): void {
    ev.stopPropagation();
    this.confirmDelete.set(null);
    this.menuFor.set(this.menuFor() === id ? null : id);
  }

  private copyState(fromId: string, toId: string): void {
    const from = this.saved()[fromId];
    this.saved.update((s) => ({ ...s, [toId]: cloneMatrix(from ?? ROLE_MODULES.map(() => ROLE_ACTIONS.map(() => false))) }));
    this.draft.update((s) => ({ ...s, [toId]: cloneMatrix(this.saved()[toId]) }));
    this.moduleOn.update((m) => ({ ...m, [toId]: [...(m[fromId] ?? ACCESS_MODULES.map(() => false))] }));
    this.rights.update((m) => ({ ...m, [toId]: [...(m[fromId] ?? [])] }));
    this.fieldRules.update((m) => ({ ...m, [toId]: (m[fromId] ?? FIELD_RULES).map((f) => ({ ...f })) }));
    this.hidden[toId] = this.hidden[fromId] ?? 0;
  }

  protected duplicate(r: RbacRole): void {
    this.menuFor.set(null);
    if (this.api) {
      this.store.save(this.store.post<ApiRole>(`roles/${r.id}/clone`), (made) => { this.toast.show(`Role "${made.name}" created from ${r.name}`); this.opened(made); });
      return;
    }
    const id = nextId(this.roles().map((x) => x.id), 'R', 2);
    let name = `${r.name} (Copy)`;
    for (let i = 2; this.roles().some((x) => x.name === name); i++) name = `${r.name} (Copy ${i})`;
    this.copyState(r.id, id);
    this.roles.update((list) => [...list, { ...r, id, name, users: 0, updated: dateTimeLabel() }]);
    this.select({ ...r, id });
    this.toast.show(`Role "${name}" created from ${r.name}`);
  }

  /** api mode: shows a role just made */
  private opened(role: ApiRole): void {
    this.select(toRole({ ...role, users: 0, permissions: { granted: 0, total: 0 }, updatedAt: null }));
    this.refresh();
  }

  protected toggleStatus(r: RbacRole): void {
    this.menuFor.set(null);
    const status: RoleStatus = r.status === 'Active' ? 'Inactive' : 'Active';
    if (this.api) {
      this.store.save(this.store.put(`roles/${r.id}`, { name: r.name, description: r.description, status }), () => this.toast.show(`${r.name} is now ${status}`), () => this.refresh());
      return;
    }
    this.patch(r.id, { status, updated: dateTimeLabel() });
    this.toast.show(`${r.name} is now ${status}`);
  }

  protected remove(r: RbacRole): void {
    if (r.users > 0) {
      this.menuFor.set(null);
      this.toast.show(`Reassign the ${r.users} user(s) of ${r.name} before deleting the role`);
      return;
    }
    if (this.confirmDelete() !== r.id) { this.confirmDelete.set(r.id); return; }
    if (this.api) {
      this.menuFor.set(null);
      this.confirmDelete.set(null);
      this.store.save(this.store.remove(`roles/${r.id}`), () => {
        this.toast.show(`Role ${r.name} deleted`);
        if (this.selectedId() === r.id) { this.selectedId.set(''); this.shown.set(null); this.detail.set(null); }
      }, () => this.refresh());
      return;
    }
    this.roles.update((list) => list.filter((x) => x.id !== r.id));
    this.menuFor.set(null);
    this.confirmDelete.set(null);
    if (this.selectedId() === r.id) {
      const first = this.roles()[0];
      if (first) this.select(first);
    }
    this.toast.show(`Role ${r.name} deleted`);
  }

  /* ----- Create / edit drawer ----- */
  protected readonly drawerOpen = signal(false);
  protected editing: string | null = null;
  protected form: RoleForm = { name: '', description: '', status: 'Active', copyFrom: '' };
  protected tried = false;

  protected openCreate(): void {
    this.editing = null;
    this.form = { name: '', description: '', status: 'Active', copyFrom: '' };
    this.tried = false;
    this.drawerOpen.set(true);
  }

  protected openEdit(r: RbacRole): void {
    this.menuFor.set(null);
    this.editing = r.id;
    this.form = { name: r.name, description: r.description, status: r.status, copyFrom: '' };
    this.tried = false;
    this.drawerOpen.set(true);
  }

  protected errors(): { name?: string; description?: string } {
    const name = this.form.name.trim();
    const e: { name?: string; description?: string } = {};
    if (!name) e.name = 'Role name is required';
    else if (!this.api && this.roles().some((r) => r.name.toLowerCase() === name.toLowerCase() && r.id !== this.editing)) e.name = 'A role with this name already exists';
    if (!this.form.description.trim()) e.description = 'Description is required';
    return e;
  }

  protected save(): void {
    this.tried = true;
    if (Object.keys(this.errors()).length) return;
    const f = this.form;
    if (this.api) { this.saveRole(f); return; }
    if (this.editing) {
      this.patch(this.editing, { name: f.name.trim(), description: f.description.trim(), status: f.status, updated: dateTimeLabel() });
      this.toast.show(`Role ${f.name.trim()} updated`);
    } else {
      const id = nextId(this.roles().map((x) => x.id), 'R', 2);
      const from = this.roles().find((r) => r.id === f.copyFrom);
      this.copyState(from?.id ?? '', id);
      const role: RbacRole = {
        id, name: f.name.trim(), description: f.description.trim(), users: 0, status: f.status, updated: dateTimeLabel(), tone: from?.tone ?? 'grey',
        icon: from?.icon ?? ShieldUser, orgScope: from?.orgScope ?? 'Assigned Sites', dataScope: from?.dataScope ?? 'Own Records',
        ipRestriction: from?.ipRestriction ?? 'Not Configured', timeAccess: from?.timeAccess ?? '24 × 7', granted: 0, levels: from?.levels ?? []
      };
      this.roles.update((list) => [...list, role]);
      this.select(role);
      this.page.set(this.pageCount());
      this.toast.show(`Role ${role.name} created${from ? ` with permissions of ${from.name}` : ''}`);
    }
    this.drawerOpen.set(false);
  }

  /** Roles whose permissions a new role can start with */
  protected readonly copyChoices = computed(() => (this.api ? this.store.roles() : this.roles()).map((r) => ({ id: r.id, name: r.name })));

  private saveRole(f: RoleForm): void {
    const body = { name: f.name.trim(), description: f.description.trim(), status: f.status };
    if (this.editing) {
      this.store.save(this.store.put(`roles/${this.editing}`, body), () => { this.drawerOpen.set(false); this.toast.show(`Role ${body.name} updated`); this.refresh(); });
      return;
    }
    const from = this.copyChoices().find((r) => r.id === f.copyFrom);
    this.store.save(this.store.post<ApiRole>(from ? `roles/${from.id}/clone` : 'roles', from ? body : { ...body, permissions: [] }), (made) => {
      this.drawerOpen.set(false);
      this.toast.show(`Role ${made.name} created${from ? ` with permissions of ${from.name}` : ''}`);
      this.opened(made);
    });
  }
}
