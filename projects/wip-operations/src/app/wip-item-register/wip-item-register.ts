import { SiteScopeService } from 'shared-ui';
import { Component, DestroyRef, HostListener, computed, signal, inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { forkJoin } from 'rxjs';
import { FormsModule } from '@angular/forms';
import {
  LucideAngularModule,
  Boxes,
  CircleAlert,
  Clock,
  Eye,
  Info,
  Link2Off,
  MapPin,
  QrCode,
  RotateCcw,
  Search,
  ShieldCheck,
  Timer,
  Truck,
  X,
  Pencil,
  History,
  ArrowRightLeft,
  Check,
} from 'lucide-angular';
import { AuthService } from 'shared-ui';
import { DataSource, QualityStatus, WipItemRef, WipItemStatus, jobTitle } from '../shared/wip-reference.data';
import { LiveCarrier, WipApiService, WipItemEdit, WipItemEvent, WipItemSummary, localIso } from '../shared/wip-api.service';

/** WIP / quality statuses that the API only accepts with a reason */
const NEEDS_REASON = ['On Hold', 'Scrapped', 'Quarantine', 'Failed'];
import { wipJobSite } from '../shared/wip-site';

type Tone = 'green' | 'amber' | 'red' | 'blue' | 'purple' | 'grey';

const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];

/** Which module owns which kind of record (shown in the ownership table). */
const OWNERSHIP: { entity: string; example: string; kind: string; owner: string; wip: boolean }[] = [
  { entity: 'CNC machine', example: 'CNC-00123', kind: 'Fixed asset', owner: 'Assets', wip: false },
  { entity: 'Reusable trolley', example: 'AST-0017', kind: 'Asset (carrier)', owner: 'Assets', wip: false },
  { entity: 'BLE tracker', example: 'TAG-0017 on AST-0017', kind: 'Tracking device', owner: 'IoT & Tracking', wip: false },
  { entity: 'Component stock', example: 'IC-MCU-32, CAP-0402-100N', kind: 'Inventory item', owner: 'Inventory', wip: false },
  { entity: 'PCB under assembly', example: 'WIP-B27-0061', kind: 'WIP item / unit', owner: 'WIP / Operations', wip: true },
  { entity: 'Completed PCB', example: 'PCB-CTRL-220, batch B27', kind: 'Finished goods', owner: 'Inventory / ERP', wip: false },
  { entity: 'Job Order', example: 'JO-000785', kind: 'Operational transaction', owner: 'WIP / Operations', wip: true },
];

@Component({
  selector: 'app-wip-item-register',
  standalone: true,
  imports: [FormsModule, LucideAngularModule],
  templateUrl: './wip-item-register.html',
  styleUrls: ['../job-templates/job-master.css', '../job-orders/job-order-page.css', './wip-item-register.css', '../shared/wip-purple-theme.css'],
})
export class WipItemRegister {
  private readonly siteScope = inject(SiteScopeService);
  private readonly api = inject(WipApiService);
  private readonly auth = inject(AuthService);
  private readonly destroyRef = inject(DestroyRef);
  readonly icons = { ArrowRightLeft, Boxes, Check, CircleAlert, Clock, Eye, History, Info, Link2Off, MapPin, Pencil, QrCode, RotateCcw, Search, ShieldCheck, Timer, Truck, X };
  readonly ownership = OWNERSHIP;
  /** Status / quality filter options from GET /api/wip-items/options */
  readonly statuses = signal<string[]>([]);
  readonly qualities = signal<string[]>([]);
  readonly linkMethods = signal<string[]>([]);

  /** Drawer actions: edit (PUT), status (PATCH), transfer (POST /wip-links/transfer), history (GET /{id}/history) */
  readonly edit = signal<WipItemEdit | null>(null);
  readonly statusDraft = signal<{ wipStatus: string; qualityStatus: string; reason: string } | null>(null);
  readonly transferDraft = signal<{ toCarrierId: string; linkMethod: string; remarks: string } | null>(null);
  readonly history = signal<WipItemEvent[]>([]);
  readonly historyLoading = signal(false);
  readonly historyError = signal('');

  /** Register rows from GET /api/wip-items */
  readonly items = signal<WipItemRef[]>([]);
  /** Counts from GET /api/wip-items/summary (null until loaded) */
  private readonly summary = signal<WipItemSummary | null>(null);
  /** Carriers (with their trackers) from GET /api/live-wip/carriers */
  private readonly carriers = signal<LiveCarrier[]>([]);
  readonly loading = signal(true);
  readonly error = signal('');
  readonly busy = signal(false);

  /** Job orders that have WIP items, for the Job Order filter */
  readonly jobs = computed(() => [...new Set(this.items().map((i) => i.jobCode).filter(Boolean))].sort().map((code) => ({ code })));

  readonly search = signal('');
  readonly fStatus = signal('');
  readonly fQuality = signal('');
  readonly fJob = signal('');
  readonly fStation = signal('');
  readonly fPriority = signal('');
  readonly showInfo = signal(true);
  readonly openId = signal<string | null>(null);
  readonly toast = signal('');
  private toastTimer?: ReturnType<typeof setTimeout>;

  readonly stations = computed(() => [...new Set(this.items().map((i) => i.station))]);

  readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    return this.items().filter((i) => {
      const site = wipJobSite(i.jobCode);
      if (site && !this.siteScope.matches(site)) return false;
      if (this.fStatus() && i.status !== this.fStatus()) return false;
      if (this.fQuality() && i.quality !== this.fQuality()) return false;
      if (this.fJob() && i.jobCode !== this.fJob()) return false;
      if (this.fStation() && i.station !== this.fStation()) return false;
      if (this.fPriority() && i.priority !== this.fPriority()) return false;
      if (!q) return true;
      const tracker = this.carrierOf(i.carrier)?.trackerId ?? '';
      return [i.id, i.productCode, i.description, i.serial, i.batch, i.barcode, i.rfidEpc, i.jobCode, i.carrier, tracker, i.mesRef]
        .some((v) => v.toLowerCase().includes(q));
    });
  });

  readonly kpis = computed(() => {
    const sum = this.summary();
    if (sum) return { total: sum.total, active: sum.active, onCarrier: sum.onCarriers, dwell: sum.dwellExceeded, quality: sum.qualityHold };
    const all = this.items();
    const active = all.filter((i) => i.status !== 'Completed' && i.status !== 'Scrapped');
    return {
      total: all.length,
      active: active.length,
      onCarrier: active.filter((i) => !!i.carrier).length,
      dwell: active.filter((i) => i.dwellExceeded).length,
      quality: all.filter((i) => i.quality === 'Failed' || i.quality === 'Quarantine' || i.quality === 'Rework').length,
    };
  });

  readonly open = computed(() => this.items().find((i) => i.id === this.openId()) ?? null);

  constructor() {
    this.api.itemOptions().pipe(takeUntilDestroyed()).subscribe({
      next: (o) => {
        this.statuses.set(o.statuses ?? []);
        this.qualities.set(o.qualityStatuses ?? []);
        this.linkMethods.set(o.linkMethods ?? []);
      },
      error: () => undefined,
    });
    this.load();
  }

  /** Loads the register, its counts and the carriers (for tracker IDs). */
  load(): void {
    this.loading.set(true);
    this.error.set('');
    forkJoin({ items: this.api.items(), summary: this.api.itemSummary(), carriers: this.api.carriers() })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: ({ items, summary, carriers }) => {
          this.items.set(items);
          this.summary.set(summary);
          this.carriers.set(carriers);
          this.loading.set(false);
        },
        error: (err) => {
          this.items.set([]);
          this.summary.set(null);
          this.error.set(this.auth.errorMessage(err, 'Could not load WIP items. Check that the WIP service is running.'));
          this.loading.set(false);
        },
      });
  }

  @HostListener('document:keydown.escape')
  onEsc(): void {
    this.openId.set(null);
  }

  resetFilters(): void {
    this.search.set('');
    this.fStatus.set('');
    this.fQuality.set('');
    this.fJob.set('');
    this.fStation.set('');
    this.fPriority.set('');
  }

  view(i: WipItemRef): void {
    this.openId.set(i.id);
    this.edit.set(null);
    this.statusDraft.set(null);
    this.transferDraft.set(null);
    this.loadHistory(i);
  }

  close(): void {
    this.openId.set(null);
    this.edit.set(null);
    this.statusDraft.set(null);
    this.transferDraft.set(null);
  }

  /* ---------- Drawer actions ---------- */

  private loadHistory(i: WipItemRef): void {
    this.history.set([]);
    this.historyError.set('');
    this.historyLoading.set(true);
    this.api.itemHistory(i).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (events) => {
        this.history.set([...events].reverse());
        this.historyLoading.set(false);
      },
      error: (err) => {
        this.historyLoading.set(false);
        this.historyError.set(this.auth.errorMessage(err, `Could not load the history of ${i.id}.`));
      },
    });
  }

  startEdit(i: WipItemRef): void {
    this.edit.set({
      productCode: i.productCode, description: i.description, serial: i.serial, batch: i.batch, qty: i.qty, uom: i.uom,
      barcode: i.barcode, rfidEpc: i.rfidEpc, priority: i.priority, mesRef: i.mesRef,
    });
  }

  patchEdit(change: Partial<WipItemEdit>): void {
    this.edit.update((e) => (e ? { ...e, ...change } : e));
  }

  saveEdit(i: WipItemRef): void {
    const e = this.edit();
    if (!e || this.busy()) return;
    this.busy.set(true);
    this.api.updateItem(i, e).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: () => {
        this.busy.set(false);
        this.edit.set(null);
        this.flash(`${i.id} saved.`);
        this.load();
      },
      error: (err) => {
        this.busy.set(false);
        this.flash(this.auth.errorMessage(err, `Could not save ${i.id}.`));
      },
    });
  }

  startStatus(i: WipItemRef): void {
    this.statusDraft.set({ wipStatus: i.status, qualityStatus: i.quality, reason: '' });
  }

  patchStatus(change: Partial<{ wipStatus: string; qualityStatus: string; reason: string }>): void {
    this.statusDraft.update((s) => (s ? { ...s, ...change } : s));
  }

  needsReason(): boolean {
    const s = this.statusDraft();
    return !!s && (NEEDS_REASON.includes(s.wipStatus) || NEEDS_REASON.includes(s.qualityStatus));
  }

  saveStatus(i: WipItemRef): void {
    const s = this.statusDraft();
    if (!s || this.busy()) return;
    const wip = s.wipStatus !== i.status ? s.wipStatus : null;
    const quality = s.qualityStatus !== i.quality ? s.qualityStatus : null;
    if (!wip && !quality) return this.flash('Choose a new WIP status or quality status.');
    if (this.needsReason() && !s.reason.trim()) return this.flash('Give a reason for this status.');
    this.busy.set(true);
    this.api.setItemStatus(i, wip, quality, s.reason.trim() || null).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (saved) => {
        this.busy.set(false);
        this.statusDraft.set(null);
        this.flash(`${i.id} is now ${saved.status} / ${saved.quality}.`);
        this.load();
        this.loadHistory(i);
      },
      error: (err) => {
        this.busy.set(false);
        this.flash(this.auth.errorMessage(err, `Could not change the status of ${i.id}.`));
      },
    });
  }

  startTransfer(): void {
    this.transferDraft.set({ toCarrierId: '', linkMethod: this.linkMethods()[0] ?? '', remarks: '' });
  }

  patchTransfer(change: Partial<{ toCarrierId: string; linkMethod: string; remarks: string }>): void {
    this.transferDraft.update((t) => (t ? { ...t, ...change } : t));
  }

  /** Moves the item to another carrier; it then inherits that carrier's location. */
  saveTransfer(i: WipItemRef): void {
    const t = this.transferDraft();
    if (!t || this.busy()) return;
    const to = t.toCarrierId.trim();
    if (!to) return this.flash('Enter the target carrier ID.');
    this.busy.set(true);
    this.api.transfer(i, to, t.linkMethod || null, t.remarks.trim()).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: () => {
        this.busy.set(false);
        this.transferDraft.set(null);
        this.flash(`${i.id} moved to ${to}.`);
        this.load();
        this.loadHistory(i);
      },
      error: (err) => {
        this.busy.set(false);
        this.flash(this.auth.errorMessage(err, `Could not move ${i.id} to ${to}.`));
      },
    });
  }

  eventTime(iso: string): string {
    return this.fmt(localIso(iso));
  }

  historyMeta(h: WipItemEvent): string {
    const parts = [h.stageName, h.stationId, h.carrierId, h.result, h.operator ? `by ${h.operator}` : null].filter((x): x is string => !!x);
    return parts.join(' · ') + (h.remarks ? ` – ${h.remarks}` : '');
  }

  /** Unlink from the carrier: the item keeps its last confirmed location until a new valid location event arrives. */
  unlink(i: WipItemRef): void {
    if (!i.carrier || this.busy()) return;
    const from = i.carrier;
    this.busy.set(true);
    this.api.unlink(i).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: () => {
        this.busy.set(false);
        this.flash(`${i.id} unlinked from ${from}. Last confirmed location kept until a new valid location event arrives.`);
        this.load();
      },
      error: (err) => {
        this.busy.set(false);
        this.flash(this.auth.errorMessage(err, `Could not unlink ${i.id}.`));
      },
    });
  }

  jobTitle(code: string): string {
    return jobTitle(code);
  }

  tracker(i: WipItemRef): string {
    const c = this.carrierOf(i.carrier);
    return c ? `${c.trackerId} (${c.trackerTech})` : '—';
  }

  fmt(iso: string): string {
    if (!iso || iso.length < 16) return iso || '—';
    const m = MONTHS[Number(iso.slice(5, 7)) - 1] ?? '';
    return `${iso.slice(8, 10)}-${m}-${iso.slice(0, 4)} ${iso.slice(11, 16)}`;
  }

  dwellTone(i: WipItemRef): Tone {
    if (i.status === 'Completed' || i.status === 'Scrapped') return 'grey';
    if (i.dwellExceeded) return 'red';
    if (!i.maxDwellMin) return 'green';
    return i.dwellMin >= i.maxDwellMin * 0.8 ? 'amber' : 'green';
  }

  statusTone(s: WipItemStatus | string): Tone {
    switch (s) {
      case 'In Process': return 'green';
      case 'Queued': case 'In Queue': case 'Registered': return 'blue';
      case 'Waiting': case 'Rework': return 'amber';
      case 'On Hold': case 'Scrapped': case 'Missing': return 'red';
      default: return 'purple';
    }
  }

  qualityTone(q: QualityStatus | string): Tone {
    switch (q) {
      case 'Passed': return 'green';
      case 'Failed': case 'Quarantine': case 'Scrapped': return 'red';
      case 'Rework': return 'amber';
      default: return 'grey';
    }
  }

  prioTone(p: WipItemRef['priority']): Tone {
    return p === 'High' ? 'red' : p === 'Medium' ? 'amber' : 'blue';
  }

  /** Field-device sources vs operator / MES entries for the last-location column. */
  locationDs(i: WipItemRef): DataSource {
    const src = (i.locationSource ?? '').toLowerCase();
    return src.includes('operator') || src.includes('manual') ? 'FE' : src.includes('mes') || src.includes('api') ? 'EXT' : 'FD';
  }

  private carrierOf(id: string): LiveCarrier | undefined {
    return id ? this.carriers().find((c) => c.assetId === id) : undefined;
  }

  private flash(msg: string): void {
    this.toast.set(msg);
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => this.toast.set(''), 4000);
  }
}
