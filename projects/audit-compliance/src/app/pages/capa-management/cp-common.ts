/* Shared helpers of the CAPA (Corrective / Preventive Action) and Inspection Compliance pages (agent key `cp`). */
import { Component, computed, input, model } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  Building2, CalendarDays, ChevronLeft, ChevronRight, CircleCheck, CircleX, ClipboardList, Clock, Cog, Droplet, Factory, Feather, FileText,
  FireExtinguisher, Forklift, Gauge, HardHat, Leaf, LucideAngularModule, LucideIconData, RefreshCw, Shield, Sun, TriangleAlert, Wind, Zap
} from 'lucide-angular';
import { rdIso } from 'shared-ui';
import { LIVE, today } from '../../api/ac-api';

const STYLES = ['../../shared/mnt-base.css', '../../kit/kit.css', './cp-common.css'];

/** "Today" for due / overdue checks: the designs are dated late Nov 2026 */
export const CP_TODAY = LIVE ? today() : rdIso('2026-11-27');
export const CP_PAGE_SIZES = [6, 10, 25, 50];

export type CpTone = 'green' | 'amber' | 'red' | 'blue' | 'purple' | 'grey' | 'teal' | 'pink' | 'orange';

const TONES: Record<string, CpTone> = {
  // statuses
  closed: 'green', 'in progress': 'blue', overdue: 'red', open: 'blue', planned: 'purple', scheduled: 'purple', 'action open': 'amber',
  compliant: 'green', 'non-compliant': 'red', partial: 'amber', pending: 'grey', effective: 'green', 'not effective': 'red',
  pass: 'green', fail: 'red', 'n/a': 'grey', active: 'green', draft: 'grey',
  // priorities
  high: 'red', medium: 'amber', low: 'green', critical: 'red',
  // sources
  'non-conformance': 'purple', 'audit finding': 'blue', inspection: 'green', incident: 'red', maintenance: 'orange',
  regulatory: 'purple', 'risk assessment': 'teal', 'customer complaint': 'pink',
  // categories
  safety: 'blue', calibration: 'blue', hse: 'green', environment: 'green', equipment: 'blue', security: 'blue', quality: 'teal',
  // inspection types
  statutory: 'blue', preventive: 'blue', operational: 'amber'
};

/** Pastel pill colour for a status / priority / source / category word */
export function cpTone(word: string): CpTone {
  return TONES[String(word).trim().toLowerCase()] ?? 'grey';
}

/** "2026-11-25" → "25 Nov 2026" */
export function isoLabel(iso: string | null | undefined): string {
  if (!iso) return '–';
  const [y, m, d] = iso.split('-').map(Number);
  return new Date(y!, m! - 1, d!).toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' });
}

/** "2026-11-25" → "25 Nov" */
export function isoShort(iso: string | null | undefined): string {
  if (!iso) return '–';
  const [y, m, d] = iso.split('-').map(Number);
  return new Date(y!, m! - 1, d!).toLocaleDateString('en-GB', { day: '2-digit', month: 'short' });
}

export function addDays(iso: string, days: number): string {
  const [y, m, d] = iso.split('-').map(Number);
  const dt = new Date(Date.UTC(y!, m! - 1, d! + days));
  return dt.toISOString().slice(0, 10);
}

/** True when an ISO date falls in the next 30 days (from CP_TODAY, inclusive) */
export function dueWithin30(iso: string): boolean {
  return iso >= CP_TODAY && iso <= addDays(CP_TODAY, 30);
}

/** Deterministic pseudo random numbers so the generated sample rows stay the same on every load */
export function seeded(seed: number): () => number {
  let a = seed >>> 0;
  return () => {
    a = (a + 0x6d2b79f5) >>> 0;
    let t = a;
    t = Math.imul(t ^ (t >>> 15), t | 1);
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

/** Shuffles a list with a seeded generator */
export function shuffle<T>(list: T[], rnd: () => number): T[] {
  const out = [...list];
  for (let i = out.length - 1; i > 0; i--) {
    const j = Math.floor(rnd() * (i + 1));
    [out[i], out[j]] = [out[j]!, out[i]!];
  }
  return out;
}

/** `count` copies of each value, e.g. spread({ Closed: 2, Open: 1 }) → ['Closed', 'Closed', 'Open'] */
export function spread<K extends string>(counts: Partial<Record<K, number>>): K[] {
  return (Object.keys(counts) as K[]).flatMap((k) => Array.from({ length: counts[k] ?? 0 }, () => k));
}

/** Rows of one page; the page is clamped to the last page */
export function pageRows<T>(rows: T[], page: number, size: number): T[] {
  const last = Math.max(1, Math.ceil(rows.length / size));
  const p = Math.min(Math.max(1, page), last);
  return rows.slice((p - 1) * size, p * size);
}

export interface Breakdown {
  name: string;
  total: number;
  closed: number;
  open: number;
  pct: number;
}

/** Counts per value of `key`, largest first; `isClosed` splits closed from open rows */
export function breakdown<T>(rows: T[], key: (r: T) => string, isClosed: (r: T) => boolean): Breakdown[] {
  const map = new Map<string, Breakdown>();
  for (const r of rows) {
    const name = key(r);
    const b = map.get(name) ?? { name, total: 0, closed: 0, open: 0, pct: 0 };
    b.total++;
    if (isClosed(r)) b.closed++; else b.open++;
    map.set(name, b);
  }
  const list = [...map.values()].sort((a, b) => b.total - a.total);
  const max = Math.max(1, ...list.map((b) => b.total));
  return list.map((b) => ({ ...b, pct: Math.round((b.total / max) * 100) }));
}

/* ---------- illustrations (stand in for the photos in the designs) ---------- */

export type ThumbKind =
  | 'extinguisher' | 'gauge' | 'ppe' | 'leak' | 'gear' | 'permit' | 'shield' | 'leaf' | 'sensor' | 'sop' | 'access' | 'spill'
  | 'generator' | 'ahu' | 'lift' | 'forklift' | 'pump' | 'electrical';

const KIND_WORDS: [RegExp, ThumbKind][] = [
  [/extinguisher/i, 'extinguisher'], [/gauge|meter/i, 'gauge'], [/generator|genset/i, 'generator'], [/\bahu\b|air handling|air condition|hvac/i, 'ahu'],
  [/forklift|truck|vehicle/i, 'forklift'], [/\blift\b|elevator/i, 'lift'], [/pump/i, 'pump'], [/\bups\b|transformer|electrical|switchgear|panel/i, 'electrical'],
  [/sensor|detector/i, 'sensor'], [/fire|alarm|safety/i, 'shield']
];

/** Picture of a registered asset, from its name or category; a cog when neither says. */
export function thumbOf(...texts: (string | null | undefined)[]): ThumbKind {
  for (const text of texts) {
    const hit = text && KIND_WORDS.find(([words]) => words.test(text));
    if (hit) return hit[1];
  }
  return 'gear';
}

const THUMBS: Record<ThumbKind, { icon: LucideIconData; tone: CpTone }> = {
  extinguisher: { icon: FireExtinguisher, tone: 'red' },
  gauge: { icon: Gauge, tone: 'grey' },
  ppe: { icon: HardHat, tone: 'amber' },
  leak: { icon: Droplet, tone: 'blue' },
  gear: { icon: Cog, tone: 'grey' },
  permit: { icon: ClipboardList, tone: 'purple' },
  shield: { icon: Shield, tone: 'blue' },
  leaf: { icon: Leaf, tone: 'teal' },
  sensor: { icon: Sun, tone: 'orange' },
  sop: { icon: FileText, tone: 'purple' },
  access: { icon: Building2, tone: 'teal' },
  spill: { icon: Feather, tone: 'purple' },
  generator: { icon: Factory, tone: 'amber' },
  ahu: { icon: Wind, tone: 'grey' },
  lift: { icon: Building2, tone: 'grey' },
  forklift: { icon: Forklift, tone: 'amber' },
  pump: { icon: Droplet, tone: 'red' },
  electrical: { icon: Zap, tone: 'amber' }
};

/** Tinted box with an icon for the asset / issue kind. `size` sm = table cell, lg = detail panel picture. */
@Component({
  selector: 'cp-thumb',
  standalone: true,
  imports: [LucideAngularModule],
  styleUrls: STYLES,
  template: `
    @if (size() === 'sm') {
      <span [class]="'cp-ico cp-ico--' + def().tone" aria-hidden="true"><lucide-icon [img]="def().icon" [size]="26" [strokeWidth]="1.8" /></span>
    } @else {
      <div [class]="'cp-pic cp-pic--' + def().tone" role="img" [attr.aria-label]="label() || kind()">
        <lucide-icon [img]="def().icon" [size]="96" [strokeWidth]="1.3" />
        @if (label()) { <span class="cp-pic-label">{{ label() }}</span> }
        @if (ok()) { <span class="cp-pic-ok"><lucide-icon [img]="CircleCheck" [size]="30" /></span> }
      </div>
    }
  `
})
export class CpThumb {
  readonly kind = input.required<ThumbKind>();
  readonly size = input<'sm' | 'lg'>('sm');
  readonly label = input('');
  readonly ok = input(false);
  protected readonly def = computed(() => THUMBS[this.kind()]);
  protected readonly CircleCheck = CircleCheck;
}

/* ---------- status pill with icon ---------- */

const STATUS_ICONS: Record<string, LucideIconData> = {
  Closed: CircleCheck, 'In Progress': RefreshCw, Overdue: TriangleAlert, Open: CalendarDays, Planned: Clock, Scheduled: Clock,
  Compliant: CircleCheck, 'Non-Compliant': CircleX, Partial: Clock, Pending: Clock, Effective: CircleCheck, 'Not Effective': CircleX
};

@Component({
  selector: 'cp-status',
  standalone: true,
  imports: [LucideAngularModule],
  styleUrls: STYLES,
  template: `
    <span [class]="'status cp-status status--' + tone()">
      @if (icons[value()] && !plain()) { <lucide-icon [img]="icons[value()]!" [size]="15" /> }{{ value() }}
    </span>
  `
})
export class CpStatus {
  readonly value = input.required<string>();
  readonly plain = input(false);
  protected readonly icons = STATUS_ICONS;
  protected readonly tone = computed(() => {
    const t = cpTone(this.value());
    return t === 'teal' || t === 'pink' || t === 'orange' ? 'grey' : t;
  });
}

/* ---------- pager: "Showing 1 – 6 of 128", 1 2 3 4 5 … 22, rows per page ---------- */

@Component({
  selector: 'cp-pager',
  standalone: true,
  imports: [FormsModule, LucideAngularModule],
  styleUrls: STYLES,
  template: `
    <div class="cp-pager">
      <span class="cp-showing">Showing {{ from() }} – {{ to() }} of {{ total() }}</span>
      <div class="cp-pages">
        <button type="button" class="cp-arrow" aria-label="Previous page" [disabled]="current() <= 1" (click)="page.set(current() - 1)"><lucide-icon [img]="ChevronLeft" [size]="18" /></button>
        @for (p of items(); track $index) {
          @if (p === 0) { <span class="cp-gap">…</span> }
          @else { <button type="button" [class.on]="p === current()" [attr.aria-current]="p === current() ? 'page' : null" (click)="page.set(p)">{{ p }}</button> }
        }
        <button type="button" class="cp-arrow" aria-label="Next page" [disabled]="current() >= last()" (click)="page.set(current() + 1)"><lucide-icon [img]="ChevronRight" [size]="18" /></button>
      </div>
      <label class="cp-rpp">Rows per page:
        <select class="select-sm" [ngModel]="size()" (ngModelChange)="size.set(+$event); page.set(1)">
          @for (s of sizes(); track s) { <option [ngValue]="s">{{ s }}</option> }
        </select>
      </label>
    </div>
  `
})
export class CpPager {
  readonly total = input.required<number>();
  readonly sizes = input<number[]>(CP_PAGE_SIZES);
  readonly page = model(1);
  readonly size = model(6);
  protected readonly last = computed(() => Math.max(1, Math.ceil(this.total() / this.size())));
  protected readonly current = computed(() => Math.min(Math.max(1, this.page()), this.last()));
  protected readonly from = computed(() => (this.total() ? (this.current() - 1) * this.size() + 1 : 0));
  protected readonly to = computed(() => Math.min(this.total(), this.current() * this.size()));
  /** Page numbers with 0 for a gap (…) */
  protected readonly items = computed(() => {
    const last = this.last();
    const cur = this.current();
    if (last <= 7) return Array.from({ length: last }, (_, i) => i + 1);
    const keep = new Set<number>([1, last, cur - 1, cur, cur + 1]);
    if (cur <= 4) [2, 3, 4, 5].forEach((p) => keep.add(p));
    if (cur >= last - 3) [last - 4, last - 3, last - 2, last - 1].forEach((p) => keep.add(p));
    const list = [...keep].filter((p) => p >= 1 && p <= last).sort((a, b) => a - b);
    const out: number[] = [];
    list.forEach((p, i) => {
      if (i && p - list[i - 1]! > 1) out.push(0);
      out.push(p);
    });
    return out;
  });
  protected readonly ChevronLeft = ChevronLeft;
  protected readonly ChevronRight = ChevronRight;
}
