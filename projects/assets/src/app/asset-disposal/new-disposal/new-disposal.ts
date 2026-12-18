import { Component, HostListener, OnDestroy, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterModule } from '@angular/router';
import * as XLSX from 'xlsx';
import {
  LucideAngularModule,
  ArrowLeft,
  ArrowRight,
  ArrowUpDown,
  Building2,
  CalendarDays,
  Check,
  CloudUpload,
  ChevronLeft,
  ChevronRight,
  EllipsisVertical,
  FileSpreadsheet,
  FileText,
  Funnel,
  GripVertical,
  HandHeart,
  Hexagon,
  Image,
  Info,
  MapPin,
  Package,
  Paperclip,
  Pencil,
  Plus,
  Recycle,
  RefreshCw,
  Save,
  Search,
  Send,
  Tag,
  ShieldCheck,
  Trash2,
  Upload,
  X,
  Ban,
  CircleCheck,
  Clock,
  Gavel,
  ListChecks,
  Lock,
} from 'lucide-angular';
import {
  CATEGORIES,
  DISPOSALS,
  DISPOSAL_IMAGES,
  DISPOSAL_METHODS,
  DISPOSAL_STAGES,
  METHOD_EVIDENCE,
  PRE_CHECKS,
  PreCheck,
  PreCheckKey,
  defaultCost,
  DisposalItem,
  DisposalMethod,
  DisposalRequest,
  DisposalStatus,
  REASONS,
  nextDisposalReference,
  nowStamp,
} from '../asset-disposal/asset-disposal';
import { CURRENT_USER, EMPLOYEES, isoDate } from '../../asset-assignment/asset-assignment-data';
// Imported after asset-disposal: lifecycle.data reads DISPOSALS when it loads
import {
  activeDisposal,
  conditionOf,
  disposalChecks,
  lifecycleOf,
  lifeUsed,
  netBookValue,
  plannedReplacement,
  preDisposalChecklist,
  stageName,
  stageOf,
  syncWithDisposal,
} from '../../asset-lifecycle/lifecycle.data';
import { SAMPLE_ASSETS, SAMPLE_SITES, findAsset, mockOnly } from 'shared-ui';

/** DEMO MODE: asset register shown in the Select Assets step until the Asset API serves it. */
interface CandidateAsset extends DisposalItem {
  locationDetail: string;
  manufacturer: string;
  status: AssetStatus;
}

/** Read-only Asset Lifecycle information for a registered asset (shown on Request Details and Review). */
interface LifecycleContext {
  tag: string;
  name: string;
  category: string;
  type: string;
  stage: string;
  status: string;
  condition: string;
  acquisitionDate: string | null;
  commissioningDate: string | null;
  usefulLifeYears: number | null;
  plannedReplacement: string | null;
  lifeUsed: number | null;
  location: string;
  custodian: string;
  bookValue: number;
  /** Open work orders, contracts, dependencies and linked IoT tags to resolve before closure. */
  warnings: string[];
  /** Reasons the request can't be raised. */
  blockers: string[];
}

type AssetStatus = 'Active' | 'Inactive' | 'In Store';
type Candidate = [string, string, string, string, string, string, string, string, string, number];

// Candidates: every live (not yet disposed) asset of the shared sample dataset, with its estimated recovery value (INR)
const LOCATION_DETAIL: Record<string, string> = Object.fromEntries(SAMPLE_SITES.map((x) => [x.name, `${x.name} - ${x.building}`]));
const GEN_LOCATIONS = Object.keys(LOCATION_DETAIL);

const POOL: CandidateAsset[] = mockOnly(
  () =>
    SAMPLE_ASSETS.filter((x) => x.status !== 'Disposed').map((x) => ({
      assetName: x.name,
      tag: x.tag,
      category: x.category,
      model: x.model,
      serial: x.serial,
      location: x.siteName,
      locationDetail: `${x.siteName} - ${x.area}`,
      manufacturer: x.manufacturer,
      condition: x.condition,
      status: (x.status === 'In Storage' ? 'In Store' : x.status === 'Active' || x.status === 'Checked Out' ? 'Active' : 'Inactive') as AssetStatus,
      value: Math.round((x.cost * 0.06) / 100) * 100,
    })),
  [] as CandidateAsset[],
);

const CONDITIONS = [...new Set(POOL.map((a) => a.condition))];
const ASSET_STATUSES: AssetStatus[] = ['Active', 'Inactive', 'In Store'];
const MANUFACTURERS = [...new Set(POOL.map((a) => a.manufacturer))].sort();

type SortKey = 'assetName' | 'tag' | 'category' | 'serial';

const PRIORITIES = ['Low', 'Normal', 'High', 'Urgent'] as const;
type Priority = (typeof PRIORITIES)[number];

interface Vendor {
  name: string;
  /** Methods the vendor handles; its contact fills the form when picked. */
  methods: DisposalMethod[];
  address: string;
  license: string;
  contact: string;
  phone: string;
}

// DEMO MODE: vendor register until the Vendor API serves it
const VENDORS: Vendor[] = [
  { name: 'GreenCycle Recyclers', methods: ['Recycle'], address: '12 Industrial Estate, Sample City', license: 'LIC-100001', contact: 'Priya Menon', phone: '+91 90000 00001' },
  { name: 'EcoTech Disposal', methods: ['Recycle', 'Scrap'], address: '30 Green Park, Sample City', license: 'LIC-100006', contact: 'Isha Verma', phone: '+91 90000 00006' },
  { name: 'Metro Scrap Traders', methods: ['Scrap', 'Sale', 'Auction'], address: '48 Trade Park, Sample City', license: 'LIC-100002', contact: 'Rakesh Bhatia', phone: '+91 90000 00002' },
  { name: 'Apex Industrial Supplies', methods: ['Return to Vendor'], address: '5 Business Avenue, Sample City', license: 'LIC-100003', contact: 'Sarah Thompson', phone: '+91 90000 00003' },
  { name: 'Hope Charity Foundation', methods: ['Donation'], address: '21 Community Road, Sample City', license: 'LIC-100004', contact: 'Fatima Khan', phone: '+91 90000 00004' },
  { name: 'City Auction House', methods: ['Sale', 'Auction'], address: '9 Market Street, Sample City', license: 'LIC-100005', contact: 'Pranav Kulkarni', phone: '+91 90000 00005' },
];

/** Method cards on the Disposal Method step (Sale, Auction, Recycle, Scrap, Donation, Return to Vendor). */
const METHOD_CARDS: { method: DisposalMethod; text: string; tone: string }[] = [
  { method: 'Recycle', text: 'Send to certified recycler for environmentally responsible disposal.', tone: 'green' },
  { method: 'Scrap', text: 'Dispose as scrap (material recovery).', tone: 'red' },
  { method: 'Return to Vendor', text: 'Return to original vendor or supplier.', tone: 'blue' },
  { method: 'Donation', text: 'Donate to an approved organization.', tone: 'pink' },
  { method: 'Sale', text: 'Sell to a buyer at or above the valuation.', tone: 'violet' },
  { method: 'Auction', text: 'List with an auction house; highest bid wins.', tone: 'violet' },
];

/** Supporting information shown beside the Disposal Method step. */
const METHOD_NOTES: Record<DisposalMethod, string> = {
  Recycle: 'Assets will be processed as per company e-waste policy. A certificate of recycling will be obtained from the vendor.',
  Scrap: 'Assets will be stripped of reusable parts and data before scrapping. A scrap receipt will be obtained from the vendor.',
  'Return to Vendor': 'Assets will be returned under the purchase or lease agreement. A return acknowledgement will be obtained from the vendor.',
  Donation: 'Assets will be wiped and handed over to the approved organization. A donation receipt will be obtained.',
  Sale: 'Assets will be sold at or above the estimated value. A sale invoice will be obtained from the buyer.',
  Auction: 'Assets will be listed with the auction house. The final bid and settlement will be recorded against this request.',
};

type ApprovalType = 'Mandatory' | 'Optional';

interface Approver {
  name: string;
  role: string;
  /** Avatar colour */
  color: string;
}

interface ApprovalStep {
  level: string;
  approver: string;
  type: ApprovalType;
}

// DEMO MODE: approver directory until the Users API serves it
const APPROVERS: Approver[] = [
  { name: 'Ananya Rao', role: 'IT Manager', color: '#6b7cc9' },
  { name: 'Nisha Patel', role: 'Head - IT Department', color: '#7c6ee6' },
  { name: 'Sanjay Patil', role: 'Finance Department', color: '#6d28d9' },
  { name: 'Mohammed Al Hassan', role: 'Operations Director', color: '#0e7490' },
  { name: 'Fatima Hassan', role: 'Finance Manager', color: '#be185d' },
  { name: 'Arjun Mehta', role: 'Asset Manager', color: '#15803d' },
  { name: 'Meera Iyer', role: 'Procurement Lead', color: '#c2410c' },
];

/** Default approval chain for a new request. */
const DEFAULT_CHAIN: ApprovalStep[] = [
  { level: 'Line Manager', approver: 'Ananya Rao', type: 'Mandatory' },
  { level: 'Department Head', approver: 'Nisha Patel', type: 'Mandatory' },
  { level: 'Finance Approval', approver: 'Sanjay Patil', type: 'Mandatory' },
  { level: 'Final Approval', approver: 'Mohammed Al Hassan', type: 'Mandatory' },
];

const STEPS = [
  { title: 'Request Details', sub: 'Basic information' },
  { title: 'Select Assets', sub: 'Assets to dispose' },
  { title: 'Disposal Method', sub: 'Method & vendor' },
  { title: 'Approval & Attachments', sub: 'Approvers & documents' },
  { title: 'Review & Submit', sub: 'Verify & submit' },
];

interface PendingFile {
  name: string;
  size: number;
  added: string;
  by: string;
  description: string;
}

@Component({
  selector: 'app-new-disposal',
  imports: [CommonModule, FormsModule, RouterModule, LucideAngularModule],
  templateUrl: './new-disposal.html',
  styleUrls: [
    '../../asset-assignment/asset-assignment.css',
    '../../asset-assignment/asset-assignment-table.css',
    '../../asset-assignment/assign-asset/assign-asset.css',
    './new-disposal.css',
    '../disposal-ext.css',
  ],
})
export class NewDisposal implements OnDestroy {
  /** Stable identity for *ngFor (see docs/PERF-RULES.md). */
  readonly byIdx = (i: number) => i;
  readonly icons = {
    ArrowLeft, ArrowRight, ArrowUpDown, Building2, CalendarDays, Check, ChevronLeft, ChevronRight, CloudUpload, EllipsisVertical, FileSpreadsheet,
    FileText, Funnel, GripVertical, HandHeart, Hexagon, Image, Info, MapPin, Package, Paperclip, Pencil, Plus, Recycle, RefreshCw, Save, Search, Send, ShieldCheck, Tag, Trash2, Upload, X,
    Ban, CircleCheck, Clock, Gavel, ListChecks, Lock,
  };
  readonly steps = STEPS;
  readonly reasons = REASONS;

  /** Categories, plus a registered asset's own category when it isn't in the list. */
  get categories(): string[] {
    return !this.category || CATEGORIES.includes(this.category) ? CATEGORIES : [...CATEGORIES, this.category];
  }
  readonly priorities = PRIORITIES;
  readonly methods = DISPOSAL_METHODS;
  readonly methodCards = METHOD_CARDS;
  readonly methodIcons: Record<DisposalMethod, typeof Recycle> = {
    Recycle, Scrap: Trash2, 'Return to Vendor': RefreshCw, Donation: HandHeart, Sale: Tag, Auction: Gavel,
  };
  readonly approverChoices = APPROVERS;
  readonly approvalTypes: ApprovalType[] = ['Mandatory', 'Optional'];
  readonly people = EMPLOYEES.map((e) => e.name).concat(EMPLOYEES.some((e) => e.name === CURRENT_USER) ? [] : [CURRENT_USER]);
  readonly pageSizes = [10, 25, 50];

  private readonly router = inject(Router);

  /** Opened from Asset Lifecycle (?asset=TAG&from=lifecycle). */
  readonly fromLifecycle: boolean;
  /** Asset handed over in the query string. */
  handoffTag = '';
  /** Candidate list: the demo register plus any registered assets picked by tag. */
  private readonly pool: CandidateAsset[] = [...POOL];
  /** Lifecycle information of the registered assets in the pool, by tag. */
  private readonly lifecycle = new Map<string, LifecycleContext>();

  constructor() {
    const q = inject(ActivatedRoute).snapshot.queryParamMap;
    this.fromLifecycle = q.get('from') === 'lifecycle';
    const tag = q.get('asset')?.trim().toUpperCase();
    if (tag) this.preselect(tag);
  }

  step = 1;

  // 1. Request details
  title = '';
  requestDate = isoDate(new Date());
  requestedBy = CURRENT_USER;
  reason = REASONS[0];
  category = '';
  priority: Priority = 'Normal';
  justification = '';

  // 2. Assets: the register, filtered and sorted, and the tags picked for disposal
  included = new Set<string>();
  assetSearch = '';
  categoryFilter = '';
  locationFilter = '';
  conditionFilter = '';
  statusFilter: AssetStatus | '' = 'Active';
  manufacturerFilter = '';
  minValue: number | null = null;
  maxValue: number | null = null;
  moreFilters = false;
  sortKey: SortKey | '' = '';
  sortDir: 1 | -1 = 1;
  listTab: 'all' | 'selected' = 'all';
  pageSize = 10;
  page = 0;

  // Add by Tag dialog
  tagDialog = false;
  tagText = '';

  // 3. Method
  method: DisposalMethod = 'Recycle';
  vendor = VENDORS[0].name;
  contactPerson = VENDORS[0].contact;
  contactNumber = VENDORS[0].phone;
  expectedDate = '';
  instructions = '';
  /** Disposal cost (INR); null = the method's typical cost. */
  disposalCost: number | null = null;

  // 4. Approval & attachments
  approvals: ApprovalStep[] = DEFAULT_CHAIN.map((a) => ({ ...a }));
  notifyApprovers = true;
  /** Row being dragged in the approval table */
  dragRow: number | null = null;
  files: PendingFile[] = [];
  dragging = false;
  remarks = '';

  error = '';
  toast = '';
  private toastTimer?: ReturnType<typeof setTimeout>;

  ngOnDestroy(): void {
    clearTimeout(this.toastTimer);
  }

  // ===== Steps =====

  /** Reason the step can't be left yet, or '' when it is complete. */
  stepError(step: number): string {
    switch (step) {
      case 1:
        if (!this.title.trim()) return 'Enter the request title.';
        if (!this.requestDate) return 'Choose the request date.';
        if (!this.reason) return 'Choose the reason for disposal.';
        if (!this.justification.trim()) return 'Enter the justification / remarks.';
        return '';
      case 2:
        if (!this.chosen.length) return 'Select at least one asset.';
        return this.activeRequestError() || this.blockerError();
      case 3:
        if (!this.method) return 'Choose the disposal method.';
        if (!this.vendor) return 'Choose the vendor.';
        if (!this.expectedDate) return 'Choose the expected disposal date.';
        if (this.expectedDate && this.expectedDate < this.requestDate) return 'Expected disposal date can\'t be before the request date.';
        if (this.disposalCost != null && this.disposalCost < 0) return 'Disposal cost can\'t be negative.';
        return '';
      case 4:
        if (!this.approvals.length) return 'Add at least one approver.';
        if (this.approvals.some((a) => !a.approver)) return 'Choose an approver for every approval level.';
        if (this.approvals.some((a) => !a.level.trim())) return 'Name every approval level.';
        if (!this.files.length) return 'Attach at least one supporting document.';
        return '';
      default:
        return '';
    }
  }

  /** Stepper subtitle: what was entered once a step is passed, otherwise its hint. */
  stepSub(i: number): string {
    if (this.step <= i + 1) return STEPS[i].sub;
    switch (i) {
      case 0: return this.title || STEPS[i].sub;
      case 1: return `${this.chosen.length} asset${this.chosen.length === 1 ? '' : 's'}`;
      case 2: return this.method;
      case 3: return `${this.approvals.length} approver${this.approvals.length === 1 ? '' : 's'}`;
      default: return STEPS[i].sub;
    }
  }

  goStep(step: number): void {
    // Moving forward checks every step on the way
    for (let s = this.step; s < step; s++) {
      const err = this.stepError(s);
      if (err) {
        this.step = s;
        this.error = err;
        return;
      }
    }
    this.error = '';
    this.step = step;
  }

  /** Stepper click: open any step directly; Next and Submit still validate. */
  openStep(step: number): void {
    this.error = '';
    this.step = step;
  }

  next(): void {
    if (this.step < STEPS.length) this.goStep(this.step + 1);
  }

  /** An asset that already has an open request (Draft / Pending / Approved) can't get another one. */
  private activeRequestError(): string {
    for (const a of this.chosen) {
      // Matches DISPOSALS by request tag and multi-asset items, for registered and demo assets alike
      const open = activeDisposal(a.tag);
      if (open) return `${a.assetName} (${a.tag}) already has an active disposal request ${open.reference} (${open.status}).`;
    }
    return '';
  }

  /** Lifecycle blockers of registered assets (e.g. not retired yet, already disposed). */
  private blockerError(): string {
    for (const a of this.chosen) {
      const asset = findAsset(a.tag);
      const blocker = asset && disposalChecks(asset).blockers[0];
      if (blocker) return `${a.tag}: ${blocker}`;
    }
    return '';
  }

  /** Open request reference shown beside an asset in the list. */
  activeRef(tag: string): string {
    return activeDisposal(tag)?.reference ?? '';
  }

  back(): void {
    if (this.step === 1) return void this.leave();
    this.error = '';
    this.step--;
  }

  // ===== Method =====

  /** Vendors that handle the chosen method. */
  get vendors(): Vendor[] {
    return VENDORS.filter((v) => v.methods.includes(this.method));
  }

  get vendorDetails(): Vendor | null {
    return VENDORS.find((v) => v.name === this.vendor) ?? null;
  }

  methodTone(m: DisposalMethod): string {
    return METHOD_CARDS.find((c) => c.method === m)?.tone ?? 'violet';
  }

  /** One-line description of a method, from its card or its supporting note. */
  methodText(m: DisposalMethod): string {
    return METHOD_CARDS.find((c) => c.method === m)?.text ?? METHOD_NOTES[m];
  }

  get methodNote(): string {
    return METHOD_NOTES[this.method];
  }

  setMethod(m: DisposalMethod): void {
    this.method = m;
    // Keep the vendor only when it handles the new method
    if (!this.vendors.some((v) => v.name === this.vendor)) this.setVendor(this.vendors[0]?.name ?? '');
  }

  setVendor(name: string): void {
    this.vendor = name;
    const v = this.vendorDetails;
    this.contactPerson = v?.contact ?? '';
    this.contactNumber = v?.phone ?? '';
  }

  // ===== Assets =====

  readonly locations = GEN_LOCATIONS;
  readonly conditions = CONDITIONS;
  readonly assetStatuses = ASSET_STATUSES;
  readonly manufacturers = MANUFACTURERS;

  get chosen(): CandidateAsset[] {
    return this.pool.filter((a) => this.included.has(a.tag));
  }

  get filteredAssets(): CandidateAsset[] {
    const q = this.assetSearch.trim().toLowerCase();
    const rows = (this.listTab === 'selected' ? this.chosen : this.pool).filter(
      (a) =>
        (!this.categoryFilter || a.category === this.categoryFilter) &&
        (!this.locationFilter || a.location === this.locationFilter) &&
        (!this.conditionFilter || a.condition === this.conditionFilter) &&
        (!this.statusFilter || a.status === this.statusFilter) &&
        (!this.manufacturerFilter || a.manufacturer === this.manufacturerFilter) &&
        (this.minValue == null || a.value >= this.minValue) &&
        (this.maxValue == null || a.value <= this.maxValue) &&
        (!q || `${a.assetName} ${a.tag} ${a.serial} ${a.model}`.toLowerCase().includes(q)),
    );
    const key = this.sortKey;
    return key ? [...rows].sort((x, y) => x[key].localeCompare(y[key]) * this.sortDir) : rows;
  }

  get pageRows(): CandidateAsset[] {
    return this.filteredAssets.slice(this.page * this.pageSize, (this.page + 1) * this.pageSize);
  }

  get pageCount(): number {
    return Math.max(1, Math.ceil(this.filteredAssets.length / this.pageSize));
  }

  /** Page buttons with gaps (null) for long lists: 1 2 3 … 27 */
  get pages(): (number | null)[] {
    const n = this.pageCount;
    if (n <= 7) return Array.from({ length: n }, (_, i) => i);
    const keep = new Set([0, n - 1, this.page - 1, this.page, this.page + 1, ...(this.page < 3 ? [1, 2] : []), ...(this.page > n - 4 ? [n - 2, n - 3] : [])]);
    const out: (number | null)[] = [];
    for (let i = 0; i < n; i++) {
      if (keep.has(i)) out.push(i);
      else if (out[out.length - 1] !== null) out.push(null);
    }
    return out;
  }

  get showingLabel(): string {
    const n = this.filteredAssets.length;
    if (!n) return 'No records';
    return `Showing ${this.page * this.pageSize + 1} to ${Math.min(n, (this.page + 1) * this.pageSize)} of ${n} records`;
  }

  get allPageIncluded(): boolean {
    return this.pageRows.length > 0 && this.pageRows.every((a) => this.included.has(a.tag));
  }

  togglePage(on: boolean): void {
    for (const a of this.pageRows) {
      if (on) this.select(a.tag);
      else this.included.delete(a.tag);
    }
  }

  toggleIncluded(tag: string): void {
    if (!this.included.delete(tag)) this.select(tag);
  }

  private select(tag: string): void {
    this.included.add(tag);
    // The first asset picked sets the category when none was chosen
    if (!this.category) this.category = this.pool.find((a) => a.tag === tag)?.category ?? '';
  }

  // ===== Registered assets & Asset Lifecycle hand-off =====

  /** Adds a registered asset (asset master + lifecycle record) to the candidate list; null when the tag isn't registered. */
  private addRegistered(tag: string): CandidateAsset | null {
    const a = findAsset(tag);
    if (!a) return null;
    const rec = lifecycleOf(a.tag);
    const stage = stageOf(a.tag);
    const bookValue = rec ? netBookValue(rec, stage) : 0;
    const checks = disposalChecks(a);
    this.lifecycle.set(a.tag, {
      tag: a.tag, name: a.name, category: a.category, type: a.type, stage: stageName(stage), status: a.status, condition: conditionOf(a),
      acquisitionDate: rec?.acquisitionDate ?? a.purchaseDate ?? null, commissioningDate: rec?.commissioningDate ?? null,
      usefulLifeYears: rec?.usefulLifeYears ?? null, plannedReplacement: rec ? plannedReplacement(rec) : null, lifeUsed: rec ? lifeUsed(rec) : null,
      location: `${a.site} - ${a.area}`, custodian: a.custodian, bookValue, warnings: checks.warnings, blockers: checks.blockers,
    });
    const existing = this.pool.find((c) => c.tag === a.tag);
    if (existing) return existing;
    const candidate: CandidateAsset = {
      assetName: a.name, tag: a.tag, category: a.category, model: a.model, serial: a.serialNumber ?? '', location: a.site,
      locationDetail: `${a.site} - ${a.area}`, manufacturer: a.manufacturer, condition: conditionOf(a),
      status: a.status === 'In Storage' ? 'In Store' : a.status === 'Disposed' ? 'Inactive' : 'Active',
      // Net book value is the request's book value for the financial assessment
      value: bookValue,
    };
    this.pool.unshift(candidate);
    return candidate;
  }

  /** Pre-selects the handed-over asset and fills the request from its lifecycle record. */
  private preselect(tag: string): void {
    const c = this.addRegistered(tag) ?? this.pool.find((a) => a.tag === tag);
    if (!c) return this.showToast(`Asset ${tag} was not found in the register.`);
    this.handoffTag = c.tag;
    this.select(c.tag);
    this.category = c.category;
    this.title = `Disposal – ${c.assetName}`;
    this.reason = 'End of Life';
    const ctx = this.lifecycle.get(c.tag);
    if (ctx?.lifeUsed != null) {
      this.justification = `${c.assetName} (${c.tag}) is ${ctx.stage} with ${ctx.lifeUsed}% of its ${ctx.usefulLifeYears}-year service life used `
        + `(planned replacement ${ctx.plannedReplacement}). Net book value INR ${ctx.bookValue.toLocaleString('en-US')}.`;
    }
  }

  /** Lifecycle information of the selected registered assets. */
  get lifecycleContexts(): LifecycleContext[] {
    return this.chosen.map((a) => this.lifecycle.get(a.tag)).filter((c): c is LifecycleContext => !!c);
  }

  /** Cancel / Back: return to Asset Lifecycle when the request came from there. */
  private leave(): void {
    if (this.fromLifecycle) this.router.navigate(['/assets/lifecycle'], { queryParams: { tag: this.handoffTag || null } });
    else this.router.navigate(['/assets/disposal']);
  }

  onFilter(): void {
    this.page = 0;
  }

  resetFilters(): void {
    this.assetSearch = this.categoryFilter = this.locationFilter = this.conditionFilter = this.manufacturerFilter = '';
    this.statusFilter = 'Active';
    this.minValue = this.maxValue = null;
    this.onFilter();
  }

  sortBy(key: SortKey): void {
    if (this.sortKey === key) this.sortDir = this.sortDir === 1 ? -1 : 1;
    else {
      this.sortKey = key;
      this.sortDir = 1;
    }
  }

  setListTab(tab: 'all' | 'selected'): void {
    this.listTab = tab;
    this.onFilter();
  }

  clearAssets(): void {
    this.included.clear();
    this.onFilter();
  }

  removeAsset(a: CandidateAsset): void {
    this.included.delete(a.tag);
    this.page = Math.min(this.page, this.pageCount - 1);
  }

  /** Selects the register assets whose tags are listed and reports any that weren't found. */
  private selectTags(tags: string[]): void {
    const wanted = new Set(tags.map((t) => t.trim().toUpperCase()).filter(Boolean));
    // Registered assets (asset master) join the list when their tag is entered
    wanted.forEach((t) => this.pool.some((a) => a.tag === t) || this.addRegistered(t));
    const found = this.pool.filter((a) => wanted.has(a.tag));
    found.forEach((a) => this.select(a.tag));
    const missing = wanted.size - found.length;
    this.showToast(`${found.length} asset${found.length === 1 ? '' : 's'} selected${missing ? `, ${missing} tag${missing === 1 ? '' : 's'} not found` : ''}.`);
  }

  // Add by Tag dialog

  openTagDialog(): void {
    this.tagText = '';
    this.tagDialog = true;
  }

  confirmTags(): void {
    this.selectTags(this.tagText.split(/[\s,;]+/));
    this.tagDialog = false;
  }

  /** Reads asset tags from the column named "Asset Tag" (or the first column) of the sheet. */
  importExcel(input: HTMLInputElement): void {
    const file = input.files?.[0];
    input.value = '';
    if (!file) return;
    file.arrayBuffer().then((buf) => {
      const book = XLSX.read(buf);
      const rows = XLSX.utils.sheet_to_json<Record<string, unknown>>(book.Sheets[book.SheetNames[0]]);
      this.selectTags(rows.map((r) => String(r['Asset Tag'] ?? r['Tag'] ?? Object.values(r)[0] ?? '')));
    });
  }

  // ===== Approvers =====

  approverOf(name: string): Approver | null {
    return APPROVERS.find((a) => a.name === name) ?? null;
  }

  initials(name: string): string {
    return name.split(' ').filter(Boolean).map((w) => w[0]).slice(0, 2).join('').toUpperCase();
  }

  /** Approvers not already used on another level, plus the row's own. */
  approverOptions(row: ApprovalStep): Approver[] {
    return APPROVERS.filter((a) => a.name === row.approver || !this.approvals.some((r) => r.approver === a.name));
  }

  addApprover(): void {
    const free = APPROVERS.find((a) => !this.approvals.some((r) => r.approver === a.name));
    this.approvals.push({ level: `Approval Level ${this.approvals.length + 1}`, approver: free?.name ?? '', type: 'Mandatory' });
  }

  removeApprover(i: number): void {
    this.approvals.splice(i, 1);
  }

  moveApprover(from: number, to: number): void {
    if (to < 0 || to >= this.approvals.length || from === to) return;
    const [row] = this.approvals.splice(from, 1);
    this.approvals.splice(to, 0, row);
  }

  onRowDrop(event: DragEvent, to: number): void {
    event.preventDefault();
    if (this.dragRow !== null) this.moveApprover(this.dragRow, to);
    this.dragRow = null;
  }

  // ===== Attachments =====

  addFiles(list: FileList | null | undefined): void {
    const tooBig = Array.from(list ?? []).filter((f) => f.size > 10 * 1024 * 1024);
    for (const f of Array.from(list ?? [])) {
      if (f.size <= 10 * 1024 * 1024) this.files.push({ name: f.name, size: f.size, added: nowStamp(), by: CURRENT_USER, description: '' });
    }
    if (tooBig.length) this.showToast(`${tooBig.map((f) => f.name).join(', ')} is over 10 MB and was skipped.`);
  }

  onDrop(event: DragEvent): void {
    event.preventDefault();
    this.dragging = false;
    this.addFiles(event.dataTransfer?.files);
  }

  removeFile(f: PendingFile): void {
    this.files = this.files.filter((x) => x !== f);
  }

  fileSize(bytes: number): string {
    if (bytes >= 1024 * 1024) return `${(bytes / 1024 / 1024).toFixed(1)} MB`;
    return `${Math.max(1, Math.round(bytes / 1024))} KB`;
  }

  ext(name: string): string {
    return name.split('.').pop()?.toLowerCase() ?? '';
  }

  fileIcon(name: string) {
    const e = this.ext(name);
    if (e === 'pdf' || e === 'doc' || e === 'docx') return FileText;
    if (e === 'xls' || e === 'xlsx' || e === 'csv') return FileSpreadsheet;
    return Image;
  }

  // ===== Valuation, pre-disposal checks and post-disposal actions (review 4.17) =====

  /** Current book value of an asset (Financial / ERP): net book value for registered assets, otherwise the register's figure. */
  bookValueOf(a: CandidateAsset): number {
    return this.lifecycle.get(a.tag)?.bookValue ?? Math.round(a.value * 1.25);
  }

  get totalBookValue(): number {
    return this.chosen.reduce((n, a) => n + this.bookValueOf(a), 0);
  }

  /** Disposal cost: entered, or the method's typical cost. */
  get effectiveCost(): number {
    return this.disposalCost ?? defaultCost(this.method, this.totalValue);
  }

  /** Disposal value − disposal cost − book value (positive = gain). */
  get gainLoss(): number {
    return this.totalValue - this.effectiveCost - this.totalBookValue;
  }

  /** Final approver of the chain (the request's Approver). */
  get finalApprover(): string {
    return this.approvals[this.approvals.length - 1]?.approver ?? '';
  }

  get evidenceDoc(): string {
    return METHOD_EVIDENCE[this.method].replace(/_/g, ' ');
  }

  /** The 7 pre-disposal checks of one selected asset (registered assets read their owner modules; demo assets use the register). */
  checksFor(a: CandidateAsset): PreCheck[] {
    const registered = findAsset(a.tag);
    if (registered && this.lifecycle.has(a.tag)) return preDisposalChecklist(registered);
    const it = a.category === 'IT Equipment' || a.category === 'Networking';
    const blocked: Partial<Record<PreCheckKey, string>> = {};
    if (/under repair/i.test(a.condition)) blocked.wo = 'Open repair work order in Maintenance';
    if (a.status === 'Active') blocked.custody = `In use at ${a.locationDetail}; return to store (Movement & Custody)`;
    if (/^(SR|SW)-/.test(a.tag)) blocked.deps = 'Critical dependency: downstream assets connected (Relationships)';
    if (/^(SR|PC)-/.test(a.tag)) blocked.components = 'Installed drives / memory to detach or dispose with the parent';
    if (it) blocked.compliance = 'Data wipe certificate (NIST 800-88) required before execution';
    const pass: Record<PreCheckKey, string> = {
      wo: 'No open work orders', custody: 'In store; no assignment or custody', deps: 'No critical dependencies', components: 'No installed components',
      compliance: 'No regulatory hold', financial: `Book value INR ${this.bookValueOf(a).toLocaleString('en-IN')} confirmed in ERP`, tags: 'RFID tag to be released at closure',
    };
    return PRE_CHECKS.map((c) => (blocked[c.key] ? { ...c, state: 'blocked' as const, detail: blocked[c.key]! } : { ...c, state: 'pass' as const, detail: pass[c.key] }));
  }

  /** Checks of every selected asset, grouped per asset. */
  get checkGroups(): { asset: CandidateAsset; checks: PreCheck[]; blocked: number }[] {
    return this.chosen.map((asset) => {
      const checks = this.checksFor(asset);
      return { asset, checks, blocked: checks.filter((c) => c.state === 'blocked').length };
    });
  }

  get blockedChecks(): number {
    return this.checkGroups.reduce((n, g) => n + g.blocked, 0);
  }

  /** What closure triggers in other modules. */
  readonly postDisposal = [
    { label: 'Lifecycle marked Disposed', owner: 'Asset Lifecycle', text: 'Pending Disposal → Disposed; the asset record is locked and kept in history' },
    { label: 'Financial write-off posted', owner: 'Financial / ERP', text: 'Book value written off; disposal value and cost posted (gain / loss)' },
    { label: 'Trackers & tags released', owner: 'Tracking & IoT', text: 'RFID / BLE / GPS allocations released for reuse' },
    { label: 'Evidence preserved', owner: 'Audit & Compliance', text: 'Certificates & evidence archived read-only' },
  ];

  readonly dataSources = [
    { code: 'FE', label: 'Frontend Input' },
    { code: 'LM', label: 'Linked Master' },
    { code: 'BE', label: 'Backend Processing' },
    { code: 'FD', label: 'Field Device' },
    { code: 'EXT', label: 'External Integration' },
  ];

  readonly workflowStages = DISPOSAL_STAGES;

  // ===== Summary =====

  /** Asset shown in the side card: the first one included. */
  get featured(): CandidateAsset | null {
    return this.chosen[0] ?? null;
  }

  imageOf(a: CandidateAsset): string | null {
    return DISPOSAL_IMAGES[a.category] ?? null;
  }

  get totalValue(): number {
    return this.chosen.reduce((n, a) => n + a.value, 0);
  }

  conditionClass(c: string): string {
    if (/end of life|damaged|under repair|poor/i.test(c)) return 'cond cond--bad';
    return /good/i.test(c) ? 'cond cond--good' : 'cond cond--warn';
  }

  // ===== Save =====

  saveDraft(): void {
    if (!this.title.trim()) {
      this.step = 1;
      this.error = 'Enter the request title before saving a draft.';
      return;
    }
    // A draft is an active request too
    const active = this.activeRequestError();
    if (active) {
      this.step = 2;
      this.error = active;
      return;
    }
    this.save('Draft');
  }

  submit(): void {
    for (let s = 1; s < STEPS.length; s++) {
      const err = this.stepError(s);
      if (err) {
        this.step = s;
        this.error = err;
        return;
      }
    }
    this.save('Pending');
  }

  /** Blocked checks across the selected assets, carried to the request's Dependency Check step. */
  private blockedMap(): Partial<Record<PreCheckKey, string>> {
    const out: Partial<Record<PreCheckKey, string>> = {};
    for (const g of this.checkGroups) {
      for (const c of g.checks) if (c.state === 'blocked') out[c.key] = (out[c.key] ? out[c.key] + '; ' : '') + `${g.asset.tag}: ${c.detail}`;
    }
    return out;
  }

  private save(status: DisposalStatus): void {
    const first = this.chosen[0];
    const items: DisposalItem[] = this.chosen.map(({ assetName, tag, category, model, serial, location, condition, value }) => ({
      assetName, tag, category, model, serial, location, condition, value,
    }));
    const created: DisposalRequest = {
      id: DISPOSALS.reduce((n, r) => Math.max(n, r.id), 0) + 1,
      reference: nextDisposalReference(DISPOSALS),
      assetName: this.title.trim(),
      tag: first ? first.tag + (items.length > 1 ? ` +${items.length - 1}` : '') : '-',
      category: this.category || first?.category || '-',
      location: first?.location ?? '-',
      locationDetail: first?.locationDetail ?? '-',
      method: this.method,
      status,
      stage: status === 'Draft' ? 'Disposal Request' : 'Technical Assessment',
      requested: `${this.requestDate}T${nowStamp().slice(11)}`,
      requestedBy: this.requestedBy,
      reason: this.reason,
      serial: first?.serial ?? '',
      model: first?.model ?? '',
      manufacturer: first?.manufacturer ?? '',
      value: this.totalValue,
      cost: this.effectiveCost,
      bookValue: this.totalBookValue,
      approver: this.finalApprover,
      vendor: this.vendor,
      disposalDate: this.expectedDate,
      blocked: this.blockedMap(),
      attachments: this.files.map(({ name, size, added }) => ({ name, size, added })),
      notes: [this.justification, this.instructions, this.remarks]
        .map((t) => t.trim())
        .filter(Boolean)
        .map((text) => ({ text, by: this.requestedBy, at: nowStamp() })),
      items,
    };
    DISPOSALS.unshift(created);
    syncWithDisposal();
    this.router.navigate(['/assets/disposal']);
  }

  // ===== Keys =====

  @HostListener('document:keydown.escape')
  onEscape(): void {
    this.tagDialog = false;
  }

  private showToast(message: string): void {
    this.toast = message;
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => (this.toast = ''), 4000);
  }
}
