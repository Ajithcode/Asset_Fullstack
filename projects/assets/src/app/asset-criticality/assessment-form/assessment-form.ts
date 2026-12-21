import { Component, OnDestroy, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterModule } from '@angular/router';
import {
  LucideAngularModule,
  ArrowDown,
  ArrowLeft,
  ArrowRight,
  ArrowUp,
  Calculator,
  Check,
  ClipboardList,
  FileText,
  Paperclip,
  Send,
  ShieldAlert,
  ShieldCheck,
  TriangleAlert,
  Users,
  X,
} from 'lucide-angular';
import {
  ASSET_RECORDS,
  AssetRecord,
  AuthService,
  CRITICALITY_LEVEL_COLORS,
  CRITICALITY_LEVEL_NAMES,
  CRITICALITY_PEOPLE,
  CriticalityLevelName,
  CriticalityTemplate,
  TODAY,
  assetCondition,
  assetLocation,
  bandRange,
  criterionDef,
  criticalityConfig,
  criticalityRank,
  findAsset,
  templateErrors,
  templatesFor,
  toIsoDate,
} from 'shared-ui';
import {
  AssessmentInput,
  CriticalityActor,
  CriticalityApiService,
  CriticalityAssessment,
  CriticalityRiskInfo,
  defaultApprover,
  statusText,
} from '../criticality-api.service';
import { CriticalityReviewPanel } from '../criticality-review-panel/criticality-review-panel';

/** Sample risk assessments the criticality can reference (Audit & Compliance → Risk Register). */
export const RISK_REFERENCES = [
  'RA-2026-0012 · Standby power loss',
  'RA-2026-0018 · Fire protection impairment',
  'RA-2026-0021 · Data centre cooling failure',
  'RA-2026-0027 · Material handling equipment failure',
  'RA-2026-0033 · CCTV coverage loss',
];

/**
 * Assets › Asset Criticality › New Assessment (also Reassess, and editing a draft).
 * Sections: A Asset Information, B Criticality Assessment (weighted ratings, calculated score, override),
 * C Risk & Supporting Information, D Approval (routed by the approval matrix). Score and approval route update live.
 */
@Component({
  selector: 'app-criticality-assessment-form',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterModule, LucideAngularModule, CriticalityReviewPanel],
  templateUrl: './assessment-form.html',
  styleUrls: [
    '../../asset-status-condition/asset-status-condition.css',
    '../../asset-status-condition/asset-status-condition-panels.css',
    '../landing/criticality-landing.css',
    './assessment-form.css',
  ],
})
export class CriticalityAssessmentForm implements OnDestroy {
  readonly icons = { ArrowDown, ArrowLeft, ArrowRight, Check, ArrowUp, Calculator, ClipboardList, FileText, Paperclip, Send, ShieldAlert, ShieldCheck, TriangleAlert, Users, X };
  readonly ratings = [1, 2, 3, 4, 5];
  readonly levels = CRITICALITY_LEVEL_NAMES;
  readonly riskReferences = RISK_REFERENCES;
  readonly today = toIsoDate(TODAY);

  private readonly api = inject(CriticalityApiService);
  private readonly router = inject(Router);
  private readonly auth = inject(AuthService);

  readonly actor: CriticalityActor;
  readonly assets = [...ASSET_RECORDS].sort((a, b) => a.tag.localeCompare(b.tag));

  /** Draft being edited (or the rejected assessment copied into a new one). */
  existingId: string | null = null;
  copiedFrom: string | null = null;
  assetQuery = '';
  /** Asset picker dropdown (replaces the browser datalist, which opened full-height and out of place). */
  assetMenu = false;
  assetActive = 0;
  asset: AssetRecord | null = null;
  current: CriticalityAssessment | null = null;
  openOther: CriticalityAssessment | null = null;

  input: AssessmentInput = blankInput('');
  overrideOn = false;
  nextReviewTouched = false;
  /** Approver chosen per step (by role), kept when the route changes. */
  private approverByRole: Record<string, string> = {};

  /** Progress steps: the four form sections, one at a time. */
  readonly steps = [
    { letter: 'A', title: 'Asset Information' },
    { letter: 'B', title: 'Criticality Assessment' },
    { letter: 'C', title: 'Risk & Supporting Information' },
    { letter: 'D', title: 'Approval' },
  ];
  step = 1;

  preview: CriticalityAssessment | null = null;
  errors: string[] = [];
  submitted = false;
  busy = false;
  toast = '';
  private toastTimer?: ReturnType<typeof setTimeout>;

  constructor() {
    const user = this.auth.getUser();
    this.actor = { name: user?.userName || 'Demo Admin', role: user?.roleName || 'Administrator' };
    const q = inject(ActivatedRoute).snapshot.queryParamMap;
    const id = q.get('id');
    const from = id ? this.api.assessment(id) : null;
    if (from && (from.status === 'Draft' || from.status === 'Rejected')) this.loadFrom(from);
    else {
      this.input = blankInput(this.actor.name);
      const tag = q.get('asset');
      if (tag) this.pickAsset(tag);
    }
    this.recalc();
  }

  ngOnDestroy(): void {
    clearTimeout(this.toastTimer);
  }

  // ===== Section A: asset =====

  get assessorOptions(): string[] {
    return [...new Set([this.actor.name, ...CRITICALITY_PEOPLE.map((p) => p.name)])];
  }

  /** Assets matching the typed text (all assets while the field shows the picked asset). */
  get assetMatches(): AssetRecord[] {
    const q = this.assetQuery.trim().toLowerCase();
    if (!q || (this.asset && this.assetQuery === this.assetLabel(this.asset))) return this.assets;
    return this.assets.filter((a) => a.tag.toLowerCase().includes(q) || a.name.toLowerCase().includes(q));
  }

  openAssetMenu(): void {
    if (this.existingId) return;
    this.assetMenu = true;
    const i = this.asset ? this.assetMatches.findIndex((a) => a.tag === this.asset!.tag) : 0;
    this.assetActive = Math.max(0, i);
  }

  chooseAsset(tag: string): void {
    this.pickAsset(tag);
    this.assetMenu = false;
  }

  onAssetKey(e: KeyboardEvent): void {
    if (this.existingId) return;
    const list = this.assetMatches;
    if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
      e.preventDefault();
      if (!this.assetMenu) return this.openAssetMenu();
      const step = e.key === 'ArrowDown' ? 1 : -1;
      this.assetActive = list.length ? (this.assetActive + step + list.length) % list.length : 0;
      setTimeout(() => document.querySelector('#caf-asset-list .is-active')?.scrollIntoView({ block: 'nearest' }));
    } else if (e.key === 'Enter' && this.assetMenu) {
      e.preventDefault();
      const a = list[this.assetActive];
      if (a) this.chooseAsset(a.tag);
    } else if (e.key === 'Escape') {
      this.assetMenu = false;
    }
  }

  assetLabel(a: AssetRecord): string {
    return `${a.tag} — ${a.name}`;
  }

  onAssetQuery(value: string): void {
    this.assetQuery = value;
    const tag = value.split(' — ')[0].trim().toUpperCase();
    const match = findAsset(tag);
    if (match && match.tag !== this.asset?.tag) this.pickAsset(match.tag);
    else if (!match && this.asset) this.clearAsset(false);
  }

  pickAsset(tag: string): void {
    const a = findAsset(tag);
    if (!a) return;
    this.asset = a;
    this.assetQuery = this.assetLabel(a);
    this.input.assetTag = a.tag;
    this.current = this.api.currentFor(a.tag);
    const open = this.api.openFor(a.tag);
    this.openOther = open && open.id !== this.existingId ? open : null;
    const tpl = this.templates[0];
    if (!this.existingId || !templatesFor(a.category).some((t) => t.code === this.input.templateCode)) this.input.templateCode = tpl?.code ?? '';
    if (!this.input.trigger) this.input.trigger = this.current ? 'Periodic review due' : 'Initial registration';
    this.approverByRole = {};
    this.recalc();
  }

  clearAsset(clearQuery = true): void {
    this.asset = null;
    this.current = null;
    this.openOther = null;
    this.input.assetTag = '';
    if (clearQuery) this.assetQuery = '';
    this.recalc();
  }

  location(a: AssetRecord): string {
    return assetLocation(a);
  }

  condition(a: AssetRecord): string {
    return assetCondition(a);
  }

  get triggers(): string[] {
    const list = criticalityConfig().triggers.filter((t) => t.status === 'Active').map((t) => t.label);
    return this.current ? list : ['Initial registration', ...list.filter((t) => t !== 'Periodic review due')];
  }

  // ===== Section B: template & ratings =====

  get templates(): CriticalityTemplate[] {
    return templatesFor(this.asset?.category);
  }

  get template(): CriticalityTemplate | undefined {
    return this.templates.find((t) => t.code === this.input.templateCode);
  }

  get templateProblems(): string[] {
    return this.template ? templateErrors(this.template) : [];
  }

  onTemplateChange(): void {
    this.recalc();
  }

  criterionName(key: string): string {
    return criterionDef(key)?.name ?? key;
  }

  criterionDescription(key: string): string {
    return criterionDef(key)?.description ?? '';
  }

  guide(key: string, rating: number | null | undefined): string {
    return rating ? criterionDef(key)?.guide[rating - 1] ?? '' : '';
  }

  rate(key: string, rating: number): void {
    this.input.ratings = { ...this.input.ratings, [key]: rating };
    this.recalc();
  }

  contribution(weight: number, rating: number | null | undefined): number | null {
    return rating ? Math.round((rating / 5) * weight * 10) / 10 : null;
  }

  get ratedCount(): number {
    return (this.template?.criteria ?? []).filter((c) => !!this.input.ratings[c.key]).length;
  }

  toggleOverride(on: boolean): void {
    this.overrideOn = on;
    this.input.overrideLevel = on ? this.preview?.calculatedLevel ?? 'High' : null;
    this.recalc();
  }

  get bands() {
    return [...criticalityConfig().bands].sort((a, b) => b.min - a.min);
  }

  bandRange(level: CriticalityLevelName): string {
    const band = this.bands.find((b) => b.level === level);
    return band ? bandRange(band) : '';
  }

  /** −1 lower, 0 same, 1 higher than the current approved level; null for an initial assessment. */
  get change(): number | null {
    const p = this.preview;
    if (!p?.proposedLevel || !p.previousLevel) return null;
    return Math.sign(criticalityRank(p.proposedLevel) - criticalityRank(p.previousLevel));
  }

  get justificationNeeded(): boolean {
    return !!this.preview?.justificationRequired;
  }

  // ===== Section C =====

  get nextReviewShown(): string {
    return this.input.risk.nextReviewDate || this.preview?.risk.nextReviewDate || '';
  }

  setNextReview(value: string): void {
    this.nextReviewTouched = true;
    this.input.risk.nextReviewDate = value;
    this.recalc();
  }

  resetNextReview(): void {
    this.nextReviewTouched = false;
    this.input.risk.nextReviewDate = '';
    this.recalc();
  }

  addDocuments(event: Event): void {
    const files = Array.from((event.target as HTMLInputElement).files ?? []);
    const names = files.map((f) => f.name).filter((n) => !this.input.risk.documents.includes(n));
    this.input.risk.documents = [...this.input.risk.documents, ...names];
    (event.target as HTMLInputElement).value = '';
  }

  removeDocument(name: string): void {
    this.input.risk.documents = this.input.risk.documents.filter((d) => d !== name);
  }

  // ===== Section D =====

  approverOptions(role: string): string[] {
    const people = CRITICALITY_PEOPLE.filter((p) => p.role === role || (role === 'Asset Owner' && p.role === 'Authorized Assessor')).map((p) => p.name);
    if (role === 'Asset Owner' && this.asset) people.unshift(this.asset.custodian);
    return [...new Set(people)];
  }

  setApprover(index: number, role: string, name: string): void {
    this.approverByRole[role] = name;
    this.recalc();
  }

  get directPublish(): boolean {
    const c = criticalityConfig().directPublish;
    const p = this.preview;
    const downgrade = !!p?.previousLevel && criticalityRank(p?.proposedLevel) < criticalityRank(p?.previousLevel);
    return c.enabled && c.roles.includes(this.actor.role) && !p?.overrideLevel && !downgrade;
  }

  // ===== Live preview =====

  recalc(): void {
    if (!this.asset) {
      this.preview = null;
      return;
    }
    if (!this.nextReviewTouched) this.input.risk.nextReviewDate = '';
    // Approver per step: chosen one for that role, else the default (never the assessor)
    const roughly = this.api.preview({ ...this.input, approvers: [] }, this.existingId);
    this.input.approvers = (roughly?.steps ?? []).map((s) => {
      const chosen = this.approverByRole[s.role];
      return chosen && chosen !== this.input.assessedBy ? chosen : defaultApprover(s.role, this.asset!, this.input.assessedBy);
    });
    this.preview = this.api.preview(this.input, this.existingId);
    if (this.submitted) this.errors = this.api.validate(this.input, this.actor, this.existingId);
  }

  levelColor(level: string | null | undefined): string {
    return (level && CRITICALITY_LEVEL_COLORS[level as CriticalityLevelName]) || '#9ca3af';
  }

  // ===== Steps =====

  /** Opens a step; moving past Asset Information needs a selected asset. */
  goStep(target: number): void {
    if (target > 1 && !this.asset) return;
    this.step = target;
    window.scrollTo({ top: 0, behavior: 'smooth' });
  }

  next(): void {
    this.goStep(Math.min(this.steps.length, this.step + 1));
  }

  back(): void {
    if (this.step === 1) this.cancel();
    else this.goStep(this.step - 1);
  }

  // ===== Actions =====

  saveDraft(): void {
    if (this.busy) return;
    const res = this.api.saveDraft(this.input, this.actor, this.existingId);
    if (!res.ok) {
      this.errors = res.errors;
      return;
    }
    this.errors = [];
    this.existingId = res.assessment!.id;
    this.copiedFrom = null;
    this.showToast(res.message ?? 'Draft saved.');
  }

  submit(): void {
    if (this.busy) return;
    this.submitted = true;
    this.recalc();
    const res = this.api.submit(this.input, this.actor, this.existingId);
    if (!res.ok) {
      this.errors = res.errors;
      setTimeout(() => document.querySelector('.caf-errors')?.scrollIntoView({ behavior: 'smooth', block: 'center' }));
      return;
    }
    this.busy = true;
    this.router.navigate(['/assets/criticality/assessment', res.assessment!.id], { state: { toast: res.message } });
  }

  cancel(): void {
    if (this.asset && this.current) this.router.navigate(['/assets/criticality/asset', this.asset.tag]);
    else this.router.navigate(['/assets/criticality']);
  }

  statusText = statusText;

  private loadFrom(a: CriticalityAssessment): void {
    const isDraft = a.status === 'Draft';
    this.existingId = isDraft ? a.id : null;
    this.copiedFrom = isDraft ? null : a.id;
    this.input = {
      assetTag: a.assetTag,
      trigger: a.trigger,
      assessmentDate: isDraft ? a.assessmentDate : this.today,
      assessedBy: isDraft ? a.assessedBy : this.actor.name,
      templateCode: a.templateCode,
      ratings: Object.fromEntries(a.criteria.map((c) => [c.key, c.rating])),
      criterionNotes: Object.fromEntries(a.criteria.map((c) => [c.key, c.justification])),
      overrideLevel: a.overrideLevel,
      justification: a.justification,
      risk: { ...a.risk, documents: [...a.risk.documents] },
      approvers: [],
    };
    this.overrideOn = !!a.overrideLevel;
    this.nextReviewTouched = false;
    this.input.risk.nextReviewDate = '';
    a.steps.forEach((s) => (this.approverByRole[s.role] = s.approver));
    const asset = findAsset(a.assetTag);
    if (asset) {
      this.asset = asset;
      this.assetQuery = this.assetLabel(asset);
      this.current = this.api.currentFor(asset.tag);
      const open = this.api.openFor(asset.tag);
      this.openOther = open && open.id !== this.existingId ? open : null;
    }
  }

  private showToast(message: string): void {
    this.toast = message;
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => (this.toast = ''), 3500);
  }
}

function blankRisk(): CriticalityRiskInfo {
  return {
    failureConsequences: '', alternativeAvailable: '', downtimeHours: null, financialLoss: null, currency: 'INR',
    safetyEnvConsequences: '', documents: [], riskReference: '', nextReviewDate: '', remarks: '',
  };
}

function blankInput(assessor: string): AssessmentInput {
  return {
    assetTag: '', trigger: '', assessmentDate: toIsoDate(TODAY), assessedBy: assessor, templateCode: '', ratings: {}, criterionNotes: {},
    overrideLevel: null, justification: '', risk: blankRisk(), approvers: [],
  };
}
