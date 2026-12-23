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
import { SiteScopeService, siteIdOf } from 'shared-ui';
import { AssetLinkRecord, LinkedAsset, LinkStatus, RegisterAsset, RelationshipType } from './asset-link.model';

type DetailTab = 'details' | 'linked' | 'hierarchy' | 'impact' | 'documents' | 'history';

const child = (code: string, name: string, type: string, relationship: string, status: LinkStatus = 'Active'): LinkedAsset => ({ code, name, type, relationship, status });

/** Asset register and asset links; empty until the asset linking API is connected. */
const REGISTER: RegisterAsset[] = [];

const LINKS: AssetLinkRecord[] = [];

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
  readonly relationships: RelationshipType[] = ['System → Component', 'Parent → Child', 'Has Component', 'Part of (Assembly)', 'Drives / Depends On'];
  readonly levels = ['1 – Component', '1 – Sub-Asset', '1 – Line Asset', '1 – Dependent', '2 – Sub-Component'];
  readonly assetTypes = ['System', 'Equipment', 'Device', 'Component', 'Line'];
  readonly register = REGISTER;
  /** Relationship types defined in the catalogue (shown on the KPI tile). */
  readonly relationshipTypeCount = 36;

  links: AssetLinkRecord[] = LINKS;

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
  get locations(): string[] { return [...new Set(this.register.map((a) => a.location))]; }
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
  view_(l: AssetLinkRecord, readOnly = false, tab: DetailTab = 'details'): void {
    this.readOnly = readOnly;
    this.openId = l.id;
    this.tab = tab;
    this.draft = { ...l, primary: { ...l.primary }, linked: l.linked.map((a) => ({ ...a })) };
    setTimeout(() => document.getElementById('al-detail')?.scrollIntoView({ behavior: 'smooth', block: 'start' }));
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
    if (!o || !d) return;
    if (!d.linked.length) return this.showToast('Link at least one asset.', true);
    if (!d.effectiveFrom.trim()) return this.showToast('Enter an effective-from date.', true);
    Object.assign(o, d, { history: [...d.history, { at: this.stamp(), by: 'You', action: 'Link details updated' }] });
    this.readOnly = true;
    this.showToast(`${o.id} saved.`);
  }

  clone(l: AssetLinkRecord): void {
    const copy: AssetLinkRecord = { ...l, id: this.nextId(), createdOn: this.stamp(), history: [{ at: this.stamp(), by: 'You', action: `Cloned from ${l.id}` }], linked: l.linked.map((a) => ({ ...a })) };
    this.links = [copy, ...this.links];
    this.view_(copy);
    this.showToast(`Cloned as ${copy.id}.`);
  }

  remove(l: AssetLinkRecord): void {
    this.links = this.links.filter((x) => x.id !== l.id);
    this.selected.delete(l.id);
    if (this.openId === l.id) this.closeDetail();
    this.showToast(`${l.id} deleted.`);
  }

  private nextId(): string {
    const n = Math.max(0, ...this.links.map((l) => Number(l.id.replace('LNK-', '')) || 0)) + 1;
    return `LNK-${String(n).padStart(5, '0')}`;
  }

  private stamp(): string {
    const d = new Date();
    const mon = d.toLocaleString('en-GB', { month: 'short' });
    const p = (n: number) => String(n).padStart(2, '0');
    return `${p(d.getDate())}-${mon}-${d.getFullYear()} ${p(d.getHours())}:${p(d.getMinutes())}`;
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
    if (!primary || !d.linked.size || !d.from) return;
    const role = d.relationship.split(' ').pop()!.replace(/[()]/g, '');
    const created: AssetLinkRecord = {
      id: this.nextId(), primary: { ...primary }, relationship: d.relationship, level: d.level, status: 'Active', createdOn: this.stamp(),
      effectiveFrom: d.from, effectiveTo: d.to, description: d.description.trim(), usedIn: [], dependency: '',
      linked: [...d.linked].map((c) => { const a = this.register.find((x) => x.code === c)!; return child(a.code, a.name, a.type, role); }),
      history: [{ at: this.stamp(), by: 'You', action: `Link created with ${d.linked.size} asset${d.linked.size > 1 ? 's' : ''}` }],
    };
    this.links = [created, ...this.links];
    this.createOpen = false;
    this.view_(created);
    this.showToast(`${created.id} created.`);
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
