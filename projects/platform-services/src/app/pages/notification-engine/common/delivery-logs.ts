import { Component, OnDestroy, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DateScopeService } from 'shared-ui';
import { Download, LucideAngularModule, RotateCcw, Search } from 'lucide-angular';
import { Toast, dateTimeLabel, downloadCsv, num, pct } from '../../../kit';
import { CHANNELS, DELIVERY_LOGS, DeliveryLog } from './notification-common.data';
import { NeChannels, NePager, matches, pageSlice, statusPill } from './notification-common';
import { NotificationStore } from '../notification-store';

/** Delivery log table used by the "Delivery & Logs" / "Delivery Logs" tabs */
@Component({
  selector: 'ne-delivery-logs',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, NeChannels, NePager],
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', './notification-common.css'],
  templateUrl: './delivery-logs.html'
})
export class NeDeliveryLogs implements OnDestroy {
  protected readonly store = inject(NotificationStore);
  private readonly toast = inject(Toast);
  /** Date range chosen in the header (by send time) */
  private readonly dateScope = inject(DateScopeService);
  /** Optional rule name to start filtered on */
  readonly rule = input('');

  protected readonly Search = Search;
  protected readonly Download = Download;
  protected readonly RotateCcw = RotateCcw;
  protected readonly channels = CHANNELS;
  protected readonly statusPill = statusPill;

  private readonly mine = signal<DeliveryLog[]>(DELIVERY_LOGS.map((l) => ({ ...l })));
  protected readonly logs = computed(() => (this.store.api ? this.store.logs() : this.mine()));
  /** Logs sent in the header date range */
  protected readonly scoped = computed(() => this.dateScope.filter(this.logs(), (l) => l.at ?? l.time));
  protected readonly query = signal('');
  protected readonly channel = signal('All');
  protected readonly status = signal('All');
  protected readonly page = signal(1);
  protected readonly size = signal(10);

  constructor() {
    // New header date range: back to page 1 (and that range's log from the server)
    effect(() => {
      this.dateScope.value();
      untracked(() => {
        this.page.set(1);
        this.store.openTab('logs');
      });
    });
  }

  ngOnDestroy(): void {
    this.store.openTab(null);
  }

  protected readonly filtered = computed(() =>
    this.scoped().filter(
      (l) =>
        matches(this.query() || this.rule(), l.rule, l.recipient, l.no ?? l.id, l.detail) &&
        (this.channel() === 'All' || l.channel === this.channel()) &&
        (this.status() === 'All' || l.status === this.status())
    )
  );
  protected readonly rows = computed(() => pageSlice(this.filtered(), this.page(), this.size()));

  protected readonly delivered = computed(() => this.scoped().filter((l) => l.status === 'Delivered').length);
  protected readonly failed = computed(() => this.scoped().filter((l) => l.status === 'Failed').length);
  protected readonly pending = computed(() => this.scoped().filter((l) => l.status === 'Pending').length);
  protected readonly rate = computed(() => this.store.api && !this.scoped().length ? '–' : pct((this.delivered() / Math.max(1, this.scoped().length)) * 100));
  protected readonly num = num;

  protected setFilter(sig: 'query' | 'channel' | 'status', value: string): void {
    this[sig].set(value);
    this.page.set(1);
  }

  /** What can be done about a message: send it again, or a held one now */
  protected again(l: DeliveryLog): 'Retry' | 'Send now' | null {
    return this.store.api ? l.again ?? null : l.status !== 'Delivered' ? 'Retry' : null;
  }

  protected retry(log: DeliveryLog): void {
    if (this.store.api) {
      this.store.resend(log, () => this.toast.show(`${log.no} is on its way to ${log.recipient}`));
      return;
    }
    this.mine.update((list) =>
      list.map((l): DeliveryLog => (l.id === log.id ? { ...l, status: 'Delivered', attempts: l.attempts + 1, time: dateTimeLabel().replace(',', ''), detail: 'Resent manually – delivered' } : l))
    );
    this.toast.show(`${log.id} resent to ${log.recipient}`);
  }

  protected exportCsv(): void {
    downloadCsv(
      'notification-delivery-logs',
      ['Log ID', 'Time', 'Rule', 'Channel', 'Recipient', 'Status', 'Attempts', 'Detail'],
      this.filtered().map((l) => [l.no ?? l.id, l.time, l.rule, l.channel, l.recipient, l.status, l.attempts, l.detail])
    );
  }
}
