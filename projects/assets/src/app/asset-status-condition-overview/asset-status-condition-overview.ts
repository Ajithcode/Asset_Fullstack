import { Component, OnDestroy, OnInit, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router, RouterModule } from '@angular/router';
import {
  LucideAngularModule,
  Boxes,
  CircleCheck,
  ClipboardCheck,
  ClipboardList,
  Ban,
  Check,
  Pencil,
  Plus,
  RefreshCw,
  Search,
  TriangleAlert,
  Wrench,
  X,
} from 'lucide-angular';
import { Subject, Subscription, debounceTime } from 'rxjs';
import { apiErrorMessage } from '../services/asset-api';
import { pushToast } from 'shared-ui';
import {
  CONDITION_MASTER,
  OPERATIONAL_STATUSES,
  PHYSICAL_CONDITIONS,
  STATUS_MASTER,
  STATUS_TRANSITIONS,
  dueState,
  StatusConditionAsset,
  StatusConditionChange,
  StatusConditionOptions,
  StatusConditionService,
  StatusConditionSummary,
  conditionTone,
  formatDate,
  formatDateTime,
  stateTone,
  statusTone,
} from './status-condition.service';
import { AssessmentCount, AssetStateDimensions, DUE_WINDOW_DAYS, stateDimensionsOf } from './asset-state';
import { StatusModelPanel } from './review/status-model-panel';

/** Asset Summary, Status Change History, Condition Assessment History. */
type View = 'assets' | 'status' | 'condition';
type ColumnKey = 'category' | 'site' | 'criticality' | 'health' | 'assessed' | 'source' | 'due' | 'issues' | 'updatedBy' | 'lifecycle';

interface Kpi {
  label: string;
  value: number;
  icon: typeof Boxes;
  /** Sets the filters to list these assets when clicked. */
  status?: string;
  condition?: string;
  hint?: string;
}

const PAGE_SIZE = 20;
/** Largest page the /assets API returns: used once to build the Site / Category / Type filter lists. */
const FACET_PAGE_SIZE = 100;
/** Condition filter value for the Poor / Critical card (the API takes a comma-separated list). */
const POOR_OR_CRITICAL = 'Poor,Critical';

/**
 * Assets > Asset Status & Condition (menu page): summary cards, the asset list with current status and condition,
 * and the history of status & condition changes with their approvals.
 * Update opens /assets/asset-status-condition/update (optionally ?tag= / ?change=).
 */
@Component({
  selector: 'app-asset-status-condition-overview',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterModule, LucideAngularModule, StatusModelPanel],
  templateUrl: './asset-status-condition-overview.html',
  styleUrls: [
    '../asset-status-condition/asset-status-condition.css',
    '../asset-status-condition/asset-status-condition-panels.css',
    './asset-status-condition-overview.css',
  ],
})
export class AssetStatusConditionOverview implements OnInit, OnDestroy {
  readonly icons = { Boxes, CircleCheck, ClipboardCheck, ClipboardList, Ban, Check, Pencil, Plus, RefreshCw, Search, TriangleAlert, Wrench, X };
  /** From GET /options (the API's spelling); the built-in list until it loads. */
  statuses: string[] = [...OPERATIONAL_STATUSES];
  readonly conditions = PHYSICAL_CONDITIONS;
  readonly poorOrCritical = POOR_OR_CRITICAL;
  readonly statusTone = statusTone;
  readonly conditionTone = conditionTone;
  readonly stateTone = stateTone;
  readonly formatDate = formatDate;
  readonly formatDateTime = formatDateTime;
  readonly dueState = dueState;
  /** The 8 state dimensions of an asset (details panel); dimensions the API does not return show '–'. */
  dimensionsOf(a: StatusConditionAsset): AssetStateDimensions | null {
    return stateDimensionsOf(a);
  }
  readonly statusMaster = STATUS_MASTER;
  readonly conditionMaster = CONDITION_MASTER;
  readonly transitions = STATUS_TRANSITIONS;
  /** Assessment sources from GET /options. */
  sources: string[] = [];
  /** Filter lists built from the assets the API returned (sites, categories, types per category). */
  sites: string[] = [];
  categories: string[] = [];
  private typesByCategory = new Map<string, Set<string>>();
  readonly criticalities = ['Critical', 'High', 'Medium', 'Low'];
  /** Condition assessment counts for the State Model panel (from /summary and the /assets due filter). */
  assessmentCounts: AssessmentCount[] = [];
  /** About 10 columns by default; the rest can be switched on. */
  readonly columns: { key: ColumnKey; label: string; on: boolean }[] = [
    { key: 'category', label: 'Category / Type', on: true },
    { key: 'site', label: 'Site / Location', on: true },
    { key: 'criticality', label: 'Criticality', on: true },
    { key: 'health', label: 'Health Score', on: true },
    { key: 'assessed', label: 'Last Assessment', on: true },
    { key: 'source', label: 'Assessment Source', on: false },
    { key: 'due', label: 'Next Assessment Due', on: true },
    { key: 'issues', label: 'Open Issues / WOs', on: false },
    { key: 'updatedBy', label: 'Last Updated By', on: false },
    { key: 'lifecycle', label: 'Lifecycle State', on: false },
  ];

  private readonly api = inject(StatusConditionService);
  private readonly router = inject(Router);
  private readonly search$ = new Subject<void>();
  private subs: Subscription[] = [];
  private listSub?: Subscription;

  view: View = 'assets';
  search = '';
  status = '';
  condition = '';
  /** Change histories only: Draft, Pending Approval, Approved or Rejected. */
  state = '';
  site = '';
  category = '';
  assetType = '';
  criticality = '';
  source = '';
  due = '';
  /** Date range: last assessment (summary) or change date (histories). */
  from = '';
  to = '';
  /** History of one asset (from the details panel). */
  historyAsset: StatusConditionAsset | null = null;
  /** Asset shown in the right-side details panel. */
  detail: StatusConditionAsset | null = null;
  detailChanges: StatusConditionChange[] = [];
  colsOpen = false;
  mastersOpen = false;
  page = 1;
  readonly pageSize = PAGE_SIZE;

  summary: StatusConditionSummary | null = null;
  kpis: Kpi[] = [];
  assets: StatusConditionAsset[] = [];
  changes: StatusConditionChange[] = [];
  total = 0;
  loading = false;
  loadError = '';

  /** Change opened in the details / approval dialog. */
  selected: StatusConditionChange | null = null;
  decision: 'approve' | 'reject' | null = null;
  comments = '';
  acting = false;
  dialogError = '';

  ngOnInit(): void {
    this.subs.push(this.search$.pipe(debounceTime(300)).subscribe(() => this.reload()));
    this.loadOptions();
    this.loadFacets();
    this.loadSummary();
    this.reload();
  }

  ngOnDestroy(): void {
    this.subs.forEach((s) => s.unsubscribe());
    this.listSub?.unsubscribe();
  }

  /** Statuses and assessment sources from GET /options. */
  private loadOptions(): void {
    this.subs.push(
      this.api.options().subscribe({
        next: (o: StatusConditionOptions) => {
          if (o.statuses?.length) this.statuses = o.statuses;
          this.sources = o.assessmentSources ?? [];
        },
        error: () => undefined,
      }),
    );
  }

  /** Site / Category / Type filter lists from one page of the asset list (the API has no facet endpoint). */
  private loadFacets(): void {
    this.subs.push(
      this.api.assets({ page: 1, pageSize: FACET_PAGE_SIZE }).subscribe({
        next: (res) => this.addFacets(res.items),
        error: () => undefined,
      }),
    );
  }

  private addFacets(rows: StatusConditionAsset[]): void {
    const sites = new Set(this.sites);
    const categories = new Set(this.categories);
    for (const a of rows) {
      if (a.siteName) sites.add(a.siteName);
      if (a.category) {
        categories.add(a.category);
        if (a.assetType) {
          const types = this.typesByCategory.get(a.category) ?? new Set<string>();
          types.add(a.assetType);
          this.typesByCategory.set(a.category, types);
        }
      }
    }
    this.sites = [...sites].sort();
    this.categories = [...categories].sort();
  }

  // ===== Loading =====

  loadSummary(): void {
    this.subs.push(
      this.api.summary().subscribe({
        next: (s) => {
          this.summary = s;
          this.loadAssessmentCounts(s);
          this.kpis = [
            { label: 'Total Assets', value: s.totalAssets, icon: Boxes },
            { label: 'Operational Assets', value: s.operationalAssets, icon: CircleCheck, status: 'Active' },
            { label: 'Under Maintenance', value: s.underMaintenance, icon: Wrench, status: 'Under Maintenance' },
            { label: 'Poor / Critical Condition', value: s.poorOrCritical, icon: TriangleAlert, condition: POOR_OR_CRITICAL },
            { label: 'Out of Service', value: s.outOfService, icon: Ban, status: 'Out of Service' },
            { label: 'Condition Assessments Due', value: s.assessmentsDue, icon: ClipboardCheck, hint: `Due within ${s.assessmentDueWithinDays} days or overdue` },
          ];
        },
        error: (err) => (this.loadError = apiErrorMessage(err, 'Could not load the status summary.')),
      }),
    );
  }

  /** Condition assessment counts: due from /summary, overdue from the /assets due filter; "assessed" is not given by the API. */
  private loadAssessmentCounts(s: StatusConditionSummary): void {
    const windowDays = s.assessmentDueWithinDays || DUE_WINDOW_DAYS;
    const count = (overdue: number | null): AssessmentCount[] => [
      {
        kind: 'Condition',
        label: 'Condition assessments',
        assessed: null,
        due: s.assessmentsDue,
        overdue,
        definition: `Physical condition: next assessment overdue or due within ${windowDays} days`,
      },
    ];
    this.assessmentCounts = count(null);
    this.subs.push(
      this.api.assets({ due: 'Overdue', page: 1, pageSize: 1 }).subscribe({
        next: (res) => (this.assessmentCounts = count(res.totalCount)),
        error: () => undefined,
      }),
    );
  }

  reload(page = 1): void {
    this.page = page;
    this.loading = true;
    this.loadError = '';
    this.listSub?.unsubscribe();
    const filters = {
      search: this.search, status: this.status, condition: this.condition, site: this.site, category: this.category, assetType: this.assetType,
      criticality: this.criticality, source: this.source, due: this.due, from: this.from, to: this.to, page, pageSize: PAGE_SIZE,
    };
    if (this.view === 'assets') {
      this.listSub = this.api.assets(filters).subscribe({
        next: (res) => {
          this.assets = res.items;
          this.addFacets(res.items);
          this.total = res.totalCount;
          this.loading = false;
        },
        error: (err) => this.fail(err),
      });
    } else {
      this.listSub = this.api.changes({ ...filters, state: this.state, kind: this.view, assetRegistrationId: this.historyAsset?.assetRegistrationId }).subscribe({
        next: (res) => {
          this.changes = res.items;
          this.total = res.totalCount;
          this.loading = false;
        },
        error: (err) => this.fail(err),
      });
    }
  }

  private fail(err: unknown): void {
    this.loading = false;
    this.loadError = apiErrorMessage(err, 'Could not load the list.');
  }

  refresh(): void {
    this.loadSummary();
    this.reload(this.page);
  }

  // ===== Filters =====

  onSearch(): void {
    this.search$.next();
  }

  setView(view: View): void {
    if (this.view === view) return;
    this.view = view;
    if (view === 'assets') this.historyAsset = null;
    this.reload();
  }

  get typeOptions(): string[] {
    const types = this.category
      ? [...(this.typesByCategory.get(this.category) ?? [])]
      : [...this.typesByCategory.values()].flatMap((t) => [...t]);
    return [...new Set(types)].sort();
  }

  get filtersActive(): boolean {
    return !!(this.search || this.status || this.condition || this.site || this.category || this.assetType || this.criticality || this.source || this.due || this.from || this.to || this.state || this.historyAsset);
  }

  resetFilters(): void {
    this.search = this.status = this.condition = this.site = this.category = this.assetType = this.criticality = this.source = this.due = this.from = this.to = this.state = '';
    this.historyAsset = null;
    this.reload();
  }

  onCategory(): void {
    if (this.assetType && !this.typeOptions.includes(this.assetType)) this.assetType = '';
    this.reload();
  }

  col(key: ColumnKey): boolean {
    return this.columns.find((c) => c.key === key)!.on;
  }

  get colCount(): number {
    return 5 + this.columns.filter((c) => c.on).length;
  }

  dueClass(a: StatusConditionAsset): string {
    const d = dueState(a);
    return d === 'Overdue' ? 'pill--critical' : d === 'Due Soon' ? 'pill--warn' : '';
  }

  // ===== Details panel =====

  showDetail(a: StatusConditionAsset): void {
    if (this.detail?.assetRegistrationId === a.assetRegistrationId) {
      this.detail = null;
      return;
    }
    this.detail = a;
    this.detailChanges = [];
    this.subs.push(this.api.changes({ assetRegistrationId: a.assetRegistrationId, page: 1, pageSize: 5 }).subscribe((res) => (this.detailChanges = res.items)));
  }

  /** Status Change History / Condition Assessment History of one asset. */
  viewHistory(a: StatusConditionAsset, view: 'status' | 'condition' = 'condition'): void {
    this.historyAsset = a;
    this.detail = null;
    this.view = view;
    this.reload();
  }

  /** "Active → Under Maintenance" or "No change" for a history row. */
  statusLine(c: StatusConditionChange): string {
    return c.newStatus && c.newStatus !== c.previousStatus ? `${c.previousStatus || '-'} → ${c.newStatus}` : 'Status unchanged';
  }

  pickKpi(k: Kpi): void {
    this.status = k.status ?? '';
    this.condition = k.condition ?? '';
    this.reload();
  }

  get pageCount(): number {
    return Math.max(1, Math.ceil(this.total / PAGE_SIZE));
  }

  get rangeLabel(): string {
    if (!this.total) return '0 items';
    const from = (this.page - 1) * PAGE_SIZE + 1;
    const to = Math.min(this.total, this.page * PAGE_SIZE);
    return `${from}–${to} of ${this.total}`;
  }

  // ===== Navigation =====

  openUpdate(asset?: StatusConditionAsset): void {
    const queryParams = asset ? { tag: asset.assetTag || asset.assetRegistrationId } : {};
    this.router.navigate(['/assets/asset-status-condition/update'], { queryParams });
  }

  editChange(c: StatusConditionChange): void {
    this.router.navigate(['/assets/asset-status-condition/update'], { queryParams: { change: c.id } });
  }

  openPending(a: StatusConditionAsset): void {
    if (!a.pendingChangeId) return;
    this.subs.push(
      this.api.change(a.pendingChangeId).subscribe({
        next: (c) => this.openChange(c),
        error: (err) => this.showToast(apiErrorMessage(err, 'Could not load the change.')),
      }),
    );
  }

  // ===== Change details / approval =====

  openChange(c: StatusConditionChange): void {
    this.selected = c;
    this.decision = null;
    this.comments = '';
    this.dialogError = '';
  }

  closeChange(): void {
    if (this.acting) return;
    this.selected = null;
  }

  currentLevel(c: StatusConditionChange) {
    return c.state === 'Pending Approval' ? c.approvals.find((a) => a.status === 'Pending') ?? null : null;
  }

  startDecision(kind: 'approve' | 'reject'): void {
    this.decision = kind;
    this.dialogError = '';
  }

  confirmDecision(): void {
    const c = this.selected;
    if (!c || !this.decision) return;
    if (this.decision === 'reject' && !this.comments.trim()) {
      this.dialogError = 'Enter a reason for rejecting the change.';
      return;
    }
    this.acting = true;
    const call = this.decision === 'approve' ? this.api.approve(c.id, this.comments.trim()) : this.api.reject(c.id, this.comments.trim());
    this.subs.push(
      call.subscribe({
        next: (updated) => {
          this.acting = false;
          this.selected = updated;
          this.decision = null;
          this.comments = '';
          this.showToast(
            updated.state === 'Approved'
              ? `${updated.changeNumber} approved. ${updated.assetTag} is now ${updated.newStatus || updated.previousStatus} / ${updated.newCondition || updated.previousCondition}.`
              : updated.state === 'Rejected'
                ? `${updated.changeNumber} rejected.`
                : `${updated.changeNumber} approved at this level; waiting for the next approver.`,
          );
          this.refresh();
        },
        error: (err) => {
          this.acting = false;
          this.dialogError = apiErrorMessage(err, 'Could not save the decision.');
        },
      }),
    );
  }

  deleteDraft(c: StatusConditionChange): void {
    this.subs.push(
      this.api.deleteDraft(c.id).subscribe({
        next: () => {
          this.selected = null;
          this.showToast(`Draft ${c.changeNumber} deleted.`);
          this.refresh();
        },
        error: (err) => (this.dialogError = apiErrorMessage(err, 'Could not delete the draft.')),
      }),
    );
  }

  /** "Source: Inspection · Operational status: Active" line of a history row. */
  sourceLine(c: StatusConditionChange): string {
    return [c.assessmentSource ? `Source: ${c.assessmentSource}` : '', c.newStatus ? `Operational status: ${c.newStatus}` : '']
      .filter(Boolean)
      .join(' · ');
  }

  showToast(message: string): void {
    // shared toast: durations, hover-pause and close button live in shared-ui (toast.ts)
    pushToast(message);
  }

  trackAsset = (_: number, a: StatusConditionAsset) => a.assetRegistrationId;
  trackChange = (_: number, c: StatusConditionChange) => c.id;
}
