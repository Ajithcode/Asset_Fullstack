import { Component, Input, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  CalendarDays, CalendarX, Clock, LucideAngularModule, Network, Plus, Save, Search, Target, Trash2, Undo2, Workflow
} from 'lucide-angular';
import { MkCard, Toast, dateLabel } from '../../../kit';
import {
  DUR_UNITS, DurUnit, RecordType, SlaPolicy, SlaPriority, WorkDay, fmtDur, priorityTone, slaStatusTone, splitDur, toMinutes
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

  protected readonly store = inject(SlaStore);
  private readonly toast = inject(Toast);

  protected readonly icons = { CalendarDays, CalendarX, Clock, Network, Plus, Save, Search, Target, Trash2, Undo2, Workflow };
  protected readonly units = DUR_UNITS;
  protected readonly recordTypes = this.store.recordTypes;
  protected readonly roles = this.store.roles;
  protected readonly channels = this.store.channels;
  protected readonly fmtDur = fmtDur;
  protected readonly priorityTone = priorityTone;
  protected readonly slaStatusTone = slaStatusTone;

  // ===== Rules & Targets =====
  // Drafts hold unsaved edits only (null: none), so data read again shows at once without losing an edit
  private readonly targetEdit = signal<TargetDraft[] | null>(null);
  protected readonly targetDraft = computed(() => this.targetEdit() ?? this.targetsToDraft());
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
    this.targetEdit.set(this.targetDraft().map((r, j) => (j === i ? { ...r, ...patch } : r)));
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
    this.store.saveTargets(rows.map((r) => ({
      priority: r.priority, response: toMinutes(r.respVal, r.respUnit), resolution: toMinutes(r.resVal, r.resUnit), atRisk: r.atRisk, pauseOnHold: r.pauseOnHold
    })), () => { this.targetEdit.set(null); this.toast.show('Priority targets saved'); });
  }

  resetTargets(): void {
    this.targetEdit.set(null);
    this.targetErrors.set([]);
  }

  // ===== Applicability =====
  /** Changed SLAs only */
  private readonly applyDraft = signal<Record<string, RecordType[]>>({});
  protected readonly applySubmitted = signal(false);
  protected readonly policies = this.store.policies;
  protected readonly applyMissing = computed(() => this.policies().filter((p) => !this.typesOf(p).length));
  protected readonly coverage = computed(() => {
    const active = this.store.activePolicies();
    return this.recordTypes().map((t) => {
      const count = active.filter((p) => this.typesOf(p).includes(t)).length;
      return { type: t, count, pct: active.length ? (count / active.length) * 100 : 0 };
    });
  });

  protected typesOf(p: SlaPolicy): RecordType[] {
    return this.applyDraft()[p.id] ?? p.applicableTo;
  }

  toggleApply(p: SlaPolicy, type: RecordType): void {
    const cur = this.typesOf(p);
    this.applyDraft.update((d) => ({ ...d, [p.id]: cur.includes(type) ? cur.filter((t) => t !== type) : [...cur, type] }));
  }

  saveApplicability(): void {
    this.applySubmitted.set(true);
    if (this.applyMissing().length) return;
    this.store.saveApplicability(this.applyDraft(), () => { this.resetApplicability(); this.toast.show('Applicability saved'); });
  }

  resetApplicability(): void {
    this.applyDraft.set({});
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
    this.store.addLevel({ trigger: l.trigger, notify: l.notify, channel: l.channel, action: l.action.trim() }, () => {
      this.newLevel.set({ trigger: 0, notify: '', channel: 'Email', action: '' });
      this.levelSubmitted.set(false);
      this.toast.show(`Escalation level ${this.levels().length} added`);
    });
  }

  removeLevel(level: number): void {
    this.store.removeLevel(level, () => this.toast.show(`Escalation level ${level} removed`));
  }

  // ===== SLA calendar =====
  private readonly hoursEdit = signal<WorkDay[] | null>(null);
  protected readonly pauseEdit = signal<boolean | null>(null);
  protected readonly zoneEdit = signal<string | null>(null);
  protected readonly hoursDraft = computed(() => this.hoursEdit() ?? this.store.hours());
  protected readonly pauseDraft = computed(() => this.pauseEdit() ?? this.store.pauseOutsideHours());
  protected readonly zoneDraft = computed(() => this.zoneEdit() ?? this.store.timeZone());
  protected readonly zones = computed(() => {
    const all = this.store.api ? Intl.supportedValuesOf('timeZone') : [];
    return all.includes(this.store.timeZone()) ? all : [this.store.timeZone(), ...all];
  });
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
    this.hoursEdit.set(this.hoursDraft().map((r, j) => (j === i ? { ...r, ...patch } : r)));
  }

  saveCalendar(): void {
    const bad = this.hoursDraft().find((d) => d.working && (!d.start || !d.end || this.mins(d.end) <= this.mins(d.start)));
    this.hoursError.set(bad ? `${bad.day}: end time must be after start time.` : '');
    if (bad) return;
    this.store.saveCalendar(this.hoursDraft(), this.pauseDraft(), this.zoneDraft(), () => { this.resetCalendar(); this.toast.show('SLA calendar saved'); });
  }

  resetCalendar(): void {
    this.hoursEdit.set(null);
    this.pauseEdit.set(null);
    this.zoneEdit.set(null);
    this.hoursError.set('');
  }

  patchHoliday(patch: Partial<{ date: string; name: string }>): void {
    this.newHoliday.update((h) => ({ ...h, ...patch }));
  }

  addHoliday(): void {
    this.holidaySubmitted.set(true);
    const h = this.newHoliday();
    if (!h.date || !h.name.trim()) return;
    this.store.addHoliday({ date: h.date, name: h.name.trim() }, () => {
      this.newHoliday.set({ date: '', name: '' });
      this.holidaySubmitted.set(false);
      this.toast.show('Holiday added');
    });
  }

  removeHoliday(date: string): void {
    this.store.removeHoliday(date, () => this.toast.show('Holiday removed'));
  }

  holidayLabel(iso: string): string {
    return dateLabel(new Date(`${iso}T00:00:00`));
  }
}
