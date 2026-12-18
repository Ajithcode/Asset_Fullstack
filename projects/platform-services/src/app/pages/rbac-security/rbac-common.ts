/** Pieces shared by the RBAC & Security pages: the engine tab bar and the in-page tabs (Access Policy, Authentication, Security Settings). */
import { Component, EventEmitter, Input, Output, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import {
  ClipboardList, FingerprintPattern, Layers, LucideAngularModule, Network, Plus, Settings, ShieldCheck, SlidersHorizontal, Trash2, Users, X
} from 'lucide-angular';
import { Toast, nextId } from '../../kit';
import {
  AUTH_SETTINGS, AuthSettings, POLICY_RULES, POLICY_TYPES, PolicyRule, RETENTION_OPTIONS, ROLES, SECURITY_SETTINGS, SSO_PROVIDERS, SecuritySettings
} from './rbac-common.data';

export type RbacTab = 'users' | 'roles' | 'module-access' | 'access-policy' | 'authentication' | 'audit-logs' | 'security-settings';
export type RbacInPageTab = 'access-policy' | 'authentication' | 'security-settings';

const BASE = '/platform-services/rbac-security/';
const TABS = [
  { id: 'users', label: 'Users', icon: Users, route: BASE + 'users' },
  { id: 'roles', label: 'Roles & Permissions', icon: Layers, route: BASE + 'roles-permissions' },
  { id: 'module-access', label: 'Module Access', icon: SlidersHorizontal, route: BASE + 'module-access' },
  { id: 'access-policy', label: 'Access Policy', icon: Network, route: '' },
  { id: 'authentication', label: 'Authentication', icon: FingerprintPattern, route: '' },
  { id: 'audit-logs', label: 'Audit Logs', icon: ClipboardList, route: BASE + 'audit-log' },
  { id: 'security-settings', label: 'Security Settings', icon: Settings, route: '' }
] as const;

export function isInPageTab(tab: RbacTab): tab is RbacInPageTab {
  return tab === 'access-policy' || tab === 'authentication' || tab === 'security-settings';
}

/**
 * Engine tab bar. Menu pages are router links; the rest switch content in the host page.
 * `select` fires for in-page tabs and for the host page's own tab (to return to the main view).
 */
@Component({
  selector: 'sps-rbac-tabs',
  standalone: true,
  imports: [RouterLink, LucideAngularModule],
  styleUrls: ['../../shared/mnt-base.css', './rbac-common.css'],
  template: `
    <nav class="rtabs" aria-label="RBAC & Security">
      @for (t of tabs; track t.id) {
        @if (t.route && t.id !== page) {
          <a class="rtab" [routerLink]="t.route"><lucide-icon [img]="t.icon" [size]="20" />{{ t.label }}</a>
        } @else {
          <button type="button" class="rtab" [class.active]="active === t.id" [attr.aria-current]="active === t.id ? 'page' : null"
            (click)="select.emit(t.id)"><lucide-icon [img]="t.icon" [size]="20" />{{ t.label }}</button>
        }
      }
    </nav>
  `
})
export class RbacTabs {
  /** Tab of the host page (a routed tab) */
  @Input({ required: true }) page: RbacTab = 'users';
  @Input({ required: true }) active: RbacTab = 'users';
  @Output() readonly select = new EventEmitter<RbacTab>();
  protected readonly tabs = TABS;
}

/** Content of the in-page tabs, shared by every RBAC page */
@Component({
  selector: 'sps-rbac-extra',
  standalone: true,
  imports: [FormsModule, LucideAngularModule],
  styleUrls: ['../../shared/mnt-base.css', '../../kit/kit.css', './rbac-common.css'],
  templateUrl: './rbac-extra.html'
})
export class RbacExtra {
  @Input({ required: true }) kind: RbacInPageTab = 'access-policy';
  private readonly toast = inject(Toast);
  protected readonly Plus = Plus;
  protected readonly Trash2 = Trash2;
  protected readonly X = X;
  protected readonly ShieldCheck = ShieldCheck;

  protected readonly policyTypes = POLICY_TYPES;
  protected readonly roleNames = ['All Roles', ...ROLES.map((r) => r.name)];
  protected readonly ssoProviders = SSO_PROVIDERS;
  protected readonly retentionOptions = RETENTION_OPTIONS;

  /* ----- Access Policy ----- */
  protected readonly rules = signal<PolicyRule[]>(POLICY_RULES.map((r) => ({ ...r })));
  protected readonly ruleSearch = signal('');
  protected readonly ruleType = signal('');
  protected readonly filteredRules = computed(() => {
    const q = this.ruleSearch().trim().toLowerCase();
    const type = this.ruleType();
    return this.rules().filter((r) => (!type || r.type === type) && (!q || `${r.name} ${r.appliesTo}`.toLowerCase().includes(q)));
  });
  protected readonly enabledRules = computed(() => this.rules().filter((r) => r.enabled).length);
  protected adding = false;
  protected ruleDraft = this.blankRule();
  protected ruleTried = false;

  private blankRule(): Omit<PolicyRule, 'id'> {
    return { name: '', type: 'IP Restriction', appliesTo: 'All Roles', effect: 'Allow', enabled: true };
  }

  protected startRule(): void {
    this.adding = true;
    this.ruleTried = false;
    this.ruleDraft = this.blankRule();
  }

  protected saveRule(): void {
    this.ruleTried = true;
    if (!this.ruleDraft.name.trim()) return;
    const id = nextId(this.rules().map((r) => r.id), 'PR-', 2);
    this.rules.update((list) => [{ ...this.ruleDraft, name: this.ruleDraft.name.trim(), id }, ...list]);
    this.adding = false;
    this.toast.show(`Policy rule "${this.ruleDraft.name.trim()}" added`);
  }

  protected toggleRule(rule: PolicyRule): void {
    this.rules.update((list) => list.map((r) => (r.id === rule.id ? { ...r, enabled: !r.enabled } : r)));
    this.toast.show(`${rule.name}: ${rule.enabled ? 'disabled' : 'enabled'}`);
  }

  protected deleteRule(rule: PolicyRule): void {
    this.rules.update((list) => list.filter((r) => r.id !== rule.id));
    this.toast.show(`Policy rule "${rule.name}" deleted`);
  }

  /* ----- Authentication ----- */
  private savedAuth: AuthSettings = { ...AUTH_SETTINGS };
  protected auth: AuthSettings = { ...AUTH_SETTINGS };
  protected authTried = false;

  protected authErrors(): Partial<Record<keyof AuthSettings, string>> {
    const a = this.auth;
    const e: Partial<Record<keyof AuthSettings, string>> = {};
    if (!(a.sessionTimeout >= 5 && a.sessionTimeout <= 480)) e.sessionTimeout = 'Enter 5 – 480 minutes';
    if (!(a.minLength >= 8 && a.minLength <= 64)) e.minLength = 'Enter 8 – 64 characters';
    if (!(a.expiryDays >= 0 && a.expiryDays <= 365)) e.expiryDays = 'Enter 0 – 365 days (0 = never)';
    if (!(a.lockoutAttempts >= 1 && a.lockoutAttempts <= 10)) e.lockoutAttempts = 'Enter 1 – 10 attempts';
    if (!(a.lockoutMinutes >= 1)) e.lockoutMinutes = 'Required';
    if (a.mfaRequired && !a.authenticatorApp && !a.smsOtp && !a.emailOtp && !a.biometric) e.mfaRequired = 'Pick at least one MFA method';
    return e;
  }

  protected saveAuth(): void {
    this.authTried = true;
    if (Object.keys(this.authErrors()).length) return;
    this.savedAuth = { ...this.auth };
    this.authTried = false;
    this.toast.show('Authentication settings saved');
  }

  protected resetAuth(): void {
    this.auth = { ...this.savedAuth };
    this.authTried = false;
  }

  /* ----- Security Settings ----- */
  private savedSec: SecuritySettings = { ...SECURITY_SETTINGS, allowlist: [...SECURITY_SETTINGS.allowlist] };
  protected sec: SecuritySettings = { ...SECURITY_SETTINGS, allowlist: [...SECURITY_SETTINGS.allowlist] };
  protected newIp = '';
  protected ipError = '';
  protected secTried = false;

  protected addIp(): void {
    const ip = this.newIp.trim();
    const valid = /^(\d{1,3})(\.\d{1,3}){3}(\/(\d|[12]\d|3[0-2]))?$/.test(ip) && ip.split('/')[0].split('.').every((p) => Number(p) <= 255);
    if (!valid) { this.ipError = 'Enter an IPv4 address or CIDR range, e.g. 10.20.0.0/16'; return; }
    if (this.sec.allowlist.includes(ip)) { this.ipError = 'Already in the list'; return; }
    this.sec.allowlist = [...this.sec.allowlist, ip];
    this.newIp = '';
    this.ipError = '';
  }

  protected removeIp(ip: string): void {
    this.sec.allowlist = this.sec.allowlist.filter((x) => x !== ip);
  }

  protected secError(): string {
    return this.sec.concurrentSessions >= 1 && this.sec.concurrentSessions <= 10 ? '' : 'Enter 1 – 10 sessions';
  }

  protected saveSec(): void {
    this.secTried = true;
    if (this.secError()) return;
    this.savedSec = { ...this.sec, allowlist: [...this.sec.allowlist] };
    this.secTried = false;
    this.toast.show('Security settings saved');
  }

  protected resetSec(): void {
    this.sec = { ...this.savedSec, allowlist: [...this.savedSec.allowlist] };
    this.newIp = '';
    this.ipError = '';
    this.secTried = false;
  }
}
