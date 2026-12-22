/** Shared pieces of the Approval / Closure, Audit Trail and Reports pages (agent aa2). */
import { Component, computed, input, model, output } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ChevronLeft, ChevronRight, LucideAngularModule, X } from 'lucide-angular';
import { initials } from '../../kit';

export const AC_BASE = '/audit-compliance';
export const AC_CRUMB = { label: 'Audit & Compliance', link: AC_BASE };

/** Rows of one page; the page is clamped to the last page */
export function pageRows<T>(rows: T[], page: number, size: number): T[] {
  const last = Math.max(1, Math.ceil(rows.length / size));
  const p = Math.min(Math.max(1, page), last);
  return rows.slice((p - 1) * size, p * size);
}

export function avatarOf(name: string): string {
  return name === 'System' ? 'SYS' : initials(name || '?');
}

const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];

/** "2026-11-30" → "30 Nov 2026" */
export function isoDateLabel(iso: string): string {
  const [y, m, d] = (iso || '').split('-');
  return y && m && d ? `${d.slice(0, 2)} ${MONTHS[Number(m) - 1]} ${y}` : iso || '–';
}

/** Epoch ms → "25 Nov 2026, 10:24 AM" */
export function tsLabel(ts: number): string {
  const d = new Date(ts);
  let h = d.getHours();
  const ap = h >= 12 ? 'PM' : 'AM';
  h = h % 12 || 12;
  return `${String(d.getDate()).padStart(2, '0')} ${MONTHS[d.getMonth()]} ${d.getFullYear()}, ${String(h).padStart(2, '0')}:${String(d.getMinutes()).padStart(2, '0')} ${ap}`;
}

/** Downloads a small text file (stands in for report / PDF downloads) */
export function downloadText(name: string, content: string): void {
  const url = URL.createObjectURL(new Blob([content], { type: 'text/plain;charset=utf-8' }));
  const a = document.createElement('a');
  a.href = url;
  a.download = name;
  a.click();
  URL.revokeObjectURL(url);
}

/** Downloads a simple one-page PDF with a title and text lines (Helvetica, ASCII only) */
export function downloadPdf(name: string, title: string, lines: string[]): void {
  const clean = (t: string) => t.replace(/[–—]/g, '-').replace(/→/g, '->').replace(/[^\x20-\x7e]/g, '').replace(/([\\()])/g, '\\$1');
  const body = [`BT /F1 18 Tf 50 790 Td (${clean(title)}) Tj ET`]
    .concat(lines.slice(0, 48).map((l, i) => `BT /F1 11 Tf 50 ${760 - i * 15} Td (${clean(l)}) Tj ET`))
    .join('\n');
  const objects = [
    '<< /Type /Catalog /Pages 2 0 R >>',
    '<< /Type /Pages /Kids [3 0 R] /Count 1 >>',
    '<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 4 0 R >> >> /Contents 5 0 R >>',
    '<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>',
    `<< /Length ${body.length} >>\nstream\n${body}\nendstream`
  ];
  let pdf = '%PDF-1.4\n';
  const offsets: number[] = [];
  objects.forEach((o, i) => {
    offsets.push(pdf.length);
    pdf += `${i + 1} 0 obj\n${o}\nendobj\n`;
  });
  const xref = pdf.length;
  pdf += `xref\n0 ${objects.length + 1}\n0000000000 65535 f \n${offsets.map((o) => `${String(o).padStart(10, '0')} 00000 n \n`).join('')}`;
  pdf += `trailer\n<< /Size ${objects.length + 1} /Root 1 0 R >>\nstartxref\n${xref}\n%%EOF`;
  const url = URL.createObjectURL(new Blob([pdf], { type: 'application/pdf' }));
  const a = document.createElement('a');
  a.href = url;
  a.download = `${name}.pdf`;
  a.click();
  URL.revokeObjectURL(url);
}

const STYLES = ['../../shared/mnt-base.css', '../../kit/kit.css', './aa2-common.css'];

/** Pager: "Showing 1 – 5 of 56", page numbers with an ellipsis, rows per page */
@Component({
  selector: 'ac-aa2-pager',
  standalone: true,
  imports: [FormsModule, LucideAngularModule],
  styleUrls: STYLES,
  template: `
    <div class="pager">
      <span>Showing {{ from() }} – {{ to() }} of {{ total().toLocaleString('en-US') }}</span>
      <div class="pages">
        <button type="button" class="pg-arrow" aria-label="Previous page" [disabled]="current() <= 1" (click)="page.set(current() - 1)"><lucide-icon [img]="ChevronLeft" [size]="16" /></button>
        @for (p of pages(); track $index) {
          @if (p === 0) { <span class="pg-gap">…</span> }
          @else { <button type="button" [class.on]="p === current()" (click)="page.set(p)">{{ p }}</button> }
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
export class Aa2Pager {
  readonly total = input.required<number>();
  readonly sizes = input<number[]>([5, 10, 20, 50]);
  readonly page = model(1);
  readonly size = model(10);
  protected readonly last = computed(() => Math.max(1, Math.ceil(this.total() / this.size())));
  protected readonly current = computed(() => Math.min(Math.max(1, this.page()), this.last()));
  protected readonly from = computed(() => (this.total() ? (this.current() - 1) * this.size() + 1 : 0));
  protected readonly to = computed(() => Math.min(this.total(), this.current() * this.size()));
  /** Page numbers; 0 marks an ellipsis. Shows 1–5 … last near the start, a window around the current page otherwise. */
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

/** Centered modal; body is projected, buttons go in an element marked `modal-foot` */
@Component({
  selector: 'ac-aa2-modal',
  standalone: true,
  imports: [LucideAngularModule],
  styleUrls: STYLES,
  template: `
    <div class="backdrop" (click)="closed.emit()"></div>
    <section class="modal" role="dialog" aria-modal="true" [attr.aria-label]="title()" [style.width]="width()">
      <header class="modal-head">
        <h2>{{ title() }}</h2>
        <button type="button" class="icon-btn" aria-label="Close" (click)="closed.emit()"><lucide-icon [img]="X" [size]="18" /></button>
      </header>
      <div class="modal-body"><ng-content /></div>
      <footer class="modal-foot"><ng-content select="[modal-foot]" /></footer>
    </section>
  `
})
export class Aa2Modal {
  readonly title = input.required<string>();
  readonly width = input('min(560px, calc(100vw - 32px))');
  readonly closed = output<void>();
  protected readonly X = X;
}
