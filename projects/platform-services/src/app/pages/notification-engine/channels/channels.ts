import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import {
  Bell, CalendarRange, CircleCheck, CircleX, Clock, Download, EllipsisVertical, LayoutGrid, Layers, List, LucideAngularModule, Pencil,
  Plus, Search, Send, Upload, X
} from 'lucide-angular';
import { CartesianChart, ChartSeries, ChartSlice, DonutChart, Kpi, MkKpis, MkPageHead, MkToast, RA_COLORS, Toast, dateTimeLabel, downloadCsv, nextId, num, pct } from '../../../kit';
import { CHANNELS, Channel, DELIVERY_LOGS, RECIPIENT_GROUPS } from '../common/notification-common.data';
import {
  CHANNEL_PAGE_TABS, NeChannels, NePager, NeTabs, matches, neCrumbs, pageSlice, parseChannels, parseCsv, readFileInput, statusPill
} from '../common/notification-common';
import { NeDeliveryLogs } from '../common/delivery-logs';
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

  protected readonly crumbs = neCrumbs('Email / SMS / In-App');
  protected readonly tabs = CHANNEL_PAGE_TABS;
  protected readonly icons = { Bell, Search, List, LayoutGrid, Pencil, EllipsisVertical, Plus, Download, Upload, X, CircleCheck };
  protected readonly channelList = CHANNELS;
  protected readonly events = EVENTS;
  protected readonly executions = EXECUTIONS;
  protected readonly retryPolicies = RETRY_POLICIES;
  protected readonly recipientGroups = RECIPIENT_GROUPS;
  protected readonly smsProviders = SMS_PROVIDERS;
  protected readonly detailTabs: DetailTab[] = ['General', 'Template', 'Recipients', 'Delivery'];
  protected readonly statusPill = statusPill;

  // ----- page state -----
  protected readonly tab = signal<PageTab>('channels');
  protected readonly rules = signal<NotificationRule[]>(RULES.map((r) => ({ ...r, channels: [...r.channels], recipients: [...r.recipients] })));
  protected readonly query = signal('');
  protected readonly channel = signal('All');
  protected readonly status = signal('All');
  protected readonly view = signal<'list' | 'grid'>('list');
  protected readonly page = signal(1);
  protected readonly size = signal(10);
  protected readonly selectedId = signal(RULES[0]!.id);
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
  protected readonly selected = computed(() => this.rules().find((r) => r.id === this.selectedId()) ?? null);
  protected readonly allChecked = computed(() => this.rows().length > 0 && this.rows().every((r) => this.checked().has(r.id)));
  protected readonly preview = computed(() => {
    const r = this.selected();
    return r ? (TEMPLATE_PREVIEWS[r.template] ?? { subject: r.name, body: r.description }) : null;
  });
  protected readonly ruleLogs = computed(() => DELIVERY_LOGS.filter((l) => l.rule === this.selected()?.name));

  protected readonly kpis = computed<Kpi[]>(() => {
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
    if (action === 'delete') this.rules.update((list) => list.filter((r) => !ids.has(r.id)));
    else this.rules.update((list) => list.map((r) => (ids.has(r.id) ? { ...r, status: action } : r)));
    this.toast.show(`${ids.size} rule(s) ${action === 'delete' ? 'deleted' : action === 'Active' ? 'activated' : 'deactivated'}`);
    this.checked.set(new Set());
    this.ensureSelection();
  }

  protected clearChecked(): void {
    this.checked.set(new Set());
  }

  protected setStatus(r: NotificationRule, status: RuleStatus): void {
    this.rules.update((list) => list.map((x) => (x.id === r.id ? { ...x, status } : x)));
    this.menuId.set(null);
    this.toast.show(`${r.name} is now ${status}`);
  }

  protected duplicate(r: NotificationRule): void {
    const copy: NotificationRule = { ...r, id: this.newId(), name: `${r.name} (Copy)`, status: 'Draft', channels: [...r.channels], recipients: [...r.recipients] };
    this.rules.update((list) => [copy, ...list]);
    this.selectedId.set(copy.id);
    this.menuId.set(null);
    this.toast.show(`${r.name} duplicated as a draft`);
  }

  protected remove(id: string): void {
    const r = this.rules().find((x) => x.id === id);
    this.rules.update((list) => list.filter((x) => x.id !== id));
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
    this.patch(r.id, { recipients: [...r.recipients, name] });
    this.newRecipient = '';
  }

  protected removeRecipient(name: string): void {
    const r = this.selected();
    if (r) this.patch(r.id, { recipients: r.recipients.filter((x) => x !== name) });
  }

  private patch(id: string, changes: Partial<NotificationRule>): void {
    this.rules.update((list) => list.map((x) => (x.id === id ? { ...x, ...changes } : x)));
  }

  protected sendTest(): void {
    const r = this.selected();
    if (r) this.toast.show(`Test notification for "${r.name}" sent via ${r.channels.join(', ')}`);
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
    if (id) {
      this.patch(id, data);
      this.toast.show(`${data.name} updated`);
    } else {
      const rule: NotificationRule = { ...data, id: this.newId(), lastExecuted: '–' };
      this.rules.update((list) => [rule, ...list]);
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
      this.rules.update((list) => [...added, ...list]);
      this.toast.show(added.length ? `${added.length} rule(s) imported` : 'No valid rows found (needs "Rule Name" and "Channels" columns)');
    });
  }

  // ----- Notification Rules tab -----
  protected toggleActive(r: NotificationRule, on: boolean): void {
    this.patch(r.id, { status: on ? 'Active' : 'Inactive' });
    this.toast.show(`${r.name} ${on ? 'activated' : 'deactivated'}`);
  }

  protected openRule(r: NotificationRule): void {
    this.selectedId.set(r.id);
    this.tab.set('channels');
  }

  protected moduleOf(r: NotificationRule): string {
    return r.event.split(' – ')[0] ?? r.event;
  }

  // ----- Channels & Settings tab -----
  protected settings: ChannelSettings = { ...CHANNEL_SETTINGS };
  private savedSettings: ChannelSettings = { ...CHANNEL_SETTINGS };
  protected readonly settingsSubmitted = signal(false);
  protected readonly lastSaved = signal(`${new Date().toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' })}, 08:15`);

  protected settingsErrors(): string[] {
    const s = this.settings;
    const e: string[] = [];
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
    this.toast.show(`Test ${c} message sent`);
  }

  // ----- Reports tab -----
  protected readonly dailyLabels = DAILY_LABELS;
  protected readonly dailySeries: ChartSeries[] = [
    { name: 'Email', values: DAILY_BY_CHANNEL.Email, color: RA_COLORS.purple, type: 'bar' },
    { name: 'SMS', values: DAILY_BY_CHANNEL.SMS, color: RA_COLORS.blue, type: 'bar' },
    { name: 'In-App', values: DAILY_BY_CHANNEL['In-App'], color: RA_COLORS.orange, type: 'bar' }
  ];
  protected readonly mixSlices: ChartSlice[] = CHANNELS.map((c, i) => ({
    name: c, value: DAILY_BY_CHANNEL[c].reduce((a, b) => a + b, 0), color: [RA_COLORS.purple, RA_COLORS.blue, RA_COLORS.orange][i]!
  }));
  protected readonly statusSlices: ChartSlice[] = [
    { name: 'Delivered', value: HEADLINE.delivered, color: RA_COLORS.green },
    { name: 'Failed', value: HEADLINE.failed, color: RA_COLORS.red }
  ];
  /** Rules per channel, by status (derived from the rule list) */
  protected readonly coverage = computed(() =>
    CHANNELS.map((c) => {
      const list = this.rules().filter((r) => r.channels.includes(c));
      return { channel: c, total: list.length, active: list.filter((r) => r.status === 'Active').length, draft: list.filter((r) => r.status === 'Draft').length };
    })
  );
  protected readonly successRate = pct((HEADLINE.delivered / HEADLINE.total) * 100);
}
