import { Component, computed, inject, signal } from '@angular/core';
import { isMockMode } from 'shared-ui';
import { TypeRecords } from '../../../shared/type-records';
import { WorkOrder } from '../../../shared/maintenance.models';
import { FormsModule } from '@angular/forms';
import {
  Bell, Box, CalendarDays, ChartColumn, ChartLine, CircleAlert, CircleCheck, Clock, FileText, LucideAngularModule, Package, Plus, RefreshCw,
  Save, Target, Trash2, TriangleAlert, UserRound, Wrench, X, Zap
} from 'lucide-angular';
import { MkCard, MkPageHead, MkTimeline, MkToast, TimelineStep, Toast, inr, nextId } from '../../../kit';
import {
  HistoryEntry, MtApproval, MtAssetPanel, MtAttachments, MtHistory, TYPE_CRUMBS, durLabel, fromLocalInput, fullDateTime, hhmm, minsBetween, dayTime
} from '../corrective/mt-common';
import {
  ACTIONS, AFFECTED_AREAS, APPROVALS, ASSET, ATTACHMENTS, ActionItem, BdResource, BdStatus, BreakdownForm, CATEGORIES, DOWNTIME_COST_PER_HOUR,
  ESCALATION, FAULT_TYPES, FORM_SEED, HISTORY, IMPACTS, MAINTENANCE_TYPES, NOW, OUTAGE_SINCE, PRIORITIES, Priority, READINGS, RESOURCES,
  RESOURCE_STATUSES, RESOURCE_TYPES, SLA_HOURS, STATUSES, TIMELINE_LABELS, TIMELINE_TIMES
} from './breakdown.data';

const TABS = ['General', 'Fault & Diagnostics', 'Resources & Spares', 'Downtime & Impact', 'Resolution', 'Attachments', 'Approval', 'History'] as const;
type Tab = (typeof TABS)[number];

@Component({
  selector: 'mnt-breakdown',
  standalone: true,
  imports: [FormsModule, TypeRecords, LucideAngularModule, MkPageHead, MkCard, MkTimeline, MkToast, MtAssetPanel, MtAttachments, MtApproval, MtHistory],
  templateUrl: './breakdown.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../corrective/mt-common.css', './breakdown.css']
})
export class BreakdownPage {
  private readonly toast = inject(Toast);

  /** Api mode: the live records of this type (Maintenance service) above the type settings. */
  protected readonly apiMode = !isMockMode();
  protected readonly recordFilter = (w: WorkOrder) => w.category === 'Breakdown';
  protected readonly recordSeed: Partial<WorkOrder> = { workType: 'Corrective', category: 'Breakdown', priority: 'High' };

  readonly crumbs = [...TYPE_CRUMBS, { label: 'Breakdown' }];
  readonly tabs = TABS;
  readonly types = MAINTENANCE_TYPES;
  readonly categories = CATEGORIES;
  readonly priorities = PRIORITIES;
  readonly statuses = STATUSES;
  readonly faultTypes = FAULT_TYPES;
  readonly impacts = IMPACTS;
  readonly resourceTypes = RESOURCE_TYPES;
  readonly resourceStatuses = RESOURCE_STATUSES;
  readonly readings = READINGS;
  readonly areas = AFFECTED_AREAS;
  readonly escalationLevels = ESCALATION;
  readonly asset = ASSET;
  readonly attachmentSeed = ATTACHMENTS;
  readonly approvalSeed = APPROVALS;
  readonly outageLabel = fullDateTime(OUTAGE_SINCE);
  readonly nowLabel = dayTime(NOW);
  readonly costPerHour = DOWNTIME_COST_PER_HOUR;
  readonly inr = inr;
  readonly durLabel = durLabel;

  readonly tab = signal<Tab>('General');
  readonly form = signal<BreakdownForm>({ ...FORM_SEED });
  readonly submitted = signal(false);
  readonly resolveTried = signal(false);
  readonly actions = signal<ActionItem[]>(ACTIONS.map((a) => ({ ...a })));
  readonly resources = signal<BdResource[]>(RESOURCES.map((r) => ({ ...r })));
  readonly history = signal<HistoryEntry[]>([...HISTORY]);
  readonly workOrders = signal<string[]>([FORM_SEED.woNo]);
  /** 0 = not escalated, 1..3 = L1..L3 */
  readonly escalation = signal(0);

  newAction = '';
  readonly actionError = signal(false);
  readonly addingRes = signal(false);
  newRes: Omit<BdResource, 'id'> = { type: 'Spare Part', name: '', qty: 1, status: 'Requested' };
  readonly resError = signal(false);

  readonly errors = computed(() => {
    const f = this.form();
    return { type: !f.type, priority: !f.priority, title: !f.title.trim(), description: !f.description.trim() };
  });
  readonly valid = computed(() => !Object.values(this.errors()).some(Boolean));
  readonly resolveErrors = computed(() => ({ rootCause: !this.form().rootCause.trim(), resolution: !this.form().resolution.trim() }));

  readonly isDown = computed(() => !['Resolved', 'Closed'].includes(this.form().status));
  readonly downtimeMins = computed(() => minsBetween(OUTAGE_SINCE, NOW));
  readonly slaHours = computed(() => SLA_HOURS[this.form().priority]);
  readonly remainingMins = computed(() => this.slaHours() * 60 - this.downtimeMins());
  readonly slaState = computed(() => {
    if (!this.isDown()) return 'good';
    const r = this.remainingMins();
    return r <= 0 ? 'bad' : r < 60 ? 'warn' : 'good';
  });
  readonly remainingLabel = computed(() => (this.remainingMins() < 0 ? `Breached ${durLabel(-this.remainingMins())}` : durLabel(this.remainingMins())));
  readonly restorationLabel = computed(() => {
    const d = fromLocalInput(this.form().restoration);
    return d ? fullDateTime(d) : '–';
  });
  readonly downtimeCost = computed(() => (this.downtimeMins() / 60) * DOWNTIME_COST_PER_HOUR);
  readonly projectedMins = computed(() => {
    const d = fromLocalInput(this.form().restoration);
    return d ? minsBetween(OUTAGE_SINCE, d) : 0;
  });

  readonly timeline = computed<TimelineStep[]>(() => {
    const s = this.form().status;
    // "Closed" completes every step
    const cur = s === 'Closed' ? TIMELINE_LABELS.length : STATUSES.indexOf(s);
    return TIMELINE_LABELS.map((label, i) => ({
      label,
      state: i < cur ? 'done' : i === cur ? 'current' : 'todo',
      time: i <= cur ? TIMELINE_TIMES[i] || hhmm(NOW) : ''
    }));
  });

  readonly actionStats = computed(() => ({ done: this.actions().filter((a) => a.done).length, total: this.actions().length }));

  patch<K extends keyof BreakdownForm>(key: K, value: BreakdownForm[K]): void {
    this.form.update((f) => ({ ...f, [key]: value }));
  }

  setStatus(s: BdStatus): void {
    this.patch('status', s);
    this.log(`Status changed to ${s}`);
  }

  setPriority(p: Priority): void {
    this.patch('priority', p);
    this.log(`Priority changed to ${p} (SLA ${SLA_HOURS[p]} h)`);
  }

  private log(text: string): void {
    this.history.update((h) => [{ at: this.nowLabel, by: 'Demo Admin', text }, ...h]);
  }

  logEvent(text: string): void {
    this.log(text);
  }

  save(): void {
    this.submitted.set(true);
    if (!this.valid()) { this.toast.show('Please fill in the required fields.'); return; }
    this.log('Breakdown work order saved');
    this.toast.show(`${this.form().woNo} saved.`);
  }

  createWorkOrder(): void {
    this.submitted.set(true);
    if (!this.valid()) { this.toast.show('Please fill in the required fields.'); return; }
    const no = nextId(this.workOrders(), 'WO-', 4);
    this.workOrders.update((w) => [...w, no]);
    this.log(`Breakdown work order ${no} created for ${ASSET.code}`);
    this.toast.show(`Work order ${no} created.`);
  }

  escalate(): void {
    if (this.escalation() >= ESCALATION.length) { this.toast.show('Already escalated to the highest level (L3).'); return; }
    this.escalation.update((l) => l + 1);
    const level = ESCALATION[this.escalation() - 1];
    this.log(`Escalated to ${level}`);
    this.toast.show(`Escalated to ${level}.`);
  }

  cancel(): void {
    this.form.set({ ...FORM_SEED });
    this.actions.set(ACTIONS.map((a) => ({ ...a })));
    this.resources.set(RESOURCES.map((r) => ({ ...r })));
    this.escalation.set(0);
    this.submitted.set(false);
    this.resolveTried.set(false);
    this.toast.show('Changes discarded.');
  }

  // ===== Immediate actions =====
  toggleAction(a: ActionItem): void {
    this.actions.update((list) => list.map((x) => (x.id === a.id ? { ...x, done: !x.done } : x)));
    if (!a.done) this.log(`Action completed: ${a.text}`);
  }

  addAction(): void {
    const text = this.newAction.trim();
    if (!text) { this.actionError.set(true); return; }
    this.actionError.set(false);
    this.actions.update((list) => [...list, { id: nextId(list.map((a) => a.id), 'A', 3), text, done: false }]);
    this.log(`Action added: ${text}`);
    this.newAction = '';
  }

  // ===== Resources =====
  addResource(): void {
    if (!this.newRes.name.trim() || !(this.newRes.qty > 0)) { this.resError.set(true); return; }
    this.resError.set(false);
    const id = nextId(this.resources().map((r) => r.id), 'R', 3);
    this.resources.update((list) => [...list, { ...this.newRes, id, name: this.newRes.name.trim(), qty: Number(this.newRes.qty) }]);
    this.log(`${this.newRes.type} added: ${this.newRes.name.trim()}`);
    this.newRes = { type: 'Spare Part', name: '', qty: 1, status: 'Requested' };
    this.addingRes.set(false);
  }

  setResStatus(r: BdResource, status: BdResource['status']): void {
    this.resources.update((list) => list.map((x) => (x.id === r.id ? { ...x, status } : x)));
  }

  removeResource(r: BdResource): void {
    this.resources.update((list) => list.filter((x) => x.id !== r.id));
    this.log(`Removed ${r.name}`);
  }

  resTone(status: BdResource['status']): string {
    return { Assigned: 'green', Available: 'green', Requested: 'blue', Picking: 'amber' }[status];
  }

  // ===== Resolution =====
  markResolved(): void {
    this.resolveTried.set(true);
    const e = this.resolveErrors();
    if (e.rootCause || e.resolution) { this.toast.show('Enter the root cause and resolution first.'); return; }
    this.patch('status', 'Resolved');
    this.log('Breakdown resolved, asset restored to service');
    this.toast.show('Breakdown marked as resolved.');
  }

  protected readonly TriangleAlert = TriangleAlert;
  protected readonly CircleAlert = CircleAlert;
  protected readonly CircleCheck = CircleCheck;
  protected readonly Save = Save;
  protected readonly Plus = Plus;
  protected readonly Bell = Bell;
  protected readonly X = X;
  protected readonly FileText = FileText;
  protected readonly Box = Box;
  protected readonly RefreshCw = RefreshCw;
  protected readonly Clock = Clock;
  protected readonly CalendarDays = CalendarDays;
  protected readonly ChartLine = ChartLine;
  protected readonly ChartColumn = ChartColumn;
  protected readonly Wrench = Wrench;
  protected readonly Zap = Zap;
  protected readonly Package = Package;
  protected readonly Target = Target;
  protected readonly UserRound = UserRound;
  protected readonly Trash2 = Trash2;
}
