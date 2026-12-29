import { Component, HostListener, OnDestroy, effect, inject, untracked } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import {
  LucideAngularModule,
  Box,
  Check,
  CircleCheck,
  ClipboardList,
  Copy,
  Download,
  Eye,
  Info,
  Layers,
  LayoutGrid,
  Link2,
  List,
  MapPin,
  Network,
  Pencil,
  Plus,
  RotateCcw,
  Search,
  Trash2,
  Waypoints,
  X,
} from 'lucide-angular';
import { AuthService, SiteScopeService, siteIdOf } from 'shared-ui';
import { forkJoin } from 'rxjs';
import { AssetLinkInput, AssetLinkSummary, AssetLinkingApiService, AssetLinksOfAsset, RegisterInput, RegisterRecord, fromDmy, toDmy } from './asset-linking-api.service';
import { AssetLinkRecord, LinkedAsset, LinkStatus, RegisterAsset, RelationshipType } from './asset-link.model';

type DetailTab = 'details' | 'linked' | 'hierarchy' | 'impact' | 'documents' | 'history';

const child = (code: string, name: string, type: string, relationship: string, status: LinkStatus = 'Active'): LinkedAsset => ({ code, name, type, relationship, status });


@Component({
  selector: 'app-asset-linking',
  standalone: true,
  imports: [CommonModule, FormsModule, LucideAngularModule],
  templateUrl: './asset-linking.html',
  styleUrls: ['../job-templates/job-master.css', './asset-linking.css', '../shared/wip-purple-theme.css'],
})
export class AssetLinking implements OnDestroy {
  readonly icons = { Box, Check, CircleCheck, ClipboardList, Copy, Download, Eye, Info, Layers, LayoutGrid, Link2, List, MapPin, Network, Pencil, Plus, RotateCcw, Search, Trash2, Waypoints, X };
  readonly detailTabs: { key: DetailTab; label: string }[] = [
    { key: 'details', label: 'Link Details' }, { key: 'linked', label: 'Linked Assets' }, { key: 'hierarchy', label: 'Hierarchy View' },
    { key: 'impact', label: 'Dependency & Impact' }, { key: 'documents', label: 'Documents' }, { key: 'history', label: 'History' },
  ];
  /** Dropdown values; replaced by GET /api/asset-links/form-options once loaded. */
  relationships: RelationshipType[] = ['System → Component', 'Parent → Child', 'Has Component', 'Part of (Assembly)', 'Drives / Depends On'];
  levels = ['1 – Component', '1 – Sub-Asset', '1 – Line Asset', '1 – Dependent', '2 – Sub-Component'];
  assetTypes = ['System', 'Equipment', 'Device', 'Component', 'Line'];
  /** Assets that can be linked (WIP asset register, from form-options) */
  register: RegisterAsset[] = [];
  private registerLocations: string[] = [];
  /** Relationship types in the catalogue (shown on the KPI tile). */
  get relationshipTypeCount(): number { return this.relationships.length; }

  /** Links from GET /api/asset-links */
  links: AssetLinkRecord[] = [];
  summary: AssetLinkSummary | null = null;
  loading = true;
  error = '';
  busy = false;
  private readonly api = inject(AssetLinkingApiService);
  private readonly auth = inject(AuthService);

  constructor() {
    this.load();
  }

  /** Loads links, counts and the form options; keeps the open link open. */
  load(openId: string | null = this.openId): void {
    this.loading = true;
    this.error = '';
    forkJoin({ links: this.api.list(), summary: this.api.summary(), options: this.api.options() }).subscribe({
      next: ({ links, summary, options }) => {
        this.links = links;
        this.summary = summary;
        this.register = options.register;
        this.registerLocations = options.locations;
        if (options.relationships.length) this.relationships = options.relationships as RelationshipType[];
        if (options.levels.length) this.levels = options.levels;
        if (options.assetTypes.length) this.assetTypes = options.assetTypes;
        this.loading = false;
        const open = openId ? links.find((l) => l.id === openId) : undefined;
        if (open) this.view_(open, this.readOnly, this.tab, false);
        else this.closeDetail();
      },
      error: (err) => {
        this.loading = false;
        this.error = this.auth.errorMessage(err, 'Could not load asset links. Check that the WIP service is running.');
      },
    });
  }

  search = '';
  fRel = '';
  fType = '';
  fLoc = '';
  fStatus = '';
  view: 'list' | 'grid' | 'tree' = 'list';
  sortAsc = false;
  selected = new Set<string>();

  openId: string | null = null;
  tab: DetailTab = 'details';
  draft: AssetLinkRecord | null = null;
  readOnly = false;
  addLinkCode = '';

  createOpen = false;
  showErrors = false;
  addDraft = this.blank();

  /** Links the open primary asset is in (GET /api/asset-links/asset/{code}) */
  impact: AssetLinksOfAsset | null = null;
  /** Register record shown from the linked-assets table (GET /api/asset-linkings/asset/{assetId}) */
  assetDetail: RegisterRecord | null = null;

  /** WIP asset register dialog (/api/asset-linkings) */
  registerOpen = false;
  registerRows: RegisterRecord[] = [];
  registerLoading = false;
  registerError = '';
  /** Register record being edited (id) — '' = new asset; null = form closed */
  regEditId: string | null = null;
  regAssetId = '';
  regForm: RegisterInput = this.blankRegister();

  toast = '';
  toastError = false;
  private toastTimer?: ReturnType<typeof setTimeout>;

  ngOnDestroy(): void { clearTimeout(this.toastTimer); }

  private blank() {
    return { primary: '', relationship: 'System → Component' as RelationshipType, level: this.levels[0], from: '', to: '', description: '', linked: new Set<string>() };
  }

  // ===== Counts & lookups =====
  /** Site chosen in the header (by the primary asset's location); locations that name no known site stay visible. */
  private readonly siteScope = inject(SiteScopeService);
  private get siteLinks(): AssetLinkRecord[] {
    return this.links.filter((l) => !siteIdOf(l.primary.location) || this.siteScope.matches(l.primary.location));
  }
  /** Close an open link that the new site no longer shows. */
  private readonly siteSync = effect(() => {
    this.siteScope.selected();
    untracked(() => { if (this.openId && !this.siteLinks.some((l) => l.id === this.openId)) this.closeDetail(); });
  });

  get totalLinks(): number { return this.siteLinks.length; }
  get activeCount(): number { return this.siteLinks.filter((l) => l.status === 'Active').length; }
  get inactiveCount(): number { return this.siteLinks.filter((l) => l.status === 'Inactive').length; }
  get locations(): string[] { return this.registerLocations.length ? this.registerLocations : [...new Set(this.register.map((a) => a.location).filter(Boolean))]; }
  get open(): AssetLinkRecord | undefined { return this.links.find((l) => l.id === this.openId); }

  linkedSummary(l: AssetLinkRecord): string {
    const names = l.linked.slice(0, 3).map((a) => a.code).join(', ');
    return l.linked.length === 1 ? `${l.linked[0].code} (${l.linked[0].name})` : `${l.linked.length} Assets (${names}${l.linked.length > 3 ? ', ...' : ''})`;
  }

  statusClass(s: LinkStatus): string { return s === 'Active' ? 'st--active' : 'st--inactive'; }

  // ===== Filtering =====
  get filtered(): AssetLinkRecord[] {
    const q = this.search.trim().toLowerCase();
    const rows = this.siteLinks.filter((l) =>
      (!q || `${l.id} ${l.primary.code} ${l.primary.name} ${l.linked.map((a) => `${a.code} ${a.name}`).join(' ')}`.toLowerCase().includes(q)) &&
      (!this.fRel || l.relationship === this.fRel) &&
      (!this.fType || l.primary.type === this.fType) &&
      (!this.fLoc || l.primary.location === this.fLoc) &&
      (!this.fStatus || l.status === this.fStatus));
    return [...rows].sort((a, b) => (this.sortAsc ? 1 : -1) * a.id.localeCompare(b.id));
  }

  resetFilters(): void { this.search = this.fRel = this.fType = this.fLoc = this.fStatus = ''; }

  // ===== Selection =====
  get allSelected(): boolean { return this.filtered.length > 0 && this.filtered.every((l) => this.selected.has(l.id)); }
  toggleAll(on: boolean): void { this.filtered.forEach((l) => (on ? this.selected.add(l.id) : this.selected.delete(l.id))); }
  toggleRow(id: string, on: boolean): void { if (on) this.selected.add(id); else this.selected.delete(id); }

  // ===== Detail =====
  view_(l: AssetLinkRecord, readOnly = false, tab: DetailTab = 'details', scroll = true): void {
    this.readOnly = readOnly;
    this.openId = l.id;
    this.tab = tab;
    this.draft = { ...l, primary: { ...l.primary }, linked: l.linked.map((a) => ({ ...a })) };
    this.loadImpact(l);
    // History comes from GET /api/asset-links/{id}
    if (l.uid) {
      this.api.history(l.uid).subscribe({
        next: (history) => {
          l.history = history;
          if (this.draft && this.openId === l.id) this.draft.history = history;
        },
        error: () => undefined,
      });
    }
    if (scroll) setTimeout(() => document.getElementById('al-detail')?.scrollIntoView({ behavior: 'smooth', block: 'start' }));
  }

  closeDetail(): void { this.openId = null; this.draft = null; this.impact = null; }

  /** GET /api/asset-links/asset/{code} for the primary asset of the open link. */
  private loadImpact(l: AssetLinkRecord): void {
    if (this.impact && this.openId !== l.id) this.impact = null;
    this.api.linksOfAsset(l.primary.code).subscribe({
      next: (r) => { if (this.openId === l.id) this.impact = r; },
      error: (err) => this.showToast(this.auth.errorMessage(err, `Could not load the links of ${l.primary.code}.`), true),
    });
  }

  /** PATCH /api/asset-links/{id}/status */
  toggleStatus(l: AssetLinkRecord): void {
    if (!l.uid || this.busy) return;
    const next: LinkStatus = l.status === 'Active' ? 'Inactive' : 'Active';
    this.busy = true;
    this.api.setStatus(l.uid, next).subscribe({
      next: (saved) => {
        this.busy = false;
        this.showToast(`${saved.id} marked ${next}.`);
        this.load(saved.id);
      },
      error: (err) => this.fail(err, `Could not change the status of ${l.id}.`),
    });
  }

  /** GET /api/asset-linkings/asset/{assetId}: the register record of a linked asset. */
  viewAsset(code: string): void {
    this.api.registerByAsset(code).subscribe({
      next: (r) => (this.assetDetail = r),
      error: (err) => this.showToast(this.auth.errorMessage(err, `${code} is not in the WIP asset register.`), true),
    });
  }

  dmy(iso: string | null | undefined): string { return toDmy(iso) || '—'; }

  // ===== WIP asset register =====
  private blankRegister(): RegisterInput {
    return { assetName: '', assetType: '', serialNumber: '', rfidTag: '', iotDeviceId: '', currentStatus: 'Active', utilizationStatus: '', lastMaintenanceDate: '', condition: '' };
  }

  openRegister(): void {
    this.registerOpen = true;
    this.regEditId = null;
    this.loadRegister();
  }

  /** GET /api/asset-linkings */
  private loadRegister(): void {
    this.registerLoading = true;
    this.registerError = '';
    this.api.registerList().subscribe({
      next: (rows) => {
        this.registerRows = [...rows].sort((a, b) => a.assetId.localeCompare(b.assetId));
        this.registerLoading = false;
      },
      error: (err) => {
        this.registerLoading = false;
        this.registerError = this.auth.errorMessage(err, 'Could not load the asset register.');
      },
    });
  }

  newRegister(): void {
    this.regEditId = '';
    this.regAssetId = '';
    this.regForm = this.blankRegister();
  }

  /** GET /api/asset-linkings/{id}, then edit it. */
  editRegister(r: RegisterRecord): void {
    this.api.registerGet(r.id).subscribe({
      next: (x) => {
        this.regEditId = x.id;
        this.regAssetId = x.assetId;
        this.regForm = {
          assetName: x.assetName ?? '', assetType: x.assetType ?? '', serialNumber: x.serialNumber ?? '', rfidTag: x.rfidTag ?? '', iotDeviceId: x.iotDeviceId ?? '',
          currentStatus: x.currentStatus ?? '', utilizationStatus: x.utilizationStatus ?? '', lastMaintenanceDate: (x.lastMaintenanceDate ?? '').slice(0, 10), condition: x.condition ?? '',
        };
      },
      error: (err) => this.showToast(this.auth.errorMessage(err, `Could not load ${r.assetId}.`), true),
    });
  }

  /** POST or PUT /api/asset-linkings */
  saveRegister(): void {
    if (this.busy || this.regEditId === null) return;
    const f = this.regForm;
    const clean = (v: string | null) => (v ?? '').trim() || null;
    const input: RegisterInput = {
      assetName: clean(f.assetName), assetType: clean(f.assetType), serialNumber: clean(f.serialNumber), rfidTag: clean(f.rfidTag), iotDeviceId: clean(f.iotDeviceId),
      currentStatus: clean(f.currentStatus), utilizationStatus: clean(f.utilizationStatus), lastMaintenanceDate: clean(f.lastMaintenanceDate), condition: clean(f.condition),
    };
    const user = this.auth.getUser();
    const call = this.regEditId
      ? this.api.registerUpdate(this.regEditId, input, user?.userName ?? null)
      : this.api.registerCreate(this.regAssetId.trim(), input, user);
    this.busy = true;
    call.subscribe({
      next: (saved) => {
        this.busy = false;
        this.regEditId = null;
        this.showToast(`${saved.assetId} saved to the asset register.`);
        this.loadRegister();
        this.load();
      },
      error: (err) => this.fail(err, 'Could not save the asset.'),
    });
  }

  /** DELETE /api/asset-linkings/{id} */
  deleteRegister(r: RegisterRecord): void {
    if (this.busy || !confirm(`Remove ${r.assetId} from the asset register?`)) return;
    this.busy = true;
    this.api.registerDelete(r.id).subscribe({
      next: () => {
        this.busy = false;
        if (this.regEditId === r.id) this.regEditId = null;
        this.showToast(`${r.assetId} removed from the asset register.`);
        this.loadRegister();
        this.load();
      },
      error: (err) => this.fail(err, `Could not remove ${r.assetId}.`),
    });
  }

  get descLength(): number { return this.draft?.description.length ?? 0; }

  /** Assets that can still be added to the open link. */
  get addable(): RegisterAsset[] {
    const d = this.draft;
    return d ? this.register.filter((a) => a.code !== d.primary.code && !d.linked.some((x) => x.code === a.code)) : [];
  }

  addLinked(): void {
    const d = this.draft;
    const a = this.register.find((x) => x.code === this.addLinkCode);
    if (!d || !a) return;
    d.linked = [...d.linked, child(a.code, a.name, a.type, d.relationship.split(' ').pop()!.replace(/[()]/g, ''))];
    this.addLinkCode = '';
  }

  removeLinked(code: string): void { if (this.draft) this.draft.linked = this.draft.linked.filter((a) => a.code !== code); }

  save(): void {
    const o = this.open;
    const d = this.draft;
    if (!o || !d || !o.uid || this.busy) return;
    if (!d.linked.length) return this.showToast('Link at least one asset.', true);
    if (!fromDmy(d.effectiveFrom)) return this.showToast('Enter the effective-from date as DD-Mmm-YYYY.', true);
    this.busy = true;
    this.api.update(o.uid, this.input(d)).subscribe({
      next: (saved) => {
        this.busy = false;
        this.readOnly = true;
        this.showToast(`${saved.id} saved.`);
        this.load(saved.id);
      },
      error: (err) => this.fail(err, `Could not save ${o.id}.`),
    });
  }

  clone(l: AssetLinkRecord): void {
    if (!l.uid || this.busy) return;
    this.busy = true;
    this.api.clone(l.uid).subscribe({
      next: (copy) => {
        this.busy = false;
        this.readOnly = false;
        this.tab = 'details';
        this.showToast(`Cloned as ${copy.id}.`);
        this.load(copy.id);
      },
      error: (err) => this.fail(err, `Could not clone ${l.id}.`),
    });
  }

  remove(l: AssetLinkRecord): void {
    if (!l.uid || this.busy) return;
    if (!confirm(`Delete ${l.id}?`)) return;
    this.busy = true;
    this.api.remove(l.uid).subscribe({
      next: () => {
        this.busy = false;
        this.selected.delete(l.id);
        if (this.openId === l.id) this.closeDetail();
        this.showToast(`${l.id} deleted.`);
        this.load(this.openId);
      },
      error: (err) => this.fail(err, `Could not delete ${l.id}.`),
    });
  }

  private input(d: AssetLinkRecord): AssetLinkInput {
    return {
      primary: d.primary, linked: d.linked, relationship: d.relationship, level: d.level, effectiveFrom: d.effectiveFrom,
      effectiveTo: d.effectiveTo, description: d.description, status: d.status, usedIn: d.usedIn, dependency: d.dependency,
    };
  }

  private fail(err: unknown, fallback: string): void {
    this.busy = false;
    this.showToast(this.auth.errorMessage(err, fallback), true);
  }

  // ===== New linking =====
  openAdd(): void {
    this.addDraft = this.blank();
    this.showErrors = false;
    this.createOpen = true;
  }

  get addCandidates(): RegisterAsset[] { return this.register.filter((a) => a.code !== this.addDraft.primary); }

  toggleCandidate(code: string, on: boolean): void { if (on) this.addDraft.linked.add(code); else this.addDraft.linked.delete(code); }

  createLink(): void {
    const d = this.addDraft;
    this.showErrors = true;
    const primary = this.register.find((a) => a.code === d.primary);
    if (this.busy || !primary || !d.linked.size || !d.from) return;
    if (!fromDmy(d.from)) return this.showToast('Enter the effective-from date as DD-Mmm-YYYY.', true);
    const role = d.relationship.split(' ').pop()!.replace(/[()]/g, '');
    const linked = [...d.linked].map((c) => { const a = this.register.find((x) => x.code === c)!; return child(a.code, a.name, a.type, role); });
    this.busy = true;
    this.api.create({
      primary, linked, relationship: d.relationship, level: d.level, effectiveFrom: d.from, effectiveTo: d.to,
      description: d.description, status: 'Active', usedIn: [], dependency: '',
    }).subscribe({
      next: (created) => {
        this.busy = false;
        this.createOpen = false;
        this.showToast(`${created.id} created.`);
        this.load(created.id);
      },
      error: (err) => this.fail(err, 'Could not create the link.'),
    });
  }

  // ===== Export =====
  /** GET /api/asset-links/export with the current filters. */
  exportCsv(): void {
    this.api.exportCsv({ search: this.search.trim(), relationship: this.fRel, assetType: this.fType, location: this.fLoc, status: this.fStatus }).subscribe({
      next: (blob) => {
        const url = URL.createObjectURL(blob);
        const a = document.createElement('a');
        a.href = url;
        a.download = 'asset-links.csv';
        a.click();
        URL.revokeObjectURL(url);
      },
      error: (err) => this.showToast(this.auth.errorMessage(err, 'Could not export the asset links.'), true),
    });
  }

  stub(what: string): void { this.showToast(`${what} will be available once it is wired up.`); }

  @HostListener('document:keydown.escape')
  onEscape(): void { this.createOpen = false; this.registerOpen = false; this.assetDetail = null; }

  private showToast(message: string, error = false): void {
    this.toast = message;
    this.toastError = error;
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => (this.toast = ''), 4000);
  }
}
