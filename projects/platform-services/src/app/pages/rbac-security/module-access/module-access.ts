import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  Box, ChevronDown, ChevronRight, CircleCheck, EllipsisVertical, Eye, FileText, Folder, KeyRound, LayoutGrid, Layers, Lock, LucideAngularModule, Power,
  Pencil, Plus, RotateCcw, Save, Settings, ShieldCheck, ShieldUser, Target, Trash2, Users, X
} from 'lucide-angular';
import { Kpi, MkKpis, MkPageHead, MkToast, Toast, dateLabel, num } from '../../../kit';
import { RbacExtra, RbacTab, RbacTabs, isInPageTab } from '../rbac-common';
import {
  ACCESS_ACTIONS, ACCESS_MODULES, AccessEntry, NO_ROLE, ORG_TREE, OrgGroup, ROLES, RbacRole, USERS, UserStatus, accessMatrix
} from '../rbac-common.data';
import { batch, batchText } from '../../../shared/platform-api';
import { ApiBulk, ApiPage, ApiRoleDetail, ApiUserRow, RbacStore, bulkText } from '../rbac-store';
import { DEFAULT_ROLE_ID, EFFECTIVE_DESIGN, MODULE_KPIS } from './module-access.data';

/** Everything the Module Access screen edits for one role */
/** `assigned` (api mode): the sites given to each user */
type ScopeMode = 'all' | 'assigned' | 'specific';
interface RoleAccess { entries: AccessEntry[]; mode: ScopeMode; tree: OrgGroup[] }
interface Assignment { id?: string; username: string; department: string; status: UserStatus; assignedOn: string }

/* What the server answers (api mode) */
interface ApiAccessRow { key: string; name: string; parentKey: string | null; moduleEnabled: boolean; actions: string[]; available: string[] }
interface ApiRoleUser { id: string; userName: string; department: string | null; status: string; assignedAt: string | null }
/** GET modules/tree: a module of the catalogue */
interface ApiCatalogueModule { id: string; key: string; name: string; description: string | null; category: string | null; actions: string[]; isSystem: boolean; enabled: boolean; parentKey: string | null }
interface ApiModuleSummary { totalModules: number; subModules: number; configuredPercent: number; rolesWithAccess: number; restrictedModules: number; policyRules: number }
/** A line of the grid: its columns, and how many other actions (export, special rights) come with it */
interface Line { key: string; name: string; off: boolean; available: boolean[]; others: number }

const NOTHING: RoleAccess = { entries: [], mode: 'all', tree: [] };
const MODES: Record<string, ScopeMode> = { AllSites: 'all', AssignedSites: 'assigned', SpecificSites: 'specific' };
const ALL_COLUMNS = ACCESS_ACTIONS.map(() => true);
const COLUMNS = ACCESS_ACTIONS.map((a) => a.toLowerCase());
const lineOf = (r: ApiAccessRow): Line => ({
  key: r.key, name: r.name, off: !r.moduleEnabled, available: COLUMNS.map((c) => r.available.includes(c)), others: r.actions.filter((a) => !COLUMNS.includes(a)).length
});
/** Without what is only opened or closed on screen */
const content = (a: RoleAccess | undefined): string => JSON.stringify(a && { ...a, tree: a.tree.map((g) => g.sites) });

const clone = (a: RoleAccess): RoleAccess => JSON.parse(JSON.stringify(a)) as RoleAccess;
const anyOn = (row: boolean[]) => row.some(Boolean);
const countOn = (entries: AccessEntry[]) => entries.reduce((n, e) => n + e.row.filter(Boolean).length + e.subs.reduce((m, s) => m + s.filter(Boolean).length, 0), 0);

function seedAccess(role: RbacRole): RoleAccess {
  return { entries: accessMatrix(role), mode: 'all', tree: JSON.parse(JSON.stringify(ORG_TREE)) as OrgGroup[] };
}

// Effective-permission baselines: design figures minus what the visible Security Operator matrix contributes
const DESIGN_ROLE = ROLES.find((r) => r.id === DEFAULT_ROLE_ID);
const DESIGN_ENTRIES = DESIGN_ROLE ? accessMatrix(DESIGN_ROLE) : [];
const BASE = {
  modules: EFFECTIVE_DESIGN.modules - DESIGN_ENTRIES.filter((e) => anyOn(e.row) || e.subs.some(anyOn)).length,
  subs: EFFECTIVE_DESIGN.subModules - DESIGN_ENTRIES.reduce((n, e) => n + e.subs.filter(anyOn).length, 0),
  perms: EFFECTIVE_DESIGN.permissions - countOn(DESIGN_ENTRIES)
};

@Component({
  selector: 'sps-rbac-security-module-access',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkKpis, MkToast, RbacTabs, RbacExtra],
  templateUrl: './module-access.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../rbac-common.css', './module-access.css'],
  host: { '(document:click)': 'menuFor.set(null)' }
})
export class ModuleAccessPage {
  private readonly toast = inject(Toast);
  protected readonly store = inject(RbacStore);
  protected readonly api = this.store.api;
  protected readonly I = {
    Power,
    ShieldUser, LayoutGrid, Save, RotateCcw, ChevronDown, ChevronRight, Box, Target, Folder, ShieldCheck, Users, Plus, EllipsisVertical, CircleCheck,
    Layers, KeyRound, X, Lock
  };
  protected readonly crumbs = [
    { label: 'Shared Platform Services', link: '/platform-services' },
    { label: 'RBAC & Security', link: '/platform-services/rbac-security' },
    { label: 'Module Access' }
  ];

  protected readonly tab = signal<RbacTab>('module-access');
  protected readonly inPageTab = computed(() => {
    const t = this.tab();
    return isInPageTab(t) ? t : null;
  });

  /* ----- api mode: what the server answered ----- */
  private readonly summary = signal<ApiModuleSummary | null>(null);
  protected readonly fullAccess = signal(false);
  private readonly lines = signal<{ line: Line; subs: Line[] }[]>([]);
  private readonly holders = signal<Assignment[]>([]);
  private readonly found = signal<ApiUserRow[]>([]);

  constructor() {
    if (!this.api) return;
    this.loadSummary();
    this.loadTree();
    this.store.readSites();
    this.store.readRoles((roles) => {
      if (!roles.some((r) => r.id === this.roleId())) this.setRole((roles.find((r) => !r.fullAccess) ?? roles[0])?.id ?? '');
    });
    // The access is shown once role, grid and sites are there; the sites may come last
    effect(() => {
      this.store.sites();
      untracked(() => { if (this.roleId() && !this.dirty()) this.loadAccess(); });
    });
    effect(() => {
      const search = this.pickSearch().trim();
      if (this.assignOpen()) untracked(() => this.store.read<ApiPage<ApiUserRow>>('candidates', 'users', (p) => this.found.set(p.items), { pageSize: 100, ...(search ? { search } : {}) }));
    });
  }

  /** Api mode: the module catalogue with sub-modules; a module switched off opens nothing for anybody */
  protected readonly moduleTree = signal<{ module: ApiCatalogueModule; subModules: ApiCatalogueModule[] }[]>([]);
  private loadTree(): void {
    this.store.read<{ module: ApiCatalogueModule; subModules: ApiCatalogueModule[] }[]>('module-tree', 'modules/tree', (t) => this.moduleTree.set(t));
  }
  protected switchModule(m: ApiCatalogueModule): void {
    const on = !m.enabled;
    this.store.save(this.store.post(`modules/${m.id}/${on ? 'enable' : 'disable'}`), () => this.toast.show(`${m.name} ${on ? 'enabled' : 'disabled'}`),
      () => { this.loadTree(); this.loadSummary(); if (this.roleId() && !this.dirty()) this.loadAccess(); });
  }

  private loadSummary(): void { this.store.read<ApiModuleSummary>('module-summary', 'modules/summary', (s) => this.summary.set(s)); }

  private loadAccess(): void {
    const id = this.roleId();
    this.store.read<{ fullAccess: boolean; modules: ApiAccessRow[] }>('access', `roles/${id}/module-access`, (grid) => {
      this.store.read<ApiRoleDetail>('scope', `roles/${id}`, ({ accessScope }) => {
        const tops = grid.modules.filter((m) => !m.parentKey).map((m) => ({ top: m, subs: grid.modules.filter((s) => s.parentKey === m.key) }));
        const row = (r: ApiAccessRow) => COLUMNS.map((c) => r.actions.includes(c));
        const listed = new Set(this.store.sites().flatMap((g) => g.sites.map((s) => s.id)));
        const gone = listed.size ? accessScope.siteIds.filter((s) => !listed.has(s)) : [];
        const access: RoleAccess = {
          entries: tops.map((t) => ({ row: row(t.top), subs: t.subs.map(row) })), mode: MODES[accessScope.organizationScope] ?? 'all',
          tree: [
            ...this.store.sites().map((g, i) => ({ name: g.name, open: i === 0, sites: g.sites.map((s) => ({ id: s.id, name: s.name, checked: accessScope.siteIds.includes(s.id) })) })),
            ...(gone.length ? [{ name: 'No longer in Master Data', open: true, sites: gone.map((s) => ({ id: s, name: s, checked: true })) }] : [])
          ]
        };
        this.fullAccess.set(grid.fullAccess);
        this.lines.set(tops.map((t) => ({ line: lineOf(t.top), subs: t.subs.map(lineOf) })));
        this.saved.update((s) => ({ ...s, [id]: access }));
        this.draft.update((d) => ({ ...d, [id]: clone(access) }));
      });
    });
    this.loadHolders();
  }

  private loadHolders(): void {
    this.store.read<ApiRoleUser[]>('holders', `roles/${this.roleId()}/users`, (list) => this.holders.set(list.map((u) => ({
      id: u.id, username: u.userName, department: u.department ?? '–', status: u.status as UserStatus, assignedOn: u.assignedAt ? dateLabel(new Date(u.assignedAt)) : '–'
    }))));
  }

  /** The rows changed; with a changed module all its sub-modules, which would follow it otherwise */
  private send(id: string, a: RoleAccess): void {
    const before = this.saved()[id];
    const same = (x: unknown, y: unknown) => JSON.stringify(x) === JSON.stringify(y);
    const actions = (row: boolean[]) => COLUMNS.filter((_, c) => row[c]);
    const rows = this.fullAccess() ? [] : this.lines().flatMap(({ line, subs }, i) => {
      const all = !same(a.entries[i].row, before.entries[i].row);
      return [
        ...(all ? [{ moduleKey: line.key, actions: actions(a.entries[i].row) }] : []),
        ...subs.map((s, j) => ({ moduleKey: s.key, j })).filter(({ j }) => all || !same(a.entries[i].subs[j], before.entries[i].subs[j]))
          .map(({ moduleKey, j }) => ({ moduleKey, actions: actions(a.entries[i].subs[j]) }))
      ];
    });
    const siteIds = a.mode === 'specific' ? a.tree.flatMap((g) => g.sites.filter((s) => s.checked).map((s) => s.id!)) : [];
    this.store.save(this.store.put(`roles/${id}/access-grid`, { rows, organizationScope: Object.keys(MODES).find((k) => MODES[k] === a.mode), siteIds }), () => {
      this.toast.show(`Module access saved for ${this.role().name}`);
      this.loadAccess();
      this.loadSummary();
    });
  }

  protected available(i: number, c: number, sub?: number): boolean {
    if (!this.api) return true;
    const l = this.lines()[i];
    return !!(sub === undefined ? l?.line : l?.subs[sub])?.available[c];
  }

  private readonly sampleKpis: Kpi[] = [
    { label: 'Total Modules', value: num(MODULE_KPIS.totalModules), icon: Box, tone: 'purple' },
    { label: 'Sub-modules', value: num(MODULE_KPIS.subModules), icon: Layers, tone: 'purple' },
    { label: 'Configured Access', value: MODULE_KPIS.configuredAccess, icon: CircleCheck, tone: 'green' },
    { label: 'Roles with Access', value: num(MODULE_KPIS.rolesWithAccess), icon: Users, tone: 'purple' },
    { label: 'Restricted Modules', value: num(MODULE_KPIS.restrictedModules), icon: Lock, tone: 'red' },
    { label: 'Policy Rules', value: num(MODULE_KPIS.policyRules), icon: FileText, tone: 'purple' }
  ];
  protected readonly kpis = computed<Kpi[]>(() => {
    if (!this.api) return this.sampleKpis;
    const s = this.summary();
    const values = [s?.totalModules, s?.subModules, s?.configuredPercent, s?.rolesWithAccess, s?.restrictedModules, s?.policyRules];
    return this.sampleKpis.map((k, i) => ({ ...k, value: values[i] === undefined ? '—' : i === 2 ? `${values[i]}%` : num(values[i]) }));
  });

  protected readonly roles = computed<{ id: string; name: string }[]>(() => (this.api ? this.store.roles() : ROLES));
  protected readonly modules = computed(() => this.api
    ? this.lines().map((l) => ({ name: l.line.name, off: l.line.off, subs: l.subs.map((s) => s.name) })) : ACCESS_MODULES.map((m) => ({ name: m.name, off: false, subs: m.subs ?? [] })));
  protected readonly actions = ACCESS_ACTIONS;
  protected readonly actionIcons = [Eye, Plus, Pencil, Trash2, Settings, KeyRound];

  /* ----- Role + per-role state (saved vs draft) ----- */
  protected readonly roleId = signal(this.api ? '' : DEFAULT_ROLE_ID);
  protected readonly role = computed<{ id: string; name: string }>(() => this.roles().find((r) => r.id === this.roleId()) ?? this.roles()[0] ?? { id: '', name: '–' });
  private readonly saved = signal<Record<string, RoleAccess>>(Object.fromEntries(ROLES.map((r) => [r.id, seedAccess(r)])));
  private readonly draft = signal<Record<string, RoleAccess>>(Object.fromEntries(ROLES.map((r) => [r.id, seedAccess(r)])));
  protected readonly current = computed(() => this.draft()[this.roleId()] ?? NOTHING);
  protected readonly dirty = computed(() => this.api ? content(this.draft()[this.roleId()]) !== content(this.saved()[this.roleId()]) : JSON.stringify(this.current()) !== JSON.stringify(this.saved()[this.roleId()]));

  protected setRole(id: string): void {
    this.roleId.set(id);
    this.checked.set(new Set());
    if (this.api) {
      this.checkedUsers.set(new Set());
      this.holders.set([]);
      if (!id) return;
      // Coming back to a role with unsaved changes: they are still there
      if (this.dirty()) this.loadHolders();
      else { this.lines.set([]); this.loadAccess(); }
    }
  }

  /** Applies a change to a copy of the current role's draft */
  private edit(change: (a: RoleAccess) => void): void {
    const id = this.roleId();
    const next = clone(this.current());
    change(next);
    this.draft.update((d) => ({ ...d, [id]: next }));
  }

  protected toggleModuleCell(i: number, c: number): void {
    this.edit((a) => {
      const on = !a.entries[i].row[c];
      a.entries[i].row[c] = on;
      a.entries[i].subs.forEach((s, j) => { if (this.available(i, c, j)) s[c] = on; });
    });
  }

  protected toggleSubCell(i: number, s: number, c: number): void {
    this.edit((a) => (a.entries[i].subs[s][c] = !a.entries[i].subs[s][c]));
  }

  protected save(): void {
    const id = this.roleId();
    const a = this.current();
    if (a.mode === 'specific' && !this.siteCount()) {
      this.toast.show('Select at least one site, or choose All Organizations');
      return;
    }
    if (this.api) { this.send(id, a); return; }
    this.saved.update((s) => ({ ...s, [id]: clone(a) }));
    this.toast.show(`Module access saved for ${this.role().name}`);
  }

  protected reset(): void {
    const id = this.roleId();
    this.draft.update((d) => ({ ...d, [id]: clone(this.saved()[id]) }));
  }

  /* ----- Expand + row selection ----- */
  protected readonly expanded = signal<ReadonlySet<number>>(new Set([0]));
  protected readonly checked = signal<ReadonlySet<number>>(new Set(this.api ? [] : [0]));
  protected readonly allChecked = computed(() => this.modules().length > 0 && this.checked().size === this.modules().length);

  protected toggleExpand(i: number): void {
    const next = new Set(this.expanded());
    if (next.has(i)) next.delete(i); else next.add(i);
    this.expanded.set(next);
  }

  protected toggleRow(i: number): void {
    const next = new Set(this.checked());
    if (next.has(i)) next.delete(i); else next.add(i);
    this.checked.set(next);
  }

  protected toggleAll(): void {
    this.checked.set(this.allChecked() ? new Set() : new Set(this.modules().map((_, i) => i)));
  }

  protected bulk(on: boolean): void {
    const rows = this.checked();
    this.edit((a) => a.entries.forEach((e, i) => {
      if (!rows.has(i)) return;
      e.row = e.row.map((_, c) => on && this.available(i, c));
      e.subs = e.subs.map((s, j) => s.map((_, c) => on && this.available(i, c, j)));
    }));
    this.toast.show(`${on ? 'Granted' : 'Revoked'} all actions on ${rows.size} module(s) – remember to save`);
  }

  /* ----- Access scope ----- */
  protected setMode(mode: ScopeMode): void {
    this.edit((a) => (a.mode = mode));
  }

  protected groupState(g: OrgGroup): 'all' | 'some' | 'none' {
    const n = g.sites.filter((s) => s.checked).length;
    return n === 0 ? 'none' : n === g.sites.length ? 'all' : 'some';
  }

  protected toggleGroup(gi: number): void {
    this.edit((a) => {
      const g = a.tree[gi];
      const on = this.groupState(g) !== 'all';
      g.sites.forEach((s) => (s.checked = on));
    });
  }

  protected toggleSite(gi: number, si: number): void {
    this.edit((a) => (a.tree[gi].sites[si].checked = !a.tree[gi].sites[si].checked));
  }

  protected toggleGroupOpen(gi: number): void {
    this.edit((a) => (a.tree[gi].open = !a.tree[gi].open));
  }

  protected readonly siteCount = computed(() => this.current().tree.reduce((n, g) => n + g.sites.filter((s) => s.checked).length, 0));

  /* ----- Effective permissions ----- */
  protected readonly effective = computed(() => {
    const e = this.current().entries;
    const totalSites = this.current().tree.reduce((n, g) => n + g.sites.length, 0);
    if (this.api) {
      const { mode } = this.current();
      const lines = this.lines();
      // Other actions (export, special rights) stay while a row has any of its columns
      const others = e.reduce((n, x, i) => n + (anyOn(x.row) ? lines[i]?.line.others ?? 0 : 0) + x.subs.reduce((m, s, j) => m + (anyOn(s) ? lines[i]?.subs[j]?.others ?? 0 : 0), 0), 0);
      return {
        modules: e.filter((x) => anyOn(x.row) || x.subs.some(anyOn)).length, subs: e.reduce((n, x) => n + x.subs.filter(anyOn).length, 0), perms: countOn(e) + others,
        scope: mode === 'all' ? 'All sites' : mode === 'assigned' ? "Each user's own" : `${this.siteCount()} site${this.siteCount() === 1 ? '' : 's'}`
      };
    }
    return {
      modules: BASE.modules + e.filter((x) => anyOn(x.row) || x.subs.some(anyOn)).length,
      subs: BASE.subs + e.reduce((n, x) => n + x.subs.filter(anyOn).length, 0),
      perms: BASE.perms + countOn(e),
      scope: this.current().mode === 'all' ? `All (${totalSites}) Sites` : `${this.siteCount()} Site${this.siteCount() === 1 ? '' : 's'}`
    };
  });
  protected readonly totals = computed(() => (this.api
    ? { modules: this.lines().length, subs: this.lines().reduce((n, l) => n + l.subs.length, 0) } : { modules: MODULE_KPIS.totalModules, subs: MODULE_KPIS.subModules }));

  /* ----- Role assignment ----- */
  protected readonly assignments = signal<Record<string, Assignment[]>>(Object.fromEntries(ROLES.map((r) => [r.name,
    USERS.filter((u) => u.role === r.name).map((u) => ({ username: u.username, department: u.department, status: u.status, assignedOn: dateLabel(new Date(u.createdOn)) }))])));
  protected readonly roleUsers = computed(() => this.api ? this.holders() : this.assignments()[this.role().name] ?? []);
  protected readonly menuFor = signal<string | null>(null);
  protected readonly checkedUsers = signal<ReadonlySet<string>>(new Set());

  protected openMenu(key: string, ev: Event): void {
    ev.stopPropagation();
    this.menuFor.set(this.menuFor() === key ? null : key);
  }

  protected toggleUser(name: string): void {
    const next = new Set(this.checkedUsers());
    if (next.has(name)) next.delete(name); else next.add(name);
    this.checkedUsers.set(next);
  }

  protected unassignChecked(): void {
    this.unassign([...this.checkedUsers()]);
  }

  protected unassign(names: string[]): void {
    const role = this.role().name;
    if (this.api) {
      this.menuFor.set(null);
      const users = this.holders().filter((u) => names.includes(u.username));
      this.store.save(batch(users, (u) => u.username, (u) => this.store.remove(`roles/${this.roleId()}/users/${u.id}`)),
        (refused) => { this.checkedUsers.set(new Set()); this.toast.show(batchText(users.length, refused, `user(s) removed from ${role}`)); }, () => this.loadHolders());
      return;
    }
    this.assignments.update((m) => ({ ...m, [role]: (m[role] ?? []).filter((a) => !names.includes(a.username)) }));
    this.checkedUsers.set(new Set());
    this.menuFor.set(null);
    this.toast.show(`${names.length} user(s) removed from ${role}`);
  }

  /* Assign Users drawer */
  protected readonly assignOpen = signal(false);
  protected readonly pick = signal<ReadonlySet<string>>(new Set());
  protected readonly pickSearch = signal('');
  protected readonly candidates = computed(() => {
    const taken = new Set(this.roleUsers().map((a) => a.username));
    if (this.api) return this.found().filter((u) => !taken.has(u.userName)).map((u) => ({ username: u.userName, fullName: u.fullName, department: u.department ?? '–', role: u.roleNames.join(', ') || 'without a role' }));
    const q = this.pickSearch().trim().toLowerCase();
    return USERS.filter((u) => !taken.has(u.username) && (!q || `${u.username} ${u.fullName} ${u.department}`.toLowerCase().includes(q)));
  });
  protected pickTried = false;

  protected openAssign(): void {
    this.pick.set(new Set());
    this.pickSearch.set('');
    this.pickTried = false;
    this.assignOpen.set(true);
  }

  /** Ids of the users picked, also when a later search doesn't show them any more */
  private readonly pickIds = new Map<string, string>();

  protected togglePick(name: string): void {
    const id = this.found().find((u) => u.userName === name)?.id;
    if (id) this.pickIds.set(name, id);
    const next = new Set(this.pick());
    if (next.has(name)) next.delete(name); else next.add(name);
    this.pick.set(next);
  }

  protected assign(): void {
    this.pickTried = true;
    const names = this.pick();
    if (!names.size) return;
    const role = this.role().name;
    if (this.api) {
      this.store.save(this.store.post<ApiBulk>(`roles/${this.roleId()}/users`, { userIds: [...names].map((n) => this.pickIds.get(n)) }),
        (r) => { this.assignOpen.set(false); this.toast.show(bulkText(r, `assigned to ${role}`)); }, () => this.loadHolders());
      return;
    }
    const added = USERS.filter((u) => names.has(u.username)).map((u) => ({ username: u.username, department: u.department, status: u.status, assignedOn: dateLabel() }));
    this.assignments.update((m) => ({ ...m, [role]: [...(m[role] ?? []), ...added] }));
    this.assignOpen.set(false);
    this.toast.show(`${added.length} user(s) assigned to ${role}`);
  }
}
