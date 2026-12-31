import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  ArrowDown, Bell, ChartColumn, Check, CircleCheck, CirclePause, CircleX, Clock, Download, EllipsisVertical, Info, Layers, LayoutGrid, List,
  LucideAngularModule, LucideIconData, Network, Pencil, Plus, Search, Settings, Trash2, Upload, User, Users, Workflow, X
} from 'lucide-angular';
import { Kpi, MkKpis, MkPageHead, MkToast, Toast, downloadCsv, nextId, num } from '../../../kit';
import { batchText } from '../../../shared/platform-api';
import { CHANNELS, Channel } from '../common/notification-common.data';
import {
  ENGINE_TABS, NeChannels, NePager, NeTabs, channelIcon, matches, modulePill, neCrumbs, pageSlice, parseCsv, readFileInput, statusPill
} from '../common/notification-common';
import { NeDeliveryLogs } from '../common/delivery-logs';
import { NeSchedules } from '../common/schedule-rules';
import { escalationToApi, when } from '../notification-api';
import { ApiAlert, NotificationStore } from '../notification-store';
import {
  ESCALATE_TO, ESCALATION_MODULES, ESCALATION_RULES, ESCALATION_TYPES, EscalationLevel, EscalationPriority, EscalationRule, EscalationSettings,
  EscalationStatus, HEADLINE, RESET_ON, WORK_HOURS, WaitUnit
} from './escalation.data';

type PageTab = 'escalation' | 'schedule' | 'logs' | 'alerts';

interface RuleForm {
  name: string;
  module: string;
  trigger: string;
  event: string;
  priority: EscalationPriority;
  status: EscalationStatus;
  unit: WaitUnit;
  levels: EscalationLevel[];
}

/** Row being edited in the steps table */
interface LevelEdit {
  index: number;
  escalateTo: string;
  channels: Channel[];
  until: number | null;
}

const seedActive = ESCALATION_RULES.filter((r) => r.status === 'Active').length;
const seedPaused = ESCALATION_RULES.filter((r) => r.status === 'Paused').length;
/** Settings of a new rule on the server */
const STANDARD: EscalationSettings = { type: 'Time-Based', resetOn: 'Acknowledgement', workHours: 'Business Hours', skipWeekends: true, notifyPrevious: true };
const LEVEL_ICONS: LucideIconData[] = [User, Users, Network];

function cloneRule(r: EscalationRule): EscalationRule {
  return { ...r, levels: r.levels.map((l) => ({ ...l, channels: [...l.channels] })), settings: { ...r.settings } };
}

/** Lower bound of a level = upper bound of the previous one */
function fromOf(levels: EscalationLevel[], i: number): number {
  return i === 0 ? 0 : (levels[i - 1]!.until ?? 0);
}

@Component({
  selector: 'sps-notification-escalation',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkKpis, MkToast, NeTabs, NePager, NeChannels, NeDeliveryLogs, NeSchedules],
  templateUrl: './escalation.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../common/notification-common.css', './escalation.css']
})
export class EscalationPage {
  private readonly toast = inject(Toast);
  protected readonly store = inject(NotificationStore);
  protected readonly api = this.store.api;

  protected readonly crumbs = neCrumbs('Escalation');
  /** Api mode adds the Alerts tab: the alerts the rules escalate, to acknowledge or resolve */
  protected readonly tabs = this.api ? [...ENGINE_TABS, { key: 'alerts', label: 'Alerts', icon: Bell }] : ENGINE_TABS;
  protected readonly alertStatus = signal('Open');
  /** The alert being acknowledged or resolved, and the remarks typed for it */
  protected readonly alertAct = signal<{ id: string; action: 'acknowledge' | 'resolve' } | null>(null);
  protected readonly alertRemarks = signal('');
  protected readonly when = when;
  protected readonly icons = {
    Workflow, Search, List, LayoutGrid, Pencil, EllipsisVertical, Plus, Download, Upload, Trash2, Info, Bell, ArrowDown, Layers, Settings, X, Check
  };
  protected readonly channelList = CHANNELS;
  protected readonly channelIcon = channelIcon;
  protected readonly modules = computed(() => (this.api ? this.store.modules() : ESCALATION_MODULES));
  protected readonly priorities: EscalationPriority[] = ['Critical', 'High', 'Medium', 'Low'];
  protected readonly escalationTypes = computed(() => (this.api ? (this.store.options()?.escalationTypes ?? []) : ESCALATION_TYPES));
  protected readonly resetOptions = computed(() => (this.api ? (this.store.options()?.resetOn ?? []) : RESET_ON));
  protected readonly workHours = computed(() => (this.api ? (this.store.options()?.workHours ?? []) : WORK_HOURS.map((w) => ({ value: w, label: w }))));
  protected readonly escalateTo = computed(() => (this.api ? this.store.everyone() : ESCALATE_TO.map((t) => ({ value: t, label: t }))));
  /** Events a rule can start on (api mode) */
  protected readonly events = computed(() => this.store.options()?.events.map((e) => e.label) ?? []);
  protected readonly statusPill = statusPill;
  protected readonly modulePill = modulePill;

  protected readonly tab = signal<PageTab>('escalation');
  private readonly mine = signal<EscalationRule[]>(ESCALATION_RULES.map(cloneRule));
  protected readonly rules = computed(() => (this.api ? this.store.escalationRules() : this.mine()));
  protected readonly query = signal('');
  protected readonly module = signal('All');
  protected readonly priority = signal('All');
  protected readonly status = signal('All');
  protected readonly view = signal<'list' | 'grid'>('list');
  protected readonly page = signal(1);
  protected readonly size = signal(10);
  protected readonly selectedId = signal(ESCALATION_RULES[0]?.id ?? '');
  protected readonly checked = signal<Set<string>>(new Set());
  protected readonly menuId = signal<string | null>(null);
  protected readonly confirmId = signal<string | null>(null);

  protected readonly filtered = computed(() =>
    this.rules().filter(
      (r) =>
        matches(this.query(), r.name, r.module, r.trigger, r.event) &&
        (this.module() === 'All' || r.module === this.module()) &&
        (this.priority() === 'All' || r.priority === this.priority()) &&
        (this.status() === 'All' || r.status === this.status())
    )
  );
  protected readonly rows = computed(() => pageSlice(this.filtered(), this.page(), this.size()));
  /** Levels with a new one that is not saved yet (api mode) */
  private readonly unsaved = signal<{ id: string; levels: EscalationLevel[] } | null>(null);
  private readonly stored = computed<EscalationRule | null>(() => this.rules().find((r) => r.id === this.selectedId()) ?? this.rules()[0] ?? null);
  protected readonly selected = computed(() => {
    const r = this.stored();
    const u = this.unsaved();
    return r && u?.id === r.id ? { ...r, levels: u.levels } : r;
  });
  protected readonly allChecked = computed(() => this.rows().length > 0 && this.rows().every((r) => this.checked().has(r.id)));

  /** Flow boxes for the selected rule */
  protected readonly flow = computed(() => {
    const r = this.selected();
    if (!r) return [];
    return r.levels.map((l, i) => {
      const from = fromOf(r.levels, i);
      const window = l.until === null ? `> ${from} ${r.unit}` : i === 0 ? `${from} – ${l.until} ${r.unit}` : `> ${from} – ${l.until} ${r.unit}`;
      return { label: `Level ${i + 1} – ${l.escalateTo}`, window, icon: LEVEL_ICONS[Math.min(i, 2)]!, tone: ['purple', 'blue', 'amber'][Math.min(i, 2)]! };
    });
  });

  protected readonly kpis = computed<Kpi[]>(() => {
    const list = this.rules();
    const active = list.filter((r) => r.status === 'Active').length;
    const paused = list.filter((r) => r.status === 'Paused').length;
    if (this.api) {
      const s = this.store.escalationSummary();
      const show = (v: number | null | undefined, unit = '') => (v === undefined || v === null ? '–' : num(v) + unit);
      return [
        { label: 'Total Escalation Rules', value: show(s?.totalEscalationRules), icon: Bell, tone: 'purple' },
        { label: 'Active Rules', value: show(s?.activeRules), icon: CircleCheck, tone: 'green' },
        { label: 'Paused Rules', value: show(s?.pausedRules), icon: CirclePause, tone: 'blue' },
        { label: 'Breached (Last 7 Days)', value: show(s?.breached), icon: CircleX, tone: 'red' },
        { label: 'Avg. Escalation Time', value: show(s?.averageMinutes, ' min'), icon: Clock, tone: 'blue' },
        { label: 'Auto-Resolved', value: show(s?.autoResolvedPercent, '%'), icon: ChartColumn, tone: 'purple' }
      ];
    }
    // Design figures cover all 48 rules; shift them by the changes made on this page
    return [
      { label: 'Total Escalation Rules', value: num(HEADLINE.total - ESCALATION_RULES.length + list.length), icon: Bell, tone: 'purple' },
      { label: 'Active Rules', value: num(HEADLINE.active - seedActive + active), icon: CircleCheck, tone: 'green' },
      { label: 'Paused Rules', value: num(HEADLINE.paused - seedPaused + paused), icon: CirclePause, tone: 'blue' },
      { label: 'Breached (Last 7 Days)', value: num(HEADLINE.breached7d), icon: CircleX, tone: 'red' },
      { label: 'Avg. Escalation Time', value: HEADLINE.avgEscalation, icon: Clock, tone: 'blue' },
      { label: 'Auto-Resolved', value: HEADLINE.autoResolved, icon: ChartColumn, tone: 'purple' }
    ];
  });

  constructor() {
    if (!this.api) return;
    this.store.open('escalation-rules');
    // The settings form follows the selected rule until it is edited
    effect(() => {
      const r = this.stored();
      untracked(() => { if (r && (r.id !== this.settingsOf.id || JSON.stringify(this.settingsDraft) === this.settingsOf.text)) this.showSettings(r); });
    });
  }

  private showSettings(r: EscalationRule): void {
    this.settingsDraft = { ...r.settings };
    this.settingsOf = { id: r.id, text: JSON.stringify(this.settingsDraft) };
  }

  /** Saves a changed rule on the server */
  private saveChange(r: EscalationRule, changes: Partial<EscalationRule>, done: string, ok?: () => void): void {
    this.store.save('escalation-rules', r.id, escalationToApi({ ...r, ...changes }), () => {
      ok?.();
      this.toast.show(done);
    });
  }

  protected selectTab(key: string): void {
    this.tab.set(key as PageTab);
    if (key === 'alerts') this.store.loadAlerts(this.alertStatus());
  }

  protected pickAlertStatus(status: string): void {
    this.alertStatus.set(status);
    this.alertAct.set(null);
    this.store.loadAlerts(status);
  }

  protected startAlertAction(a: ApiAlert, action: 'acknowledge' | 'resolve'): void {
    this.alertAct.set({ id: a.id, action });
    this.alertRemarks.set('');
  }

  protected doAlertAction(a: ApiAlert): void {
    const act = this.alertAct();
    if (!act || act.id !== a.id) return;
    if (act.action === 'resolve' && !this.alertRemarks().trim()) { this.toast.show('Say how it was resolved'); return; }
    this.store.alertAction(a, act.action, this.alertRemarks(), () => {
      this.alertAct.set(null);
      this.toast.show(`${a.number} ${act.action === 'resolve' ? 'resolved' : 'acknowledged'}`);
    });
  }

  protected alertPill(status: string): string {
    return 'pill pill--' + (status === 'Open' ? 'red' : status === 'Acknowledged' ? 'amber' : 'green');
  }

  protected setFilter(sig: 'query' | 'module' | 'priority' | 'status', value: string): void {
    this[sig].set(value);
    this.page.set(1);
  }

  protected levelsLabel(r: EscalationRule): string {
    return r.levels.map((_, i) => `L${i + 1}`).join(' → ');
  }

  protected waitLabel(r: EscalationRule, i: number): string {
    const l = r.levels[i]!;
    const from = fromOf(r.levels, i);
    return l.until === null ? `> ${from} ${r.unit}` : `${from} – ${l.until} ${r.unit}`;
  }

  // ----- selection / row actions -----
  protected select(r: EscalationRule): void {
    this.selectedId.set(r.id);
    this.menuId.set(null);
    this.cancelLevel();
    this.showSettings(r);
  }

  protected toggleCheck(id: string, on: boolean): void {
    this.checked.update((s) => {
      const next = new Set(s);
      if (on) next.add(id);
      else next.delete(id);
      return next;
    });
  }

  protected toggleAll(on: boolean): void {
    this.checked.update((s) => {
      const next = new Set(s);
      this.rows().forEach((r) => (on ? next.add(r.id) : next.delete(r.id)));
      return next;
    });
  }

  protected clearChecked(): void {
    this.checked.set(new Set());
  }

  protected bulk(action: EscalationStatus | 'delete'): void {
    const ids = this.checked();
    if (this.api) {
      const rows = this.rules().filter((r) => ids.has(r.id));
      const done = (refused: string[]) => {
        this.toast.show(batchText(rows.length, refused, `rule(s) ${action === 'delete' ? 'deleted' : action === 'Active' ? 'activated' : 'paused'}`));
        this.clearChecked();
      };
      if (action === 'delete') this.store.remove('escalation-rules', rows, done);
      else this.store.setStatus('escalation-rules', rows, action, done);
      return;
    }
    if (action === 'delete') this.mine.update((list) => list.filter((r) => !ids.has(r.id)));
    else this.mine.update((list) => list.map((r) => (ids.has(r.id) ? { ...r, status: action } : r)));
    this.toast.show(`${ids.size} rule(s) ${action === 'delete' ? 'deleted' : action === 'Active' ? 'activated' : 'paused'}`);
    this.clearChecked();
    this.ensureSelection();
  }

  protected setStatus(r: EscalationRule, status: EscalationStatus): void {
    if (this.api) {
      this.menuId.set(null);
      this.store.setStatus('escalation-rules', [r], status, () => this.toast.show(`${r.name} ${status === 'Active' ? 'resumed' : 'paused'}`));
      return;
    }
    this.patch(r.id, { status });
    this.menuId.set(null);
    this.toast.show(`${r.name} ${status === 'Active' ? 'resumed' : 'paused'}`);
  }

  protected duplicate(r: EscalationRule): void {
    if (this.api) {
      this.menuId.set(null);
      this.store.save('escalation-rules', null, escalationToApi({ ...r, name: `${r.name} (Copy)`, status: 'Paused' }), (saved) => {
        this.show(saved.id);
        this.toast.show(`${r.name} duplicated (paused)`);
      });
      return;
    }
    const copy: EscalationRule = { ...cloneRule(r), id: this.newId(), name: `${r.name} (Copy)`, status: 'Paused' };
    this.mine.update((list) => [copy, ...list]);
    this.select(copy);
    this.toast.show(`${r.name} duplicated (paused)`);
  }

  protected remove(id: string): void {
    const r = this.rules().find((x) => x.id === id);
    if (this.api) {
      this.confirmId.set(null);
      if (r) this.store.remove('escalation-rules', [r], () => this.toast.show(`${r.name} deleted`));
      return;
    }
    this.mine.update((list) => list.filter((x) => x.id !== id));
    this.confirmId.set(null);
    this.ensureSelection();
    if (r) this.toast.show(`${r.name} deleted`);
  }

  /** Shows a rule the server has just saved */
  private show(id: string): void {
    const r = this.rules().find((x) => x.id === id);
    if (r) this.select(r);
  }

  private ensureSelection(): void {
    if (!this.selected()) {
      const first = this.rules()[0];
      if (first) this.select(first);
      else this.selectedId.set('');
    }
  }

  private patch(id: string, changes: Partial<EscalationRule>): void {
    this.mine.update((list) => list.map((x) => (x.id === id ? { ...x, ...changes } : x)));
  }

  private newId(): string {
    return nextId(this.rules().map((r) => r.id), 'ESC-', 3);
  }

  // ----- Escalation steps (inline edit) -----
  protected readonly levelEdit = signal<LevelEdit | null>(null);
  protected readonly levelError = signal('');

  protected cancelLevel(): void {
    this.levelEdit.set(null);
    this.levelError.set('');
    this.unsaved.set(null);
  }

  protected editLevel(i: number): void {
    if (i < (this.stored()?.levels.length ?? 0)) this.unsaved.set(null);
    const l = this.selected()?.levels[i];
    if (!l) return;
    this.levelEdit.set({ index: i, escalateTo: l.escalateTo, channels: [...l.channels], until: l.until });
    this.levelError.set('');
  }

  protected toggleEditChannel(c: Channel): void {
    this.levelEdit.update((e) =>
      e ? { ...e, channels: e.channels.includes(c) ? e.channels.filter((x) => x !== c) : CHANNELS.filter((x) => x === c || e.channels.includes(x)) } : e
    );
  }

  protected setEdit(changes: Partial<LevelEdit>): void {
    this.levelEdit.update((e) => (e ? { ...e, ...changes } : e));
  }

  protected saveLevel(): void {
    const r = this.selected();
    const e = this.levelEdit();
    if (!r || !e) return;
    const from = fromOf(r.levels, e.index);
    const next = r.levels[e.index + 1];
    const isLast = e.index === r.levels.length - 1;
    let error = '';
    if (!e.escalateTo.trim()) error = 'Escalate To is required';
    else if (!e.channels.length) error = 'Pick at least one channel';
    else if (!isLast && (e.until === null || e.until <= from)) error = `Wait time must end after ${from} ${r.unit}`;
    else if (!isLast && next?.until !== null && next?.until !== undefined && e.until !== null && e.until >= next.until) error = `Wait time must end before ${next.until} ${r.unit}`;
    this.levelError.set(error);
    if (error) return;
    const levels = r.levels.map((l, i) => (i === e.index ? { ...l, escalateTo: e.escalateTo.trim(), channels: e.channels, until: isLast ? null : e.until } : l));
    if (this.api) {
      this.saveChange(r, { levels }, `Level L${e.index + 1} ${this.unsaved() ? 'added' : 'updated'}`, () => this.cancelLevel());
      return;
    }
    this.patch(r.id, { levels });
    this.levelEdit.set(null);
    this.toast.show(`Level L${e.index + 1} updated`);
  }

  protected addLevel(): void {
    const r = this.stored();
    if (!r) return;
    if (r.levels.length >= 5) {
      this.toast.show('A rule can have at most 5 levels');
      return;
    }
    const levels = r.levels.map((l) => ({ ...l }));
    const last = levels[levels.length - 1]!;
    const from = fromOf(levels, levels.length - 1);
    // The current last level gets an upper bound so the new level can follow it
    last.until = from + (r.unit === 'min' ? 15 : 4);
    if (this.api) {
      // Saved with its own tick, once it says who is told
      levels.push({ escalateTo: '', channels: ['Email', 'In-App'], until: null });
      this.unsaved.set({ id: r.id, levels });
      this.editLevel(levels.length - 1);
      return;
    }
    levels.push({ escalateTo: 'Operations Manager', channels: ['Email', 'In-App'], until: null });
    this.patch(r.id, { levels });
    this.editLevel(levels.length - 1);
    this.toast.show(`Level L${levels.length} added`);
  }

  protected removeLevel(i: number): void {
    const r = this.stored();
    if (!r) return;
    if (i >= r.levels.length) {
      this.cancelLevel();
      return;
    }
    if (r.levels.length === 1) {
      this.toast.show('A rule needs at least one level');
      return;
    }
    const levels = r.levels.filter((_, idx) => idx !== i).map((l) => ({ ...l }));
    levels[levels.length - 1]!.until = null;
    if (this.api) {
      this.saveChange(r, { levels }, `Level L${i + 1} removed`, () => this.cancelLevel());
      return;
    }
    this.patch(r.id, { levels });
    this.levelEdit.set(null);
    this.toast.show(`Level L${i + 1} removed`);
  }

  // ----- Escalation settings -----
  protected settingsDraft: EscalationSettings = { ...(ESCALATION_RULES[0]?.settings ?? STANDARD) };
  /** The rule the settings form was filled from */
  private settingsOf = { id: ESCALATION_RULES[0]?.id ?? '', text: JSON.stringify(this.settingsDraft) };

  protected saveSettings(): void {
    const r = this.stored();
    if (!r) return;
    const s = this.settingsDraft;
    if (!s.type || !s.resetOn || !s.workHours) {
      this.toast.show('Fill in all escalation settings');
      return;
    }
    if (this.api) {
      this.saveChange(r, { settings: { ...s } }, `Escalation settings saved for ${r.name}`, () => {
        const saved = this.stored();
        if (saved) this.showSettings(saved);
      });
      return;
    }
    this.patch(r.id, { settings: { ...s } });
    this.toast.show(`Escalation settings saved for ${r.name}`);
  }

  protected cancelSettings(): void {
    const r = this.selected();
    if (r) this.showSettings(r);
  }

  // ----- Create / edit drawer -----
  protected readonly drawerOpen = signal(false);
  protected readonly editingId = signal<string | null>(null);
  protected readonly submitted = signal(false);
  protected form: RuleForm = this.blankForm();

  private blankForm(): RuleForm {
    return {
      name: '', module: '', trigger: '', event: '', priority: 'High', status: 'Active', unit: 'hours',
      levels: [{ escalateTo: '', channels: ['Email', 'In-App'], until: 4 }, { escalateTo: '', channels: ['Email', 'SMS', 'In-App'], until: null }]
    };
  }

  protected openCreate(): void {
    this.form = this.blankForm();
    this.editingId.set(null);
    this.submitted.set(false);
    this.drawerOpen.set(true);
  }

  protected openEdit(r: EscalationRule): void {
    const c = cloneRule(r);
    this.form = { name: c.name, module: c.module, trigger: c.trigger, event: c.event, priority: c.priority, status: c.status, unit: c.unit, levels: c.levels };
    this.editingId.set(r.id);
    this.submitted.set(false);
    this.menuId.set(null);
    this.drawerOpen.set(true);
  }

  protected formFrom(i: number): number {
    return fromOf(this.form.levels, i);
  }

  protected addFormLevel(): void {
    const levels = this.form.levels;
    const last = levels[levels.length - 1]!;
    last.until = this.formFrom(levels.length - 1) + (this.form.unit === 'min' ? 15 : 4);
    this.form.levels = [...levels, { escalateTo: '', channels: ['Email', 'In-App'], until: null }];
  }

  protected removeFormLevel(i: number): void {
    const levels = this.form.levels.filter((_, idx) => idx !== i);
    levels[levels.length - 1]!.until = null;
    this.form.levels = levels;
  }

  protected toggleFormChannel(l: EscalationLevel, c: Channel): void {
    l.channels = l.channels.includes(c) ? l.channels.filter((x) => x !== c) : CHANNELS.filter((x) => x === c || l.channels.includes(x));
  }

  protected formErrors(): { name: boolean; module: boolean; trigger: boolean; event: boolean; levels: string } {
    const f = this.form;
    let levels = '';
    f.levels.forEach((l, i) => {
      const last = i === f.levels.length - 1;
      if (levels) return;
      if (!l.escalateTo.trim()) levels = `L${i + 1}: Escalate To is required`;
      else if (!l.channels.length) levels = `L${i + 1}: pick at least one channel`;
      else if (!last && (l.until === null || l.until <= this.formFrom(i))) levels = `L${i + 1}: wait time must end after ${this.formFrom(i)} ${f.unit}`;
    });
    return { name: !f.name.trim(), module: !f.module, trigger: !f.trigger.trim(), event: this.api && !f.event.trim(), levels };
  }

  protected saveRule(): void {
    this.submitted.set(true);
    const e = this.formErrors();
    if (e.name || e.module || e.trigger || e.event || e.levels) return;
    const f = this.form;
    const data = {
      name: f.name.trim(), module: f.module, trigger: f.trigger.trim(), event: f.event.trim() || f.name.trim(), priority: f.priority, status: f.status, unit: f.unit,
      levels: f.levels.map((l) => ({ ...l, escalateTo: l.escalateTo.trim() }))
    };
    const id = this.editingId();
    if (this.api) {
      const old = this.rules().find((r) => r.id === id);
      this.store.save('escalation-rules', id, escalationToApi({ ...data, description: old?.description, settings: old?.settings ?? STANDARD }), (saved) => {
        this.show(saved.id);
        this.drawerOpen.set(false);
        this.toast.show(`${data.name} ${id ? 'updated' : 'created'}`);
      });
      return;
    }
    if (id) {
      this.patch(id, data);
      this.toast.show(`${data.name} updated`);
    } else {
      const rule: EscalationRule = { ...data, id: this.newId(), settings: { type: ESCALATION_TYPES[0]!, resetOn: RESET_ON[0]!, workHours: WORK_HOURS[0]!, skipWeekends: true, notifyPrevious: true } };
      this.mine.update((list) => [rule, ...list]);
      this.select(rule);
      this.toast.show(`${data.name} created`);
    }
    this.levelEdit.set(null);
    this.drawerOpen.set(false);
  }

  // ----- export / import -----
  protected exportCsv(): void {
    downloadCsv(
      'escalation-rules',
      ['Rule ID', 'Rule Name', 'Module', 'Trigger / Condition', 'Priority', 'Escalation Levels', 'Escalate To', 'Status', ...(this.api ? ['Triggering Event'] : [])],
      this.filtered().map((r) => [r.no ?? r.id, r.name, r.module, r.trigger, r.priority, this.levelsLabel(r), r.levels.map((l) => l.escalateTo).join(' | '), r.status, ...(this.api ? [r.event] : [])])
    );
  }

  protected importCsv(event: Event): void {
    readFileInput(event, (text) => {
      const added: EscalationRule[] = [];
      for (const row of parseCsv(text)) {
        const name = row['rule name'] ?? '';
        const trigger = row['trigger / condition'] || row['trigger'] || '';
        const targets = (row['escalate to'] ?? '').split('|').map((x) => x.trim()).filter(Boolean);
        if (!name || !trigger || !targets.length) continue;
        added.push({
          id: nextId([...this.rules(), ...added].map((r) => r.id), 'ESC-', 3), name, trigger, event: this.api ? (row['triggering event'] ?? '') : name, module: row['module'] || ESCALATION_MODULES[0]!,
          priority: this.priorities.find((p) => p === row['priority']) ?? 'Medium', status: 'Paused', unit: 'hours',
          levels: targets.map((t, i) => ({ escalateTo: t, channels: ['Email', 'In-App'] as Channel[], until: i === targets.length - 1 ? null : (i + 1) * 4 })),
          settings: { type: ESCALATION_TYPES[0]!, resetOn: RESET_ON[0]!, workHours: WORK_HOURS[0]!, skipWeekends: true, notifyPrevious: true }
        });
      }
      if (this.api && added.length) {
        this.store.create('escalation-rules', added.map((r) => ({ name: r.name, body: escalationToApi({ ...r, settings: STANDARD }) })), (refused) =>
          this.toast.show(batchText(added.length, refused, 'rule(s) imported as paused')));
        return;
      }
      this.mine.update((list) => [...added, ...list]);
      this.toast.show(added.length ? `${added.length} rule(s) imported as paused` : 'No valid rows found (needs Rule Name, Trigger / Condition and Escalate To)');
    });
  }
}
