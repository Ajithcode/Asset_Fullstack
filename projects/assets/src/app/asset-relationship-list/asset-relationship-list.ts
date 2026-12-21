import { Component, HostListener, OnDestroy, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router, RouterModule } from '@angular/router';
import { LucideAngularModule, ArrowLeft, Box, CalendarDays, ChevronDown, ChevronRight, Network, Plus, Search, Trash2, X } from 'lucide-angular';
import { ASSET_RECORDS, AssetRecord, SiteScopeService, assetLocation, findAsset } from 'shared-ui';
import { FROM_RELATIONSHIPS, UserRelationship, nowLocal, readUserRelationships, writeUserRelationships } from './user-relationships';
import { loadAssetDetail } from '../asset-details/asset-details';

type Step = 'main' | 'sub';

/** All the sub assets linked to one main asset: one row in the table. */
interface MainGroup {
  mainTag: string;
  links: UserRelationship[];
  /** Newest link, yyyy-MM-ddTHH:mm. */
  updatedAt: string;
}

/** A sub asset of a selected asset, as shown in the review popup. */
interface SubRow {
  tag: string;
  name: string;
  relation: string;
  category: string;
  location: string;
  /** In the asset register (its name links to its own details). */
  inRegister: boolean;
}

/** One selected asset with everything related to it. */
interface AssetPreview {
  asset: AssetRecord;
  subs: SubRow[];
  loading: boolean;
  /** Other assets ticked in the popup to link as sub assets (by tag), with the relationship type chosen for each. */
  picks: Map<string, string>;
  /** Search over the assets offered to link. */
  search: string;
}

const CURRENT_USER = 'Demo Admin';

/** Relationship types offered when linking sub assets from the Related Assets popup. */
const RELATIONSHIP_TYPES = ['Connected Asset', 'Supporting Asset', 'Component', 'Sub Asset'];

@Component({
  selector: 'app-asset-relationship-list',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterModule, LucideAngularModule],
  templateUrl: './asset-relationship-list.html',
  // Shares the asset pages' card, button, table and modal styles
  styleUrls: [
    '../asset-status-condition/asset-status-condition.css',
    '../asset-status-condition/asset-status-condition-panels.css',
    './asset-relationship-list.css',
  ],
})
export class AssetRelationshipList implements OnDestroy {
  readonly icons = { ArrowLeft, Box, CalendarDays, ChevronDown, ChevronRight, Network, Plus, Search, Trash2, X };
  readonly relationshipTypes = RELATIONSHIP_TYPES;

  relationships: UserRelationship[] = readUserRelationships();
  /** Opens the Relationships tab on these links rather than the asset's own data. */
  readonly fromRelationships = FROM_RELATIONSHIPS;

  /** Which picker is open; null when none is. */
  step: Step | null = null;
  /** Main assets ticked in the table on the page, in the order they were picked. */
  selectedMains: string[] = [];
  mainSearch = '';
  /** Main assets the open sub asset popup links to (the page selection, or one row's main asset). */
  mainTags: string[] = [];
  /** Open the last picked main asset's details page after saving (the "+ Asset Relationship" flow). */
  private openAfterSave = false;
  pickerSearch = '';
  /** Sub assets ticked in the sub picker. */
  readonly selectedSubs = new Set<string>();

  search = '';
  deleteId: number | null = null;
  /** Main asset whose links are all being removed. */
  deleteMain: string | null = null;
  /** Main assets whose sub asset list is open. */
  readonly expanded = new Set<string>();

  toast = '';
  private toastTimer?: ReturnType<typeof setTimeout>;
  private readonly router = inject(Router);
  /** Site chosen in the header */
  private readonly siteScope = inject(SiteScopeService);

  ngOnDestroy(): void {
    clearTimeout(this.toastTimer);
  }

  private write(): void {
    writeUserRelationships(this.relationships);
  }

  // ===== Lookups =====

  asset(tag: string): AssetRecord | undefined {
    return findAsset(tag);
  }

  /** The most recently picked main asset. */
  get mainTag(): string {
    return this.mainTags[this.mainTags.length - 1] ?? '';
  }

  get mainAsset(): AssetRecord | undefined {
    return findAsset(this.mainTag);
  }

  location(a: AssetRecord): string {
    return assetLocation(a);
  }

  /** Assets offered in the open popup: the sub asset popup leaves out the chosen main assets. */
  get pickerAssets(): AssetRecord[] {
    const q = this.pickerSearch.trim().toLowerCase();
    return ASSET_RECORDS.filter(
      (a) =>
        (this.step !== 'sub' || !this.mainTags.includes(a.tag)) &&
        (!q || [a.name, a.tag, a.category, assetLocation(a)].some((v) => v.toLowerCase().includes(q))),
    );
  }

  /** Chosen main assets this sub asset is already linked to. */
  linkedMains(subTag: string): string[] {
    return this.mainTags.filter((m) => this.relationships.some((r) => r.mainTag === m && r.subTag === subTag));
  }

  /** True when the sub asset is already linked to every chosen main asset (nothing left to add). */
  isLinked(subTag: string): boolean {
    return this.step === 'sub' && this.mainTags.length > 0 && this.linkedMains(subTag).length === this.mainTags.length;
  }

  get filtered(): UserRelationship[] {
    const q = this.search.trim().toLowerCase();
    if (!q) return this.relationships;
    return this.relationships.filter((r) =>
      [r.mainTag, r.subTag, findAsset(r.mainTag)?.name ?? '', findAsset(r.subTag)?.name ?? ''].some((v) => v.toLowerCase().includes(q)),
    );
  }

  /** Links whose main asset is at the header site. */
  get siteRelationships(): UserRelationship[] {
    return this.relationships.filter((r) => {
      const site = findAsset(r.mainTag)?.site;
      return !site || this.siteScope.matches(site);
    });
  }

  /** Links grouped by main asset, most recently changed first; a search keeps a group when its main or any sub asset matches. */
  get groups(): MainGroup[] {
    const q = this.search.trim().toLowerCase();
    const map = new Map<string, MainGroup>();
    for (const r of this.siteRelationships) {
      let g = map.get(r.mainTag);
      if (!g) map.set(r.mainTag, (g = { mainTag: r.mainTag, links: [], updatedAt: r.createdAt }));
      g.links.push(r);
      if (r.createdAt > g.updatedAt) g.updatedAt = r.createdAt;
    }
    const matches = (tag: string) => !q || tag.toLowerCase().includes(q) || (findAsset(tag)?.name ?? '').toLowerCase().includes(q);
    return [...map.values()]
      .filter((g) => matches(g.mainTag) || g.links.some((l) => matches(l.subTag)))
      .sort((a, b) => b.updatedAt.localeCompare(a.updatedAt));
  }

  /** Sub asset names that fit in the row before "+N more". */
  readonly previewCount = 2;

  toggleExpand(tag: string): void {
    if (this.expanded.has(tag)) this.expanded.delete(tag);
    else this.expanded.add(tag);
  }

  /** Opens the sub asset picker for a main asset that already has links. */
  addSubsTo(mainTag: string): void {
    this.mainTags = [mainTag];
    this.openAfterSave = false;
    this.pickerSearch = '';
    this.selectedSubs.clear();
    this.step = 'sub';
  }

  get deletingMain(): MainGroup | undefined {
    return this.deleteMain ? this.groups.find((g) => g.mainTag === this.deleteMain) ?? {
      mainTag: this.deleteMain, links: this.relationships.filter((r) => r.mainTag === this.deleteMain), updatedAt: '',
    } : undefined;
  }

  confirmDeleteMain(): void {
    const tag = this.deleteMain;
    if (!tag) return;
    const n = this.relationships.filter((r) => r.mainTag === tag).length;
    this.relationships = this.relationships.filter((r) => r.mainTag !== tag);
    this.write();
    this.expanded.delete(tag);
    this.deleteMain = null;
    this.showToast(`${n} sub asset${n === 1 ? '' : 's'} unlinked from ${tag}.`);
  }

  get deleting(): UserRelationship | undefined {
    return this.relationships.find((r) => r.id === this.deleteId);
  }

  // ===== Flow =====

  /** Assets listed in the main asset table on the page. */
  get mainList(): AssetRecord[] {
    const q = this.mainSearch.trim().toLowerCase();
    return ASSET_RECORDS.filter((a) => !q || a.name.toLowerCase().includes(q) || a.tag.toLowerCase().includes(q));
  }

  isMain(tag: string): boolean {
    return this.selectedMains.includes(tag);
  }

  toggleMain(a: AssetRecord): void {
    this.selectedMains = this.isMain(a.tag) ? this.selectedMains.filter((t) => t !== a.tag) : [...this.selectedMains, a.tag];
  }

  get allMainsChecked(): boolean {
    return this.mainList.length > 0 && this.mainList.every((a) => this.isMain(a.tag));
  }

  toggleAllMains(on: boolean): void {
    const tags = this.mainList.map((a) => a.tag);
    this.selectedMains = on ? [...this.selectedMains, ...tags.filter((t) => !this.isMain(t))] : this.selectedMains.filter((t) => !tags.includes(t));
  }

  clearMains(): void {
    this.selectedMains = [];
  }

  /** Review popup: each selected asset with its sub assets, category and location. */
  previews: AssetPreview[] | null = null;

  /** Opens the review popup for the assets ticked on the page and loads what is related to them. */
  nextToSubs(): void {
    const assets = this.selectedMains.map((t) => findAsset(t)).filter((a): a is AssetRecord => !!a);
    if (!assets.length) return;
    const previews: AssetPreview[] = assets.map((asset) => ({ asset, subs: [], loading: true, picks: new Map(), search: '' }));
    this.previews = previews;
    for (const p of previews) {
      loadAssetDetail(p.asset.tag).then((detail) => {
        const rows: SubRow[] = [];
        const parts = detail?.relationships.parts ?? [];
        // Sub assets: the asset's own child links (components, connected and supporting equipment)...
        for (const l of detail?.relationships.links ?? []) {
          if (l.direction !== 'Child' || l.status !== 'Active') continue;
          const reg = findAsset(l.tag);
          const part = parts.find((x) => x.tag === l.tag);
          rows.push({
            tag: l.tag, name: reg?.name ?? part?.name ?? l.tag, relation: l.type,
            category: reg?.category ?? part?.category ?? '-', location: reg ? assetLocation(reg) : part?.location ?? '-', inRegister: !!reg,
          });
        }
        // ...and sub assets linked on this page
        for (const r of this.relationships) {
          const reg = findAsset(r.subTag);
          if (r.mainTag !== p.asset.tag || !reg || rows.some((x) => x.tag === r.subTag)) continue;
          rows.push({ tag: reg.tag, name: reg.name, relation: 'Sub Asset', category: reg.category, location: assetLocation(reg), inRegister: true });
        }
        p.subs = rows;
        p.loading = false;
      });
    }
  }

  /** Assets the popup offers to link to this asset: every other asset not already among its sub assets. */
  candidates(p: AssetPreview): AssetRecord[] {
    const linked = new Set(p.subs.map((s) => s.tag));
    const q = p.search.trim().toLowerCase();
    return ASSET_RECORDS.filter(
      (a) =>
        a.tag !== p.asset.tag &&
        !linked.has(a.tag) &&
        (!q || [a.name, a.tag, a.category, a.type, assetLocation(a), a.custodian, a.status, a.criticality].some((v) => v.toLowerCase().includes(q))),
    );
  }

  togglePick(p: AssetPreview, a: AssetRecord): void {
    if (p.picks.has(a.tag)) p.picks.delete(a.tag);
    else p.picks.set(a.tag, 'Sub Asset');
  }

  setPickType(p: AssetPreview, a: AssetRecord, type: string): void {
    p.picks.set(a.tag, type);
  }

  allPicked(p: AssetPreview): boolean {
    const list = this.candidates(p);
    return list.length > 0 && list.every((a) => p.picks.has(a.tag));
  }

  togglePickAll(p: AssetPreview, on: boolean): void {
    for (const a of this.candidates(p)) {
      if (on && !p.picks.has(a.tag)) p.picks.set(a.tag, 'Sub Asset');
      if (!on) p.picks.delete(a.tag);
    }
  }

  /** Ticked assets across the popup, for the footer. */
  get pickCount(): number {
    return (this.previews ?? []).reduce((n, p) => n + p.picks.size, 0);
  }

  statusClass(status: string): string {
    return 'st--' + status.toLowerCase().replace(/\s+/g, '-');
  }

  criticalityClass(c: string): string {
    return 'crit--' + c.toLowerCase();
  }

  /** Assets the popup offers to link to this asset: every other asset not already among its sub assets. */
  candidates(p: AssetPreview): PickAsset[] {
    const linked = new Set(p.subs.map((s) => s.sub.assetRegistrationId).filter(Boolean));
    const q = p.search.trim().toLowerCase();
    return this.assets.filter(
      (a) =>
        a.tag !== p.asset.tag &&
        !linked.has(a.tag) &&
        (!q || [a.name, a.tag, a.assetTag, a.category, a.type, a.location, a.custodian, a.status, a.criticality].some((v) => v.toLowerCase().includes(q))),
    );
  }

  togglePick(p: AssetPreview, a: PickAsset): void {
    if (p.picks.has(a.tag)) p.picks.delete(a.tag);
    else p.picks.set(a.tag, 'Sub Asset');
  }

  setPickType(p: AssetPreview, a: PickAsset, type: string): void {
    p.picks.set(a.tag, type);
  }

  allPicked(p: AssetPreview): boolean {
    const list = this.candidates(p);
    return list.length > 0 && list.every((a) => p.picks.has(a.tag));
  }

  togglePickAll(p: AssetPreview, on: boolean): void {
    for (const a of this.candidates(p)) {
      if (on && !p.picks.has(a.tag)) p.picks.set(a.tag, 'Sub Asset');
      if (!on) p.picks.delete(a.tag);
    }
  }

  /** Ticked assets across the popup, for the footer. */
  get pickCount(): number {
    return (this.previews ?? []).reduce((n, p) => n + p.picks.size, 0);
  }

  statusClass(status: string): string {
    return 'st--' + status.toLowerCase().replace(/\s+/g, '-');
  }

  criticalityClass(c: string): string {
    return 'crit--' + c.toLowerCase();
  }

  closePreview(): void {
    this.previews = null;
  }

  /**
   * Submit: links the assets ticked in the popup as sub assets, then opens the details page with one diagram per
   * selected asset; the most recently selected one is active.
   */
  submitPreview(): void {
    const list = this.previews ?? [];
    const tags = list.map((p) => p.asset.tag);
    const last = tags[tags.length - 1];
    if (!last) return;
    const linked = this.pickCount;
    if (linked) {
      let id = Math.max(0, ...this.relationships.map((r) => r.id));
      const at = nowLocal();
      const added: UserRelationship[] = [];
      for (const p of list) {
        for (const [subTag, relationshipType] of p.picks) {
          if (this.relationships.some((r) => r.mainTag === p.asset.tag && r.subTag === subTag)) continue;
          added.push({ id: ++id, mainTag: p.asset.tag, subTag, relationshipType, createdBy: CURRENT_USER, createdAt: at });
        }
      }
      this.relationships = [...added.reverse(), ...this.relationships];
      this.write();
      this.showToast(`${linked} sub asset${linked === 1 ? '' : 's'} linked.`);
    }
    this.previews = null;
    this.selectedMains = [];
    this.router.navigate(['/assets/relationships'], { queryParams: { tag: last, tags: tags.join(','), from: FROM_RELATIONSHIPS } });
  }

  /** "Change" in the popup: back to the table on the page, keeping the ticked main assets. */
  backToMain(): void {
    this.closePicker();
  }

  toggleSub(a: AssetRecord): void {
    if (this.isLinked(a.tag)) return;
    if (this.selectedSubs.has(a.tag)) this.selectedSubs.delete(a.tag);
    else this.selectedSubs.add(a.tag);
  }

  /** Sub assets in the current (searched) list that can still be linked. */
  private get selectable(): AssetRecord[] {
    return this.pickerAssets.filter((a) => !this.isLinked(a.tag));
  }

  get allSelected(): boolean {
    return this.selectable.length > 0 && this.selectable.every((a) => this.selectedSubs.has(a.tag));
  }

  toggleAll(on: boolean): void {
    this.selectable.forEach((a) => (on ? this.selectedSubs.add(a.tag) : this.selectedSubs.delete(a.tag)));
  }

  /** Links every ticked sub asset to every chosen main asset (pairs that already exist are skipped). */
  addSubs(): void {
    const subs = ASSET_RECORDS.filter((a) => this.selectedSubs.has(a.tag) && !this.isLinked(a.tag));
    if (!subs.length || !this.mainTags.length) return;
    let id = Math.max(0, ...this.relationships.map((r) => r.id));
    const at = nowLocal();
    const added: UserRelationship[] = [];
    for (const main of this.mainTags) {
      for (const sub of subs) {
        if (sub.tag === main || this.relationships.some((r) => r.mainTag === main && r.subTag === sub.tag)) continue;
        added.push({ id: ++id, mainTag: main, subTag: sub.tag, createdBy: CURRENT_USER, createdAt: at });
      }
    }
    this.relationships = [...added.reverse(), ...this.relationships];
    this.write();
    this.mainTags.forEach((m) => this.expanded.add(m));
    const mains = this.mainTags.length;
    this.showToast(
      mains === 1
        ? `${subs.length} sub asset${subs.length === 1 ? '' : 's'} linked to ${this.mainAsset?.name} (${this.mainTag}).`
        : `${added.length} links saved for ${mains} main assets.`,
    );
    const open = this.openAfterSave ? this.mainTag : '';
    if (this.openAfterSave) this.selectedMains = [];
    this.closePicker();
    // Show the most recently picked main asset with its new sub assets
    if (open) this.router.navigate(['/assets/relationships'], { queryParams: { tag: open, from: FROM_RELATIONSHIPS } });
  }

  closePicker(): void {
    this.step = null;
    this.pickerSearch = '';
    this.selectedSubs.clear();
    this.mainTags = [];
    this.openAfterSave = false;
  }

  confirmDelete(): void {
    const r = this.deleting;
    if (!r) return;
    this.relationships = this.relationships.filter((x) => x.id !== r.id);
    this.write();
    this.deleteId = null;
    this.showToast('Relationship removed.');
  }

  @HostListener('document:keydown.escape')
  onEscape(): void {
    this.closePreview();
    this.closePicker();
    this.deleteId = null;
    this.deleteMain = null;
  }

  private showToast(message: string): void {
    // shared toast: durations, hover-pause and close button live in shared-ui (toast.ts)
    pushToast(message);
  }
}
