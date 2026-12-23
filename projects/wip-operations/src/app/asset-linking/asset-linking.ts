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
import { AssetLinkInput, AssetLinkSummary, AssetLinkingApiService, fromDmy } from './asset-linking-api.service';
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

  closeDetail(): void { this.openId = null; this.draft = null; }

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
  exportCsv(): void {
    const head = ['Link ID', 'Primary Asset', 'Linked Assets', 'Relationship', 'Level', 'Status', 'Created On'];
    const q = (v: string | number) => `"${String(v).replace(/"/g, '""')}"`;
    const lines = this.filtered.map((l) => [l.id, `${l.primary.code} – ${l.primary.name}`, l.linked.map((a) => a.code).join('; '), l.relationship, l.level, l.status, l.createdOn].map(q).join(','));
    const url = URL.createObjectURL(new Blob([[head.map(q).join(','), ...lines].join('\n')], { type: 'text/csv' }));
    const a = document.createElement('a');
    a.href = url;
    a.download = 'asset-links.csv';
    a.click();
    URL.revokeObjectURL(url);
  }

  stub(what: string): void { this.showToast(`${what} will be available once it is wired up.`); }

  @HostListener('document:keydown.escape')
  onEscape(): void { this.createOpen = false; }

  private showToast(message: string, error = false): void {
    this.toast = message;
    this.toastError = error;
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => (this.toast = ''), 4000);
  }
}
