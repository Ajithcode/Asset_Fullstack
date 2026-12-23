import { Component, EventEmitter, Input, Output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { LucideAngularModule, LucideIconData } from 'lucide-angular';

/** One tab of an engine's tab bar. A tab with `route` links to a sibling sub page; the others switch content in-page. */
export interface EngineTab {
  key: string;
  label: string;
  icon: LucideIconData;
  route?: string;
}

/**
 * Boxed tab bar under the page header (shared by the Reporting and IoT engine pages).
 * `home` is the key of the current page's own tab: it never navigates, it shows the design content.
 */
@Component({
  selector: 'sps-engine-tabs',
  standalone: true,
  imports: [RouterLink, LucideAngularModule],
  styleUrls: ['../../shared/mnt-base.css'],
  styles: [`
    .etabs { display: flex; gap: 6px; overflow-x: auto; padding: 4px; background: #fff; border: 1px solid var(--mp-border); border-radius: 12px; }
    .etab { flex: 1 0 auto; display: inline-flex; align-items: center; justify-content: center; gap: 8px; height: 42px; padding: 0 16px;
      border: 0; border-radius: 9px; background: none; font: inherit; font-size: 14px; font-weight: 600; color: var(--mp-accent);
      cursor: pointer; text-decoration: none; white-space: nowrap; }
    .etab:hover { background: var(--mp-accent-soft); }
    .etab.active { background: var(--mp-accent); color: #fff; }
  `],
  template: `
    <nav class="etabs" aria-label="Engine sections">
      @for (t of tabs; track t.key) {
        @if (t.route && t.key !== home) {
          <a class="etab" [routerLink]="t.route"><lucide-icon [img]="t.icon" [size]="18" />{{ t.label }}</a>
        } @else {
          <button type="button" class="etab" [class.active]="t.key === active" [attr.aria-pressed]="t.key === active" (click)="activeChange.emit(t.key)">
            <lucide-icon [img]="t.icon" [size]="18" />{{ t.label }}
          </button>
        }
      }
    </nav>
  `
})
export class SpsEngineTabs {
  @Input({ required: true }) tabs: EngineTab[] = [];
  @Input({ required: true }) active = '';
  @Input({ required: true }) home = '';
  @Output() readonly activeChange = new EventEmitter<string>();
}

/** Modules a report / dashboard can draw from, with the pill colour used in the tables */
export const REPORT_MODULES = ['Assets', 'Maintenance', 'Inspection', 'Inventory', 'People360', 'Financial'] as const;
export type ReportModule = (typeof REPORT_MODULES)[number];

export const MODULE_PILL: Record<ReportModule, string> = {
  Assets: 'pill--sky',
  Maintenance: 'pill--purple',
  Inspection: 'pill--green',
  Inventory: 'pill--amber',
  People360: 'pill--purple',
  Financial: 'pill--blue'
};

/** Pill colour of a module, also of those only the server has (Movement & Custody, Alerts …) */
export const modulePillOf = (module: string): string =>
  (MODULE_PILL as Record<string, string>)[module] ?? ({ 'Movement & Custody': 'pill--blue', 'Shared Platform Services': 'pill--purple', Alerts: 'pill--red' } as Record<string, string>)[module] ?? 'pill--sky';

export const REPORTING_CRUMBS = [
  { label: 'Shared Platform Services', link: '/platform-services' },
  { label: 'Reporting Engine', link: '/platform-services/reporting-engine' }
];
