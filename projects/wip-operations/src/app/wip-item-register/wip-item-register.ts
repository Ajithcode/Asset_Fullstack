import { SiteScopeService } from 'shared-ui';
import { Component, HostListener, computed, signal, inject } from '@angular/core';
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
import {
  DataSource,
  QualityStatus,
  WIP_ITEMS,
  WIP_JOBS,
  WipItemRef,
  WipItemStatus,
  carrierRef,
  jobTitle,
} from '../shared/wip-reference.data';
import { wipJobSite, wipSiteOf } from '../shared/wip-site';

type Tone = 'green' | 'amber' | 'red' | 'blue' | 'purple' | 'grey';

const STATUSES: WipItemStatus[] = ['Queued', 'In Process', 'Waiting', 'On Hold', 'Rework', 'Completed', 'Scrapped'];
const QUALITY: QualityStatus[] = ['Not Tested', 'Passed', 'Failed', 'Rework', 'Quarantine'];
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
  readonly icons = { Boxes, CircleAlert, Clock, Eye, Info, Link2Off, MapPin, QrCode, RotateCcw, Search, ShieldCheck, Timer, Truck, X };
  readonly ownership = OWNERSHIP;
  readonly statuses = STATUSES;
  readonly qualities = QUALITY;
  readonly jobs = WIP_JOBS.filter((j) => WIP_ITEMS.some((i) => i.jobCode === j.code));

  /** Local copy so unlinking from a carrier can be shown without a backend. */
  readonly items = signal<WipItemRef[]>(WIP_ITEMS.map((i) => ({ ...i })));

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
      if (!this.siteScope.matches(wipJobSite(i.jobCode))) return false;
      if (this.fStatus() && i.status !== this.fStatus()) return false;
      if (this.fQuality() && i.quality !== this.fQuality()) return false;
      if (this.fJob() && i.jobCode !== this.fJob()) return false;
      if (this.fStation() && i.station !== this.fStation()) return false;
      if (this.fPriority() && i.priority !== this.fPriority()) return false;
      if (!q) return true;
      const c = carrierRef(i.carrier);
      const tracker = c ? c.trackerId : '';
      return [i.id, i.productCode, i.description, i.serial, i.batch, i.barcode, i.rfidEpc, i.jobCode, i.carrier, tracker, i.mesRef]
        .some((v) => v.toLowerCase().includes(q));
    });
  });

  readonly kpis = computed(() => {
    const all = this.items();
    const active = all.filter((i) => i.status !== 'Completed' && i.status !== 'Scrapped');
    return {
      total: all.length,
      active: active.length,
      onCarrier: active.filter((i) => !!i.carrier).length,
      dwell: active.filter((i) => i.dwellMin > i.maxDwellMin).length,
      quality: all.filter((i) => i.quality === 'Failed' || i.quality === 'Quarantine' || i.quality === 'Rework').length,
    };
  });

  readonly open = computed(() => this.items().find((i) => i.id === this.openId()) ?? null);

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
    if (!i.carrier) return;
    const from = i.carrier;
    this.items.update((list) => list.map((x) => (x.id === i.id ? { ...x, carrier: '' } : x)));
    this.flash(`${i.id} unlinked from ${from}. Last confirmed location kept until a new valid location event arrives.`);
  }

  jobTitle(code: string): string {
    return jobTitle(code);
  }

  tracker(i: WipItemRef): string {
    const c = carrierRef(i.carrier);
    return c ? `${c.trackerId} (${c.trackerTech})` : '—';
  }

  fmt(iso: string): string {
    if (!iso || iso.length < 16) return iso || '—';
    const m = MONTHS[Number(iso.slice(5, 7)) - 1] ?? '';
    return `${iso.slice(8, 10)}-${m}-${iso.slice(0, 4)} ${iso.slice(11, 16)}`;
  }

  dwellTone(i: WipItemRef): Tone {
    if (i.status === 'Completed') return 'grey';
    if (i.dwellMin > i.maxDwellMin) return 'red';
    return i.dwellMin >= i.maxDwellMin * 0.8 ? 'amber' : 'green';
  }

  statusTone(s: WipItemStatus): Tone {
    switch (s) {
      case 'In Process': return 'green';
      case 'Queued': return 'blue';
      case 'Waiting': case 'Rework': return 'amber';
      case 'On Hold': case 'Scrapped': return 'red';
      default: return 'purple';
    }
  }

  qualityTone(q: QualityStatus): Tone {
    switch (q) {
      case 'Passed': return 'green';
      case 'Failed': case 'Quarantine': return 'red';
      case 'Rework': return 'amber';
      default: return 'grey';
    }
  }

  prioTone(p: WipItemRef['priority']): Tone {
    return p === 'High' ? 'red' : p === 'Medium' ? 'amber' : 'blue';
  }

  /** Field-device sources vs operator / MES entries for the last-location column. */
  locationDs(i: WipItemRef): DataSource {
    return i.locationSource === 'Operator' ? 'FE' : i.locationSource === 'MES API' ? 'EXT' : 'FD';
  }

  private flash(msg: string): void {
    this.toast.set(msg);
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => this.toast.set(''), 4000);
  }
}
