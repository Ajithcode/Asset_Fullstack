/** Pieces shared by the RBAC & Security pages: the engine tab bar and the in-page tabs (Access Policy, Authentication, Security Settings). */
import { Component, EventEmitter, Input, OnChanges, Output, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import {
  ClipboardList, FingerprintPattern, Layers, LucideAngularModule, Network, Plus, Settings, ShieldCheck, SlidersHorizontal, Trash2, Users, X
} from 'lucide-angular';
import { Toast, nextId } from '../../kit';
import {
  AUTH_SETTINGS, AuthSettings, POLICY_RULES, POLICY_TYPES, PolicyRule, RETENTION_OPTIONS, ROLES, SECURITY_SETTINGS, SSO_PROVIDERS, SecuritySettings
} from './rbac-common.data';
import { ApiHours, RbacStore, parts } from './rbac-store';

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

/** Checkboxes for the sites of Master Data (api mode); chosen sites that are gone from there stay in the list */
@Component({
  selector: 'sps-rbac-sites',
  standalone: true,
  styleUrls: ['../../shared/mnt-base.css', './rbac-common.css'],
  template: `
    @for (g of store.sites(); track g.name) {
      <div class="site-group"><strong>{{ g.name }}</strong>
        @for (s of g.sites; track s.id) { <label class="check"><input type="checkbox" [checked]="chosen.includes(s.id)" (change)="toggle(s.id)" />{{ s.name }}</label> }
      </div>
    } @empty { <span class="muted">{{ store.emptyText('sites', 'No sites in Master Data yet.') }}</span> }
    @for (id of gone(); track id) { <label class="check"><input type="checkbox" checked (change)="toggle(id)" />Site no longer in Master Data</label> }
  `
})
export class RbacSitePicker {
  @Input({ required: true }) chosen: string[] = [];
  @Output() readonly chosenChange = new EventEmitter<string[]>();
  protected readonly store = inject(RbacStore);

  protected gone(): string[] {
    const known = new Set(this.store.sites().flatMap((g) => g.sites.map((s) => s.id)));
    return known.size ? this.chosen.filter((id) => !known.has(id)) : [];
  }

  protected toggle(id: string): void {
    this.chosenChange.emit(this.chosen.includes(id) ? this.chosen.filter((x) => x !== id) : [...this.chosen, id]);
  }
}

const DAYS = [{ value: 1, name: 'Mon' }, { value: 2, name: 'Tue' }, { value: 3, name: 'Wed' }, { value: 4, name: 'Thu' }, { value: 5, name: 'Fri' }, { value: 6, name: 'Sat' }, { value: 0, name: 'Sun' }];
const myZone = (): string => Intl.DateTimeFormat().resolvedOptions().timeZone || 'UTC';

export const customHours = (): ApiHours => ({ mode: 'Custom', days: [1, 2, 3, 4, 5], start: '09:00', end: '18:00', timeZone: myZone() });

/** Days and hours of a time rule (api mode); changes `hours` itself */
@Component({
  selector: 'sps-rbac-hours',
  standalone: true,
  imports: [FormsModule],
  styleUrls: ['../../shared/mnt-base.css', './rbac-common.css'],
  template: `
    <div class="inline method-list">
      @for (d of days; track d.value) { <label class="check"><input type="checkbox" [checked]="hours.days.includes(d.value)" (change)="toggle(d.value)" />{{ d.name }}</label> }
    </div>
    <div class="inline method-list">
      <label class="field"><span class="field-label">From</span><input class="control" type="time" [(ngModel)]="hours.start" name="hoursStart" /></label>
      <label class="field"><span class="field-label">To</span><input class="control" type="time" [(ngModel)]="hours.end" name="hoursEnd" /></label>
      <span class="muted">{{ hours.timeZone }}{{ hours.start && hours.end && hours.end <= hours.start ? ' · until the next day' : '' }}</span>
    </div>
  `
})
export class RbacHours {
  @Input({ required: true }) hours!: ApiHours;
  protected readonly days = DAYS;

  protected toggle(day: number): void {
    this.hours.days = this.hours.days.includes(day) ? this.hours.days.filter((d) => d !== day) : [...this.hours.days, day];
  }
}

/* ----- What the server answers for the in-page tabs ----- */

interface ApiPolicy {
  id: string; code: string; name: string; type: string; typeLabel: string; effect: 'Allow' | 'Deny'; appliesTo: string; enabled: boolean;
  ipRanges: string[]; timeLabel: string | null; moduleKey: string | null; fields: string[]; maxSessions: number | null;
}
interface ApiPolicyModule { key: string; name: string; fields: { key: string; label: string }[] }
interface ApiPolicyOptions { types: { value: string; label: string }[]; roles: { code: string; name: string; status: string }[]; modules: ApiPolicyModule[] }
interface ApiSession { idleTimeoutMinutes: number; absoluteTimeoutHours: number; maxConcurrentSessions: number }
interface ApiAuth {
  password: { minLength: number; requireUppercase: boolean; requireLowercase: boolean; requireDigit: boolean; requireSymbol: boolean; expiryDays: number };
  mfa: { enforcement: string; methods: string[] };
  sso: { enabled: boolean; provider: string | null; metadataUrl: string | null; clientIdentifier: string | null };
  session: ApiSession;
  lockout: { maxFailedAttempts: number; lockoutMinutes: number };
}
interface ApiSecurity {
  session: ApiSession; trustedNetworks: string[]; approveNewDevices: boolean; notifyPrivilegeChange: boolean; maskPersonalData: boolean; auditRetentionDays: number;
}

const SSO_KEYS: Record<string, string> = {
  'Microsoft Entra ID': 'MicrosoftEntra', Okta: 'Okta', 'Google Workspace': 'Google', 'OpenID Connect': 'Oidc', 'SAML 2.0': 'Saml'
};
const MFA_KEYS = { authenticatorApp: 'AuthenticatorApp', smsOtp: 'Sms', emailOtp: 'Email', biometric: 'Biometric' } as const;

/** What the fields of the rule form hold beyond the sample's four (api mode) */
const blankRuleMore = () => ({ role: '', ranges: '', hours: 'BusinessHours', custom: customHours(), moduleKey: '', fields: [] as string[], sessions: 1 });

/** Content of the in-page tabs, shared by every RBAC page */
@Component({
  selector: 'sps-rbac-extra',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, RbacHours],
  styleUrls: ['../../shared/mnt-base.css', '../../kit/kit.css', './rbac-common.css'],
  templateUrl: './rbac-extra.html'
})
export class RbacExtra implements OnChanges {
  @Input({ required: true }) kind: RbacInPageTab = 'access-policy';
  protected readonly store = inject(RbacStore);
  protected readonly api = this.store.api;
  private readonly toast = inject(Toast);
  protected readonly Plus = Plus;
  protected readonly Trash2 = Trash2;
  protected readonly X = X;
  protected readonly ShieldCheck = ShieldCheck;

  protected readonly policyTypes = POLICY_TYPES;
  protected readonly roleNames = ['All Roles', ...ROLES.map((r) => r.name)];
  protected readonly ssoProviders = this.api ? ['None', ...Object.keys(SSO_KEYS)] : SSO_PROVIDERS;
  protected retentionOptions = RETENTION_OPTIONS;

  /** The tab opened: read what it shows */
  ngOnChanges(): void {
    if (!this.api) return;
    if (this.kind === 'access-policy') {
      this.loadRules();
      this.store.read<ApiPolicyOptions>('policy-options', 'access-policies/options', (o) => this.ruleOptions.set({ ...o, modules: o.modules.filter((m) => m.fields.length) }));
    } else if (this.kind === 'authentication') {
      this.store.read<ApiAuth>('authentication', 'authentication/settings', (a) => this.showAuth(a));
    } else {
      this.store.read<ApiSecurity>('security', 'security-settings', (s) => this.showSec(s));
    }
  }

  /* ----- Access Policy ----- */
  protected readonly rules = signal<PolicyRule[]>(this.api ? [] : POLICY_RULES.map((r) => ({ ...r })));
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

  /* api mode */
  protected readonly ruleOptions = signal<ApiPolicyOptions>({ types: [], roles: [], modules: [] });
  protected ruleMore = blankRuleMore();
  protected readonly deletingRule = signal<PolicyRule | null>(null);

  private loadRules(): void {
    this.store.read<{ items: ApiPolicy[] }>('rules', 'access-policies', (r) => {
      this.policies = new Map(r.items.map((p) => [p.id, p]));
      this.rules.set(r.items.map((p) => ({ key: p.id, id: p.code, name: p.name, type: p.typeLabel as PolicyRule['type'], appliesTo: p.appliesTo, effect: p.effect, enabled: p.enabled })));
    });
  }

  private policies = new Map<string, ApiPolicy>();

  /** Api mode: what the enabled rules leave of a user's roles for an address and a time (nothing is changed) */
  protected evalForm = { user: '', ip: '', at: '' };
  protected readonly evaluation = signal<{ userName: string; kept: string[]; blocked: Record<string, string>; appliedPolicies: string[]; notEvaluated: string[] } | null>(null);
  protected readonly blockedList = computed(() => Object.entries(this.evaluation()?.blocked ?? {}).map(([role, why]) => ({ role, why })));

  protected evaluate(): void {
    const f = this.evalForm;
    if (!f.user.trim()) { this.toast.show('Name the user to test'); return; }
    const body = { user: f.user.trim(), ipAddress: f.ip.trim() || null, at: f.at ? new Date(f.at).toISOString() : null, siteId: null };
    this.store.save(this.store.post<{ userName: string; kept: string[]; blocked: Record<string, string>; appliedPolicies: string[]; notEvaluated: string[] }>('access-policies/evaluate', body),
      (r) => this.evaluation.set(r));
  }

  /** The networks, hours, fields or sessions of a rule */
  protected ruleDetail(rule: PolicyRule): string {
    const p = this.policies.get(rule.key ?? '');
    switch (p?.type) {
      case 'IpRestriction': return p.ipRanges.join(', ');
      case 'TimeAccess': return p.timeLabel ?? '';
      case 'Session': return `At most ${p.maxSessions} at once`;
      case 'Device': return 'Approved devices only';
      case 'DataScope': {
        const module = this.ruleOptions().modules.find((m) => m.key === p.moduleKey);
        return `${module?.name ?? p.moduleKey}: ${p.fields.map((f) => module?.fields.find((x) => x.key === f)?.label ?? f.replace(/_/g, ' ')).join(', ')}`;
      }
      default: return '';
    }
  }

  protected ruleFields(): { key: string; label: string }[] {
    return this.ruleOptions().modules.find((m) => m.key === this.ruleMore.moduleKey)?.fields ?? [];
  }

  protected toggleRuleField(key: string): void {
    const m = this.ruleMore;
    m.fields = m.fields.includes(key) ? m.fields.filter((f) => f !== key) : [...m.fields, key];
  }

  /** What is still missing for the type of rule chosen */
  protected ruleError(): string {
    const m = this.ruleMore;
    switch (this.ruleDraft.type) {
      case 'IP Restriction': return parts(m.ranges).length ? '' : 'Enter at least one address or range, e.g. 10.20.0.0/16';
      case 'Time Access': return m.hours !== 'Custom' || (m.custom.days.length && m.custom.start && m.custom.end) ? '' : 'Choose the days and hours';
      case 'Data Scope': return !m.moduleKey ? 'Choose a module' : m.fields.length ? '' : 'Choose at least one field';
      case 'Session': return m.sessions >= 1 && m.sessions <= 100 ? '' : 'Enter 1 – 100 sessions';
      default: return '';
    }
  }

  private createRule(): void {
    if (this.ruleError()) return;
    const m = this.ruleMore;
    const d = this.ruleDraft;
    const type = this.ruleOptions().types.find((t) => t.label === d.type)?.value ?? d.type;
    this.store.save(this.store.post('access-policies', {
      name: d.name.trim(), type, effect: d.type === 'Session' ? 'Allow' : d.type === 'Device' ? 'Deny' : d.effect, enabled: true, allRoles: !m.role, roleCodes: m.role ? [m.role] : [],
      ipRanges: d.type === 'IP Restriction' ? parts(m.ranges) : [], timeWindow: d.type === 'Time Access' ? (m.hours === 'Custom' ? m.custom : { mode: m.hours, days: [] }) : null,
      ...(d.type === 'Data Scope' ? { moduleKey: m.moduleKey, fields: m.fields } : {}), ...(d.type === 'Session' ? { maxSessions: m.sessions } : {})
    }), () => { this.adding = false; this.toast.show(`Policy rule "${d.name.trim()}" added`); this.loadRules(); });
  }

  private blankRule(): Omit<PolicyRule, 'id'> {
    return { name: '', type: 'IP Restriction', appliesTo: 'All Roles', effect: 'Allow', enabled: true };
  }

  protected startRule(): void {
    this.adding = true;
    this.ruleTried = false;
    this.ruleDraft = this.blankRule();
    this.ruleMore = blankRuleMore();
  }

  protected saveRule(): void {
    this.ruleTried = true;
    if (!this.ruleDraft.name.trim()) return;
    if (this.api) { this.createRule(); return; }
    const id = nextId(this.rules().map((r) => r.id), 'PR-', 2);
    this.rules.update((list) => [{ ...this.ruleDraft, name: this.ruleDraft.name.trim(), id }, ...list]);
    this.adding = false;
    this.toast.show(`Policy rule "${this.ruleDraft.name.trim()}" added`);
  }

  protected toggleRule(rule: PolicyRule): void {
    if (this.api) {
      this.store.save(this.store.put(`access-policies/${rule.key}/enabled`, { enabled: !rule.enabled }), () => this.toast.show(`${rule.name}: ${rule.enabled ? 'disabled' : 'enabled'}`), () => this.loadRules());
      return;
    }
    this.rules.update((list) => list.map((r) => (r.id === rule.id ? { ...r, enabled: !r.enabled } : r)));
    this.toast.show(`${rule.name}: ${rule.enabled ? 'disabled' : 'enabled'}`);
  }

  protected deleteRule(rule: PolicyRule): void {
    if (this.api) {
      if (this.deletingRule()?.key !== rule.key) { this.deletingRule.set(rule); return; }
      this.deletingRule.set(null);
      this.store.save(this.store.remove(`access-policies/${rule.key}`), () => this.toast.show(`Policy rule "${rule.name}" deleted`), () => this.loadRules());
      return;
    }
    this.rules.update((list) => list.filter((r) => r.id !== rule.id));
    this.toast.show(`Policy rule "${rule.name}" deleted`);
  }

  /* ----- Authentication ----- */
  private savedAuth: AuthSettings = { ...AUTH_SETTINGS };
  protected auth: AuthSettings = { ...AUTH_SETTINGS };
  protected authTried = false;
  /** api mode: the settings as loaded; what the form doesn't show is sent back unchanged */
  protected loadedAuth: ApiAuth | null = null;
  protected ssoUrl = '';
  protected ssoClient = '';

  private showAuth(a: ApiAuth): void {
    this.loadedAuth = a;
    const has = (m: string) => a.mfa.methods.includes(m);
    this.savedAuth = {
      mfaRequired: a.mfa.enforcement === 'Everyone', authenticatorApp: has(MFA_KEYS.authenticatorApp), smsOtp: has(MFA_KEYS.smsOtp), emailOtp: has(MFA_KEYS.emailOtp), biometric: has(MFA_KEYS.biometric),
      sso: a.sso.enabled ? Object.keys(SSO_KEYS).find((k) => SSO_KEYS[k] === a.sso.provider) ?? 'None' : 'None', sessionTimeout: a.session.idleTimeoutMinutes, minLength: a.password.minLength,
      complexity: this.allComplex(a), expiryDays: a.password.expiryDays, lockoutAttempts: a.lockout.maxFailedAttempts, lockoutMinutes: a.lockout.lockoutMinutes
    };
    this.resetAuth();
  }

  private allComplex(a: ApiAuth): boolean {
    return a.password.requireUppercase && a.password.requireLowercase && a.password.requireDigit && a.password.requireSymbol;
  }

  private sendAuth(l: ApiAuth): void {
    const a = this.auth;
    const c = a.complexity;
    const complex = c === this.allComplex(l) ? {} : { requireUppercase: c, requireLowercase: c, requireDigit: c, requireSymbol: c };
    const methods = (Object.keys(MFA_KEYS) as (keyof typeof MFA_KEYS)[]).filter((k) => a[k]).map((k) => MFA_KEYS[k]);
    this.store.save(this.store.put<ApiAuth>('authentication/settings', {
      password: { ...l.password, minLength: a.minLength, expiryDays: a.expiryDays, ...complex },
      mfa: { ...l.mfa, methods, enforcement: a.mfaRequired ? 'Everyone' : l.mfa.enforcement === 'Everyone' ? 'PerUser' : l.mfa.enforcement },
      sso: a.sso === 'None' ? { ...l.sso, enabled: false } : { ...l.sso, enabled: true, provider: SSO_KEYS[a.sso], metadataUrl: this.ssoUrl.trim(), clientIdentifier: this.ssoClient.trim() || null },
      session: { ...l.session, idleTimeoutMinutes: a.sessionTimeout }, lockout: { ...l.lockout, maxFailedAttempts: a.lockoutAttempts, lockoutMinutes: a.lockoutMinutes }
    }), (saved) => { this.showAuth(saved); this.toast.show('Authentication settings saved'); });
  }

  /** The server's limits, which are wider than the sample's */
  private apiAuthErrors(): Partial<Record<keyof AuthSettings, string>> {
    const a = this.auth;
    const e: Partial<Record<keyof AuthSettings, string>> = {};
    const whole = (key: 'sessionTimeout' | 'minLength' | 'expiryDays' | 'lockoutAttempts' | 'lockoutMinutes', from: number, to: number, text: string) => {
      if (!Number.isInteger(a[key]) || a[key] < from || a[key] > to) e[key] = text;
    };
    whole('sessionTimeout', 1, 1440, 'Enter 1 – 1440 minutes');
    whole('minLength', 6, 128, 'Enter 6 – 128 characters');
    whole('expiryDays', 0, 3650, 'Enter 0 – 3650 days (0 = never)');
    whole('lockoutAttempts', 1, 50, 'Enter 1 – 50 attempts');
    whole('lockoutMinutes', 0, 43200, 'Enter 0 – 43200 minutes (0 = until unlocked)');
    if (!a.authenticatorApp && !a.smsOtp && !a.emailOtp && !a.biometric) e.mfaRequired = 'Pick at least one MFA method';
    if (a.sso !== 'None' && (!/^https:\/\/\S+$/.test(this.ssoUrl.trim()) || (a.sso !== 'SAML 2.0' && !this.ssoClient.trim()))) e.sso = "Enter the provider's https address and the client id";
    return e;
  }

  protected authErrors(): Partial<Record<keyof AuthSettings, string>> {
    if (this.api) return this.apiAuthErrors();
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
    if (this.api) { if (this.loadedAuth) this.sendAuth(this.loadedAuth); return; }
    this.savedAuth = { ...this.auth };
    this.authTried = false;
    this.toast.show('Authentication settings saved');
  }

  protected resetAuth(): void {
    this.auth = { ...this.savedAuth };
    this.authTried = false;
    this.ssoUrl = this.loadedAuth?.sso.metadataUrl ?? '';
    this.ssoClient = this.loadedAuth?.sso.clientIdentifier ?? '';
  }

  /* ----- Security Settings ----- */
  private savedSec: SecuritySettings = { ...SECURITY_SETTINGS, allowlist: [...SECURITY_SETTINGS.allowlist] };
  protected sec: SecuritySettings = { ...SECURITY_SETTINGS, allowlist: [...SECURITY_SETTINGS.allowlist] };
  protected newIp = '';
  protected ipError = '';
  protected secTried = false;
  protected loadedSec: ApiSecurity | null = null;

  private showSec(s: ApiSecurity): void {
    this.loadedSec = s;
    const days = String(s.auditRetentionDays);
    this.retentionOptions = [...new Set([...RETENTION_OPTIONS, ...(days === '0' ? [] : [days])])].sort((a, b) => Number(a) - Number(b));
    this.savedSec = {
      allowlist: s.trustedNetworks, approveNewDevices: s.approveNewDevices, notifyPrivilegeChange: s.notifyPrivilegeChange, maskPersonalData: s.maskPersonalData,
      concurrentSessions: s.session.maxConcurrentSessions, retentionDays: days
    };
    this.resetSec();
  }

  private sendSec(l: ApiSecurity): void {
    const s = this.sec;
    this.store.save(this.store.put<ApiSecurity>('security-settings', {
      session: { ...l.session, maxConcurrentSessions: s.concurrentSessions }, trustedNetworks: s.allowlist, approveNewDevices: s.approveNewDevices, notifyPrivilegeChange: s.notifyPrivilegeChange,
      maskPersonalData: s.maskPersonalData, ...(Number(s.retentionDays) === l.auditRetentionDays ? {} : { auditRetentionDays: Number(s.retentionDays) })
    }), (saved) => { this.showSec(saved); this.toast.show('Security settings saved'); });
  }

  protected addIp(): void {
    const ip = this.newIp.trim();
    const valid = (this.api && /^[0-9a-f:]*:[0-9a-f:]*(\/\d{1,3})?$/i.test(ip)) || /^(\d{1,3})(\.\d{1,3}){3}(\/(\d|[12]\d|3[0-2]))?$/.test(ip) && ip.split('/')[0].split('.').every((p) => Number(p) <= 255);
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
    if (this.api) return Number.isInteger(this.sec.concurrentSessions) && this.sec.concurrentSessions >= 0 && this.sec.concurrentSessions <= 100 ? '' : 'Enter 0 – 100 sessions (0 = no limit)';
    return this.sec.concurrentSessions >= 1 && this.sec.concurrentSessions <= 10 ? '' : 'Enter 1 – 10 sessions';
  }

  protected saveSec(): void {
    this.secTried = true;
    if (this.secError()) return;
    if (this.api) { if (this.loadedSec) this.sendSec(this.loadedSec); return; }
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
