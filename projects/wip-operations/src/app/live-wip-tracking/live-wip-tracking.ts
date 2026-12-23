import { SiteScopeService } from 'shared-ui';
import { wipJobSite, wipSiteOf } from '../shared/wip-site';
import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import {
  LucideAngularModule,
  Activity,
  ArrowRight,
  Boxes,
  CircleCheck,
  Clock,
  GitBranch,
  Hourglass,
  MapPin,
  Radio,
  Search,
  Timer,
  TriangleAlert,
  Truck,
  X,
} from 'lucide-angular';
import { CARRIERS, CarrierRef, WIP_ITEMS, WORK_CENTERS, WipItemRef, carrierRef, itemsOnCarrier, jobTitle, workCenterRef } from '../shared/wip-reference.data';

type Tone = 'green' | 'amber' | 'red' | 'blue' | 'grey';
type CmdState = 'Sent' | 'Acknowledged' | 'No response';

interface StationLoad {
  station: string;
  wip: number;
  capacity: number;
  avgDwell: number;
  maxDwell: number;
}

interface Command {
  state: CmdState;
  at: string;
  note: string;
}

/** Work center shown on the floor view: the first one set up (none until the WIP API supplies them). */
const WORK_CENTER = WORK_CENTERS[0]?.code ?? '';

/** Occupancy per station (zone counts from IoT & Tracking, capacity from the work center setup). */
const LOAD: StationLoad[] = [];

/** Floor-level figures for today (calculated by the WIP service from stage events). */
const TODAY = { delayed: 0, completed: 0, avgCycleMin: 0, targetCycleMin: 0 };

/** Items that moved off their planned route. */
const ROUTING_EXCEPTIONS: { item: string; text: string; tone: Tone }[] = [];

/** Last tracker heartbeat per carrier (IoT & Tracking). */
const LAST_SEEN: Record<string, string> = {};

const pad = (n: number) => String(n).padStart(2, '0');
const clock = () => {
  const d = new Date();
  return `${pad(d.getHours())}:${pad(d.getMinutes())}:${pad(d.getSeconds())}`;
};

@Component({
  selector: 'app-live-wip-tracking',
  standalone: true,
  imports: [FormsModule, RouterLink, LucideAngularModule],
  templateUrl: './live-wip-tracking.html',
  styleUrls: ['../job-templates/job-master.css', '../job-orders/job-order-page.css', './live-wip-tracking.css', '../shared/wip-purple-theme.css'],
})
export class LiveWipTracking {
  readonly icons = { Activity, ArrowRight, Boxes, CircleCheck, Clock, GitBranch, Hourglass, MapPin, Radio, Search, Timer, TriangleAlert, Truck, X };
  readonly workCenter = workCenterRef(WORK_CENTER);
  private readonly siteScope = inject(SiteScopeService);
  /** Stations belong to the plant; other sites have no WIP stations. */
  get load(): StationLoad[] { return LOAD.filter((l) => this.siteScope.matches(wipSiteOf(l.station))); }
  readonly carriers = CARRIERS;
  get exceptions() { return ROUTING_EXCEPTIONS; }
  get activeItems() { return WIP_ITEMS.filter((i) => i.status !== 'Completed' && i.status !== 'Scrapped' && this.siteScope.matches(wipJobSite(i.jobCode))); }

  get kpis() { const load = this.load; const none = !load.length; return {
    activeWip: load.reduce((s, l) => s + l.wip, 0),
    capacity: load.reduce((s, l) => s + l.capacity, 0),
    trolleys: none ? 0 : CARRIERS.filter((c) => c.type === 'Trolley' && itemsOnCarrier(c.assetId).length > 0).length,
    delayed: none ? 0 : TODAY.delayed,
    completed: none ? 0 : TODAY.completed,
    avgCycle: none ? 0 : TODAY.avgCycleMin,
    targetCycle: TODAY.targetCycleMin,
    routing: none ? 0 : ROUTING_EXCEPTIONS.length,
  }; }

  readonly query = signal('');
  readonly commands = signal<Record<string, Command>>({});
  private readonly timers: ReturnType<typeof setTimeout>[] = [];

  constructor() {
    inject(DestroyRef).onDestroy(() => this.timers.forEach((t) => clearTimeout(t)));
  }

  readonly results = computed(() => {
    const q = this.query().trim().toLowerCase();
    if (q.length < 2) return [];
    return WIP_ITEMS.filter((i) => {
      if (!this.siteScope.matches(wipJobSite(i.jobCode))) return false;
      const c = carrierRef(i.carrier);
      const tracker = c ? c.trackerId : '';
      return [i.id, i.serial, i.barcode, i.rfidEpc, i.jobCode, i.carrier, tracker, i.productCode, i.batch].some((v) => !!v && v.toLowerCase().includes(q));
    });
  });

  setQuery(q: string): void {
    this.query.set(q);
  }

  /* ---------- Occupancy ---------- */

  loadPct(l: StationLoad): number {
    return Math.min(100, Math.round((l.wip / l.capacity) * 100));
  }

  loadTone(l: StationLoad): Tone {
    if (l.wip >= l.capacity) return 'red';
    return l.wip / l.capacity >= 0.8 ? 'amber' : 'green';
  }

  dwellTone(avg: number, max: number): Tone {
    if (avg > max) return 'red';
    return avg >= max * 0.8 ? 'amber' : 'green';
  }

  itemsAt(station: string): WipItemRef[] {
    return this.activeItems.filter((i) => i.station === station);
  }

  carriersAt(station: string): CarrierRef[] {
    return CARRIERS.filter((c) => c.station === station);
  }

  /* ---------- Carriers ---------- */

  itemCount(c: CarrierRef): number {
    return itemsOnCarrier(c.assetId).length;
  }

  lastSeen(c: CarrierRef): string {
    return LAST_SEEN[c.assetId] ?? '—';
  }

  batteryTone(b: number | null): Tone {
    if (b === null) return 'grey';
    return b < 25 ? 'red' : b < 50 ? 'amber' : 'green';
  }

  /* ---------- Search result helpers ---------- */

  tracker(i: WipItemRef): CarrierRef | undefined {
    return carrierRef(i.carrier);
  }

  prevStation(i: WipItemRef): string {
    const wc = this.workCenter;
    if (!wc) return '—';
    const idx = wc.stations.indexOf(i.station);
    return idx > 0 ? (wc.stations[idx - 1] ?? '—') : '—';
  }

  jobTitle(code: string): string {
    return jobTitle(code);
  }

  time(iso: string): string {
    return iso.length >= 16 ? iso.slice(11, 16) : iso;
  }

  /* ---------- Find item / blink tracker (IoT & Tracking device-command service) ---------- */

  command(trackerId: string): Command | undefined {
    return this.commands()[trackerId];
  }

  isRfid(c: CarrierRef): boolean {
    return c.trackerTech === 'RFID';
  }

  /** Sends the command; the tracker acknowledges only if it is reachable (low-battery tags may not answer). */
  find(c: CarrierRef): void {
    const id = c.trackerId;
    const rfid = this.isRfid(c);
    this.setCmd(id, { state: 'Sent', at: clock(), note: rfid ? 'Read request sent to the nearest RFID portal' : 'Blink + buzzer command sent to tracker' });
    const reachable = c.battery === null || c.battery >= 20;
    this.timers.push(
      setTimeout(() => {
        if (!reachable) {
          this.setCmd(id, { state: 'No response', at: clock(), note: `No acknowledgement from ${id} (battery ${c.battery}%, may be out of range). Retry or check the last known location.` });
          return;
        }
        this.setCmd(id, { state: 'Acknowledged', at: clock(), note: rfid ? `Tag read at ${c.station}` : `Tracker blinking on ${c.assetId} at ${c.station}` });
      }, reachable ? 1800 : 3500),
    );
  }

  cmdTone(s: CmdState): Tone {
    return s === 'Acknowledged' ? 'green' : s === 'Sent' ? 'amber' : 'red';
  }

  private setCmd(id: string, cmd: Command): void {
    this.commands.update((all) => ({ ...all, [id]: cmd }));
  }
}
