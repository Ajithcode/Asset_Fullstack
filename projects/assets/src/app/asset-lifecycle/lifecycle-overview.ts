import { Component, DestroyRef, HostListener, effect, inject, untracked } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterModule } from '@angular/router';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import {
  LucideAngularModule, Activity, AlertTriangle, Archive, ArrowRightLeft, Boxes, CalendarClock, ChartColumn, CheckCircle2, Columns3, Download,
  Eye, Hourglass, List, MoreVertical, PackageCheck, Recycle, RefreshCw, Search, Settings2, Trash2, Wrench, X, ShieldCheck, Check, Info,
} from 'lucide-angular';
import {
  ASSET_RECORDS, AssetRecord, DateScopeService, LifecycleStage, SiteScopeService, TODAY, findAsset, toIsoDate,
} from 'shared-ui';
import {
  CURRENT_USER, DisposalProgress, LifecycleEvent, LifecycleRecord, TransitionInput, activeDisposal, ageYears, allEvents, conditionOf, disposalChecks,
  disposalHandoff, disposalProgress, eolState, eventsOf, lifecycleOf, lifecycleVersion, lifeUsed, netBookValue, plannedReplacement, recordTransition, stageColor,
  stageName, stageOf, transitionErrors, allowedNextStages, lifecycleStage, lifecycleStages, transitionRules, TRANSITION_APPROVALS, TransitionApproval, decideTransition,
  submitTransitionApproval, RETIREMENT_REASONS, OPERATIONAL_STATES, effectiveLife, extensionYears, replacementVariance, preDisposalChecklist,
} from './lifecycle.data';
import { LifecycleDetail } from './lifecycle-detail';

type View = 'summary' | 'events' | 'analytics' | 'replacement' | 'rules';
type ColKey = 'category' | 'site' | 'acquired' | 'installed' | 'commissioned' | 'stage' | 'status' | 'condition' | 'age' | 'life' | 'used' | 'replacement' | 'nbv' | 'disposal';
type KpiKey = '' | 'IN_SERVICE' | 'COMMISSIONING' | 'nearing' | 'exceeded' | 'RETIRED' | 'pendingDisposal' | 'DISPOSED';

export interface LifecycleRow {
  asset: AssetRecord;
  rec: LifecycleRecord;
  stage: string;
  condition: string;
  age: number;
  used: number;
  eol: 'ok' | 'nearing' | 'exceeded' | 'na';
  replacement: string;
  nbv: number;
  disposal: DisposalProgress;
}

const COLUMNS: { key: ColKey; label: string; on: boolean }[] = [
  { key: 'category', label: 'Category / Type', on: true },
  { key: 'site', label: 'Site / Location', on: true },
  { key: 'acquired', label: 'Purchase Date', on: false },
  { key: 'installed', label: 'Installation Date', on: false },
  { key: 'commissioned', label: 'Commissioning Date', on: false },
  { key: 'stage', label: 'Lifecycle Stage', on: true },
  { key: 'status', label: 'Operational Status', on: true },
  { key: 'condition', label: 'Condition', on: true },
  { key: 'age', label: 'Asset Age', on: true },
  { key: 'life', label: 'Expected Useful Life', on: false },
  { key: 'used', label: 'Life Used (%)', on: true },
  { key: 'replacement', label: 'Planned Replacement', on: true },
  { key: 'nbv', label: 'Net Book Value', on: false },
  { key: 'disposal', label: 'Disposal Status', on: true },
];

const REPLACEMENT_DUE = [
  { value: '', label: 'Any Time' },
  { value: 'overdue', label: 'Overdue' },
  { value: '6', label: 'Within 6 Months' },
  { value: '12', label: 'Within 12 Months' },
  { value: '24', label: 'Within 24 Months' },
];

const DAY = 86_400_000;

@Component({
  selector: 'app-lifecycle-overview',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterModule, LucideAngularModule, LifecycleDetail],
  templateUrl: './lifecycle-overview.html',
  styleUrls: ['../asset-location-history/location-history-overview.css', './lifecycle-overview.css', './lifecycle-ext.css'],
})
export class LifecycleOverview {
  readonly icons = {
    Activity, AlertTriangle, Archive, ArrowRightLeft, Boxes, CalendarClock, ChartColumn, CheckCircle2, Columns3, Download, Eye, Hourglass, List,
    MoreVertical, PackageCheck, Recycle, RefreshCw, Search, Settings2, Trash2, Wrench, X, ShieldCheck, Check, Info,
  };
  readonly columns = COLUMNS.map((c) => ({ ...c }));
  readonly dueOptions = REPLACEMENT_DUE;
  readonly disposalOptions: DisposalProgress[] = ['Not Started', 'Draft', 'Pending', 'Approved', 'Completed', 'Rejected', 'Cancelled'];
  readonly conditionOptions = ['Excellent', 'Good', 'Fair', 'Poor', 'Critical'];

  private readonly router = inject(Router);
  /** Site and date range chosen in the header. */
  private readonly siteScope = inject(SiteScopeService);
  private readonly dateScope = inject(DateScopeService);

  /** ?tag=…: one asset's lifecycle page. */
  tag = '';
  view: View = 'summary';

  // filters
  search = '';
  stageFilter = '';
  categoryFilter = '';
  typeFilter = '';
  statusFilter = '';
  conditionFilter = '';
  criticalityFilter = '';
  disposalFilter = '';
  dueFilter = '';
  siteFilter = '';
  departmentFilter = '';
  custodianFilter = '';
  acquiredFrom = '';
  acquiredTo = '';
  kpi: KpiKey = '';
  moreFilters = false;
  columnsOpen = false;
  menuTag = '';

  /** Row shown in the side panel. */
  selectedTag = '';
  page = 0;
  readonly pageSize = 10;
  toast = '';
  private toastTimer?: ReturnType<typeof setTimeout>;

  constructor() {
    const route = inject(ActivatedRoute);
    // Old sub-page URLs (/assets/lifecycle/events …) still open their tab; tabs themselves use ?view=
    route.data.pipe(takeUntilDestroyed()).subscribe((d) => (this.view = (d['view'] as View) ?? 'summary'));
    route.queryParamMap.pipe(takeUntilDestroyed()).subscribe((q) => {
      const v = q.get('view') as View | null;
      if (v && ['summary', 'events', 'analytics', 'replacement', 'rules'].includes(v)) this.view = v;
    });
    route.queryParamMap.pipe(takeUntilDestroyed()).subscribe((p) => (this.tag = findAsset(p.get('tag'))?.tag ?? ''));
    // header site / date range or new lifecycle events: back to page 1, drop a selection that left the scope
    effect(() => {
      this.siteScope.selected();
      this.dateScope.value();
      lifecycleVersion();
      untracked(() => {
        this.page = 0;
        if (this.selectedTag && !this.rows.some((r) => r.asset.tag === this.selectedTag)) this.selectedTag = '';
      });
    });
    inject(DestroyRef).onDestroy(() => clearTimeout(this.toastTimer));
  }

  // ===== Data =====

  /** Every registered asset with its lifecycle (in the header site). */
  get allRows(): LifecycleRow[] {
    lifecycleVersion();
    return ASSET_RECORDS.filter((a) => this.siteScope.matches(a.site))
      .map((asset) => {
        const rec = lifecycleOf(asset.tag);
        if (!rec) return null;
        const stage = stageOf(asset.tag);
        return {
          asset, rec, stage, condition: conditionOf(asset), age: ageYears(rec), used: lifeUsed(rec), eol: eolState(rec, stage),
          replacement: plannedReplacement(rec), nbv: netBookValue(rec, stage), disposal: disposalProgress(asset.tag),
        } as LifecycleRow;
      })
      .filter((r): r is LifecycleRow => !!r);
  }

  /** Rows matching every filter. */
  get rows(): LifecycleRow[] {
    const q = this.search.trim().toLowerCase();
    const today = toIsoDate(TODAY);
    return this.allRows.filter((r) => {
      const a = r.asset;
      if (q && !`${a.tag} ${a.name} ${a.manufacturer} ${a.model}`.toLowerCase().includes(q)) return false;
      if (this.stageFilter && r.stage !== this.stageFilter) return false;
      if (this.categoryFilter && a.category !== this.categoryFilter) return false;
      if (this.typeFilter && a.type !== this.typeFilter) return false;
      if (this.statusFilter && a.status !== this.statusFilter) return false;
      if (this.conditionFilter && r.condition !== this.conditionFilter) return false;
      if (this.criticalityFilter && a.criticality !== this.criticalityFilter) return false;
      if (this.disposalFilter && r.disposal !== this.disposalFilter) return false;
      if (this.siteFilter && a.site !== this.siteFilter) return false;
      if (this.departmentFilter && a.department !== this.departmentFilter) return false;
      if (this.custodianFilter && a.custodian !== this.custodianFilter) return false;
      if (this.acquiredFrom && r.rec.acquisitionDate < this.acquiredFrom) return false;
      if (this.acquiredTo && r.rec.acquisitionDate > this.acquiredTo) return false;
      if (this.dueFilter) {
        if (r.stage !== 'IN_SERVICE') return false;
        if (this.dueFilter === 'overdue') {
          if (r.replacement >= today) return false;
        } else {
          const limit = toIsoDate(new Date(TODAY.getTime() + Number(this.dueFilter) * 30.44 * DAY));
          if (r.replacement > limit) return false;
        }
      }
      return this.kpiMatches(r);
    });
  }

  private kpiMatches(r: LifecycleRow): boolean {
    switch (this.kpi) {
      case '': return true;
      case 'nearing': return r.eol === 'nearing';
      case 'exceeded': return r.eol === 'exceeded';
      case 'pendingDisposal': return this.isPendingDisposal(r);
      default: return r.stage === this.kpi;
    }
  }

  /** Disposal requested (draft / submitted / approved) or in the Disposal Pending stage, not yet disposed. */
  isPendingDisposal(r: LifecycleRow): boolean {
    return r.stage !== 'DISPOSED' && (r.stage === 'DISPOSAL_PENDING' || !!activeDisposal(r.asset.tag));
  }

  get kpis() {
    const rows = this.allRows;
    const count = (f: (r: LifecycleRow) => boolean) => rows.filter(f).length;
    return {
      total: rows.length,
      inService: count((r) => r.stage === 'IN_SERVICE'),
      commissioning: count((r) => r.stage === 'COMMISSIONING'),
      nearing: count((r) => r.eol === 'nearing'),
      exceeded: count((r) => r.eol === 'exceeded'),
      retired: count((r) => r.stage === 'RETIRED'),
      pendingDisposal: count((r) => this.isPendingDisposal(r)),
      disposed: count((r) => r.stage === 'DISPOSED'),
    };
  }

  setKpi(k: KpiKey): void {
    this.kpi = this.kpi === k ? '' : k;
    this.view = 'summary';
    this.onFilter();
  }

  get pageRows(): LifecycleRow[] {
    return this.rows.slice(this.page * this.pageSize, (this.page + 1) * this.pageSize);
  }

  get pageCount(): number {
    return Math.max(1, Math.ceil(this.rows.length / this.pageSize));
  }

  get selected(): LifecycleRow | undefined {
    return this.allRows.find((r) => r.asset.tag === this.selectedTag);
  }

  selectedEvents(): LifecycleEvent[] {
    return this.selectedTag ? eventsOf(this.selectedTag).slice(-5).reverse() : [];
  }

  // filter options
  get stages(): LifecycleStage[] {
    return lifecycleStages().filter((s) => s.status === 'Active');
  }
  private uniq(values: string[]): string[] {
    return [...new Set(values)].sort((a, b) => a.localeCompare(b));
  }
  get categoryOptions(): string[] { return this.uniq(ASSET_RECORDS.map((a) => a.category)); }
  get typeOptions(): string[] { return this.uniq(ASSET_RECORDS.filter((a) => !this.categoryFilter || a.category === this.categoryFilter).map((a) => a.type)); }
  get statusOptions(): string[] { return this.uniq(ASSET_RECORDS.map((a) => a.status)); }
  get siteOptions(): string[] { return this.uniq(ASSET_RECORDS.filter((a) => this.siteScope.matches(a.site)).map((a) => a.site)); }
  get departmentOptions(): string[] { return this.uniq(ASSET_RECORDS.map((a) => a.department)); }
  get custodianOptions(): string[] { return this.uniq(ASSET_RECORDS.map((a) => a.custodian)); }

  get filtersActive(): boolean {
    return !!(this.search || this.stageFilter || this.categoryFilter || this.typeFilter || this.statusFilter || this.conditionFilter || this.criticalityFilter || this.disposalFilter ||
      this.dueFilter || this.siteFilter || this.departmentFilter || this.custodianFilter || this.acquiredFrom || this.acquiredTo || this.kpi);
  }

  onFilter(): void {
    this.page = 0;
  }

  resetFilters(): void {
    this.search = this.stageFilter = this.categoryFilter = this.typeFilter = this.statusFilter = this.conditionFilter = this.criticalityFilter = '';
    this.disposalFilter = this.dueFilter = this.siteFilter = this.departmentFilter = this.custodianFilter = this.acquiredFrom = this.acquiredTo = '';
    this.kpi = '';
    this.page = 0;
  }

  isOn(key: ColKey): boolean {
    return this.columns.find((c) => c.key === key)!.on;
  }

  get visibleCount(): number {
    return this.columns.filter((c) => c.on).length;
  }

  /** Assets per lifecycle stage (8 stages); the counts always add up to Total Registered Assets. */
  get stageMix(): { code: string; name: string; color: string; n: number }[] {
    const rows = this.allRows;
    return this.stages.map((s) => ({ code: s.code, name: s.name, color: s.color, n: rows.filter((r) => r.stage === s.code).length }));
  }

  get stageMixTotal(): number {
    return this.stageMix.reduce((n, s) => n + s.n, 0);
  }

  readonly operationalStates = OPERATIONAL_STATES;
  readonly retirementReasons = RETIREMENT_REASONS;
  readonly dataSources = [
    { code: 'FE', label: 'Frontend Input' },
    { code: 'LM', label: 'Linked Master' },
    { code: 'BE', label: 'Backend Processing' },
    { code: 'FD', label: 'Field Device' },
    { code: 'EXT', label: 'External Integration' },
  ];

  // ===== Lifecycle Transition Rules & approvals =====

  get rules() {
    return transitionRules();
  }

  get approvals(): TransitionApproval[] {
    lifecycleVersion();
    const tags = new Set(this.allRows.map((r) => r.asset.tag));
    return TRANSITION_APPROVALS.filter((a) => tags.has(a.tag));
  }

  get pendingApprovals(): number {
    return this.approvals.filter((a) => a.status === 'Pending').length;
  }

  decide(a: TransitionApproval, approve: boolean): void {
    const errors = decideTransition(a, approve, approve ? '' : 'Rejected from the approvals queue');
    if (errors.length) return this.showToast(`${a.id} could not be approved: ${errors[0]}`);
    this.showToast(approve ? `${a.id} approved: ${a.tag} ${stageName(a.from)} → ${stageName(a.to)} recorded` : `${a.id} rejected; ${a.tag} stays ${stageName(a.from)}`);
  }

  approvalClass(s: TransitionApproval['status']): string {
    return s === 'Approved' ? 'st-green' : s === 'Rejected' ? 'st-red' : 'st-amber';
  }

  // ===== Replacement planning: budget, planned vs actual =====

  /** Assets already replaced (retired / pending disposal / disposed with an actual replacement date). */
  get replacedRows(): LifecycleRow[] {
    return this.rows.filter((r) => !!r.rec.replacementPlan.actualDate).sort((a, b) => (b.rec.replacementPlan.actualDate ?? '').localeCompare(a.rec.replacementPlan.actualDate ?? ''));
  }

  get replacementTotals() {
    const list = this.replacementRows;
    const estimate = list.reduce((n, r) => n + r.rec.replacementEstimate, 0);
    const budget = list.reduce((n, r) => n + r.rec.replacementPlan.budget, 0);
    return { estimate, budget, gap: estimate - budget, approved: list.filter((r) => r.rec.replacementPlan.budgetStatus === 'Approved').length, extended: list.filter((r) => extensionYears(r.rec) > 0).length };
  }

  budgetClass(s: string): string {
    return s === 'Approved' ? 'st-green' : s === 'Requested' ? 'st-amber' : 'st-gray';
  }

  variance(r: LifecycleRow): number | null {
    return replacementVariance(r.rec);
  }

  readonly effectiveLife = effectiveLife;
  readonly extensionYears = extensionYears;

  // ===== Views =====

  setView(v: View): void {
    this.view = v;
    this.router.navigate(['/assets/lifecycle'], { queryParams: v === 'summary' ? {} : { view: v }, replaceUrl: true });
  }

  /** Lifecycle events of the assets in scope (header site and date range), newest first. */
  get events(): LifecycleEvent[] {
    lifecycleVersion();
    const tags = new Set(this.rows.map((r) => r.asset.tag));
    return allEvents().filter((e) => tags.has(e.tag) && this.dateScope.matches(e.date));
  }

  get eventPageRows(): LifecycleEvent[] {
    return this.events.slice(this.page * this.pageSize, (this.page + 1) * this.pageSize);
  }

  get eventPageCount(): number {
    return Math.max(1, Math.ceil(this.events.length / this.pageSize));
  }

  assetName(tag: string): string {
    return findAsset(tag)?.name ?? tag;
  }

  // ===== Analytics =====

  get stageDistribution() {
    const rows = this.rows;
    const max = Math.max(1, ...this.stages.map((s) => rows.filter((r) => r.stage === s.code).length));
    return this.stages.map((s) => {
      const n = rows.filter((r) => r.stage === s.code).length;
      return { code: s.code, name: s.name, color: s.color, n, w: (n / max) * 100 };
    });
  }

  get ageProfile() {
    const rows = this.rows.filter((r) => r.stage !== 'DISPOSED');
    const buckets = [
      { label: '< 2 years', f: (a: number) => a < 2 },
      { label: '2 – 5 years', f: (a: number) => a >= 2 && a < 5 },
      { label: '5 – 10 years', f: (a: number) => a >= 5 && a < 10 },
      { label: '10+ years', f: (a: number) => a >= 10 },
    ].map((b) => ({ label: b.label, n: rows.filter((r) => b.f(r.age)).length }));
    const max = Math.max(1, ...buckets.map((b) => b.n));
    return buckets.map((b) => ({ ...b, w: (b.n / max) * 100 }));
  }

  /** Replacements due per year (In Service assets), with estimated cost; overdue grouped first. */
  get replacementForecast() {
    const rows = this.rows.filter((r) => r.stage === 'IN_SERVICE');
    const thisYear = TODAY.getFullYear();
    const groups = [{ label: 'Overdue', f: (r: LifecycleRow) => r.replacement < toIsoDate(TODAY) }, ...[0, 1, 2, 3, 4].map((i) => ({
      label: String(thisYear + i),
      f: (r: LifecycleRow) => r.replacement >= toIsoDate(TODAY) && Number(r.replacement.slice(0, 4)) === thisYear + i,
    }))].map((g) => {
      const list = rows.filter(g.f);
      return { label: g.label, n: list.length, cost: list.reduce((s, r) => s + r.rec.replacementEstimate, 0) };
    });
    const max = Math.max(1, ...groups.map((g) => g.n));
    return groups.map((g) => ({ ...g, w: (g.n / max) * 100 }));
  }

  get disposalBacklog() {
    const rows = this.rows;
    return (['Draft', 'Pending', 'Approved', 'Completed', 'Rejected', 'Cancelled'] as DisposalProgress[]).map((s) => ({ status: s, n: rows.filter((r) => r.disposal === s).length }));
  }

  get nearingList(): LifecycleRow[] {
    return this.rows.filter((r) => r.eol === 'nearing' || r.eol === 'exceeded').sort((a, b) => b.used - a.used || a.replacement.localeCompare(b.replacement));
  }

  // ===== Replacement planning =====

  get replacementRows(): LifecycleRow[] {
    return this.rows.filter((r) => r.stage === 'IN_SERVICE' || r.stage === 'COMMISSIONING').sort((a, b) => a.replacement.localeCompare(b.replacement));
  }

  monthsLeft(r: LifecycleRow): number {
    return Math.round((new Date(`${r.replacement}T00:00:00`).getTime() - TODAY.getTime()) / (30.44 * DAY));
  }

  // ===== Display helpers =====

  stageName = stageName;
  stageColor = stageColor;
  readonly Math = Math;

  /** Position of a stage in the journey (for the progress strip). */
  seqOf(code: string): number {
    return lifecycleStage(code)?.sequence ?? 0;
  }

  usedClass(r: LifecycleRow): string {
    return r.eol === 'exceeded' ? 'u-red' : r.eol === 'nearing' ? 'u-amber' : r.stage === 'COMMISSIONING' ? 'u-gray' : 'u-green';
  }

  statusClass(status: string): string {
    if (status === 'Active') return 'st-green';
    if (status === 'Under Maintenance' || status === 'Checked Out') return 'st-amber';
    if (status === 'In Repair' || status === 'Disposed') return 'st-red';
    return 'st-gray';
  }

  conditionClass(c: string): string {
    return c === 'Excellent' || c === 'Good' ? 'st-green' : c === 'Fair' ? 'st-amber' : 'st-red';
  }

  disposalClass(d: DisposalProgress): string {
    return d === 'Completed' ? 'st-green' : d === 'Approved' ? 'st-blue' : d === 'Pending' || d === 'Draft' ? 'st-amber' : d === 'Not Started' ? 'st-gray' : 'st-red';
  }

  fmtDate(iso: string | null): string {
    if (!iso) return '—';
    return new Date(`${iso.slice(0, 10)}T00:00:00`).toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' });
  }

  fmtAed(n: number): string {
    return 'INR ' + n.toLocaleString('en-US');
  }

  // ===== Row actions =====

  open(tag: string): void {
    this.menuTag = '';
    this.router.navigate(['/assets/lifecycle'], { queryParams: { tag } });
  }

  select(r: LifecycleRow): void {
    this.selectedTag = this.selectedTag === r.asset.tag ? '' : r.asset.tag;
  }

  toggleMenu(tag: string, e: Event): void {
    e.stopPropagation();
    this.menuTag = this.menuTag === tag ? '' : tag;
  }

  // ----- Update Stage (recorded as a lifecycle event) -----

  stageAsset: AssetRecord | null = null;
  stageForm: TransitionInput = { to: '', date: '', reason: '', approvalRef: '', fields: {} };
  stageErrors: string[] = [];
  stagePickTag = '';
  /** Searchable asset picker (the list opens inside the dialog). */
  stageQuery = '';
  stageMenu = false;
  stageActive = 0;

  openStage(tag = ''): void {
    this.menuTag = '';
    this.stageAsset = tag ? findAsset(tag) ?? null : null;
    this.stagePickTag = tag;
    this.stageQuery = this.stageAsset ? this.stageLabel(this.stageAsset) : '';
    this.stageMenu = false;
    this.stageForm = { to: '', date: toIsoDate(TODAY), reason: '', approvalRef: '', fields: {} };
    this.stageErrors = [];
    this.stageOpen = true;
  }

  stageOpen = false;

  pickStageAsset(): void {
    this.stageAsset = findAsset(this.stagePickTag) ?? null;
    this.stageForm.to = '';
    this.stageErrors = [];
  }

  stageLabel(a: AssetRecord): string {
    return `${a.tag} · ${a.name}`;
  }

  /** Assets matching the typed text (all of them while the box shows the picked asset). */
  get stageMatches(): AssetRecord[] {
    const q = this.stageQuery.trim().toLowerCase();
    const all = this.stageAssetOptions;
    if (!q || (this.stageAsset && this.stageQuery === this.stageLabel(this.stageAsset))) return all;
    return all.filter((a) => a.tag.toLowerCase().includes(q) || a.name.toLowerCase().includes(q));
  }

  openStageMenu(): void {
    this.stageMenu = true;
    const i = this.stageAsset ? this.stageMatches.findIndex((a) => a.tag === this.stageAsset!.tag) : 0;
    this.stageActive = Math.max(0, i);
  }

  onStageQuery(value: string): void {
    this.stageQuery = value;
    this.stageMenu = true;
    this.stageActive = 0;
    // Typing over the picked asset clears it until another one is chosen.
    if (this.stageAsset && value !== this.stageLabel(this.stageAsset)) {
      this.stagePickTag = '';
      this.pickStageAsset();
    }
  }

  chooseStageAsset(tag: string): void {
    this.stagePickTag = tag;
    this.pickStageAsset();
    if (this.stageAsset) this.stageQuery = this.stageLabel(this.stageAsset);
    this.stageMenu = false;
  }

  onStageKey(e: KeyboardEvent): void {
    const list = this.stageMatches;
    if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
      e.preventDefault();
      if (!this.stageMenu) return this.openStageMenu();
      const step = e.key === 'ArrowDown' ? 1 : -1;
      this.stageActive = list.length ? (this.stageActive + step + list.length) % list.length : 0;
      setTimeout(() => document.querySelector('#lc-asset-list .is-active')?.scrollIntoView({ block: 'nearest' }));
    } else if (e.key === 'Enter' && this.stageMenu) {
      e.preventDefault();
      const a = list[this.stageActive];
      if (a) this.chooseStageAsset(a.tag);
    } else if (e.key === 'Escape' && this.stageMenu) {
      e.stopPropagation();
      this.stageMenu = false;
    }
  }

  get stageAssetOptions(): AssetRecord[] {
    return this.allRows.filter((r) => r.stage !== 'DISPOSED').map((r) => r.asset);
  }

  get currentStage(): string {
    return this.stageAsset ? stageOf(this.stageAsset.tag) : '';
  }

  /** Stages the asset may move to (Disposal Pending / Disposed are set by the Disposal module, shown disabled). */
  get nextStages(): LifecycleStage[] {
    return this.stageAsset ? allowedNextStages(this.currentStage, this.stageAsset.category) : [];
  }

  isDisposalStage(code: string): boolean {
    return code === 'DISPOSAL_PENDING' || code === 'DISPOSED';
  }

  get targetStage(): LifecycleStage | undefined {
    return this.stageForm.to ? lifecycleStage(this.stageForm.to) : undefined;
  }

  /** Mandatory fields of the target stage that the dialog asks for (date, reason and approval have their own inputs). */
  get extraFields(): string[] {
    return (this.targetStage?.mandatoryFields ?? []).filter((f) => !['Effective Date', 'Reason', 'Approval Reference', 'Disposal Reference'].includes(f));
  }

  saveStage(): void {
    if (!this.stageAsset) {
      this.stageErrors = ['Choose the asset.'];
      return;
    }
    this.stageErrors = transitionErrors(this.stageAsset, this.stageForm);
    if (this.stageErrors.length) return;
    const e = recordTransition(this.stageAsset, this.stageForm);
    this.stageOpen = false;
    this.selectedTag = this.stageAsset.tag;
    this.showToast(`${this.stageAsset.tag}: ${stageName(e.from)} → ${stageName(e.to)} recorded`);
  }

  /** Transitions that need approval go to the approvals queue (Lifecycle Transition Rules); the stage changes on approval. */
  submitForApproval(): void {
    if (!this.stageAsset) {
      this.stageErrors = ['Choose the asset.'];
      return;
    }
    this.stageErrors = transitionErrors(this.stageAsset, this.stageForm, true);
    if (this.stageErrors.length) return;
    const a = submitTransitionApproval(this.stageAsset, this.stageForm);
    this.stageOpen = false;
    this.showToast(`${a.id} sent for approval (${a.approverRole}): ${a.tag} ${stageName(a.from)} → ${stageName(a.to)}`);
  }

  // ----- Request Disposal (hand-over to the Disposal module) -----

  disposalAsset: AssetRecord | null = null;

  openDisposal(tag: string): void {
    this.menuTag = '';
    this.disposalAsset = findAsset(tag) ?? null;
  }

  get disposalCheck() {
    return this.disposalAsset ? disposalChecks(this.disposalAsset) : { blockers: [], warnings: [] };
  }

  /** The 7 pre-disposal checks (owner modules), shown before continuing. */
  get preChecks() {
    return this.disposalAsset ? preDisposalChecklist(this.disposalAsset) : [];
  }

  /** What is passed to the Disposal module (shown before continuing). */
  get handoffFields(): { label: string; value: string }[] {
    const a = this.disposalAsset;
    if (!a) return [];
    const rec = lifecycleOf(a.tag)!;
    const stage = stageOf(a.tag);
    return [
      { label: 'Asset', value: `${a.tag} · ${a.name}` },
      { label: 'Category / Type', value: `${a.category} / ${a.type}` },
      { label: 'Lifecycle Stage', value: stageName(stage) },
      { label: 'Status / Condition', value: `${a.status} / ${conditionOf(a)}` },
      { label: 'Acquired / Commissioned', value: `${this.fmtDate(rec.acquisitionDate)} / ${this.fmtDate(rec.commissioningDate)}` },
      { label: 'Expected Useful Life', value: `${rec.usefulLifeYears} years (${lifeUsed(rec)}% used)` },
      { label: 'Location / Custodian', value: `${a.site} - ${a.area} / ${a.custodian}` },
      { label: 'Net Book Value', value: this.fmtAed(netBookValue(rec, stage)) },
    ];
  }

  continueToDisposal(): void {
    const a = this.disposalAsset;
    if (!a || this.disposalCheck.blockers.length) return;
    this.disposalAsset = null;
    this.router.navigate(['/assets/disposal/new-disposal'], { queryParams: disposalHandoff(a) });
  }

  // ===== Export =====

  export(): void {
    const head = ['Asset ID', 'Asset Name', 'Category', 'Type', 'Site', 'Location', 'Purchase Date', 'Installation Date', 'Commissioning Date', 'Lifecycle Stage', 'Operational Status', 'Condition',
      'Asset Age (years)', 'Expected Useful Life (years)', 'Life Used (%)', 'Planned Replacement', 'Net Book Value (INR)', 'Disposal Status'];
    const lines = [head, ...this.rows.map((r) => [r.asset.tag, r.asset.name, r.asset.category, r.asset.type, r.asset.site, r.asset.area, r.rec.acquisitionDate, r.rec.installationDate ?? '', r.rec.commissioningDate ?? '',
      stageName(r.stage), r.asset.status, r.condition, r.age, r.rec.usefulLifeYears, r.used, r.replacement, r.nbv, r.disposal])];
    const csv = lines.map((l) => l.map((v) => `"${String(v).replace(/"/g, '""')}"`).join(',')).join('\r\n');
    const url = URL.createObjectURL(new Blob([csv], { type: 'text/csv;charset=utf-8' }));
    const link = Object.assign(document.createElement('a'), { href: url, download: `asset-lifecycle-${toIsoDate(TODAY)}.csv` });
    link.click();
    URL.revokeObjectURL(url);
    this.showToast(`Exported ${this.rows.length} assets`);
  }

  readonly currentUser = CURRENT_USER;

  @HostListener('document:click')
  closeMenus(): void {
    this.menuTag = '';
    this.columnsOpen = false;
  }

  @HostListener('document:keydown.escape')
  onEscape(): void {
    this.stageOpen = false;
    this.disposalAsset = null;
    this.menuTag = '';
    this.columnsOpen = false;
  }

  private showToast(text: string): void {
    this.toast = text;
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => (this.toast = ''), 4000);
  }
}
