import { Component, EventEmitter, Input, Output, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { CalendarDays, Flag, LucideAngularModule, LucideIconData, Snowflake, Target, Users, Warehouse, Wrench, LoaderCircle, CircleCheck } from 'lucide-angular';
import { MkCrumbs } from './kit';
import { WorkOrderStore } from './work-order.store';

export const WO_BASE = '/maintenance/work-order';

/** Tabs of a work order. Tabs with a route open that Work Order sub page; the others are local to the page. */
export const WO_TABS: { label: string; route?: string }[] = [
  { label: 'Overview' },
  { label: 'Tasks / Checklist', route: `${WO_BASE}/tasks-checklist` },
  { label: 'Spare Parts / Tools', route: `${WO_BASE}/spare-parts-tools` },
  { label: 'Labor / Cost', route: `${WO_BASE}/labor-cost` },
  { label: 'Closure / Approval', route: `${WO_BASE}/closure-approval` },
  { label: 'History' },
  { label: 'Attachments' }
];

/**
 * Header of WO-0004: breadcrumb, title with status, header buttons (projected), the fact strip
 * and the work order tabs. `active` is the selected tab label; local tabs are reported through `tabChange`.
 */
@Component({
  selector: 'mk-wo-header',
  standalone: true,
  imports: [RouterLink, LucideAngularModule, MkCrumbs],
  styleUrls: ['../shared/mnt-base.css', './kit.css'],
  styles: [`
    :host { display: flex; flex-direction: column; gap: 12px; }
    .wo-title { display: flex; align-items: center; gap: 14px; flex-wrap: wrap; }
    .wo-title h1 { margin: 0; font-size: 22px; font-weight: 800; color: var(--mp-ink); }
    .wo-title p { margin: 2px 0 0; font-size: 14px; font-weight: 600; color: var(--mp-ink); }
    .fact-strip { --facts: 7; }
  `],
  template: `
    <mk-crumbs [crumbs]="[{ label: 'Maintenance', link: '/maintenance' }, { label: 'Work Orders', link: base + '/create-schedule' }, { label: wo.header.no }]" />
    <div class="wo-title">
      <span class="thumb thumb--sm" style="width:72px;height:56px"><lucide-icon [img]="Snowflake" [size]="30" /></span>
      <div class="grow">
        <div class="inline">
          <h1>{{ wo.header.no }}</h1>
          <span class="status" [class.status--blue]="statusLabel === 'In Progress'" [class.status--green]="statusLabel !== 'In Progress'">
            <lucide-icon [img]="statusLabel === 'In Progress' ? LoaderCircle : CircleCheck" [size]="15" />{{ statusLabel }}
          </span>
        </div>
        <p>{{ wo.header.title }}</p>
      </div>
      <div class="head-actions"><ng-content /></div>
    </div>
    <div class="fact-strip">
      <div class="fact"><lucide-icon [img]="Warehouse" [size]="24" /><div><div class="fact-label">Asset</div><div class="fact-value">{{ wo.header.asset }} ({{ wo.header.assetName }})</div></div></div>
      <div class="fact"><lucide-icon [img]="Wrench" [size]="24" /><div><div class="fact-label">Work Order Type</div><div class="fact-value">{{ wo.header.type }}</div></div></div>
      <div class="fact"><lucide-icon [img]="Flag" [size]="24" style="color:#f59e0b" /><div><div class="fact-label">Priority</div><span class="pill pill--amber" style="min-width:0">{{ wo.header.priority }}</span></div></div>
      <div class="fact"><lucide-icon [img]="CalendarDays" [size]="24" /><div><div class="fact-label">Planned Start</div><div class="fact-value">{{ wo.header.plannedStart }}</div></div></div>
      <div class="fact"><lucide-icon [img]="CalendarDays" [size]="24" /><div><div class="fact-label">{{ dateLabel }}</div><div class="fact-value">{{ dateLabel === 'Due Date' ? wo.header.dueDate : wo.header.actualCompletion }}</div></div></div>
      <div class="fact"><lucide-icon [img]="Users" [size]="24" /><div><div class="fact-label">Assigned To</div><div class="fact-value">{{ wo.header.assignedTo }}</div></div></div>
      <div class="fact"><lucide-icon [img]="Target" [size]="24" /><div><div class="fact-label">SLA</div><div class="fact-value">{{ wo.header.sla }}</div></div></div>
    </div>
    <nav class="utabs" aria-label="Work order sections">
      @for (t of tabs; track t.label) {
        @if (t.route) {
          <a class="utab" [class.active]="t.label === active" [routerLink]="t.route">{{ t.label }}</a>
        } @else {
          <button type="button" class="utab" [class.active]="t.label === active" (click)="tabChange.emit(t.label)">{{ t.label }}</button>
        }
      }
    </nav>
  `
})
export class MkWoHeader {
  readonly wo = inject(WorkOrderStore);
  /** Label of the selected tab (one of WO_TABS) */
  @Input() active = 'Overview';
  /** Fifth fact: 'Due Date' (open work) or 'Actual Completion' (closure) */
  @Input() dateLabel: 'Due Date' | 'Actual Completion' = 'Due Date';
  /** Status text shown next to the number; defaults to the store's status */
  @Input() statusText: string | null = null;
  @Output() tabChange = new EventEmitter<string>();

  readonly tabs = WO_TABS;
  readonly base = WO_BASE;
  get statusLabel(): string {
    return this.statusText ?? this.wo.status();
  }

  protected readonly Snowflake = Snowflake;
  protected readonly Warehouse = Warehouse;
  protected readonly Wrench = Wrench;
  protected readonly Flag = Flag;
  protected readonly CalendarDays = CalendarDays;
  protected readonly Users = Users;
  protected readonly Target = Target;
  protected readonly LoaderCircle = LoaderCircle;
  protected readonly CircleCheck = CircleCheck;
}
