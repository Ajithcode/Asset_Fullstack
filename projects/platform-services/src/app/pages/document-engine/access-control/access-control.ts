import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  Check, ChevronLeft, ChevronRight, CircleCheck, Copy, Download, Eye, Folder, KeyRound, Layers, Lock, LucideAngularModule, LucideIconData, Pencil,
  Plus, Save, Search, Settings, Shield, ShieldCheck, Trash2, Users, UsersRound, X
} from 'lucide-angular';
import { MkPageHead, MkToast, Toast, num, toneOf } from '../../../kit';
import { DOC_CRUMBS, DocEngineStore, DocEngineTabs, DocExtraView, DocView } from '../document-engine-common';
import { DocEngineExtras } from '../document-engine-extras';
import {
  GROUPS_PER_PAGE, GroupStatus, INITIAL_POLICY, KPI_SEED, Matrix, PERMISSIONS, PolicyForm, SCOPES, SCOPE_KINDS, SCOPE_OPTIONS, SEED_GROUPS, ScopeKind,
  UserGroup, matrixFor
} from './access-control.data';

interface GroupForm {
  name: string;
  users: number | null;
  status: GroupStatus;
  description: string;
}

const BLANK_GROUP: GroupForm = { name: '', users: null, status: 'Active', description: '' };
const PERM_ICONS: LucideIconData[] = [Eye, Download, Pencil, ShieldCheck, Trash2, Settings];

@Component({
  selector: 'sps-document-access-control',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkToast, DocEngineTabs, DocEngineExtras],
  templateUrl: './access-control.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../document-engine-common.css', './access-control.css']
})
export class AccessControlPage {
  private readonly toast = inject(Toast);
  private readonly store = inject(DocEngineStore);

  protected readonly crumbs = DOC_CRUMBS('Access Control');
  protected readonly i = { Lock, Users, UsersRound, KeyRound, Layers, ShieldCheck, Search, Plus, Copy, Pencil, Save, X, Check, CircleCheck, ChevronLeft, ChevronRight, Folder, Shield };
  protected readonly num = num;
  protected readonly toneOf = toneOf;
  protected readonly permissions = PERMISSIONS;
  protected readonly permIcons = PERM_ICONS;
  protected readonly scopes = SCOPES;
  protected readonly scopeKinds = SCOPE_KINDS;

  protected readonly view = signal<DocView>('main');
  protected readonly extraView = computed<DocExtraView | null>(() => {
    const v = this.view();
    return v === 'main' ? null : v;
  });

  /* ----- Groups ----- */
  protected readonly groups = signal<UserGroup[]>(SEED_GROUPS.map((g) => ({ ...g })));
  protected readonly matrices = signal<Record<string, Matrix>>(Object.fromEntries(SEED_GROUPS.map((g) => [g.id, matrixFor(g.id)])));
  protected readonly groupQuery = signal('');
  protected readonly page = signal(1);
  protected readonly checked = signal(new Set<string>());
  protected readonly selectedId = signal('GRP-002');

  protected readonly filteredGroups = computed(() => {
    const q = this.groupQuery().trim().toLowerCase();
    return this.groups().filter((g) => !q || g.name.toLowerCase().includes(q));
  });
  protected readonly pageCount = computed(() => Math.max(1, Math.ceil(this.filteredGroups().length / GROUPS_PER_PAGE)));
  protected readonly pages = computed(() => Array.from({ length: this.pageCount() }, (_, i) => i + 1));
  protected readonly currentPage = computed(() => Math.min(this.page(), this.pageCount()));
  protected readonly pagedGroups = computed(() => this.filteredGroups().slice((this.currentPage() - 1) * GROUPS_PER_PAGE, this.currentPage() * GROUPS_PER_PAGE));
  protected readonly rangeLabel = computed(() => {
    const total = this.filteredGroups().length;
    if (!total) return 'Showing 0 of 0';
    const start = (this.currentPage() - 1) * GROUPS_PER_PAGE + 1;
    return `Showing ${start} – ${Math.min(start + GROUPS_PER_PAGE - 1, total)} of ${total}`;
  });
  protected readonly selectedGroup = computed(() => this.groups().find((g) => g.id === this.selectedId()) ?? this.groups()[0]);

  /* ----- KPIs ----- */
  private readonly savedPolicies = signal(0);
  protected readonly totalUsers = computed(() => this.groups().reduce((s, g) => s + g.users, 0));
  protected readonly policyCount = computed(() => KPI_SEED.policies + this.savedPolicies());
  protected readonly controlledFolders = KPI_SEED.controlledFolders;
  protected readonly compliantAccess = KPI_SEED.compliantAccess;

  protected setQuery(q: string): void {
    this.groupQuery.set(q);
    this.page.set(1);
  }

  protected goTo(p: number): void {
    this.page.set(Math.min(Math.max(1, p), this.pageCount()));
  }

  protected selectGroup(id: string): void {
    if (this.editing()) {
      this.toast.show('Save or cancel the permission changes first');
      return;
    }
    this.selectedId.set(id);
  }

  protected toggleCheck(id: string): void {
    this.checked.update((s) => {
      const next = new Set(s);
      if (next.has(id)) next.delete(id);
      else next.add(id);
      return next;
    });
  }

  protected setCheckedStatus(status: GroupStatus): void {
    const ids = this.checked();
    this.groups.update((rows) => rows.map((g) => (ids.has(g.id) ? { ...g, status } : g)));
    this.store.log('Group Status Changed', `${ids.size} groups`, status);
    this.toast.show(`${ids.size} group${ids.size === 1 ? '' : 's'} set to ${status}`);
    this.checked.set(new Set());
  }

  protected clearChecked(): void {
    this.checked.set(new Set());
  }

  /* ----- Create group drawer ----- */
  protected readonly groupDrawer = signal(false);
  protected readonly groupForm = signal<GroupForm>({ ...BLANK_GROUP });
  protected readonly groupTried = signal(false);
  protected readonly nameTaken = computed(() => {
    const n = this.groupForm().name.trim().toLowerCase();
    return !!n && this.groups().some((g) => g.name.toLowerCase() === n);
  });

  protected openGroupDrawer(): void {
    this.groupForm.set({ ...BLANK_GROUP });
    this.groupTried.set(false);
    this.groupDrawer.set(true);
  }

  protected patchGroup(patch: Partial<GroupForm>): void {
    this.groupForm.update((f) => ({ ...f, ...patch }));
  }

  protected usersInvalid(): boolean {
    const u = this.groupForm().users;
    return u === null || u === undefined || !(Number(u) >= 0) || !Number.isInteger(Number(u));
  }

  protected saveGroup(): void {
    this.groupTried.set(true);
    const f = this.groupForm();
    if (!f.name.trim() || this.nameTaken() || this.usersInvalid()) return;
    const max = this.groups().reduce((m, g) => Math.max(m, Number(g.id.replace(/\D/g, ''))), 0);
    const id = `GRP-${String(max + 1).padStart(3, '0')}`;
    this.groups.update((rows) => [...rows, { id, name: f.name.trim(), users: Number(f.users), status: f.status, description: f.description.trim() }]);
    this.matrices.update((m) => ({ ...m, [id]: matrixFor(id) }));
    this.store.log('Group Created', f.name.trim(), `${f.users} users · view-only access`);
    this.groupDrawer.set(false);
    this.setQuery('');
    this.page.set(this.pageCount());
    this.selectedId.set(id);
    this.toast.show(`Group "${f.name.trim()}" created with view-only access`);
  }

  /* ----- Permission matrix ----- */
  protected readonly editing = signal(false);
  protected readonly draft = signal<Matrix | null>(null);
  protected readonly copyMenu = signal(false);
  protected readonly matrix = computed(() => this.draft() ?? this.matrices()[this.selectedId()] ?? matrixFor(''));

  protected startEdit(): void {
    this.draft.set(this.matrix().map((r) => [...r]));
    this.editing.set(true);
  }

  protected toggleCell(p: number, s: number): void {
    if (!this.editing()) return;
    this.draft.update((m) => m && m.map((r, pi) => (pi === p ? r.map((v, si) => (si === s ? !v : v)) : r)));
  }

  protected copyFrom(id: string): void {
    const src = this.matrices()[id];
    const name = this.groups().find((g) => g.id === id)?.name ?? '';
    this.copyMenu.set(false);
    if (!src) return;
    this.draft.set(src.map((r) => [...r]));
    this.editing.set(true);
    this.toast.show(`Permissions copied from ${name} — review and save`);
  }

  protected savePermissions(): void {
    const d = this.draft();
    if (!d) return;
    this.matrices.update((m) => ({ ...m, [this.selectedId()]: d }));
    this.store.log('Permission Changed', this.selectedGroup().name, 'Group permission matrix updated');
    this.draft.set(null);
    this.editing.set(false);
    this.toast.show(`Permissions saved for ${this.selectedGroup().name}`);
  }

  protected cancelEdit(): void {
    this.draft.set(null);
    this.editing.set(false);
  }

  protected otherGroups(): UserGroup[] {
    return this.groups().filter((g) => g.id !== this.selectedId());
  }

  /* ----- Access policy + scope ----- */
  protected readonly policy = signal<PolicyForm>({ ...INITIAL_POLICY, scopes: [...INITIAL_POLICY.scopes] });
  protected readonly policyTried = signal(false);
  protected readonly addingScope = signal(false);
  protected readonly scopeChoice = signal('');
  protected readonly scopeOptions = computed(() => {
    const p = this.policy();
    const all = p.scopeKind === 'group' ? this.groups().map((g) => g.name) : SCOPE_OPTIONS[p.scopeKind];
    return all.filter((o) => !p.scopes.includes(o));
  });

  protected patchPolicy(patch: Partial<PolicyForm>): void {
    this.policy.update((p) => ({ ...p, ...patch }));
  }

  protected setScopeKind(kind: ScopeKind): void {
    if (kind === this.policy().scopeKind) return;
    // Scope values belong to one kind, so switching starts a new selection
    this.patchPolicy({ scopeKind: kind, scopes: [] });
    this.addingScope.set(true);
    this.scopeChoice.set('');
  }

  protected removeScope(s: string): void {
    this.patchPolicy({ scopes: this.policy().scopes.filter((x) => x !== s) });
  }

  protected addScope(): void {
    const s = this.scopeChoice();
    if (!s) return;
    this.patchPolicy({ scopes: [...this.policy().scopes, s] });
    this.scopeChoice.set('');
    if (!this.scopeOptions().length) this.addingScope.set(false);
  }

  protected savePolicy(): void {
    this.policyTried.set(true);
    const p = this.policy();
    if (!p.name.trim() || !p.appliesTo || !p.scopes.length) return;
    this.savedPolicies.update((n) => n + 1);
    this.store.log('Policy Saved', p.name.trim(), `Applies to ${p.appliesTo} · ${p.scopes.join(', ')}`);
    this.policyTried.set(false);
    this.toast.show(`Access policy "${p.name.trim()}" saved`);
  }

  protected resetPolicy(): void {
    this.policy.set({ ...INITIAL_POLICY, scopes: [...INITIAL_POLICY.scopes] });
    this.policyTried.set(false);
    this.addingScope.set(false);
  }

  protected closeMenus(): void {
    this.copyMenu.set(false);
  }
}
