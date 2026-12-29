import { Component, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { Calendar, ChevronRight, Eye, Layers, LucideAngularModule, Pencil, Plus, RefreshCw, Search, ShieldCheck, Trash2, X } from 'lucide-angular';
import { forkJoin } from 'rxjs';
import { ASSET_CATEGORIES, AdminPage, formatDate } from '../shared/admin-common';
import {
  CustodyPolicyService, PolicyApprovalLevel, PolicyDto, PolicyOptions, PolicyRules, ResolvedPolicy, RuleKey, SavePolicyRequest, ScopeOption,
  apiErrorMessage, ruleKey
} from './custody-policies.service';
import { environment } from 'shared-ui';

type FieldKind = 'bool' | 'int' | 'number' | 'custodians' | 'movementTypes' | 'approvals';

interface FieldMeta {
  label: string;
  kind: FieldKind;
  hint?: string;
  /** Server rule: must be > 0 (Positive) or >= 0 (OverdueGraceMinutes). */
  min?: 'positive' | 'zero';
}

/** Labels and editors for the rule fields (MovementCustodyPolicyRules); which ones show depends on the policy type (GET /options). */
const FIELDS: Record<RuleKey, FieldMeta> = {
  allowed: { label: 'Allowed', kind: 'bool', hint: 'No forbids this transaction for the scope.' },
  approvalLevels: { label: 'Approval levels', kind: 'approvals' },
  requiresGatePass: { label: 'Requires gate pass', kind: 'bool' },
  allowedMovementTypes: { label: 'Allowed movement types', kind: 'movementTypes', hint: 'Empty means any movement type.' },
  maxTransitHours: { label: 'Max transit (hours)', kind: 'int', min: 'positive' },
  maxCustodyDays: { label: 'Max custody (days)', kind: 'int', min: 'positive' },
  acknowledgementHours: { label: 'Acknowledge within (hours)', kind: 'int', min: 'positive' },
  allowedCustodianTypes: { label: 'Allowed custodian types', kind: 'custodians', hint: 'None ticked means not set here.' },
  maxDurationHours: { label: 'Max duration (hours)', kind: 'number', min: 'positive' },
  requiresApproval: { label: 'Requires approval', kind: 'bool' },
  overdueGraceMinutes: { label: 'Overdue grace (minutes)', kind: 'int', min: 'zero' },
  maxAdvanceDays: { label: 'Book up to (days ahead)', kind: 'int', min: 'positive' },
  requireConfirmation: { label: 'Require confirmation', kind: 'bool' },
  freshnessHours: { label: 'Location fresh for (hours)', kind: 'number', min: 'positive' },
  movingWithinMinutes: { label: 'Moving if seen within (minutes)', kind: 'int', min: 'positive' }
};

/** Custodian types the server accepts (MovementCustodyPolicyValidationExtensions). */
const CUSTODIAN_TYPES = ['Employee', 'Department', 'Vendor', 'Other'];

interface Draft {
  policyId: string | null;
  policyName: string;
  policyType: string;
  scopeLevel: string;
  scopeId: string;
  scopeName: string;
  rules: PolicyRules;
  effectiveFrom: string;
  effectiveTo: string;
  description: string;
  status: string;
}

type Tab = 'policies' | 'effective';

const blankRules = (): PolicyRules => ({});

/** yyyy-mm-dd (local) from an API timestamp, for date inputs. */
function dateInput(iso: string | null): string {
  if (!iso) return '';
  const d = new Date(iso);
  if (Number.isNaN(d.getTime())) return '';
  const p = (n: number) => String(n).padStart(2, '0');
  return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())}`;
}

/** Start (or end) of a local day as an ISO timestamp; null for an empty input. */
function dayIso(value: string, endOfDay = false): string | null {
  if (!value) return null;
  const d = new Date(`${value}T${endOfDay ? '23:59:59' : '00:00:00'}`);
  return Number.isNaN(d.getTime()) ? null : d.toISOString();
}

/** Administration > Movement & Custody Policies: company / site / category / asset rules read by Movement & Custody. */
@Component({
  standalone: true,
  selector: 'app-admin-custody-policies',
  imports: [FormsModule, RouterLink, LucideAngularModule],
  templateUrl: './custody-policies.html',
  styleUrls: ['../shared/admin-workspace.css', './custody-policies.css']
})
export class CustodyPoliciesPage extends AdminPage {
  private readonly api = inject(CustodyPolicyService);

  readonly icons = { Calendar, ChevronRight, Eye, Layers, Pencil, Plus, RefreshCw, Search, ShieldCheck, Trash2, X };
  readonly fields = FIELDS;
  readonly custodianTypes = CUSTODIAN_TYPES;
  readonly categories = ASSET_CATEGORIES;
  readonly formatDate = formatDate;

  options: PolicyOptions = { policyTypes: [], fieldsByType: {}, scopeLevels: [], statuses: [] };
  policies: PolicyDto[] = [];
  sites: ScopeOption[] = [];
  assets: ScopeOption[] = [];
  movementTypes: string[] = [];
  loading = true;
  loadError = '';

  tab: Tab = 'policies';
  search = '';
  typeFilter = '';
  levelFilter = '';
  statusFilter = '';

  draft: Draft | null = null;
  errors: Record<string, string> = {};
  showErrors = false;
  saving = false;
  opening = false;
  movementTypeInput = '';
  confirmDelete: PolicyDto | null = null;

  // Effective policy preview (GET /resolve)
  resolveType = '';
  resolveSite = '';
  resolveCategory = '';
  resolveAsset = '';
  resolveAt = '';
  resolving = false;
  resolved: ResolvedPolicy | null = null;

  constructor() {
    super();
    this.api.options().subscribe({
      next: (o) => {
        this.options = o;
        this.resolveType ||= o.policyTypes[0] ?? '';
      },
      error: (e) => this.notify(`Could not load the policy options: ${apiErrorMessage(e)}`, 'error')
    });
    forkJoin({ sites: this.api.sites(), assets: this.api.assets(), movementTypes: this.api.movementTypes() }).subscribe(
      ({ sites, assets, movementTypes }) => {
        this.sites = sites;
        this.assets = assets;
        this.movementTypes = movementTypes;
      }
    );
    this.reload();
  }

  /* ===== List ===== */

  reload(): void {
    this.loading = true;
    this.loadError = '';
    this.api.list().subscribe({
      next: (list) => {
        this.policies = list;
        this.loading = false;
      },
      error: (e) => {
        this.loading = false;
        this.loadError = apiErrorMessage(e);
      }
    });
  }

  get filtered(): PolicyDto[] {
    const term = this.search.trim().toLowerCase();
    return this.policies
      .filter((p) => !this.typeFilter || p.policyType === this.typeFilter)
      .filter((p) => !this.levelFilter || p.scopeLevel === this.levelFilter)
      .filter((p) => !this.statusFilter || (p.status ?? 'Active') === this.statusFilter)
      .filter((p) => !term || [p.policyName, p.policyType, p.scopeName, p.description].some((v) => (v ?? '').toLowerCase().includes(term)))
      .sort((a, b) => a.policyType.localeCompare(b.policyType) || this.rank(a.scopeLevel) - this.rank(b.scopeLevel) || a.policyName.localeCompare(b.policyName));
  }

  get hasFilters(): boolean {
    return !!(this.search || this.typeFilter || this.levelFilter || this.statusFilter);
  }

  clearFilters(): void {
    this.search = this.typeFilter = this.levelFilter = this.statusFilter = '';
  }

  get activeCount(): number {
    return this.policies.filter((p) => this.isActive(p)).length;
  }

  get overrideCount(): number {
    return this.policies.filter((p) => p.scopeLevel !== 'Company').length;
  }

  get endingSoonCount(): number {
    const now = Date.now();
    const soon = now + 30 * 86_400_000;
    return this.policies.filter((p) => {
      const to = p.effectiveTo ? new Date(p.effectiveTo).getTime() : NaN;
      return this.isActive(p) && to >= now && to <= soon;
    }).length;
  }

  isActive(p: PolicyDto): boolean {
    return (p.status ?? 'Active').toLowerCase() === 'active';
  }

  /** Active, Scheduled (starts later), Expired (ended) or Inactive. */
  state(p: PolicyDto): { label: string; tone: string } {
    if (!this.isActive(p)) return { label: 'Inactive', tone: 'grey' };
    const now = Date.now();
    if (p.effectiveFrom && new Date(p.effectiveFrom).getTime() > now) return { label: 'Scheduled', tone: 'blue' };
    if (p.effectiveTo && new Date(p.effectiveTo).getTime() < now) return { label: 'Expired', tone: 'orange' };
    return { label: 'Active', tone: 'green' };
  }

  period(p: PolicyDto): string {
    if (!p.effectiveFrom && !p.effectiveTo) return 'Always';
    return `${p.effectiveFrom ? formatDate(p.effectiveFrom) : '…'} – ${p.effectiveTo ? formatDate(p.effectiveTo) : 'open'}`;
  }

  scopeLabel(level: string, name: string | null): string {
    return level === 'Company' ? 'Company' : `${level}: ${name || '—'}`;
  }

  /** How many rule fields the policy sets. */
  ruleCount(p: PolicyDto): number {
    return Object.values(p.rules ?? {}).filter((v) => v !== null && v !== undefined && !(Array.isArray(v) && !v.length)).length;
  }

  private rank(level: string): number {
    const i = this.options.scopeLevels.indexOf(level);
    return i < 0 ? 99 : i;
  }

  /* ===== Form ===== */

  /** Rule fields of the draft's policy type, in the API's order. */
  ruleFields(type: string): RuleKey[] {
    return (this.options.fieldsByType[type] ?? []).map(ruleKey).filter((k) => k in FIELDS);
  }

  create(): void {
    this.draft = {
      policyId: null,
      policyName: '',
      policyType: this.typeFilter || this.options.policyTypes[0] || '',
      scopeLevel: this.options.scopeLevels[0] || 'Company',
      scopeId: '',
      scopeName: '',
      rules: blankRules(),
      effectiveFrom: '',
      effectiveTo: '',
      description: '',
      status: 'Active'
    };
    this.errors = {};
    this.showErrors = false;
  }

  /** GET /{policyId}, so the form edits the stored copy. */
  edit(p: PolicyDto): void {
    this.opening = true;
    this.api.get(p.policyId).subscribe({
      next: (d) => {
        this.opening = false;
        this.draft = {
          policyId: d.policyId,
          policyName: d.policyName,
          policyType: d.policyType,
          scopeLevel: d.scopeLevel,
          scopeId: d.scopeId ?? '',
          scopeName: d.scopeName ?? '',
          rules: structuredClone(d.rules ?? {}),
          effectiveFrom: dateInput(d.effectiveFrom),
          effectiveTo: dateInput(d.effectiveTo),
          description: d.description ?? '',
          status: d.status ?? 'Active'
        };
        this.errors = {};
        this.showErrors = false;
      },
      error: (e) => {
        this.opening = false;
        this.notify(apiErrorMessage(e), 'error');
        if ((e as { status?: number })?.status === 404) this.reload();
      }
    });
  }

  close(): void {
    this.draft = null;
  }

  /** Picker list for the draft's scope level. */
  scopeChoices(level: string): ScopeOption[] {
    if (level === 'Site') return this.sites;
    if (level === 'Asset') return this.assets;
    if (level === 'Category') return this.categories.map((c) => ({ id: c, name: c }));
    return [];
  }

  /** True when the stored scope id is in the picker list (otherwise it is shown as a stored-only option). */
  hasScopeChoice(d: Draft): boolean {
    return this.scopeChoices(d.scopeLevel).some((o) => o.id === d.scopeId);
  }

  /** Keeps the scope name with the chosen id (the server stores the name shown at the time). */
  pickScope(d: Draft, id: string): void {
    d.scopeId = id;
    d.scopeName = this.scopeChoices(d.scopeLevel).find((o) => o.id === id)?.name ?? '';
  }

  levelChanged(d: Draft): void {
    d.scopeId = '';
    d.scopeName = '';
  }

  /** "Inherit" / "Yes" / "No" for a tri-state rule. */
  boolValue(v: boolean | null | undefined): string {
    return v === true ? 'yes' : v === false ? 'no' : '';
  }

  setBool(d: Draft, key: RuleKey, value: string): void {
    (d.rules as Record<string, unknown>)[key] = value === 'yes' ? true : value === 'no' ? false : null;
  }

  numValue(d: Draft, key: RuleKey): number | null {
    const v = (d.rules as Record<string, unknown>)[key];
    return typeof v === 'number' ? v : null;
  }

  setNum(d: Draft, key: RuleKey, value: number | string | null): void {
    const n = value === '' || value === null || value === undefined ? null : Number(value);
    (d.rules as Record<string, unknown>)[key] = n === null || Number.isNaN(n) ? null : n;
  }

  hasCustodian(d: Draft, t: string): boolean {
    return (d.rules.allowedCustodianTypes ?? []).includes(t);
  }

  toggleCustodian(d: Draft, t: string, on: boolean): void {
    const set = new Set(d.rules.allowedCustodianTypes ?? []);
    if (on) set.add(t);
    else set.delete(t);
    d.rules.allowedCustodianTypes = set.size ? CUSTODIAN_TYPES.filter((c) => set.has(c)) : null;
  }

  addMovementType(d: Draft): void {
    const v = this.movementTypeInput.trim();
    if (!v) return;
    const list = d.rules.allowedMovementTypes ?? [];
    if (!list.some((x) => x.toLowerCase() === v.toLowerCase())) d.rules.allowedMovementTypes = [...list, v];
    this.movementTypeInput = '';
  }

  removeMovementType(d: Draft, v: string): void {
    const list = (d.rules.allowedMovementTypes ?? []).filter((x) => x !== v);
    d.rules.allowedMovementTypes = list.length ? list : null;
  }

  addApproval(d: Draft): void {
    d.rules.approvalLevels = [...(d.rules.approvalLevels ?? []), { role: '', optional: false, requiredWhenHoursOver: null, requiredWhenAssetsOver: null }];
  }

  removeApproval(d: Draft, i: number): void {
    const list = (d.rules.approvalLevels ?? []).filter((_, n) => n !== i);
    d.rules.approvalLevels = list.length ? list : null;
  }

  approvalNum(a: PolicyApprovalLevel, key: 'requiredWhenHoursOver' | 'requiredWhenAssetsOver', value: number | string | null): void {
    const n = value === '' || value === null || value === undefined ? null : Number(value);
    a[key] = n === null || Number.isNaN(n) ? null : n;
  }

  /** The same checks the server runs (MovementCustodyPolicyValidationExtensions), keyed like its errors. */
  private validate(d: Draft): Record<string, string> {
    const e: Record<string, string> = {};
    const name = d.policyName.trim();
    if (!name) e['policyName'] = 'Policy name is required.';
    else if (name.length > 150) e['policyName'] = 'Policy name must be at most 150 characters.';
    if (!this.options.policyTypes.includes(d.policyType)) e['policyType'] = 'Choose a policy type.';
    if (d.scopeLevel !== 'Company' && !d.scopeId) e['scopeId'] = `Choose the ${d.scopeLevel.toLowerCase()} this policy applies to.`;
    const from = dayIso(d.effectiveFrom);
    const to = dayIso(d.effectiveTo, true);
    if (from && to && to <= from) e['effectiveTo'] = 'Effective to must be after effective from.';
    for (const key of this.ruleFields(d.policyType)) {
      const meta = FIELDS[key];
      const v = (d.rules as Record<string, unknown>)[key];
      if (typeof v !== 'number') continue;
      if (meta.min === 'positive' && v <= 0) e[key] = `${meta.label} must be greater than zero.`;
      if (meta.min === 'zero' && v < 0) e[key] = `${meta.label} cannot be negative.`;
      if (meta.kind === 'int' && !Number.isInteger(v)) e[key] = `${meta.label} must be a whole number.`;
    }
    if (this.ruleFields(d.policyType).includes('approvalLevels') && (d.rules.approvalLevels ?? []).some((a) => !a.role.trim())) {
      e['approvalLevels'] = 'Every approval level needs a role.';
    }
    return e;
  }

  /** Only the fields of the chosen type (the server drops the rest anyway). */
  private request(d: Draft): SavePolicyRequest {
    const rules: PolicyRules = {};
    for (const key of this.ruleFields(d.policyType)) {
      const v = (d.rules as Record<string, unknown>)[key];
      (rules as Record<string, unknown>)[key] = v === undefined ? null : v;
    }
    if (rules.approvalLevels) rules.approvalLevels = rules.approvalLevels.map((a) => ({ ...a, role: a.role.trim() }));
    return {
      policyName: d.policyName.trim(),
      policyType: d.policyType,
      scopeLevel: d.scopeLevel,
      scopeId: d.scopeLevel === 'Company' ? null : d.scopeId || null,
      scopeName: d.scopeLevel === 'Company' ? null : d.scopeName || null,
      rules,
      effectiveFrom: dayIso(d.effectiveFrom),
      effectiveTo: dayIso(d.effectiveTo, true),
      description: d.description.trim() || null,
      status: d.status || 'Active',
      clientId: environment.clientId,
      tenantId: environment.tenantId
    };
  }

  err(key: string): string | null {
    return this.showErrors ? this.errors[key] ?? null : null;
  }

  save(): void {
    const d = this.draft;
    if (!d || this.saving) return;
    this.errors = this.validate(d);
    this.showErrors = true;
    if (Object.keys(this.errors).length) {
      this.notify(Object.values(this.errors)[0], 'error');
      return;
    }
    this.saving = true;
    const body = this.request(d);
    const call = d.policyId ? this.api.update(d.policyId, body) : this.api.create(body);
    call.subscribe({
      next: (saved) => {
        this.saving = false;
        this.notify(`Policy "${saved.policyName}" ${d.policyId ? 'saved' : 'created'}.`, 'success');
        this.draft = null;
        this.reload();
      },
      error: (e) => {
        this.saving = false;
        this.notify(apiErrorMessage(e), 'error');
      }
    });
  }

  askDelete(p: PolicyDto): void {
    this.confirmDelete = p;
  }

  confirmRemove(): void {
    const p = this.confirmDelete;
    if (!p) return;
    this.confirmDelete = null;
    this.api.remove(p.policyId).subscribe({
      next: () => {
        this.notify(`Policy "${p.policyName}" deleted.`, 'success');
        if (this.draft?.policyId === p.policyId) this.draft = null;
        this.reload();
      },
      error: (e) => this.notify(apiErrorMessage(e), 'error')
    });
  }

  /* ===== Effective policy (GET /resolve) ===== */

  runResolve(): void {
    if (!this.resolveType) {
      this.notify('Choose a policy type.', 'error');
      return;
    }
    this.resolving = true;
    this.api
      .resolve({
        type: this.resolveType,
        siteId: this.resolveSite || null,
        category: this.resolveCategory || null,
        assetId: this.resolveAsset || null,
        at: dayIso(this.resolveAt)
      })
      .subscribe({
        next: (r) => {
          this.resolving = false;
          this.resolved = r;
        },
        error: (e) => {
          this.resolving = false;
          this.resolved = null;
          this.notify(apiErrorMessage(e), 'error');
        }
      });
  }

  /** Resolved value of a rule field, as text. */
  resolvedValue(r: ResolvedPolicy, key: RuleKey): string {
    const v = (r.rules as Record<string, unknown>)[key];
    if (v === null || v === undefined || (Array.isArray(v) && !v.length)) return '';
    if (typeof v === 'boolean') return v ? 'Yes' : 'No';
    if (key === 'approvalLevels') {
      return (v as PolicyApprovalLevel[])
        .map((a) => {
          const when = [a.requiredWhenHoursOver != null ? `> ${a.requiredWhenHoursOver} h` : '', a.requiredWhenAssetsOver != null ? `> ${a.requiredWhenAssetsOver} assets` : '']
            .filter(Boolean)
            .join(', ');
          return `${a.role}${a.optional ? ' (optional)' : ''}${when ? ` when ${when}` : ''}`;
        })
        .join(' → ');
    }
    if (Array.isArray(v)) return v.join(', ');
    return String(v);
  }

  /** Policy a resolved field came from; the API keys `sources` by C# property name. */
  resolvedSource(r: ResolvedPolicy, key: RuleKey): string {
    const s = r.sources?.[key.charAt(0).toUpperCase() + key.slice(1)] ?? r.sources?.[key];
    return s ? `${s.policyName} (${s.scopeLevel})` : '';
  }

  siteName(id: string | null): string {
    return id ? this.sites.find((s) => s.id === id)?.name ?? id : '';
  }
}
