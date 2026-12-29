import { Component, computed, inject, signal } from '@angular/core';
import { isMockMode } from 'shared-ui';
import { TypeRecords } from '../../../shared/type-records';
import { WorkOrder } from '../../../shared/maintenance.models';
import { FormsModule } from '@angular/forms';
import {
  Box, CalendarDays, ChevronRight, CircleCheck, CircleAlert, Clock, FileText, Flag, LucideAngularModule, Plus, Save, Settings, Target,
  Trash2, TriangleAlert, User, Workflow, Wrench, X
} from 'lucide-angular';
import { MkCard, MkPageHead, MkTimeline, MkToast, TimelineStep, Toast, inr, nextId, sumBy } from '../../../kit';
import {
  ASSET, APPROVALS, ATTACHMENTS, CATEGORIES, CorrectiveForm, FORM_SEED, HISTORY, ISSUE_SOURCES, LABOR_RATE, MAINTENANCE_TYPES, NOW, PRIORITIES,
  Priority, RESOURCES, RESOURCE_STATUSES, RESOURCE_TYPES, Resource, SLA_HOURS, STAGES, STAGE_SEED, STAGE_TO_STEP, TASKS, TECHNICIANS,
  TIMELINE_LABELS, TIMELINE_TIMES, WorkTask
} from './corrective.data';
import { HistoryEntry, MtApproval, MtAssetPanel, MtAttachments, MtHistory, TYPE_CRUMBS, dayTime, durLabel, fromLocalInput, minsBetween } from './mt-common';

const TABS = ['General', 'Work Details', 'Resources & Spares', 'Cost', 'Attachments', 'Approval', 'History'] as const;
type Tab = (typeof TABS)[number];

@Component({
  selector: 'mnt-corrective',
  standalone: true,
  imports: [FormsModule, TypeRecords, LucideAngularModule, MkPageHead, MkCard, MkTimeline, MkToast, MtAssetPanel, MtAttachments, MtApproval, MtHistory],
  templateUrl: './corrective.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', './mt-common.css', './corrective.css']
})
export class CorrectivePage {
  private readonly toast = inject(Toast);

  /** Api mode: the live records of this type (Maintenance service) above the type settings. */
  protected readonly apiMode = !isMockMode();
  protected readonly recordFilter = (w: WorkOrder) => w.workType === 'Corrective' && w.category !== 'Breakdown' && w.category !== 'Emergency';
  protected readonly recordSeed: Partial<WorkOrder> = { workType: 'Corrective', category: 'Routine' };

  readonly crumbs = [...TYPE_CRUMBS, { label: 'Corrective' }];
  readonly tabs = TABS;
  readonly types = MAINTENANCE_TYPES;
  readonly categories = CATEGORIES;
  readonly priorities = PRIORITIES;
  readonly sources = ISSUE_SOURCES;
  readonly resourceTypes = RESOURCE_TYPES;
  readonly resourceStatuses = RESOURCE_STATUSES;
  readonly technicians = TECHNICIANS;
  readonly stages = STAGES;
  readonly asset = ASSET;
  readonly attachmentSeed = ATTACHMENTS;
  readonly approvalSeed = APPROVALS;
  readonly nowLabel = dayTime(NOW);
  readonly inr = inr;
  readonly laborRate = LABOR_RATE;

  readonly tab = signal<Tab>('General');
  readonly form = signal<CorrectiveForm>({ ...FORM_SEED });
  readonly submitted = signal(false);
  readonly stage = signal(STAGE_SEED);
  readonly tasks = signal<WorkTask[]>(TASKS.map((t) => ({ ...t })));
  readonly resources = signal<Resource[]>(RESOURCES.map((r) => ({ ...r })));
  readonly history = signal<HistoryEntry[]>([...HISTORY]);
  readonly workOrders = signal<string[]>(['WO-0004']);

  // Inline add forms (Work Details / Resources)
  newTask = { task: '', assignee: TECHNICIANS[0], hours: 1 };
  readonly taskError = signal(false);
  newRes: Omit<Resource, 'id'> = { type: 'Spare Part', name: '', qty: 1, unitCost: 0, status: 'Requested' };
  readonly resError = signal(false);

  readonly errors = computed(() => {
    const f = this.form();
    return {
      type: !f.type,
      code: !f.code.trim(),
      name: !f.name.trim(),
      issueSource: !f.issueSource,
      issueDescription: !f.issueDescription.trim()
    };
  });
  readonly valid = computed(() => !Object.values(this.errors()).some(Boolean));

  // ===== SLA =====
  readonly slaHours = computed(() => SLA_HOURS[this.form().priority]);
  readonly remainingMins = computed(() => {
    const reported = fromLocalInput(this.form().reportedAt);
    return reported ? this.slaHours() * 60 - minsBetween(reported, NOW) : 0;
  });
  readonly slaStatus = computed(() => {
    if (this.stage() === STAGES.length - 1) return 'Closed';
    const r = this.remainingMins();
    return r <= 0 ? 'Breached' : r < 60 ? 'At Risk' : 'On Track';
  });
  readonly remainingLabel = computed(() => {
    const r = this.remainingMins();
    return r < 0 ? `-${durLabel(-r)}` : durLabel(r);
  });

  readonly timeline = computed<TimelineStep[]>(() => {
    const cur = STAGE_TO_STEP[this.stage()];
    return TIMELINE_LABELS.map((label, i) => ({
      label,
      state: i < cur ? 'done' : i === cur ? 'current' : 'todo',
      time: i <= cur ? TIMELINE_TIMES[i] || this.nowLabel : ''
    }));
  });

  // ===== Work details / cost =====
  readonly taskStats = computed(() => {
    const t = this.tasks();
    const done = t.filter((x) => x.done).length;
    return { done, total: t.length, pct: t.length ? Math.round((done / t.length) * 100) : 0, hours: sumBy(t, (x) => x.hours) };
  });
  readonly laborCost = computed(() => this.taskStats().hours * LABOR_RATE);
  readonly partsCost = computed(() => sumBy(this.resources().filter((r) => r.type === 'Spare Part'), (r) => r.qty * r.unitCost));
  readonly toolCost = computed(() => sumBy(this.resources().filter((r) => r.type === 'Tool'), (r) => r.qty * r.unitCost));
  readonly totalCost = computed(() => this.laborCost() + this.partsCost() + this.toolCost());

  patch<K extends keyof CorrectiveForm>(key: K, value: CorrectiveForm[K]): void {
    this.form.update((f) => ({ ...f, [key]: value }));
  }

  setPriority(p: Priority): void {
    this.patch('priority', p);
    this.log(`Priority changed to ${p} (SLA ${SLA_HOURS[p]} h)`);
  }

  setStage(i: number): void {
    if (i === this.stage()) return;
    this.stage.set(i);
    this.log(`Stage moved to ${STAGES[i].label}`);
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
    this.log('Corrective maintenance details saved');
    this.toast.show(`${this.form().name} saved.`);
  }

  createWorkOrder(fromIssue = false): void {
    this.submitted.set(true);
    if (!this.valid()) { this.toast.show('Please fill in the required fields.'); return; }
    const no = nextId(this.workOrders(), 'WO-', 4);
    this.workOrders.update((w) => [...w, no]);
    const what = fromIssue ? `from issue (${this.form().issueSource})` : `for ${ASSET.code}`;
    this.log(`Work order ${no} created ${what}`);
    this.toast.show(`Work order ${no} created ${what}.`);
  }

  cancel(): void {
    this.form.set({ ...FORM_SEED });
    this.stage.set(STAGE_SEED);
    this.submitted.set(false);
    this.toast.show('Changes discarded.');
  }

  // ===== Tasks =====
  toggleTask(t: WorkTask): void {
    this.tasks.update((list) => list.map((x) => (x.id === t.id ? { ...x, done: !x.done } : x)));
  }

  addTask(): void {
    if (!this.newTask.task.trim() || !(this.newTask.hours > 0)) { this.taskError.set(true); return; }
    this.taskError.set(false);
    const id = nextId(this.tasks().map((t) => t.id), 'T', 3);
    this.tasks.update((list) => [...list, { id, task: this.newTask.task.trim(), assignee: this.newTask.assignee, hours: Number(this.newTask.hours), done: false }]);
    this.log(`Task added: ${this.newTask.task.trim()}`);
    this.newTask = { task: '', assignee: TECHNICIANS[0], hours: 1 };
  }

  removeTask(t: WorkTask): void {
    this.tasks.update((list) => list.filter((x) => x.id !== t.id));
  }

  // ===== Resources =====
  addResource(): void {
    if (!this.newRes.name.trim() || !(this.newRes.qty > 0)) { this.resError.set(true); return; }
    this.resError.set(false);
    const id = nextId(this.resources().map((r) => r.id), 'R', 3);
    this.resources.update((list) => [...list, { ...this.newRes, id, name: this.newRes.name.trim(), qty: Number(this.newRes.qty), unitCost: Number(this.newRes.unitCost) || 0 }]);
    this.log(`${this.newRes.type} added: ${this.newRes.name.trim()}`);
    this.newRes = { type: 'Spare Part', name: '', qty: 1, unitCost: 0, status: 'Requested' };
  }

  setResStatus(r: Resource, status: Resource['status']): void {
    this.resources.update((list) => list.map((x) => (x.id === r.id ? { ...x, status } : x)));
  }

  removeResource(r: Resource): void {
    this.resources.update((list) => list.filter((x) => x.id !== r.id));
    this.log(`Removed ${r.name}`);
  }

  resTone(status: Resource['status']): string {
    return { Assigned: 'green', Available: 'green', Requested: 'blue', Picking: 'amber' }[status];
  }

  protected readonly Wrench = Wrench;
  protected readonly Save = Save;
  protected readonly Plus = Plus;
  protected readonly Settings = Settings;
  protected readonly X = X;
  protected readonly FileText = FileText;
  protected readonly Box = Box;
  protected readonly Flag = Flag;
  protected readonly TriangleAlert = TriangleAlert;
  protected readonly User = User;
  protected readonly CalendarDays = CalendarDays;
  protected readonly Workflow = Workflow;
  protected readonly ChevronRight = ChevronRight;
  protected readonly Target = Target;
  protected readonly CircleCheck = CircleCheck;
  protected readonly CircleAlert = CircleAlert;
  protected readonly Clock = Clock;
  protected readonly Trash2 = Trash2;
}
