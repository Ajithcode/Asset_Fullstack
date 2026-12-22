/** Shared building blocks of the Compliance Management pages built by cm1 (Regulatory Authority, Regulation / Standard, Certification). */
import { Component, EventEmitter, Input, Output, computed, input, model } from '@angular/core';
import { ChevronLeft, ChevronRight, CircleCheck, CircleX, LucideAngularModule, LucideIconData, RefreshCw, TriangleAlert, X } from 'lucide-angular';
import { Crumb } from '../../kit';

const STYLES = ['../../shared/mnt-base.css', '../../kit/kit.css', './cm1-common.css'];

export const CM_MODULE_LINK = '/audit-compliance/compliance-management';

export function cmCrumbs(page: string): Crumb[] {
  return [
    { label: 'Audit & Compliance', link: '/audit-compliance' },
    { label: 'Compliance Management', link: CM_MODULE_LINK },
    { label: page }
  ];
}

export type Cm1Tone = 'green' | 'amber' | 'red' | 'blue' | 'purple' | 'grey';

const TONES: Record<string, Cm1Tone> = {
  active: 'green', compliant: 'green', valid: 'green', met: 'green', current: 'green', completed: 'green', done: 'green',
  partial: 'amber', 'partially compliant': 'amber', expiring: 'amber', 'due soon': 'amber', pending: 'amber', 'review due': 'amber',
  'non-compliant': 'red', expired: 'red', overdue: 'red', obsolete: 'grey',
  'under renewal': 'purple', 'in progress': 'blue', scheduled: 'blue', upcoming: 'blue',
  inactive: 'grey', 'not started': 'grey', 'not applicable': 'grey'
};

export function cm1Tone(status: string): Cm1Tone {
  return TONES[String(status).trim().toLowerCase()] ?? 'grey';
}

export function pageRows<T>(rows: T[], page: number, size: number): T[] {
  const last = Math.max(1, Math.ceil(rows.length / size));
  const p = Math.min(Math.max(1, page), last);
  return rows.slice((p - 1) * size, p * size);
}

const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];

/** "2027-03-14" → "14 Mar 2027" */
export function isoLabel(iso: string): string {
  const [y, m, d] = iso.split('-').map(Number);
  if (!y || !m || !d) return iso || '–';
  return `${String(d).padStart(2, '0')} ${MONTHS[m - 1]} ${y}`;
}

/** Whole days from `from` to `to` (ISO dates) */
export function daysBetween(from: string, to: string): number {
  return Math.round((Date.parse(`${to}T00:00:00Z`) - Date.parse(`${from}T00:00:00Z`)) / 86_400_000);
}

export function addMonthsIso(iso: string, months: number): string {
  const d = new Date(`${iso}T00:00:00Z`);
  d.setUTCMonth(d.getUTCMonth() + months);
  return d.toISOString().slice(0, 10);
}

/* ---------- KPI strip (white cards, tinted icon box) ---------- */

export interface Cm1Kpi {
  label: string;
  value: string;
  suffix?: string;
  icon: LucideIconData;
  tone: 'purple' | 'blue' | 'green' | 'amber' | 'red';
}

@Component({
  selector: 'ac-cm1-kpis',
  standalone: true,
  imports: [LucideAngularModule],
  styleUrls: STYLES,
  template: `
    <section class="cm-kpis" [style.--n]="items.length" aria-label="Key figures">
      @for (k of items; track k.label) {
        <div class="cm-kpi">
          <span [class]="'cm-kpi-icon cm-kpi-icon--' + k.tone"><lucide-icon [img]="k.icon" [size]="28" /></span>
          <span class="cm-kpi-text">
            <span class="cm-kpi-label">{{ k.label }}</span>
            <span class="cm-kpi-value">{{ k.value }}@if (k.suffix) { <small>{{ k.suffix }}</small> }</span>
          </span>
        </div>
      }
    </section>
  `
})
export class Cm1Kpis {
  @Input({ required: true }) items: Cm1Kpi[] = [];
}

/* ---------- Tab bars ---------- */

export interface Cm1Tab<K extends string = string> {
  key: K;
  label: string;
  icon: LucideIconData;
}

@Component({
  selector: 'ac-cm1-tabs',
  standalone: true,
  imports: [LucideAngularModule],
  styleUrls: STYLES,
  template: `
    <div [class]="'cm-tabs cm-tabs--' + variant()" role="tablist">
      @for (t of tabs(); track t.key) {
        <button type="button" role="tab" class="cm-tab" [class.active]="t.key === active()" [attr.aria-selected]="t.key === active()" (click)="active.set(t.key)">
          <lucide-icon [img]="t.icon" [size]="variant() === 'main' ? 18 : 16" />{{ t.label }}
        </button>
      }
    </div>
  `
})
export class Cm1Tabs {
  readonly tabs = input.required<Cm1Tab[]>();
  readonly variant = input<'main' | 'inner'>('main');
  readonly active = model.required<string>();
}

/* ---------- Status pill ---------- */

@Component({
  selector: 'ac-cm1-status',
  standalone: true,
  imports: [LucideAngularModule],
  styleUrls: STYLES,
  template: `
    <span [class]="'cm-status cm-status--' + tone() + (large() ? ' cm-status--lg' : '')">
      @if (icon()) { <lucide-icon [img]="iconOf()" [size]="large() ? 18 : 14" /> }{{ value() }}
    </span>
  `
})
export class Cm1Status {
  readonly value = input.required<string>();
  readonly icon = input(true);
  readonly large = input(false);
  protected readonly tone = computed(() => cm1Tone(this.value()));
  protected readonly iconOf = computed(() => {
    switch (this.tone()) {
      case 'green': return CircleCheck;
      case 'amber': return TriangleAlert;
      case 'red': return CircleX;
      case 'purple': return RefreshCw;
      default: return CircleCheck;
    }
  });
}

/* ---------- Logo stand-in (emblems, ISO, TÜV …) ---------- */

export type Cm1LogoTone = 'red' | 'gold' | 'blue' | 'navy' | 'green' | 'teal' | 'purple' | 'grey';

export interface Cm1LogoSpec {
  /** Short text such as "ISO", "NHS" or "TÜV"; when empty the icon is shown */
  text?: string;
  icon?: LucideIconData;
  tone: Cm1LogoTone;
  /** Circle badge (ISO / TÜV / HACCP) instead of a soft rounded square */
  round?: boolean;
}

@Component({
  selector: 'ac-cm1-logo',
  standalone: true,
  imports: [LucideAngularModule],
  styleUrls: STYLES,
  template: `
    <span [class]="'cm-logo cm-logo--' + spec().tone + (spec().round ? ' cm-logo--round' : '')" [style.--s.px]="size()" aria-hidden="true">
      @if (spec().text) { <b [style.font-size.px]="size() * (spec().text!.length > 3 ? 0.27 : 0.34)">{{ spec().text }}</b> }
      @else if (spec().icon) { <lucide-icon [img]="spec().icon!" [size]="size() * 0.56" /> }
    </span>
  `
})
export class Cm1Logo {
  readonly spec = input.required<Cm1LogoSpec>();
  readonly size = input(38);
}

/* ---------- Pager ---------- */

@Component({
  selector: 'ac-cm1-pager',
  standalone: true,
  imports: [LucideAngularModule],
  styleUrls: STYLES,
  template: `
    <div class="cm-pager">
      <span>Showing {{ from() }} – {{ to() }} of {{ total() }}</span>
      <span class="cm-pages">
        <button type="button" class="cm-pg-arrow" aria-label="Previous page" [disabled]="current() <= 1" (click)="page.set(current() - 1)"><lucide-icon [img]="ChevronLeft" [size]="18" /></button>
        @for (p of pages(); track $index) {
          @if (p === 0) { <span class="cm-pg-gap">…</span> }
          @else { <button type="button" class="cm-pg" [class.on]="p === current()" [attr.aria-current]="p === current() ? 'page' : null" (click)="page.set(p)">{{ p }}</button> }
        }
        <button type="button" class="cm-pg-arrow" aria-label="Next page" [disabled]="current() >= last()" (click)="page.set(current() + 1)"><lucide-icon [img]="ChevronRight" [size]="18" /></button>
      </span>
      <label class="cm-rpp">Rows per page:
        <select class="select-sm" [value]="'' + size()" (change)="setSize($any($event.target).value)">
          @for (s of sizes(); track s) { <option [value]="'' + s">{{ s }}</option> }
        </select>
      </label>
    </div>
  `
})
export class Cm1Pager {
  readonly total = input.required<number>();
  readonly sizes = input<number[]>([6, 10, 20]);
  readonly page = model(1);
  readonly size = model(6);
  protected readonly last = computed(() => Math.max(1, Math.ceil(this.total() / this.size())));
  protected readonly current = computed(() => Math.min(Math.max(1, this.page()), this.last()));
  protected readonly from = computed(() => (this.total() ? (this.current() - 1) * this.size() + 1 : 0));
  protected readonly to = computed(() => Math.min(this.total(), this.current() * this.size()));
  /** Page numbers; 0 marks an ellipsis (1 2 3 4 5 … 10) */
  protected readonly pages = computed(() => {
    const last = this.last();
    const cur = this.current();
    if (last <= 7) return Array.from({ length: last }, (_, i) => i + 1);
    if (cur <= 4) return [1, 2, 3, 4, 5, 0, last];
    if (cur >= last - 3) return [1, 0, last - 4, last - 3, last - 2, last - 1, last];
    return [1, 0, cur - 1, cur, cur + 1, 0, last];
  });
  protected readonly ChevronLeft = ChevronLeft;
  protected readonly ChevronRight = ChevronRight;

  protected setSize(value: string): void {
    this.size.set(Number(value) || 10);
    this.page.set(1);
  }
}

/* ---------- Modal ---------- */

@Component({
  selector: 'ac-cm1-modal',
  standalone: true,
  imports: [LucideAngularModule],
  styleUrls: STYLES,
  template: `
    <div class="backdrop" (click)="close.emit()"></div>
    <div class="cm-modal" role="dialog" aria-modal="true" [attr.aria-label]="title" [style.width]="width">
      <div class="drawer-head">
        <h2 class="grow">{{ title }}</h2>
        <button type="button" class="icon-btn" aria-label="Close" (click)="close.emit()"><lucide-icon [img]="X" [size]="18" /></button>
      </div>
      <div class="cm-modal-body"><ng-content /></div>
      <div class="drawer-foot">
        <button type="button" class="btn btn-outline" (click)="close.emit()">Cancel</button>
        @if (saveLabel) { <button type="button" class="btn btn-primary" (click)="save.emit()">{{ saveLabel }}</button> }
      </div>
    </div>
  `
})
export class Cm1Modal {
  @Input({ required: true }) title = '';
  @Input() saveLabel = 'Save';
  @Input() width = 'min(640px, calc(100vw - 32px))';
  @Output() readonly close = new EventEmitter<void>();
  @Output() readonly save = new EventEmitter<void>();
  protected readonly X = X;
}

/** Row selection helper for checkbox columns */
export class CheckSet {
  private ids = new Set<string>();
  has(id: string): boolean { return this.ids.has(id); }
  get size(): number { return this.ids.size; }
  toggle(id: string, on: boolean): CheckSet { const n = new CheckSet(); n.ids = new Set(this.ids); if (on) n.ids.add(id); else n.ids.delete(id); return n; }
  setAll(ids: string[], on: boolean): CheckSet { const n = new CheckSet(); n.ids = new Set(this.ids); ids.forEach((i) => (on ? n.ids.add(i) : n.ids.delete(i))); return n; }
  all(ids: string[]): boolean { return ids.length > 0 && ids.every((i) => this.ids.has(i)); }
}
