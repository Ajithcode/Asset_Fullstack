/** Shared helpers and UI pieces of the Permit Management, Expiry & Renewal and Non-Conformance pages (agent cm2). */
import { Component, computed, input, model } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ChevronLeft, ChevronRight, LucideAngularModule, LucideIconData } from 'lucide-angular';
import { Crumb, Tone } from '../../kit';
import { rdIso } from 'shared-ui';
import { AcApi, LIVE, openFile, today, withDefaults } from '../../api/ac-api';

export const CM2_BASE = '/audit-compliance/compliance-management';

/** First two breadcrumbs of every Compliance Management page */
export const CM2_CRUMBS: Crumb[] = [
  { label: 'Audit & Compliance', link: '/audit-compliance' },
  { label: 'Compliance Management', link: CM2_BASE }
];

/** Reference "today" of the sample data, so days-left values match the designs; the real one with live data */
export const REF_TODAY = LIVE ? today() : rdIso('2026-11-27');

const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];

/** "2026-11-30" → "30 Nov 2026" */
export function dLabel(iso: string): string {
  const [y, m, d] = (iso || '').slice(0, 10).split('-');
  return y && m && d ? `${d} ${MONTHS[Number(m) - 1]} ${y}` : '–';
}

/** "2026-11-20T08:00" → "20 Nov 2026, 08:00 AM" */
export function dtLabel(iso: string): string {
  const [date, time] = (iso || '').split('T');
  if (!time) return dLabel(date ?? '');
  const [hh, mm] = time.split(':').map(Number);
  const h12 = ((hh! + 11) % 12) + 1;
  return `${dLabel(date!)}, ${String(h12).padStart(2, '0')}:${String(mm ?? 0).padStart(2, '0')} ${hh! < 12 ? 'AM' : 'PM'}`;
}

function toUtc(iso: string): number {
  const [y, m, d] = iso.slice(0, 10).split('-').map(Number);
  return Date.UTC(y!, (m ?? 1) - 1, d ?? 1);
}

/** Whole days from `from` to `to` (ISO dates) */
export function daysBetween(from: string, to: string): number {
  return Math.round((toUtc(to) - toUtc(from)) / 86_400_000);
}

/** Days from the reference today to an ISO date (negative when in the past) */
export function daysLeft(iso: string): number {
  return daysBetween(REF_TODAY, iso);
}

/** ISO date `days` after `iso` */
export function addDays(iso: string, days: number): string {
  return new Date(toUtc(iso) + days * 86_400_000).toISOString().slice(0, 10);
}

/** Month key "2026-11" → "Nov 26" */
export function monthLabel(key: string): string {
  const [y, m] = key.split('-');
  return `${MONTHS[Number(m) - 1]} ${y!.slice(2)}`;
}

/** Deterministic pseudo random numbers so generated sample rows are stable between reloads */
export function seeded(seed: number): () => number {
  let s = seed >>> 0;
  return () => {
    s = (s * 1664525 + 1013904223) >>> 0;
    return s / 4294967296;
  };
}

export function pick<T>(rand: () => number, list: readonly T[]): T {
  return list[Math.floor(rand() * list.length)]!;
}

/** Rows of one page; the page is clamped to the last page */
export function pageRows<T>(rows: T[], page: number, size: number): T[] {
  const last = Math.max(1, Math.ceil(rows.length / size));
  const p = Math.min(Math.max(1, page), last);
  return rows.slice((p - 1) * size, p * size);
}

/** Downloads a small text file (stands in for document downloads) */
export function downloadText(name: string, content: string): void {
  const url = URL.createObjectURL(new Blob([content], { type: 'text/plain;charset=utf-8' }));
  const a = document.createElement('a');
  a.href = url;
  a.download = name;
  a.click();
  URL.revokeObjectURL(url);
}

/** "1.2 MB" style size of an uploaded file */
export function fileSize(bytes: number): string {
  return bytes >= 1_048_576 ? `${(bytes / 1_048_576).toFixed(1)} MB` : `${Math.max(1, Math.round(bytes / 1024))} KB`;
}

export interface Cm2Doc {
  name: string;
  size: string;
  date: string;
  /** Live data only: where the Media service keeps the file */
  url?: string;
}

export interface Cm2Event {
  date: string;
  text: string;
  by: string;
}

/* ---------- live data ---------- */

/** Documents as the service sends them, for the lists of these pages */
export function docsOf(rows: object[]): Cm2Doc[] {
  return rows.map((d) => withDefaults<Cm2Doc>({ name: '', size: '–', date: '' }, d));
}

export function eventsOf(rows: object[]): Cm2Event[] {
  return rows.map((e) => withDefaults<Cm2Event>({ date: '', text: '', by: '–' }, e));
}

/** Stores the files in the Media service and attaches them to the record at `path` */
export async function attachFiles(api: AcApi, path: string, files: File[]): Promise<void> {
  const documents = await Promise.all(files.map(async (f) => ({ name: f.name, url: await api.upload(f), size: f.size })));
  await api.post(`${path}/documents`, { documents });
}

export function openDoc(api: AcApi, name: string, url: string | undefined): void {
  void api.read(async () => {
    if (!url) throw new Error(`${name} has no stored file`);
    openFile(url);
  });
}

/** Asks for a file with rows to import */
export function chooseImportFile(then: (file: File) => void): void {
  const input = document.createElement('input');
  input.type = 'file';
  input.accept = '.csv,.xlsx,.json';
  input.onchange = () => {
    const file = input.files?.[0];
    if (file) then(file);
  };
  input.click();
}

/** Icon in a tinted square; stands in for product photos in the designs */
@Component({
  selector: 'ac-cm2-thumb',
  standalone: true,
  imports: [LucideAngularModule],
  styleUrls: ['./cm2-common.css'],
  template: `<span [class]="'cm-thumb cm-thumb--' + tone() + ' cm-thumb--' + size()"><lucide-icon [img]="icon()" [size]="px()" /></span>`
})
export class Cm2Thumb {
  readonly icon = input.required<LucideIconData>();
  readonly tone = input<Tone>('grey');
  readonly size = input<'sm' | 'md' | 'lg'>('sm');
  protected readonly px = computed(() => ({ sm: 20, md: 30, lg: 54 })[this.size()]);
}

/** Pager as in the designs: "Showing 1 – 6 of 128", numbered pages with an ellipsis, rows per page */
@Component({
  selector: 'ac-cm2-pager',
  standalone: true,
  imports: [FormsModule, LucideAngularModule],
  styleUrls: ['../../shared/mnt-base.css', '../../kit/kit.css', './cm2-common.css'],
  template: `
    <div class="pager cm-pager">
      <span>Showing {{ from() }} – {{ to() }} of {{ total().toLocaleString('en-US') }}</span>
      <div class="pages">
        <button type="button" class="pg-arrow" aria-label="Previous page" [disabled]="current() <= 1" (click)="page.set(current() - 1)"><lucide-icon [img]="ChevronLeft" [size]="16" /></button>
        @for (p of pages(); track $index) {
          @if (p === 0) { <span class="pg-gap">…</span> }
          @else { <button type="button" [class.on]="p === current()" [attr.aria-current]="p === current() ? 'page' : null" (click)="page.set(p)">{{ p }}</button> }
        }
        <button type="button" class="pg-arrow" aria-label="Next page" [disabled]="current() >= last()" (click)="page.set(current() + 1)"><lucide-icon [img]="ChevronRight" [size]="16" /></button>
      </div>
      <label class="inline">Rows per page:
        <select class="select-sm" [ngModel]="size()" (ngModelChange)="size.set(+$event); page.set(1)" aria-label="Rows per page">
          @for (s of sizes(); track s) { <option [ngValue]="s">{{ s }}</option> }
        </select>
      </label>
    </div>
  `
})
export class Cm2Pager {
  readonly total = input.required<number>();
  readonly sizes = input<number[]>([6, 10, 20, 50]);
  readonly page = model(1);
  readonly size = model(6);
  protected readonly last = computed(() => Math.max(1, Math.ceil(this.total() / this.size())));
  protected readonly current = computed(() => Math.min(Math.max(1, this.page()), this.last()));
  protected readonly from = computed(() => (this.total() ? (this.current() - 1) * this.size() + 1 : 0));
  protected readonly to = computed(() => Math.min(this.total(), this.current() * this.size()));
  /** Page numbers; 0 marks an ellipsis. 1 2 3 4 5 … 22 near the start, 1 … 9 10 11 … 22 in the middle */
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
}
