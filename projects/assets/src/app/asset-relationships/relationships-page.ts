import { Component, HostListener, effect, inject, untracked } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterModule } from '@angular/router';
import * as XLSX from 'xlsx';
import {
  LucideAngularModule,
  ArrowLeftRight,
  ArrowRight,
  Boxes,
  Columns3,
  Download,
  EllipsisVertical,
  FileText,
  GitFork,
  History,
  Layers,
  List,
  Network,
  Plus,
  Search,
  ShieldAlert,
  TriangleAlert,
  Upload,
  Unplug,
  X,
  Zap,
} from 'lucide-angular';
import { SiteScopeService, findAsset } from 'shared-ui';
import { RelationshipDiagram } from './relationship-diagram';
import { RelationshipForm } from './relationship-form';
import {
  AuditEntry, CONFIRMED_FAILURES, CRITICALITIES, DATA_SOURCES, DEPENDENCY_TYPES, FailureEvent, REGISTER, RELATIONSHIPS, RELATIONSHIP_TYPES, RedundancyGroup,
  Relationship, RelationshipInput, STATUSES, assetLabel, failureOf, groupOf, impactOf, redundancyGroups, relType, saveRelationship, sentence, setActive, siteOf,
} from './relationships.data';

type Tab = 'list' | 'diagram' | 'impact' | 'redundancy' | 'history';
type ImpactMode = 'potential' | 'confirmed';
type ColumnKey = 'site' | 'criticality' | 'status' | 'from' | 'to' | 'dependency' | 'createdBy' | 'updated' | 'department' | 'owner';
type Kpi = '' | 'critical' | 'inactive';

interface HistoryRow {
  r: Relationship;
  h: AuditEntry;
}

/**
 * Asset Relationships: one place to view, create, edit and analyse the operational, functional and dependency
 * connections between registered assets (List, Diagram, Impact Analysis and History). ?asset= filters on one asset.
 */
@Component({
  selector: 'app-relationships-page',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterModule, LucideAngularModule, RelationshipDiagram, RelationshipForm],
  templateUrl: './relationships-page.html',
  styleUrls: ['../asset-location-history/location-history-overview.css', './relationships-page.css'],
})
export class RelationshipsPage {
  readonly icons = {
    ArrowLeftRight, ArrowRight, Boxes, Columns3, Download, EllipsisVertical, FileText, GitFork, History, Layers, List, Network, Plus, Search, ShieldAlert, TriangleAlert,
    Upload, Unplug, X, Zap,
  };
  readonly dataSources = DATA_SOURCES;
  readonly failures = CONFIRMED_FAILURES;
  /** Impact analysis: what-if (potential operational impact) or a confirmed equipment failure from Maintenance / IoT. */
  impactMode: ImpactMode = 'potential';
  readonly types = RELATIONSHIP_TYPES;
  readonly statuses = STATUSES;
  readonly criticalities = CRITICALITIES;
  readonly dependencies = DEPENDENCY_TYPES;
  readonly assets = REGISTER;
  readonly pageSizes = [10, 25, 50];
  readonly relType = relType;
  readonly assetLabel = assetLabel;
  readonly sentence = sentence;
  readonly siteOfRow = siteOf;
  readonly columns: { key: ColumnKey; label: string; on: boolean }[] = [
    { key: 'site', label: 'Site / Location', on: true },
    { key: 'criticality', label: 'Criticality', on: true },
    { key: 'status', label: 'Status', on: true },
    { key: 'from', label: 'Effective From', on: true },
    { key: 'to', label: 'Effective To', on: false },
    { key: 'dependency', label: 'Dependency Type', on: false },
    { key: 'createdBy', label: 'Created By', on: false },
    { key: 'updated', label: 'Last Updated', on: false },
    { key: 'department', label: 'Department', on: false },
    { key: 'owner', label: 'Owner', on: false },
  ];

  tab: Tab = 'list';
  // Filters
  search = '';
  assetFilter = '';
  typeFilter = '';
  siteFilter = '';
  criticalityFilter = '';
  statusFilter = '';
  dependencyFilter = '';
  kpi: Kpi = '';
  historyAction = '';

  pageSize = 10;
  page = 0;
  selectedId: number | null = null;
  /** Asset highlighted in the diagram. */
  focusTag = '';
  impactTag = RELATIONSHIPS[0]?.source ?? '';
  menuOpen = '';

  formOpen = false;
  editing: Relationship | null = null;
  formSource = '';
  importResult: { added: number; errors: string[] } | null = null;
  toast = '';
  private toastTimer?: ReturnType<typeof setTimeout>;
  private readonly router = inject(Router);
  /** Site chosen in the header */
  private readonly siteScope = inject(SiteScopeService);

  constructor() {
    const tag = findAsset(inject(ActivatedRoute).snapshot.queryParamMap.get('asset'))?.tag;
    if (tag) {
      this.assetFilter = tag;
      this.impactTag = tag;
      this.focusTag = tag;
    }
    // New header site: back to the first page; a selected relationship outside it is cleared
    effect(() => {
      this.siteScope.selected();
      untracked(() => {
        this.page = 0;
        if (this.selected && !this.siteRelationships.includes(this.selected)) this.selectedId = null;
      });
    });
  }

  // ===== Data =====

  get all(): Relationship[] {
    return RELATIONSHIPS;
  }

  /** Relationships with an asset at the header site (either end). */
  get siteRelationships(): Relationship[] {
    return RELATIONSHIPS.filter((r) => {
      const sites = siteOf(r).split(' / ').filter(Boolean);
      return !sites.length || sites.some((s) => this.siteScope.matches(s));
    });
  }

  get rows(): Relationship[] {
    const q = this.search.trim().toLowerCase();
    return this.siteRelationships.filter((r) => {
      const t = relType(r.type);
      return (
        (!this.assetFilter || r.source === this.assetFilter || r.target === this.assetFilter) &&
        (!this.typeFilter || r.type === this.typeFilter) &&
        (!this.siteFilter || siteOf(r).split(' / ').includes(this.siteFilter)) &&
        (!this.criticalityFilter || r.criticality === this.criticalityFilter) &&
        (!this.statusFilter || r.status === this.statusFilter) &&
        (!this.dependencyFilter || r.dependency === this.dependencyFilter) &&
        (this.kpi !== 'critical' || (r.criticality === 'Critical' && r.status === 'Active')) &&
        (this.kpi !== 'inactive' || r.status === 'Inactive') &&
        (!q || `${r.code} ${assetLabel(r.source)} ${assetLabel(r.target)} ${t.name} ${t.inverse} ${r.description}`.toLowerCase().includes(q))
      );
    });
  }

  get kpis() {
    const all = this.siteRelationships;
    const active = all.filter((r) => r.status === 'Active');
    return {
      total: all.length,
      connected: new Set(active.flatMap((r) => [r.source, r.target])).size,
      critical: active.filter((r) => r.criticality === 'Critical').length,
      inactive: all.filter((r) => r.status === 'Inactive').length,
      pending: all.filter((r) => r.status === 'Pending').length,
    };
  }

  setKpi(k: Kpi): void {
    this.kpi = this.kpi === k ? '' : k;
    this.onFilter();
  }

  get siteOptions(): string[] {
    return [...new Set(REGISTER.map((a) => a.site))].sort();
  }

  get filtersActive(): boolean {
    return !!(this.search || this.assetFilter || this.typeFilter || this.siteFilter || this.criticalityFilter || this.statusFilter || this.dependencyFilter || this.kpi);
  }

  resetFilters(): void {
    this.search = this.assetFilter = this.typeFilter = this.siteFilter = this.criticalityFilter = this.statusFilter = this.dependencyFilter = '';
    this.kpi = '';
    this.focusTag = '';
    this.onFilter();
  }

  onFilter(): void {
    this.page = 0;
  }

  setTab(t: Tab): void {
    this.tab = t;
    this.page = 0;
  }

  // ===== List =====

  col(k: ColumnKey): boolean {
    return this.columns.find((c) => c.key === k)!.on;
  }

  get colCount(): number {
    return 5 + this.columns.filter((c) => c.on).length;
  }

  get listRows(): (Relationship | HistoryRow)[] {
    return this.tab === 'history' ? this.history : this.rows;
  }

  get pageRows(): Relationship[] {
    return this.rows.slice(this.page * this.pageSize, (this.page + 1) * this.pageSize);
  }

  get pageCount(): number {
    return Math.max(1, Math.ceil(this.listRows.length / this.pageSize));
  }

  get pageList(): number[] {
    return Array.from({ length: this.pageCount }, (_, i) => i);
  }

  get showingLabel(): string {
    const n = this.listRows.length;
    const noun = this.tab === 'history' ? 'changes' : 'relationships';
    return n ? `Showing ${this.page * this.pageSize + 1} – ${Math.min(n, (this.page + 1) * this.pageSize)} of ${n} ${noun}` : `No ${noun} match the filters`;
  }

  goPage(p: number): void {
    this.page = Math.min(this.pageCount - 1, Math.max(0, p));
  }

  byId = (_: number, r: Relationship) => r.id;

  get selected(): Relationship | null {
    return RELATIONSHIPS.find((r) => r.id === this.selectedId) ?? null;
  }

  select(r: Relationship): void {
    this.selectedId = this.selectedId === r.id ? null : r.id;
  }

  // ===== Diagram =====

  onNode(tag: string): void {
    this.focusTag = this.focusTag === tag ? '' : tag;
  }

  onEdge(id: number): void {
    this.selectedId = id;
  }

  /** Relationships of the focused asset (diagram side panel). */
  get focusRelationships(): Relationship[] {
    return this.focusTag ? this.rows.filter((r) => r.source === this.focusTag || r.target === this.focusTag) : [];
  }

  /** How the relationship reads from the focused asset's side. */
  fromFocus(r: Relationship): string {
    return r.source === this.focusTag ? `${relType(r.type).name} ${r.target}` : `${relType(r.type).inverse} ${r.source}`;
  }

  /** Relationships starting at the focused asset (forward reading). */
  get focusOutgoing(): Relationship[] {
    return this.focusRelationships.filter((r) => r.source === this.focusTag);
  }

  /** Relationships ending at the focused asset, read in reverse ("Receives Power From …"). */
  get focusIncoming(): Relationship[] {
    return this.focusRelationships.filter((r) => r.target === this.focusTag);
  }

  // ===== Redundancy groups =====

  get groups(): RedundancyGroup[] {
    return redundancyGroups();
  }

  groupOf(tag: string): RedundancyGroup | null {
    return groupOf(tag);
  }

  groupStateClass(s: RedundancyGroup['state']): string {
    return s === 'Protected' ? 'st-green' : s === 'Degraded' ? 'st-amber' : 'st-red';
  }

  assetStatus(tag: string): string {
    return findAsset(tag)?.status ?? '';
  }

  // ===== Impact analysis =====

  setImpactMode(m: ImpactMode): void {
    this.impactMode = m;
    if (m === 'confirmed' && !failureOf(this.impactTag) && this.failures.length) this.impactTag = this.failures[0].tag;
  }

  /** Confirmed failure of the analysed asset (Confirmed mode only). */
  get impactFailure(): FailureEvent | null {
    return this.impactMode === 'confirmed' ? failureOf(this.impactTag) : null;
  }

  /** Affected asset's classification: confirmed failure only when Maintenance / IoT confirmed one for that asset. */
  impactClass(tag: string, backups: string[]): { label: string; cls: string } {
    if (failureOf(tag)) return { label: 'Confirmed equipment failure', cls: 'st-red' };
    if (backups.length) return { label: 'Potential impact · mitigated by backup', cls: 'st-blue' };
    return { label: 'Potential operational impact', cls: 'st-amber' };
  }

  failureRef(tag: string): FailureEvent | null {
    return failureOf(tag);
  }


  get impact() {
    return impactOf(this.impactTag);
  }

  get impactCritical(): number {
    return this.impact.filter((i) => findAsset(i.tag)?.criticality === 'Critical').length;
  }

  assetName(tag: string): string {
    return findAsset(tag)?.name ?? tag;
  }

  assetCriticality(tag: string): string {
    return findAsset(tag)?.criticality ?? '';
  }

  // ===== History =====

  get history(): HistoryRow[] {
    const q = this.search.trim().toLowerCase();
    const ids = new Set(this.rows.map((r) => r.id));
    return RELATIONSHIPS.filter((r) => ids.has(r.id))
      .flatMap((r) => r.history.map((h) => ({ r, h })))
      .filter((x) => (!this.historyAction || x.h.action === this.historyAction) && (!q || `${x.r.code} ${x.h.details} ${x.h.by}`.toLowerCase().includes(q) || ids.has(x.r.id)))
      .sort((a, b) => b.h.at.localeCompare(a.h.at));
  }

  get pageHistory(): HistoryRow[] {
    return this.history.slice(this.page * this.pageSize, (this.page + 1) * this.pageSize);
  }

  // ===== Display =====

  statusClass(s: string): string {
    return s === 'Active' ? 'st-green' : s === 'Pending' ? 'st-amber' : 'st-gray';
  }

  critClass(c: string): string {
    return c === 'Critical' ? 'st-red' : c === 'High' ? 'st-amber' : c === 'Medium' ? 'st-blue' : 'st-gray';
  }

  fmtDate(d: string): string {
    if (!d) return '—';
    const [y, m, day] = d.slice(0, 10).split('-').map(Number);
    return new Date(y, m - 1, day).toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' });
  }

  stamp(s: string): string {
    return `${this.fmtDate(s)} ${s.slice(11, 16)}`;
  }

  // ===== Actions =====

  add(source = ''): void {
    this.menuOpen = '';
    this.editing = null;
    this.formSource = source;
    this.formOpen = true;
  }

  edit(r: Relationship): void {
    this.menuOpen = '';
    this.editing = r;
    this.formOpen = true;
  }

  onSaved(message: string): void {
    this.showToast(message);
  }

  toggleActive(r: Relationship): void {
    this.menuOpen = '';
    const activate = r.status !== 'Active';
    const err = setActive(r, activate);
    this.showToast(err ? `${r.code}: ${err}` : `${r.code} ${activate ? 'activated' : 'deactivated'} (kept in history).`);
  }

  viewDiagram(r: Relationship): void {
    this.menuOpen = '';
    this.selectedId = r.id;
    this.focusTag = r.source;
    this.setTab('diagram');
  }

  analyse(tag: string): void {
    this.menuOpen = '';
    this.impactTag = tag;
    this.setTab('impact');
  }

  openAsset(tag: string): void {
    this.router.navigate(['/assets/relationships'], { queryParams: { tag } });
  }

  toggleMenu(name: string, event: Event): void {
    event.stopPropagation();
    this.menuOpen = this.menuOpen === name ? '' : name;
  }

  // ===== Import / export =====

  export(): void {
    this.menuOpen = '';
    const data = this.rows.map((r) => ({
      'Relationship ID': r.code, 'Source Asset ID': r.source, 'Source Asset': this.assetName(r.source), 'Relationship Type': relType(r.type).name,
      'Target Asset ID': r.target, 'Target Asset': this.assetName(r.target), Site: siteOf(r), Criticality: r.criticality, 'Dependency Type': r.dependency,
      Status: r.status, 'Effective From': r.effectiveFrom, 'Effective To': r.effectiveTo, Department: r.department, Owner: r.owner, Description: r.description,
      'Created By': r.createdBy, 'Last Updated': r.modifiedAt.replace('T', ' '),
    }));
    const book = XLSX.utils.book_new();
    XLSX.utils.book_append_sheet(book, XLSX.utils.json_to_sheet(data), 'Asset Relationships');
    XLSX.writeFile(book, 'Asset_Relationships.xlsx');
  }

  downloadTemplate(): void {
    this.menuOpen = '';
    const book = XLSX.utils.book_new();
    const sample = [{ 'Source Asset ID': 'AST-0001', 'Relationship Type': 'Supplies Power To', 'Target Asset ID': 'AST-0011', Status: 'Active', Criticality: 'Critical', 'Dependency Type': 'Hard Dependency', 'Effective From': '2026-01-01', 'Effective To': '', Description: '' }];
    XLSX.utils.book_append_sheet(book, XLSX.utils.json_to_sheet(sample), 'Relationships');
    XLSX.utils.book_append_sheet(book, XLSX.utils.json_to_sheet(RELATIONSHIP_TYPES.map((t) => ({ Type: t.name, Direction: t.directional ? 'Directional' : 'Bidirectional', Inverse: t.inverse, Example: t.example }))), 'Relationship Types');
    XLSX.writeFile(book, 'Asset_Relationships_Import_Template.xlsx');
  }

  /** Each row goes through the same rules as the form; rows that fail are listed, the rest are added. */
  async importFile(e: Event): Promise<void> {
    const input = e.target as HTMLInputElement;
    const file = input.files?.[0];
    input.value = '';
    this.menuOpen = '';
    if (!file) return;
    const book = XLSX.read(await file.arrayBuffer(), { type: 'array', cellDates: false });
    const rows = XLSX.utils.sheet_to_json<Record<string, string>>(book.Sheets[book.SheetNames[0]], { defval: '', raw: false });
    let added = 0;
    const errors: string[] = [];
    rows.forEach((row, i) => {
      const typeText = String(row['Relationship Type'] ?? '').trim().toLowerCase();
      const type = RELATIONSHIP_TYPES.find((t) => t.name.toLowerCase() === typeText || t.code.toLowerCase() === typeText);
      const input: RelationshipInput = {
        source: findAsset(String(row['Source Asset ID'] ?? '').trim())?.tag ?? '', type: type?.code ?? '', target: findAsset(String(row['Target Asset ID'] ?? '').trim())?.tag ?? '',
        description: String(row['Description'] ?? ''), status: (STATUSES.find((s) => s.toLowerCase() === String(row['Status'] ?? 'Active').trim().toLowerCase()) ?? 'Active'),
        criticality: CRITICALITIES.find((c) => c.toLowerCase() === String(row['Criticality'] ?? '').trim().toLowerCase()) ?? '',
        dependency: DEPENDENCY_TYPES.find((d) => d.toLowerCase().startsWith(String(row['Dependency Type'] ?? '').trim().toLowerCase().split(' ')[0] || '~')) ?? '',
        impactNote: '', effectiveFrom: String(row['Effective From'] ?? '').slice(0, 10), effectiveTo: String(row['Effective To'] ?? '').slice(0, 10),
        department: '', owner: '', documents: [], drawing: '', remarks: `Imported from ${file.name}`,
      };
      if (!type) return void errors.push(`Row ${i + 2}: unknown relationship type "${row['Relationship Type'] ?? ''}".`);
      const res = saveRelationship(input, null);
      if (res.error) errors.push(`Row ${i + 2}: ${res.error}`);
      else {
        res.record!.history[0].action = 'Imported';
        added++;
      }
    });
    this.importResult = { added, errors };
  }

  @HostListener('document:click')
  closeMenus(): void {
    this.menuOpen = '';
  }

  private showToast(message: string): void {
    this.toast = message;
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => (this.toast = ''), 4500);
  }
}
