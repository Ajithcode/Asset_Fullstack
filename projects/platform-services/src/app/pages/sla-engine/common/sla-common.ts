import { Component, ElementRef, EventEmitter, HostListener, Input, Output, inject, model, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import {
  Bell, Calendar, CalendarDays, ChartLine, ChartPie, ChevronDown, Download, Layers, LucideAngularModule, LucideIconData, Network, Target, Workflow
} from 'lucide-angular';
import { percentMin } from './sla-common.data';
import { SlaStore } from './sla-store';

/** Pages of the SLA Engine that have their own route */
export type SlaPage = 'definition' | 'monitoring' | 'breach' | 'reporting';
/** Tabs that switch content inside the current page */
export type SlaView = 'rules' | 'applicability' | 'escalation' | 'calendar';

interface SlaTab {
  label: string;
  icon: LucideIconData;
  page?: SlaPage;
  route?: string;
  view?: SlaView;
}

const BASE = '/platform-services/sla-engine';

const TABS: SlaTab[] = [
  { label: 'SLA Definition', icon: Layers, page: 'definition', route: `${BASE}/sla-definition` },
  { label: 'SLA Rules & Targets', icon: Target, view: 'rules' },
  { label: 'Applicability', icon: Network, view: 'applicability' },
  { label: 'Escalation Matrix', icon: Workflow, view: 'escalation' },
  { label: 'SLA Calendar', icon: CalendarDays, view: 'calendar' },
  { label: 'Monitoring', icon: ChartLine, page: 'monitoring', route: `${BASE}/monitoring` },
  { label: 'Breach Alerts', icon: Bell, page: 'breach', route: `${BASE}/breach-alerts` },
  { label: 'Reporting', icon: ChartPie, page: 'reporting', route: `${BASE}/reporting` }
];

/** Tab bar shared by every SLA Engine page: route tabs navigate, config tabs switch content in-page. */
@Component({
  selector: 'sla-tabs',
  standalone: true,
  imports: [RouterLink, LucideAngularModule],
  styleUrls: ['../../../shared/mnt-base.css', './sla-common.css'],
  template: `
    <nav class="sla-tabs" aria-label="SLA Engine">
      @for (t of tabs; track t.label) {
        @if (t.route) {
          <a class="sla-tab" [class.active]="t.page === page && !view" [routerLink]="t.route" (click)="t.page === page && viewChange.emit(null)">
            <lucide-icon [img]="t.icon" [size]="20" />{{ t.label }}
          </a>
        } @else {
          <button type="button" class="sla-tab" [class.active]="t.view === view" (click)="viewChange.emit(t.view ?? null)">
            <lucide-icon [img]="t.icon" [size]="20" />{{ t.label }}
          </button>
        }
      }
    </nav>
  `
})
export class SlaTabs {
  @Input({ required: true }) page!: SlaPage;
  @Input() view: SlaView | null = null;
  @Output() readonly viewChange = new EventEmitter<SlaView | null>();
  protected readonly tabs = TABS;
}

/** "Last 7 Days (21 Nov – 27 Nov 2026)" period selector */
@Component({
  selector: 'sla-range',
  standalone: true,
  imports: [FormsModule, LucideAngularModule],
  styleUrls: ['../../../shared/mnt-base.css', './sla-common.css'],
  template: `
    <label class="range-pick">
      <lucide-icon [img]="Calendar" [size]="18" />
      <select [ngModel]="range()" (ngModelChange)="range.set($event)" aria-label="Date range">
        @for (r of ranges; track r.key) { <option [value]="r.key">{{ r.label }}</option> }
      </select>
      <lucide-icon class="caret" [img]="ChevronDown" [size]="16" />
    </label>
  `
})
export class SlaRange {
  readonly range = model('7d');
  protected readonly ranges = inject(SlaStore).ranges;
  protected readonly Calendar = Calendar;
  protected readonly ChevronDown = ChevronDown;
}

export interface ExportOption {
  key: string;
  label: string;
}

/** Export button with a small menu of CSV downloads */
@Component({
  selector: 'sla-export',
  standalone: true,
  imports: [LucideAngularModule],
  styleUrls: ['../../../shared/mnt-base.css', './sla-common.css'],
  template: `
    <div class="export-wrap">
      <button type="button" class="btn btn-primary" (click)="open.set(!open())" [attr.aria-expanded]="open()">
        <lucide-icon [img]="Download" [size]="18" />Export<lucide-icon [img]="ChevronDown" [size]="16" />
      </button>
      @if (open()) {
        <div class="menu export-menu" role="menu">
          @for (o of options; track o.key) {
            <button type="button" role="menuitem" (click)="choose(o.key)">{{ o.label }}</button>
          }
        </div>
      }
    </div>
  `
})
export class SlaExport {
  @Input({ required: true }) options: ExportOption[] = [];
  @Output() readonly pick = new EventEmitter<string>();
  protected readonly open = signal(false);
  protected readonly Download = Download;
  protected readonly ChevronDown = ChevronDown;
  private readonly host = inject(ElementRef<HTMLElement>);

  @HostListener('document:click', ['$event'])
  onDocClick(e: MouseEvent): void {
    if (!this.host.nativeElement.contains(e.target as Node)) this.open.set(false);
  }

  choose(key: string): void {
    this.open.set(false);
    this.pick.emit(key);
  }
}

/** Column bars for "SLA Compliance / Performance by Priority" on a 90–100% scale (0–100% when a value is lower) */
@Component({
  selector: 'sla-priority-bars',
  standalone: true,
  styleUrls: ['../../../shared/mnt-base.css', './sla-common.css'],
  template: `
    <div class="pbars" [style.height.px]="height">
      <div class="pbars-axis">@for (t of ticks(); track t) { <span>{{ t }}%</span> }</div>
      <div class="pbars-plot" [style.grid-template-columns]="'repeat(' + (items.length || 1) + ', minmax(0, 1fr))'">
        @for (b of items; track b.priority; let i = $index) {
          <div class="pbar">
            <b>{{ b.value }}%</b>
            <span class="pbar-fill" [style.height.%]="((b.value - min()) / (100 - min())) * 100" [style.background]="colors[i % colors.length]"></span>
            <small>{{ b.priority }}</small>
          </div>
        } @empty {
          <p class="empty">No records in this period</p>
        }
      </div>
    </div>
  `
})
export class SlaPriorityBars {
  @Input({ required: true }) items: { priority: string; value: number }[] = [];
  @Input() height = 170;
  protected readonly colors = ['#22b53a', '#b89cf2', '#c7b2f5', '#ddd0fa'];

  protected min(): number {
    return percentMin(this.items.map((i) => i.value));
  }

  protected ticks(): number[] {
    const min = this.min();
    return [5, 4, 3, 2, 1, 0].map((k) => min + ((100 - min) / 5) * k);
  }
}
