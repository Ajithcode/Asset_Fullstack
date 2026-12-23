import { sampleDay } from 'shared-ui';
import { Component, EventEmitter, Input, Output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { LucideAngularModule, LucideIconData } from 'lucide-angular';
import { Crumb } from '../../kit';

/** Shared pieces of the Workflow Engine pages (tab bar, crumbs, small helpers). */

export const WF_BASE = '/platform-services/workflow-engine';

export const WF_ROUTES = {
  builder: `${WF_BASE}/workflow-builder`,
  approvals: `${WF_BASE}/approvals`,
  instances: `${WF_BASE}/tasks-instances`,
  sla: `${WF_BASE}/sla-escalation`
} as const;

export function wfCrumbs(page: string): Crumb[] {
  return [
    { label: 'Shared Platform Services', link: '/platform-services' },
    { label: 'Workflow Engine', link: WF_BASE },
    { label: page }
  ];
}

/**
 * A tab either switches content in the page (`key`) or links to a sibling
 * Workflow Engine page (`route`).
 */
export interface WfTab {
  label: string;
  icon: LucideIconData;
  key?: string;
  route?: string;
}

/** Big tab bar used under the header on every Workflow Engine page. */
@Component({
  selector: 'wf-tabs',
  standalone: true,
  imports: [RouterLink, LucideAngularModule],
  styleUrls: ['./workflow-common.css'],
  template: `
    <nav class="wf-tabs" role="tablist">
      @for (t of tabs; track t.label) {
        @if (t.route) {
          <a class="wf-tab" [routerLink]="t.route"><lucide-icon [img]="t.icon" [size]="20" />{{ t.label }}</a>
        } @else {
          <button type="button" role="tab" class="wf-tab" [class.active]="t.key === active" [attr.aria-selected]="t.key === active"
            (click)="select.emit(t.key ?? '')"><lucide-icon [img]="t.icon" [size]="20" />{{ t.label }}</button>
        }
      }
    </nav>
  `
})
export class WfTabs {
  @Input({ required: true }) tabs: WfTab[] = [];
  @Input() active = '';
  @Output() readonly select = new EventEmitter<string>();
}

/** 6 → "6 hrs", 30 → "1 day", 50 → "2 days" */
export function agingLabel(hours: number): string {
  if (hours < 24) return `${hours} ${hours === 1 ? 'hr' : 'hrs'}`;
  const d = Math.floor(hours / 24);
  return `${d} ${d === 1 ? 'day' : 'days'}`;
}

/** Hours as "1 d 18 h" / "6 hrs" for remaining / overdue labels */
export function spanLabel(hours: number): string {
  const h = Math.round(Math.abs(hours));
  if (h < 24) return `${h} ${h === 1 ? 'hr' : 'hrs'}`;
  return `${Math.floor(h / 24)} d ${h % 24} h`;
}

/** `${sampleDay(31)}T17:00` → "27 Nov 2026 17:00" */
export function stampLabel(iso: string): string {
  const d = new Date(iso);
  if (Number.isNaN(d.getTime())) return iso;
  const date = d.toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' });
  const time = d.toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit' });
  return `${date} ${time}`;
}

/** A UTC time as the local "yyyy-MM-ddThh:mm" the pages and date fields use */
export function localIso(at: string | number | Date): string {
  const d = new Date(at);
  return new Date(d.getTime() - d.getTimezoneOffset() * 60_000).toISOString().slice(0, 16);
}

/** Reads a small CSV file into rows of cells (header row included). */
export function readCsv(file: File): Promise<string[][]> {
  return file.text().then((text) =>
    text
      .split(/\r?\n/)
      .filter((line) => line.trim())
      .map((line) => {
        const cells: string[] = [];
        let cur = '';
        let quoted = false;
        for (let i = 0; i < line.length; i++) {
          const ch = line[i];
          if (ch === '"' && quoted && line[i + 1] === '"') { cur += '"'; i++; }
          else if (ch === '"') quoted = !quoted;
          else if (ch === ',' && !quoted) { cells.push(cur); cur = ''; }
          else cur += ch;
        }
        cells.push(cur);
        return cells.map((c) => c.trim());
      })
  );
}
