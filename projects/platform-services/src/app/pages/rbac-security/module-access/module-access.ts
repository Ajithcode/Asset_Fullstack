import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  Box, ChevronDown, ChevronRight, CircleCheck, EllipsisVertical, Eye, FileText, Folder, KeyRound, LayoutGrid, Layers, Lock, LucideAngularModule,
  Pencil, Plus, RotateCcw, Save, Settings, ShieldCheck, ShieldUser, Target, Trash2, Users, X
} from 'lucide-angular';
import { Kpi, MkKpis, MkPageHead, MkToast, Toast, dateLabel, num } from '../../../kit';
import { RbacExtra, RbacTab, RbacTabs, isInPageTab } from '../rbac-common';
import {
  ACCESS_ACTIONS, ACCESS_MODULES, AccessEntry, NO_ROLE, ORG_TREE, OrgGroup, ROLES, RbacRole, USERS, UserStatus, accessMatrix
} from '../rbac-common.data';
import { DEFAULT_ROLE_ID, EFFECTIVE_DESIGN, MODULE_KPIS } from './module-access.data';

/** Everything the Module Access screen edits for one role */
interface RoleAccess { entries: AccessEntry[]; mode: 'all' | 'specific'; tree: OrgGroup[] }
interface Assignment { username: string; department: string; status: UserStatus; assignedOn: string }

const clone = (a: RoleAccess): RoleAccess => JSON.parse(JSON.stringify(a)) as RoleAccess;
const anyOn = (row: boolean[]) => row.some(Boolean);
const countOn = (entries: AccessEntry[]) => entries.reduce((n, e) => n + e.row.filter(Boolean).length + e.subs.reduce((m, s) => m + s.filter(Boolean).length, 0), 0);

function seedAccess(role: RbacRole): RoleAccess {
  return { entries: accessMatrix(role), mode: 'all', tree: JSON.parse(JSON.stringify(ORG_TREE)) as OrgGroup[] };
}

// Effective-permission baselines: design figures minus what the visible Security Operator matrix contributes
const DESIGN_ENTRIES = accessMatrix(ROLES.find((r) => r.id === DEFAULT_ROLE_ID) ?? NO_ROLE);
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
  protected readonly I = {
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

  protected readonly kpis: Kpi[] = [
    { label: 'Total Modules', value: num(MODULE_KPIS.totalModules), icon: Box, tone: 'purple' },
    { label: 'Sub-modules', value: num(MODULE_KPIS.subModules), icon: Layers, tone: 'purple' },
    { label: 'Configured Access', value: MODULE_KPIS.configuredAccess, icon: CircleCheck, tone: 'green' },
    { label: 'Roles with Access', value: num(MODULE_KPIS.rolesWithAccess), icon: Users, tone: 'purple' },
    { label: 'Restricted Modules', value: num(MODULE_KPIS.restrictedModules), icon: Lock, tone: 'red' },
    { label: 'Policy Rules', value: num(MODULE_KPIS.policyRules), icon: FileText, tone: 'purple' }
  ];

  protected readonly roles = ROLES;
  protected readonly modules = ACCESS_MODULES;
  protected readonly actions = ACCESS_ACTIONS;
  protected readonly actionIcons = [Eye, Plus, Pencil, Trash2, Settings, KeyRound];

  /* ----- Role + per-role state (saved vs draft) ----- */
  protected readonly roleId = signal(DEFAULT_ROLE_ID);
  protected readonly role = computed(() => ROLES.find((r) => r.id === this.roleId()) ?? ROLES[0] ?? NO_ROLE);
  private readonly saved = signal<Record<string, RoleAccess>>(Object.fromEntries(ROLES.map((r) => [r.id, seedAccess(r)])));
  private readonly draft = signal<Record<string, RoleAccess>>(Object.fromEntries(ROLES.map((r) => [r.id, seedAccess(r)])));
  protected readonly current = computed(() => this.draft()[this.roleId()] ?? seedAccess(NO_ROLE));
  protected readonly dirty = computed(() => JSON.stringify(this.current()) !== JSON.stringify(this.saved()[this.roleId()]));

  protected setRole(id: string): void {
    this.roleId.set(id);
    this.checked.set(new Set());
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
      a.entries[i].subs.forEach((s) => (s[c] = on));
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
    this.saved.update((s) => ({ ...s, [id]: clone(a) }));
    this.toast.show(`Module access saved for ${this.role().name}`);
  }

  protected reset(): void {
    const id = this.roleId();
    this.draft.update((d) => ({ ...d, [id]: clone(this.saved()[id]) }));
  }

  /* ----- Expand + row selection ----- */
  protected readonly expanded = signal<ReadonlySet<number>>(new Set([0]));
  protected readonly checked = signal<ReadonlySet<number>>(new Set([0]));
  protected readonly allChecked = computed(() => this.checked().size === ACCESS_MODULES.length);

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
    this.checked.set(this.allChecked() ? new Set() : new Set(ACCESS_MODULES.map((_, i) => i)));
  }

  protected bulk(on: boolean): void {
    const rows = this.checked();
    this.edit((a) => a.entries.forEach((e, i) => {
      if (!rows.has(i)) return;
      e.row = e.row.map(() => on);
      e.subs = e.subs.map((s) => s.map(() => on));
    }));
    this.toast.show(`${on ? 'Granted' : 'Revoked'} all actions on ${rows.size} module(s) – remember to save`);
  }

  /* ----- Access scope ----- */
  protected setMode(mode: 'all' | 'specific'): void {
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
    return {
      modules: BASE.modules + e.filter((x) => anyOn(x.row) || x.subs.some(anyOn)).length,
      subs: BASE.subs + e.reduce((n, x) => n + x.subs.filter(anyOn).length, 0),
      perms: BASE.perms + countOn(e),
      scope: this.current().mode === 'all' ? `All (${totalSites}) Sites` : `${this.siteCount()} Site${this.siteCount() === 1 ? '' : 's'}`
    };
  });
  protected readonly totals = { modules: MODULE_KPIS.totalModules, subs: MODULE_KPIS.subModules };

  /* ----- Role assignment ----- */
  protected readonly assignments = signal<Record<string, Assignment[]>>(Object.fromEntries(ROLES.map((r) => [r.name,
    USERS.filter((u) => u.role === r.name).map((u) => ({ username: u.username, department: u.department, status: u.status, assignedOn: dateLabel(new Date(u.createdOn)) }))])));
  protected readonly roleUsers = computed(() => this.assignments()[this.role().name] ?? []);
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

  protected togglePick(name: string): void {
    const next = new Set(this.pick());
    if (next.has(name)) next.delete(name); else next.add(name);
    this.pick.set(next);
  }

  protected assign(): void {
    this.pickTried = true;
    const names = this.pick();
    if (!names.size) return;
    const role = this.role().name;
    const added = USERS.filter((u) => names.has(u.username)).map((u) => ({ username: u.username, department: u.department, status: u.status, assignedOn: dateLabel() }));
    this.assignments.update((m) => ({ ...m, [role]: [...(m[role] ?? []), ...added] }));
    this.assignOpen.set(false);
    this.toast.show(`${added.length} user(s) assigned to ${role}`);
  }
}
