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
} from 'lucide-angular';
import { AuthService } from 'shared-ui';
import { DataSource, QualityStatus, WipItemRef, WipItemStatus, jobTitle } from '../shared/wip-reference.data';
import { LiveCarrier, WipApiService, WipItemSummary } from '../shared/wip-api.service';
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
  readonly icons = { Boxes, CircleAlert, Clock, Eye, Info, Link2Off, MapPin, QrCode, RotateCcw, Search, ShieldCheck, Timer, Truck, X };
  readonly ownership = OWNERSHIP;
  /** Status / quality filter options from GET /api/wip-items/options */
  readonly statuses = signal<string[]>([]);
  readonly qualities = signal<string[]>([]);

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
  }

  close(): void {
    this.openId.set(null);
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
