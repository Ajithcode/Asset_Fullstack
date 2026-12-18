import { Component, computed, inject, signal } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { FormsModule } from '@angular/forms';
import {
  Briefcase, Building2, Calendar, ChevronLeft, ChevronRight, CircleCheck, CirclePause, Clock, Download, EllipsisVertical, Globe, KeyRound, Lock,
  LucideAngularModule, Pencil, Phone, Plus, Search, ShieldUser, Upload, User, UserPlus, Users, X
} from 'lucide-angular';
import { Kpi, MkKpis, MkPageHead, MkToast, Toast, dateTimeLabel, downloadCsv, initials, num, pct } from '../../../kit';
import { RbacExtra, RbacTab, RbacTabs, isInPageTab } from '../rbac-common';
import {
  AUDIT_LOGS, DEPARTMENTS, RbacUser, ROLES, ROLE_MODULES, TIME_ZONES, USERS, UserStatus, auditTime, pageList, roleByName
} from '../rbac-common.data';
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
}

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
  imports: [FormsModule, NgTemplateOutlet, LucideAngularModule, MkPageHead, MkKpis, MkToast, RbacTabs, RbacExtra],
  templateUrl: './users.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../rbac-common.css', './users.css'],
  host: { '(document:click)': 'menuFor.set(null)' }
})
export class UsersPage {
  private readonly toast = inject(Toast);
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
  protected readonly roleModules = ROLE_MODULES;
  protected readonly departments = DEPARTMENTS;
  protected readonly timeZones = TIME_ZONES;
  protected readonly statuses = USER_STATUSES;
  protected readonly detailTabs = DETAIL_TABS;
  protected readonly initials = initials;
  protected readonly roleByName = roleByName;

  protected readonly users = signal<RbacUser[]>(USERS.map((u) => ({ ...u })));

  /* ----- KPIs ----- */
  protected readonly kpis = computed<Kpi[]>(() => {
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
    const q = this.search().trim().toLowerCase();
    const status = this.statusFilter();
    const role = this.roleFilter();
    return this.users().filter((u) =>
      (!status || u.status === status) && (!role || u.role === role) &&
      (!q || `${u.username} ${u.fullName} ${u.email} ${u.department}`.toLowerCase().includes(q)));
  });
  protected readonly pageCount = computed(() => Math.max(1, Math.ceil(this.filtered().length / USERS_PAGE_SIZE)));
  protected readonly pageRows = computed(() => {
    const p = Math.min(this.page(), this.pageCount());
    return this.filtered().slice((p - 1) * USERS_PAGE_SIZE, p * USERS_PAGE_SIZE);
  });
  protected readonly pages = computed(() => pageList(Math.min(this.page(), this.pageCount()), this.pageCount()));
  protected readonly showing = computed(() => {
    const n = this.filtered().length;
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
  protected readonly checked = signal<ReadonlySet<string>>(new Set(['rex.kumar']));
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
    this.users.update((list) => list.map((u) => (names.has(u.username) ? { ...u, status } : u)));
    this.toast.show(`${names.size} user(s) set to ${status}`);
    this.checked.set(new Set());
  }

  protected exportUsers(): void {
    const names = this.checked();
    const rows = names.size ? this.users().filter((u) => names.has(u.username)) : this.filtered();
    downloadCsv('rbac-users', ['User Name', 'Full Name', 'Email', 'Department', 'Role', 'Status', 'Last Login', 'MFA'],
      rows.map((u) => [u.username, u.fullName, u.email, u.department, u.role, u.status, u.lastLogin, u.mfa ? 'Yes' : 'No']));
  }

  /* ----- Selection / detail panel ----- */
  protected readonly selectedName = signal('rex.kumar');
  protected readonly selected = computed<RbacUser | null>(() => this.users().find((u) => u.username === this.selectedName()) ?? this.users()[0] ?? null);
  protected readonly detailTab = signal<DetailTab>('Profile');
  protected readonly activity = computed(() => {
    const u = this.selected();
    return u ? AUDIT_LOGS.filter((l) => l.user === u.username).slice(0, 6) : [];
  });
  protected readonly failedLogins = computed(() => this.activity().filter((l) => l.result !== 'Success').length);
  protected readonly auditTime = auditTime;
  protected roleDraft = USERS[0].role;

  protected select(u: RbacUser): void {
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
    this.patch(u.username, { status });
    this.menuFor.set(null);
    const verb = status === 'Locked' ? 'locked' : status === 'Inactive' ? 'deactivated' : u.status === 'Locked' ? 'unlocked' : 'activated';
    this.toast.show(`${u.fullName} ${verb}`);
  }

  protected sendLink(u: RbacUser, what: 'invite' | 'reset' | 'sessions'): void {
    this.menuFor.set(null);
    const msg = { invite: `Invitation re-sent to ${u.email}`, reset: `Password reset link sent to ${u.email}`, sessions: `All sessions of ${u.fullName} signed out` }[what];
    this.toast.show(msg);
  }

  protected remove(u: RbacUser): void {
    if (this.confirmDelete() !== u.username) { this.confirmDelete.set(u.username); return; }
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
    return { username: '', fullName: '', email: '', department: '', role: '', designation: '', mobile: '', timeZone: TIME_ZONES[0], mfa: true, sendInvite: true };
  }

  protected openAdd(): void {
    this.editing = null;
    this.form = this.blankForm();
    this.tried = false;
    this.drawerOpen.set(true);
  }

  protected openEdit(u: RbacUser): void {
    this.menuFor.set(null);
    this.editing = u.username;
    this.form = { username: u.username, fullName: u.fullName, email: u.email, department: u.department, role: u.role, designation: u.designation,
      mobile: u.mobile, timeZone: u.timeZone, mfa: u.mfa, sendInvite: false };
    this.tried = false;
    this.drawerOpen.set(true);
  }

  protected errors(): Partial<Record<keyof UserForm, string>> {
    const f = this.form;
    const e: Partial<Record<keyof UserForm, string>> = {};
    if (!this.editing) {
      if (!/^[a-z0-9._-]{3,}$/.test(f.username.trim())) e.username = 'Use 3+ lowercase letters, digits, dot or dash';
      else if (this.users().some((u) => u.username === f.username.trim())) e.username = 'This user name is already taken';
    }
    if (!f.fullName.trim()) e.fullName = 'Full name is required';
    if (!/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(f.email.trim())) e.email = 'Enter a valid email address';
    if (!f.department) e.department = 'Select a department';
    if (!f.role) e.role = 'Select a role';
    return e;
  }

  protected save(): void {
    this.tried = true;
    if (Object.keys(this.errors()).length) return;
    const f = this.form;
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

  /* ----- Import ----- */
  protected importCsv(input: HTMLInputElement): void {
    const file = input.files?.[0];
    if (!file) return;
    file.text().then((text) => {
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
