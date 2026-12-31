import { Component, OnInit, computed, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Observable } from 'rxjs';
import {
  Activity, CalendarClock, CircleAlert, CircleCheck, ClipboardList, Clock, Gauge, LucideAngularModule, Pencil, Plus, RefreshCw, Trash2, TriangleAlert, Wrench, X
} from 'lucide-angular';
import { Kpi, MkKpis, Toast, inr, num } from '../kit';
import { ApiAssets } from './api-assets';
import { day, isBreach, nextDueFrom, pmStatus, riskOf, today, woStatus } from './derive';
import { MaintenanceApi, apiErrorMessage, nextCode } from './maintenance-api';
import {
  ALERT_CONDITIONS, PDM_STATUSES, PM_FREQUENCIES, PM_STATUSES, PM_TYPES, PRIORITIES, PredictiveMaintenance, PreventiveMaintenance, RISK_LEVELS,
  SENSOR_TYPES, WorkOrder
} from './maintenance.models';
import { fmtDate, pillClass } from './mnt-utils';
import { WorkOrderDetail } from './work-order-detail';
import { WorkOrderForm } from './work-order-form';

/** What the panel lists: work orders of one type, PM schedules, or monitored assets (predictive / condition-based view). */
export type RecordsKind = 'wo' | 'pm' | 'pdm' | 'cbm';

interface PmForm {
  pmScheduleId: string;
  scheduleName: string;
  assetId: string;
  assetName: string;
  assetType: string;
  location: string;
  frequency: string;
  triggerType: string;
  lastMaintenanceDate: string;
  nextDueDate: string;
  autoCreateWorkOrder: boolean;
  priority: string;
  assignedTo: string;
  estimatedHours: number | null;
  description: string;
  status: string;
}

interface PdmForm {
  assetId: string;
  assetName: string;
  assetType: string;
  location: string;
  sensorType: string;
  thresholdValue: number | null;
  alertCondition: string;
  dataSourceDeviceId: string;
  riskLevel: string;
  healthScore: number | null;
  predictedIssue: string;
  predictedFailureDate: string;
  confidence: number | null;
  recommendedAction: string;
  modelName: string;
  status: string;
}

/** Finished statuses as the Maintenance service counts them (MaintenanceStatusEndpoints.FinishedStatuses). */
const FINISHED = ['Completed', 'Closed', 'Cancelled', 'Canceled', 'Rejected'];
const isOpen = (w: WorkOrder) => !FINISHED.includes(w.status ?? '');
const statusOf = (w: WorkOrder) => (isOpen(w) ? woStatus(w) : w.status || 'Completed');
const isoOrNull = (d: string) => (d ? `${d}T00:00:00Z` : null);
const numOrNull = (v: number | null | string) => (v === null || v === '' || v === undefined ? null : Number(v));

/**
 * Live records behind a Maintenance Types page (api mode): work orders of the page's type (/api/work-orders), PM schedules
 * (/api/preventive-maintenance) or monitored assets (/api/predictive-maintenance) with KPIs, create / edit / delete.
 * Work orders open in the shared work order form and detail panel.
 */
@Component({
  selector: 'app-mnt-type-records',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkKpis, WorkOrderForm, WorkOrderDetail],
  styleUrls: ['./mnt-base.css', '../kit/kit.css'],
  template: `
    <mk-kpis [items]="kpis()" />
    <section class="card card--flush">
      <div class="card-head">
        <h2 class="card-title"><lucide-icon [img]="icons.ClipboardList" [size]="20" />{{ heading() }} <small>({{ rows().length }})</small></h2>
        <div class="tr-actions">
          <input class="control tr-search" placeholder="Search…" [ngModel]="search()" (ngModelChange)="search.set($event)" aria-label="Search records" />
          <button class="btn btn-outline btn-sm" type="button" (click)="reload()"><lucide-icon [img]="icons.RefreshCw" [size]="15" />Refresh</button>
          <button class="btn btn-primary btn-sm" type="button" (click)="create()"><lucide-icon [img]="icons.Plus" [size]="15" />{{ newLabel() }}</button>
        </div>
      </div>
      @if (storeError(); as e) { <div class="alert tr-pad">{{ e }}</div> }
      <div class="table-scroll">
        <table class="tbl">
          @switch (kind()) {
            @case ('wo') {
              <thead><tr><th>Work Order</th><th>Title</th><th>Asset</th><th>Category</th><th>Priority</th><th>Status</th><th>Due</th><th>Assigned To</th><th>Total Cost</th><th></th></tr></thead>
              <tbody>
                @for (w of woRows(); track w.id) {
                  <tr class="clickable" (click)="openWo(w)">
                    <td class="strong nowrap">{{ w.workOrderId }}</td><td>{{ w.title }}</td><td>{{ w.assetName || w.assetId }}<div class="muted">{{ w.assetId }}</div></td>
                    <td>{{ w.category || '—' }}</td><td><span class="pill" [class]="'pill ' + pill(w.priority)">{{ w.priority }}</span></td>
                    <td><span class="pill" [class]="'pill ' + pill(woStatus(w))">{{ woStatus(w) }}</span></td>
                    <td class="nowrap">{{ fmtDate(w.dueDate ?? w.scheduledDate) }}</td><td>{{ w.assignedTechnician || '—' }}</td><td class="nowrap">{{ inr(w.totalCost || 0) }}</td>
                    <td class="nowrap" (click)="$event.stopPropagation()">
                      <button class="icon-btn" type="button" aria-label="Edit" (click)="editWo(w)"><lucide-icon [img]="icons.Pencil" [size]="15" /></button>
                      <button class="icon-btn" type="button" aria-label="Delete" (click)="askDelete(w.id, w.workOrderId)"><lucide-icon [img]="icons.Trash2" [size]="15" /></button>
                    </td>
                  </tr>
                } @empty { <tr><td colspan="10" class="muted tr-empty">{{ emptyText() }}</td></tr> }
              </tbody>
            }
            @case ('pm') {
              <thead><tr><th>Schedule</th><th>Name</th><th>Asset</th><th>Frequency</th><th>Trigger</th><th>Last Done</th><th>Next Due</th><th>Priority</th><th>Assigned To</th><th>Status</th><th></th></tr></thead>
              <tbody>
                @for (p of pmRows(); track p.id) {
                  <tr>
                    <td class="strong nowrap">{{ p.pmScheduleId }}</td><td>{{ p.scheduleName || '—' }}</td><td>{{ p.assetName || p.assetId }}<div class="muted">{{ p.assetId }}</div></td>
                    <td>{{ p.frequency }}</td><td>{{ p.triggerType }}</td><td class="nowrap">{{ fmtDate(p.lastMaintenanceDate) }}</td><td class="nowrap">{{ fmtDate(p.nextDueDate) }}</td>
                    <td>{{ p.priority || '—' }}</td><td>{{ p.assignedTo || '—' }}</td><td><span class="pill" [class]="'pill ' + pill(pmState(p))">{{ pmState(p) }}</span></td>
                    <td class="nowrap">
                      <button class="icon-btn" type="button" aria-label="Edit" (click)="editPm(p)"><lucide-icon [img]="icons.Pencil" [size]="15" /></button>
                      <button class="icon-btn" type="button" aria-label="Delete" (click)="askDelete(p.id, p.pmScheduleId)"><lucide-icon [img]="icons.Trash2" [size]="15" /></button>
                    </td>
                  </tr>
                } @empty { <tr><td colspan="11" class="muted tr-empty">{{ emptyText() }}</td></tr> }
              </tbody>
            }
            @default {
              @if (kind() === 'cbm') {
                <thead><tr><th>Asset</th><th>Sensor</th><th>Rule</th><th>Last Reading</th><th>Read At</th><th>Device</th><th>Condition</th><th>Status</th><th></th></tr></thead>
              } @else {
                <thead><tr><th>Asset</th><th>Sensor</th><th>Model</th><th>Risk</th><th>Health</th><th>Predicted Issue</th><th>Predicted Failure</th><th>Confidence</th><th>Status</th><th></th></tr></thead>
              }
              <tbody>
                @for (p of pdmRows(); track p.id) {
                  <tr>
                    <td>{{ p.assetName || p.assetId }}<div class="muted">{{ p.assetId }}</div></td><td>{{ p.sensorType }}</td>
                    @if (kind() === 'cbm') {
                      <td class="nowrap">{{ p.alertCondition || 'Above Threshold' }} {{ p.thresholdValue }}</td><td>{{ p.lastReading ?? '—' }}</td>
                      <td class="nowrap">{{ fmtDate(p.lastReadingAt) }}</td><td>{{ p.dataSourceDeviceId || '—' }}</td>
                      <td><span class="pill" [class]="'pill ' + (breach(p) ? 'pill--red' : 'pill--green')">{{ breach(p) ? 'Threshold breached' : 'Within limit' }}</span></td>
                    } @else {
                      <td>{{ p.modelName || '—' }}</td><td><span class="pill" [class]="'pill ' + pill(risk(p))">{{ risk(p) }}</span></td>
                      <td>{{ p.healthScore ?? '—' }}{{ p.healthScore !== null && p.healthScore !== undefined ? '%' : '' }}</td><td>{{ p.predictedIssue || '—' }}</td>
                      <td class="nowrap">{{ fmtDate(p.predictedFailureDate) }}</td><td>{{ p.confidence ?? '—' }}{{ p.confidence !== null && p.confidence !== undefined ? '%' : '' }}</td>
                    }
                    <td><span class="pill" [class]="'pill ' + pill(p.status)">{{ p.status || 'Monitoring' }}</span></td>
                    <td class="nowrap">
                      <button class="icon-btn" type="button" aria-label="Edit" (click)="editPdm(p)"><lucide-icon [img]="icons.Pencil" [size]="15" /></button>
                      <button class="icon-btn" type="button" aria-label="Delete" (click)="askDelete(p.id, p.assetId + ' – ' + p.sensorType)"><lucide-icon [img]="icons.Trash2" [size]="15" /></button>
                    </td>
                  </tr>
                } @empty { <tr><td [attr.colspan]="kind() === 'cbm' ? 9 : 10" class="muted tr-empty">{{ emptyText() }}</td></tr> }
              </tbody>
            }
          }
        </table>
      </div>
      @if (pendingDelete(); as d) {
        <div class="confirm tr-pad">
          <span class="grow">Delete {{ d.label }}? This cannot be undone.</span>
          <button class="btn btn-outline btn-sm" type="button" (click)="pendingDelete.set(null)">Cancel</button>
          <button class="btn btn-danger btn-sm" type="button" [disabled]="busy()" (click)="confirmDelete()">Delete</button>
        </div>
      }
    </section>

    <datalist id="mnt-type-assets">@for (a of assets.items(); track a.tag) { <option [value]="a.tag">{{ a.name }}</option> }</datalist>

    @if (woForm(); as f) {
      <app-mnt-work-order-form [workOrder]="f.workOrder" [seed]="f.seed" (saved)="woSaved($event)" (closed)="woForm.set(null)" />
    }
    @if (woDetail(); as w) {
      <app-mnt-work-order-detail [workOrder]="w" (closed)="woDetail.set(null)" (edit)="editWo($event)" (duplicate)="duplicateWo($event)" (notify)="toast.show($event)" />
    }

    @if (pmForm) {
      <div class="backdrop" (click)="closeDrawer()"></div>
      <aside class="drawer" role="dialog" aria-label="PM schedule form">
        <div class="drawer-head">
          <h2 class="grow">{{ editingId() ? 'Edit PM Schedule ' + pmForm.pmScheduleId : 'New PM Schedule' }}</h2>
          <button type="button" class="icon-btn" aria-label="Close" (click)="closeDrawer()"><lucide-icon [img]="icons.X" [size]="18" /></button>
        </div>
        <form class="drawer-body" (ngSubmit)="savePm()">
          @if (formError(); as e) { <div class="alert">{{ e }}</div> }
          <div class="form-grid">
            <label class="field"><span class="field-label">Schedule ID <span class="req">*</span></span><input class="control" name="pmid" [(ngModel)]="pmForm.pmScheduleId" [readonly]="!!editingId()" /></label>
            <label class="field"><span class="field-label">Status</span><select class="control" name="pmstatus" [(ngModel)]="pmForm.status">@for (s of pmStatuses; track s) { <option [value]="s">{{ s }}</option> }</select></label>
            <label class="field span-2"><span class="field-label">Schedule Name</span><input class="control" name="pmname" [(ngModel)]="pmForm.scheduleName" placeholder="e.g. Chiller – Quarterly PM" /></label>
            <label class="field"><span class="field-label">Asset Tag <span class="req">*</span></span><input class="control" name="pmasset" list="mnt-type-assets" [(ngModel)]="pmForm.assetId" (ngModelChange)="pickAsset(pmForm, $event)" /></label>
            <label class="field"><span class="field-label">Asset Name</span><input class="control" name="pmassetname" [(ngModel)]="pmForm.assetName" /></label>
            <label class="field"><span class="field-label">Asset Type</span><input class="control" name="pmtype" [(ngModel)]="pmForm.assetType" /></label>
            <label class="field"><span class="field-label">Location</span><input class="control" name="pmloc" [(ngModel)]="pmForm.location" /></label>
            <label class="field"><span class="field-label">Frequency <span class="req">*</span></span><select class="control" name="pmfreq" [(ngModel)]="pmForm.frequency"><option value="" disabled>Select</option>@for (s of frequencies; track s) { <option [value]="s">{{ s }}</option> }</select></label>
            <label class="field"><span class="field-label">Trigger Type <span class="req">*</span></span><select class="control" name="pmtrig" [(ngModel)]="pmForm.triggerType"><option value="" disabled>Select</option>@for (s of triggerTypes; track s) { <option [value]="s">{{ s }}</option> }</select></label>
            <label class="field"><span class="field-label">Last Maintenance</span><input class="control" type="date" name="pmlast" [(ngModel)]="pmForm.lastMaintenanceDate" /></label>
            <label class="field"><span class="field-label">Next Due</span><input class="control" type="date" name="pmnext" [(ngModel)]="pmForm.nextDueDate" /><span class="field-hint">Empty: one interval after the last maintenance (or today).</span></label>
            <label class="field"><span class="field-label">Priority</span><select class="control" name="pmprio" [(ngModel)]="pmForm.priority">@for (s of priorities; track s) { <option [value]="s">{{ s }}</option> }</select></label>
            <label class="field"><span class="field-label">Assigned To</span><input class="control" name="pmassign" [(ngModel)]="pmForm.assignedTo" /></label>
            <label class="field"><span class="field-label">Estimated Hours</span><input class="control" type="number" min="0" step="0.5" name="pmhours" [(ngModel)]="pmForm.estimatedHours" /></label>
            <label class="check field"><input type="checkbox" name="pmauto" [(ngModel)]="pmForm.autoCreateWorkOrder" />Auto-create work order when due</label>
            <label class="field span-2"><span class="field-label">Description</span><textarea class="control" name="pmdesc" [(ngModel)]="pmForm.description"></textarea></label>
          </div>
        </form>
        <div class="drawer-foot">
          <button class="btn btn-outline" type="button" (click)="closeDrawer()">Cancel</button>
          <button class="btn btn-primary" type="button" [disabled]="busy()" (click)="savePm()">{{ busy() ? 'Saving…' : 'Save' }}</button>
        </div>
      </aside>
    }

    @if (pdmForm) {
      <div class="backdrop" (click)="closeDrawer()"></div>
      <aside class="drawer" role="dialog" aria-label="Monitored asset form">
        <div class="drawer-head">
          <h2 class="grow">{{ editingId() ? 'Edit Monitoring Rule' : 'New Monitoring Rule' }}</h2>
          <button type="button" class="icon-btn" aria-label="Close" (click)="closeDrawer()"><lucide-icon [img]="icons.X" [size]="18" /></button>
        </div>
        <form class="drawer-body" (ngSubmit)="savePdm()">
          @if (formError(); as e) { <div class="alert">{{ e }}</div> }
          <div class="form-grid">
            <label class="field"><span class="field-label">Asset Tag <span class="req">*</span></span><input class="control" name="pdasset" list="mnt-type-assets" [(ngModel)]="pdmForm.assetId" (ngModelChange)="pickAsset(pdmForm, $event)" /></label>
            <label class="field"><span class="field-label">Asset Name</span><input class="control" name="pdassetname" [(ngModel)]="pdmForm.assetName" /></label>
            <label class="field"><span class="field-label">Asset Type</span><input class="control" name="pdtype" [(ngModel)]="pdmForm.assetType" /></label>
            <label class="field"><span class="field-label">Location</span><input class="control" name="pdloc" [(ngModel)]="pdmForm.location" /></label>
            <label class="field"><span class="field-label">Sensor Type <span class="req">*</span></span><select class="control" name="pdsensor" [(ngModel)]="pdmForm.sensorType"><option value="" disabled>Select</option>@for (s of sensorTypes; track s) { <option [value]="s">{{ s }}</option> }</select></label>
            <label class="field"><span class="field-label">Data Source Device</span><input class="control" name="pddev" [(ngModel)]="pdmForm.dataSourceDeviceId" /></label>
            <label class="field"><span class="field-label">Alert Condition</span><select class="control" name="pdcond" [(ngModel)]="pdmForm.alertCondition">@for (s of alertConditions; track s) { <option [value]="s">{{ s }}</option> }</select></label>
            <label class="field"><span class="field-label">Threshold</span><input class="control" type="number" name="pdthr" [(ngModel)]="pdmForm.thresholdValue" /></label>
            <label class="field"><span class="field-label">Risk Level <span class="req">*</span></span><select class="control" name="pdrisk" [(ngModel)]="pdmForm.riskLevel">@for (s of riskLevels; track s) { <option [value]="s">{{ s }}</option> }</select></label>
            <label class="field"><span class="field-label">Status</span><select class="control" name="pdstatus" [(ngModel)]="pdmForm.status">@for (s of pdmStatuses; track s) { <option [value]="s">{{ s }}</option> }</select></label>
            <label class="field"><span class="field-label">Health Score (0–100)</span><input class="control" type="number" min="0" max="100" name="pdhealth" [(ngModel)]="pdmForm.healthScore" /></label>
            <label class="field"><span class="field-label">Confidence % (0–100)</span><input class="control" type="number" min="0" max="100" name="pdconf" [(ngModel)]="pdmForm.confidence" /></label>
            <label class="field"><span class="field-label">Prediction Model</span><input class="control" name="pdmodel" [(ngModel)]="pdmForm.modelName" /></label>
            <label class="field"><span class="field-label">Predicted Failure Date</span><input class="control" type="date" name="pdfail" [(ngModel)]="pdmForm.predictedFailureDate" /></label>
            <label class="field span-2"><span class="field-label">Predicted Issue</span><input class="control" name="pdissue" [(ngModel)]="pdmForm.predictedIssue" /></label>
            <label class="field span-2"><span class="field-label">Recommended Action</span><textarea class="control" name="pdaction" [(ngModel)]="pdmForm.recommendedAction"></textarea></label>
          </div>
        </form>
        <div class="drawer-foot">
          <button class="btn btn-outline" type="button" (click)="closeDrawer()">Cancel</button>
          <button class="btn btn-primary" type="button" [disabled]="busy()" (click)="savePdm()">{{ busy() ? 'Saving…' : 'Save' }}</button>
        </div>
      </aside>
    }
  `,
  styles: [
    `
      :host { display: flex; flex-direction: column; gap: 14px; }
      .tr-actions { display: flex; gap: 8px; align-items: center; flex-wrap: wrap; }
      .tr-search { height: 32px; width: 200px; }
      .tr-pad { margin: 0 16px 14px; }
      .tr-empty { text-align: center; padding: 18px; }
      .table-scroll { padding: 0 16px 14px; }
    `
  ]
})
export class TypeRecords implements OnInit {
  readonly api = inject(MaintenanceApi);
  readonly assets = inject(ApiAssets);
  readonly toast = inject(Toast);

  readonly kind = input.required<RecordsKind>();
  /** Work orders shown (kind 'wo'). */
  readonly filter = input<(w: WorkOrder) => boolean>(() => true);
  /** Prefill for new work orders, e.g. { workType: 'Corrective', category: 'Breakdown' }. */
  readonly seed = input<Partial<WorkOrder>>({});
  readonly title = input('');

  readonly icons = { Activity, CalendarClock, CircleAlert, CircleCheck, ClipboardList, Clock, Gauge, Pencil, Plus, RefreshCw, Trash2, TriangleAlert, Wrench, X };
  readonly fmtDate = fmtDate;
  readonly pill = pillClass;
  readonly inr = inr;
  readonly woStatus = statusOf;
  readonly breach = isBreach;
  readonly risk = riskOf;

  readonly frequencies = PM_FREQUENCIES;
  readonly triggerTypes = PM_TYPES;
  readonly pmStatuses = PM_STATUSES;
  readonly priorities = PRIORITIES;
  readonly sensorTypes = SENSOR_TYPES;
  readonly alertConditions = ALERT_CONDITIONS;
  readonly riskLevels = RISK_LEVELS;
  readonly pdmStatuses = PDM_STATUSES;

  readonly search = signal('');
  readonly busy = signal(false);
  readonly formError = signal<string | null>(null);
  readonly editingId = signal<string | null>(null);
  readonly pendingDelete = signal<{ id: string; label: string } | null>(null);
  readonly woForm = signal<{ workOrder: WorkOrder | null; seed: Partial<WorkOrder> | null } | null>(null);
  readonly woDetail = signal<WorkOrder | null>(null);
  pmForm: PmForm | null = null;
  pdmForm: PdmForm | null = null;

  private readonly q = computed(() => this.search().trim().toLowerCase());
  private match(...values: (string | null | undefined)[]): boolean {
    const q = this.q();
    return !q || values.some((v) => (v ?? '').toLowerCase().includes(q));
  }

  readonly allWo = computed(() => this.api.workOrders.items().filter((w) => this.filter()(w)));
  readonly woRows = computed(() => this.allWo().filter((w) => this.match(w.workOrderId, w.title, w.assetId, w.assetName, w.assignedTechnician)));
  readonly pmRows = computed(() => this.api.preventive.items().filter((p) => this.match(p.pmScheduleId, p.scheduleName, p.assetId, p.assetName, p.assignedTo)));
  readonly pdmRows = computed(() => this.api.predictive.items().filter((p) => this.match(p.assetId, p.assetName, p.sensorType, p.predictedIssue, p.modelName)));
  readonly rows = computed<unknown[]>(() => (this.kind() === 'wo' ? this.woRows() : this.kind() === 'pm' ? this.pmRows() : this.pdmRows()));

  readonly heading = computed(() => this.title() || ({ wo: 'Work Orders', pm: 'PM Schedules', pdm: 'Monitored Assets', cbm: 'Condition Monitoring Rules' } as const)[this.kind()]);
  readonly newLabel = computed(() => ({ wo: 'New Work Order', pm: 'New PM Schedule', pdm: 'New Monitoring Rule', cbm: 'New Monitoring Rule' } as const)[this.kind()]);
  readonly emptyText = computed(() => (this.loading() ? 'Loading…' : this.search() ? 'No records match the search.' : 'No records yet.'));
  readonly loading = computed(() => this.store().loading());
  readonly storeError = computed(() => this.store().error());

  readonly kpis = computed<Kpi[]>(() => {
    switch (this.kind()) {
      case 'wo': {
        const all = this.allWo();
        const open = all.filter(isOpen);
        const overdue = all.filter((w) => statusOf(w) === 'Overdue').length;
        const done = all.filter((w) => w.status === 'Completed' || w.status === 'Closed').length;
        const cost = all.reduce((s, w) => s + (w.totalCost || 0), 0);
        return [
          { label: 'Total', value: num(all.length), icon: ClipboardList, tone: 'purple' },
          { label: 'Open', value: num(open.length), icon: Wrench, tone: 'blue' },
          { label: 'Overdue', value: num(overdue), icon: TriangleAlert, tone: 'red' },
          { label: 'Completed', value: num(done), icon: CircleCheck, tone: 'green' },
          { label: 'Total Cost', value: inr(cost), icon: Clock, tone: 'amber' }
        ];
      }
      case 'pm': {
        const all = this.api.preventive.items();
        const wos = this.api.workOrders.items();
        const states = all.map((p) => pmStatus(p, wos));
        const in30 = all.filter((p) => { const d = day(p.nextDueDate); return d && d >= today() && d <= nextDueFrom(today(), 'Monthly'); }).length;
        return [
          { label: 'PM Schedules', value: num(all.length), icon: CalendarClock, tone: 'purple' },
          { label: 'On Schedule', value: num(states.filter((s) => s === 'On Schedule').length), icon: CircleCheck, tone: 'green' },
          { label: 'Overdue', value: num(states.filter((s) => s === 'Overdue').length), icon: TriangleAlert, tone: 'red' },
          { label: 'Due in 30 Days', value: num(in30), icon: Clock, tone: 'amber' },
          { label: 'Auto Work Orders', value: num(all.filter((p) => p.autoCreateWorkOrder).length), icon: Wrench, tone: 'blue' }
        ];
      }
      default: {
        const all = this.api.predictive.items();
        const health = all.filter((p) => p.healthScore !== null && p.healthScore !== undefined);
        const avg = health.length ? Math.round(health.reduce((s, p) => s + (p.healthScore ?? 0), 0) / health.length) : 0;
        return this.kind() === 'cbm'
          ? [
              { label: 'Monitoring Rules', value: num(all.length), icon: Gauge, tone: 'purple' },
              { label: 'Threshold Breached', value: num(all.filter(isBreach).length), icon: CircleAlert, tone: 'red' },
              { label: 'With Live Device', value: num(all.filter((p) => !!p.dataSourceDeviceId).length), icon: Activity, tone: 'blue' },
              { label: 'Work Order Raised', value: num(all.filter((p) => !!p.workOrderId).length), icon: Wrench, tone: 'amber' }
            ]
          : [
              { label: 'Monitored Assets', value: num(all.length), icon: Activity, tone: 'purple' },
              { label: 'High Risk', value: num(all.filter((p) => riskOf(p) === 'High').length), icon: TriangleAlert, tone: 'red' },
              { label: 'At Risk', value: num(all.filter((p) => riskOf(p) === 'At Risk').length), icon: CircleAlert, tone: 'amber' },
              { label: 'Avg. Health Score', value: health.length ? `${avg}%` : '—', icon: Gauge, tone: 'green' },
              { label: 'Work Order Raised', value: num(all.filter((p) => !!p.workOrderId).length), icon: Wrench, tone: 'blue' }
            ];
      }
    }
  });

  ngOnInit(): void {
    this.api.workOrders.load();
    if (this.kind() === 'pm') this.api.preventive.load();
    if (this.kind() === 'pdm' || this.kind() === 'cbm') this.api.predictive.load();
    if (this.kind() !== 'wo') this.assets.ensureLoaded();
  }

  private store() {
    const k = this.kind();
    return k === 'wo' ? this.api.workOrders : k === 'pm' ? this.api.preventive : this.api.predictive;
  }

  reload(): void {
    this.store().load(true);
  }

  pmState(p: PreventiveMaintenance): string {
    return pmStatus(p, this.api.workOrders.items());
  }

  // ===== Work orders =====
  create(): void {
    this.formError.set(null);
    this.editingId.set(null);
    switch (this.kind()) {
      case 'wo':
        this.woForm.set({ workOrder: null, seed: { ...this.seed() } });
        return;
      case 'pm':
        this.pmForm = {
          pmScheduleId: nextCode('PM', this.api.preventive.items().map((p) => p.pmScheduleId)), scheduleName: '', assetId: '', assetName: '', assetType: '',
          location: '', frequency: 'Monthly', triggerType: 'Time Based', lastMaintenanceDate: '', nextDueDate: '', autoCreateWorkOrder: true,
          priority: 'Medium', assignedTo: '', estimatedHours: null, description: '', status: 'Active'
        };
        return;
      default:
        this.pdmForm = {
          assetId: '', assetName: '', assetType: '', location: '', sensorType: '', thresholdValue: null, alertCondition: 'Above Threshold', dataSourceDeviceId: '',
          riskLevel: 'Healthy', healthScore: null, predictedIssue: '', predictedFailureDate: '', confidence: null, recommendedAction: '', modelName: '',
          status: 'Monitoring'
        };
    }
  }

  openWo(w: WorkOrder): void {
    this.woDetail.set(w);
  }

  editWo(w: WorkOrder): void {
    this.woDetail.set(null);
    this.woForm.set({ workOrder: w, seed: null });
  }

  duplicateWo(w: WorkOrder): void {
    this.woDetail.set(null);
    const { id: _id, workOrderId: _no, history: _h, createdAt: _c, updatedAt: _u, ...rest } = w;
    this.woForm.set({ workOrder: null, seed: { ...rest, status: 'Open', progress: 0 } });
  }

  woSaved(w: WorkOrder): void {
    this.woForm.set(null);
    this.toast.show(`${w.workOrderId} saved`);
  }

  // ===== PM / predictive =====
  pickAsset(form: { assetId: string; assetName: string; assetType: string; location: string }, tag: string): void {
    const a = this.assets.find(tag);
    if (!a) return;
    form.assetName = a.name;
    if (!form.assetType) form.assetType = a.type;
    if (!form.location) form.location = [a.site, a.building].filter(Boolean).join(' - ');
  }

  editPm(p: PreventiveMaintenance): void {
    this.formError.set(null);
    this.editingId.set(p.id);
    this.pmForm = {
      pmScheduleId: p.pmScheduleId, scheduleName: p.scheduleName ?? '', assetId: p.assetId, assetName: p.assetName ?? '', assetType: p.assetType ?? '',
      location: p.location ?? '', frequency: p.frequency, triggerType: p.triggerType, lastMaintenanceDate: day(p.lastMaintenanceDate),
      nextDueDate: day(p.nextDueDate), autoCreateWorkOrder: p.autoCreateWorkOrder, priority: p.priority ?? 'Medium', assignedTo: p.assignedTo ?? '',
      estimatedHours: p.estimatedHours, description: p.description ?? '', status: p.status ?? 'Active'
    };
  }

  savePm(): void {
    const f = this.pmForm;
    if (!f) return;
    const problem = !f.pmScheduleId.trim() ? 'Schedule ID is required.' : !f.assetId.trim() ? 'Asset tag is required.'
      : !f.frequency ? 'Frequency is required.' : !f.triggerType ? 'Trigger type is required.' : null;
    if (problem) return this.formError.set(problem);
    const id = this.editingId();
    const existing = id ? this.api.preventive.byId(id) : undefined;
    const next = f.nextDueDate || nextDueFrom(f.lastMaintenanceDate || today(), f.frequency);
    const body: Partial<PreventiveMaintenance> = {
      ...(existing ?? { checklist: [] }),
      id: id ?? undefined,
      pmScheduleId: f.pmScheduleId.trim(), scheduleName: f.scheduleName.trim() || null, assetId: f.assetId.trim(), assetName: f.assetName.trim(),
      assetType: f.assetType.trim() || null, location: f.location.trim() || null, frequency: f.frequency, triggerType: f.triggerType,
      lastMaintenanceDate: isoOrNull(f.lastMaintenanceDate), nextDueDate: isoOrNull(next), autoCreateWorkOrder: f.autoCreateWorkOrder,
      priority: f.priority || null, assignedTo: f.assignedTo.trim() || null, estimatedHours: numOrNull(f.estimatedHours),
      description: f.description.trim() || null, status: f.status
    };
    this.persist(this.api.preventive.save(body), `${body.pmScheduleId} saved`);
  }

  editPdm(p: PredictiveMaintenance): void {
    this.formError.set(null);
    this.editingId.set(p.id);
    this.pdmForm = {
      assetId: p.assetId, assetName: p.assetName ?? '', assetType: p.assetType ?? '', location: p.location ?? '', sensorType: p.sensorType,
      thresholdValue: p.thresholdValue, alertCondition: p.alertCondition ?? 'Above Threshold', dataSourceDeviceId: p.dataSourceDeviceId ?? '',
      riskLevel: p.riskLevel || 'Healthy', healthScore: p.healthScore, predictedIssue: p.predictedIssue ?? '', predictedFailureDate: day(p.predictedFailureDate),
      confidence: p.confidence, recommendedAction: p.recommendedAction ?? '', modelName: p.modelName ?? '', status: p.status ?? 'Monitoring'
    };
  }

  savePdm(): void {
    const f = this.pdmForm;
    if (!f) return;
    const health = numOrNull(f.healthScore);
    const conf = numOrNull(f.confidence);
    const problem = !f.assetId.trim() ? 'Asset tag is required.' : !f.sensorType ? 'Sensor type is required.' : !f.riskLevel ? 'Risk level is required.'
      : health !== null && (health < 0 || health > 100) ? 'Health score must be between 0 and 100.'
      : conf !== null && (conf < 0 || conf > 100) ? 'Confidence must be between 0 and 100.' : null;
    if (problem) return this.formError.set(problem);
    const id = this.editingId();
    const existing = id ? this.api.predictive.byId(id) : undefined;
    const body: Partial<PredictiveMaintenance> = {
      ...(existing ?? { anomalies: [] }),
      id: id ?? undefined,
      assetId: f.assetId.trim(), assetName: f.assetName.trim(), assetType: f.assetType.trim() || null, location: f.location.trim() || null,
      sensorType: f.sensorType, thresholdValue: numOrNull(f.thresholdValue) ?? 0, alertCondition: f.alertCondition || null,
      dataSourceDeviceId: f.dataSourceDeviceId.trim() || null, riskLevel: f.riskLevel, healthScore: health, predictedIssue: f.predictedIssue.trim() || null,
      predictedFailureDate: isoOrNull(f.predictedFailureDate), confidence: conf, recommendedAction: f.recommendedAction.trim() || null,
      modelName: f.modelName.trim() || null, status: f.status
    };
    this.persist(this.api.predictive.save(body), `${body.assetId} – ${body.sensorType} saved`);
  }

  private persist(call: Observable<unknown>, message: string): void {
    this.busy.set(true);
    this.formError.set(null);
    call.subscribe({
      next: () => {
        this.busy.set(false);
        this.closeDrawer();
        this.toast.show(message);
      },
      error: (e: unknown) => {
        this.busy.set(false);
        this.formError.set(apiErrorMessage(e));
      }
    });
  }

  closeDrawer(): void {
    if (this.busy()) return;
    this.pmForm = null;
    this.pdmForm = null;
    this.editingId.set(null);
  }

  // ===== Delete =====
  askDelete(id: string, label: string): void {
    this.pendingDelete.set({ id, label });
  }

  confirmDelete(): void {
    const d = this.pendingDelete();
    if (!d) return;
    this.busy.set(true);
    this.store().remove(d.id).subscribe({
      next: () => {
        this.busy.set(false);
        this.pendingDelete.set(null);
        this.toast.show(`${d.label} deleted`);
      },
      error: (e: unknown) => {
        this.busy.set(false);
        this.pendingDelete.set(null);
        this.toast.show(apiErrorMessage(e));
      }
    });
  }
}
