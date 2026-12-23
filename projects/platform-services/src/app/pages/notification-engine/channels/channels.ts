import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import {
  Bell, CalendarRange, CircleCheck, CircleX, Clock, Download, EllipsisVertical, LayoutGrid, Layers, List, LucideAngularModule, Pencil,
  Plus, Search, Send, Upload, X
} from 'lucide-angular';
import { CartesianChart, ChartSeries, ChartSlice, DonutChart, Kpi, MkKpis, MkPageHead, MkToast, RA_COLORS, Toast, dateTimeLabel, downloadCsv, nextId, num, pct } from '../../../kit';
import { batchText } from '../../../shared/platform-api';
import { CHANNELS, Channel, DELIVERY_LOGS, RECIPIENT_GROUPS } from '../common/notification-common.data';
import {
  CHANNEL_PAGE_TABS, NeChannels, NePager, NeTabs, matches, neCrumbs, pageSlice, parseChannels, parseCsv, readFileInput, statusPill, stripTags
} from '../common/notification-common';
import { NeDeliveryLogs } from '../common/delivery-logs';
import { ruleToApi, settingsFromApi, when } from '../notification-api';
import { NotificationStore, SUMMARY_DAYS } from '../notification-store';
import {
  CHANNEL_SETTINGS, ChannelSettings, DAILY_BY_CHANNEL, DAILY_LABELS, EVENTS, EXECUTIONS, HEADLINE, NotificationRule, RETRY_POLICIES, RULES,
  RuleStatus, SMS_PROVIDERS, TEMPLATE_PREVIEWS
} from './channels.data';

type PageTab = 'channels' | 'rules' | 'settings' | 'delivery' | 'reports';
type DetailTab = 'General' | 'Template' | 'Recipients' | 'Delivery';

interface RuleForm {
  name: string;
  event: string;
  channels: Channel[];
  template: string;
  recipients: string[];
  execution: string;
  retryPolicy: string;
  status: RuleStatus;
  description: string;
}

const seedActive = RULES.filter((r) => r.status === 'Active').length;

@Component({
  selector: 'sps-notification-channels',
  standalone: true,
  imports: [FormsModule, RouterLink, LucideAngularModule, MkPageHead, MkKpis, MkToast, CartesianChart, DonutChart, NeTabs, NePager, NeChannels, NeDeliveryLogs],
  templateUrl: './channels.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../common/notification-common.css', './channels.css']
})
export class ChannelsPage {
  private readonly toast = inject(Toast);
  protected readonly store = inject(NotificationStore);
  protected readonly api = this.store.api;

  protected readonly crumbs = neCrumbs('Email / SMS / In-App');
  protected readonly tabs = CHANNEL_PAGE_TABS;
  protected readonly icons = { Bell, Search, List, LayoutGrid, Pencil, EllipsisVertical, Plus, Download, Upload, X, CircleCheck };
  protected readonly channelList = CHANNELS;
  protected readonly executions = computed(() => (this.api ? (this.store.options()?.executions.map((e) => e.label) ?? []) : EXECUTIONS));
  protected readonly recipientGroups = computed(() => (this.api ? this.store.everyone() : RECIPIENT_GROUPS.map((g) => ({ value: g, label: g }))));
  protected readonly smsProviders = SMS_PROVIDERS;
  protected readonly detailTabs: DetailTab[] = ['General', 'Template', 'Recipients', 'Delivery'];
  protected readonly statusPill = statusPill;

  // ----- page state -----
  protected readonly tab = signal<PageTab>('channels');
  private readonly mine = signal<NotificationRule[]>(RULES.map((r) => ({ ...r, channels: [...r.channels], recipients: [...r.recipients] })));
  protected readonly rules = computed(() => (this.api ? this.store.rules() : this.mine()));
  protected readonly query = signal('');
  protected readonly channel = signal('All');
  protected readonly status = signal('All');
  protected readonly view = signal<'list' | 'grid'>('list');
  protected readonly page = signal(1);
  protected readonly size = signal(10);
  protected readonly selectedId = signal(RULES[0]?.id ?? '');
  protected readonly checked = signal<Set<string>>(new Set());
  protected readonly menuId = signal<string | null>(null);
  protected readonly confirmId = signal<string | null>(null);
  protected readonly detailTab = signal<DetailTab>('General');
  protected newRecipient = '';

  protected readonly filtered = computed(() =>
    this.rules().filter(
      (r) =>
        matches(this.query(), r.name, r.event, r.template) &&
        (this.channel() === 'All' || r.channels.includes(this.channel() as Channel)) &&
        (this.status() === 'All' || r.status === this.status())
    )
  );
  protected readonly rows = computed(() => pageSlice(this.filtered(), this.page(), this.size()));
  protected readonly selected = computed<NotificationRule | null>(() => this.rules().find((r) => r.id === this.selectedId()) ?? this.rules()[0] ?? null);
  protected readonly allChecked = computed(() => this.rows().length > 0 && this.rows().every((r) => this.checked().has(r.id)));
  protected readonly preview = computed(() => {
    const r = this.selected();
    if (this.api) {
      const t = this.store.templates().find((x) => x.code === r?.template);
      return t ? { subject: t.subject || t.name, body: stripTags(t.body) } : null;
    }
    return r ? (TEMPLATE_PREVIEWS[r.template] ?? { subject: r.name, body: r.description }) : null;
  });
  protected readonly ruleLogs = computed(() => {
    if (!this.api) return DELIVERY_LOGS.filter((l) => l.rule === this.selected()?.name);
    const read = this.store.ruleLogs();
    return read && read.id === this.selected()?.id ? read.rows : [];
  });

  protected readonly kpis = computed<Kpi[]>(() => {
    if (this.api) return this.serverKpis();
    const active = this.rules().filter((r) => r.status === 'Active').length;
    return [
      { label: 'Total Notifications', value: num(HEADLINE.total), icon: Send, tone: 'purple' },
      { label: 'Delivered', value: num(HEADLINE.delivered), suffix: `(${pct((HEADLINE.delivered / HEADLINE.total) * 100)})`, icon: CircleCheck, tone: 'green' },
      { label: 'Failed', value: num(HEADLINE.failed), suffix: `(${pct((HEADLINE.failed / HEADLINE.total) * 100)})`, icon: CircleX, tone: 'red' },
      { label: 'Scheduled', value: num(HEADLINE.scheduled), icon: Clock, tone: 'blue' },
      // The design's 28 includes rules not loaded here; adjust it by the changes made on this page
      { label: 'Active Rules', value: num(HEADLINE.activeRules - seedActive + active), icon: Layers, tone: 'purple' },
      { label: 'Templates', value: num(HEADLINE.templates), icon: CalendarRange, tone: 'purple' }
    ];
  });

  /** The last 30 days; a message that could not go out at all counts as failed, as in the delivery log */
  private serverKpis(): Kpi[] {
    const s = this.store.ruleSummary();
    const failed = s ? s.failed + s.skipped : 0;
    const show = (v: number | undefined) => (v === undefined ? '–' : num(v));
    const share = (v: number) => (s?.totalNotifications ? `(${pct((v / s.totalNotifications) * 100)})` : undefined);
    return [
      { label: 'Total Notifications', value: show(s?.totalNotifications), suffix: `(${SUMMARY_DAYS} days)`, icon: Send, tone: 'purple' },
      { label: 'Delivered', value: show(s?.delivered), suffix: share(s?.delivered ?? 0), icon: CircleCheck, tone: 'green' },
      { label: 'Failed', value: show(s ? failed : undefined), suffix: share(failed), icon: CircleX, tone: 'red' },
      { label: 'Scheduled', value: show(s?.scheduled), icon: Clock, tone: 'blue' },
      { label: 'Active Rules', value: show(s?.activeRules), icon: Layers, tone: 'purple' },
      { label: 'Templates', value: show(s?.templates), icon: CalendarRange, tone: 'purple' }
    ];
  }

  constructor() {
    if (!this.api) return;
    this.store.open('channels');
    // The settings form follows the server until it is edited
    effect(() => {
      const setup = this.store.setup();
      if (setup) untracked(() => { if (!this.settingsChanged()) this.showSettings(); });
    });
    effect(() => {
      const r = this.selected();
      if (r && this.detailTab() === 'Delivery') untracked(() => this.store.loadRuleLogs(r.id));
    });
  }

  // ----- tabs -----
  protected selectTab(key: string): void {
    this.tab.set(key as PageTab);
  }

  // ----- filters / selection -----
  protected setFilter(sig: 'query' | 'channel' | 'status', value: string): void {
    this[sig].set(value);
    this.page.set(1);
  }

  protected select(r: NotificationRule): void {
    this.selectedId.set(r.id);
    this.menuId.set(null);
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

  protected bulk(action: 'Active' | 'Inactive' | 'delete'): void {
    const ids = this.checked();
    if (this.api) {
      const rows = this.rules().filter((r) => ids.has(r.id));
      const done = (refused: string[]) => {
        this.toast.show(batchText(rows.length, refused, `rule(s) ${action === 'delete' ? 'deleted' : action === 'Active' ? 'activated' : 'deactivated'}`));
        this.checked.set(new Set());
      };
      if (action === 'delete') this.store.remove('notification-rules', rows, done);
      else this.store.setStatus('notification-rules', rows, action, done);
      return;
    }
    if (action === 'delete') this.mine.update((list) => list.filter((r) => !ids.has(r.id)));
    else this.mine.update((list) => list.map((r) => (ids.has(r.id) ? { ...r, status: action } : r)));
    this.toast.show(`${ids.size} rule(s) ${action === 'delete' ? 'deleted' : action === 'Active' ? 'activated' : 'deactivated'}`);
    this.checked.set(new Set());
    this.ensureSelection();
  }

  protected clearChecked(): void {
    this.checked.set(new Set());
  }

  protected setStatus(r: NotificationRule, status: RuleStatus): void {
    if (this.api) {
      this.menuId.set(null);
      this.store.setStatus('notification-rules', [r], status, () => this.toast.show(`${r.name} is now ${status}`));
      return;
    }
    this.mine.update((list) => list.map((x) => (x.id === r.id ? { ...x, status } : x)));
    this.menuId.set(null);
    this.toast.show(`${r.name} is now ${status}`);
  }

  protected duplicate(r: NotificationRule): void {
    if (this.api) {
      this.menuId.set(null);
      this.store.save('notification-rules', null, ruleToApi({ ...r, name: `${r.name} (Copy)`, status: 'Draft' }, this.store.options()), (saved) => {
        this.selectedId.set(saved.id);
        this.toast.show(`${r.name} duplicated as a draft`);
      });
      return;
    }
    const copy: NotificationRule = { ...r, id: this.newId(), name: `${r.name} (Copy)`, status: 'Draft', channels: [...r.channels], recipients: [...r.recipients] };
    this.mine.update((list) => [copy, ...list]);
    this.selectedId.set(copy.id);
    this.menuId.set(null);
    this.toast.show(`${r.name} duplicated as a draft`);
  }

  protected remove(id: string): void {
    const r = this.rules().find((x) => x.id === id);
    if (this.api) {
      this.confirmId.set(null);
      if (r) this.store.remove('notification-rules', [r], () => this.toast.show(`${r.name} deleted`));
      return;
    }
    this.mine.update((list) => list.filter((x) => x.id !== id));
    this.confirmId.set(null);
    this.ensureSelection();
    if (r) this.toast.show(`${r.name} deleted`);
  }

  private ensureSelection(): void {
    if (!this.selected()) this.selectedId.set(this.rules()[0]?.id ?? '');
  }

  private newId(): string {
    return nextId(this.rules().map((r) => r.id), 'NR-', 3);
  }

  // ----- recipients tab -----
  protected addRecipient(): void {
    const name = this.newRecipient.trim();
    const r = this.selected();
    if (!name || !r) return;
    if (r.recipients.includes(name)) {
      this.toast.show(`${name} is already a recipient`);
      return;
    }
    this.change(r, { recipients: [...r.recipients, name] });
    this.newRecipient = '';
  }

  protected removeRecipient(name: string): void {
    const r = this.selected();
    if (r) this.change(r, { recipients: r.recipients.filter((x) => x !== name) });
  }

  private change(r: NotificationRule, changes: Partial<NotificationRule>): void {
    if (this.api) this.store.save('notification-rules', r.id, ruleToApi({ ...r, ...changes }, this.store.options()), () => this.toast.show(`${r.name} updated`));
    else this.patch(r.id, changes);
  }

  private patch(id: string, changes: Partial<NotificationRule>): void {
    this.mine.update((list) => list.map((x) => (x.id === id ? { ...x, ...changes } : x)));
  }

  protected sendTest(): void {
    const r = this.selected();
    if (r && this.api) this.store.test('notification-rules', r.id);
    else if (r) this.toast.show(`Test notification for "${r.name}" sent via ${r.channels.join(', ')}`);
  }

  // ----- create / edit drawer -----
  protected readonly drawerOpen = signal(false);
  protected readonly editingId = signal<string | null>(null);
  protected readonly submitted = signal(false);
  protected form: RuleForm = this.blankForm();

  private blankForm(): RuleForm {
    return { name: '', event: '', channels: ['Email'], template: '', recipients: ['Assignee'], execution: EXECUTIONS[0]!, retryPolicy: RETRY_POLICIES[0]!, status: 'Active', description: '' };
  }

  protected openCreate(): void {
    this.form = this.blankForm();
    this.editingId.set(null);
    this.submitted.set(false);
    this.drawerOpen.set(true);
  }

  protected openEdit(r: NotificationRule): void {
    this.form = { name: r.name, event: r.event, channels: [...r.channels], template: r.template, recipients: [...r.recipients], execution: r.execution, retryPolicy: r.retryPolicy, status: r.status, description: r.description };
    this.editingId.set(r.id);
    this.submitted.set(false);
    this.menuId.set(null);
    this.drawerOpen.set(true);
  }

  /** The choices of the form; what a rule already has stays a choice */
  protected events(): string[] {
    const list = this.api ? (this.store.options()?.events.map((e) => e.label) ?? []) : EVENTS;
    return this.form.event && !list.includes(this.form.event) ? [this.form.event, ...list] : list;
  }

  protected retryPolicies(): string[] {
    const list = this.api ? (this.store.options()?.retryPolicies ?? []) : RETRY_POLICIES;
    return this.form.retryPolicy && !list.includes(this.form.retryPolicy) ? [this.form.retryPolicy, ...list] : list;
  }

  protected formRecipients(): { value: string; label: string }[] {
    if (!this.api) return this.recipientGroups();
    const o = this.store.options();
    const list = [...(o?.groups ?? []), ...(o?.roles ?? [])];
    return [...new Set([...list, ...this.form.recipients])].map((value) => ({ value, label: this.recipientGroups().find((p) => p.value === value)?.label ?? value }));
  }

  protected toggleFormChannel(c: Channel, on: boolean): void {
    this.form.channels = on ? CHANNELS.filter((x) => x === c || this.form.channels.includes(x)) : this.form.channels.filter((x) => x !== c);
  }

  protected toggleFormRecipient(name: string, on: boolean): void {
    this.form.recipients = on ? [...this.form.recipients, name] : this.form.recipients.filter((x) => x !== name);
  }

  protected formValid(): boolean {
    const f = this.form;
    return !!f.name.trim() && !!f.event && !!f.template.trim() && f.channels.length > 0 && f.recipients.length > 0;
  }

  protected saveRule(): void {
    this.submitted.set(true);
    if (!this.formValid()) return;
    const f = this.form;
    const data = { ...f, name: f.name.trim(), template: f.template.trim(), description: f.description.trim() };
    const id = this.editingId();
    if (this.api) {
      this.store.save('notification-rules', id, ruleToApi(data, this.store.options()), (saved) => {
        this.selectedId.set(saved.id);
        this.drawerOpen.set(false);
        this.toast.show(`${data.name} ${id ? 'updated' : 'created'}`);
      });
      return;
    }
    if (id) {
      this.patch(id, data);
      this.toast.show(`${data.name} updated`);
    } else {
      const rule: NotificationRule = { ...data, id: this.newId(), lastExecuted: '–' };
      this.mine.update((list) => [rule, ...list]);
      this.selectedId.set(rule.id);
      this.toast.show(`${data.name} created`);
    }
    this.drawerOpen.set(false);
  }

  // ----- export / import -----
  protected exportCsv(): void {
    downloadCsv(
      'notification-rules',
      ['Rule Name', 'Event', 'Channels', 'Template', 'Status', 'Last Executed', 'Recipients'],
      this.filtered().map((r) => [r.name, r.event, r.channels.join(' | '), r.template, r.status, r.lastExecuted, r.recipients.join(' | ')])
    );
  }

  protected importCsv(event: Event): void {
    readFileInput(event, (text) => {
      const added: NotificationRule[] = [];
      for (const row of parseCsv(text)) {
        const name = row['rule name'] ?? '';
        const channels = parseChannels(row['channels'] ?? '');
        if (!name || !channels.length) continue;
        const status = (['Active', 'Draft', 'Inactive'] as RuleStatus[]).find((s) => s === row['status']) ?? 'Draft';
        added.push({
          id: nextId([...this.rules(), ...added].map((r) => r.id), 'NR-', 3), name, event: row['event'] || 'Custom Event', channels,
          template: row['template'] || '–', status, lastExecuted: '–', recipients: (row['recipients'] || 'Assignee').split('|').map((x) => x.trim()),
          execution: EXECUTIONS[0]!, retryPolicy: RETRY_POLICIES[0]!, description: 'Imported from CSV.'
        });
      }
      if (this.api) {
        const bodies = added.map((r) => ({ name: r.name, body: ruleToApi({ ...r, template: r.template === '–' ? '' : r.template }, this.store.options()) }));
        if (!bodies.length) this.toast.show('No valid rows found (needs "Rule Name" and "Channels" columns)');
        else this.store.create('notification-rules', bodies, (refused) => this.toast.show(batchText(bodies.length, refused, 'rule(s) imported')));
        return;
      }
      this.mine.update((list) => [...added, ...list]);
      this.toast.show(added.length ? `${added.length} rule(s) imported` : 'No valid rows found (needs "Rule Name" and "Channels" columns)');
    });
  }

  // ----- Notification Rules tab -----
  protected toggleActive(r: NotificationRule, on: boolean): void {
    if (this.api) {
      this.store.setStatus('notification-rules', [r], on ? 'Active' : 'Inactive', () => this.toast.show(`${r.name} ${on ? 'activated' : 'deactivated'}`));
      return;
    }
    this.patch(r.id, { status: on ? 'Active' : 'Inactive' });
    this.toast.show(`${r.name} ${on ? 'activated' : 'deactivated'}`);
  }

  protected openRule(r: NotificationRule): void {
    this.selectedId.set(r.id);
    this.tab.set('channels');
  }

  protected moduleOf(r: NotificationRule): string {
    return this.api ? r.module || '–' : (r.event.split(' – ')[0] ?? r.event);
  }

  // ----- Channels & Settings tab -----
  protected settings: ChannelSettings = { ...CHANNEL_SETTINGS };
  private savedSettings: ChannelSettings = { ...CHANNEL_SETTINGS };
  protected readonly settingsSubmitted = signal(false);
  protected readonly lastSaved = signal(`${new Date().toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' })}, 08:15`);

  private settingsChanged(): boolean {
    return this.api && JSON.stringify(this.settings) !== JSON.stringify(this.savedSettings);
  }

  /** Puts the server's settings on the form */
  private showSettings(): void {
    const setup = this.store.setup();
    if (!setup) return;
    this.savedSettings = settingsFromApi(setup);
    this.settings = { ...this.savedSettings };
    this.lastSaved.set(setup.saved ? `${when(setup.updatedAt)}${setup.updatedBy ? ` by ${setup.updatedBy}` : ''}` : 'never – these are the standard settings');
  }

  protected settingsErrors(): string[] {
    const s = this.settings;
    const e: string[] = [];
    if (this.api) {
      // Host, port and provider are the server's; an empty sender means the server's own
      if (s.senderEmail.trim() && !/^[^@\s]+@[^@\s]+\.[^@\s]+$/.test(s.senderEmail.trim())) e.push('senderEmail');
      if (s.retentionDays !== null && s.retentionDays < 1) e.push('retentionDays');
      return e;
    }
    if (s.emailEnabled && !s.smtpHost.trim()) e.push('smtpHost');
    if (s.emailEnabled && !(s.smtpPort && s.smtpPort > 0)) e.push('smtpPort');
    if (s.emailEnabled && !/^[^@\s]+@[^@\s]+\.[^@\s]+$/.test(s.senderEmail)) e.push('senderEmail');
    if (s.smsEnabled && !s.smsSenderId.trim()) e.push('smsSenderId');
    if (s.inAppEnabled && !(s.retentionDays && s.retentionDays > 0)) e.push('retentionDays');
    return e;
  }

  protected hasError(field: string): boolean {
    return this.settingsSubmitted() && this.settingsErrors().includes(field);
  }

  protected saveSettings(): void {
    this.settingsSubmitted.set(true);
    if (this.settingsErrors().length) {
      this.toast.show('Please fix the highlighted fields');
      return;
    }
    if (this.api) {
      this.store.saveSettings(this.settings, () => {
        this.showSettings();
        this.settingsSubmitted.set(false);
        this.toast.show('Channel settings saved');
      });
      return;
    }
    this.savedSettings = { ...this.settings };
    this.lastSaved.set(dateTimeLabel());
    this.settingsSubmitted.set(false);
    this.toast.show('Channel settings saved');
  }

  protected cancelSettings(): void {
    this.settings = { ...this.savedSettings };
    this.settingsSubmitted.set(false);
  }

  protected testChannel(c: Channel): void {
    if (this.api) this.store.testChannel(c);
    else this.toast.show(`Test ${c} message sent`);
  }

  // ----- Reports tab -----
  protected readonly dailyLabels = computed(() =>
    this.api ? (this.store.daily()?.days.map((d) => new Date(`${d}T00:00:00`).toLocaleDateString('en-GB', { day: '2-digit', month: 'short' })) ?? []) : DAILY_LABELS);
  private readonly byChannel = computed<Record<Channel, number[]>>(() => (this.api ? (this.store.daily()?.channels ?? { Email: [], SMS: [], 'In-App': [] }) : DAILY_BY_CHANNEL));
  protected readonly dailySeries = computed<ChartSeries[]>(() => [
    { name: 'Email', values: this.byChannel().Email, color: RA_COLORS.purple, type: 'bar' },
    { name: 'SMS', values: this.byChannel().SMS, color: RA_COLORS.blue, type: 'bar' },
    { name: 'In-App', values: this.byChannel()['In-App'], color: RA_COLORS.orange, type: 'bar' }
  ]);
  protected readonly mixSlices = computed<ChartSlice[]>(() => CHANNELS.map((c, i) => ({
    name: c, value: this.byChannel()[c].reduce((a, b) => a + b, 0), color: [RA_COLORS.purple, RA_COLORS.blue, RA_COLORS.orange][i]!
  })));
  protected readonly statusSlices = computed<ChartSlice[]>(() => {
    const s = this.store.daily()?.statuses ?? {};
    const of = (...names: string[]) => names.reduce((sum, n) => sum + (s[n] ?? 0), 0);
    const slices = [
      { name: 'Delivered', value: this.api ? of('Sent') : HEADLINE.delivered, color: RA_COLORS.green },
      { name: 'Failed', value: this.api ? of('Failed', 'Skipped') : HEADLINE.failed, color: RA_COLORS.red }
    ];
    return this.api ? [...slices, { name: 'Pending', value: of('Held', 'Queued', 'Retrying'), color: RA_COLORS.orange }] : slices;
  });
  /** Rules per channel, by status (derived from the rule list) */
  protected readonly coverage = computed(() =>
    CHANNELS.map((c) => {
      const list = this.rules().filter((r) => r.channels.includes(c));
      return { channel: c, total: list.length, active: list.filter((r) => r.status === 'Active').length, draft: list.filter((r) => r.status === 'Draft').length };
    })
  );
  protected readonly successRate = computed(() => {
    if (!this.api) return pct((HEADLINE.delivered / HEADLINE.total) * 100);
    const total = this.statusSlices().reduce((sum, s) => sum + s.value, 0);
    return total ? pct((this.statusSlices()[0]!.value / total) * 100) : '–';
  });
}
