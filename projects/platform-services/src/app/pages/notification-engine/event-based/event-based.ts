import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { FormsModule } from '@angular/forms';
import {
  Bell, CalendarDays, ChartColumn, CircleCheck, CirclePause, CircleX, Download, EllipsisVertical, Funnel, LayoutGrid, List, LucideAngularModule,
  Pencil, Plus, Search, Trash2, Upload, Zap
} from 'lucide-angular';
import { Kpi, MkKpis, MkPageHead, MkToast, Toast, dateTimeLabel, downloadCsv, nextId, num, pct } from '../../../kit';
import { batchText } from '../../../shared/platform-api';
import { CHANNELS, Channel, MODULES } from '../common/notification-common.data';
import {
  ENGINE_TABS, NeChannels, NePager, NeTabs, matches, modulePill, neCrumbs, pageSlice, parseChannels, parseCsv, priorityPill, readFileInput, statusPill
} from '../common/notification-common';
import { NeDeliveryLogs } from '../common/delivery-logs';
import { NeSchedules } from '../common/schedule-rules';
import { conditionsFromText, eventRuleToApi, names } from '../notification-api';
import { ApiRuleTestResult, NotificationStore } from '../notification-store';
import {
  CONDITION_FIELDS, Condition, EVENTS_BY_MODULE, EVENT_RULES, EVENT_TYPES, EventRule, EventRuleStatus, HEADLINE, OPERATORS, Priority, RECIPIENTS,
  THROTTLES, VALUE_SUGGESTIONS
} from './event-based.data';

type PageTab = 'event-based' | 'schedule' | 'logs';
type DetailTab = 'General' | 'Conditions' | 'Actions' | 'Execution' | 'History' | 'Test';

const seedActive = EVENT_RULES.filter((r) => r.status === 'Active').length;
const seedPaused = EVENT_RULES.filter((r) => r.status === 'Paused').length;
const USER = 'Demo Admin';

function cloneRule(r: EventRule): EventRule {
  return {
    ...r,
    conditions: r.conditions.map((c) => ({ ...c })),
    actions: { Email: { ...r.actions.Email }, SMS: { ...r.actions.SMS }, 'In-App': { ...r.actions['In-App'] } },
    history: r.history.map((h) => ({ ...h }))
  };
}

function blankRule(id: string): EventRule {
  return {
    id, name: '', event: '', eventType: EVENT_TYPES[0]!, module: '', conditions: [{ field: '', op: '=', value: '', window: '' }],
    actions: { Email: { on: true, to: '' }, SMS: { on: false, to: '' }, 'In-App': { on: false, to: '' } },
    status: 'Active', priority: 'Medium', description: '', throttle: THROTTLES[1]!, lastTriggered: '–', executions7d: 0, failures7d: 0, history: []
  };
}

/** "Asset Type = Vehicle AND Usage > 80% (1 hr)" */
export function conditionSummary(conditions: Condition[]): string {
  return conditions
    .filter((c) => c.field && c.value)
    .map((c) => `${c.field} ${c.op} ${c.value}${c.window ? ` (${c.window})` : ''}`)
    .join(' AND ');
}

export function activeChannels(r: EventRule): Channel[] {
  return CHANNELS.filter((c) => r.actions[c].on);
}

@Component({
  selector: 'sps-notification-event-based',
  standalone: true,
  imports: [FormsModule, NgTemplateOutlet, LucideAngularModule, MkPageHead, MkKpis, MkToast, NeTabs, NePager, NeChannels, NeDeliveryLogs, NeSchedules],
  templateUrl: './event-based.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../common/notification-common.css', './event-based.css']
})
export class EventBasedPage {
  private readonly toast = inject(Toast);
  protected readonly store = inject(NotificationStore);
  protected readonly api = this.store.api;

  protected readonly crumbs = neCrumbs('Event-Based');
  protected readonly tabs = ENGINE_TABS;
  protected readonly icons = { Bell, Zap, Search, List, LayoutGrid, Pencil, EllipsisVertical, Plus, Download, Upload, Funnel, Trash2, CircleCheck };
  protected readonly channelList = CHANNELS;
  protected readonly modules = computed(() => (this.api ? this.store.modules() : Object.keys(EVENTS_BY_MODULE)));
  protected readonly eventTypes = computed(() => (this.api ? (this.store.options()?.eventCategories ?? []) : EVENT_TYPES));
  protected readonly operators = OPERATORS;
  protected readonly fields = computed(() => (this.api ? (this.store.options()?.conditionFields.map((f) => f.label) ?? []) : CONDITION_FIELDS));
  protected readonly valueSuggestions = VALUE_SUGGESTIONS;
  protected readonly throttles = THROTTLES;
  protected readonly priorities: Priority[] = this.api ? ['Critical', 'High', 'Medium', 'Low'] : ['High', 'Medium', 'Low'];
  protected readonly detailTabs: DetailTab[] = this.api ? ['General', 'Conditions', 'Actions', 'Execution', 'History', 'Test'] : ['General', 'Conditions', 'Actions', 'Execution', 'History'];
  /** Test tab (api mode): a sample of the rule's event, and what the server says it would do */
  protected testTitle = 'Test event';
  protected testMessage = '';
  protected testSeverity = 'Medium';
  protected readonly testResults = signal<{ id: string; rows: ApiRuleTestResult[] } | null>(null);
  protected readonly statusPill = statusPill;
  protected readonly priorityPill = priorityPill;
  protected readonly modulePill = modulePill;
  protected readonly summary = conditionSummary;
  protected readonly channelsOf = activeChannels;

  /** Sends a sample of the selected rule's event to the dry run */
  protected runDryRun(): void {
    const s = this.selected();
    if (!this.api || !s) return;
    const event = this.store.options()?.events.find((e) => e.label === s.event || e.code === s.event);
    if (!event) { this.toast.show('This rule has no event the catalogue knows'); return; }
    this.store.testEvent({ eventType: event.code, sourceModule: event.module || s.module || null, severity: this.testSeverity, title: this.testTitle.trim() || 'Test event', message: this.testMessage.trim() || null },
      (rows) => this.testResults.set({ id: s.id, rows }));
  }

  protected readonly tab = signal<PageTab>('event-based');
  private readonly mine = signal<EventRule[]>(EVENT_RULES.map(cloneRule));
  protected readonly rules = computed(() => (this.api ? this.store.eventRules() : this.mine()));
  protected readonly query = signal('');
  protected readonly module = signal('All');
  protected readonly eventType = signal('All');
  protected readonly status = signal('All');
  protected readonly view = signal<'list' | 'grid'>('list');
  protected readonly page = signal(1);
  protected readonly size = signal(10);
  protected readonly selectedId = signal<string | null>(EVENT_RULES[0]?.id ?? null);
  protected readonly checked = signal<Set<string>>(new Set());
  protected readonly menuId = signal<string | null>(null);
  protected readonly confirmId = signal<string | null>(null);
  protected readonly detailTab = signal<DetailTab>('General');

  /** Editable copy of the selected rule (or a new rule when selectedId is null) */
  protected draft: EventRule = EVENT_RULES[0] ? cloneRule(EVENT_RULES[0]) : blankRule('new');
  /** The draft as it was filled in, to tell whether it was edited */
  private filled = JSON.stringify(this.draft);
  /** The user asked for a new rule (api mode; before that the first rule is shown as soon as it is read) */
  private creating = false;
  protected readonly submitted = signal(false);

  protected readonly filtered = computed(() =>
    this.rules().filter(
      (r) =>
        matches(this.query(), r.name, r.event, r.module, conditionSummary(r.conditions)) &&
        (this.module() === 'All' || r.module === this.module()) &&
        (this.eventType() === 'All' || r.eventType === this.eventType()) &&
        (this.status() === 'All' || r.status === this.status())
    )
  );
  protected readonly rows = computed(() => pageSlice(this.filtered(), this.page(), this.size()));
  protected readonly selected = computed(() => this.rules().find((r) => r.id === this.selectedId()) ?? null);
  protected readonly allChecked = computed(() => this.rows().length > 0 && this.rows().every((r) => this.checked().has(r.id)));

  protected readonly kpis = computed<Kpi[]>(() => {
    const list = this.rules();
    const active = list.filter((r) => r.status === 'Active').length;
    const paused = list.filter((r) => r.status === 'Paused').length;
    if (this.api) {
      const s = this.store.eventSummary();
      const show = (v: number | undefined) => (v === undefined ? '–' : num(v));
      return [
        { label: 'Total Event Rules', value: show(s?.totalRules), icon: Zap, tone: 'purple' },
        { label: 'Active Rules', value: show(s?.activeRules), icon: CircleCheck, tone: 'green' },
        { label: 'Paused Rules', value: show(s?.pausedRules), icon: CirclePause, tone: 'blue' },
        { label: 'Failed Executions', value: show(s?.failedExecutions), suffix: '(7 days)', icon: CircleX, tone: 'red' },
        { label: 'Events (Last 7 Days)', value: show(s?.eventsLast7Days), icon: CalendarDays, tone: 'purple' },
        { label: 'Notifications Sent', value: show(s?.notificationsSent), suffix: '(7 days)', icon: ChartColumn, tone: 'purple' }
      ];
    }
    // Design figures cover all 124 rules; shift them by the changes made on this page
    return [
      { label: 'Total Event Rules', value: num(HEADLINE.total - EVENT_RULES.length + list.length), icon: Zap, tone: 'purple' },
      { label: 'Active Rules', value: num(HEADLINE.active - seedActive + active), icon: CircleCheck, tone: 'green' },
      { label: 'Paused Rules', value: num(HEADLINE.paused - seedPaused + paused), icon: CirclePause, tone: 'blue' },
      { label: 'Failed Executions', value: num(HEADLINE.failedExecutions), icon: CircleX, tone: 'red' },
      { label: 'Events (Last 7 Days)', value: num(HEADLINE.events7d), icon: CalendarDays, tone: 'purple' },
      { label: 'Notifications Sent', value: num(HEADLINE.sent), icon: ChartColumn, tone: 'purple' }
    ];
  });

  constructor() {
    if (!this.api) return;
    this.store.open('event-rules');
    // The panel follows the selected rule; what is being edited stays
    effect(() => {
      const list = this.rules();
      const s = this.selected();
      untracked(() => {
        const edited = JSON.stringify(this.draft) !== this.filled;
        if (s) {
          if (this.draft.id !== s.id || !edited) this.fill(s);
        } else if (this.selectedId() !== null || (!this.creating && !edited && list.length)) {
          if (list[0]) this.select(list[0]);
          else this.blank();
        }
      });
    });
    effect(() => {
      const s = this.selected();
      if (s && this.detailTab() === 'History') untracked(() => this.store.loadHistory(s.id));
    });
  }

  private fill(r: EventRule): void {
    this.draft = cloneRule(r);
    this.filled = JSON.stringify(this.draft);
  }

  private blank(): void {
    this.selectedId.set(null);
    this.fill(blankRule('new'));
  }

  protected historyRows(): EventRule['history'] {
    if (!this.api) return this.draft.history;
    const h = this.store.history();
    return h && h.id === this.selectedId() ? h.entries : [];
  }

  protected recipientOptions(ch: Channel): { value: string; label: string }[] {
    return this.api ? this.store.everyone() : RECIPIENTS[ch].map((r) => ({ value: r, label: r }));
  }

  private eventsOf(module: string): string[] {
    return this.api ? (this.store.options()?.events.filter((e) => e.module === module).map((e) => e.label) ?? []) : (EVENTS_BY_MODULE[module] ?? []);
  }

  protected selectTab(key: string): void {
    this.tab.set(key as PageTab);
  }

  protected setFilter(sig: 'query' | 'module' | 'eventType' | 'status', value: string): void {
    this[sig].set(value);
    this.page.set(1);
  }

  /** Events offered for the draft's module (keeps the current one even if custom) */
  protected eventOptions(): string[] {
    const list = this.eventsOf(this.draft.module);
    return this.draft.event && !list.includes(this.draft.event) ? [this.draft.event, ...list] : list;
  }

  protected allModules(): string[] {
    const list = this.modules();
    return this.draft.module && !list.includes(this.draft.module) ? [this.draft.module, ...list] : list;
  }

  // ----- selection -----
  protected select(r: EventRule, tab?: DetailTab): void {
    this.creating = false;
    this.selectedId.set(r.id);
    this.fill(r);
    this.submitted.set(false);
    this.menuId.set(null);
    if (tab) this.detailTab.set(tab);
  }

  protected startCreate(): void {
    this.creating = true;
    this.selectedId.set(null);
    this.fill(blankRule(this.api ? 'new' : nextId(this.rules().map((r) => r.id), 'ER-', 3)));
    this.submitted.set(false);
    this.detailTab.set('General');
    this.tab.set('event-based');
    setTimeout(() => document.getElementById('ne-er-name')?.focus());
  }

  protected edit(r: EventRule): void {
    this.select(r, 'General');
    setTimeout(() => document.getElementById('ne-er-name')?.focus());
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

  protected bulk(action: 'Active' | 'Paused' | 'delete'): void {
    const ids = this.checked();
    if (this.api) {
      const rows = this.rules().filter((r) => ids.has(r.id));
      const done = (refused: string[]) => {
        this.toast.show(batchText(rows.length, refused, `rule(s) ${action === 'delete' ? 'deleted' : action === 'Active' ? 'activated' : 'paused'}`));
        this.clearChecked();
        if (action !== 'delete') this.takeStatus();
      };
      if (action === 'delete') this.store.remove('event-rules', rows, done);
      else this.store.setStatus('event-rules', rows, action, done);
      return;
    }
    if (action === 'delete') this.mine.update((list) => list.filter((r) => !ids.has(r.id)));
    else this.mine.update((list) => list.map((r) => (ids.has(r.id) ? { ...r, status: action } : r)));
    this.toast.show(`${ids.size} rule(s) ${action === 'delete' ? 'deleted' : action === 'Active' ? 'activated' : 'paused'}`);
    this.clearChecked();
    this.afterListChange();
  }

  /** A status changed from the list also holds for the rule being edited */
  private takeStatus(): void {
    const s = this.selected();
    if (!s) return;
    if (JSON.stringify(this.draft) === this.filled) this.fill(s);
    else this.draft.status = s.status;
  }

  protected setStatus(r: EventRule, status: EventRuleStatus): void {
    if (this.api) {
      this.menuId.set(null);
      this.store.setStatus('event-rules', [r], status, () => {
        this.takeStatus();
        this.toast.show(`${r.name} ${status === 'Active' ? 'resumed' : 'paused'}`);
      });
      return;
    }
    this.patch(r.id, { status, history: [{ time: this.now(), text: `Rule ${status === 'Active' ? 'resumed' : 'paused'} by ${USER}`, ok: true }, ...r.history] });
    this.menuId.set(null);
    this.afterListChange();
    this.toast.show(`${r.name} ${status === 'Active' ? 'resumed' : 'paused'}`);
  }

  protected duplicate(r: EventRule): void {
    if (this.api) {
      this.menuId.set(null);
      this.store.save('event-rules', null, eventRuleToApi({ ...r, name: `${r.name} (Copy)`, status: 'Paused' }, this.store.options()), (saved) => {
        this.show(saved.id);
        this.toast.show(`${r.name} duplicated (paused)`);
      });
      return;
    }
    const copy = { ...cloneRule(r), id: nextId(this.rules().map((x) => x.id), 'ER-', 3), name: `${r.name} (Copy)`, status: 'Paused' as const, history: [], executions7d: 0, failures7d: 0, lastTriggered: '–' };
    this.mine.update((list) => [copy, ...list]);
    this.select(copy);
    this.toast.show(`${r.name} duplicated (paused)`);
  }

  protected remove(id: string): void {
    const r = this.rules().find((x) => x.id === id);
    if (this.api) {
      this.confirmId.set(null);
      if (r) this.store.remove('event-rules', [r], () => this.toast.show(`${r.name} deleted`));
      return;
    }
    this.mine.update((list) => list.filter((x) => x.id !== id));
    this.confirmId.set(null);
    this.afterListChange();
    if (r) this.toast.show(`${r.name} deleted`);
  }

  /** Shows a rule the server has just saved */
  private show(id: string): void {
    const r = this.rules().find((x) => x.id === id);
    if (r) this.select(r);
  }

  /** Keeps the detail panel in step with the list after bulk / status changes */
  private afterListChange(): void {
    const s = this.selected();
    if (s) this.draft = cloneRule(s);
    else if (this.selectedId() !== null) {
      const first = this.rules()[0];
      if (first) this.select(first);
      else this.startCreate();
    }
  }

  private patch(id: string, changes: Partial<EventRule>): void {
    this.mine.update((list) => list.map((x) => (x.id === id ? { ...x, ...changes } : x)));
  }

  private now(): string {
    return dateTimeLabel().replace(',', '');
  }

  // ----- draft editing -----
  protected onModuleChange(module: string): void {
    this.draft.module = module;
    if (!this.eventsOf(module).includes(this.draft.event)) this.draft.event = '';
  }

  protected addCondition(): void {
    this.draft.conditions = [...this.draft.conditions, { field: '', op: '=', value: '', window: '' }];
  }

  protected removeCondition(i: number): void {
    this.draft.conditions = this.draft.conditions.filter((_, idx) => idx !== i);
  }

  protected errors(): Record<'name' | 'module' | 'event' | 'conditions' | 'actions', string> {
    const d = this.draft;
    const onActions = CHANNELS.filter((c) => d.actions[c].on);
    return {
      name: d.name.trim() ? '' : 'Rule name is required',
      module: d.module ? '' : 'Choose a module',
      event: d.event ? '' : 'Choose the triggering event',
      // The server takes a rule without conditions (it fires for every such event) and leaves blank rows out
      conditions: this.api ? (d.conditions.some((c) => (c.field || c.value.trim()) && (!c.field || (!c.value.trim() && !/exists/.test(c.op)))) ? 'Every condition needs a field and a value' : '')
        : !d.conditions.length ? 'Add at least one condition' : d.conditions.some((c) => !c.field || !c.value.trim()) ? 'Every condition needs a field and a value' : '',
      actions: !onActions.length ? 'Enable at least one channel' : onActions.some((c) => !d.actions[c].to.trim()) ? 'Enter a recipient for each enabled channel' : ''
    };
  }

  protected hasErrors(): boolean {
    return Object.values(this.errors()).some(Boolean);
  }

  protected save(): void {
    this.submitted.set(true);
    const e = this.errors();
    if (this.hasErrors()) {
      // Jump to the tab that holds the first problem
      if (!e.name && !e.module && !e.event) this.detailTab.set(e.conditions ? 'Conditions' : 'Actions');
      else this.detailTab.set('General');
      return;
    }
    const d = cloneRule(this.draft);
    d.name = d.name.trim();
    d.conditions = d.conditions.map((c) => ({ ...c, value: c.value.trim(), window: c.window.trim() }));
    const isNew = this.selectedId() === null;
    if (this.api) {
      const event = this.store.options()?.events.find((x) => x.label === d.event);
      if (event && d.event !== this.selected()?.event) d.eventType = event.category;
      this.store.save('event-rules', this.selectedId(), eventRuleToApi(d, this.store.options()), (saved) => {
        this.show(saved.id);
        this.toast.show(`${d.name} ${isNew ? 'created' : 'saved'}`);
      });
      return;
    }
    d.history = [{ time: this.now(), text: `Rule ${isNew ? 'created' : 'updated'} by ${USER}`, ok: true }, ...d.history];
    if (isNew) this.mine.update((list) => [d, ...list]);
    else this.mine.update((list) => list.map((r) => (r.id === d.id ? d : r)));
    this.select(d);
    this.toast.show(`${d.name} ${isNew ? 'created' : 'saved'}`);
  }

  protected cancel(): void {
    const s = this.selected();
    if (s) this.select(s);
    else {
      const first = this.rules()[0];
      if (first) this.select(first);
    }
  }

  protected runTest(): void {
    const s = this.selected();
    if (!s) return;
    if (this.api) {
      this.store.test('event-rules', s.id);
      return;
    }
    const ch = activeChannels(s);
    this.patch(s.id, { history: [{ time: this.now(), text: `Test run – ${ch.length} notification(s) sent (${ch.join(', ')})`, ok: true }, ...s.history] });
    this.draft.history = this.selected()!.history.map((h) => ({ ...h }));
    this.toast.show(`Test event fired for ${s.name}`);
  }

  protected successRate(r: EventRule): string {
    return r.executions7d ? pct(((r.executions7d - r.failures7d) / r.executions7d) * 100) : '–';
  }

  // ----- export / import -----
  protected exportCsv(): void {
    downloadCsv(
      'event-notification-rules',
      ['Rule ID', 'Rule Name', 'Event (Trigger)', 'Event Type', 'Module', 'Channels', 'Condition Summary', 'Status', 'Priority', ...(this.api ? CHANNELS.map((c) => `${c} Recipients`) : [])],
      this.filtered().map((r) => [
        r.no ?? r.id, r.name, r.event, r.eventType, r.module, activeChannels(r).join(' | '), conditionSummary(r.conditions), r.status, r.priority,
        ...(this.api ? CHANNELS.map((c) => names(r.actions[c].to).join(' | ')) : [])
      ])
    );
  }

  protected importCsv(event: Event): void {
    readFileInput(event, (text) => {
      const added: EventRule[] = [];
      for (const row of parseCsv(text)) {
        const name = row['rule name'] ?? '';
        const ev = row['event (trigger)'] || row['event'] || '';
        if (!name || !ev) continue;
        const r = blankRule(nextId([...this.rules(), ...added].map((x) => x.id), 'ER-', 3));
        const channels = parseChannels(row['channels'] ?? 'Email');
        CHANNELS.forEach((c) => (r.actions[c] = { on: channels.includes(c), to: !channels.includes(c) ? '' : this.api ? names(row[`${c.toLowerCase()} recipients`] ?? '').join(', ') : RECIPIENTS[c][0]! }));
        r.name = name;
        r.event = ev;
        r.module = row['module'] || MODULES[0]!;
        r.eventType = row['event type'] || r.eventType;
        r.priority = (['High', 'Medium', 'Low'] as Priority[]).find((p) => p === row['priority']) ?? 'Medium';
        r.status = 'Paused';
        r.conditions = row['condition summary'] ? [{ field: row['condition summary'], op: 'is', value: 'met', window: '' }] : [];
        if (this.api) r.conditions = conditionsFromText(row['condition summary'] ?? '') ?? r.conditions;
        r.description = 'Imported from CSV.';
        added.push(r);
      }
      if (this.api && added.length) {
        this.store.create('event-rules', added.map((r) => ({ name: r.name, body: eventRuleToApi(r, this.store.options()) })), (refused) =>
          this.toast.show(batchText(added.length, refused, 'rule(s) imported as paused')));
        return;
      }
      this.mine.update((list) => [...added, ...list]);
      this.toast.show(added.length ? `${added.length} rule(s) imported as paused` : 'No valid rows found (needs "Rule Name" and "Event (Trigger)" columns)');
    });
  }
}
