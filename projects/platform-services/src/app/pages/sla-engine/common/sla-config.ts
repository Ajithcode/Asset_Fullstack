import { Component, Input, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  CalendarDays, CalendarX, Clock, LucideAngularModule, Network, Plus, Save, Search, Target, Trash2, Undo2, Workflow
} from 'lucide-angular';
import { MkCard, Toast, dateLabel } from '../../../kit';
import {
  DUR_UNITS, DurUnit, ESCALATION_CHANNELS, ESCALATION_ROLES, RECORD_TYPES, RecordType, SlaPriority, WorkDay,
  fmtDur, priorityTone, slaStatusTone, splitDur, toMinutes
} from './sla-common.data';
import { SlaView } from './sla-common';
import { SlaStore } from './sla-store';

interface TargetDraft {
  priority: SlaPriority;
  respVal: number;
  respUnit: DurUnit;
  resVal: number;
  resUnit: DurUnit;
  atRisk: number;
  pauseOnHold: boolean;
}

/** Content of the in-page tabs (SLA Rules & Targets, Applicability, Escalation Matrix, SLA Calendar). */
@Component({
  selector: 'sla-config',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkCard],
  templateUrl: './sla-config.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', './sla-common.css', './sla-config.css']
})
export class SlaConfig {
  @Input({ required: true }) view!: SlaView;

  private readonly store = inject(SlaStore);
  private readonly toast = inject(Toast);

  protected readonly icons = { CalendarDays, CalendarX, Clock, Network, Plus, Save, Search, Target, Trash2, Undo2, Workflow };
  protected readonly units = DUR_UNITS;
  protected readonly recordTypes = RECORD_TYPES;
  protected readonly roles = ESCALATION_ROLES;
  protected readonly channels = ESCALATION_CHANNELS;
  protected readonly fmtDur = fmtDur;
  protected readonly priorityTone = priorityTone;
  protected readonly slaStatusTone = slaStatusTone;

  // ===== Rules & Targets =====
  protected readonly targetDraft = signal<TargetDraft[]>(this.targetsToDraft());
  protected readonly targetErrors = signal<string[]>([]);
  protected readonly policySearch = signal('');
  protected readonly policyRows = computed(() => {
    const q = this.policySearch().trim().toLowerCase();
    return this.store.policies().filter((p) => !q || `${p.name} ${p.service} ${p.priority}`.toLowerCase().includes(q));
  });

  private targetsToDraft(): TargetDraft[] {
    return this.store.targets().map((t) => {
      const r = splitDur(t.response);
      const s = splitDur(t.resolution);
      return { priority: t.priority, respVal: r.value, respUnit: r.unit, resVal: s.value, resUnit: s.unit, atRisk: t.atRisk, pauseOnHold: t.pauseOnHold };
    });
  }

  patchTarget(i: number, patch: Partial<TargetDraft>): void {
    this.targetDraft.update((rows) => rows.map((r, j) => (j === i ? { ...r, ...patch } : r)));
  }

  saveTargets(): void {
    const errors: string[] = [];
    const rows = this.targetDraft();
    rows.forEach((r) => {
      const resp = toMinutes(r.respVal, r.respUnit);
      const res = toMinutes(r.resVal, r.resUnit);
      if (!(resp > 0) || !(res > 0)) errors.push(`${r.priority}: targets must be greater than zero.`);
      else if (res < resp) errors.push(`${r.priority}: resolution target must not be shorter than the response target.`);
      if (!(r.atRisk >= 10 && r.atRisk <= 100)) errors.push(`${r.priority}: at-risk threshold must be between 10% and 100%.`);
    });
    this.targetErrors.set(errors);
    if (errors.length) return;
    this.store.targets.set(rows.map((r) => ({
      priority: r.priority, response: toMinutes(r.respVal, r.respUnit), resolution: toMinutes(r.resVal, r.resUnit), atRisk: r.atRisk, pauseOnHold: r.pauseOnHold
    })));
    this.toast.show('Priority targets saved');
  }

  resetTargets(): void {
    this.targetDraft.set(this.targetsToDraft());
    this.targetErrors.set([]);
  }

  // ===== Applicability =====
  protected readonly applyDraft = signal<Record<string, RecordType[]>>(this.applyFromStore());
  protected readonly applySubmitted = signal(false);
  protected readonly applyMissing = computed(() => Object.entries(this.applyDraft()).filter(([, v]) => !v.length).map(([k]) => k));
  protected readonly coverage = computed(() => {
    const draft = this.applyDraft();
    const active = this.store.activePolicies();
    return this.recordTypes.map((t) => {
      const count = active.filter((p) => (draft[p.id] ?? []).includes(t)).length;
      return { type: t, count, pct: active.length ? (count / active.length) * 100 : 0 };
    });
  });
  protected readonly policies = this.store.policies;

  private applyFromStore(): Record<string, RecordType[]> {
    return Object.fromEntries(this.store.policies().map((p) => [p.id, [...p.applicableTo]]));
  }

  applies(id: string, type: RecordType): boolean {
    return (this.applyDraft()[id] ?? []).includes(type);
  }

  applyCount(id: string): number {
    return (this.applyDraft()[id] ?? []).length;
  }

  toggleApply(id: string, type: RecordType): void {
    this.applyDraft.update((d) => {
      const cur = d[id] ?? [];
      return { ...d, [id]: cur.includes(type) ? cur.filter((t) => t !== type) : [...cur, type] };
    });
  }

  saveApplicability(): void {
    this.applySubmitted.set(true);
    if (this.applyMissing().length) return;
    const draft = this.applyDraft();
    this.store.policies.update((list) => list.map((p) => ({ ...p, applicableTo: [...(draft[p.id] ?? p.applicableTo)] })));
    this.applySubmitted.set(false);
    this.toast.show('Applicability saved');
  }

  resetApplicability(): void {
    this.applyDraft.set(this.applyFromStore());
    this.applySubmitted.set(false);
  }

  // ===== Escalation matrix =====
  protected readonly levels = this.store.escalation;
  protected readonly newLevel = signal({ trigger: 0, notify: '', channel: 'Email', action: '' });
  protected readonly levelSubmitted = signal(false);
  protected readonly levelErrors = computed(() => {
    const l = this.newLevel();
    const last = this.levels().at(-1)?.trigger ?? 0;
    return {
      trigger: !(l.trigger > last) ? `Must be above the previous level (${last}%)` : '',
      notify: !l.notify ? 'Select who to notify' : '',
      action: !l.action.trim() ? 'Describe the action' : ''
    };
  });

  patchLevel(patch: Partial<{ trigger: number; notify: string; channel: string; action: string }>): void {
    this.newLevel.update((l) => ({ ...l, ...patch }));
  }

  addLevel(): void {
    this.levelSubmitted.set(true);
    const e = this.levelErrors();
    if (e.trigger || e.notify || e.action) return;
    const l = this.newLevel();
    this.store.escalation.update((list) => [...list, { level: list.length + 1, trigger: l.trigger, notify: l.notify, channel: l.channel, action: l.action.trim() }]);
    this.newLevel.set({ trigger: 0, notify: '', channel: 'Email', action: '' });
    this.levelSubmitted.set(false);
    this.toast.show(`Escalation level ${this.levels().length} added`);
  }

  removeLevel(level: number): void {
    this.store.escalation.update((list) => list.filter((l) => l.level !== level).map((l, i) => ({ ...l, level: i + 1 })));
    this.toast.show(`Escalation level ${level} removed`);
  }

  // ===== SLA calendar =====
  protected readonly hoursDraft = signal<WorkDay[]>(this.store.hours().map((h) => ({ ...h })));
  protected readonly pauseDraft = signal(this.store.pauseOutsideHours());
  protected readonly hoursError = signal('');
  protected readonly holidays = this.store.holidays;
  protected readonly newHoliday = signal({ date: '', name: '' });
  protected readonly holidaySubmitted = signal(false);
  protected readonly weeklyHours = computed(() =>
    this.hoursDraft().filter((d) => d.working).reduce((t, d) => t + Math.max(0, this.mins(d.end) - this.mins(d.start)) / 60, 0)
  );

  private mins(hhmm: string): number {
    const [h, m] = hhmm.split(':').map(Number);
    return (h ?? 0) * 60 + (m ?? 0);
  }

  patchDay(i: number, patch: Partial<WorkDay>): void {
    this.hoursDraft.update((rows) => rows.map((r, j) => (j === i ? { ...r, ...patch } : r)));
  }

  saveCalendar(): void {
    const bad = this.hoursDraft().find((d) => d.working && (!d.start || !d.end || this.mins(d.end) <= this.mins(d.start)));
    this.hoursError.set(bad ? `${bad.day}: end time must be after start time.` : '');
    if (bad) return;
    this.store.hours.set(this.hoursDraft().map((h) => ({ ...h })));
    this.store.pauseOutsideHours.set(this.pauseDraft());
    this.toast.show('SLA calendar saved');
  }

  resetCalendar(): void {
    this.hoursDraft.set(this.store.hours().map((h) => ({ ...h })));
    this.pauseDraft.set(this.store.pauseOutsideHours());
    this.hoursError.set('');
  }

  patchHoliday(patch: Partial<{ date: string; name: string }>): void {
    this.newHoliday.update((h) => ({ ...h, ...patch }));
  }

  addHoliday(): void {
    this.holidaySubmitted.set(true);
    const h = this.newHoliday();
    if (!h.date || !h.name.trim()) return;
    this.store.holidays.update((list) => [...list, { date: h.date, name: h.name.trim() }].sort((a, b) => a.date.localeCompare(b.date)));
    this.newHoliday.set({ date: '', name: '' });
    this.holidaySubmitted.set(false);
    this.toast.show('Holiday added');
  }

  removeHoliday(date: string): void {
    this.store.holidays.update((list) => list.filter((h) => h.date !== date));
    this.toast.show('Holiday removed');
  }

  holidayLabel(iso: string): string {
    return dateLabel(new Date(`${iso}T00:00:00`));
  }
}
