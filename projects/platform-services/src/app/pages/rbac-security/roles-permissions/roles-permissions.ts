import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import {
  Building2, Calendar, ChevronLeft, ChevronRight, CircleCheck, CirclePause, Clock, Copy, Database, Download, EllipsisVertical, Eye, KeyRound, Layers,
  LayoutGrid, Lock, LucideAngularModule, MapPin, Pencil, Plus, RotateCcw, Save, Search, ShieldCheck, ShieldUser, SlidersHorizontal, SquarePen,
  Target, Trash2, User, Users, X
} from 'lucide-angular';
import { ChartSlice, DonutChart, Kpi, MkKpis, MkPageHead, MkToast, RA_COLORS, Toast, dateTimeLabel, nextId, num } from '../../../kit';
import { RbacExtra, RbacTab, RbacTabs, isInPageTab } from '../rbac-common';
import {
  ACCESS_MODULES, Matrix, NO_ROLE, PERMISSION_ITEMS, ROLES, ROLE_ACTIONS, ROLE_MODULES, RbacRole, RoleStatus, USERS, accessMatrix, pageList, roleMatrix
} from '../rbac-common.data';
import {
  ACTION_RIGHTS, DATA_SCOPES, FIELD_RULES, FIELD_RULE_MODES, FieldRule, IP_RESTRICTIONS, ORG_SCOPES, ROLES_PAGE_SIZE, ROLE_KPIS, ROLE_RIGHTS,
  ROLE_TABS, RoleTab, TIME_ACCESS
} from './roles-permissions.data';

interface RoleForm { name: string; description: string; status: RoleStatus; copyFrom: string }
interface ScopeForm { orgScope: string; dataScope: string; ipRestriction: string; timeAccess: string }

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
  imports: [FormsModule, RouterLink, LucideAngularModule, MkPageHead, MkKpis, MkToast, DonutChart, RbacTabs, RbacExtra],
  templateUrl: './roles-permissions.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../rbac-common.css', './roles-permissions.css'],
  host: { '(document:click)': 'menuFor.set(null)' }
})
export class RolesPermissionsPage {
  private readonly toast = inject(Toast);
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
  protected readonly permissionItems = PERMISSION_ITEMS;

  protected readonly roles = signal<RbacRole[]>(ROLES.map((r) => ({ ...r })));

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
    const q = this.search().trim().toLowerCase();
    return this.roles().filter((r) => !q || `${r.name} ${r.description}`.toLowerCase().includes(q));
  });
  protected readonly pageCount = computed(() => Math.max(1, Math.ceil(this.filtered().length / ROLES_PAGE_SIZE)));
  protected readonly pageRows = computed(() => {
    const p = Math.min(this.page(), this.pageCount());
    return this.filtered().slice((p - 1) * ROLES_PAGE_SIZE, p * ROLES_PAGE_SIZE);
  });
  protected readonly pages = computed(() => pageList(Math.min(this.page(), this.pageCount()), this.pageCount()));
  protected readonly showing = computed(() => {
    const n = this.filtered().length;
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
  protected readonly selectedId = signal('R05');
  protected readonly selected = computed<RbacRole | null>(() => this.roles().find((r) => r.id === this.selectedId()) ?? this.roles()[0] ?? null);
  protected readonly roleTab = signal<RoleTab>('Permissions');
  protected scope: ScopeForm = this.scopeOf(ROLES.find((r) => r.id === 'R05') ?? NO_ROLE);

  protected select(r: RbacRole): void {
    this.selectedId.set(r.id);
    this.scope = this.scopeOf(r);
    this.confirmDelete.set(null);
  }

  private scopeOf(r: RbacRole): ScopeForm {
    return { orgScope: r.orgScope, dataScope: r.dataScope, ipRestriction: r.ipRestriction, timeAccess: r.timeAccess };
  }

  private patch(id: string, change: Partial<RbacRole>): void {
    this.roles.update((list) => list.map((r) => (r.id === id ? { ...r, ...change } : r)));
  }

  /* ----- Permissions matrix ----- */
  protected readonly matrix = computed<Matrix>(() => this.draft()[this.selectedId()] ?? []);
  protected readonly granted = computed(() => (this.hidden[this.selectedId()] ?? 0) + countTrue(this.matrix()));
  protected readonly slices = computed<ChartSlice[]>(() => [
    { name: 'Granted', value: this.granted(), color: RA_COLORS.green },
    { name: 'Not Granted', value: PERMISSION_ITEMS - this.granted(), color: '#e5e7eb' }
  ]);
  protected readonly dirty = computed(() => !sameMatrix(this.draft()[this.selectedId()], this.saved()[this.selectedId()]));

  protected toggleCell(row: number, col: number): void {
    const id = this.selectedId();
    const m = cloneMatrix(this.matrix());
    m[row][col] = !m[row][col];
    this.draft.update((d) => ({ ...d, [id]: m }));
  }

  /** Header click: grant the action on every module, or revoke it if all already have it */
  protected toggleColumn(col: number): void {
    const id = this.selectedId();
    const m = cloneMatrix(this.matrix());
    const all = m.every((r) => r[col]);
    m.forEach((r) => (r[col] = !all));
    this.draft.update((d) => ({ ...d, [id]: m }));
  }

  protected savePermissions(): void {
    const id = this.selectedId();
    this.saved.update((s) => ({ ...s, [id]: cloneMatrix(this.matrix()) }));
    this.patch(id, { updated: dateTimeLabel() });
    this.toast.show(`Permissions saved for ${this.selected()?.name} (${this.granted()} / ${PERMISSION_ITEMS} granted)`);
  }

  protected resetPermissions(): void {
    const id = this.selectedId();
    this.draft.update((d) => ({ ...d, [id]: cloneMatrix(this.saved()[id] ?? []) }));
  }

  /* ----- Other role tabs ----- */
  protected toggleModule(i: number): void {
    const id = this.selectedId();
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
    this.patch(r.id, { ...this.scope, updated: dateTimeLabel() });
    this.toast.show(`Data access saved for ${r.name}`);
  }

  protected resetScope(): void {
    const r = this.selected();
    if (r) this.scope = this.scopeOf(r);
  }

  protected readonly assignedUsers = computed(() => {
    const r = this.selected();
    return r ? USERS.filter((u) => u.role === r.name) : [];
  });

  protected saveRights(): void {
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
    const id = nextId(this.roles().map((x) => x.id), 'R', 2);
    let name = `${r.name} (Copy)`;
    for (let i = 2; this.roles().some((x) => x.name === name); i++) name = `${r.name} (Copy ${i})`;
    this.copyState(r.id, id);
    this.roles.update((list) => [...list, { ...r, id, name, users: 0, updated: dateTimeLabel() }]);
    this.select({ ...r, id });
    this.toast.show(`Role "${name}" created from ${r.name}`);
  }

  protected toggleStatus(r: RbacRole): void {
    this.menuFor.set(null);
    const status: RoleStatus = r.status === 'Active' ? 'Inactive' : 'Active';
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
    else if (this.roles().some((r) => r.name.toLowerCase() === name.toLowerCase() && r.id !== this.editing)) e.name = 'A role with this name already exists';
    if (!this.form.description.trim()) e.description = 'Description is required';
    return e;
  }

  protected save(): void {
    this.tried = true;
    if (Object.keys(this.errors()).length) return;
    const f = this.form;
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
}
