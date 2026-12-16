import { Component, EventEmitter, Input, Output, inject } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ChevronDown, ChevronRight, ListFilter, LucideAngularModule, Search } from 'lucide-angular';
import { KIND_ICONS, SiteNode } from '../maps.data';
import { MapsStore } from '../maps.store';

/**
 * Organization > site > building > floor > zone tree (from Master Data Management) with search. Sites, buildings and
 * floors are selectable, since floor plans can hang on any of them; a zone opens its floor's plan and is the one Draw
 * Zone draws. The caret folds a branch. Counts = floor plans on the node; zones show "Drawn" once outlined.
 */
@Component({
  standalone: true,
  selector: 'app-site-tree',
  imports: [FormsModule, NgTemplateOutlet, LucideAngularModule],
  template: `
    <div class="tree-tools">
      <label class="search">
        <lucide-icon [img]="icons.Search" [size]="15"></lucide-icon>
        <input [placeholder]="placeholder" [attr.aria-label]="placeholder" [(ngModel)]="query" />
      </label>
      <button type="button" class="icon-btn" aria-label="Filter" title="Only floors with floor plans" [class.on]="floorsOnly" (click)="floorsOnly = !floorsOnly">
        <lucide-icon [img]="icons.ListFilter" [size]="16"></lucide-icon>
      </button>
    </div>
    @if (store.treeLoading) {
      <p class="tree-note">Loading locations…</p>
    } @else if (store.treeEmpty) {
      <p class="tree-note">{{ store.treeError || 'No sites yet — add sites, buildings and floors in Master Data Management.' }}</p>
      @if (store.treeError) {
        <button type="button" class="retry" (click)="store.loadTree()">Retry</button>
      }
    } @else if (store.tree) {
      <ul class="tree" role="tree">
        <ng-container *ngTemplateOutlet="branch; context: { $implicit: store.tree, depth: 0 }"></ng-container>
      </ul>
    }

    <ng-template #branch let-node let-depth="depth">
      @if (matches(node)) {
        <li role="treeitem" [attr.aria-expanded]="node.children ? isOpen(node) : null" [attr.aria-selected]="isActive(node)">
          <div
            class="node"
            [class.node--floor]="node.kind === 'floor'"
            [class.node--zone]="node.kind === 'zone'"
            [class.active]="isActive(node)"
            [title]="node.kind === 'zone' ? zoneHint(node) : node.label"
            [style.padding-left.px]="depth * 16 + 4"
            (click)="onNode(node)"
          >
            <span class="node__caret" (click)="toggle($event, node)">
              @if (node.children?.length) {
                <lucide-icon [img]="isOpen(node) ? icons.ChevronDown : icons.ChevronRight" [size]="14"></lucide-icon>
              }
            </span>
            <lucide-icon class="node__icon" [img]="kindIcon(node)" [size]="15"></lucide-icon>
            <span class="node__label">{{ node.label }}</span>
            @if (node.kind === 'zone') {
              @if (drawn(node)) { <span class="node__drawn">Drawn</span> }
            } @else if (node.kind !== 'org') {
              <span class="node__count">{{ count(node) }}</span>
            }
          </div>
          @if (node.children?.length && isOpen(node)) {
            <ul role="group">
              @for (c of node.children; track c.id) {
                <ng-container *ngTemplateOutlet="branch; context: { $implicit: c, depth: depth + 1 }"></ng-container>
              }
            </ul>
          }
        </li>
      }
    </ng-template>
  `,
  styles: `
    :host { display: block; }
    .tree-tools { display: flex; gap: 8px; margin-bottom: 10px; }
    .search { flex: 1; min-width: 0; height: 36px; display: flex; align-items: center; gap: 8px; padding: 0 10px;
      border: 1px solid #e6e8ef; border-radius: 10px; color: #94a3b8; background: #fff; }
    .search input { flex: 1; min-width: 0; border: 0; outline: 0; font: inherit; color: #0f172a; background: transparent; }
    .icon-btn { display: grid; place-items: center; width: 36px; height: 36px; border: 1px solid #e6e8ef; border-radius: 10px;
      background: #fff; color: #475569; cursor: pointer; }
    .icon-btn.on { border-color: #5b2aa8; color: #5b2aa8; background: #f3effc; }
    ul { list-style: none; margin: 0; padding: 0; }
    .node { display: flex; align-items: center; gap: 6px; height: 32px; padding-right: 6px; border-radius: 8px; cursor: pointer; color: #1e293b; }
    .node:hover { background: #faf9fe; }
    .node.active { background: #ede7fb; color: #5b2aa8; font-weight: 700; }
    .node__caret { display: grid; place-items: center; width: 14px; min-height: 20px; color: #64748b; }
    .node__icon { color: #5b2aa8; }
    .node--floor .node__icon { color: #7c6bb0; }
    .node--zone { height: 30px; font-size: 0.813rem; color: #334155; }
    .node--zone .node__icon { color: #0d9488; }
    .node__drawn { padding: 1px 7px; border-radius: 999px; background: #dcfce7; color: #15803d; font-size: 0.656rem; font-weight: 600; }
    .node__label { flex: 1; min-width: 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    .node__count { min-width: 20px; padding: 0 6px; border-radius: 6px; background: #f1f5f9; font-size: 0.688rem; text-align: center; color: #475569; }
    .node.active .node__count { background: #fff; color: #5b2aa8; }
    .tree-note { margin: 8px 4px; font-size: 0.781rem; color: #64748b; line-height: 1.45; }
    .retry { margin: 0 4px; padding: 4px 10px; border: 1px solid #e6e8ef; border-radius: 8px; background: #fff; font: inherit; font-size: 0.75rem; cursor: pointer; }
  `
})
export class SiteTree {
  readonly store = inject(MapsStore);
  readonly icons = { ChevronDown, ChevronRight, ListFilter, Search };

  @Input() placeholder = 'Search maps, sites or floors...';
  /** Floor Plans tab: counts (and the "only floors with plans" filter) consider published plans only. */
  @Input() publishedOnly = false;
  @Output() floorSelect = new EventEmitter<string>();

  query = '';
  /** Filter button: hide floors that hold no floor plans. */
  floorsOnly = false;
  private closed = new Set<string>();

  /** Floor plans on the node (published ones only when publishedOnly). */
  count(node: SiteNode): number {
    return this.publishedOnly
      ? this.store.floorPlans.filter((p) => p.locationId === node.id && p.status === 'Published').length
      : this.store.countOf(node.id);
  }

  kindIcon(node: SiteNode) {
    return KIND_ICONS[node.kind];
  }

  isOpen(node: SiteNode): boolean {
    return !!this.query.trim() || !this.closed.has(node.id);
  }

  onNode(node: SiteNode): void {
    if (node.kind === 'org') {
      this.flip(node.id);
      return;
    }
    if (node.kind === 'zone') {
      this.store.selectMdmZone(node.id);
      if (node.locationId) this.floorSelect.emit(node.locationId);
      return;
    }
    this.closed.delete(node.id);
    this.store.selectFloor(node.id);
    this.floorSelect.emit(node.id);
  }

  /** A zone is active when it is the picked Master Data zone; a location when it is selected and no zone is. */
  isActive(node: SiteNode): boolean {
    return node.kind === 'zone' ? node.id === this.store.selectedMdmZoneId : node.id === this.store.selectedFloorId && !this.store.selectedMdmZoneId;
  }

  /** Drawn on the plan shown now (only known for the selected floor's plan). */
  drawn(node: SiteNode): boolean {
    return node.locationId === this.store.selectedFloorId && !!this.store.drawnZoneOf(node);
  }

  zoneHint(node: SiteNode): string {
    return this.drawn(node) ? `${node.label} - drawn on the map` : `${node.label} - select, then use Draw Zone`;
  }

  toggle(event: MouseEvent, node: SiteNode): void {
    if (!node.children?.length) return;
    event.stopPropagation();
    this.flip(node.id);
  }

  private flip(id: string): void {
    if (this.closed.has(id)) this.closed.delete(id);
    else this.closed.add(id);
  }

  matches(node: SiteNode): boolean {
    const q = this.query.trim().toLowerCase();
    const self = (!q || node.label.toLowerCase().includes(q)) && (!this.floorsOnly || node.kind !== 'floor' || this.count(node) > 0);
    return self || !!node.children?.some((c) => this.matches(c));
  }
}
