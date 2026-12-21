import { Component, HostListener, OnDestroy, effect, inject, untracked } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterModule } from '@angular/router';
import {
  LucideAngularModule,
  ArrowRight,
  ChevronLeft,
  ChevronRight,
  CircleCheck,
  Database,
  EllipsisVertical,
  Eye,
  Filter,
  GitMerge,
  History,
  Info,
  Link2,
  Lock,
  Pencil,
  RefreshCw,
  Search,
  Settings,
  ShieldAlert,
  ShieldCheck,
  Sparkles,
  Star,
  TriangleAlert,
  CircleDot,
  X,
} from 'lucide-angular';
import { ASSET_RECORDS, ASSET_TYPE_ICONS, AssetIconKey, AssetRecord, AssetStatus, SiteScopeService, assetLocation } from 'shared-ui';
import { DEDUP_DATA } from './dedup.data';
import { Comparable, CriterionResult, DEFAULT_RULES, DedupRules, MATCH_FIELDS, MatchField, confidence, matchBreakdown, matchScore } from './dedup-match';

type Confidence = 'High' | 'Medium' | 'Low';
type MergeField =
  | 'name' | 'type' | 'manufacturer' | 'model' | 'serialNumber' | 'erpRef' | 'rfid' | 'category' | 'location' | 'status'
  | 'purchaseDate' | 'supplier' | 'value';
/** Data source codes (review "Common rules"): Frontend, Linked Master, Backend, Field Device, External integration. */
type DataSource = 'FE' | 'LM' | 'BE' | 'FD' | 'EXT';

/** Purchase and audit details not held in the asset register. */
interface AssetExtras {
  serialNumber: string;
  /** ERP / finance fixed-asset number. */
  erpRef: string;
  /** RFID EPC / unique tag ID (Tag Management). */
  rfid: string;
  /** Model from the Model Master, when it differs from the register copy. */
  model?: string;
  purchaseDate: string;
  supplier: string;
  value: number;
  lastModified: string;
  modifiedBy: string;
}

/** A record from another source (legacy import, finance register...) that may duplicate a register asset. */
interface CandidateRecord extends AssetExtras {
  tag: string;
  name: string;
  type: string;
  manufacturer: string;
  model: string;
  category: string;
  location: string;
  status: string;
  source: string;
}

/** One record as compared and merged on this page. */
interface DedupRecord extends Comparable {
  tag: string;
  type: string;
  purchaseDate: string;
  supplier: string;
  value: number;
  lastModified: string;
  modifiedBy: string;
  /** 'Asset List' for register assets, otherwise where the record came from. */
  source: string;
  inRegister: boolean;
  image: string;
  icon: AssetIconKey;
}

interface Member {
  rec: DedupRecord;
  score: number;
}

interface DuplicateGroup {
  primary: DedupRecord;
  members: Member[];
  maxScore: number;
}

interface MergeLog {
  primary: string;
  merged: string[];
  notes: string;
  at: string;
  by: string;
  /** Authorized approver of the merge. */
  approvedBy: string;
  /** History re-linked from the merged records to the kept one (History Preservation). */
  preserved: { label: string; count: number }[];
}

/** Linked history that a merge must keep: re-linked from the merged records to the kept asset, never deleted. */
interface ImpactItem {
  key: string;
  label: string;
  /** Module that owns the data (Assets only re-points the asset reference). */
  owner: string;
  /** Upper bound of the sample counts. */
  max: number;
}

interface ImpactRow extends ImpactItem {
  onDuplicates: number;
  onPrimary: number;
}

const IMPACT_ITEMS: ImpactItem[] = [
  { key: 'wo', label: 'Maintenance Work Orders', owner: 'Maintenance', max: 14 },
  { key: 'insp', label: 'Inspection History', owner: 'Inspection', max: 8 },
  { key: 'loc', label: 'Location History', owner: 'Location Engine', max: 6 },
  { key: 'asg', label: 'Assignment History', owner: 'Movement & Custody', max: 5 },
  { key: 'dev', label: 'Device Mappings', owner: 'Tracking & IoT', max: 2 },
  { key: 'doc', label: 'Documents & Images', owner: 'Assets', max: 9 },
  { key: 'fin', label: 'Financial Records', owner: 'Financial / ERP', max: 6 },
  { key: 'cmp', label: 'Components', owner: 'Asset Components', max: 4 },
  { key: 'rel', label: 'Asset Relationships', owner: 'Asset Relationships', max: 3 },
  { key: 'aud', label: 'Audit History', owner: 'Audit & Verification', max: 12 },
  { key: 'erp', label: 'ERP References', owner: 'ERP integration', max: 1 },
];

/** Steps of a merge (review 4.19). */
const WORKFLOW = [
  'Duplicate Detection', 'Side-by-Side Comparison', 'Field Conflict Resolution', 'Impact Preview', 'Authorized Approval', 'Merge', 'History Preservation',
];

/** People allowed to approve a merge (sample). */
const APPROVERS = ['Isha Verma (Asset Data Steward)', 'Sanjay Patil (Asset Manager)'];

/** Small stable number from text, for sample counts. */
function hash(text: string): number {
  let h = 2166136261;
  for (let i = 0; i < text.length; i++) h = Math.imul(h ^ text.charCodeAt(i), 16777619);
  return h >>> 0;
}

const CURRENT_USER = 'Demo Admin';
const MERGE_FIELDS: { key: MergeField; label: string; src: DataSource }[] = [
  { key: 'name', label: 'Asset Name', src: 'FE' },
  { key: 'type', label: 'Asset Type', src: 'LM' },
  { key: 'manufacturer', label: 'Manufacturer', src: 'LM' },
  { key: 'model', label: 'Model', src: 'LM' },
  { key: 'serialNumber', label: 'Serial Number', src: 'FE' },
  { key: 'erpRef', label: 'ERP Asset Reference', src: 'EXT' },
  { key: 'rfid', label: 'RFID / Unique Tag ID', src: 'FD' },
  { key: 'category', label: 'Category', src: 'LM' },
  { key: 'location', label: 'Location', src: 'LM' },
  { key: 'status', label: 'Status', src: 'BE' },
  { key: 'purchaseDate', label: 'Purchase Date', src: 'FE' },
  { key: 'supplier', label: 'Supplier', src: 'LM' },
  { key: 'value', label: 'Asset Value', src: 'EXT' },
];
const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];

/** DEMO MODE: sample records and merge state kept in memory until the Assets API is wired up. */
const DATA = DEDUP_DATA as { extras: Record<string, AssetExtras>; candidates: CandidateRecord[] };
const EXTRAS: Record<string, AssetExtras> = structuredClone(DATA.extras);
let POOL: CandidateRecord[] = structuredClone(DATA.candidates);
let RULES: DedupRules = { ...DEFAULT_RULES, fields: [...DEFAULT_RULES.fields], weights: { ...DEFAULT_RULES.weights } };
/** Pairs marked "not a duplicate" ("TAG-A|TAG-B", sorted). */
const DISMISSED = new Set<string>();
const MERGE_LOG: MergeLog[] = [];

const pad = (n: number) => String(n).padStart(2, '0');
const pairKey = (a: string, b: string) => [a, b].sort().join('|');

function nowLocal(): string {
  const d = new Date();
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`;
}

/** yyyy-mm-dd or dd/mm/yyyy → yyyy-mm-dd ('' when neither). */
function isoDate(v: string): string {
  if (/^\d{4}-\d{2}-\d{2}/.test(v)) return v.slice(0, 10);
  const m = /^(\d{1,2})[/.-](\d{1,2})[/.-](\d{4})$/.exec(v);
  return m ? `${m[3]}-${pad(Number(m[2]))}-${pad(Number(m[1]))}` : '';
}

function registerRecord(a: AssetRecord): DedupRecord {
  const x = EXTRAS[a.tag];
  return {
    tag: a.tag, name: a.name, type: a.type, manufacturer: a.manufacturer, model: x?.model || a.model, serialNumber: x?.serialNumber ?? a.serialNumber ?? '',
    erpRef: x?.erpRef ?? '', rfid: x?.rfid ?? '',
    category: a.category, location: assetLocation(a), status: a.status, purchaseDate: x?.purchaseDate ?? a.purchaseDate ?? '',
    supplier: x?.supplier ?? '', value: x?.value ?? 0, lastModified: x?.lastModified ?? '', modifiedBy: x?.modifiedBy ?? '',
    source: 'Asset List', inRegister: true, image: a.image, icon: a.icon,
  };
}

function candidateRecord(c: CandidateRecord): DedupRecord {
  // Shown with the picture of a register asset of the same type
  const like = ASSET_RECORDS.find((a) => a.type === c.type) ?? ASSET_RECORDS.find((a) => a.category === c.category);
  return { ...c, erpRef: c.erpRef || '', rfid: c.rfid || '', inRegister: false, image: like?.image ?? '', icon: like?.icon ?? 'transformer' };
}

/**
 * Groups possible duplicates. Each record joins the group of the register asset it matches best;
 * register assets are never chained to each other through a third record.
 */
function findGroups(rules: DedupRules): DuplicateGroup[] {
  const active = (r: DedupRecord) => rules.includeInactive || r.status !== 'Disposed';
  const register = ASSET_RECORDS.map(registerRecord).filter(active);
  const pool = POOL.map(candidateRecord).filter(active);
  const score = (a: DedupRecord, b: DedupRecord) => (DISMISSED.has(pairKey(a.tag, b.tag)) ? 0 : matchScore(a, b, rules));
  const groups = new Map<string, DuplicateGroup>();
  const member = new Set<string>();
  const join = (primary: DedupRecord, rec: DedupRecord, s: number) => {
    let g = groups.get(primary.tag);
    if (!g) groups.set(primary.tag, (g = { primary, members: [], maxScore: 0 }));
    g.members.push({ rec, score: s });
    g.maxScore = Math.max(g.maxScore, s);
    member.add(rec.tag);
  };

  // 1. Records from other sources join their best-matching register asset
  const unplaced: DedupRecord[] = [];
  for (const c of pool) {
    let best: DedupRecord | null = null;
    let bestScore = 0;
    for (const r of register) {
      const s = score(c, r);
      if (s >= rules.low && s > bestScore) [best, bestScore] = [r, s];
    }
    if (best) join(best, c, bestScore);
    else unplaced.push(c);
  }
  // 2. Duplicates within the register: the older asset (lower id) is kept
  for (let i = 0; i < register.length; i++) {
    for (let j = i + 1; j < register.length; j++) {
      const [a, b] = [register[i], register[j]];
      if (member.has(a.tag) || member.has(b.tag) || groups.has(b.tag)) continue;
      const s = score(a, b);
      if (s >= rules.low) join(a, b, s);
    }
  }
  // 3. Records that match only each other: the first one is kept
  for (let i = 0; i < unplaced.length; i++) {
    const a = unplaced[i];
    if (member.has(a.tag)) continue;
    for (let j = i + 1; j < unplaced.length; j++) {
      const b = unplaced[j];
      if (member.has(b.tag) || groups.has(b.tag)) continue;
      const s = score(a, b);
      if (s >= rules.low) join(a, b, s);
    }
  }
  for (const g of groups.values()) g.members.sort((x, y) => y.score - x.score);
  return [...groups.values()].sort((x, y) => y.maxScore - x.maxScore);
}

@Component({
  selector: 'app-asset-merge',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterModule, LucideAngularModule, ExportMenu],
  templateUrl: './asset-merge.html',
  // Split to keep each stylesheet under the anyComponentStyle budget
  styleUrls: ['./asset-merge.css', './asset-merge-panels.css', './asset-merge-ext.css'],
})
export class AssetMerge implements OnDestroy {
  readonly icons = {
    ArrowRight, ChevronLeft, ChevronRight, CircleDot, Database, EllipsisVertical, Eye, Filter, GitMerge, Info, Link2, Pencil, RefreshCw,
    Search, Settings, ShieldAlert, Star, TriangleAlert, X, CircleCheck, History, Lock, ShieldCheck, Sparkles,
  };
  readonly workflow = WORKFLOW;
  readonly approvers = APPROVERS;
  readonly dataSources: { code: DataSource; label: string }[] = [
    { code: 'FE', label: 'Frontend Input' },
    { code: 'LM', label: 'Linked Master' },
    { code: 'BE', label: 'Backend Processing' },
    { code: 'FD', label: 'Field Device' },
    { code: 'EXT', label: 'External Integration' },
  ];
  readonly typeIcons = ASSET_TYPE_ICONS;
  readonly mergeFields = MERGE_FIELDS;
  readonly matchFields = MATCH_FIELDS;
  readonly pageSizes = [5, 10, 20];

  rules: DedupRules = RULES;
  groups: DuplicateGroup[] = findGroups(RULES);
  scanning = false;
  lastScan = nowLocal();

  // ===== Table =====
  level: Confidence | '' = '';
  search = '';
  categoryFilter = '';
  siteFilter = '';
  statusFilter = '';
  pageSize = 5;
  page = 1;
  readonly checked = new Set<string>();
  tableMenuOpen = false;
  rowMenuTag: string | null = null;

  // ===== Merge panel =====
  /** Group under review (its primary tag when the review started). */
  reviewKey: string | null = null;
  primaryTag = '';
  /** Records taking part in the merge (primary first). */
  mergeTags: string[] = [];
  /** Which record each merged value comes from. */
  choice: Partial<Record<MergeField, string>> = {};
  notes = '';
  confirmOpen = false;

  // ===== Merge workflow (Detection → … → History Preservation) =====
  /** Current workflow step (index into WORKFLOW); 1 = Side-by-Side Comparison once a group is under review. */
  wf = 1;
  /** Furthest step reached, so earlier steps can be revisited. */
  wfReach = 1;
  /** Conflicting fields the user has decided. */
  resolved = new Set<MergeField>();
  approver = '';
  approvalNote = '';
  approved = false;
  /** Last merge done on this page, shown as the History Preservation result. */
  lastMerge: MergeLog | null = null;

  // ===== Rules dialog =====
  rulesForm: DedupRules | null = null;
  rulesError = '';

  toast = '';
  /** Dismissals made by the last "Not a Duplicate", offered as Undo on the toast. */
  undoIds: string[] = [];
  private toastTimer?: ReturnType<typeof setTimeout>;
  private scanTimer?: ReturnType<typeof setTimeout>;
  /** Site chosen in the header */
  private readonly siteScope = inject(SiteScopeService);

  constructor() {
    if (this.groups.length) this.review(this.groups[0]);
    // New header site: back to the first page, and the merge panel moves off a group outside it
    effect(() => {
      this.siteScope.selected();
      untracked(() => {
        this.page = 1;
        const groups = this.siteGroups;
        if (!groups.some((g) => g.primary.tag === this.reviewKey)) {
          if (groups.length) this.review(groups[0]);
          else this.reviewKey = null;
        }
      });
    });
  }

  ngOnDestroy(): void {
    clearTimeout(this.toastTimer);
    clearTimeout(this.scanTimer);
  }

  // ===== KPIs =====

  confidenceOf(score: number): Confidence | null {
    return confidence(score, this.rules);
  }

  get allMembers(): Member[] {
    return this.siteGroups.flatMap((g) => g.members);
  }

  memberCount(level: Confidence): number {
    return this.allMembers.filter((m) => this.confidenceOf(m.score) === level).length;
  }

  groupCount(level: Confidence | ''): number {
    return level ? this.siteGroups.filter((g) => this.confidenceOf(g.maxScore) === level).length : this.siteGroups.length;
  }

  get matchFieldLabels(): string {
    return MATCH_FIELDS.filter((f) => this.rules.fields.includes(f.key)).map((f) => f.label).join(', ');
  }

  /** Enabled matching criteria with their weight and share of the total (for the settings card). */
  get criteria(): { label: string; weight: number; share: number; identifier: boolean }[] {
    const on = MATCH_FIELDS.filter((f) => this.rules.fields.includes(f.key));
    const total = on.reduce((t, f) => t + (this.rules.weights[f.key] ?? 0), 0) || 1;
    return on.map((f) => ({ label: f.label, weight: this.rules.weights[f.key] ?? 0, share: Math.round(((this.rules.weights[f.key] ?? 0) / total) * 100), identifier: f.identifier }));
  }

  // ----- Counting rules (review §11: records vs pairs vs groups) -----
  /** Duplicate groups: one primary (kept) record and its potential duplicates. */
  get groupTotal(): number {
    return this.siteGroups.length;
  }

  /** Duplicate pairs: each potential duplicate compared with its group's primary (= potential duplicate records). */
  get pairTotal(): number {
    return this.allMembers.length;
  }

  /** Records involved: primaries + duplicates (each record is counted once). */
  get recordTotal(): number {
    return this.groupTotal + this.pairTotal;
  }

  /** Records that would remain after merging every group (= groups). */
  get afterMergeTotal(): number {
    return this.groupTotal;
  }

  // ----- Table helpers -----
  /** Stable group number for this scan, e.g. DG-001. */
  groupId(g: DuplicateGroup): string {
    const i = this.groups.indexOf(g);
    return `DG-${String(i + 1).padStart(3, '0')}`;
  }

  breakdown(a: DedupRecord, b: DedupRecord): CriterionResult[] {
    return matchBreakdown(a, b, this.rules);
  }

  /** Criteria that matched (similarity ≥ 80%) between the primary and its best duplicate. */
  matchingFields(g: DuplicateGroup): string[] {
    const best = g.members[0];
    return best ? this.breakdown(g.primary, best.rec).filter((r) => r.sim !== null && r.sim >= 0.8).map((r) => r.label) : [];
  }

  /** Found only through fuzzy name / location similarity (no identifier matched): flagged as AI-assisted (P2). */
  aiAssisted(g: DuplicateGroup): boolean {
    const best = g.members[0];
    return !!best && this.rules.aiAssist && !this.breakdown(g.primary, best.rec).some((r) => r.identifier && r.sim === 1);
  }

  /** Production asset: a live register asset in service. Never auto-merged, whatever the score. */
  isProduction(r: DedupRecord): boolean {
    return r.inRegister && r.status !== 'Disposed' && r.status !== 'In Storage';
  }

  groupIsProduction(g: DuplicateGroup): boolean {
    return [g.primary, ...g.members.map((m) => m.rec)].some((r) => this.isProduction(r));
  }

  /** Merge Status of a group (Pending Review, In Review, Awaiting Approval, Approved, Auto-merge Eligible). */
  mergeStatus(g: DuplicateGroup): string {
    if (g.primary.tag === this.reviewKey) {
      if (this.approved) return 'Approved';
      if (this.wf >= 4) return 'Awaiting Approval';
      return 'In Review';
    }
    if (this.rules.autoMerge && !this.groupIsProduction(g) && this.confidenceOf(g.maxScore) === 'High') return 'Auto-merge Eligible';
    return 'Pending Review';
  }

  mergeStatusTone(status: string): string {
    return status === 'Approved' ? 'good' : status === 'Pending Review' ? 'muted' : 'warn';
  }

  /** Deterministic sample "Internal Asset ID (UUID)" for a tag (the permanent id behind the visible Asset Tag). */
  internalId(tag: string): string {
    const h = (n: number) => hash(tag + n).toString(16).padStart(8, '0');
    const a = h(1) + h(2) + h(3) + h(4);
    return `${a.slice(0, 8)}-${a.slice(8, 12)}-4${a.slice(13, 16)}-a${a.slice(17, 20)}-${a.slice(20, 32)}`;
  }

  scan(): void {
    if (this.scanning) return;
    this.scanning = true;
    this.scanTimer = setTimeout(() => {
      this.rescan();
      this.scanning = false;
      const n = this.allMembers.length;
      this.showToast(n ? `Scan complete: ${n} potential duplicate${n > 1 ? 's' : ''} in ${this.groups.length} group${this.groups.length > 1 ? 's' : ''}.` : 'Scan complete: no duplicates found.');
    }, 700);
  }

  private rescan(): void {
    this.groups = findGroups(this.rules);
    this.lastScan = nowLocal();
    const keep = this.groups.find((g) => g.primary.tag === this.reviewKey);
    if (keep) this.review(keep);
    else if (this.groups.length) this.review(this.groups[0]);
    else this.reviewKey = null;
    this.page = Math.min(this.page, this.pageCount);
    [...this.checked].forEach((t) => !this.groups.some((g) => g.primary.tag === t) && this.checked.delete(t));
  }

  // ===== Table =====

  /** Duplicate groups whose primary record is at the header site. */
  get siteGroups(): DuplicateGroup[] {
    return this.groups.filter((g) => !this.locationSite(g.primary.location) || this.siteScope.matches(this.locationSite(g.primary.location)));
  }

  locationSite(location: string): string {
    return location.split(' - ')[0];
  }

  get categories(): string[] {
    return [...new Set(this.groups.map((g) => g.primary.category))].sort();
  }

  get sites(): string[] {
    return [...new Set(this.groups.map((g) => this.locationSite(g.primary.location)))].sort();
  }

  get statuses(): string[] {
    return [...new Set(this.groups.map((g) => g.primary.status))].sort();
  }

  get filtered(): DuplicateGroup[] {
    const q = this.search.trim().toLowerCase();
    return this.siteGroups.filter(
      (g) =>
        (!this.level || this.confidenceOf(g.maxScore) === this.level) &&
        (!this.categoryFilter || g.primary.category === this.categoryFilter) &&
        (!this.siteFilter || this.locationSite(g.primary.location) === this.siteFilter) &&
        (!this.statusFilter || g.primary.status === this.statusFilter) &&
        (!q || [g.primary, ...g.members.map((m) => m.rec)].some((r) => `${r.tag} ${r.name} ${r.serialNumber} ${r.model}`.toLowerCase().includes(q))),
    );
  }

  get pageCount(): number {
    return Math.max(1, Math.ceil(this.filtered.length / this.pageSize));
  }

  get safePage(): number {
    return Math.min(this.page, this.pageCount);
  }

  get pageNumbers(): number[] {
    return Array.from({ length: this.pageCount }, (_, i) => i + 1);
  }

  get pageRows(): DuplicateGroup[] {
    const start = (this.safePage - 1) * this.pageSize;
    return this.filtered.slice(start, start + this.pageSize);
  }

  get rangeLabel(): string {
    const total = this.filtered.length;
    if (!total) return 'No records';
    const start = (this.safePage - 1) * this.pageSize + 1;
    return `Showing ${start} - ${Math.min(start + this.pageSize - 1, total)} of ${total} records`;
  }

  rowNumber(i: number): number {
    return (this.safePage - 1) * this.pageSize + i + 1;
  }

  goToPage(p: number): void {
    this.page = Math.min(Math.max(1, p), this.pageCount);
  }

  setLevel(level: Confidence | ''): void {
    this.level = level;
    this.page = 1;
  }

  onFilterChange(): void {
    this.page = 1;
  }

  scoreTone(score: number): string {
    const c = this.confidenceOf(score);
    return c === 'High' ? 'high' : c === 'Medium' ? 'medium' : 'low';
  }

  get allPageChecked(): boolean {
    return this.pageRows.length > 0 && this.pageRows.every((g) => this.checked.has(g.primary.tag));
  }

  toggleAll(on: boolean): void {
    this.pageRows.forEach((g) => (on ? this.checked.add(g.primary.tag) : this.checked.delete(g.primary.tag)));
  }

  toggleRow(tag: string, on: boolean): void {
    if (on) this.checked.add(tag);
    else this.checked.delete(tag);
  }

  toggleTableMenu(event: Event): void {
    event.stopPropagation();
    this.rowMenuTag = null;
    this.tableMenuOpen = !this.tableMenuOpen;
  }

  toggleRowMenu(event: Event, tag: string): void {
    event.stopPropagation();
    this.tableMenuOpen = false;
    this.rowMenuTag = this.rowMenuTag === tag ? null : tag;
  }

  /** Marks every pair in the groups as "not a duplicate" so they stop appearing. */
  dismiss(tags: string[]): void {
    this.closeMenus();
    const groups = this.groups.filter((g) => tags.includes(g.primary.tag));
    if (!groups.length) {
      this.showToast('Select records first.');
      return;
    }
    const keys = groups.flatMap((g) => g.members.map((m) => pairKey(g.primary.tag, m.rec.tag))).filter((k) => !DISMISSED.has(k));
    keys.forEach((k) => DISMISSED.add(k));
    tags.forEach((t) => this.checked.delete(t));
    this.rescan();
    this.showToast(groups.length === 1 ? `${groups[0].primary.tag} marked as not a duplicate.` : `${groups.length} groups marked as not duplicates.`, keys);
  }

  dismissSelected(): void {
    this.dismiss([...this.checked]);
  }

  /** Undo on the toast: deletes the dismissals just made, so the groups show again. */
  undoDismiss(): void {
    const keys = this.undoIds;
    if (!keys.length) return;
    this.undoIds = [];
    keys.forEach((k) => DISMISSED.delete(k));
    this.rescan();
    this.showToast('Dismissal undone.');
  }

  exportCsv(): void {
    this.closeMenus();
    const rows = [['Potential Duplicate Group', 'Primary Asset ID', 'Primary Asset Name', 'Duplicate Asset ID', 'Duplicate Asset Name', 'Source', 'Match Score', 'Confidence', 'Matching Fields', 'Merge Status']];
    for (const g of this.filtered)
      for (const m of g.members) {
        const matched = this.breakdown(g.primary, m.rec).filter((r) => r.sim !== null && r.sim >= 0.8).map((r) => r.label).join('; ');
        rows.push([this.groupId(g), g.primary.tag, g.primary.name, m.rec.tag, m.rec.name, m.rec.source, String(m.score), this.confidenceOf(m.score) ?? '', matched, this.mergeStatus(g)]);
      }
    const csv = rows.map((r) => r.map((v) => `"${v.replace(/"/g, '""')}"`).join(',')).join('\r\n');
    const url = URL.createObjectURL(new Blob([csv], { type: 'text/csv' }));
    const a = document.createElement('a');
    a.href = url;
    a.download = 'duplicate-assets.csv';
    a.click();
    URL.revokeObjectURL(url);
  }

  exportRequest = (): ExportRequest => ({
    title: 'Duplicate Assets',
    fileBase: 'duplicate-assets',
    columns: [
      { label: 'Primary Asset ID', key: 'pt' }, { label: 'Primary Asset Name', key: 'pn', width: 2 }, { label: 'Duplicate Asset ID', key: 'dt' },
      { label: 'Duplicate Asset Name', key: 'dn', width: 2 }, { label: 'Source', key: 'src' }, { label: 'Match Score', key: 'score', align: 'right' }, { label: 'Confidence', key: 'conf' },
    ],
    filters: { Search: this.search, Category: this.categoryFilter, Location: this.siteFilter, Status: this.statusFilter },
    rows: () =>
      this.filtered.flatMap((g) =>
        g.members.map((m) => ({ pt: g.primary.tag, pn: g.primary.name, dt: m.rec.tag, dn: m.rec.name, src: m.rec.source, score: m.score, conf: this.confidenceOf(m.score) ?? '' })),
      ),
  });

  // ===== Merge panel =====

  review(g: DuplicateGroup): void {
    this.closeMenus();
    this.reviewKey = g.primary.tag;
    this.primaryTag = g.primary.tag;
    this.mergeTags = [g.primary.tag, ...g.members.map((m) => m.rec.tag)];
    this.notes = '';
    this.resetWorkflow();
    this.resetChoices();
  }

  // ===== Merge workflow =====

  private resetWorkflow(): void {
    this.wf = this.wfReach = 1;
    this.resolved = new Set();
    this.approver = '';
    this.approvalNote = '';
    this.approved = false;
  }

  /** A change after approval needs a new approval. */
  private invalidateApproval(): void {
    if (!this.approved) return;
    this.approved = false;
    if (this.wf > 4) this.wf = 4;
    this.showToast('The merge changed after approval; approval is needed again.');
  }

  stepState(i: number): 'done' | 'current' | '' {
    if (!this.reviewGroup) return i === 0 ? 'done' : '';
    if (i === this.wf) return 'current';
    return i < this.wf || i <= this.wfReach - 1 || (i === 4 && this.approved) ? 'done' : '';
  }

  goWf(i: number): void {
    if (!this.reviewGroup || i < 1 || i > Math.min(this.wfReach, 4)) return;
    this.wf = i;
  }

  private advance(i: number): void {
    this.wf = i;
    this.wfReach = Math.max(this.wfReach, i);
  }

  /** Fields where a duplicate disagrees with the kept record. */
  get conflicts(): { key: MergeField; label: string; src: DataSource }[] {
    return MERGE_FIELDS.filter((f) => this.cards.some((r) => this.differs(r, f.key)));
  }

  get unresolvedCount(): number {
    return this.conflicts.filter((f) => !this.resolved.has(f.key)).length;
  }

  chosenSource(f: MergeField): string {
    return this.choice[f] ?? '-';
  }

  toConflicts(): void {
    this.advance(2);
  }

  /** Keeps the current choice for every conflict not yet decided. */
  acceptConflicts(): void {
    this.resolved = new Set([...this.resolved, ...this.conflicts.map((f) => f.key)]);
  }

  toImpact(): void {
    if (this.unresolvedCount) {
      this.showToast(`Resolve ${this.unresolvedCount} field conflict${this.unresolvedCount > 1 ? 's' : ''} first (or accept the current values).`);
      return;
    }
    this.advance(3);
  }

  toApproval(): void {
    this.advance(4);
  }

  approve(): void {
    if (!this.approver) {
      this.showToast('Choose the authorized approver.');
      return;
    }
    this.approved = true;
    this.advance(5);
    this.showToast(`Merge approved by ${this.approver.split(' (')[0]}.`);
  }

  get reviewIsProduction(): boolean {
    const g = this.reviewGroup;
    return !!g && this.groupIsProduction(g);
  }

  /** Impact Preview: linked history re-linked from the merged records to the kept asset (sample counts). */
  get impactRows(): ImpactRow[] {
    const [keep, ...dups] = this.cards;
    const count = (r: DedupRecord, it: ImpactItem): number => {
      if (it.key === 'erp') return r.erpRef ? 1 : 0;
      if (it.key === 'dev') return r.rfid ? 1 : 0;
      const n = hash(r.tag + it.key) % (it.max + 1);
      // Records from other sources carry less history than live register assets
      return r.inRegister ? Math.max(it.key === 'aud' ? 1 : 0, n) : Math.floor(n / 3) + (it.key === 'aud' ? 1 : 0);
    };
    return IMPACT_ITEMS.map((it) => ({ ...it, onDuplicates: dups.reduce((t, r) => t + count(r, it), 0), onPrimary: keep ? count(keep, it) : 0 }));
  }

  get impactTotal(): number {
    return this.impactRows.reduce((t, r) => t + r.onDuplicates, 0);
  }

  openReview(g: DuplicateGroup): void {
    this.review(g);
    document.getElementById('merge-panel')?.scrollIntoView({ behavior: 'smooth', block: 'start' });
  }

  get reviewGroup(): DuplicateGroup | undefined {
    return this.groups.find((g) => g.primary.tag === this.reviewKey);
  }

  private get groupRecords(): DedupRecord[] {
    const g = this.reviewGroup;
    return g ? [g.primary, ...g.members.map((m) => m.rec)] : [];
  }

  record(tag: string): DedupRecord | undefined {
    return this.groupRecords.find((r) => r.tag === tag);
  }

  /** Cards in order: the record kept first, then the ones merged into it. */
  get cards(): DedupRecord[] {
    const recs = this.mergeTags.map((t) => this.record(t)).filter((r): r is DedupRecord => !!r);
    return [...recs.filter((r) => r.tag === this.primaryTag), ...recs.filter((r) => r.tag !== this.primaryTag)];
  }

  scoreOf(tag: string): number | null {
    return this.reviewGroup?.members.find((m) => m.rec.tag === tag)?.score ?? null;
  }

  value(rec: DedupRecord, f: MergeField): string {
    return f === 'value' ? (rec.value ? String(rec.value) : '') : rec[f];
  }

  display(rec: DedupRecord, f: MergeField): string {
    const v = this.value(rec, f);
    if (!v) return '-';
    if (f === 'value') return `INR ${Number(v).toLocaleString('en-US')}`;
    if (f === 'purchaseDate' && /^\d{4}-\d{2}-\d{2}$/.test(v)) return `${v.slice(8, 10)} ${MONTHS[Number(v.slice(5, 7)) - 1]} ${v.slice(0, 4)}`;
    return v;
  }

  /** True when a duplicate's value disagrees with the record being kept. */
  differs(rec: DedupRecord, f: MergeField): boolean {
    if (rec.tag === this.primaryTag) return false;
    const primary = this.record(this.primaryTag);
    if (!primary) return false;
    const a = this.value(rec, f);
    const b = this.value(primary, f);
    if (!a || !b) return false;
    if (f === 'purchaseDate') return isoDate(a) !== isoDate(b);
    return a.toLowerCase().replace(/[^a-z0-9]/g, '') !== b.toLowerCase().replace(/[^a-z0-9]/g, '');
  }

  /** Default values: the kept record's, filling its gaps from the duplicates. */
  resetChoices(): void {
    const choice: Partial<Record<MergeField, string>> = {};
    for (const f of MERGE_FIELDS) {
      const from = this.cards.find((r) => this.value(r, f.key));
      if (from) choice[f.key] = from.tag;
    }
    this.choice = choice;
  }

  use(rec: DedupRecord, f: MergeField): void {
    if (!this.value(rec, f)) return;
    if (this.choice[f] !== rec.tag) this.invalidateApproval();
    this.choice = { ...this.choice, [f]: rec.tag };
    this.resolved = new Set([...this.resolved, f]);
  }

  isChosen(rec: DedupRecord, f: MergeField): boolean {
    return this.choice[f] === rec.tag;
  }

  merged(f: MergeField): string {
    const rec = this.record(this.choice[f] ?? '');
    return rec ? this.display(rec, f) : '-';
  }

  makePrimary(tag: string): void {
    this.invalidateApproval();
    this.primaryTag = tag;
    this.resolved = new Set();
    this.resetChoices();
  }

  removeFromMerge(tag: string): void {
    this.invalidateApproval();
    this.mergeTags = this.mergeTags.filter((t) => t !== tag);
    for (const f of MERGE_FIELDS) if (this.choice[f.key] === tag) delete this.choice[f.key];
    this.choice = { ...this.choice };
    if (this.mergeTags.length < 2) this.showToast('Only one record is left; add records back with Cancel.');
  }

  cancelMerge(): void {
    const g = this.reviewGroup;
    if (g) this.review(g);
  }

  get mergeCount(): number {
    return this.mergeTags.length - 1;
  }

  get nowLabel(): string {
    const n = nowLocal();
    return `${this.display({ purchaseDate: n.slice(0, 10) } as DedupRecord, 'purchaseDate')} ${n.slice(11)}`;
  }

  askMerge(): void {
    if (this.mergeCount < 1) {
      this.showToast('Keep at least one duplicate in the merge.');
      return;
    }
    if (this.notes.length > 500) return;
    if (!this.approved) {
      this.showToast('An authorized approval is needed before the merge (step 5).');
      if (this.wfReach >= 4) this.wf = 4;
      return;
    }
    this.confirmOpen = true;
  }

  /** Applies the merge: the kept record takes the chosen values; the others are removed. */
  merge(): void {
    this.confirmOpen = false;
    const recs = this.cards;
    const keep = recs[0];
    const pick = (f: MergeField) => {
      const r = this.record(this.choice[f] ?? '');
      return r ? this.value(r, f) : '';
    };
    const [site, ...area] = pick('location').split(' - ');
    const removedRegister = recs.slice(1).filter((r) => r.inRegister);
    let target = ASSET_RECORDS.find((a) => a.tag === keep.tag);
    if (!target) {
      // Keeping a record from another source: it joins the register in place of the register duplicates
      const like = removedRegister[0] ? ASSET_RECORDS.find((a) => a.tag === removedRegister[0].tag) : undefined;
      target = {
        id: Math.max(0, ...ASSET_RECORDS.map((a) => a.id)) + 1, tag: keep.tag, name: '', type: '', category: '', site: '', area: '', custodian: like?.custodian ?? '',
        department: like?.department ?? '', status: 'Active', criticality: like?.criticality ?? 'Medium', manufacturer: keep.manufacturer,
        model: '', nextMaintenance: like?.nextMaintenance ?? null, icon: like?.icon ?? keep.icon, image: like?.image ?? keep.image,
      };
      ASSET_RECORDS.push(target);
    }
    Object.assign(target, {
      name: pick('name') || target.name, type: pick('type') || target.type, model: pick('model') || target.model,
      manufacturer: pick('manufacturer') || target.manufacturer,
      category: pick('category') || target.category, site: site || target.site, area: area.join(' - ') || target.area,
      status: (pick('status') as AssetStatus) || target.status,
    });
    if (pick('serialNumber')) target.serialNumber = pick('serialNumber');
    if (isoDate(pick('purchaseDate'))) target.purchaseDate = isoDate(pick('purchaseDate'));
    EXTRAS[target.tag] = {
      serialNumber: pick('serialNumber'), erpRef: pick('erpRef'), rfid: pick('rfid'), model: pick('model') || undefined,
      purchaseDate: isoDate(pick('purchaseDate')), supplier: pick('supplier'),
      value: Number(pick('value')) || 0, lastModified: nowLocal().slice(0, 10), modifiedBy: CURRENT_USER,
    };
    const preserved = this.impactRows.filter((r) => r.onDuplicates).map((r) => ({ label: r.label, count: r.onDuplicates }));
    const approvedBy = this.approver.split(' (')[0];
    const gone = new Set(recs.slice(1).map((r) => r.tag));
    for (let i = ASSET_RECORDS.length - 1; i >= 0; i--) if (gone.has(ASSET_RECORDS[i].tag)) ASSET_RECORDS.splice(i, 1);
    POOL = POOL.filter((c) => !gone.has(c.tag) && c.tag !== keep.tag);
    const entry: MergeLog = { primary: keep.tag, merged: [...gone], notes: this.notes.trim(), at: nowLocal(), by: CURRENT_USER, approvedBy, preserved };
    MERGE_LOG.unshift(entry);
    this.lastMerge = entry;
    this.reviewKey = null;
    this.rescan();
    this.showToast(`${gone.size} record${gone.size > 1 ? 's' : ''} merged into ${keep.tag}.`);
  }

  get mergeLog(): MergeLog[] {
    return MERGE_LOG;
  }

  // ===== Rules =====

  openRules(): void {
    this.closeMenus();
    this.rulesError = '';
    this.rulesForm = { ...this.rules, fields: [...this.rules.fields], weights: { ...this.rules.weights } };
  }

  toggleRuleField(f: MatchField, on: boolean): void {
    const form = this.rulesForm;
    if (!form) return;
    form.fields = on ? [...form.fields, f] : form.fields.filter((x) => x !== f);
  }

  saveRules(): void {
    const f = this.rulesForm;
    if (!f) return;
    const [high, medium, low] = [Number(f.high), Number(f.medium), Number(f.low)];
    if (!f.fields.length) {
      this.rulesError = 'Choose at least one matching field.';
      return;
    }
    const weights = { ...f.weights };
    for (const k of f.fields) weights[k] = Number(weights[k]);
    if (f.fields.some((k) => !(weights[k] >= 0 && weights[k] <= 100)) || !f.fields.some((k) => weights[k] > 0)) {
      this.rulesError = 'Weights must be between 0 and 100, with at least one above 0.';
      return;
    }
    f.weights = weights;
    if (!(high <= 100 && high > medium && medium > low && low >= 1)) {
      this.rulesError = 'Thresholds must go High > Medium > Low, between 1 and 100.';
      return;
    }
    RULES = this.rules = { ...f, high, medium, low };
    this.rulesForm = null;
    this.rescan();
    this.showToast(`Rules saved. ${this.allMembers.length} potential duplicates found.`);
  }

  // ===== Misc =====

  @HostListener('document:click')
  closeMenus(): void {
    this.tableMenuOpen = false;
    this.rowMenuTag = null;
  }

  @HostListener('document:keydown.escape')
  onEscape(): void {
    this.closeMenus();
    this.rulesForm = null;
    this.confirmOpen = false;
  }

  private showToast(message: string, undoIds: string[] = []): void {
    this.toast = message;
    this.undoIds = undoIds;
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => {
      this.toast = '';
      this.undoIds = [];
    }, undoIds.length ? 8000 : 3500);
  }
}
