import { sampleDay } from 'shared-ui';
import { Component, Injectable, input, output, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import {
  Box, BriefcaseBusiness, Building2, ClipboardList, FileText, HardHat, Hash, Leaf, ListChecks, LucideAngularModule, LucideIconData,
  Paperclip, Settings, Shield, Signature, ToggleRight, Type, Zap
} from 'lucide-angular';
import { CATEGORY_TONE, ChecklistTemplate, ItemType, TEMPLATES, TemplateIconKey } from './checklist-common.data';

export * from './checklist-common.data';

export interface EngineTab {
  key: string;
  label: string;
  icon: LucideIconData;
  /** Sibling sub page; tabs without a link switch content in-page */
  link?: string;
}

export const CRUMB_ROOT = { label: 'Shared Platform Services', link: '/platform-services' };
export const CRUMB_ENGINE = { label: 'Checklist Engine', link: '/platform-services/checklist-engine' };

/** Engine tab bar (first tab is filled when active, like the design) */
@Component({
  selector: 'chk-tabs',
  standalone: true,
  imports: [RouterLink, LucideAngularModule],
  styleUrls: ['../../shared/mnt-base.css', './checklist-common.css'],
  template: `
    <nav class="etabs" aria-label="Checklist Engine sections">
      @for (t of tabs(); track t.key) {
        @if (t.link) {
          <a class="etab" [routerLink]="t.link"><lucide-icon [img]="t.icon" [size]="20" />{{ t.label }}</a>
        } @else {
          <button type="button" class="etab" [class.active]="t.key === active()" [attr.aria-pressed]="t.key === active()" (click)="pick.emit(t.key)">
            <lucide-icon [img]="t.icon" [size]="20" />{{ t.label }}
          </button>
        }
      }
    </nav>
  `
})
export class ChkTabs {
  readonly tabs = input.required<EngineTab[]>();
  readonly active = input.required<string>();
  readonly pick = output<string>();
}

export const TEMPLATE_ICONS: Record<TemplateIconKey, LucideIconData> = {
  gear: Settings, shield: Shield, hardhat: HardHat, clipboard: ClipboardList, leaf: Leaf, file: FileText,
  box: Box, briefcase: BriefcaseBusiness, zap: Zap, building: Building2
};

export const ITEM_TYPE_ICONS: Record<ItemType, LucideIconData> = {
  Numeric: Hash, 'Single Select': ListChecks, 'Yes / No': ToggleRight, Text: Type, Attachment: Paperclip, Signature: Signature
};

/** Category pill class */
export function catPill(category: string): string {
  return `pill pill--${CATEGORY_TONE[category] ?? 'purple'}`;
}

/** Status pill class for Active / Draft / Inactive */
export function statusPill(status: string): string {
  return `pill ${status === 'Active' ? 'pill--green' : status === 'Inactive' ? 'pill--red' : ''}`;
}

const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];

/** `${sampleDay(31)}T10:24` → "27 Nov 2026 10:24"; a date only → "27 Nov 2026" */
export function stamp(iso: string): string {
  const [d, time] = iso.split(/[T ]/);
  const [y, m, day] = (d ?? '').split('-');
  if (!y || !m || !day) return iso;
  return `${day} ${MONTHS[Number(m) - 1]} ${y}${time ? ' ' + time : ''}`;
}

/** Local "YYYY-MM-DDTHH:mm" for now */
export function nowIso(): string {
  const d = new Date();
  const p = (n: number) => String(n).padStart(2, '0');
  return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())}T${p(d.getHours())}:${p(d.getMinutes())}`;
}

/** Minimal CSV parser (quoted fields, commas, double quotes); returns data rows without the header */
export function parseCsv(text: string): string[][] {
  const rows: string[][] = [];
  for (const line of text.split(/\r?\n/)) {
    if (!line.trim()) continue;
    const cells: string[] = [];
    let cur = '';
    let quoted = false;
    for (let i = 0; i < line.length; i++) {
      const ch = line[i];
      if (quoted && ch === '"' && line[i + 1] === '"') { cur += '"'; i++; }
      else if (ch === '"') quoted = !quoted;
      else if (ch === ',' && !quoted) { cells.push(cur.trim()); cur = ''; }
      else cur += ch;
    }
    cells.push(cur.trim());
    rows.push(cells);
  }
  return rows.slice(1);
}

/** Reads the file picked in an <input type="file"> as text and clears the input */
export function readPickedFile(event: Event, done: (text: string, name: string) => void): void {
  const inputEl = event.target as HTMLInputElement;
  const file = inputEl.files?.[0];
  if (!file) return;
  file.text().then((text) => done(text, file.name));
  inputEl.value = '';
}

/** Page numbers for a pager, with 0 standing for an ellipsis: [1, 2, 3, 4, 5, 0, 129] */
export function pageList(current: number, total: number): number[] {
  if (total <= 7) return Array.from({ length: total }, (_, i) => i + 1);
  if (current <= 4) return [1, 2, 3, 4, 5, 0, total];
  if (current >= total - 3) return [1, 0, total - 4, total - 3, total - 2, total - 1, total];
  return [1, 0, current - 1, current, current + 1, 0, total];
}

/** Templates shared by the Templates and Reusable pages (kept for the session) */
@Injectable({ providedIn: 'root' })
export class ChecklistStore {
  readonly templates = signal<ChecklistTemplate[]>(TEMPLATES);
}
