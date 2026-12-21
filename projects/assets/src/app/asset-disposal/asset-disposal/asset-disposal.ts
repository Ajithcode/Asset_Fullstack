import { Component, HostListener, OnDestroy, effect, inject, untracked } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterModule } from '@angular/router';
import * as XLSX from 'xlsx';
import {
  LucideAngularModule,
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
  MapPin,
  Package,
  Paperclip,
  Pencil,
  Plus,
  Recycle,
  Save,
  Search,
  SlidersHorizontal,
  Trash2,
  Upload,
  X,
  Ban,
  ListChecks,
  ShieldCheck,
  ArrowRight,
  Lock,
} from 'lucide-angular';
import { DateScopeService, SAMPLE_ASSETS, SAMPLE_DISPOSALS, SAMPLE_PEOPLE, SAMPLE_SITES, SiteScopeService, mockOnly, sampleAssetByTag, sampleDateTime } from 'shared-ui';

/**
 * DEMO MODE: asset disposal sample data (from the shared sample dataset) until the Asset Disposal API returns requests, workflow steps, attachments and notes.
 *
 * Every request runs through the 8-step disposal workflow (review 4.17): Disposal Request → Technical Assessment →
 * Financial Valuation → Dependency Check → Approval → Execution → Evidence Verification → Closure. Disposed assets stay in
 * history (Asset Lifecycle stage Disposed); they are never permanently deleted.
 */

export type DisposalStatus = 'Draft' | 'Pending' | 'Approved' | 'Completed' | 'Rejected' | 'Cancelled';
export type DisposalMethod = 'Sale' | 'Auction' | 'Recycle' | 'Scrap' | 'Donation' | 'Return to Vendor';

/** The 8 workflow steps, in order. */
export type DisposalStage =
  | 'Disposal Request'
  | 'Technical Assessment'
  | 'Financial Valuation'
  | 'Dependency Check'
  | 'Approval'
  | 'Execution'
  | 'Evidence Verification'
  | 'Closure';

export const DISPOSAL_STAGES: { stage: DisposalStage; owner: string; text: string }[] = [
  { stage: 'Disposal Request', owner: 'Requester', text: 'Asset, method, reason and justification raised' },
  { stage: 'Technical Assessment', owner: 'Maintenance / Engineering', text: 'Condition, repairability and reuse of parts assessed' },
  { stage: 'Financial Valuation', owner: 'Finance', text: 'Book value (ERP), expected disposal value and cost' },
  { stage: 'Dependency Check', owner: 'System', text: 'All 7 pre-disposal checks must pass' },
  { stage: 'Approval', owner: 'Approval chain', text: 'Line manager, department head, finance and final approval' },
  { stage: 'Execution', owner: 'Disposal vendor', text: 'Asset handed to the vendor / buyer; disposal date recorded' },
  { stage: 'Evidence Verification', owner: 'Audit & Compliance', text: 'Certificates and evidence checked' },
  { stage: 'Closure', owner: 'System', text: 'Lifecycle → Disposed, write-off posted, tags released, evidence archived' },
];

export function stageIndex(stage: DisposalStage): number {
  return DISPOSAL_STAGES.findIndex((s) => s.stage === stage);
}

export type PreCheckKey = 'wo' | 'custody' | 'deps' | 'components' | 'compliance' | 'financial' | 'tags';

/** One pre-disposal check: owner module and pass / blocked state ('pending' until the Dependency Check step). */
export interface PreCheck {
  key: PreCheckKey;
  label: string;
  owner: string;
  state: 'pass' | 'blocked' | 'pending';
  detail: string;
}

export const PRE_CHECKS: { key: PreCheckKey; label: string; owner: string }[] = [
  { key: 'wo', label: 'Open Work Orders', owner: 'Maintenance' },
  { key: 'custody', label: 'Active Assignments & Custody', owner: 'Movement & Custody' },
  { key: 'deps', label: 'Critical Dependencies', owner: 'Relationships' },
  { key: 'components', label: 'Installed Components', owner: 'Asset Components' },
  { key: 'compliance', label: 'Compliance Requirements', owner: 'Audit & Compliance' },
  { key: 'financial', label: 'Financial Records', owner: 'Financial / ERP' },
  { key: 'tags', label: 'Tracker & Tag Allocation', owner: 'Tracking & IoT' },
];

const PASS_TEXT: Record<PreCheckKey, string> = {
  wo: 'No open work orders',
  custody: 'Returned to store; no assignment or temporary custody',
  deps: 'No critical dependencies',
  components: 'No installed components (or detached)',
  compliance: 'Data wipe / environmental requirements met',
  financial: 'Book value confirmed in ERP',
  tags: 'No tracker or tag allocated (or released)',
};

export interface DisposalAttachment {
  name: string;
  size: number;
  added: string;
}

export interface DisposalNote {
  text: string;
  by: string;
  /** ISO date-time */
  at: string;
}

export interface DisposalRequest {
  id: number;
  /** "DISP-YYYY-NNN" */
  reference: string;
  assetName: string;
  tag: string;
  category: string;
  /** Short site name shown in the table. */
  location: string;
  /** Site and area shown in the details panel. */
  locationDetail: string;
  method: DisposalMethod;
  status: DisposalStatus;
  /** Current step of the 8-step workflow (where it stopped for Rejected / Cancelled). */
  stage: DisposalStage;
  /** ISO date-time */
  requested: string;
  requestedBy: string;
  reason: string;
  serial: string;
  model: string;
  manufacturer: string;
  /** Disposal value: expected / realised recovery value in INR. */
  value: number;
  /** Disposal cost (vendor, transport, data wipe) in INR. */
  cost: number;
  /** Current book value from Financial / ERP in INR. */
  bookValue: number;
  /** Final / current approver. */
  approver: string;
  vendor: string;
  /** Planned (before execution) or actual disposal date, yyyy-mm-dd; '' when not set. */
  disposalDate: string;
  /** Pre-disposal checks found blocked at the Dependency Check (key → what blocks it). */
  blocked?: Partial<Record<PreCheckKey, string>>;
  /** Certificates & evidence (and other attachments). */
  attachments: DisposalAttachment[];
  notes: DisposalNote[];
  /** Every asset in a multi-asset request (New Disposal Request page); single-asset requests leave it unset. */
  items?: DisposalItem[];
}

export interface DisposalItem {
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

interface DisposalForm {
  /** Request being edited; null for a new request. */
  id: number | null;
  assetName: string;
  tag: string;
  category: string;
  location: string;
  locationDetail: string;
  serial: string;
  model: string;
  manufacturer: string;
  method: DisposalMethod;
  reason: string;
  value: number;
  cost: number;
  vendor: string;
}

export const DISPOSAL_METHODS: DisposalMethod[] = ['Sale', 'Auction', 'Recycle', 'Scrap', 'Donation', 'Return to Vendor'];
const DISPOSAL_STATUSES: DisposalStatus[] = ['Draft', 'Pending', 'Approved', 'Completed', 'Rejected', 'Cancelled'];
export const CATEGORIES: string[] = mockOnly(() => [...new Set(SAMPLE_ASSETS.map((a) => a.category))], [] as string[]);
const LOCATIONS: string[] = mockOnly(() => SAMPLE_SITES.map((x) => x.name), [] as string[]);
export const REASONS = ['End of Life', 'Damaged Beyond Repair', 'Obsolete', 'Replaced by Upgrade', 'Lost / Stolen', 'Surplus'];
const CURRENT_USER = 'Demo Admin';
const APPROVER = SAMPLE_PEOPLE[1].name;

/** Default disposal vendor / buyer per method. */
export const METHOD_VENDOR: Record<DisposalMethod, string> = {
  Sale: 'City Auction House',
  Auction: 'City Auction House',
  Recycle: 'GreenCycle Recyclers',
  Scrap: 'Metro Scrap Traders',
  Donation: 'Hope Charity Foundation',
  'Return to Vendor': 'Apex Industrial Supplies',
};

/** Certificate / evidence document each method produces. */
export const METHOD_EVIDENCE: Record<DisposalMethod, string> = {
  Sale: 'Sale_Invoice',
  Auction: 'Auction_Settlement',
  Recycle: 'Recycling_Certificate',
  Scrap: 'Scrap_Receipt',
  Donation: 'Donation_Receipt',
  'Return to Vendor': 'Return_Acknowledgement',
};

/** Typical disposal cost of a method for a given value (INR). */
export function defaultCost(method: DisposalMethod, value: number): number {
  switch (method) {
    case 'Sale':
    case 'Auction': return Math.round(value * 0.05);
    case 'Recycle':
    case 'Scrap': return 300 + Math.round(value * 0.04);
    case 'Donation': return 500;
    default: return 0;
  }
}

/** Shared dataset method names → the names this screen uses (Sell → Sale, Donate → Donation). */
function toMethod(m: string): DisposalMethod {
  return m === 'Sell' ? 'Sale' : m === 'Donate' ? 'Donation' : (m as DisposalMethod);
}

/** Local 'YYYY-MM-DDTHH:MM', `days` days before today (the demo always looks current). */
function ago(days: number, time: string): string {
  return sampleDateTime(-days, time);
}

const TIMES = ['10:30', '15:10', '09:05', '11:45', '14:20', '16:00', '10:15', '09:30', '13:25', '11:10', '10:00', '15:40'];
const REQUESTERS = SAMPLE_PEOPLE.filter((x) => ['Production', 'Maintenance', 'Logistics', 'IT', 'Facilities'].includes(x.department)).map((x) => x.name);

/** Workflow step of the in-progress requests, by position in the shared list (others follow their status). */
const SEED_STAGE: Record<number, DisposalStage> = {
  0: 'Technical Assessment',
  2: 'Dependency Check',
  3: 'Approval',
  5: 'Execution',
  6: 'Evidence Verification',
  9: 'Approval',
  10: 'Technical Assessment',
};

function seedStage(i: number, status: DisposalStatus): DisposalStage {
  if (status === 'Draft') return 'Disposal Request';
  if (status === 'Completed') return 'Closure';
  return SEED_STAGE[i] ?? (status === 'Approved' ? 'Execution' : status === 'Pending' ? 'Technical Assessment' : 'Approval');
}

/** Pre-disposal checks found blocked on the request stopped at the Dependency Check. */
function seedBlocked(stage: DisposalStage, a: { tag: string; custodian: string; department: string }): Partial<Record<PreCheckKey, string>> | undefined {
  if (stage !== 'Dependency Check') return undefined;
  return {
    wo: 'Preventive service work order still open in Maintenance',
    custody: a.custodian ? `In service with custodian ${a.custodian} (${a.department}); not returned to store` : 'Temporary custody not closed',
    components: `Installed components still linked to ${a.tag}; detach in Asset Components`,
    tags: 'BLE tracker and RFID tag still allocated in Tracking & IoT',
  };
}

const addDaysIso = (stamp: string, days: number) => {
  const d = new Date(new Date(stamp.slice(0, 10) + 'T00:00:00').getTime() + days * 86_400_000);
  const p = (n: number) => String(n).padStart(2, '0');
  return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())}`;
};

/**
 * Built from the shared sample dataset (12 requests, newest first): 1 Draft, 3 Pending, 2 Approved, 4 Completed, 1 Rejected,
 * 1 Cancelled -> tiles 12 / 3 / 4 / 1 and tabs Requests 12 / Approvals 3 (Pending) / Execution 2 (Approved) /
 * History 6 (Completed + Rejected + Cancelled). The 4 Completed requests are the 4 assets with status Disposed.
 */
function buildDisposals(): DisposalRequest[] {
  return SAMPLE_DISPOSALS.map((d, i): DisposalRequest => {
    const a = sampleAssetByTag(d.assetTag)!;
    const method = toMethod(d.method);
    const status = d.status;
    const stage = seedStage(i, status);
    const requested = ago(d.daysAgo, TIMES[i % TIMES.length]);
    const requestedBy = a.custodian || REQUESTERS[i % REQUESTERS.length];
    const id = SAMPLE_DISPOSALS.length - i; // oldest request = DISP-yyyy-001
    const executed = status === 'Completed' || stage === 'Evidence Verification';
    const files: DisposalAttachment[] = status === 'Draft' ? [] : [{ name: `${a.tag}_Condition_Report.pdf`, size: 248_000 + i * 7_000, added: requested }];
    if (executed) {
      files.push({ name: `${a.tag}_${METHOD_EVIDENCE[method]}.pdf`, size: 186_000 + i * 5_000, added: requested });
      files.push({ name: `${a.tag}_Handover_Photos.zip`, size: 2_400_000 + i * 9_000, added: requested });
    }
    const notes: DisposalNote[] = status === 'Rejected' ? [{ text: 'Rejected: the asset can still be repaired and reused; raise a repair work order first.', by: APPROVER, at: requested }]
      : status === 'Cancelled' ? [{ text: 'Cancelled by the requester: the asset is being kept as a service spare.', by: requestedBy, at: requested }] : [];
    return {
      id,
      reference: `DISP-${requested.slice(0, 4)}-${String(id).padStart(3, '0')}`,
      assetName: a.name, tag: a.tag, category: a.category, location: a.siteName, locationDetail: `${a.siteName} - ${a.area}`,
      method, status, stage, requested, requestedBy, reason: d.reason, serial: a.serial, model: a.model, value: d.value,
      manufacturer: a.manufacturer,
      cost: defaultCost(method, d.value),
      bookValue: Math.round((d.value * 1.25 + 400) / 100) * 100,
      approver: APPROVER,
      vendor: method === 'Return to Vendor' && a.vendor ? a.vendor : METHOD_VENDOR[method],
      disposalDate: executed ? addDaysIso(requested, 6) : status === 'Approved' || status === 'Pending' ? addDaysIso(requested, 21) : '',
      blocked: seedBlocked(stage, a),
      attachments: files,
      notes,
    };
  });
}

// Newest first
export const DISPOSALS: DisposalRequest[] = mockOnly(buildDisposals, [] as DisposalRequest[]);

/** Pre-disposal checks of a request: pending before the Dependency Check step, then pass / blocked. */
export function requestChecks(r: DisposalRequest): PreCheck[] {
  const notYet = r.status !== 'Completed' && stageIndex(r.stage) < stageIndex('Dependency Check');
  return PRE_CHECKS.map((c) => {
    if (notYet) return { ...c, state: 'pending' as const, detail: 'Runs at the Dependency Check step' };
    const blocked = r.status !== 'Completed' ? r.blocked?.[c.key] : undefined;
    if (blocked) return { ...c, state: 'blocked' as const, detail: blocked };
    return { ...c, state: 'pass' as const, detail: c.key === 'financial' ? `Book value INR ${r.bookValue.toLocaleString('en-IN')} confirmed in ERP` : PASS_TEXT[c.key] };
  });
}

export interface PostAction {
  label: string;
  owner: string;
  state: 'done' | 'pending' | 'na';
  detail: string;
}

/** What closure triggers in other modules. */
export function postActions(r: DisposalRequest): PostAction[] {
  const state: PostAction['state'] = r.status === 'Completed' ? 'done' : r.status === 'Rejected' || r.status === 'Cancelled' ? 'na' : 'pending';
  const gain = r.value - r.cost - r.bookValue;
  const evidence = r.attachments.length;
  return [
    { label: 'Lifecycle marked Disposed', owner: 'Asset Lifecycle', state, detail: 'Stage Pending Disposal → Disposed; asset record locked and kept in history' },
    { label: 'Financial write-off posted', owner: 'Financial / ERP', state, detail: `Book value INR ${r.bookValue.toLocaleString('en-IN')} written off; disposal value ${r.value.toLocaleString('en-IN')} − cost ${r.cost.toLocaleString('en-IN')} → ${gain >= 0 ? 'gain' : 'loss'} INR ${Math.abs(gain).toLocaleString('en-IN')}` },
    { label: 'Trackers & tags released', owner: 'Tracking & IoT', state, detail: 'RFID / BLE / GPS allocations released for reuse' },
    { label: 'Evidence preserved', owner: 'Audit & Compliance', state, detail: `${evidence} certificate${evidence === 1 ? '' : 's'} & evidence file${evidence === 1 ? '' : 's'} archived (read-only)` },
  ];
}

/** Disposal sub-views (route data `view`): each one narrows the list to its statuses while the Status filter is "All". */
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

/** Next reference number for a new request, e.g. "DISP-2025-019". */
export function nextDisposalReference(requests: DisposalRequest[], year = new Date().getFullYear()): string {
  const max = requests.reduce((n, r) => Math.max(n, Number(r.reference.split('-')[2]) || 0), 0);
  return `DISP-${year}-${String(max + 1).padStart(3, '0')}`;
}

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

type Tab = 'details' | 'items' | 'workflow' | 'checks' | 'files' | 'notes';

/** KPI buckets: In Progress (steps 1–7) + Completed (Closure) + Rejected / Cancelled = Total. */
type Bucket = '' | 'open' | 'completed' | 'closed';

/** Data-source codes (review: common rules). */
export const DATA_SOURCES: { code: string; label: string }[] = [
  { code: 'FE', label: 'Frontend Input' },
  { code: 'LM', label: 'Linked Master' },
  { code: 'BE', label: 'Backend Processing' },
  { code: 'FD', label: 'Field Device' },
  { code: 'EXT', label: 'External Integration' },
];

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
export class AssetDisposal implements OnDestroy {
  /** Stable identity for *ngFor: rows are updated in place instead of being destroyed and recreated on every change-detection pass. */
  readonly byIdx = (i: number) => i;
  readonly icons = {
    Building2, CalendarDays, Check, ChevronDown, ChevronLeft, ChevronRight, CircleCheck, CircleX, Clock, Download, EllipsisVertical, FileText,
    Folder, Funnel, MapPin, Package, Paperclip, Pencil, Plus, Recycle, Save, Search, SlidersHorizontal, Trash2, Upload, X,
    Ban, ListChecks, ShieldCheck, ArrowRight, Lock,
  };
  readonly dataSources = DATA_SOURCES;
  readonly stages = DISPOSAL_STAGES;
  readonly requestChecks = requestChecks;
  readonly postActions = postActions;
  readonly methods = DISPOSAL_METHODS;
  readonly statuses = DISPOSAL_STATUSES;
  readonly categories = CATEGORIES;
  readonly locations = LOCATIONS;
  readonly reasons = REASONS;
  readonly pageSizes = [10, 25, 50];
  private readonly router = inject(Router);

  /** Tabs on the page (old sub-page URLs and ?view= open the matching tab). */
  readonly views: DisposalView[] = Object.values(DISPOSAL_VIEWS);
  private readonly route = inject(ActivatedRoute);
  view: DisposalView =
    DISPOSAL_VIEWS[this.route.snapshot.queryParamMap.get('view') ?? this.route.snapshot.data['view']] ?? DISPOSAL_VIEWS['requests'];

  setView(v: DisposalView): void {
    if (v.key === this.view.key) return;
    this.view = v;
    this.statusFilter = '';
    this.onFilter();
    this.router.navigate(['/assets/disposal'], { queryParams: v.key === 'requests' ? {} : { view: v.key }, replaceUrl: true });
  }

  /** Requests shown in a tab (header site applied, other filters not). */
  viewCount(v: DisposalView): number {
    return v.statuses.length ? this.siteRequests.filter((r) => v.statuses.includes(r.status)).length : this.siteRequests.length;
  }

  /** The area inside the site ("Production Block 1 - Zone A"), for the table's Area column. */
  areaOf(r: DisposalRequest): string {
    const i = r.locationDetail.indexOf(' - ');
    return i < 0 ? r.locationDetail : r.locationDetail.slice(i + 3);
  }

  /** "All" option of the Status filter: the view's own statuses. */
  get allStatusLabel(): string {
    return this.view.statuses.length ? `All (${this.view.statuses.join(', ')})` : 'All Status';
  }

  /** DEMO MODE: shared in-memory list until the Asset Disposal API is available. */
  readonly requests: DisposalRequest[] = DISPOSALS;

  /** Site chosen in the header */
  private readonly siteScope = inject(SiteScopeService);

  /** Requests at the header site. */
  get siteRequests(): DisposalRequest[] {
    return this.requests.filter((r) => (!r.location || this.siteScope.matches(r.location)) && this.dateScope.matches(r.requested));
  }

  /** Date range chosen in the header: requests raised in it. */
  private readonly dateScope = inject(DateScopeService);

  // Filters
  search = '';
  statusFilter: DisposalStatus | '' = '';
  /** KPI tile filter. */
  bucket: Bucket = '';
  /** Workflow step filter (stage strip). */
  stageFilter: DisposalStage | '' = '';
  methodFilter: DisposalMethod | '' = '';
  fromDate = '';
  toDate = '';
  moreFilters = false;
  categoryFilter = '';
  locationFilter = '';
  pageSize = 10;
  page = 0;

  checked = new Set<number>();
  /** Request shown in the side panel and the tabs under the table. */
  selected: DisposalRequest | null = this.filtered[0] ?? null;
  tab: Tab = 'details';
  noteText = '';

  menuOpen = '';
  /** Row actions menu, fixed to the viewport so the scrolling table doesn't clip it. */
  rowMenu: { row: DisposalRequest; top: number; right: number } | null = null;

  form: DisposalForm | null = null;
  deleteTarget: DisposalRequest | null = null;
  rejectTarget: DisposalRequest | null = null;
  rejectReason = '';

  constructor() {
    // New header site or date range: back to the first page, and the side panel moves off a request outside it
    effect(() => {
      this.siteScope.selected();
      this.dateScope.value();
      untracked(() => {
        this.page = 0;
        if (this.selected && !this.siteRequests.includes(this.selected)) this.selected = this.siteRequests[0] ?? null;
      });
    });
  }
  formError = '';

  toast = '';
  private toastTimer?: ReturnType<typeof setTimeout>;

  ngOnDestroy(): void {
    clearTimeout(this.toastTimer);
  }

  // ===== Summary =====

  countOf(status: DisposalStatus): number {
    return this.siteRequests.filter((r) => r.status === status).length;
  }

  /** Summary cards double as a quick status filter. */
  filterStatus(status: DisposalStatus | ''): void {
    this.statusFilter = this.statusFilter === status ? '' : status;
    this.onFilter();
  }

  /** KPI bucket of a request; the three buckets always add up to the total. */
  bucketOf(r: DisposalRequest): Exclude<Bucket, ''> {
    return r.status === 'Completed' ? 'completed' : r.status === 'Rejected' || r.status === 'Cancelled' ? 'closed' : 'open';
  }

  bucketCount(b: Exclude<Bucket, ''>): number {
    return this.siteRequests.filter((r) => this.bucketOf(r) === b).length;
  }

  setBucket(b: Bucket): void {
    this.bucket = this.bucket === b ? '' : b;
    this.stageFilter = '';
    this.onFilter();
  }

  /**
   * Requests per workflow step (each counted once, in its current step) plus those closed without disposal.
   * Closure = completed disposals. The cells always add up to Total Disposal Requests.
   */
  get stageCounts(): { stage: DisposalStage | 'Rejected / Cancelled'; n: number; owner: string }[] {
    const list = this.siteRequests;
    return [
      ...DISPOSAL_STAGES.map((s) => ({ stage: s.stage, owner: s.owner, n: list.filter((r) => this.bucketOf(r) !== 'closed' && r.stage === s.stage).length })),
      { stage: 'Rejected / Cancelled' as const, owner: 'Closed without disposal', n: list.filter((r) => this.bucketOf(r) === 'closed').length },
    ];
  }

  get stageTotal(): number {
    return this.stageCounts.reduce((n, s) => n + s.n, 0);
  }

  setStage(stage: DisposalStage | 'Rejected / Cancelled'): void {
    if (stage === 'Rejected / Cancelled') return this.setBucket('closed');
    this.bucket = '';
    this.stageFilter = this.stageFilter === stage ? '' : stage;
    this.onFilter();
  }

  // ===== Filters & paging =====

  get filtered(): DisposalRequest[] {
    return this.applyFilters(this.requests);
  }

  private applyFilters(list: DisposalRequest[]): DisposalRequest[] {
    const q = this.search.trim().toLowerCase();
    return this.siteRequests.filter(
      (r) =>
        (!this.bucket || this.bucketOf(r) === this.bucket) &&
        (!this.stageFilter || (r.stage === this.stageFilter && this.bucketOf(r) !== 'closed')) &&
        (this.statusFilter ? r.status === this.statusFilter : !this.view.statuses.length || this.view.statuses.includes(r.status)) &&
        (!this.methodFilter || r.method === this.methodFilter) &&
        (!this.categoryFilter || r.category === this.categoryFilter) &&
        (!this.locationFilter || r.location === this.locationFilter) &&
        (!this.fromDate || r.requested.slice(0, 10) >= this.fromDate) &&
        (!this.toDate || r.requested.slice(0, 10) <= this.toDate) &&
        (!q || `${r.reference} ${r.assetName} ${r.tag}`.toLowerCase().includes(q)),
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

  toggleCheck(id: number): void {
    if (this.checked.has(id)) this.checked.delete(id);
    else this.checked.add(id);
  }

  select(r: DisposalRequest): void {
    this.closeMenus();
    this.selected = r;
    this.noteText = '';
  }

  // ===== Display helpers =====

  statusClass(status: DisposalStatus): string {
    return 'status--' + status.toLowerCase();
  }

  imageOf(r: DisposalRequest): string | null {
    return DISPOSAL_IMAGES[r.category] ?? null;
  }

  /** The 8 workflow steps, worked out from the request's step and status. */
  workflow(r: DisposalRequest): WorkflowStep[] {
    const at = stageIndex(r.stage);
    const blocked = requestChecks(r).some((c) => c.state === 'blocked');
    return DISPOSAL_STAGES.map(({ stage, owner, text }, i): WorkflowStep => {
      const base = { title: stage, owner, text };
      if (r.status === 'Completed') return { ...base, state: 'done', label: 'Done', ...(i === 0 ? { at: r.requested, by: r.requestedBy } : {}) };
      if (i === 0 && r.status !== 'Draft') return { ...base, state: 'done', label: 'Submitted', at: r.requested, by: r.requestedBy };
      if (i < at) return { ...base, state: 'done', label: 'Done' };
      if (i === at && (r.status === 'Rejected' || r.status === 'Cancelled')) return { ...base, state: 'rejected', label: r.status };
      if (i === at && r.status === 'Draft') return { ...base, state: 'current', label: 'Draft' };
      if (i === at && stage === 'Dependency Check' && blocked) return { ...base, state: 'blocked', label: 'Blocked' };
      if (i === at) return { ...base, state: 'current', label: 'In progress' };
      return { ...base, state: 'pending', label: r.status === 'Rejected' || r.status === 'Cancelled' ? 'Not reached' : 'Pending' };
    });
  }

  stageNo(r: DisposalRequest): number {
    return stageIndex(r.stage) + 1;
  }

  isBlocked(r: DisposalRequest): boolean {
    return r.status === 'Pending' && requestChecks(r).some((c) => c.state === 'blocked');
  }

  /** Disposal value − disposal cost − book value (positive = gain on disposal). */
  gainLoss(r: DisposalRequest): number {
    return r.value - r.cost - r.bookValue;
  }

  /** Certificates & evidence (everything except the request's own condition report). */
  evidenceOf(r: DisposalRequest): DisposalAttachment[] {
    return r.attachments.filter((a) => !/_Condition_Report\./.test(a.name));
  }

  /** Steps with an outcome, newest first, for the Approval History tab (the submission itself isn't an approval). */
  history(r: DisposalRequest): WorkflowStep[] {
    return this.workflow(r).slice(1).filter((s) => s.state === 'done' || s.state === 'rejected').reverse();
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

  /** Assets in the request: the item list of a multi-asset request, otherwise the request's own asset. */
  itemsOf(r: DisposalRequest): DisposalItem[] {
    return r.items ?? [{ assetName: r.assetName, tag: r.tag, category: r.category, model: r.model, serial: r.serial, location: r.location, condition: r.reason, value: r.value }];
  }

  openEdit(r: DisposalRequest): void {
    this.closeMenus();
    this.formError = '';
    const { id, assetName, tag, category, location, locationDetail, serial, model, manufacturer, method, reason, value, cost, vendor } = r;
    this.form = { id, assetName, tag, category, location, locationDetail, serial, model, manufacturer, method, reason, value, cost, vendor };
  }

  saveForm(): void {
    const f = this.form;
    if (!f) return;
    if (!f.assetName.trim()) return void (this.formError = 'Enter the asset name.');
    if (!f.tag.trim()) return void (this.formError = 'Enter the asset tag.');
    if (!f.category) return void (this.formError = 'Choose the category.');
    if (!f.location) return void (this.formError = 'Choose the location.');
    if (f.value == null || f.value < 0) return void (this.formError = 'Enter the disposal value (0 if none).');
    if (f.cost == null || f.cost < 0) return void (this.formError = 'Enter the disposal cost (0 if none).');

    const fields = {
      assetName: f.assetName.trim(), tag: f.tag.trim().toUpperCase(), category: f.category, location: f.location,
      locationDetail: f.locationDetail.trim() || f.location, serial: f.serial.trim(), model: f.model.trim(),
      manufacturer: f.manufacturer.trim(), method: f.method, reason: f.reason, value: Number(f.value), cost: Number(f.cost),
      vendor: f.vendor.trim() || METHOD_VENDOR[f.method],
    };
    const existing = this.requests.find((r) => r.id === f.id);
    if (existing) {
      Object.assign(existing, fields);
      this.showToast(`${existing.reference} updated.`);
    } else {
      const created: DisposalRequest = {
        id: this.requests.reduce((n, r) => Math.max(n, r.id), 0) + 1,
        reference: nextDisposalReference(this.requests),
        ...fields,
        status: 'Draft',
        stage: 'Disposal Request',
        requested: nowStamp(),
        requestedBy: CURRENT_USER,
        bookValue: Math.round(fields.value * 1.25),
        approver: '',
        disposalDate: '',
        attachments: [],
        notes: [],
      };
      this.requests.unshift(created);
      this.selected = created;
      this.page = 0;
      this.showToast(`${created.reference} saved as draft.`);
    }
    this.form = null;
  }

  // ===== Status changes and workflow steps =====

  saveDraft(r: DisposalRequest): void {
    this.closeMenus();
    if (r.status === 'Draft') return this.showToast(`${r.reference} saved as draft.`);
    if (r.status !== 'Pending') return this.showToast(`${r.reference} is ${r.status.toLowerCase()} and can't go back to draft.`);
    r.status = 'Draft';
    r.stage = 'Disposal Request';
    this.syncLifecycle();
    this.showToast(`${r.reference} moved back to draft.`);
  }

  submitForApproval(r: DisposalRequest): void {
    this.closeMenus();
    if (r.status === 'Pending') return this.showToast(`${r.reference} is already waiting for approval.`);
    if (r.status !== 'Draft') return this.showToast(`${r.reference} is ${r.status.toLowerCase()} and can't be submitted.`);
    r.status = 'Pending';
    r.stage = 'Technical Assessment';
    r.requested = nowStamp();
    this.syncLifecycle();
    this.showToast(`${r.reference} submitted: Technical Assessment started.`);
  }

  /** Technical Assessment → Financial Valuation → Dependency Check → Approval (the check step needs every pre-disposal check to pass). */
  canAdvance(r: DisposalRequest): boolean {
    return r.status === 'Pending' && stageIndex(r.stage) < stageIndex('Approval');
  }

  advance(r: DisposalRequest): void {
    this.closeMenus();
    if (!this.canAdvance(r)) return this.showToast(`${r.reference} is at ${r.stage}; there is no assessment step to complete.`);
    if (r.stage === 'Dependency Check') {
      const blocked = requestChecks(r).filter((c) => c.state === 'blocked');
      if (blocked.length) {
        this.tab = 'checks';
        return this.showToast(`${r.reference} is blocked: ${blocked.map((c) => c.label).join(', ')}.`);
      }
    }
    r.stage = DISPOSAL_STAGES[stageIndex(r.stage) + 1].stage;
    r.notes.unshift({ text: `Workflow step completed; now at ${r.stage}.`, by: CURRENT_USER, at: nowStamp() });
    this.showToast(`${r.reference} moved to ${r.stage}.`);
  }

  approve(r: DisposalRequest): void {
    this.closeMenus();
    if (r.status !== 'Pending') return this.showToast(`${r.reference} is ${r.status.toLowerCase()} and can't be approved.`);
    if (r.stage !== 'Approval') return this.showToast(`${r.reference} is at ${r.stage}; complete the assessment steps before approval.`);
    r.status = 'Approved';
    r.stage = 'Execution';
    r.approver = r.approver || CURRENT_USER;
    this.syncLifecycle();
    this.showToast(`${r.reference} approved: lifecycle moves to Pending Disposal; ready for execution.`);
  }

  /** Execution is a separate event from approval: records the hand-over to the vendor / buyer. */
  recordExecution(r: DisposalRequest): void {
    this.closeMenus();
    if (r.status !== 'Approved' || r.stage !== 'Execution') return this.showToast(`${r.reference} must be approved and at Execution.`);
    r.stage = 'Evidence Verification';
    r.disposalDate = nowStamp().slice(0, 10);
    r.attachments.push({ name: `${r.tag.split(' ')[0]}_${METHOD_EVIDENCE[r.method]}.pdf`, size: 192_000, added: nowStamp() });
    r.notes.unshift({ text: `Executed by ${r.vendor}; ${METHOD_EVIDENCE[r.method].replace(/_/g, ' ')} received for verification.`, by: CURRENT_USER, at: nowStamp() });
    this.showToast(`${r.reference} executed: evidence awaiting verification.`);
  }

  /** Evidence verified → Closure: lifecycle Disposed, write-off posted, tags released, evidence archived. */
  complete(r: DisposalRequest): void {
    this.closeMenus();
    if (r.status !== 'Approved') return this.showToast(`${r.reference} must be approved before it can be marked as disposed.`);
    if (r.stage !== 'Evidence Verification') return this.showToast(`${r.reference} is at ${r.stage}; record the execution first.`);
    if (!this.evidenceOf(r).length) return this.showToast(`${r.reference} has no certificate or evidence to verify.`);
    r.status = 'Completed';
    r.stage = 'Closure';
    this.syncLifecycle();
    this.showToast(`${r.reference} closed: lifecycle Disposed, write-off posted, tags released, evidence preserved.`);
  }

  openReject(r: DisposalRequest): void {
    this.closeMenus();
    this.rejectReason = '';
    this.rejectTarget = r;
  }

  confirmReject(): void {
    const r = this.rejectTarget;
    if (!r) return;
    this.rejectTarget = null;
    if (r.status !== 'Pending') return this.showToast(`${r.reference} is ${r.status.toLowerCase()} and can't be rejected.`);
    r.status = 'Rejected';
    if (this.rejectReason.trim()) r.notes.unshift({ text: `Rejected: ${this.rejectReason.trim()}`, by: CURRENT_USER, at: nowStamp() });
    this.syncLifecycle();
    this.showToast(`${r.reference} rejected.`);
  }

  cancelRequest(r: DisposalRequest): void {
    this.closeMenus();
    if (r.status !== 'Draft' && r.status !== 'Pending') return this.showToast(`${r.reference} is ${r.status.toLowerCase()} and can't be cancelled.`);
    r.status = 'Cancelled';
    this.syncLifecycle();
    this.showToast(`${r.reference} cancelled.`);
  }

  /**
   * Lets Asset Lifecycle record the status change now (Approved → Pending Disposal, Completed → Disposed, …).
   * Loaded lazily: lifecycle.data imports DISPOSALS from this file, so a static import would be circular.
   */
  private syncLifecycle(): void {
    import('../../asset-lifecycle/lifecycle.data').then((m) => m.syncWithDisposal());
  }

  canCancel(r: DisposalRequest): boolean {
    return r.status === 'Draft' || r.status === 'Pending';
  }

  // ===== Delete (drafts only: submitted requests and disposed assets stay in history) =====

  canDelete(r: DisposalRequest): boolean {
    return r.status === 'Draft';
  }

  openDelete(r: DisposalRequest): void {
    this.closeMenus();
    if (!this.canDelete(r)) return this.showToast(`${r.reference} is ${r.status.toLowerCase()}: submitted requests and disposed assets are kept in history and can't be deleted.`);
    this.deleteTarget = r;
  }

  confirmDelete(): void {
    const r = this.deleteTarget;
    if (!r || !this.canDelete(r)) return;
    this.requests.splice(this.requests.indexOf(r), 1);
    this.checked.delete(r.id);
    if (this.selected === r) this.selected = this.requests[0] ?? null;
    this.deleteTarget = null;
    if (this.page >= this.pageCount) this.page = this.pageCount - 1;
    this.showToast(`${r.reference} deleted.`);
  }

  // ===== Attachments & notes =====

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
    const text = this.noteText.trim();
    if (!this.selected || !text) return;
    this.selected.notes.unshift({ text, by: CURRENT_USER, at: nowStamp() });
    this.noteText = '';
  }

  // ===== Export =====

  export(format: 'xlsx' | 'csv'): void {
    const source = this.checked.size ? this.filtered.filter((r) => this.checked.has(r.id)) : this.filtered;
    const rows = source.map((r, i) => ({
      '#': i + 1, 'Disposal ID': r.reference, 'Asset Name': r.assetName, 'Asset Tag': r.tag, Category: r.category, Location: r.locationDetail,
      'Disposal Method': r.method, Status: r.status, 'Requested Date': r.requested.slice(0, 10), 'Requested By': r.requestedBy,
      Reason: r.reason, 'Serial Number': r.serial, 'Workflow Step': `${stageIndex(r.stage) + 1}. ${r.stage}`, Approver: r.approver, Vendor: r.vendor,
      'Disposal Value (INR)': r.value, 'Disposal Cost (INR)': r.cost, 'Current Book Value (INR)': r.bookValue, 'Disposal Date': r.disposalDate,
      'Certificates & Evidence': this.evidenceOf(r).map((a) => a.name).join('; '),
    }));
    const book = XLSX.utils.book_new();
    XLSX.utils.book_append_sheet(book, XLSX.utils.json_to_sheet(rows), 'Asset Disposals');
    XLSX.writeFile(book, `Asset_Disposals.${format}`, { bookType: format });
    this.menuOpen = '';
  }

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
    const top = r.bottom + 360 > window.innerHeight ? r.top - 356 : r.bottom + 6;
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
    this.form = null;
    this.deleteTarget = this.rejectTarget = null;
  }

  private showToast(message: string): void {
    // shared toast: durations, hover-pause and close button live in shared-ui (toast.ts)
    pushToast(message);
  }
}
