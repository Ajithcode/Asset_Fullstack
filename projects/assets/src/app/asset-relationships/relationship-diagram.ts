import { Component, EventEmitter, Input, OnChanges, Output } from '@angular/core';
import { CommonModule } from '@angular/common';
import { LucideAngularModule, Maximize2, Minus, Plus } from 'lucide-angular';
import { RelationshipRow, relType } from './relationships.model';

interface Node {
  tag: string;
  name: string;
  x: number;
  y: number;
}

interface Edge {
  r: RelationshipRow;
  d: string;
  lx: number;
  ly: number;
  label: string;
  color: string;
  dashed: boolean;
  arrow: boolean;
}

const NODE_W = 200;
const NODE_H = 60;
const COL = 300;
const ROW = 84;
const PAD = 40;

/**
 * Relationship network: assets as nodes, relationships as arrows (bidirectional ones without an arrow head), laid out
 * left to right in dependency order (the asset others depend on to the left). Arrows are coloured by relationship type. Pan by dragging, zoom with the wheel or the buttons; nodes and arrows are selectable.
 */
@Component({
  selector: 'app-relationship-diagram',
  standalone: true,
  imports: [CommonModule, LucideAngularModule],
  template: `
    <div class="rd" (wheel)="onWheel($event)" (pointerdown)="onDown($event)" (pointermove)="onMove($event)" (pointerup)="drag = null" (pointerleave)="drag = null">
      <svg class="rd-svg" [attr.viewBox]="viewBox" role="img" [attr.aria-label]="'Relationship diagram, ' + nodes.length + ' assets and ' + edges.length + ' relationships'">
        <defs>
          <marker *ngFor="let c of markerColors" [attr.id]="'rd-arrow-' + c.slice(1)" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="7" markerHeight="7" orient="auto-start-reverse">
            <path d="M0 0 L10 5 L0 10 z" [attr.fill]="c"></path>
          </marker>
        </defs>
        <g *ngFor="let e of edges; trackBy: byEdge" class="rd-edge" [class.is-sel]="e.r.id === selectedId" [class.is-dim]="dimEdge(e)" (click)="edgeSelect.emit(e.r.id); $event.stopPropagation()">
          <path class="rd-hit" [attr.d]="e.d"></path>
          <path class="rd-line" [attr.d]="e.d" [attr.stroke]="e.color" [attr.stroke-dasharray]="e.dashed ? '6 5' : null" [attr.marker-end]="e.arrow ? 'url(#rd-arrow-' + e.color.slice(1) + ')' : null"></path>
          <g [attr.transform]="'translate(' + e.lx + ',' + e.ly + ')'">
            <rect class="rd-label-bg" [attr.x]="-e.label.length * 3.2 - 6" y="-10" [attr.width]="e.label.length * 6.4 + 12" height="20" rx="10"></rect>
            <text class="rd-label" text-anchor="middle" y="4">{{ e.label }}</text>
          </g>
        </g>
        <g *ngFor="let n of nodes; trackBy: byNode" class="rd-node" [class.is-focus]="n.tag === focusTag" [class.is-dim]="dimNode(n)" [attr.transform]="'translate(' + n.x + ',' + n.y + ')'" (click)="nodeSelect.emit(n.tag); $event.stopPropagation()">
          <rect [attr.width]="nodeW" [attr.height]="nodeH" rx="10"></rect>
          <text class="rd-tag" x="14" y="24">{{ n.tag }}</text>
          <text class="rd-name" x="14" y="43">{{ n.name.length > 26 ? n.name.slice(0, 25) + '…' : n.name }}</text>
        </g>
      </svg>
      <div class="rd-tools">
        <button type="button" (click)="zoom(1.2); $event.stopPropagation()" aria-label="Zoom in"><lucide-icon [img]="icons.Plus" [size]="16"></lucide-icon></button>
        <button type="button" (click)="zoom(1 / 1.2); $event.stopPropagation()" aria-label="Zoom out"><lucide-icon [img]="icons.Minus" [size]="16"></lucide-icon></button>
        <button type="button" (click)="fit(); $event.stopPropagation()" aria-label="Fit to view"><lucide-icon [img]="icons.Maximize2" [size]="15"></lucide-icon></button>
      </div>
      <ul class="rd-legend" aria-label="Legend">
        <li *ngFor="let t of legend"><i [style.background]="t.color"></i>{{ t.code }}</li>
        <li><i class="rd-dash"></i>Inactive</li>
      </ul>
      <p *ngIf="!nodes.length" class="rd-empty">No relationships match the filters.</p>
    </div>
  `,
  styles: [`
    .rd { position: relative; height: 620px; border-radius: 10px; background: #f8f9fc; background-image: radial-gradient(#dfe3ec 1px, transparent 1px); background-size: 18px 18px; overflow: hidden; touch-action: none; cursor: grab; user-select: none; }
    .rd:active { cursor: grabbing; }
    .rd-svg { display: block; width: 100%; height: 100%; }
    .rd-node { cursor: pointer; }
    .rd-node rect { fill: #fff; stroke: #d9d6f5; stroke-width: 1.5; filter: drop-shadow(0 2px 4px rgba(15, 23, 42, 0.08)); }
    .rd-node:hover rect { stroke: #7c3aed; }
    .rd-node.is-focus rect { stroke: #4f2bd8; stroke-width: 3; }
    .rd-tag { font-size: 15px; font-weight: 800; fill: #1e1b4b; }
    .rd-name { font-size: 12.5px; fill: #4b5563; }
    .rd-edge { cursor: pointer; }
    .rd-hit { fill: none; stroke: transparent; stroke-width: 14; }
    .rd-line { fill: none; stroke-width: 2; }
    .rd-edge:hover .rd-line, .rd-edge.is-sel .rd-line { stroke-width: 3.5; }
    .rd-label-bg { fill: #fff; stroke: #e5e7eb; }
    .rd-edge.is-sel .rd-label-bg { stroke: #4f2bd8; }
    .rd-label { font-size: 11px; font-weight: 600; fill: #374151; }
    .is-dim { opacity: 0.22; }
    .rd-tools { position: absolute; right: 12px; top: 12px; display: flex; flex-direction: column; gap: 6px; }
    .rd-tools button { display: grid; place-items: center; width: 34px; height: 34px; border: 1px solid #e5e7eb; border-radius: 8px; background: #fff; color: #374151; cursor: pointer; }
    .rd-tools button:hover { color: #4f2bd8; border-color: #c9bdf7; }
    .rd-legend { position: absolute; left: 12px; bottom: 10px; display: flex; flex-wrap: wrap; gap: 6px 14px; margin: 0; padding: 6px 10px; list-style: none; border-radius: 8px; background: rgba(255, 255, 255, 0.92); font-size: 12px; color: #374151; }
    .rd-legend li { display: inline-flex; align-items: center; gap: 6px; }
    .rd-legend i { display: inline-block; width: 16px; height: 3px; border-radius: 2px; }
    .rd-legend .rd-dash { background: repeating-linear-gradient(90deg, #6b7280 0 4px, transparent 4px 7px); }
    .rd-empty { position: absolute; inset: 0; display: grid; place-items: center; margin: 0; color: #6b7280; }
  `],
})
export class RelationshipDiagram implements OnChanges {
  readonly icons = { Maximize2, Minus, Plus };
  readonly nodeW = NODE_W;
  readonly nodeH = NODE_H;
  markerColors: string[] = ['#9ca3af'];
  legend: { code: string; color: string }[] = [];

  @Input() relationships: RelationshipRow[] = [];
  /** Asset highlighted (its relationships stay bright, the rest is dimmed). */
  @Input() focusTag = '';
  @Input() selectedId: string | null = null;
  @Output() nodeSelect = new EventEmitter<string>();
  @Output() edgeSelect = new EventEmitter<string>();

  nodes: Node[] = [];
  edges: Edge[] = [];
  private bounds = { w: 800, h: 500 };
  private view = { x: 0, y: 0, w: 800, h: 500 };
  drag: { x: number; y: number; vx: number; vy: number; scale: number } | null = null;

  get viewBox(): string {
    return `${this.view.x} ${this.view.y} ${this.view.w} ${this.view.h}`;
  }

  ngOnChanges(): void {
    this.layout();
    this.fit();
  }

  byNode = (_: number, n: Node) => n.tag;
  byEdge = (_: number, e: Edge) => e.r.id;

  /** Columns by dependency order (longest path over directional links); rows by name within a column. */
  private layout(): void {
    const rels = this.relationships;
    const tags = [...new Set(rels.flatMap((r) => [r.source, r.target]))];
    const level = new Map(tags.map((t) => [t, 0]));
    const names = new Map<string, string>();
    for (const r of rels) {
      names.set(r.source, r.sourceName);
      names.set(r.target, r.targetName);
    }
    // Types where the main asset depends on the sub asset (Supporting / Parent Asset) are drawn sub asset first
    // Columns follow dependency links only (two-way "Connected" links don't push assets to the right)
    const flow = rels.filter((r) => relType(r.type).directional && relType(r.type).dependsOn).map((r) => (relType(r.type).dependsOn === 'sub' ? [r.target, r.source] : [r.source, r.target]));
    for (let i = 0; i < tags.length; i++) {
      let moved = false;
      for (const [a, b] of flow) {
        if (level.get(b)! < level.get(a)! + 1 && level.get(a)! + 1 < tags.length) {
          level.set(b, level.get(a)! + 1);
          moved = true;
        }
      }
      if (!moved) break;
    }
    const cols = new Map<number, string[]>();
    for (const t of tags) cols.set(level.get(t)!, [...(cols.get(level.get(t)!) ?? []), t]);
    const maxRows = Math.max(1, ...[...cols.values()].map((c) => c.length));
    this.nodes = [];
    for (const [lv, list] of cols) {
      list.sort();
      const offset = ((maxRows - list.length) * ROW) / 2;
      list.forEach((tag, i) => {
        this.nodes.push({ tag, name: names.get(tag) || tag, x: PAD + lv * COL, y: PAD + offset + i * ROW });
      });
    }
    const at = new Map(this.nodes.map((n) => [n.tag, n]));
    const pairCount = new Map<string, number>();
    this.edges = rels.map((r) => {
      const t = relType(r.type);
      const reverse = t.dependsOn === 'sub';
      const s = at.get(reverse ? r.target : r.source)!;
      const e = at.get(reverse ? r.source : r.target)!;
      const key = [s.tag, e.tag].sort().join('|');
      const k = pairCount.get(key) ?? 0;
      pairCount.set(key, k + 1);
      const bend = k * 26;
      let d: string;
      let lx: number;
      let ly: number;
      if (e.x > s.x) {
        const x1 = s.x + NODE_W, y1 = s.y + NODE_H / 2, x2 = e.x, y2 = e.y + NODE_H / 2;
        const mx = (x1 + x2) / 2;
        d = `M${x1},${y1} C${mx},${y1 + bend} ${mx},${y2 + bend} ${x2},${y2}`;
        lx = mx;
        ly = (y1 + y2) / 2 + bend;
      } else {
        // same column or backwards: arc around the right-hand side
        const x1 = s.x + NODE_W, y1 = s.y + NODE_H / 2, x2 = e.x + NODE_W, y2 = e.y + NODE_H / 2;
        const out = Math.max(x1, x2) + 70 + bend;
        d = `M${x1},${y1} C${out},${y1} ${out},${y2} ${x2},${y2}`;
        lx = out - 18;
        ly = (y1 + y2) / 2;
      }
      const label = reverse ? t.inverse : t.name;
      const color = r.status === 'Active' ? t.color : '#9ca3af';
      return { r, d, lx, ly, label, color, dashed: r.status !== 'Active', arrow: t.directional };
    });
    const types = [...new Set(rels.map((r) => r.type))].map((c) => ({ code: relType(c).name, color: relType(c).color }));
    this.legend = types;
    this.markerColors = [...new Set([...types.map((t) => t.color), '#9ca3af'])];
    const maxX = Math.max(400, ...this.nodes.map((n) => n.x + NODE_W)) + 140;
    const maxY = Math.max(300, ...this.nodes.map((n) => n.y + NODE_H)) + PAD;
    this.bounds = { w: maxX, h: maxY };
  }

  fit(): void {
    this.view = { x: 0, y: 0, w: this.bounds.w, h: this.bounds.h };
  }

  zoom(f: number, cx = this.view.x + this.view.w / 2, cy = this.view.y + this.view.h / 2): void {
    const w = Math.min(this.bounds.w * 4, Math.max(200, this.view.w / f));
    const h = (w / this.view.w) * this.view.h;
    this.view = { x: cx - ((cx - this.view.x) * w) / this.view.w, y: cy - ((cy - this.view.y) * h) / this.view.h, w, h };
  }

  onWheel(e: WheelEvent): void {
    e.preventDefault();
    const box = (e.currentTarget as HTMLElement).getBoundingClientRect();
    const cx = this.view.x + ((e.clientX - box.left) / box.width) * this.view.w;
    const cy = this.view.y + ((e.clientY - box.top) / box.height) * this.view.h;
    this.zoom(e.deltaY < 0 ? 1.15 : 1 / 1.15, cx, cy);
  }

  onDown(e: PointerEvent): void {
    if ((e.target as Element).closest('.rd-node, .rd-edge, .rd-tools')) return;
    const box = (e.currentTarget as HTMLElement).getBoundingClientRect();
    this.drag = { x: e.clientX, y: e.clientY, vx: this.view.x, vy: this.view.y, scale: this.view.w / box.width };
  }

  onMove(e: PointerEvent): void {
    if (!this.drag) return;
    this.view = { ...this.view, x: this.drag.vx - (e.clientX - this.drag.x) * this.drag.scale, y: this.drag.vy - (e.clientY - this.drag.y) * this.drag.scale };
  }

  dimNode(n: Node): boolean {
    return !!this.focusTag && n.tag !== this.focusTag && !this.relationships.some((r) => (r.source === this.focusTag && r.target === n.tag) || (r.target === this.focusTag && r.source === n.tag));
  }

  dimEdge(e: Edge): boolean {
    return !!this.focusTag && e.r.source !== this.focusTag && e.r.target !== this.focusTag;
  }
}
