import { Component, computed, inject, signal } from '@angular/core';
import { isMockMode } from 'shared-ui';
import { TypeRecords } from '../../../shared/type-records';
import { WorkOrder } from '../../../shared/maintenance.models';
import { NgTemplateOutlet } from '@angular/common';
import { FormsModule } from '@angular/forms';
import {
  Bell, Box, CalendarDays, ChartLine, CircleAlert, CircleCheck, Clock, FileText, ListChecks, LucideAngularModule, MessageSquare, Network,
  Package, Plus, Save, Send, Siren, Target, Thermometer, Trash2, TriangleAlert, User, Users, Wrench, X, Zap
} from 'lucide-angular';
import { MkCard, MkPageHead, MkTimeline, MkToast, TimelineStep, Toast, nextId } from '../../../kit';
import { HistoryEntry, MtAssetPanel, MtHistory, TYPE_CRUMBS, dayTime, durLabel, hhmm, minsBetween } from '../corrective/mt-common';
import {
  ASSET, CATEGORIES, CHANNELS, DETECTED_AT, ESCALATION, EmResource, EmStatus, EmergencyForm, EscalationRow, FORM_SEED, HISTORY, MAINTENANCE_TYPES,
  MESSAGES, Message, NOW, ON_SITE_AT, PLAN, PRIORITIES, PlanItem, RESOURCES, RESOURCE_TYPES, RESPONSE_TARGETS, STATUSES, TEAMS, TECHNICIANS, TECH_SEED,
  TIMELINE_LABELS, TIMELINE_TIMES, TRIGGER
} from './emergency.data';

const TABS = ['General', 'Response & Escalation', 'Resources & Spares', 'Communication', 'Closure', 'History'] as const;
type Tab = (typeof TABS)[number];

/** Index of the "Active – In Response" status; Activate Response advances up to it */
const ACTIVE_IDX = 3;

@Component({
  selector: 'mnt-emergency',
  standalone: true,
  imports: [FormsModule, TypeRecords, NgTemplateOutlet, LucideAngularModule, MkPageHead, MkCard, MkTimeline, MkToast, MtAssetPanel, MtHistory],
  templateUrl: './emergency.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../corrective/mt-common.css', './emergency.css']
})
export class EmergencyPage {
  private readonly toast = inject(Toast);

  /** Api mode: the live records of this type (Maintenance service) above the type settings. */
  protected readonly apiMode = !isMockMode();
  protected readonly recordFilter = (w: WorkOrder) => w.category === 'Emergency';
  protected readonly recordSeed: Partial<WorkOrder> = { workType: 'Corrective', category: 'Emergency', priority: 'High' };

  readonly crumbs = [...TYPE_CRUMBS, { label: 'Emergency' }];
  readonly tabs = TABS;
  readonly types = MAINTENANCE_TYPES;
  readonly categories = CATEGORIES;
  readonly priorities = PRIORITIES;
  readonly statuses = STATUSES;
  readonly teams = TEAMS;
  readonly targets = RESPONSE_TARGETS;
  readonly channels = CHANNELS;
  readonly resourceTypes = RESOURCE_TYPES;
  readonly trigger = TRIGGER;
  readonly asset = ASSET;
  readonly nowLabel = dayTime(NOW);
  readonly durLabel = durLabel;

  readonly tab = signal<Tab>('General');
  readonly form = signal<EmergencyForm>({ ...FORM_SEED });
  readonly technicians = signal<string[]>([...TECH_SEED]);
  readonly dispatched = signal(true);
  readonly plan = signal<PlanItem[]>(PLAN.map((p) => ({ ...p })));
  readonly escalation = signal<EscalationRow[]>(ESCALATION.map((e) => ({ ...e })));
  readonly resources = signal<EmResource[]>(RESOURCES.map((r) => ({ ...r })));
  readonly messages = signal<Message[]>([...MESSAGES]);
  readonly history = signal<HistoryEntry[]>([...HISTORY]);
  readonly workOrders = signal<string[]>([FORM_SEED.woNo]);
  readonly submitted = signal(false);
  readonly closeTried = signal(false);

  newRes: Omit<EmResource, 'id'> = { type: 'Spare Part', name: '', qty: 1, status: 'Requested' };
  readonly resError = signal(false);
  msg: Omit<Message, 'at' | 'from'> = { to: TEAMS[0], channel: 'App', text: '' };
  readonly msgError = signal(false);

  readonly errors = computed(() => {
    const f = this.form();
    return { title: !f.title.trim(), description: !f.description.trim(), priority: !f.priority, team: !f.team, technicians: !this.technicians().length };
  });
  readonly valid = computed(() => !Object.values(this.errors()).some(Boolean));
  readonly closeErrors = computed(() => ({
    summary: !this.form().summary.trim(),
    recommendation: !this.form().recommendation.trim(),
    plan: this.plan().some((p) => !p.done)
  }));

  readonly statusIdx = computed(() => STATUSES.indexOf(this.form().status));
  readonly availableTechs = computed(() => TECHNICIANS.filter((t) => !this.technicians().includes(t)));
  readonly planStats = computed(() => {
    const done = this.plan().filter((p) => p.done).length;
    return { done, total: this.plan().length, pct: this.plan().length ? Math.round((done / this.plan().length) * 100) : 0 };
  });

  // ===== SLA & outcome =====
  /** Minutes from detection to arrival on site; null until the team is on site */
  readonly actualResponse = computed(() => (this.statusIdx() >= 2 ? minsBetween(DETECTED_AT, ON_SITE_AT) : null));
  readonly resolutionMins = computed(() => minsBetween(DETECTED_AT, NOW));
  readonly slaStatus = computed(() => {
    const a = this.actualResponse();
    if (a === null) return minsBetween(DETECTED_AT, NOW) > this.form().responseTarget ? 'Breached' : 'Pending';
    return a <= this.form().responseTarget ? 'Met' : 'Breached';
  });

  readonly timeline = computed<TimelineStep[]>(() => {
    const cur = this.form().status === 'Closed' ? TIMELINE_LABELS.length : this.statusIdx();
    return TIMELINE_LABELS.map((label, i) => ({
      label,
      state: i < cur ? 'done' : i === cur ? 'current' : 'todo',
      time: i <= cur ? TIMELINE_TIMES[i] || hhmm(NOW) : ''
    }));
  });

  patch<K extends keyof EmergencyForm>(key: K, value: EmergencyForm[K]): void {
    this.form.update((f) => ({ ...f, [key]: value }));
  }

  setStatus(s: EmStatus): void {
    this.patch('status', s);
    this.log(`Status changed to ${s}`);
  }

  setTeam(team: string): void {
    this.patch('team', team);
    // A new team has not been dispatched yet
    this.dispatched.set(false);
    this.log(`Assigned team changed to ${team}`);
  }

  setTarget(mins: number): void {
    this.patch('responseTarget', Number(mins));
    this.log(`Response target set to ≤ ${mins} min`);
  }

  private log(text: string): void {
    this.history.update((h) => [{ at: this.nowLabel, by: 'Demo Admin', text }, ...h]);
  }

  // ===== Header actions =====
  save(): void {
    this.submitted.set(true);
    if (!this.valid()) { this.toast.show('Please fill in the required fields.'); return; }
    this.log('Emergency work order saved');
    this.toast.show(`${this.form().woNo} saved.`);
  }

  createWorkOrder(): void {
    this.submitted.set(true);
    if (!this.valid()) { this.toast.show('Please fill in the required fields.'); return; }
    const no = nextId(this.workOrders(), 'WO-EM-', 4);
    this.workOrders.update((w) => [...w, no]);
    this.log(`Emergency work order ${no} created for ${ASSET.code}`);
    this.toast.show(`Emergency work order ${no} created.`);
  }

  activateResponse(): void {
    this.submitted.set(true);
    if (this.errors().team || this.errors().technicians) { this.toast.show('Select a team and at least one technician first.'); return; }
    if (this.dispatched() && this.statusIdx() >= ACTIVE_IDX) { this.toast.show('Emergency response is already active.'); return; }
    this.dispatched.set(true);
    if (this.statusIdx() < ACTIVE_IDX) this.patch('status', STATUSES[this.statusIdx() + 1]);
    this.log(`Response activated: ${this.form().team} dispatched (${this.technicians().join(', ')})`);
    this.toast.show(`${this.form().team} dispatched – status ${this.form().status}.`);
  }

  cancel(): void {
    this.form.set({ ...FORM_SEED });
    this.technicians.set([...TECH_SEED]);
    this.dispatched.set(true);
    this.plan.set(PLAN.map((p) => ({ ...p })));
    this.submitted.set(false);
    this.closeTried.set(false);
    this.toast.show('Changes discarded.');
  }

  // ===== Technicians =====
  removeTech(t: string): void {
    this.technicians.update((list) => list.filter((x) => x !== t));
    this.log(`${t} removed from the response`);
  }

  addTech(t: string): void {
    if (!t) return;
    this.technicians.update((list) => [...list, t]);
    this.log(`${t} added to the response`);
  }

  // ===== Plan / escalation =====
  togglePlan(p: PlanItem): void {
    this.plan.update((list) => list.map((x) => (x.id === p.id ? { ...x, done: !x.done } : x)));
    if (!p.done) this.log(`Action completed: ${p.text}`);
  }

  notify(row: EscalationRow): void {
    this.escalation.update((list) => list.map((e) => (e.level === row.level ? { ...e, notified: hhmm(NOW) } : e)));
    this.messages.update((m) => [{ at: hhmm(NOW), from: 'System', to: `${row.name} (${row.level})`, channel: 'SMS', text: `Escalation ${row.level}: ${this.form().woNo} – ${this.form().title}` }, ...m]);
    this.log(`Escalated to ${row.level} – ${row.role} (${row.name})`);
    this.toast.show(`${row.level} ${row.role} notified.`);
  }

  // ===== Resources =====
  addResource(): void {
    if (!this.newRes.name.trim() || !(this.newRes.qty > 0)) { this.resError.set(true); return; }
    this.resError.set(false);
    const id = nextId(this.resources().map((r) => r.id), 'R', 3);
    this.resources.update((list) => [...list, { ...this.newRes, id, name: this.newRes.name.trim(), qty: Number(this.newRes.qty) }]);
    this.log(`${this.newRes.type} added: ${this.newRes.name.trim()}`);
    this.newRes = { type: 'Spare Part', name: '', qty: 1, status: 'Requested' };
  }

  removeResource(r: EmResource): void {
    this.resources.update((list) => list.filter((x) => x.id !== r.id));
  }

  resTone(status: EmResource['status']): string {
    return { Assigned: 'green', Available: 'green', Requested: 'blue', Picking: 'amber' }[status];
  }

  // ===== Communication =====
  send(): void {
    if (!this.msg.text.trim()) { this.msgError.set(true); return; }
    this.msgError.set(false);
    this.messages.update((m) => [{ ...this.msg, text: this.msg.text.trim(), at: hhmm(NOW), from: 'Demo Admin' }, ...m]);
    this.toast.show(`Message sent to ${this.msg.to} via ${this.msg.channel}.`);
    this.msg = { ...this.msg, text: '' };
  }

  // ===== Closure =====
  closeEmergency(): void {
    this.closeTried.set(true);
    const e = this.closeErrors();
    if (e.summary || e.recommendation || e.plan) { this.toast.show('Complete the action plan and closure details first.'); return; }
    this.patch('status', 'Closed');
    this.log('Emergency closed with incident report');
    this.toast.show(`${this.form().woNo} closed.`);
  }

  protected readonly Siren = Siren;
  protected readonly Save = Save;
  protected readonly Zap = Zap;
  protected readonly Users = Users;
  protected readonly X = X;
  protected readonly FileText = FileText;
  protected readonly Box = Box;
  protected readonly TriangleAlert = TriangleAlert;
  protected readonly CircleAlert = CircleAlert;
  protected readonly CircleCheck = CircleCheck;
  protected readonly Thermometer = Thermometer;
  protected readonly ChartLine = ChartLine;
  protected readonly Clock = Clock;
  protected readonly Bell = Bell;
  protected readonly User = User;
  protected readonly ListChecks = ListChecks;
  protected readonly Network = Network;
  protected readonly Target = Target;
  protected readonly CalendarDays = CalendarDays;
  protected readonly Package = Package;
  protected readonly Wrench = Wrench;
  protected readonly Plus = Plus;
  protected readonly Trash2 = Trash2;
  protected readonly MessageSquare = MessageSquare;
  protected readonly Send = Send;
}
