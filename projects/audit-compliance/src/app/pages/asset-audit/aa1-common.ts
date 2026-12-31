/** Shared helpers and small UI pieces of the Asset Audit pages (Audit Campaigns, Physical Verification, Reconciliation). */
import { Component, computed, input, model } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  Armchair, Ban, Box, ChevronLeft, ChevronRight, CircleCheck, CircleMinus, CirclePlus, CircleX, EthernetPort, LampDesk, Laptop, LucideAngularModule,
  LucideIconData, Monitor, Printer, Projector, Server, Smartphone, TriangleAlert, Tv, Wifi
} from 'lucide-angular';
import { Crumb, Tone } from '../../kit';
import { rdIso } from 'shared-ui';
import { LIVE, today } from '../../api/ac-api';

export const AA_BASE = '/audit-compliance/asset-audit';
export const AA_CRUMBS: Crumb[] = [
  { label: 'Audit & Compliance', link: '/audit-compliance' },
  { label: 'Asset Audit', link: AA_BASE }
];

/** Fixed "today" of the sample data; the real one with live data */
export const AA_TODAY = LIVE ? today() : rdIso('2026-12-02');
export const AA_USER = 'Demo Admin';

const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];

/** "2026-11-30" → "30 Nov 2026" */
export function aaDate(iso: string): string {
  const [y, m, d] = (iso || '').split('-');
  return y && m && d ? `${d.slice(0, 2)} ${MONTHS[Number(m) - 1]} ${y}` : iso || '–';
}

/** "2026-11-27T10:24" → "27 Nov 2026 10:24 AM" */
export function aaDateTime(iso: string): string {
  if (!iso) return '–';
  const [date, time = ''] = iso.split('T');
  const [hh, mm] = time.split(':').map(Number);
  if (hh === undefined || Number.isNaN(hh)) return aaDate(date!);
  const h12 = hh % 12 || 12;
  return `${aaDate(date!)} ${String(h12).padStart(2, '0')}:${String(mm ?? 0).padStart(2, '0')} ${hh < 12 ? 'AM' : 'PM'}`;
}

/** Current local time as "YYYY-MM-DDTHH:MM" */
export function aaNow(): string {
  const d = new Date();
  const p = (n: number) => String(n).padStart(2, '0');
  return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())}T${p(d.getHours())}:${p(d.getMinutes())}`;
}

/** Rows of one page; the page is clamped to the last page */
export function aaPageRows<T>(rows: T[], page: number, size: number): T[] {
  const last = Math.max(1, Math.ceil(rows.length / size));
  const p = Math.min(Math.max(1, page), last);
  return rows.slice((p - 1) * size, p * size);
}

/** Small deterministic random generator so the generated sample rows are the same on every load */
export function seededRandom(seed: number): () => number {
  let a = seed >>> 0;
  return () => {
    a = (a + 0x6d2b79f5) >>> 0;
    let t = a;
    t = Math.imul(t ^ (t >>> 15), t | 1);
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

/** Shuffles a copy of the list with the given random generator */
export function shuffled<T>(items: T[], rand: () => number): T[] {
  const out = [...items];
  for (let i = out.length - 1; i > 0; i--) {
    const j = Math.floor(rand() * (i + 1));
    [out[i], out[j]] = [out[j]!, out[i]!];
  }
  return out;
}

/* ---------- asset kinds (icon stands in for the product photo) ---------- */

export type AssetKind = 'laptop' | 'monitor' | 'printer' | 'chair' | 'desk' | 'projector' | 'wifi' | 'switch' | 'server' | 'phone' | 'tv' | 'asset';

export const KIND_ICONS: Record<AssetKind, LucideIconData> = {
  laptop: Laptop, monitor: Monitor, printer: Printer, chair: Armchair, desk: LampDesk, projector: Projector, wifi: Wifi,
  switch: EthernetPort, server: Server, phone: Smartphone, tv: Tv, asset: Box
};

const KIND_WORDS: [RegExp, AssetKind][] = [
  [/laptop|notebook|macbook/i, 'laptop'], [/projector/i, 'projector'], [/monitor/i, 'monitor'], [/printer|scanner/i, 'printer'],
  [/wi-?fi|access point|router/i, 'wifi'], [/switch/i, 'switch'], [/server/i, 'server'], [/phone|tablet|mobile/i, 'phone'],
  [/\btv\b|television|display/i, 'tv'], [/chair|sofa|seat/i, 'chair'], [/desk|table\b/i, 'desk']
];

/** Icon of a registered asset, from its name, type or category; a plain box when none of them says. */
export function kindOf(...texts: (string | null | undefined)[]): AssetKind {
  for (const text of texts) {
    const hit = text && KIND_WORDS.find(([words]) => words.test(text));
    if (hit) return hit[1];
  }
  return 'asset';
}

export interface AssetTemplate {
  kind: AssetKind;
  name: string;
  category: string;
}

/** Catalogue used to generate the bulk sample rows */
export const ASSET_TEMPLATES: AssetTemplate[] = [
  { kind: 'laptop', name: 'Laptop Dell Latitude 7440', category: 'IT Equipment' },
  { kind: 'laptop', name: 'Laptop HP EliteBook 840', category: 'IT Equipment' },
  { kind: 'laptop', name: 'MacBook Pro 14"', category: 'IT Equipment' },
  { kind: 'monitor', name: 'Monitor 27"', category: 'IT Equipment' },
  { kind: 'monitor', name: 'Monitor 24" Dell P2423', category: 'IT Equipment' },
  { kind: 'printer', name: 'Printer HP MFP 4301', category: 'IT Equipment' },
  { kind: 'chair', name: 'Office Chair – Ergonomic', category: 'Furniture' },
  { kind: 'desk', name: 'Workstation Desk 1200', category: 'Furniture' },
  { kind: 'projector', name: 'Projector Epson X12', category: 'Audio Visual' },
  { kind: 'tv', name: 'Display Screen 65"', category: 'Audio Visual' },
  { kind: 'wifi', name: 'Wi-Fi Access Point', category: 'Network' },
  { kind: 'switch', name: 'Network Switch 48-Port', category: 'Network' },
  { kind: 'server', name: 'Rack Server PowerEdge R650', category: 'Network' },
  { kind: 'phone', name: 'IP Desk Phone Cisco 8845', category: 'IT Equipment' }
];

export const HQ_LOCATIONS = ['Riverside Plant - Plant Room', 'Riverside Plant - Production Hall', 'Central Warehouse - Bay 1', 'Central Warehouse - Dock Area', 'Tech Park Office - Floor 1', 'Tech Park Office - Floor 2', 'Tech Park Office - Reception'];
export const PEOPLE = ['Rohan Desai', 'Demo Admin', 'Isha Verma', 'Meera Iyer', 'Isha Verma', 'Rohan Desai', 'Isha Verma', 'Facility Team', 'IT Team'];

/** "AST-0028" style asset ID */
export function assetId(n: number): string {
  return `AST-${String((n % 60) + 1).padStart(4, '0')}`;
}

/* ---------- audit status pill ---------- */

const STATUS_ICONS: Record<string, LucideIconData> = {
  Verified: CircleCheck, Matched: CircleCheck, Reconciled: CircleCheck, Variance: TriangleAlert, 'Not Found': CircleX,
  'Not Checked': CircleMinus, 'Not Applicable': Ban, 'Found (Not in System)': CirclePlus
};
const STATUS_TONES: Record<string, Tone> = {
  Verified: 'green', Matched: 'green', Reconciled: 'green', Variance: 'amber', 'Not Found': 'red', 'Not Checked': 'grey',
  'Not Applicable': 'grey', 'Found (Not in System)': 'purple', Completed: 'green', 'In Progress': 'blue', Planned: 'grey',
  Overdue: 'red', Draft: 'grey', Open: 'purple', Resolved: 'green', High: 'red', Medium: 'amber', Low: 'green', Pending: 'amber'
};

export function aaTone(status: string): Tone {
  return STATUS_TONES[status] ?? 'grey';
}

@Component({
  selector: 'ac-aa-status',
  standalone: true,
  imports: [LucideAngularModule],
  styleUrls: ['../../shared/mnt-base.css', '../../kit/kit.css', './aa1-common.css'],
  template: `
    <span class="aa-status" [class]="'aa-status aa-status--' + tone()" [class.aa-status--wide]="wide()">
      @if (showIcon() && icon(); as i) { <lucide-icon [img]="i" [size]="14" [strokeWidth]="2.4" /> }
      @if (value() === 'Found (Not in System)') { <span class="two-line">Found<small>(Not in System)</small></span> } @else { {{ value() }} }
    </span>
  `
})
export class AaStatus {
  readonly value = input.required<string>();
  readonly showIcon = input(true);
  readonly wide = input(false);
  protected readonly tone = computed(() => aaTone(this.value()));
  protected readonly icon = computed<LucideIconData | null>(() => (this.value() === 'Found (Not in System)' ? null : STATUS_ICONS[this.value()] ?? null));
}

/* ---------- pager with ellipsis: 1 2 3 4 5 … 157 ---------- */

@Component({
  selector: 'ac-aa-pager',
  standalone: true,
  imports: [FormsModule, LucideAngularModule],
  styleUrls: ['../../shared/mnt-base.css', '../../kit/kit.css', './aa1-common.css'],
  template: `
    <div class="pager aa-pager">
      <span>Showing {{ from() }} – {{ to() }} of {{ total().toLocaleString('en-US') }}</span>
      <div class="pages">
        <button type="button" class="nav" aria-label="Previous page" [disabled]="current() <= 1" (click)="page.set(current() - 1)"><lucide-icon [img]="ChevronLeft" [size]="16" /></button>
        @for (p of pages(); track $index) {
          @if (p === 0) { <span class="gap">…</span> }
          @else { <button type="button" [class.on]="p === current()" (click)="page.set(p)">{{ p }}</button> }
        }
        <button type="button" class="nav" aria-label="Next page" [disabled]="current() >= last()" (click)="page.set(current() + 1)"><lucide-icon [img]="ChevronRight" [size]="16" /></button>
      </div>
      <label class="inline">Rows per page:
        <select class="select-sm" [ngModel]="size()" (ngModelChange)="size.set(+$event); page.set(1)">
          @for (s of sizes(); track s) { <option [ngValue]="s">{{ s }}</option> }
        </select>
      </label>
    </div>
  `
})
export class AaPager {
  readonly total = input.required<number>();
  readonly sizes = input<number[]>([8, 25, 50, 100]);
  readonly page = model(1);
  readonly size = model(8);
  protected readonly last = computed(() => Math.max(1, Math.ceil(this.total() / this.size())));
  protected readonly current = computed(() => Math.min(Math.max(1, this.page()), this.last()));
  protected readonly from = computed(() => (this.total() ? (this.current() - 1) * this.size() + 1 : 0));
  protected readonly to = computed(() => Math.min(this.total(), this.current() * this.size()));
  /** Page numbers; 0 marks an ellipsis */
  protected readonly pages = computed(() => {
    const last = this.last();
    const c = this.current();
    if (last <= 7) return Array.from({ length: last }, (_, i) => i + 1);
    if (c <= 4) return [1, 2, 3, 4, 5, 0, last];
    if (c >= last - 3) return [1, 0, last - 4, last - 3, last - 2, last - 1, last];
    return [1, 0, c - 1, c, c + 1, 0, last];
  });
  protected readonly ChevronLeft = ChevronLeft;
  protected readonly ChevronRight = ChevronRight;
}

/* ---------- KPI strip: white cards with tinted icon boxes ---------- */

export interface AaKpi {
  label: string;
  value: string;
  /** Smaller text after the value, e.g. "(82.0%)" */
  suffix?: string;
  icon: LucideIconData;
  tone: 'purple' | 'green' | 'amber' | 'red' | 'grey' | 'teal' | 'blue';
}

@Component({
  selector: 'ac-aa-kpis',
  standalone: true,
  imports: [LucideAngularModule],
  styleUrls: ['../../shared/mnt-base.css', '../../kit/kit.css', './aa1-common.css'],
  template: `
    <section class="aa-kpis" [style.--n]="items().length" aria-label="Key figures">
      @for (k of items(); track k.label) {
        <div class="aa-kpi">
          <span class="aa-kpi-icon" [class]="'aa-kpi-icon ic-' + k.tone"><lucide-icon [img]="k.icon" [size]="30" /></span>
          <div class="aa-kpi-text">
            <span class="aa-kpi-label">{{ k.label }}</span>
            <span class="aa-kpi-value">{{ k.value }}@if (k.suffix) { <small> {{ k.suffix }}</small> }</span>
          </div>
        </div>
      }
    </section>
  `
})
export class AaKpis {
  readonly items = input.required<AaKpi[]>();
}
