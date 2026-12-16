import { Component, HostListener, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  Building,
  Building2,
  CalendarDays,
  Check,
  CloudUpload,
  Copy,
  Download,
  Ellipsis,
  Eye,
  FilePen,
  GitCompareArrows,
  Layers,
  ListFilter,
  LucideAngularModule,
  Maximize,
  Search,
  Send,
  Settings2,
  User,
  X
} from 'lucide-angular';
import { MapCanvas } from '../map-canvas/map-canvas';
import { MapsApiService } from '../maps-api.service';
import { MapStatus, MapVersion, STATUS_TONE, fmtDate, fmtTime } from '../maps.data';
import { MapsStore } from '../maps.store';
import { UploadDialog } from '../upload-dialog/upload-dialog';
import { MapSettings, cloneSettings, mergeSettings } from './settings';

/**
 * Versions & Publishing: pick the map (left), compare two versions side by side (centre), the selected version's
 * details and publishing workflow (right), and the version history table (bottom).
 * GET versions, POST versions (upload), POST versions/{v}/publish and /restore; the publishing options
 * (approval, download, watermark) are kept in the map settings.
 */
@Component({
  standalone: true,
  selector: 'app-maps-versions',
  imports: [FormsModule, LucideAngularModule, MapCanvas, UploadDialog],
  templateUrl: './versions.html',
  styleUrls: ['../../shared/admin-workspace.css', '../maps.css', './versions.css']
})
export class VersionsTab {
  readonly store = inject(MapsStore);
  private readonly api = inject(MapsApiService);
  readonly icons = {
    Building, Building2, CalendarDays, Check, CloudUpload, Copy, Download, Ellipsis, Eye, FilePen, GitCompareArrows, Layers, ListFilter,
    Maximize, Search, Send, Settings2, User, X
  };
  readonly statusFilters: ('' | MapStatus)[] = ['', 'Published', 'Draft', 'Archived'];

  /** Version shown on the right of the comparison and in Version Details. */
  selectedVersion: string | null = null;
  /** Version shown on the left of the comparison (defaults to the published one). */
  baseVersion: string | null = null;
  search = '';
  statusFilter: '' | MapStatus = '';
  showFilter = false;
  showAccess = false;
  menuFor: string | null = null;
  checked = new Set<string>();
  uploadOpen = false;
  preview: MapVersion | null = null;

  /**
   * Publishing & access. approval / download / watermark are the map settings' approval / allowDownload / watermark;
   * audience has no API field yet and stays on this page.
   */
  access = { audience: 'All Users', download: true, watermark: false, approval: true };
  private settings: MapSettings | null = null;

  date = fmtDate;
  time = fmtTime;

  constructor() {
    this.api.getSettings().subscribe({
      next: (dto) => {
        this.settings = mergeSettings(dto);
        this.access = { ...this.access, approval: this.settings.approval, download: this.settings.allowDownload, watermark: this.settings.watermark };
      },
      error: () => undefined
    });
  }

  @HostListener('document:click')
  closeMenus(): void {
    this.menuFor = null;
    this.showFilter = false;
  }

  toggleMenu(event: MouseEvent, v: string): void {
    event.stopPropagation();
    this.menuFor = this.menuFor === v ? null : v;
  }

  tone(s: MapStatus) {
    return STATUS_TONE[s];
  }

  stamp(iso: string | null | undefined): string {
    if (!iso) return '-';
    const t = this.time(iso);
    return `${this.date(iso)}${t ? ', ' + t : ''}`;
  }

  /* ===== Select map ===== */

  get parentId(): string {
    return this.store.parentIdOf();
  }

  get parents() {
    return this.store.floors.filter((f) => f.kind !== 'floor');
  }

  get floorsHere() {
    return this.store.floorsUnder(this.parentId);
  }

  parentLabel(label: string): string {
    return label.replace(/\s*>\s*/g, ' – ');
  }

  floorLabel(id: string): string {
    return (this.store.locationNode(id)?.label ?? id).replace(/\s*\(.*\)$/, '');
  }

  private resetPicks(): void {
    this.selectedVersion = this.baseVersion = null;
    this.checked = new Set();
  }

  pickParent(id: string): void {
    this.store.selectFloor(this.store.floorsUnder(id)[0]?.id ?? id);
    this.resetPicks();
  }

  pickFloor(id: string): void {
    this.store.selectFloor(id);
    this.resetPicks();
  }

  /* ===== Versions ===== */

  get published(): MapVersion | undefined {
    return this.store.versions.find((v) => v.status === 'Published') ?? this.store.currentVersion;
  }

  /** Right-hand / details version: the chosen one, else the newest draft, else the newest. */
  get selected(): MapVersion | undefined {
    const list = this.store.versions;
    return list.find((v) => v.version === this.selectedVersion) ?? list.find((v) => v.status === 'Draft') ?? list[0];
  }

  /** Left-hand version: the chosen one, else the published one (or the next one down when that is the selected). */
  get base(): MapVersion | undefined {
    const list = this.store.versions;
    const chosen = list.find((v) => v.version === this.baseVersion);
    if (chosen) return chosen;
    const pub = this.published;
    if (pub && pub.version !== this.selected?.version) return pub;
    return list.find((v) => v.version !== this.selected?.version) ?? pub;
  }

  get rows(): MapVersion[] {
    const q = this.search.trim().toLowerCase();
    return this.store.versions.filter(
      (v) =>
        (!this.statusFilter || v.status === this.statusFilter) &&
        (!q || `${v.version} ${v.status} ${v.description} ${v.changes.join(' ')} ${v.uploadedBy}`.toLowerCase().includes(q))
    );
  }

  summary(v: MapVersion): string {
    return v.description || v.changes.join(', ') || '-';
  }

  /** Only the published version has a publish date in the API (the plan's publishedAt). */
  publishedOn(v: MapVersion): string {
    return v.status === 'Published' ? this.stamp(this.store.currentPlan?.publishedAt ?? null) : '-';
  }

  select(v: MapVersion): void {
    this.selectedVersion = v.version;
    if (this.base?.version === v.version) this.baseVersion = null;
  }

  pickVersion(side: string, version: string): void {
    if (side === 'base') this.baseVersion = version;
    else this.selectedVersion = version;
  }

  toggleCheck(v: string): void {
    const next = new Set(this.checked);
    if (next.has(v)) next.delete(v);
    else next.add(v);
    this.checked = next;
  }

  get allChecked(): boolean {
    return this.rows.length > 0 && this.rows.every((v) => this.checked.has(v.version));
  }

  toggleAll(): void {
    this.checked = this.allChecked ? new Set() : new Set(this.rows.map((v) => v.version));
  }

  /* ===== Publishing workflow ===== */

  /** Steps shown for the selected version: done / current / todo. */
  step(name: 'Draft' | 'Review' | 'Approved' | 'Published'): 'done' | 'current' | 'todo' {
    const v = this.selected;
    if (!v) return 'todo';
    if (v.status === 'Published' || v.status === 'Archived') return 'done';
    if (name === 'Draft') return 'done';
    if (name === 'Review') return 'current';
    return 'todo';
  }

  submitForReview(): void {
    this.store.notify('The review workflow is not connected yet - use Publish Now to publish this version', 'info');
  }

  publish(v = this.selected): void {
    this.menuFor = null;
    if (!v || this.store.working) return;
    const ask =
      this.access.approval && v.status !== 'Published'
        ? `Publishing needs approval. Publish ${v.version} now as an administrator?`
        : `Publish ${v.version}? The version published now will be archived.`;
    if (!confirm(ask)) return;
    this.store.publishVersion(v.version, () => {
      this.selectedVersion = v.version;
      this.baseVersion = null;
    });
  }

  /** Copies the version as a new draft (POST versions/{version}/restore). */
  restore(v: MapVersion): void {
    this.menuFor = null;
    if (this.store.working) return;
    this.store.restoreVersion(v.version, (copy) => (this.selectedVersion = copy.version));
  }

  download(v: MapVersion): void {
    this.menuFor = null;
    this.store.download(v.fileUrl, v.fileName);
  }

  uploaded(version: string): void {
    this.uploadOpen = false;
    this.selectedVersion = version;
  }

  /** PUT settings with the publishing options (the rest of the settings is sent back unchanged). */
  saveAccess(): void {
    if (this.store.working) return;
    const next = cloneSettings(this.settings ?? mergeSettings(null));
    next.approval = this.access.approval;
    next.allowDownload = this.access.download;
    next.watermark = this.access.watermark;
    this.store.run(this.api.saveSettings(next), { pending: 'Saving…', success: 'Publishing settings saved', error: 'Could not save the publishing settings' }, (dto) => {
      this.settings = dto && typeof dto === 'object' ? mergeSettings(dto) : next;
      this.showAccess = false;
    });
  }

  /* ===== Export ===== */

  exportCsv(): void {
    const list = this.checked.size ? this.rows.filter((v) => this.checked.has(v.version)) : this.rows;
    const esc = (v: unknown) => {
      const t = String(v ?? '');
      return /[",\n]/.test(t) ? `"${t.replace(/"/g, '""')}"` : t;
    };
    const lines = [['Version', 'Status', 'Change Summary', 'Created By', 'Created On', 'Published On', 'File Name', 'Size (MB)']];
    for (const v of list) lines.push([v.version, v.status, this.summary(v), v.uploadedBy, this.stamp(v.uploadedOn), this.publishedOn(v), v.fileName, String(v.sizeMb)]);
    const url = URL.createObjectURL(new Blob(['﻿' + lines.map((l) => l.map(esc).join(',')).join('\r\n')], { type: 'text/csv;charset=utf-8' }));
    const a = document.createElement('a');
    a.href = url;
    a.download = `versions-${this.store.floorTitle().replace(/[^\w]+/g, '-')}.csv`;
    a.click();
    setTimeout(() => URL.revokeObjectURL(url), 5000);
  }
}
