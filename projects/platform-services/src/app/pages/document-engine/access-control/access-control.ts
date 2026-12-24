import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { EMPTY, expand, map, reduce } from 'rxjs';
import {
  Check, ChevronLeft, ChevronRight, CircleCheck, Copy, Download, Eye, Folder, KeyRound, Layers, Lock, LucideAngularModule, LucideIconData, Pencil,
  Plus, Save, Search, Settings, Shield, ShieldCheck, Trash2, Users, UsersRound, X
} from 'lucide-angular';
import { MkPageHead, MkToast, Toast, num, toneOf } from '../../../kit';
import { batch, batchText } from '../../../shared/platform-api';
import { DOC_API, DOC_CRUMBS, DocEngineStore, DocEngineTabs, DocExtraView, DocView } from '../document-engine-common';
import { DocEngineExtras } from '../document-engine-extras';
import {
  GROUPS_PER_PAGE, GroupStatus, INITIAL_POLICY, KPI_SEED, Matrix, PERMISSIONS, PolicyForm, SCOPES, SCOPE_KINDS, SCOPE_OPTIONS, SEED_GROUPS, ScopeKind,
  UserGroup, matrixFor
} from './access-control.data';

type Member = { type: string; principal: string; name: string | null };
interface ApiGroups { items: { id: string; groupName: string; users: number; status: GroupStatus; description: string | null }[]; page: number; pages: number }
interface ApiPermission { scope: string; scopeName?: string; actions: string[] }
interface ApiGroup { id: string; name: string; description: string | null; status: GroupStatus; members: Member[]; permissions: ApiPermission[] }
interface ApiPolicy {
  id: string; name: string; description: string | null; groupId: string; status: GroupStatus; scopeType: string; scopes: { type: string; value: string; label: string }[]; permissions: string[];
}
interface ApiOptions {
  permissions: { key: string; label: string }[]; scopes: { scope: string; name: string; path: string }[]; documentTypes: string[]; tags: string[]; modules: string[];
}
interface ApiPeople { users: { key: string; name: string; role: string | null }[]; roles: string[] }
interface ApiFigures { users: number; policies: number; controlledFolders: number; compliantAccessPercent: number | null }

const NO_GROUP: UserGroup = { id: '', name: '–', users: 0, status: 'Active', description: '' };
const API_POLICY: PolicyForm = { name: '', description: '', appliesTo: '', status: 'Active', scopeKind: 'folder', scopes: [] };
const SCOPE_TYPES: Record<ScopeKind, string> = { folder: 'Folder / Document Type', module: 'Module', group: 'User / Group', metadata: 'Metadata' };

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
  private readonly http = inject(HttpClient);
  protected readonly store = inject(DocEngineStore);
  protected readonly api = this.store.api;

  protected readonly crumbs = DOC_CRUMBS('Access Control');
  protected readonly i = { Lock, Users, UsersRound, KeyRound, Layers, ShieldCheck, Search, Plus, Copy, Pencil, Save, X, Check, CircleCheck, ChevronLeft, ChevronRight, Folder, Shield };
  protected readonly num = num;
  protected readonly toneOf = toneOf;
  private readonly options = signal<ApiOptions | null>(null);
  private readonly people = signal<ApiPeople>({ users: [], roles: [] });
  private readonly figures = signal<ApiFigures | null>(null);
  /** Rows and columns of the matrix */
  protected readonly permissions = computed<readonly string[]>(() => (this.api ? this.options()?.permissions.map((p) => p.label) ?? [] : PERMISSIONS));
  protected readonly permIcons = PERM_ICONS;
  protected readonly scopes = computed<readonly string[]>(() => (this.api ? this.options()?.scopes.map((s) => s.name) ?? [] : SCOPES));
  protected readonly scopePaths = computed<readonly string[]>(() => (this.api ? this.options()?.scopes.map((s) => s.path) ?? [] : SCOPES));
  protected readonly scopeKinds = SCOPE_KINDS;

  protected readonly view = signal<DocView>('main');
  protected readonly extraView = computed<DocExtraView | null>(() => {
    const v = this.view();
    return v === 'main' ? null : v;
  });

  /* ----- Groups ----- */
  protected readonly groups = signal<UserGroup[]>(this.api ? [] : SEED_GROUPS.map((g) => ({ ...g })));
  protected readonly matrices = signal<Record<string, Matrix>>(Object.fromEntries(SEED_GROUPS.map((g) => [g.id, matrixFor(g.id)])));
  /** Api mode: the groups read in full (members and permissions) */
  private readonly read = signal<Record<string, ApiGroup>>({});
  protected readonly groupQuery = signal('');
  protected readonly page = signal(1);
  protected readonly checked = signal(new Set<string>());
  protected readonly selectedId = signal(this.api ? '' : 'GRP-002');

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
  protected readonly selectedGroup = computed(() => this.groups().find((g) => g.id === this.selectedId()) ?? this.groups()[0] ?? NO_GROUP);

  /* ----- KPIs ----- */
  private readonly savedPolicies = signal(0);
  protected readonly totalUsers = computed(() => (this.api ? this.figures()?.users ?? 0 : this.groups().reduce((s, g) => s + g.users, 0)));
  protected readonly policyCount = computed(() => (this.api ? this.figures()?.policies ?? 0 : KPI_SEED.policies + this.savedPolicies()));
  protected readonly controlledFolders = computed(() => (this.api ? this.figures()?.controlledFolders ?? 0 : KPI_SEED.controlledFolders));
  protected readonly compliantAccess = computed(() => {
    const percent = this.api ? this.figures()?.compliantAccessPercent ?? null : KPI_SEED.compliantAccess;
    return percent === null ? '–' : `${percent}%`;
  });

  /* ----- Server (api mode) ----- */
  constructor() {
    this.store.read('options', this.http.get<ApiOptions>(`${DOC_API}/access/options`), (o) => this.options.set(o));
    this.store.read('people', this.http.get<ApiPeople>(`${DOC_API}/access/people`), (p) => this.people.set(p));
    this.reload();
    this.readPolicies();
  }

  /** The groups (all pages), the open one in full, and the figures */
  private reload(): void {
    const page = (n: number) => this.http.get<ApiGroups>(`${DOC_API}/groups`, { params: { page: n, pageSize: 200 } });
    this.store.read('groups', page(1).pipe(
      expand((p) => (p.page < p.pages ? page(p.page + 1) : EMPTY)), map((p) => p.items), reduce((all, items) => [...all, ...items], [] as ApiGroups['items'])), (rows) => {
      this.groups.set(rows.map((g) => ({ id: g.id, name: g.groupName, users: g.users, status: g.status, description: g.description ?? '' })));
      const here = new Set(rows.map((g) => g.id));
      this.checked.update((s) => new Set([...s].filter((id) => here.has(id))));
      if (!here.has(this.selectedId())) {
        this.cancelEdit();
        this.selectedId.set(rows[0]?.id ?? '');
      }
      this.readGroup();
    });
    this.store.read('figures', this.http.get<ApiFigures>(`${DOC_API}/access/summary`), (f) => this.figures.set(f));
  }

  private readGroup(): void {
    const id = this.selectedId();
    if (id) this.store.read('group', this.http.get<{ group: ApiGroup }>(`${DOC_API}/groups/${id}`), (g) => this.read.update((all) => ({ ...all, [id]: g.group })));
  }

  private toMatrix(given: ApiPermission[]): Matrix {
    const o = this.options();
    return (o?.permissions ?? []).map((p) => o!.scopes.map((s) => !!given.find((g) => g.scope === s.scope)?.actions.includes(p.key)));
  }

  /** The matrix of the open group is there, to be changed */
  protected readonly ready = computed(() => !this.api || (!!this.options() && !!this.read()[this.selectedId()]));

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
    this.readGroup();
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
    if (this.api) {
      const rows = this.groups().filter((g) => ids.has(g.id) && g.status !== status);
      if (!rows.length) { this.toast.show(`Already ${status.toLowerCase()}`); return; }
      this.store.save(batch(rows, (g) => g.name, (g) => this.http.put(`${DOC_API}/groups/${g.id}`, { status })), (refused) => {
        this.toast.show(batchText(rows.length, refused, `group${rows.length === 1 ? '' : 's'} set to ${status}`));
        this.checked.set(new Set());
      }, () => this.reload());
      return;
    }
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
    return !!n && this.groups().some((g) => g.name.toLowerCase() === n && g.id !== this.groupId());
  });

  /** Api mode: the group being changed ('' for a new one), its members, and whether they were changed */
  protected readonly groupId = signal('');
  protected readonly members = signal<Member[]>([]);
  private readonly membersChanged = signal(false);
  protected readonly confirmGroup = signal(false);
  protected readonly memberChoices = computed(() => {
    const has = (type: string, principal: string) => this.members().some((m) => m.type === type && m.principal === principal);
    return {
      roles: this.people().roles.filter((r) => !has('Role', r)),
      users: this.people().users.filter((u) => !has('User', u.key))
    };
  });

  protected addMember(value: string): void {
    if (!value) return;
    const type = value.slice(0, 4);
    const principal = value.slice(5);
    const name = type === 'User' ? this.people().users.find((u) => u.key === principal)?.name ?? principal : principal;
    this.members.update((m) => [...m, { type, principal, name }]);
    this.membersChanged.set(true);
  }

  protected removeMember(member: Member): void {
    this.members.update((all) => all.filter((m) => m !== member));
    this.membersChanged.set(true);
  }

  protected editGroup(): void {
    const g = this.read()[this.selectedId()];
    if (!g) return;
    this.openGroupDrawer();
    this.groupId.set(g.id);
    this.groupForm.set({ name: g.name, users: 0, status: g.status, description: g.description ?? '' });
    this.members.set([...g.members]);
  }

  private sendGroup(f: GroupForm): void {
    const id = this.groupId();
    const name = f.name.trim();
    const members = this.members().map(({ type, principal }) => ({ type, principal }));
    const body = { name, description: f.description.trim(), status: f.status };
    const call = id
      ? this.http.put<{ group: ApiGroup }>(`${DOC_API}/groups/${id}`, this.membersChanged() ? { ...body, members } : body)
      : this.http.post<{ group: ApiGroup }>(`${DOC_API}/groups`, { ...body, members, permissions: [{ scope: 'all', actions: ['View'] }] });
    this.store.save(call, (r) => {
      this.groupDrawer.set(false);
      this.toast.show(id ? `Group "${name}" saved` : `Group "${name}" created with view-only access`);
      if (id) return;
      this.setQuery('');
      this.cancelEdit();
      this.groups.update((rows) => [...rows, { id: r.group.id, name, users: members.length, status: f.status, description: body.description }]);
      this.selectedId.set(r.group.id);
    }, () => this.reload());
  }

  protected deleteGroup(): void {
    if (!this.confirmGroup()) { this.confirmGroup.set(true); return; }
    const name = this.groupForm().name;
    this.store.save(this.http.delete(`${DOC_API}/groups/${this.groupId()}`), () => { this.groupDrawer.set(false); this.toast.show(`Group "${name}" deleted`); }, () => this.reload());
  }

  protected openGroupDrawer(): void {
    this.groupId.set('');
    this.members.set([]);
    this.membersChanged.set(false);
    this.confirmGroup.set(false);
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
    if (this.api && f.name.trim() && !this.nameTaken()) { this.sendGroup(f); return; }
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
  protected readonly matrix = computed(() => this.draft()
    ?? (this.api ? this.toMatrix(this.read()[this.selectedId()]?.permissions ?? []) : this.matrices()[this.selectedId()] ?? matrixFor('')));

  protected startEdit(): void {
    this.draft.set(this.matrix().map((r) => [...r]));
    this.editing.set(true);
  }

  protected toggleCell(p: number, s: number): void {
    if (!this.editing()) return;
    this.draft.update((m) => m && m.map((r, pi) => (pi === p ? r.map((v, si) => (si === s ? !v : v)) : r)));
  }

  protected copyFrom(id: string): void {
    if (this.api) {
      const to = this.selectedId();
      this.copyMenu.set(false);
      this.store.read('copy', this.http.get<{ group: ApiGroup }>(`${DOC_API}/groups/${id}`), ({ group }) => {
        if (this.selectedId() !== to) return;
        this.draft.set(this.toMatrix(group.permissions));
        this.editing.set(true);
        this.toast.show(`Permissions copied from ${group.name} — review and save`);
      });
      return;
    }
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
    if (this.api) {
      const { permissions: rows, scopes } = this.options()!;
      const permissions = scopes.map((s, si) => ({ scope: s.scope, actions: rows.filter((_, pi) => d[pi][si]).map((p) => p.key) })).filter((p) => p.actions.length);
      const { id, name } = this.selectedGroup();
      this.store.save(this.http.put<{ group: ApiGroup }>(`${DOC_API}/groups/${id}/permissions`, { permissions }), (r) => {
        this.read.update((all) => ({ ...all, [id]: r.group }));
        this.cancelEdit();
        this.toast.show(`Permissions saved for ${name}`);
      }, () => this.reload());
      return;
    }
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
  protected readonly policy = signal<PolicyForm>(this.blankPolicy());
  protected readonly policyTried = signal(false);
  protected readonly addingScope = signal(false);
  protected readonly scopeChoice = signal('');
  /** What can be added to the scope; in api mode a value is "Type:id" */
  protected readonly scopeOptions = computed<{ value: string; label: string }[]>(() => {
    const p = this.policy();
    const all = this.api ? this.apiScopes(p.scopeKind) : (p.scopeKind === 'group' ? this.groups().map((g) => g.name) : SCOPE_OPTIONS[p.scopeKind]).map((o) => ({ value: o, label: o }));
    return all.filter((o) => !p.scopes.includes(o.value));
  });

  private apiScopes(kind: ScopeKind): { value: string; label: string }[] {
    const o = this.options();
    if (!o) return [];
    const types = o.documentTypes.map((t) => ({ value: `DocumentType:${t}`, label: `${t} (document type)` }));
    if (kind === 'folder') return [...o.scopes.filter((s) => s.scope !== 'all').map((s) => ({ value: `Folder:${s.scope}`, label: s.path })), ...types];
    if (kind === 'module') return o.modules.map((m) => ({ value: `Module:${m}`, label: m }));
    if (kind === 'metadata') return [...o.tags.map((t) => ({ value: `Tag:${t}`, label: `${t} (tag)` })), ...types];
    return [...this.groups().map((g) => ({ value: `Group:${g.id}`, label: `${g.name} (group)` })), ...this.people().users.map((u) => ({ value: `User:${u.key}`, label: u.name }))];
  }

  protected scopeLabel(value: string): string {
    if (!this.api) return value;
    return this.apiScopes(this.policy().scopeKind).find((o) => o.value === value)?.label
      ?? this.policies().flatMap((p) => p.scopes).find((s) => `${s.type}:${s.value}` === value)?.label ?? value.slice(value.indexOf(':') + 1);
  }

  /** Api mode: the saved policies, the one in the form ('' for a new one) and what it allows */
  protected readonly policies = signal<ApiPolicy[]>([]);
  protected readonly policyId = signal('');
  protected readonly policyPerms = signal<string[]>(['View']);
  protected readonly permKeys = computed(() => this.options()?.permissions ?? []);
  protected readonly confirmPolicy = signal(false);

  private blankPolicy(): PolicyForm {
    const p = this.api ? API_POLICY : INITIAL_POLICY;
    return { ...p, scopes: [...p.scopes] };
  }

  private readPolicies(): void {
    this.store.read('policies', this.http.get<ApiPolicy[]>(`${DOC_API}/policies`), (rows) => this.policies.set(rows));
  }

  protected openPolicy(id: string): void {
    const p = this.policies().find((x) => x.id === id);
    this.policyId.set(p?.id ?? '');
    this.policyTried.set(false);
    this.confirmPolicy.set(false);
    this.addingScope.set(false);
    this.policyPerms.set(p ? [...p.permissions] : ['View']);
    this.policy.set(p ? {
      name: p.name, description: p.description ?? '', appliesTo: p.groupId, status: p.status, scopes: p.scopes.map((s) => `${s.type}:${s.value}`),
      scopeKind: (Object.keys(SCOPE_TYPES) as ScopeKind[]).find((k) => SCOPE_TYPES[k] === p.scopeType) ?? 'folder'
    } : this.blankPolicy());
  }

  protected togglePolicyPerm(key: string): void {
    this.policyPerms.update((all) => (all.includes(key) ? all.filter((k) => k !== key) : [...all, key]));
  }

  private sendPolicy(p: PolicyForm): void {
    if (!this.policyPerms().length) return;
    const id = this.policyId();
    const body = {
      name: p.name.trim(), description: p.description.trim(), appliesTo: p.appliesTo, status: p.status, scopeType: SCOPE_TYPES[p.scopeKind], permissions: this.policyPerms(),
      scopes: p.scopes.map((s) => ({ type: s.slice(0, s.indexOf(':')), value: s.slice(s.indexOf(':') + 1) }))
    };
    const call = id ? this.http.put<ApiPolicy>(`${DOC_API}/policies/${id}`, body) : this.http.post<ApiPolicy>(`${DOC_API}/policies`, body);
    this.store.save(call, (saved) => {
      this.policies.update((all) => (id ? all.map((x) => (x.id === id ? saved : x)) : [...all, saved]));
      this.openPolicy(saved.id);
      this.toast.show(`Access policy "${saved.name}" saved`);
    }, () => { this.readPolicies(); this.reload(); });
  }

  protected deletePolicy(): void {
    if (!this.confirmPolicy()) { this.confirmPolicy.set(true); return; }
    const { name } = this.policy();
    this.store.save(this.http.delete(`${DOC_API}/policies/${this.policyId()}`), () => { this.openPolicy(''); this.toast.show(`Access policy "${name}" deleted`); },
      () => { this.readPolicies(); this.reload(); });
  }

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
    if (this.api) { this.sendPolicy(p); return; }
    this.savedPolicies.update((n) => n + 1);
    this.store.log('Policy Saved', p.name.trim(), `Applies to ${p.appliesTo} · ${p.scopes.join(', ')}`);
    this.policyTried.set(false);
    this.toast.show(`Access policy "${p.name.trim()}" saved`);
  }

  protected resetPolicy(): void {
    if (this.api) { this.openPolicy(this.policyId()); return; }
    this.policy.set(this.blankPolicy());
    this.policyTried.set(false);
    this.addingScope.set(false);
  }

  protected closeMenus(): void {
    this.copyMenu.set(false);
  }
}
