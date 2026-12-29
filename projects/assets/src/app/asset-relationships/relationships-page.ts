import { Component, DestroyRef, HostListener, OnInit, effect, inject, untracked } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterModule } from '@angular/router';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { switchMap } from 'rxjs';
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
import { SiteScopeService } from 'shared-ui';
import {
  AssetRelationshipService,
  RegisteredAsset,
  SubAssetRef,
  subAssetKey,
  toSubAssetRef,
} from '../asset-relationship-list/asset-relationship.service';
import { RelationshipDiagram } from './relationship-diagram';
import { RelationshipForm, errorText } from './relationship-form';
import { AuditEntry, DIRECTIONS, ImpactRow, RelationshipRow, STATUSES, historyOf, impactOf, relType, sentence, siteOf, toRows } from './relationships.model';

type Tab = 'list' | 'diagram' | 'impact' | 'redundancy' | 'history';
type ImpactMode = 'potential' | 'confirmed';
type ColumnKey = 'site' | 'criticality' | 'status' | 'from' | 'to' | 'dependency' | 'direction' | 'createdBy' | 'updated' | 'department' | 'owner';
type Kpi = '' | 'inactive';

interface HistoryRow {
  r: RelationshipRow;
  h: AuditEntry;
}

/** An asset seen in the relationships (either end), for the filters and the impact picker. */
interface AssetOption {
  tag: string;
  name: string;
}

/**
 * Asset Relationships: view, create, edit and analyse the links between registered assets (List, Diagram,
 * Impact Analysis and History). Every row comes from GET /api/asset-relationships, one row per main → sub asset link.
 * ?asset= (Asset ID or tag) filters on one asset.
 */
@Component({
  selector: 'app-relationships-page',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterModule, LucideAngularModule, RelationshipDiagram, RelationshipForm],
  templateUrl: './relationships-page.html',
  styleUrls: ['./relationships-base.css', './relationships-page.css'],
})
export class RelationshipsPage implements OnInit {
  readonly icons = {
    ArrowLeftRight, ArrowRight, Boxes, Columns3, Download, EllipsisVertical, FileText, GitFork, History, Layers, List, Network, Plus, Search, ShieldAlert, TriangleAlert,
    Upload, Unplug, X, Zap,
  };
  /** Impact analysis: what-if (potential operational impact) or a confirmed equipment failure. */
  impactMode: ImpactMode = 'potential';
  readonly statuses = STATUSES;
  readonly directions = DIRECTIONS;
  readonly pageSizes = [10, 25, 50];
  readonly relType = relType;
  readonly sentence = sentence;
  readonly siteOfRow = siteOf;
  readonly historyOf = historyOf;
  readonly columns: { key: ColumnKey; label: string; on: boolean }[] = [
    { key: 'site', label: 'Site / Location', on: true },
    { key: 'status', label: 'Status', on: true },
    { key: 'from', label: 'Effective From', on: true },
    { key: 'to', label: 'Effective To', on: false },
    { key: 'direction', label: 'Direction', on: false },
    { key: 'criticality', label: 'Criticality', on: false },
    { key: 'dependency', label: 'Dependency Type', on: false },
    { key: 'createdBy', label: 'Created By', on: false },
    { key: 'updated', label: 'Last Updated', on: true },
    { key: 'department', label: 'Department', on: false },
    { key: 'owner', label: 'Owner', on: false },
  ];

  /** Relationship types from GET /api/asset-relationships/types. */
  types: string[] = [];
  /** Registered assets (GET /api/asset-registrations) for the form pickers, names and asset criticality. */
  register: RegisteredAsset[] = [];
  /** Every link from GET /api/asset-relationships. */
  all: RelationshipRow[] = [];
  loading = true;
  loadError = '';

  tab: Tab = 'list';
  // Filters
  search = '';
  assetFilter = '';
  typeFilter = '';
  siteFilter = '';
  statusFilter = '';
  directionFilter = '';
  kpi: Kpi = '';
  historyAction = '';

  pageSize = 10;
  page = 0;
  selectedId: string | null = null;
  /** Asset highlighted in the diagram. */
  focusTag = '';
  impactTag = '';
  menuOpen = '';

  formOpen = false;
  editing: RelationshipRow | null = null;
  formSource = '';
  importResult: { added: number; errors: string[] } | null = null;
  toast = '';
  busy = false;
  private toastTimer?: ReturnType<typeof setTimeout>;
  private readonly api = inject(AssetRelationshipService);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  /** ?asset= from the link, resolved once the rows are in. */
  private readonly assetParam = inject(ActivatedRoute).snapshot.queryParamMap.get('asset') ?? '';
  /** Site chosen in the header */
  private readonly siteScope = inject(SiteScopeService);

  constructor() {
    // New header site: back to the first page; a selected relationship outside it is cleared
    effect(() => {
      this.siteScope.selected();
      untracked(() => {
        this.page = 0;
        if (this.selected && !this.siteRelationships.includes(this.selected)) this.selectedId = null;
      });
    });
  }

  ngOnInit(): void {
    this.api
      .types()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({ next: (t) => (this.types = t ?? []), error: () => (this.types = []) });
    this.api
      .getAssets()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({ next: (a) => (this.register = a), error: () => (this.register = []) });
    this.load(true);
  }

  /** GET /api/asset-relationships: every main asset's record, flattened to one row per link. */
  load(first = false): void {
    this.loading = true;
    this.loadError = '';
    this.api
      .getRelationships()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (records) => {
          this.all = toRows(records);
          this.loading = false;
          if (this.selectedId && !this.all.some((r) => r.id === this.selectedId)) this.selectedId = null;
          if (first) this.applyAssetParam();
          if (!this.impactTag || !this.assets.some((a) => a.tag === this.impactTag)) this.impactTag = this.assets[0]?.tag ?? '';
        },
        error: (err: unknown) => {
          this.all = [];
          this.loading = false;
          this.loadError = errorText(err, 'Asset relationships could not be loaded.');
        },
      });
  }

  private applyAssetParam(): void {
    const k = this.assetParam.trim().toLowerCase();
    if (!k) return;
    const r = this.all.find((x) => [x.source, x.sourceId].some((v) => v.toLowerCase() === k))
      ?? this.all.find((x) => [x.target, x.targetId ?? ''].some((v) => v.toLowerCase() === k));
    const tag = r ? ([r.source, r.sourceId].some((v) => v.toLowerCase() === k) ? r.source : r.target) : '';
    if (!tag) return;
    this.assetFilter = this.impactTag = this.focusTag = tag;
  }

  // ===== Data =====

  /** Relationships with an asset at the header site (either end). */
  get siteRelationships(): RelationshipRow[] {
    return this.all.filter((r) => {
      const sites = [r.sourceLocation, r.targetLocation].filter(Boolean);
      return !sites.length || sites.some((s) => this.siteScope.matches(s));
    });
  }

  get rows(): RelationshipRow[] {
    const q = this.search.trim().toLowerCase();
    return this.siteRelationships.filter((r) => {
      const t = relType(r.type);
      return (
        (!this.assetFilter || r.source === this.assetFilter || r.target === this.assetFilter) &&
        (!this.typeFilter || r.type === this.typeFilter) &&
        (!this.siteFilter || r.sourceLocation === this.siteFilter || r.targetLocation === this.siteFilter) &&
        (!this.statusFilter || r.status === this.statusFilter) &&
        (!this.directionFilter || r.direction === this.directionFilter) &&
        (this.kpi !== 'inactive' || r.status === 'Inactive') &&
        (!q || `${r.code} ${r.source} ${r.sourceName} ${r.target} ${r.targetName} ${r.type} ${t.name} ${t.inverse} ${r.description}`.toLowerCase().includes(q))
      );
    });
  }

  get kpis() {
    const all = this.siteRelationships;
    const active = all.filter((r) => r.status === 'Active');
    return {
      total: all.length,
      records: new Set(all.map((r) => r.recordId)).size,
      connected: new Set(active.flatMap((r) => [r.source, r.target])).size,
      inactive: all.filter((r) => r.status === 'Inactive').length,
    };
  }

  setKpi(k: Kpi): void {
    this.kpi = this.kpi === k ? '' : k;
    if (!k) this.statusFilter = '';
    this.onFilter();
  }

  /** Assets that appear in a relationship, by tag. */
  get assets(): AssetOption[] {
    const m = new Map<string, string>();
    for (const r of this.all) {
      m.set(r.source, r.sourceName);
      m.set(r.target, r.targetName);
    }
    return [...m].map(([tag, name]) => ({ tag, name })).sort((a, b) => a.tag.localeCompare(b.tag));
  }

  get siteOptions(): string[] {
    return [...new Set(this.all.flatMap((r) => [r.sourceLocation, r.targetLocation]).filter(Boolean))].sort();
  }

  get filtersActive(): boolean {
    return !!(this.search || this.assetFilter || this.typeFilter || this.siteFilter || this.statusFilter || this.directionFilter || this.kpi);
  }

  resetFilters(): void {
    this.search = this.assetFilter = this.typeFilter = this.siteFilter = this.statusFilter = this.directionFilter = '';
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

  get listRows(): (RelationshipRow | HistoryRow)[] {
    return this.tab === 'history' ? this.history : this.rows;
  }

  get pageRows(): RelationshipRow[] {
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

  byId = (_: number, r: RelationshipRow) => r.id;

  get selected(): RelationshipRow | null {
    return this.all.find((r) => r.id === this.selectedId) ?? null;
  }

  select(r: RelationshipRow): void {
    this.selectedId = this.selectedId === r.id ? null : r.id;
  }

  // ===== Diagram =====

  onNode(tag: string): void {
    this.focusTag = this.focusTag === tag ? '' : tag;
  }

  onEdge(id: string): void {
    this.selectedId = id;
  }

  /** Relationships of the focused asset (diagram side panel). */
  get focusRelationships(): RelationshipRow[] {
    return this.focusTag ? this.rows.filter((r) => r.source === this.focusTag || r.target === this.focusTag) : [];
  }

  /** How the relationship reads from the focused asset's side. */
  fromFocus(r: RelationshipRow): string {
    return r.source === this.focusTag ? `${relType(r.type).name} ${r.target}` : `${relType(r.type).inverse} ${r.source}`;
  }

  /** Relationships with the focused asset as main asset (forward reading). */
  get focusOutgoing(): RelationshipRow[] {
    return this.focusRelationships.filter((r) => r.source === this.focusTag);
  }

  /** Relationships with the focused asset as sub asset, read in reverse ("Component Of …"). */
  get focusIncoming(): RelationshipRow[] {
    return this.focusRelationships.filter((r) => r.target === this.focusTag);
  }

  // ===== Impact analysis =====

  setImpactMode(m: ImpactMode): void {
    this.impactMode = m;
  }

  get impact(): ImpactRow[] {
    return this.impactMode === 'potential' && this.impactTag ? impactOf(this.impactTag, this.all) : [];
  }

  get impactCritical(): number {
    return this.impact.filter((i) => this.assetCriticality(i.tag) === 'Critical').length;
  }

  private registered(tag: string): RegisteredAsset | undefined {
    return this.register.find((a) => a.assetTag === tag || a.id === tag);
  }

  assetName(tag: string): string {
    return this.assets.find((a) => a.tag === tag)?.name || this.registered(tag)?.name || tag;
  }

  assetLabel(tag: string): string {
    const name = this.assetName(tag);
    return name && name !== tag ? `${tag} · ${name}` : tag;
  }

  /** The asset's own criticality from the asset register; empty when the register has none. */
  assetCriticality(tag: string): string {
    return this.registered(tag)?.criticality ?? '';
  }

  // ===== History =====

  /** Created / last-modified entries of each main asset's record (the API keeps no per-change log). */
  get history(): HistoryRow[] {
    const ids = new Set(this.rows.map((r) => r.recordId));
    const firstOf = new Map<string, RelationshipRow>();
    for (const r of this.all) if (ids.has(r.recordId) && !firstOf.has(r.recordId)) firstOf.set(r.recordId, r);
    return [...firstOf.values()]
      .flatMap((r) => historyOf(r).map((h) => ({ r, h })))
      .filter((x) => !this.historyAction || x.h.action === this.historyAction)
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
    if (!y || !m || !day) return '—';
    return new Date(y, m - 1, day).toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' });
  }

  stamp(s: string): string {
    return s ? `${this.fmtDate(s)} ${s.slice(11, 16)}`.trim() : '—';
  }

  // ===== Actions =====

  add(source = ''): void {
    this.menuOpen = '';
    this.editing = null;
    const r = this.all.find((x) => x.source === source);
    this.formSource = r?.sourceId ?? source;
    this.formOpen = true;
  }

  edit(r: RelationshipRow): void {
    this.menuOpen = '';
    this.editing = r;
    this.formOpen = true;
  }

  onSaved(message: string): void {
    this.showToast(message);
    this.load();
  }

  /** Read-before-PUT: GET the record, then PUT its full sub asset list with this link's status flipped. */
  toggleActive(r: RelationshipRow): void {
    this.menuOpen = '';
    if (this.busy) return;
    const activate = r.status !== 'Active';
    this.busy = true;
    this.api
      .get(r.recordId)
      .pipe(
        switchMap((fresh) => {
          const subs = fresh.subAssets ?? [];
          if (!subs.some((s) => subAssetKey(s) === r.subKey)) throw new Error('This link was removed by someone else.');
          return this.api.update(
            fresh.id,
            subs.map((s) => (subAssetKey(s) === r.subKey ? { ...toSubAssetRef(s), status: activate ? 'Active' : 'Inactive' } : toSubAssetRef(s))),
          );
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: () => {
          this.busy = false;
          this.showToast(`${r.code} ${activate ? 'activated' : 'deactivated'}.`);
          this.load();
        },
        error: (err: unknown) => {
          this.busy = false;
          this.showToast(`${r.code}: ${errorText(err, 'the status could not be changed.')}`);
          this.load();
        },
      });
  }

  /** Read-before-PUT: removes this link from its main asset's record (the record is deleted when it was the last link). */
  remove(r: RelationshipRow): void {
    this.menuOpen = '';
    if (this.busy || !confirm(`Delete ${r.code}: ${sentence(r)}?`)) return;
    this.busy = true;
    this.api
      .get(r.recordId)
      .pipe(
        switchMap((fresh) => this.api.replaceSubAssets(fresh.id, (fresh.subAssets ?? []).filter((s) => subAssetKey(s) !== r.subKey).map((s) => toSubAssetRef(s)))),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: () => {
          this.busy = false;
          if (this.selectedId === r.id) this.selectedId = null;
          this.showToast(`${r.code} deleted.`);
          this.load();
        },
        error: (err: unknown) => {
          this.busy = false;
          this.showToast(`${r.code}: ${errorText(err, 'it could not be deleted.')}`);
          this.load();
        },
      });
  }

  viewDiagram(r: RelationshipRow): void {
    this.menuOpen = '';
    this.selectedId = r.id;
    this.focusTag = r.source;
    this.setTab('diagram');
  }

  analyse(tag: string): void {
    this.menuOpen = '';
    this.impactTag = tag;
    this.impactMode = 'potential';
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

  async export(): Promise<void> {
    const XLSX = await import('xlsx');
    this.menuOpen = '';
    const data = this.rows.map((r) => ({
      'Relationship ID': r.code, 'Source Asset ID': r.source, 'Source Asset': r.sourceName, 'Relationship Type': r.type,
      'Target Asset ID': r.target, 'Target Asset': r.targetName, Site: siteOf(r), Direction: r.direction, Status: r.status,
      'Effective From': r.effectiveFrom, 'Effective To': r.effectiveTo, Description: r.description, Reference: r.reference, Remarks: r.remarks,
      'Created By': r.createdBy, 'Last Updated': r.modifiedAt.slice(0, 16).replace('T', ' '),
    }));
    const book = XLSX.utils.book_new();
    XLSX.utils.book_append_sheet(book, XLSX.utils.json_to_sheet(data), 'Asset Relationships');
    XLSX.writeFile(book, 'Asset_Relationships.xlsx');
  }

  /** Import template: the column headers, plus the types the API accepts. */
  async downloadTemplate(): Promise<void> {
    const XLSX = await import('xlsx');
    this.menuOpen = '';
    const headers = ['Source Asset ID', 'Relationship Type', 'Target Asset ID', 'Direction', 'Status', 'Effective From', 'Effective To', 'Description', 'Reference', 'Remarks'];
    const book = XLSX.utils.book_new();
    XLSX.utils.book_append_sheet(book, XLSX.utils.aoa_to_sheet([headers]), 'Relationships');
    XLSX.utils.book_append_sheet(
      book,
      XLSX.utils.json_to_sheet(this.types.map((t) => ({ Type: t, Reads: relType(t).name, Reverse: relType(t).inverse, Direction: relType(t).directional ? 'Directional' : 'Bidirectional' }))),
      'Relationship Types',
    );
    XLSX.writeFile(book, 'Asset_Relationships_Import_Template.xlsx');
  }

  /**
   * Rows are checked against the asset register and the API's types; valid rows are sent in one
   * POST /api/asset-relationships (grouped by source asset), the rest are listed.
   */
  async importFile(e: Event): Promise<void> {
    const input = e.target as HTMLInputElement;
    const file = input.files?.[0];
    input.value = '';
    this.menuOpen = '';
    if (!file) return;
    const XLSX = await import('xlsx');
    const book = XLSX.read(await file.arrayBuffer(), { type: 'array', cellDates: false });
    const rows = XLSX.utils.sheet_to_json<Record<string, string>>(book.Sheets[book.SheetNames[0]], { defval: '', raw: false });
    const errors: string[] = [];
    const groups = new Map<string, SubAssetRef[]>();
    const find = (v: unknown) => {
      const k = String(v ?? '').trim().toLowerCase();
      return k ? this.register.find((a) => a.id.toLowerCase() === k || a.assetTag.toLowerCase() === k) : undefined;
    };
    const pickOf = <T extends string>(list: readonly T[], v: unknown): T | null => list.find((x) => x.toLowerCase() === String(v ?? '').trim().toLowerCase()) ?? null;
    rows.forEach((row, i) => {
      const n = i + 2;
      const src = find(row['Source Asset ID']);
      const tgt = find(row['Target Asset ID']);
      const typeText = String(row['Relationship Type'] ?? '').trim().toLowerCase();
      const type = this.types.find((t) => t.toLowerCase() === typeText || relType(t).name.toLowerCase() === typeText);
      if (!src) return void errors.push(`Row ${n}: source asset "${row['Source Asset ID'] ?? ''}" is not in the asset register.`);
      if (!tgt) return void errors.push(`Row ${n}: target asset "${row['Target Asset ID'] ?? ''}" is not in the asset register.`);
      if (!type) return void errors.push(`Row ${n}: unknown relationship type "${row['Relationship Type'] ?? ''}".`);
      if (src.id === tgt.id) return void errors.push(`Row ${n}: an asset cannot be related to itself.`);
      const list = groups.get(src.id) ?? [];
      if (list.some((s) => s.assetRegistrationId === tgt.id) || this.all.some((r) => r.sourceId === src.id && r.targetId === tgt.id))
        return void errors.push(`Row ${n}: ${src.assetTag || src.id} and ${tgt.assetTag || tgt.id} are already linked.`);
      const from = String(row['Effective From'] ?? '').slice(0, 10);
      const to = String(row['Effective To'] ?? '').slice(0, 10);
      if (from && to && to < from) return void errors.push(`Row ${n}: effective to is before effective from.`);
      list.push({
        assetRegistrationId: tgt.id, relationshipType: type, direction: pickOf(DIRECTIONS, row['Direction']), status: pickOf(STATUSES, row['Status']) ?? 'Active',
        since: from || null, to: to || null, description: String(row['Description'] ?? '').trim() || null, reference: String(row['Reference'] ?? '').trim() || null,
        remarks: String(row['Remarks'] ?? '').trim() || `Imported from ${file.name}`,
      });
      groups.set(src.id, list);
    });
    const payload = [...groups].map(([mainAssetRegistrationId, subAssets]) => ({ mainAssetRegistrationId, subAssets }));
    const added = payload.reduce((n, p) => n + p.subAssets.length, 0);
    if (!payload.length) {
      this.importResult = { added: 0, errors };
      return;
    }
    this.api.save(payload).subscribe({
      next: () => {
        this.importResult = { added, errors };
        this.load();
      },
      error: (err: unknown) => (this.importResult = { added: 0, errors: [errorText(err, 'The import could not be saved.'), ...errors] }),
    });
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
