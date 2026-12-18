import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { LucideAngularModule, Pause, Play, Plus, Search, Trash2 } from 'lucide-angular';
import { Toast, dateLabel, nextId } from '../../../kit';
import { CHANNELS, Channel, MODULES, RECIPIENT_GROUPS, SCHEDULES, ScheduleFrequency, ScheduledNotification } from './notification-common.data';
import { NeChannels, NePager, matches, modulePill, pageSlice, statusPill } from './notification-common';

interface ScheduleForm {
  name: string;
  module: string;
  frequency: ScheduleFrequency;
  time: string;
  channels: Channel[];
  recipients: string;
}

const EMPTY_FORM: ScheduleForm = { name: '', module: 'Maintenance', frequency: 'Daily', time: '08:00', channels: ['Email'], recipients: RECIPIENT_GROUPS[2]! };

/** "Schedule-Based" tab: time-driven notifications with an inline create form */
@Component({
  selector: 'ne-schedules',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, NeChannels, NePager],
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', './notification-common.css'],
  templateUrl: './schedule-rules.html'
})
export class NeSchedules {
  private readonly toast = inject(Toast);
  protected readonly Search = Search;
  protected readonly Plus = Plus;
  protected readonly Play = Play;
  protected readonly Pause = Pause;
  protected readonly Trash2 = Trash2;
  protected readonly channels = CHANNELS;
  protected readonly modules = MODULES;
  protected readonly recipientGroups = RECIPIENT_GROUPS;
  protected readonly frequencies: ScheduleFrequency[] = ['Daily', 'Weekly', 'Monthly'];
  protected readonly statusPill = statusPill;
  protected readonly modulePill = modulePill;

  protected readonly items = signal<ScheduledNotification[]>(SCHEDULES.map((s) => ({ ...s, channels: [...s.channels] })));
  protected readonly query = signal('');
  protected readonly page = signal(1);
  protected readonly size = signal(10);
  protected readonly showForm = signal(false);
  protected readonly submitted = signal(false);
  protected form: ScheduleForm = { ...EMPTY_FORM, channels: [...EMPTY_FORM.channels] };

  protected readonly filtered = computed(() => this.items().filter((s) => matches(this.query(), s.name, s.module, s.recipients, s.frequency)));
  protected readonly rows = computed(() => pageSlice(this.filtered(), this.page(), this.size()));
  protected readonly activeCount = computed(() => this.items().filter((s) => s.status === 'Active').length);

  protected toggleChannel(c: Channel, on: boolean): void {
    this.form.channels = on ? [...this.form.channels, c] : this.form.channels.filter((x) => x !== c);
  }

  protected openForm(): void {
    this.form = { ...EMPTY_FORM, channels: [...EMPTY_FORM.channels] };
    this.submitted.set(false);
    this.showForm.set(true);
  }

  protected save(): void {
    this.submitted.set(true);
    const f = this.form;
    if (!f.name.trim() || !f.time || !f.channels.length) return;
    const item: ScheduledNotification = {
      id: nextId(this.items().map((s) => s.id), 'SCH-', 3),
      name: f.name.trim(),
      module: f.module,
      frequency: f.frequency,
      time: f.time,
      nextRun: `${dateLabel(nextRunDate(f.frequency))} ${f.time}`,
      channels: CHANNELS.filter((c) => f.channels.includes(c)),
      recipients: f.recipients,
      status: 'Active'
    };
    this.items.update((list) => [item, ...list]);
    this.showForm.set(false);
    this.toast.show(`Schedule "${item.name}" created`);
  }

  protected toggle(s: ScheduledNotification): void {
    const status = s.status === 'Active' ? 'Paused' : 'Active';
    this.items.update((list) => list.map((x) => (x.id === s.id ? { ...x, status } : x)));
    this.toast.show(`${s.name} ${status === 'Active' ? 'resumed' : 'paused'}`);
  }

  protected remove(s: ScheduledNotification): void {
    this.items.update((list) => list.filter((x) => x.id !== s.id));
    this.toast.show(`${s.name} deleted`);
  }
}

/** Next run: tomorrow, in a week, or the 1st of next month */
function nextRunDate(freq: ScheduleFrequency): Date {
  const d = new Date();
  if (freq === 'Daily') d.setDate(d.getDate() + 1);
  else if (freq === 'Weekly') d.setDate(d.getDate() + 7);
  else d.setMonth(d.getMonth() + 1, 1);
  return d;
}
