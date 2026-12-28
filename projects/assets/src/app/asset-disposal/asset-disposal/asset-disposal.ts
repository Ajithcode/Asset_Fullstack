import { Component, HostListener, OnDestroy, OnInit, effect, inject, untracked } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterModule } from '@angular/router';
import {
  LucideAngularModule,
  ArrowRight,
  Ban,
  Building2,
  CalendarDays,
  Check,
  ChevronDown,
  ChevronLeft,
  ChevronRight,
  CircleCheck,
  CircleX,
  Clock,
  Download,
  EllipsisVertical,
  FileText,
  Folder,
  Funnel,
  ListChecks,
  Lock,
  MapPin,
  Package,
  Paperclip,
  Pencil,
  Plus,
  Recycle,
  Save,
  Search,
  ShieldCheck,
  SlidersHorizontal,
  Trash2,
  Upload,
  X,
} from 'lucide-angular';
import { Observable, catchError, forkJoin, map, of } from 'rxjs';
import { DateScopeService, ExportMenu, ExportRequest, ExportService, pushToast } from 'shared-ui';
import { apiErrorMessage } from '../../services/asset-api';
import { AssetLifecycleService, ComplianceHoldDto } from '../../asset-lifecycle/asset-lifecycle.service';
import { AssetDisposalService, DisposalApproverDto, DisposalListItemDto, DisposalRequestDto, toUiStatus } from '../asset-disposal.service';

export type DisposalStatus = 'Draft' | 'Pending' | 'Approved' | 'Completed' | 'Rejected' | 'Cancelled';
/** Disposal methods offered by the Asset API (GET /api/asset-disposals/options). */
export type DisposalMethod = string;

export interface DisposalAttachment {
  name: string;
  size: number;
  added: string;
  /** Media URL of a file stored on the request; unset for files added in this session only. */
  url?: string;
  description?: string;
}

export interface DisposalNote {
  text: string;
  by: string;
  /** ISO date-time */
  at: string;
}

export interface DisposalRequest {
  /** Asset API id of the disposal request. */
  id: string;
  /** Request number, e.g. "DSP-000012" */
  reference: string;
  /** Request title. */
  title: string;
  /** First asset of the request (or the title when it has none). */
  assetName: string;
  tag: string;
  category: string;
  /** Short site name shown in the table. */
  location: string;
  /** Site and area shown in the details panel. */
  locationDetail: string;
  method: DisposalMethod;
  status: DisposalStatus;
  /** ISO date-time */
  requested: string;
  requestedBy: string;
  reason: string;
  serial: string;
  model: string;
  manufacturer: string;
  /** Total estimated value. */
  value: number;
  currency: string;
  assetCount: number;
  vendor: string;
  pendingWith: string;
  /** Planned disposal date (method step), yyyy-mm-dd. */
  plannedDate: string;
  attachments: DisposalAttachment[];
  notes: DisposalNote[];
  /** Every asset in the request, once its details are loaded. */
  items?: DisposalItem[];
  /** Approval levels, once the details are loaded. */
  approvers?: DisposalApproverDto[];
  submittedAt?: string | null;
  submittedBy?: string | null;
  completedAt?: string | null;
  /** Completion (record execution & close): actual disposal date, recovered value, certificate. */
  actualDate?: string;
  recoveredValue?: number | null;
  certificateNumber?: string;
  certificateName?: string;
  /** True once GET /api/asset-disposals/{id} has filled in the details. */
  loaded?: boolean;
}

export interface DisposalItem {
  /** Asset API registration id (set once the request details are loaded). */
  assetRegistrationId?: string;
  assetName: string;
  tag: string;
  category: string;
  model: string;
  serial: string;
  location: string;
  condition: string;
  value: number;
}

type StepState = 'done' | 'current' | 'pending' | 'rejected' | 'blocked';

interface WorkflowStep {
  title: string;
  owner: string;
  text: string;
  state: StepState;
  label: string;
  at?: string;
  by?: string;
}

/** Workflow steps the Asset Disposal API tracks (status + approval levels + completion). */
export type DisposalStage = 'Disposal Request' | 'Approval' | 'Execution' | 'Closure';

export const DISPOSAL_STAGES: { stage: DisposalStage; owner: string; text: string }[] = [
  { stage: 'Disposal Request', owner: 'Requester', text: 'Assets, method, reason and justification raised' },
  { stage: 'Approval', owner: 'Approval chain', text: 'Every approval level on the request decides' },
  { stage: 'Execution', owner: 'Disposal vendor', text: 'Approved; asset handed to the vendor / buyer' },
  { stage: 'Closure', owner: 'Asset Disposal', text: 'Actual disposal date, recovered value and certificate recorded' },
];

const DISPOSAL_STATUSES: DisposalStatus[] = ['Draft', 'Pending', 'Approved', 'Completed', 'Rejected', 'Cancelled'];

/** Local "YYYY-MM-DDTHH:mm", the format the requested date is kept in. */
export function nowStamp(): string {
  const d = new Date();
  const p = (n: number) => String(n).padStart(2, '0');
  return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())}T${p(d.getHours())}:${p(d.getMinutes())}`;
}

/** Preview pictures from public/asset-images; other categories show an icon. */
export const DISPOSAL_IMAGES: Record<string, string> = {
  'IT Equipment': 'asset-images/laptop-overview.svg',
  HVAC: 'asset-images/ac-overview.svg',
  Electrical: 'asset-images/ups-overview.svg',
  'Audio Visual': 'asset-images/cctvdome-overview.svg',
};

/** Table row from a list item of GET /api/asset-disposals. */
export function fromListItem(d: DisposalListItemDto): DisposalRequest {
  const a = d.firstAsset;
  const more = d.assetCount > 1 ? ` +${d.assetCount - 1}` : '';
  return {
    id: d.id,
    reference: d.requestNumber,
    title: d.requestTitle,
    assetName: a?.assetName || d.requestTitle,
    tag: (a?.assetTag || '-') + more,
    category: a?.category || d.disposalCategory || '',
    location: a?.location || '',
    locationDetail: a?.location || '',
    method: d.disposalMethod ?? '',
    status: toUiStatus(d.status),
    requested: d.requestDate || d.createdAt || '',
    requestedBy: d.requestedBy ?? '',
    reason: d.reason ?? '',
    serial: a?.serialNumber ?? '',
    model: a?.model ?? '',
    manufacturer: a?.manufacturer ?? '',
    value: d.totalEstimatedValue ?? 0,
    currency: d.currency || 'AED',
    assetCount: d.assetCount ?? 0,
    vendor: d.vendor ?? '',
    pendingWith: d.pendingWith ?? '',
    plannedDate: (d.expectedDisposalDate ?? '').slice(0, 10),
    attachments: [],
    notes: [],
  };
}

/** Fills a row with the full request from GET /api/asset-disposals/{id} (or a workflow action's response). */
export function applyDetails(r: DisposalRequest, d: DisposalRequestDto): DisposalRequest {
  const a = d.assets?.[0];
  const more = d.assetCount > 1 ? ` +${d.assetCount - 1}` : '';
  Object.assign(r, {
    reference: d.requestNumber,
    title: d.requestTitle,
    assetName: a?.assetName || d.requestTitle,
    tag: (a?.assetTag || '-') + more,
    category: a?.category || d.disposalCategory || '',
    location: a?.location || '',
    locationDetail: [a?.location, a?.department].filter(Boolean).join(' - '),
    method: d.method?.method ?? '',
    status: toUiStatus(d.status),
    requested: d.requestDate || d.createdAt || '',
    requestedBy: d.requestedBy?.name ?? '',
    reason: d.reason ?? '',
    serial: a?.serialNumber ?? '',
    model: a?.model ?? '',
    manufacturer: a?.manufacturer ?? '',
    value: d.totalEstimatedValue ?? 0,
    currency: d.currency || r.currency || 'AED',
    assetCount: d.assetCount ?? 0,
    vendor: d.method?.vendor?.name ?? '',
    plannedDate: (d.method?.expectedDisposalDate ?? '').slice(0, 10),
    pendingWith: d.currentApprover ? `${d.currentApprover.approver.name} (${d.currentApprover.approvalLevel})` : '',
    items: (d.assets ?? []).map((x) => ({
      assetRegistrationId: x.assetRegistrationId, assetName: x.assetName ?? '', tag: x.assetTag ?? '', category: x.category ?? '', model: x.model ?? '',
      serial: x.serialNumber ?? '', location: x.location ?? '', condition: x.condition ?? '', value: x.estimatedValue ?? 0,
    })),
    attachments: (d.attachments ?? []).map((f) => ({
      name: f.fileName, size: f.fileSize ?? 0, added: f.uploadedAt ?? '', url: f.fileUrl, description: f.description ?? '',
    })),
    approvers: d.approvers ?? [],
    submittedAt: d.submittedAt,
    submittedBy: d.submittedBy,
    completedAt: d.completion?.completedAt ?? null,
    actualDate: (d.completion?.actualDisposalDate ?? '').slice(0, 10),
    recoveredValue: d.completion?.recoveredValue ?? null,
    certificateNumber: d.completion?.certificateNumber ?? '',
    certificateName: d.completion?.certificate?.fileName ?? '',
    loaded: true,
  });
  // Notes: what was written on the request and by the approvers
  const notes: DisposalNote[] = [];
  if (d.justification) notes.push({ text: d.justification, by: d.requestedBy?.name || d.createdBy || '', at: d.createdAt ?? '' });
  if (d.method?.instructions) notes.push({ text: `Instructions: ${d.method.instructions}`, by: d.createdBy ?? '', at: d.createdAt ?? '' });
  if (d.remarks) notes.push({ text: d.remarks, by: d.updatedBy || d.createdBy || '', at: d.updatedAt ?? d.createdAt ?? '' });
  for (const ap of d.approvers ?? []) {
    if (ap.comments) notes.push({ text: `${ap.status} (${ap.approvalLevel}): ${ap.comments}`, by: ap.actedBy || ap.approver.name, at: ap.actedAt ?? '' });
  }
  if (d.cancelledReason) notes.push({ text: `Cancelled: ${d.cancelledReason}`, by: d.updatedBy ?? '', at: d.updatedAt ?? '' });
  // Notes saved with POST .../notes; a "Rejected: …" note repeats the rejecting approver's comment shown above, so it is skipped
  const rejections = new Set((d.approvers ?? []).filter((ap) => ap.comments).map((ap) => `Rejected: ${ap.comments}`.trim()));
  for (const n of d.notes ?? []) if (n?.text && !rejections.has(n.text.trim())) notes.push({ text: n.text, by: n.by ?? '', at: n.at ?? '' });
  if (d.completion?.remarks) notes.push({ text: `Completed: ${d.completion.remarks}`, by: d.completion.completedBy ?? '', at: d.completion.completedAt ?? '' });
  r.notes = notes.sort((x, y) => (y.at || '').localeCompare(x.at || ''));
  return r;
}

type Tab = 'details' | 'items' | 'workflow' | 'checks' | 'files' | 'notes';

/** KPI buckets: In Progress + Completed + Rejected / Cancelled = Total. */
type Bucket = '' | 'open' | 'completed' | 'closed';

/** Disposal sub-views (route data `view` or ?view=): each one narrows the list to its statuses while the Status filter is "All". */
interface DisposalView {
  key: string;
  title: string;
  statuses: DisposalStatus[];
}

const DISPOSAL_VIEWS: Record<string, DisposalView> = {
  requests: { key: 'requests', title: 'Disposal Requests', statuses: [] },
  approvals: { key: 'approvals', title: 'Disposal Approvals', statuses: ['Pending'] },
  execution: { key: 'execution', title: 'Disposal Execution', statuses: ['Approved'] },
  history: { key: 'history', title: 'Disposal History', statuses: ['Completed', 'Rejected', 'Cancelled'] },
};

/** Pre-disposal check of one asset (Asset API: compliance holds and the asset's registration status). */
interface PreCheck {
  label: string;
  owner: string;
  state: 'pass' | 'blocked' | 'pending';
  detail: string;
}

/** Record execution & close (POST /api/asset-disposals/{id}/complete). */
interface CompleteForm {
  row: DisposalRequest;
  actualDisposalDate: string;
  recoveredValue: number | null;
  certificateNumber: string;
  remarks: string;
}

@Component({
  selector: 'app-asset-disposal',
  imports: [CommonModule, FormsModule, RouterModule, LucideAngularModule, ExportMenu],
  templateUrl: './asset-disposal.html',
  styleUrls: [
    '../../asset-assignment/asset-assignment.css',
    '../../asset-assignment/asset-assignment-table.css',
    './asset-disposal.css',
    '../disposal-ext.css',
  ],
})
export class AssetDisposal implements OnInit, OnDestroy {
  /** Stable identity for *ngFor. */
  readonly byIdx = (i: number) => i;
  readonly icons = {
    ArrowRight, Ban, Building2, CalendarDays, Check, ChevronDown, ChevronLeft, ChevronRight, CircleCheck, CircleX, Clock, Download, EllipsisVertical,
    FileText, Folder, Funnel, ListChecks, Lock, MapPin, Package, Paperclip, Pencil, Plus, Recycle, Save, Search, ShieldCheck, SlidersHorizontal, Trash2,
    Upload, X,
  };
  readonly stages = DISPOSAL_STAGES;
  /** Disposal methods, from GET /api/asset-disposals/options */
  methods: DisposalMethod[] = [];
  readonly statuses = DISPOSAL_STATUSES;
  readonly pageSizes = [10, 25, 50];
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly api = inject(AssetDisposalService);
  private readonly lifecycleApi = inject(AssetLifecycleService);
  /** Date range chosen in the header: requests raised in it. */
  private readonly dateScope = inject(DateScopeService);

  /** Tabs on the page (sub-page URLs and ?view= open the matching tab). */
  readonly views: DisposalView[] = Object.values(DISPOSAL_VIEWS);
  view: DisposalView =
    DISPOSAL_VIEWS[this.route.snapshot.queryParamMap.get('view') ?? this.route.snapshot.data['view']] ?? DISPOSAL_VIEWS['requests'];

  /** Requests from GET /api/asset-disposals. */
  requests: DisposalRequest[] = [];
  loading = false;
  loadError = '';
  /** An action is in flight; buttons stay usable but repeated clicks are ignored. */
  busy = false;

  // Filters
  search = '';
  statusFilter: DisposalStatus | '' = '';
  bucket: Bucket = '';
  stageFilter: DisposalStage | '' = '';
  methodFilter: DisposalMethod | '' = '';
  fromDate = '';
  toDate = '';
  moreFilters = false;
  categoryFilter = '';
  locationFilter = '';
  pageSize = 10;
  page = 0;

  checked = new Set<string>();
  /** Request shown in the side panel and the tabs under the table. */
  selected: DisposalRequest | null = null;
  tab: Tab = 'details';
  noteText = '';

  menuOpen = '';
  /** Row actions menu, fixed to the viewport so the scrolling table doesn't clip it. */
  rowMenu: { row: DisposalRequest; top: number; right: number } | null = null;

  deleteTarget: DisposalRequest | null = null;
  rejectTarget: DisposalRequest | null = null;
  rejectReason = '';
  completeForm: CompleteForm | null = null;
  formError = '';

  /** Active compliance holds per asset registration id (GET /api/compliance-holds?assetId=), read when the Checks tab opens. */
  private holds = new Map<string, ComplianceHoldDto[] | null>();

  constructor() {
    // New header date range: back to the first page, the side panel moves off a request outside it
    effect(() => {
      this.dateScope.value();
      untracked(() => {
        this.page = 0;
        if (this.selected && !this.scopedRequests.includes(this.selected)) this.selected = this.scopedRequests[0] ?? null;
      });
    });
  }

  ngOnInit(): void {
    this.api.options().subscribe({
      next: (o) => {
        this.methods = (o?.methods ?? []).map((m) => m.method);
      },
      error: (err) => this.showToast(apiErrorMessage(err, 'Disposal options could not be loaded.')),
    });
    this.load();
  }

  ngOnDestroy(): void {
    this.closeMenus();
  }

  /** Loads the request list (up to the API maximum); filters and paging work on it locally. */
  load(): void {
    this.loading = true;
    this.loadError = '';
    this.api.list({ pageSize: 200 }).subscribe({
      next: (res) => {
        const selectedId = this.selected?.id;
        this.requests = (res?.items ?? []).map(fromListItem);
        this.loading = false;
        const again = this.requests.find((r) => r.id === selectedId) ?? this.filtered[0] ?? null;
        if (again) this.select(again);
        else this.selected = null;
        if (this.page >= this.pageCount) this.page = this.pageCount - 1;
      },
      error: (err) => {
        this.loading = false;
        this.loadError = apiErrorMessage(err, 'Could not load disposal requests.');
        this.showToast(this.loadError);
      },
    });
  }

  // ===== Views =====

  setView(v: DisposalView): void {
    if (v.key === this.view.key) return;
    this.view = v;
    this.statusFilter = '';
    this.onFilter();
    this.router.navigate(['/assets/disposal'], { queryParams: v.key === 'requests' ? {} : { view: v.key }, replaceUrl: true });
  }

  /** Requests shown in a tab (header date range applied, other filters not). */
  viewCount(v: DisposalView): number {
    return v.statuses.length ? this.scopedRequests.filter((r) => v.statuses.includes(r.status)).length : this.scopedRequests.length;
  }

  /** "All" option of the Status filter: the view's own statuses. */
  get allStatusLabel(): string {
    return this.view.statuses.length ? `All (${this.view.statuses.join(', ')})` : 'All Status';
  }

  /** Requests in the header date range. */
  get scopedRequests(): DisposalRequest[] {
    return this.requests.filter((r) => this.dateScope.matches(r.requested));
  }

  // ===== Summary =====

  countOf(status: DisposalStatus): number {
    return this.scopedRequests.filter((r) => r.status === status).length;
  }

  bucketOf(r: DisposalRequest): Exclude<Bucket, ''> {
    return r.status === 'Completed' ? 'completed' : r.status === 'Rejected' || r.status === 'Cancelled' ? 'closed' : 'open';
  }

  bucketCount(b: Exclude<Bucket, ''>): number {
    return this.scopedRequests.filter((r) => this.bucketOf(r) === b).length;
  }

  setBucket(b: Bucket): void {
    this.bucket = this.bucket === b ? '' : b;
    this.stageFilter = '';
    this.statusFilter = '';
    this.onFilter();
  }

  /** Workflow step of a request, from its API status (Rejected stops at Approval; Cancelled where it was cancelled). */
  stageOf(r: DisposalRequest): DisposalStage {
    switch (r.status) {
      case 'Draft': return 'Disposal Request';
      case 'Pending':
      case 'Rejected': return 'Approval';
      case 'Approved': return 'Execution';
      case 'Completed': return 'Closure';
      case 'Cancelled': return r.submittedAt ? 'Approval' : 'Disposal Request';
    }
  }

  stageNo(r: DisposalRequest): number {
    return DISPOSAL_STAGES.findIndex((s) => s.stage === this.stageOf(r)) + 1;
  }

  /** Requests per workflow step (each counted once) plus those closed without disposal; the cells add up to the total. */
  get stageCounts(): { stage: DisposalStage | 'Rejected / Cancelled'; n: number; owner: string }[] {
    const list = this.scopedRequests;
    return [
      ...DISPOSAL_STAGES.map((s) => ({ stage: s.stage, owner: s.owner, n: list.filter((r) => this.bucketOf(r) !== 'closed' && this.stageOf(r) === s.stage).length })),
      { stage: 'Rejected / Cancelled' as const, owner: 'Closed without disposal', n: list.filter((r) => this.bucketOf(r) === 'closed').length },
    ];
  }

  setStage(stage: DisposalStage | 'Rejected / Cancelled'): void {
    if (stage === 'Rejected / Cancelled') return this.setBucket('closed');
    this.bucket = '';
    this.stageFilter = this.stageFilter === stage ? '' : stage;
    this.onFilter();
  }

  /** Category and location filters list what the loaded requests contain. */
  get categories(): string[] {
    return [...new Set(this.requests.map((r) => r.category).filter(Boolean))].sort();
  }

  get locations(): string[] {
    return [...new Set(this.requests.map((r) => r.location).filter(Boolean))].sort();
  }

  // ===== Filters & paging =====

  get filtered(): DisposalRequest[] {
    return this.applyFilters(this.scopedRequests);
  }

  private applyFilters(list: DisposalRequest[]): DisposalRequest[] {
    const q = this.search.trim().toLowerCase();
    return list.filter(
      (r) =>
        (!this.bucket || this.bucketOf(r) === this.bucket) &&
        (!this.stageFilter || (this.stageOf(r) === this.stageFilter && this.bucketOf(r) !== 'closed')) &&
        (this.statusFilter ? r.status === this.statusFilter : !this.view.statuses.length || this.view.statuses.includes(r.status)) &&
        (!this.methodFilter || r.method === this.methodFilter) &&
        (!this.categoryFilter || r.category === this.categoryFilter) &&
        (!this.locationFilter || r.location === this.locationFilter) &&
        (!this.fromDate || r.requested.slice(0, 10) >= this.fromDate) &&
        (!this.toDate || r.requested.slice(0, 10) <= this.toDate) &&
        (!q || `${r.reference} ${r.title} ${r.assetName} ${r.tag}`.toLowerCase().includes(q)),
    );
  }

  get pageRows(): DisposalRequest[] {
    return this.filtered.slice(this.page * this.pageSize, (this.page + 1) * this.pageSize);
  }

  get pageCount(): number {
    return Math.max(1, Math.ceil(this.filtered.length / this.pageSize));
  }

  get pages(): number[] {
    return Array.from({ length: this.pageCount }, (_, i) => i);
  }

  get showingLabel(): string {
    if (this.loading) return 'Loading...';
    const n = this.filtered.length;
    if (!n) return 'No records';
    return `Showing ${this.page * this.pageSize + 1} to ${Math.min(n, (this.page + 1) * this.pageSize)} of ${n} records`;
  }

  rowNo(i: number): number {
    return this.page * this.pageSize + i + 1;
  }

  onFilter(): void {
    this.page = 0;
  }

  resetFilters(): void {
    this.search = this.statusFilter = this.methodFilter = this.categoryFilter = this.locationFilter = '';
    this.fromDate = this.toDate = '';
    this.bucket = this.stageFilter = '';
    this.onFilter();
  }

  // ===== Selection =====

  get allPageChecked(): boolean {
    return this.pageRows.length > 0 && this.pageRows.every((r) => this.checked.has(r.id));
  }

  togglePage(on: boolean): void {
    for (const r of this.pageRows) {
      if (on) this.checked.add(r.id);
      else this.checked.delete(r.id);
    }
  }

  toggleCheck(id: string): void {
    if (this.checked.has(id)) this.checked.delete(id);
    else this.checked.add(id);
  }

  select(r: DisposalRequest): void {
    this.closeMenus();
    this.selected = r;
    this.noteText = '';
    if (!r.loaded) this.loadDetails(r);
    else if (this.tab === 'checks') this.loadHolds(r);
  }

  setTab(t: Tab): void {
    this.tab = t;
    if (t === 'checks' && this.selected) this.loadHolds(this.selected);
  }

  /** Items, workflow, files and notes come from GET /api/asset-disposals/{id}. */
  private loadDetails(r: DisposalRequest): void {
    this.api.get(r.id).subscribe({
      next: (d) => {
        applyDetails(r, d);
        if (this.tab === 'checks' && this.selected === r) this.loadHolds(r);
      },
      error: (err) => this.showToast(apiErrorMessage(err, `Could not load ${r.reference}.`)),
    });
  }

  // ===== Pre-disposal checks (compliance holds of the request's assets) =====

  private loadHolds(r: DisposalRequest): void {
    const ids = (r.items ?? []).map((i) => i.assetRegistrationId ?? '').filter((id) => id && !this.holds.has(id));
    if (!ids.length) return;
    for (const id of ids) this.holds.set(id, null);
    forkJoin(ids.map((id) => this.lifecycleApi.holds(id).pipe(map((h) => h.filter((x) => x.active)), catchError(() => of([] as ComplianceHoldDto[]))))).subscribe((lists) =>
      ids.forEach((id, i) => this.holds.set(id, lists[i])),
    );
  }

  /** One check per asset: active compliance holds (Asset Lifecycle) block the disposal. */
  requestChecks(r: DisposalRequest): PreCheck[] {
    if (!r.loaded) return [];
    return (r.items ?? []).map((it) => {
      const h = it.assetRegistrationId ? this.holds.get(it.assetRegistrationId) : [];
      const label = `${it.tag || it.assetName} · Compliance holds`;
      if (h === undefined || h === null) return { label, owner: 'Asset Lifecycle', state: 'pending' as const, detail: 'Checking…' };
      if (h.length) return { label, owner: 'Asset Lifecycle', state: 'blocked' as const, detail: h.map((x) => `${x.holdNumber} (${x.holdType}): ${x.reason}`).join('; ') };
      return { label, owner: 'Asset Lifecycle', state: 'pass' as const, detail: 'No active compliance hold' };
    });
  }

  isBlocked(r: DisposalRequest): boolean {
    return r.status !== 'Completed' && this.requestChecks(r).some((c) => c.state === 'blocked');
  }

  // ===== Display helpers =====

  statusClass(status: DisposalStatus): string {
    return 'status--' + status.toLowerCase();
  }

  imageOf(r: DisposalRequest): string | null {
    return DISPOSAL_IMAGES[r.category] ?? null;
  }

  /** Approver of the request: the current level while pending, else the last level that acted. */
  approverOf(r: DisposalRequest): string {
    if (r.pendingWith) return r.pendingWith;
    const acted = [...(r.approvers ?? [])].filter((a) => a.actedAt).sort((a, b) => b.level - a.level)[0];
    return acted ? `${acted.actedBy || acted.approver.name} (${acted.approvalLevel})` : '';
  }

  /** Compact stepper: the 4 API-tracked steps. */
  miniSteps(r: DisposalRequest): { title: string; state: StepState }[] {
    const at = this.stageNo(r) - 1;
    return DISPOSAL_STAGES.map((s, i) => {
      if (r.status === 'Completed' || i < at) return { title: s.stage, state: 'done' as const };
      if (i === at && (r.status === 'Rejected' || r.status === 'Cancelled')) return { title: s.stage, state: 'rejected' as const };
      if (i === at) return { title: s.stage, state: this.isBlocked(r) ? ('blocked' as const) : ('current' as const) };
      return { title: s.stage, state: 'pending' as const };
    });
  }

  /** Approval steps: the request's approval levels once loaded, otherwise worked out from its status. */
  workflow(r: DisposalRequest): WorkflowStep[] {
    if (r.approvers?.length) return this.approverFlow(r, r.approvers);
    const [req, appr, exec, close] = DISPOSAL_STAGES;
    const titles = [
      { title: 'Request Submitted', owner: req.owner, text: req.text },
      { title: 'Approval', owner: appr.owner, text: appr.text },
      { title: 'Disposal Execution', owner: exec.owner, text: exec.text },
      { title: 'Completed', owner: close.owner, text: close.text },
    ];
    const done: Record<DisposalStatus, number> = { Draft: 0, Pending: 1, Approved: 2, Completed: 4, Rejected: 1, Cancelled: r.submittedAt ? 1 : 0 };
    const n = done[r.status];
    return titles.map((t, i): WorkflowStep => {
      if (i === 0 && n > 0) return { ...t, state: 'done', label: 'Submitted', at: r.submittedAt || r.requested, by: r.submittedBy || r.requestedBy };
      if (i < n) return { ...t, state: 'done', label: 'Done' };
      if (i === n && r.status === 'Rejected') return { ...t, state: 'rejected', label: 'Rejected' };
      if (i === n && r.status === 'Cancelled') return { ...t, state: 'rejected', label: 'Cancelled' };
      if (i === n && r.status !== 'Draft') return { ...t, state: 'current', label: 'In progress' };
      return { ...t, state: i === 0 ? 'current' : 'pending', label: i === 0 ? 'Draft' : 'Pending' };
    });
  }

  private approverFlow(r: DisposalRequest, approvers: DisposalApproverDto[]): WorkflowStep[] {
    const [req, , exec, close] = DISPOSAL_STAGES;
    const submitted = r.status !== 'Draft' && !(r.status === 'Cancelled' && !r.submittedAt);
    const steps: WorkflowStep[] = [
      submitted
        ? { title: 'Request Submitted', owner: req.owner, text: req.text, state: 'done', label: 'Submitted', at: r.submittedAt || r.requested, by: r.submittedBy || r.requestedBy }
        : { title: 'Request Submitted', owner: req.owner, text: req.text, state: 'current', label: 'Draft' },
    ];
    const sorted = [...approvers].sort((a, b) => a.level - b.level);
    const current = r.status === 'Pending' ? sorted.find((a) => a.status === 'Pending') : undefined;
    for (const ap of sorted) {
      const base = { title: `${ap.approvalLevel} (${ap.approver.name})`, owner: ap.approver.roleDepartment || 'Approver', text: `${ap.approvalType} approval` };
      if (ap.status === 'Approved' || ap.status === 'Skipped') {
        steps.push({ ...base, state: 'done', label: ap.status, at: ap.actedAt ?? undefined, by: ap.actedAt ? ap.actedBy || ap.approver.name : undefined });
      } else if (ap.status === 'Rejected') {
        steps.push({ ...base, state: 'rejected', label: 'Rejected', at: ap.actedAt ?? undefined, by: ap.actedAt ? ap.actedBy || ap.approver.name : undefined });
      } else {
        steps.push({ ...base, state: ap === current ? 'current' : 'pending', label: 'Pending' });
      }
    }
    const last = { title: 'Execution & Closure', owner: `${exec.owner} / ${close.owner}`, text: close.text };
    if (r.status === 'Completed') steps.push({ ...last, state: 'done', label: 'Completed', at: r.completedAt ?? undefined });
    else if (r.status === 'Cancelled') steps.push({ ...last, state: 'rejected', label: 'Cancelled' });
    else steps.push({ ...last, state: r.status === 'Approved' ? 'current' : 'pending', label: 'Pending' });
    return steps;
  }

  /** Certificates & evidence: the completion certificate and the request's attachments. */
  evidenceCount(r: DisposalRequest): number {
    return r.attachments.length + (r.certificateName ? 1 : 0);
  }

  fileSize(bytes: number): string {
    if (bytes >= 1024 * 1024) return `${(bytes / 1024 / 1024).toFixed(1)} MB`;
    return `${Math.max(1, Math.round(bytes / 1024))} KB`;
  }

  // ===== New / edit =====

  openNew(): void {
    this.closeMenus();
    this.router.navigate(['/assets/disposal/new-disposal']);
  }

  /** Assets in the request: the loaded item list, otherwise the request's first asset. */
  itemsOf(r: DisposalRequest): DisposalItem[] {
    return r.items ?? [{ assetRegistrationId: '', assetName: r.assetName, tag: r.tag, category: r.category, model: r.model, serial: r.serial, location: r.location, condition: '', value: r.value }];
  }

  /** Drafts and rejected requests can be changed (the API refuses anything else). */
  canEdit(r: DisposalRequest): boolean {
    return r.status === 'Draft' || r.status === 'Rejected';
  }

  /** Opens the request in the New Disposal Request wizard. */
  openEdit(r: DisposalRequest): void {
    this.closeMenus();
    if (!this.canEdit(r)) return this.showToast(`${r.reference} is ${r.status.toLowerCase()} and can't be edited.`);
    this.router.navigate(['/assets/disposal/new-disposal'], { queryParams: { id: r.id } });
  }

  // ===== Status changes =====

  /** Runs a workflow action and refreshes the row from the response. */
  private act(r: DisposalRequest, call: Observable<DisposalRequestDto>, done: string, after?: () => void): void {
    if (this.busy) return;
    this.busy = true;
    call.subscribe({
      next: (d) => {
        this.busy = false;
        applyDetails(r, d);
        after?.();
        this.showToast(done);
      },
      error: (err) => {
        this.busy = false;
        this.formError = apiErrorMessage(err);
        this.showToast(this.formError);
      },
    });
  }

  submitForApproval(r: DisposalRequest): void {
    this.closeMenus();
    if (r.status === 'Pending') return this.showToast(`${r.reference} is already waiting for approval.`);
    if (!this.canEdit(r)) return this.showToast(`${r.reference} is ${r.status.toLowerCase()} and can't be submitted.`);
    this.act(r, this.api.submit(r.id), `${r.reference} submitted for approval.`);
  }

  /** Approves the current approval level; the request is Approved once every mandatory level has. */
  approve(r: DisposalRequest): void {
    this.closeMenus();
    this.act(r, this.api.approve(r.id), `${r.reference} approved.`);
  }

  /** Record execution & close: actual disposal date, recovered value, certificate number and remarks. */
  openComplete(r: DisposalRequest): void {
    this.closeMenus();
    if (r.status !== 'Approved') return this.showToast(`${r.reference} must be approved before it can be closed.`);
    this.formError = '';
    this.completeForm = { row: r, actualDisposalDate: nowStamp().slice(0, 10), recoveredValue: null, certificateNumber: '', remarks: '' };
  }

  confirmComplete(): void {
    const f = this.completeForm;
    if (!f) return;
    if (!f.actualDisposalDate) return void (this.formError = 'Enter the actual disposal date.');
    if (f.recoveredValue != null && f.recoveredValue < 0) return void (this.formError = 'The recovered value cannot be negative.');
    this.formError = '';
    this.act(
      f.row,
      this.api.complete(f.row.id, {
        actualDisposalDate: f.actualDisposalDate,
        recoveredValue: f.recoveredValue ?? null,
        certificateNumber: f.certificateNumber.trim() || null,
        remarks: f.remarks.trim() || null,
      }),
      `${f.row.reference} marked as disposed.`,
      () => (this.completeForm = null),
    );
  }

  openReject(r: DisposalRequest): void {
    this.closeMenus();
    this.rejectReason = '';
    this.formError = '';
    this.rejectTarget = r;
  }

  confirmReject(): void {
    const r = this.rejectTarget;
    if (!r) return;
    const reason = this.rejectReason.trim();
    if (!reason) return void (this.formError = 'Give a reason for rejecting.');
    this.formError = '';
    this.act(r, this.api.reject(r.id, reason), `${r.reference} rejected.`, () => (this.rejectTarget = null));
  }

  cancelRequest(r: DisposalRequest): void {
    this.closeMenus();
    if (!this.canCancel(r)) return this.showToast(`${r.reference} is ${r.status.toLowerCase()} and can't be cancelled.`);
    this.act(r, this.api.cancel(r.id), `${r.reference} cancelled.`);
  }

  canCancel(r: DisposalRequest): boolean {
    return r.status !== 'Completed' && r.status !== 'Cancelled';
  }

  // ===== Delete (drafts only: submitted requests and disposed assets stay in history) =====

  canDelete(r: DisposalRequest): boolean {
    return r.status === 'Draft';
  }

  openDelete(r: DisposalRequest): void {
    this.closeMenus();
    if (!this.canDelete(r)) return this.showToast(`${r.reference} is ${r.status.toLowerCase()}: submitted requests are kept in history and can't be deleted.`);
    this.deleteTarget = r;
  }

  /** Only drafts can be deleted; the API explains when a request must be cancelled instead. */
  confirmDelete(): void {
    const r = this.deleteTarget;
    if (!r || this.busy) return;
    this.busy = true;
    this.api.delete(r.id).subscribe({
      next: () => {
        this.busy = false;
        const i = this.requests.indexOf(r);
        if (i >= 0) this.requests.splice(i, 1);
        this.checked.delete(r.id);
        if (this.selected === r) this.selected = null;
        if (!this.selected && this.filtered[0]) this.select(this.filtered[0]);
        this.deleteTarget = null;
        if (this.page >= this.pageCount) this.page = this.pageCount - 1;
        this.showToast(`${r.reference} deleted.`);
      },
      error: (err) => {
        this.busy = false;
        this.deleteTarget = null;
        this.showToast(apiErrorMessage(err, `Could not delete ${r.reference}.`));
      },
    });
  }

  // ===== Attachments & notes =====
  // No Asset API for adding files after submission: those stay in this session only. Notes are saved (POST .../notes).

  addFiles(input: HTMLInputElement): void {
    const r = this.selected;
    if (!r || !input.files) return;
    for (const file of Array.from(input.files)) r.attachments.push({ name: file.name, size: file.size, added: nowStamp() });
    input.value = '';
  }

  removeAttachment(a: DisposalAttachment): void {
    this.selected?.attachments.splice(this.selected.attachments.indexOf(a), 1);
  }

  addNote(): void {
    const r = this.selected;
    const text = this.noteText.trim();
    if (!r || !text || this.busy) return;
    this.act(r, this.api.addNote(r.id, text), 'Note added.', () => (this.noteText = ''));
  }

  // ===== Export =====

  private readonly exporter = inject(ExportService);

  /** Ticked rows, else every request matching the current filters (all pages when the list outgrew the first page). */
  exportRequest = (): ExportRequest<DisposalRequest> => ({
    title: this.view.title,
    fileBase: 'asset-disposals',
    columns: [
      { label: 'Disposal ID', key: 'reference' }, { label: 'Request Title', key: 'title' }, { label: 'Asset Name', key: 'assetName' },
      { label: 'Asset Tag', key: 'tag' }, { label: 'Assets', key: 'assetCount' }, { label: 'Category', key: 'category' },
      { label: 'Location', value: (r) => r.locationDetail || r.location }, { label: 'Disposal Method', key: 'method' }, { label: 'Vendor', key: 'vendor' },
      { label: 'Status', key: 'status' }, { label: 'Workflow Step', value: (r) => `${this.stageNo(r)}. ${this.stageOf(r)}` },
      { label: 'Requested Date', value: (r) => r.requested.slice(0, 10) }, { label: 'Requested By', key: 'requestedBy' },
      { label: 'Reason', key: 'reason' }, { label: 'Serial Number', key: 'serial' }, { label: 'Est. Value', key: 'value', align: 'right' },
      { label: 'Planned Disposal Date', key: 'plannedDate' }, { label: 'Pending With', key: 'pendingWith' },
    ],
    filters: {
      View: this.view.title, Search: this.search.trim(), Status: this.statusFilter, Step: this.stageFilter, Method: this.methodFilter, Category: this.categoryFilter,
      Location: this.locationFilter, From: this.fromDate, To: this.toDate, Selected: this.checked.size ? `${this.checked.size} rows` : '',
    },
    rows: () => {
      if (this.checked.size) return this.filtered.filter((r) => this.checked.has(r.id));
      if (this.requests.length < 200) return this.filtered;
      return this.exporter
        .allPages<DisposalListItemDto>((page, size) => this.api.list({ page, pageSize: size }).pipe(map((res) => ({ items: res.items, total: res.totalCount }))))
        .pipe(map((items) => this.applyFilters(items.map(fromListItem).filter((r) => this.dateScope.matches(r.requested)))));
    },
  });

  // ===== Menus =====

  toggleMenu(name: string, event: Event): void {
    event.stopPropagation();
    this.rowMenu = null;
    this.menuOpen = this.menuOpen === name ? '' : name;
  }

  openRowMenu(row: DisposalRequest, event: MouseEvent): void {
    event.stopPropagation();
    this.menuOpen = '';
    if (this.rowMenu?.row === row) return void (this.rowMenu = null);
    const r = (event.currentTarget as HTMLElement).getBoundingClientRect();
    // Opens below the button, or above it near the bottom of the window
    const top = r.bottom + 320 > window.innerHeight ? r.top - 316 : r.bottom + 6;
    this.rowMenu = { row, top, right: window.innerWidth - r.right };
  }

  @HostListener('document:click')
  @HostListener('window:scroll')
  @HostListener('window:resize')
  @HostListener('document:wheel')
  closeMenus(): void {
    this.menuOpen = '';
    this.rowMenu = null;
  }

  @HostListener('document:keydown.escape')
  onEscape(): void {
    this.closeMenus();
    this.deleteTarget = this.rejectTarget = null;
    this.completeForm = null;
  }

  private showToast(message: string): void {
    // shared toast: durations, hover-pause and close button live in shared-ui (toast.ts)
    pushToast(message);
  }
}
