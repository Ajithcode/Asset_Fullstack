import { Component, HostListener, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { Calculator, ClipboardList, Copy, Gauge, LayoutTemplate, ListChecks, LucideAngularModule, Plus, RotateCcw, Save, ShieldCheck, Trash2, Users, X } from 'lucide-angular';
import {
  ASSET_RECORDS,
  CRITICALITY_APPROVER_ROLES,
  CRITICALITY_LEVEL_COLORS,
  CRITICALITY_LEVEL_NAMES,
  CriticalityConfig,
  CriticalityConfigService,
  CriticalityCriterionDef,
  CriticalityLevelName,
  CriticalityTemplate,
  MASTER_DATA_BASE_PATH,
  bandErrors,
  bandRange,
  templateErrors,
  templateWeightTotal,
} from 'shared-ui';

type Tab = 'criteria' | 'templates' | 'scoring' | 'approvals' | 'reassessment';

/** Application roles that can be authorised to assess, approve or publish. */
const APP_ROLES = ['Administrator', 'Asset Manager', 'Maintenance Technician', 'Viewer'];

function clone<T>(v: T): T {
  return JSON.parse(JSON.stringify(v)) as T;
}

function slug(text: string): string {
  return text.trim().toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^-|-$/g, '');
}

/**
 * Master Data Management > Asset > Asset Criticality Configuration: assessment criteria, assessment templates
 * (criteria and weights per industry), scoring rules (score bands, mandatory overrides), the approval matrix and the
 * reassessment rules used by Assets → Asset Criticality. Criticality levels themselves are the Criticality master.
 */
@Component({
  selector: 'app-mdm-criticality-config',
  imports: [FormsModule, RouterLink, LucideAngularModule],
  templateUrl: './criticality-config.html',
  styleUrls: ['../../shared/styles/mdm-page.css', '../level-page.css', './criticality-config.css', '../../shared/styles/mdm-purple-theme.css']
})
export class CriticalityConfigPage {
  private readonly service = inject(CriticalityConfigService);
  readonly basePath = MASTER_DATA_BASE_PATH;
  readonly icons = { Calculator, ClipboardList, Copy, Gauge, LayoutTemplate, ListChecks, Plus, RotateCcw, Save, ShieldCheck, Trash2, Users, X };
  readonly levels = CRITICALITY_LEVEL_NAMES;
  readonly levelColors = CRITICALITY_LEVEL_COLORS;
  readonly approverRoles = CRITICALITY_APPROVER_ROLES;
  readonly appRoles = APP_ROLES;
  readonly ratings = [1, 2, 3, 4, 5];
  readonly categories = [...new Set(ASSET_RECORDS.map((a) => a.category))].sort((a, b) => a.localeCompare(b));
  readonly assetTypes = [...new Set(ASSET_RECORDS.map((a) => a.type))].sort((a, b) => a.localeCompare(b));
  readonly tabs: { id: Tab; label: string }[] = [
    { id: 'criteria', label: 'Assessment Criteria' },
    { id: 'templates', label: 'Assessment Templates' },
    { id: 'scoring', label: 'Scoring Rules' },
    { id: 'approvals', label: 'Approval Matrix' },
    { id: 'reassessment', label: 'Reassessment Rules' }
  ];

  tab: Tab = 'templates';
  draft: CriticalityConfig = clone(this.service.config());
  /** Criterion open in the editor (index in draft.criteria). */
  editCriterion: number | null = null;
  templateCode = this.draft.templates.find((t) => t.isDefault)?.code ?? this.draft.templates[0]?.code ?? '';
  errors: string[] = [];
  confirmReset = false;
  toast = '';
  private toastTimer?: ReturnType<typeof setTimeout>;

  get dirty(): boolean {
    return JSON.stringify(this.draft) !== JSON.stringify(this.service.config());
  }

  @HostListener('window:beforeunload', ['$event'])
  onUnload(e: BeforeUnloadEvent): void {
    if (this.dirty) e.preventDefault();
  }

  get stats() {
    const d = this.draft;
    return {
      criteria: d.criteria.filter((c) => c.status === 'Active').length,
      templates: d.templates.filter((t) => t.status === 'Active').length,
      overrides: d.overrides.filter((o) => o.status === 'Active').length,
      scoring: this.service.config().scoringVersion
    };
  }

  // ===== Criteria =====

  criterionName(key: string): string {
    return this.draft.criteria.find((c) => c.key === key)?.name ?? key;
  }

  usedBy(key: string): CriticalityTemplate[] {
    return this.draft.templates.filter((t) => t.criteria.some((c) => c.key === key));
  }

  addCriterion(): void {
    this.draft.criteria.push({ key: '', name: '', description: '', guide: ['', '', '', '', ''], status: 'Active' });
    this.editCriterion = this.draft.criteria.length - 1;
  }

  closeCriterion(): void {
    const c = this.editCriterion != null ? this.draft.criteria[this.editCriterion] : null;
    if (c && !c.key) c.key = this.uniqueKey(c.name || 'criterion');
    this.editCriterion = null;
  }

  removeCriterion(i: number): void {
    const c = this.draft.criteria[i];
    const used = this.usedBy(c.key);
    if (used.length) {
      this.notify(`${c.name} is used by ${used.map((t) => t.name).join(', ')}. Remove it from those templates or set it Inactive.`);
      return;
    }
    this.draft.criteria.splice(i, 1);
    this.editCriterion = null;
  }

  private uniqueKey(name: string): string {
    const base = slug(name) || 'criterion';
    let key = base;
    for (let i = 2; this.draft.criteria.some((c) => c.key === key); i++) key = `${base}-${i}`;
    return key;
  }

  trackIndex = (i: number) => i;

  // ===== Templates =====

  get template(): CriticalityTemplate | undefined {
    return this.draft.templates.find((t) => t.code === this.templateCode);
  }

  weightTotal(t: CriticalityTemplate): number {
    return templateWeightTotal(t);
  }

  problems(t: CriticalityTemplate): string[] {
    return templateErrors(t);
  }

  /** Active criteria not yet in the template. */
  available(t: CriticalityTemplate): CriticalityCriterionDef[] {
    return this.draft.criteria.filter((c) => c.status === 'Active' && c.key && !t.criteria.some((x) => x.key === c.key));
  }

  addToTemplate(t: CriticalityTemplate, key: string): void {
    if (!key) return;
    t.criteria.push({ key, weight: 0, mandatory: true });
  }

  removeFromTemplate(t: CriticalityTemplate, i: number): void {
    t.criteria.splice(i, 1);
  }

  toggleCategory(t: CriticalityTemplate, cat: string): void {
    t.categories = t.categories.includes(cat) ? t.categories.filter((c) => c !== cat) : [...t.categories, cat];
  }

  setDefault(t: CriticalityTemplate): void {
    this.draft.templates.forEach((x) => (x.isDefault = x.code === t.code));
  }

  addTemplate(copyOf?: CriticalityTemplate): void {
    let code = copyOf ? `${copyOf.code}-COPY` : 'NEW-TEMPLATE';
    for (let i = 2; this.draft.templates.some((t) => t.code === code); i++) code = `${copyOf ? copyOf.code + '-COPY' : 'NEW-TEMPLATE'}-${i}`;
    const t: CriticalityTemplate = copyOf
      ? { ...clone(copyOf), code, name: `${copyOf.name} (copy)`, version: 1, isDefault: false }
      : { code, name: 'New Template', industry: 'General', description: '', categories: [], criteria: [], version: 1, isDefault: false, status: 'Active' };
    this.draft.templates.push(t);
    this.templateCode = code;
  }

  removeTemplate(t: CriticalityTemplate): void {
    if (t.isDefault) {
      this.notify('The default template cannot be deleted. Make another template the default first.');
      return;
    }
    if (this.service.config().templates.some((x) => x.code === t.code)) {
      this.notify('Saved templates are kept so earlier assessments keep their template; set it Inactive instead.');
      return;
    }
    this.draft.templates = this.draft.templates.filter((x) => x.code !== t.code);
    this.templateCode = this.draft.templates[0]?.code ?? '';
  }

  isSaved(t: CriticalityTemplate): boolean {
    return this.service.config().templates.some((x) => x.code === t.code);
  }

  // ===== Scoring =====

  bandRange(level: CriticalityLevelName): string {
    const b = this.draft.bands.find((x) => x.level === level);
    return b ? bandRange(b, this.draft.bands) : '';
  }

  get bandProblems(): string[] {
    return bandErrors(this.draft.bands);
  }

  bandOf(level: CriticalityLevelName) {
    return this.draft.bands.find((b) => b.level === level)!;
  }

  addOverride(): void {
    this.draft.overrides.push({ id: `OVR-${Date.now()}`, label: '', categories: [], assetTypes: [], level: 'Critical', status: 'Active' });
  }

  removeOverride(i: number): void {
    this.draft.overrides.splice(i, 1);
  }

  toggleIn(list: string[], value: string): string[] {
    return list.includes(value) ? list.filter((v) => v !== value) : [...list, value];
  }

  // ===== Approvals =====

  addApprover(rule: { approvers: string[] }, role: string): void {
    if (role && !rule.approvers.includes(role)) rule.approvers = [...rule.approvers, role];
  }

  removeApprover(rule: { approvers: string[] }, role: string): void {
    rule.approvers = rule.approvers.filter((r) => r !== role);
  }

  unusedRoles(rule: { approvers: string[] }): string[] {
    return this.approverRoles.filter((r) => !rule.approvers.includes(r));
  }

  // ===== Reassessment =====

  addTrigger(label: string): void {
    const text = label.trim();
    if (!text) return;
    if (this.draft.triggers.some((t) => t.label.toLowerCase() === text.toLowerCase())) {
      this.notify('That trigger already exists.');
      return;
    }
    this.draft.triggers.push({ key: slug(text), label: text, status: 'Active' });
  }

  removeTrigger(i: number): void {
    this.draft.triggers.splice(i, 1);
  }

  // ===== Save =====

  validate(): string[] {
    const d = this.draft;
    const errors: string[] = [];
    d.criteria.forEach((c, i) => {
      if (!c.name.trim()) errors.push(`Criterion ${i + 1} needs a name.`);
      if (c.guide.some((g) => !g.trim())) errors.push(`${c.name || 'Criterion ' + (i + 1)}: describe what each rating 1–5 means.`);
    });
    if (new Set(d.criteria.map((c) => c.key)).size !== d.criteria.length) errors.push('Criterion keys must be unique.');
    for (const t of d.templates) {
      if (!t.code.trim() || !t.name.trim()) errors.push('Every template needs a code and a name.');
      if (t.status === 'Active') errors.push(...templateErrors(t).map((e) => `${t.name}: ${e}`));
      if (t.criteria.some((c) => d.criteria.find((x) => x.key === c.key)?.status !== 'Active') && t.status === 'Active')
        errors.push(`${t.name} uses an inactive criterion.`);
    }
    if (new Set(d.templates.map((t) => t.code)).size !== d.templates.length) errors.push('Template codes must be unique.');
    if (!d.templates.some((t) => t.isDefault && t.status === 'Active')) errors.push('Choose an active default template.');
    errors.push(...bandErrors(d.bands));
    d.overrides.forEach((o, i) => {
      if (!o.label.trim()) errors.push(`Mandatory override ${i + 1} needs a description.`);
      if (!o.categories.length && !o.assetTypes.length) errors.push(`${o.label || 'Mandatory override ' + (i + 1)}: select at least one category or asset type.`);
    });
    for (const a of d.approvals) if (!a.approvers.length) errors.push(`${a.label}: add at least one approver.`);
    for (const l of this.levels) if (!(d.reviewMonths[l] > 0)) errors.push(`Review frequency for ${l} must be at least 1 month.`);
    if (!d.assessorRoles.length) errors.push('Select at least one role that may assess.');
    if (!d.approverRoles.length) errors.push('Select at least one role that may approve.');
    if (d.directPublish.enabled && !d.directPublish.roles.length) errors.push('Select the roles that may publish directly, or turn direct publication off.');
    return errors;
  }

  save(): void {
    this.closeCriterion();
    this.errors = this.validate();
    if (this.errors.length) {
      setTimeout(() => document.querySelector('.cc-errors')?.scrollIntoView({ behavior: 'smooth', block: 'center' }));
      return;
    }
    const before = this.service.config();
    this.service.update(clone(this.draft));
    const after = this.service.config();
    const bumped = after.templates.filter((t) => before.templates.find((b) => b.code === t.code && b.version !== t.version)).map((t) => `${t.name} v${t.version}`);
    this.draft = clone(after);
    const notes = [
      bumped.length ? `new template version: ${bumped.join(', ')}` : '',
      after.scoringVersion !== before.scoringVersion ? `scoring rules v${after.scoringVersion}` : ''
    ].filter(Boolean);
    this.notify(`Configuration saved${notes.length ? ' (' + notes.join('; ') + ')' : ''}. Earlier assessments keep the versions they were made with.`);
  }

  discard(): void {
    this.draft = clone(this.service.config());
    this.errors = [];
    this.editCriterion = null;
    if (!this.template) this.templateCode = this.draft.templates[0]?.code ?? '';
  }

  resetDefaults(): void {
    this.service.resetToDefaults();
    this.confirmReset = false;
    this.discard();
    this.notify('Criticality configuration reset to the defaults.');
  }

  notify(message: string): void {
    this.toast = message;
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => (this.toast = ''), 4500);
  }
}
