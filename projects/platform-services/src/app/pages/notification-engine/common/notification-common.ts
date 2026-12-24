import { Component, computed, input, model, output } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import {
  Bell, BookOpen, Braces, ChartColumn, ChevronLeft, ChevronRight, CircleCheck, Clock, FileText, History, Layers, LayoutGrid,
  LucideAngularModule, LucideIconData, Mail, MessageSquareText, Network, Settings, Upload, Workflow, Zap
} from 'lucide-angular';
import { Crumb } from '../../../kit';
import { Channel } from './notification-common.data';

const BASE = '/platform-services/notification-engine';

/** Breadcrumb for a Notification Engine page */
export function neCrumbs(page: string): Crumb[] {
  return [
    { label: 'Shared Platform Services', link: '/platform-services' },
    { label: 'Notification Engine', link: '/platform-services/notification-engine' },
    { label: page }
  ];
}

export interface NeTab {
  key: string;
  label: string;
  icon: LucideIconData;
  /** Set when the tab is a sibling menu page; otherwise it switches content in-page */
  link?: string;
}

const CHANNELS_TAB: NeTab = { key: 'channels', label: 'Email / SMS / In-App', icon: Layers, link: `${BASE}/channels` };
const TEMPLATES_TAB: NeTab = { key: 'templates', label: 'Templates', icon: FileText, link: `${BASE}/templates` };

/** Tab bar of the "Email / SMS / In-App" page */
export const CHANNEL_PAGE_TABS: NeTab[] = [
  CHANNELS_TAB,
  TEMPLATES_TAB,
  { key: 'rules', label: 'Notification Rules', icon: Workflow },
  { key: 'settings', label: 'Channels & Settings', icon: Settings },
  { key: 'delivery', label: 'Delivery & Logs', icon: ChartColumn },
  { key: 'reports', label: 'Reports', icon: CircleCheck }
];

/** Tab bar of the Templates page */
export const TEMPLATE_PAGE_TABS: NeTab[] = [
  { ...TEMPLATES_TAB, icon: Layers },
  { key: 'library', label: 'Template Library', icon: BookOpen },
  { key: 'categories', label: 'Categories', icon: LayoutGrid },
  { key: 'placeholders', label: 'Placeholders', icon: Braces },
  { key: 'versions', label: 'Version History', icon: History },
  { key: 'import', label: 'Import / Export', icon: Upload }
];

/** Tab bar of the Event-Based and Escalation pages */
export const ENGINE_TABS: NeTab[] = [
  { ...CHANNELS_TAB, icon: Mail },
  TEMPLATES_TAB,
  { key: 'event-based', label: 'Event-Based', icon: Zap, link: `${BASE}/event-based` },
  { key: 'schedule', label: 'Schedule-Based', icon: Clock },
  { key: 'escalation', label: 'Escalation', icon: Network, link: `${BASE}/escalation` },
  { key: 'logs', label: 'Delivery Logs', icon: ChartColumn }
];

/** Pill colour for a status word */
export function statusPill(status: string): string {
  const tones: Record<string, string> = {
    Active: 'green', Delivered: 'green', Draft: 'amber', Pending: 'amber', Paused: 'blue', Failed: 'red', Inactive: '', Archived: ''
  };
  return 'pill pill--' + (tones[status] ?? '');
}

/** Pill colour for a priority */
export function priorityPill(priority: string): string {
  return 'pill ' + (priority === 'High' || priority === 'Critical' ? 'pill--red' : priority === 'Medium' ? 'pill--amber' : 'pill--green');
}

/** Pill colour for a module / category name */
export function modulePill(name: string): string {
  const tones: Record<string, string> = {
    Maintenance: 'purple', 'IoT & Tracking': 'blue', Inspection: 'sky', Inventory: 'amber', Environment: 'green', 'Access Control': '',
    'Visitor Mgmt': 'sky', Operations: 'amber', Workflow: 'amber', Asset: '', Finance: 'green', Safety: 'red'
  };
  return 'pill pill--' + (tones[name] ?? 'purple');
}

/** Rows of one page; the page is clamped so it never runs past the last page */
export function pageSlice<T>(rows: T[], page: number, size: number): T[] {
  const last = Math.max(1, Math.ceil(rows.length / size));
  const p = Math.min(Math.max(1, page), last);
  return rows.slice((p - 1) * size, p * size);
}

/** Case-insensitive "any of these fields contains the query" */
export function matches(query: string, ...fields: string[]): boolean {
  const q = query.trim().toLowerCase();
  return !q || fields.some((f) => f.toLowerCase().includes(q));
}

/** Big tab bar under the KPI strip. Link tabs route to sibling pages; the rest emit `select`. */
@Component({
  selector: 'ne-tabs',
  standalone: true,
  imports: [RouterLink, LucideAngularModule],
  styleUrls: ['../../../shared/mnt-base.css', './notification-common.css'],
  template: `
    <nav class="ne-tabs" aria-label="Notification Engine sections">
      @for (t of tabs(); track t.key) {
        @if (t.link && t.key !== home()) {
          <a class="ne-tab" [routerLink]="t.link"><lucide-icon [img]="t.icon" [size]="20" />{{ t.label }}</a>
        } @else {
          <button type="button" class="ne-tab" [class.active]="t.key === active()" [attr.aria-pressed]="t.key === active()" (click)="select.emit(t.key)">
            <lucide-icon [img]="t.icon" [size]="20" />{{ t.label }}
          </button>
        }
      }
    </nav>
  `
})
export class NeTabs {
  readonly tabs = input.required<NeTab[]>();
  /** Key of the tab that is this page's own route */
  readonly home = input.required<string>();
  readonly active = input.required<string>();
  readonly select = output<string>();
}

/** "Showing 1 – 8 of 28", page buttons and rows-per-page select */
@Component({
  selector: 'ne-pager',
  standalone: true,
  imports: [FormsModule, LucideAngularModule],
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', './notification-common.css'],
  template: `
    <div class="pager">
      <span>Showing {{ from() }} – {{ to() }} of {{ total() }}</span>
      <div class="pages">
        <button type="button" aria-label="Previous page" [disabled]="current() === 1" (click)="go(current() - 1)"><lucide-icon [img]="ChevronLeft" [size]="16" /></button>
        @for (p of items(); track $index) {
          @if (p === 0) { <span class="ne-gap">…</span> } @else { <button type="button" [class.on]="p === current()" (click)="go(p)">{{ p }}</button> }
        }
        <button type="button" aria-label="Next page" [disabled]="current() === last()" (click)="go(current() + 1)"><lucide-icon [img]="ChevronRight" [size]="16" /></button>
      </div>
      <label class="inline">Rows per page:
        <select class="select-sm" [ngModel]="size()" (ngModelChange)="size.set(+$event); page.set(1)">
          @for (s of sizes; track s) { <option [ngValue]="s">{{ s }}</option> }
        </select>
      </label>
    </div>
  `
})
export class NePager {
  readonly total = input.required<number>();
  readonly page = model(1);
  readonly size = model(10);
  protected readonly sizes = [5, 10, 20, 50];
  protected readonly ChevronLeft = ChevronLeft;
  protected readonly ChevronRight = ChevronRight;

  protected readonly last = computed(() => Math.max(1, Math.ceil(this.total() / this.size())));
  protected readonly current = computed(() => Math.min(Math.max(1, this.page()), this.last()));
  protected readonly from = computed(() => (this.total() ? (this.current() - 1) * this.size() + 1 : 0));
  protected readonly to = computed(() => Math.min(this.total(), this.current() * this.size()));
  /** Page numbers with 0 standing for an ellipsis */
  protected readonly items = computed(() => {
    const last = this.last();
    const cur = this.current();
    if (last <= 7) return Array.from({ length: last }, (_, i) => i + 1);
    const set = [1, cur - 1, cur, cur + 1, last].filter((p) => p >= 1 && p <= last);
    const unique = [...new Set(set)].sort((a, b) => a - b);
    const out: number[] = [];
    unique.forEach((p, i) => {
      if (i && p - unique[i - 1]! > 1) out.push(0);
      out.push(p);
    });
    return out;
  });

  protected go(p: number): void {
    this.page.set(Math.min(Math.max(1, p), this.last()));
  }
}

/** Channel icons (Email / SMS / In-App); `labels` shows the channel name next to each icon */
@Component({
  selector: 'ne-channels',
  standalone: true,
  imports: [LucideAngularModule],
  styleUrls: ['./notification-common.css'],
  template: `
    <span class="ne-channels">
      @for (c of channels(); track c) {
        <span class="ne-ch" [class.ne-ch--label]="labels()" [title]="c">
          <lucide-icon [img]="iconOf(c)" [size]="labels() ? 17 : 19" />@if (labels()) { {{ c }} }
        </span>
      }
    </span>
  `
})
export class NeChannels {
  readonly channels = input.required<Channel[]>();
  readonly labels = input(false);
  protected iconOf(c: Channel): LucideIconData {
    return channelIcon(c);
  }
}

export function channelIcon(c: Channel): LucideIconData {
  return c === 'Email' ? Mail : c === 'SMS' ? MessageSquareText : Bell;
}

/** Text of simple HTML, on one line */
export function stripTags(html: string): string {
  return html.replace(/<br\s*\/?>/gi, ' ').replace(/<[^>]+>/g, '').replace(/&nbsp;/g, ' ').replace(/\s+/g, ' ').trim();
}

/** Minimal CSV parser (quoted fields, "" escapes). Returns data rows as header → value maps. */
export function parseCsv(text: string): Record<string, string>[] {
  const rows: string[][] = [];
  let row: string[] = [];
  let cell = '';
  let quoted = false;
  for (let i = 0; i < text.length; i++) {
    const ch = text[i]!;
    if (quoted) {
      if (ch === '"' && text[i + 1] === '"') { cell += '"'; i++; }
      else if (ch === '"') quoted = false;
      else cell += ch;
    } else if (ch === '"') quoted = true;
    else if (ch === ',') { row.push(cell); cell = ''; }
    else if (ch === '\n' || ch === '\r') {
      if (ch === '\r' && text[i + 1] === '\n') i++;
      row.push(cell); rows.push(row); row = []; cell = '';
    } else cell += ch;
  }
  if (cell || row.length) { row.push(cell); rows.push(row); }
  const [head, ...body] = rows.filter((r) => r.some((c) => c.trim()));
  if (!head) return [];
  const keys = head.map((h) => h.trim().toLowerCase());
  return body.map((r) => Object.fromEntries(keys.map((k, i) => [k, (r[i] ?? '').trim()])));
}

/** Reads the file chosen in an <input type="file"> as text and clears the input so the same file can be picked again */
export function readFileInput(event: Event, done: (text: string) => void): void {
  const input = event.target as HTMLInputElement;
  const file = input.files?.[0];
  if (!file) return;
  file.text().then((t) => { done(t); input.value = ''; });
}

/** Parses "Email | SMS" / "Email;In-App" into channels */
export function parseChannels(value: string): Channel[] {
  const all: Channel[] = ['Email', 'SMS', 'In-App'];
  const v = value.toLowerCase();
  return all.filter((c) => v.includes(c.toLowerCase()));
}
