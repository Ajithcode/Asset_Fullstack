import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Archive, CircleCheck, ClipboardCheck, Clock, LucideAngularModule, RotateCcw, TriangleAlert, X } from 'lucide-angular';
import { Kpi, MkKpis, MkPageHead, Toast, inr, num } from '../../../kit';
import { day, woDue } from '../../../shared/derive';
import { MaintenanceApi, apiErrorMessage, currentUserName } from '../../../shared/maintenance-api';
import { WorkOrder } from '../../../shared/maintenance.models';
import { fmtDate, fmtDateTime, pillClass } from '../../../shared/mnt-utils';
import { WorkOrderDetail } from '../../../shared/work-order-detail';
import { AuthService } from 'shared-ui';

type Queue = 'pending' | 'closed';

/**
 * Closure / Approval in api mode: completed work orders from the Maintenance service waiting for sign-off, and the closed
 * ones. Close & Archive and Reopen save the work order's status (with the remarks in its notes) through PUT /api/work-orders/{id};
 * the server records each change in the work order history.
 */
@Component({
  selector: 'mnt-closure-queue',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkKpis, WorkOrderDetail],
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css'],
  template: `
    <div class="mk cq">
      <mk-page-head [crumbs]="crumbs" title="Closure / Approval" subtitle="Review completed work orders, then close and archive them or send them back." [icon]="icons.ClipboardCheck" />
      <mk-kpis [items]="kpis()" />
      <section class="card card--flush">
        <div class="card-head">
          <div class="seg" role="tablist" aria-label="Queue">
            <button type="button" role="tab" [class.on]="queue() === 'pending'" (click)="queue.set('pending')">Awaiting Closure ({{ pending().length }})</button>
            <button type="button" role="tab" [class.on]="queue() === 'closed'" (click)="queue.set('closed')">Closed ({{ closed().length }})</button>
          </div>
          <input class="control cq-search" placeholder="Search work orders…" [ngModel]="search()" (ngModelChange)="search.set($event)" aria-label="Search" />
        </div>
        @if (api.workOrders.error(); as e) { <div class="alert cq-pad">{{ e }}</div> }
        <div class="table-scroll cq-pad">
          <table class="tbl">
            <thead><tr><th>Work Order</th><th>Title</th><th>Asset</th><th>Type</th><th>Technician</th><th>Due</th><th>Completed</th><th>Tasks</th><th>Total Cost</th><th>Status</th><th></th></tr></thead>
            <tbody>
              @for (w of rows(); track w.id) {
                <tr class="clickable" (click)="detail.set(w)">
                  <td class="strong nowrap">{{ w.workOrderId }}</td><td>{{ w.title }}</td><td>{{ w.assetName || w.assetId }}<div class="muted">{{ w.assetId }}</div></td>
                  <td>{{ w.workType }}</td><td>{{ w.assignedTechnician || '—' }}</td><td class="nowrap">{{ fmtDate(w.dueDate ?? w.scheduledDate) }}</td>
                  <td class="nowrap">{{ fmtDateTime(w.actualEndDate) }}@if (late(w)) { <div class="c-bad">Late</div> }</td>
                  <td>{{ doneTasks(w) }}/{{ w.tasks.length || 0 }}</td><td class="nowrap">{{ inr(w.totalCost || 0) }}</td>
                  <td><span class="pill" [class]="'pill ' + pill(w.status)">{{ w.status }}</span></td>
                  <td class="nowrap" (click)="$event.stopPropagation()">
                    @if (queue() === 'pending') {
                      <button class="btn btn-primary btn-sm" type="button" (click)="start(w, 'close')"><lucide-icon [img]="icons.Archive" [size]="14" />Close</button>
                    }
                    <button class="btn btn-outline btn-sm" type="button" (click)="start(w, 'reopen')"><lucide-icon [img]="icons.RotateCcw" [size]="14" />Reopen</button>
                  </td>
                </tr>
              } @empty {
                <tr><td colspan="11" class="muted cq-empty">{{ api.workOrders.loading() ? 'Loading…' : queue() === 'pending' ? 'No completed work orders are waiting for closure.' : 'No closed work orders yet.' }}</td></tr>
              }
            </tbody>
          </table>
        </div>
      </section>
    </div>

    @if (action(); as a) {
      <div class="backdrop" (click)="cancel()"></div>
      <aside class="drawer" role="dialog" [attr.aria-label]="a.kind === 'close' ? 'Close work order' : 'Reopen work order'">
        <div class="drawer-head">
          <h2 class="grow">{{ a.kind === 'close' ? 'Close & Archive ' : 'Reopen ' }}{{ a.wo.workOrderId }}</h2>
          <button type="button" class="icon-btn" aria-label="Close" (click)="cancel()"><lucide-icon [img]="icons.X" [size]="18" /></button>
        </div>
        <div class="drawer-body">
          @if (error(); as e) { <div class="alert">{{ e }}</div> }
          <dl class="kv">
            <dt>Title</dt><dd>{{ a.wo.title }}</dd><dt>Asset</dt><dd>{{ a.wo.assetName }} ({{ a.wo.assetId }})</dd>
            <dt>Progress</dt><dd>{{ a.wo.progress }}% · {{ doneTasks(a.wo) }}/{{ a.wo.tasks.length || 0 }} tasks</dd><dt>Total cost</dt><dd>{{ inr(a.wo.totalCost || 0) }}</dd>
          </dl>
          @if (a.kind === 'close') {
            <label class="field"><span class="field-label">Actual completion</span><input class="control" type="datetime-local" [(ngModel)]="actualEnd" /></label>
            <label class="field"><span class="field-label">Closure remarks</span><textarea class="control" [(ngModel)]="remarks" placeholder="Outcome, findings, sign-off notes"></textarea></label>
          } @else {
            <label class="field"><span class="field-label">Reason for reopening <span class="req">*</span></span><textarea class="control" [(ngModel)]="remarks"></textarea></label>
          }
        </div>
        <div class="drawer-foot">
          <button class="btn btn-outline" type="button" (click)="cancel()">Cancel</button>
          <button class="btn btn-primary" type="button" [disabled]="busy()" (click)="confirm()">{{ busy() ? 'Saving…' : a.kind === 'close' ? 'Close & Archive' : 'Reopen' }}</button>
        </div>
      </aside>
    }

    @if (detail(); as w) {
      <app-mnt-work-order-detail [workOrder]="w" (closed)="detail.set(null)" (edit)="detail.set(null)" (duplicate)="detail.set(null)" (notify)="toast.show($event)" />
    }
  `,
  styles: [
    `
      .cq { display: flex; flex-direction: column; gap: 14px; }
      .cq-search { height: 32px; width: 220px; }
      .cq-pad { padding: 0 16px 14px; }
      .cq-empty { text-align: center; padding: 18px; }
      .seg { display: inline-flex; gap: 4px; padding: 3px; border: 1px solid var(--mp-border); border-radius: 8px; }
      .seg button { border: 0; background: none; padding: 6px 12px; border-radius: 6px; font: inherit; font-size: 0.813rem; cursor: pointer; }
      .seg button.on { background: var(--mp-accent-soft); color: var(--mp-accent); font-weight: 700; }
    `
  ]
})
export class ClosureQueue {
  readonly api = inject(MaintenanceApi);
  readonly toast = inject(Toast);
  private readonly auth = inject(AuthService);

  readonly crumbs = [
    { label: 'Maintenance', link: '/maintenance' },
    { label: 'Work Order', link: '/maintenance/work-order' },
    { label: 'Closure / Approval' }
  ];
  readonly icons = { Archive, CircleCheck, ClipboardCheck, Clock, RotateCcw, TriangleAlert, X };
  readonly fmtDate = fmtDate;
  readonly fmtDateTime = fmtDateTime;
  readonly pill = pillClass;
  readonly inr = inr;

  readonly queue = signal<Queue>('pending');
  readonly search = signal('');
  readonly detail = signal<WorkOrder | null>(null);
  readonly action = signal<{ kind: 'close' | 'reopen'; wo: WorkOrder } | null>(null);
  readonly busy = signal(false);
  readonly error = signal<string | null>(null);
  remarks = '';
  actualEnd = '';

  readonly pending = computed(() => this.api.workOrders.items().filter((w) => w.status === 'Completed'));
  readonly closed = computed(() => this.api.workOrders.items().filter((w) => w.status === 'Closed'));
  readonly rows = computed(() => {
    const q = this.search().trim().toLowerCase();
    const list = this.queue() === 'pending' ? this.pending() : this.closed();
    return list.filter((w) => !q || [w.workOrderId, w.title, w.assetId, w.assetName, w.assignedTechnician].some((v) => (v ?? '').toLowerCase().includes(q)));
  });

  readonly kpis = computed<Kpi[]>(() => {
    const pending = this.pending();
    const closed = this.closed();
    const finished = [...pending, ...closed];
    const onTime = finished.filter((w) => !this.late(w)).length;
    return [
      { label: 'Awaiting Closure', value: num(pending.length), icon: Clock, tone: 'amber' },
      { label: 'Closed', value: num(closed.length), icon: Archive, tone: 'green' },
      { label: 'Completed Late', value: num(finished.length - onTime), icon: TriangleAlert, tone: 'red' },
      { label: 'On-Time Completion', value: finished.length ? `${Math.round((onTime / finished.length) * 100)}%` : '—', icon: CircleCheck, tone: 'blue' }
    ];
  });

  constructor() {
    this.api.workOrders.load();
  }

  doneTasks(w: WorkOrder): number {
    return (w.tasks ?? []).filter((t) => t.isDone).length;
  }

  /** Finished after its due date. */
  late(w: WorkOrder): boolean {
    const due = woDue(w);
    const end = day(w.actualEndDate);
    return !!due && !!end && end > due;
  }

  start(wo: WorkOrder, kind: 'close' | 'reopen'): void {
    this.error.set(null);
    this.remarks = '';
    this.actualEnd = kind === 'close' ? toLocal(wo.actualEndDate ? new Date(wo.actualEndDate) : new Date()) : '';
    this.action.set({ kind, wo });
  }

  cancel(): void {
    if (!this.busy()) this.action.set(null);
  }

  confirm(): void {
    const a = this.action();
    if (!a) return;
    const remarks = this.remarks.trim();
    if (a.kind === 'reopen' && !remarks) return this.error.set('Enter the reason for reopening.');
    const who = currentUserName(this.auth);
    const line = a.kind === 'close' ? `Closed by ${who}${remarks ? `: ${remarks}` : ''}` : `Reopened by ${who}: ${remarks}`;
    const end = this.actualEnd ? new Date(this.actualEnd) : null;
    const body: Partial<WorkOrder> = {
      ...a.wo,
      status: a.kind === 'close' ? 'Closed' : 'In Progress',
      actualEndDate: a.kind === 'close' ? (end && !isNaN(end.getTime()) ? end.toISOString() : a.wo.actualEndDate) : a.wo.actualEndDate,
      notes: [a.wo.notes, line].filter((v) => !!v).join('\n')
    };
    this.busy.set(true);
    this.error.set(null);
    this.api.workOrders.save(body).subscribe({
      next: (saved) => {
        this.busy.set(false);
        this.action.set(null);
        this.toast.show(`${saved.workOrderId} ${a.kind === 'close' ? 'closed and archived' : 'reopened'}`);
      },
      error: (e: unknown) => {
        this.busy.set(false);
        this.error.set(apiErrorMessage(e));
      }
    });
  }
}

function toLocal(d: Date): string {
  const p = (n: number) => String(n).padStart(2, '0');
  return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())}T${p(d.getHours())}:${p(d.getMinutes())}`;
}
