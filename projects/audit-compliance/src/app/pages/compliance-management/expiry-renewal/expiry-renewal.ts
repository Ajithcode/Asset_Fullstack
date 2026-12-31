import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  AirVent, Bell, BriefcaseMedical, Building, CalendarDays, CircleCheck, CircleX, CloudUpload, Cylinder, Download, EllipsisVertical, FileText,
  FireExtinguisher, Forklift, Gauge, HardHat, History, Hourglass, Layers, List, LucideAngularModule, LucideIconData, Pencil, Plus, RefreshCw, Search,
  Settings, TriangleAlert, Truck, Upload, X, Zap
} from 'lucide-angular';
import { Kpi, MkKpis, MkPageHead, MkTimeline, MkToast, TimelineStep, Toast, Tone, inr, downloadCsv, num, pct } from '../../../kit';
import {
  CM2_CRUMBS, Cm2Pager, Cm2Thumb, REF_TODAY, addDays, attachFiles, dLabel, daysLeft, docsOf, downloadText, eventsOf, fileSize, openDoc, pageRows
} from '../cm2-common';
import {
  AUTHORITIES, Bucket, CATEGORIES, EMPTY_ITEM_FORM, EXPIRY_TYPES, ExpDetailTab, ExpItem, ExpTab, ExpiryType, ItemForm, ItemKind, KIND_OPTIONS,
  LOCATIONS, RENEWAL_STEPS, RenewalRecord, RenewalStage, SEED_HISTORY, SEED_ITEMS, TEAMS, TYPE_TONES, makeItem
} from './expiry-renewal.data';
import { SiteScopeService, siteOfLocation } from 'shared-ui';
import { AcApi, LIVE, distinct, fill, seg, withDefaults } from '../../../api/ac-api';

const KIND_ICONS: Record<ItemKind, LucideIconData> = {
  extinguisher: FireExtinguisher, hvac: AirVent, forklift: Forklift, compressor: Cylinder, harness: HardHat, firstaid: BriefcaseMedical,
  generator: Zap, vehicle: Truck, lift: Building, meter: Gauge, building: Building
};
const KIND_TONES: Record<ItemKind, Tone> = {
  extinguisher: 'red', hvac: 'grey', forklift: 'amber', compressor: 'grey', harness: 'amber', firstaid: 'red', generator: 'amber', vehicle: 'blue',
  lift: 'purple', meter: 'blue', building: 'grey'
};

interface StatusLook {
  label: string;
  tone: Tone;
  icon: LucideIconData;
}

const STATUS_LOOK: Record<Bucket, StatusLook> = {
  soon: { label: 'Expiring Soon', tone: 'amber', icon: TriangleAlert },
  d90: { label: 'Valid', tone: 'green', icon: CircleCheck },
  valid: { label: 'Valid', tone: 'green', icon: CircleCheck },
  expired: { label: 'Expired', tone: 'red', icon: CircleX },
  renewal: { label: 'In Renewal', tone: 'blue', icon: RefreshCw }
};

type RenewAction = 'request' | 'progress' | 'approved' | 'completed';

interface RenewalConfig {
  leadTime: number;
  autoRenewal: boolean;
  frequency: string;
  team: string;
  alerts: boolean[];
}

const RENEWALS = 'compliance-management/renewals';
const NO_CONFIG: RenewalConfig = { leadTime: 0, autoRenewal: false, frequency: '', team: '–', alerts: [false, false, false, false] };
const ALERT_LABELS = ['Expiry reminder – 30, 15 and 7 days', 'Auto-create renewal request', 'Notify asset owner and compliance team', 'Escalation on overdue'];

/** One item as the service sends it; the list has only the `item` part */
interface ItemDetail {
  item: object;
  docs: object[];
  history: object[];
}

function rowOf(row: object): ExpItem {
  return withDefaults({ certNo: '–', docs: [], history: [] } as unknown as ExpItem, row);
}

function detailOf(d: ItemDetail): ExpItem {
  return { ...rowOf(d.item), loaded: true, docs: docsOf(d.docs), history: eventsOf(d.history) };
}

const pathOf = (i: ExpItem) => `${RENEWALS}/${seg(i.key ?? i.id)}`;

export function bucketOf(item: ExpItem): Bucket {
  if (item.inRenewal) return 'renewal';
  const d = daysLeft(item.expiry);
  return d < 0 ? 'expired' : d <= 30 ? 'soon' : d <= 90 ? 'd90' : 'valid';
}

@Component({
  selector: 'ac-expiry-renewal',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkKpis, MkTimeline, MkToast, Cm2Pager, Cm2Thumb],
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../cm2-common.css', './expiry-renewal.css'],
  templateUrl: './expiry-renewal.html'
})
export class ExpiryRenewalPage {
  private readonly toast = inject(Toast);
  private readonly api = inject(AcApi);

  protected readonly crumbs = [...CM2_CRUMBS, { label: 'Expiry & Renewal' }];
  protected readonly icons = {
    CalendarDays, Plus, RefreshCw, Download, Settings, Search, Pencil, EllipsisVertical, FileText, History, Bell, Upload, X, CircleCheck, CloudUpload, List
  };
  protected readonly kindIcons = KIND_ICONS;
  protected readonly kindTones = KIND_TONES;
  protected readonly typeTones = TYPE_TONES;
  protected readonly types = EXPIRY_TYPES;
  protected readonly categories = CATEGORIES;
  protected readonly locations = LOCATIONS;
  protected readonly authorities = AUTHORITIES;
  protected readonly teams = TEAMS;
  protected readonly kindOptions = KIND_OPTIONS;
  protected readonly dLabel = dLabel;
  protected readonly today = REF_TODAY;
  protected readonly daysLeft = daysLeft;
  protected readonly inr = inr;
  protected get alertLabels(): string[] {
    if (!LIVE) return ALERT_LABELS;
    const days = this.config().frequency.toLowerCase().replace(/, (\d+ days)$/, ' and $1');
    return [`Expiry reminder${days && ' – ' + days}`, ...ALERT_LABELS.slice(1)];
  }
  protected readonly frequencies = ['30, 15, 7 Days', '60, 30, 15, 7 Days', '30, 7, 1 Days', '15, 7 Days'];

  protected readonly items = signal<ExpItem[]>(structuredClone(SEED_ITEMS));

  private readonly siteScope = inject(SiteScopeService);

  /** Rows of the site chosen in the header site selector. */

  protected readonly scoped = computed(() => this.siteScope.filter(this.items(), (r) => siteOfLocation(r.location)));
  protected readonly renewals = signal<RenewalRecord[]>(structuredClone(SEED_HISTORY));
  protected readonly config = signal<RenewalConfig>(LIVE ? NO_CONFIG : { leadTime: 30, autoRenewal: true, frequency: '30, 15, 7 Days', team: 'Facilities & Compliance', alerts: [true, true, true, true] });

  /* ----- tabs ----- */
  protected readonly tab = signal<ExpTab>('soon');
  protected readonly detailTab = signal<ExpDetailTab>('details');
  private readonly buckets = computed(() => {
    const map = new Map<string, Bucket>();
    for (const i of this.scoped()) map.set(i.id, bucketOf(i));
    return map;
  });
  private readonly counts = computed(() => {
    const c: Record<Bucket, number> = { soon: 0, d90: 0, valid: 0, expired: 0, renewal: 0 };
    for (const b of this.buckets().values()) c[b]++;
    return c;
  });
  protected readonly tabs = computed(() => {
    const c = this.counts();
    return [
      { key: 'all' as const, label: 'All Items', icon: List },
      { key: 'soon' as const, label: `Expiring Soon (${num(c.soon)})`, icon: Hourglass },
      { key: 'd90' as const, label: `Expiring 31–90 Days (${num(c.d90)})`, icon: CalendarDays },
      { key: 'expired' as const, label: `Expired (${num(c.expired)})`, icon: CircleX },
      { key: 'renewal' as const, label: `In Renewal (${num(c.renewal)})`, icon: RefreshCw },
      { key: 'history' as const, label: 'Renewal History', icon: FileText }
    ];
  });

  /* ----- list ----- */
  protected readonly search = signal('');
  protected readonly type = signal('All');
  protected readonly category = signal('All');
  protected readonly location = signal('All');
  protected readonly page = signal(1);
  protected readonly size = signal(6);
  protected readonly checked = signal<Set<string>>(new Set());
  protected readonly menuId = signal<string | null>(null);
  protected readonly dpMenu = signal(false);
  protected readonly selectedId = signal(LIVE ? '' : 'AST-0033');

  protected readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    const t = this.tab();
    const buckets = this.buckets();
    return this.scoped().filter((i) =>
      (t === 'all' || t === 'history' || buckets.get(i.id) === t) &&
      (this.type() === 'All' || i.expiryType === this.type()) &&
      (this.category() === 'All' || i.category === this.category()) &&
      (this.location() === 'All' || i.location === this.location()) &&
      (!q || `${i.id} ${i.name} ${i.expiryType} ${i.certNo} ${i.authority}`.toLowerCase().includes(q))
    );
  });
  protected readonly paged = computed(() => pageRows(this.filtered(), this.page(), this.size()));
  protected readonly offset = computed(() => {
    const last = Math.max(1, Math.ceil(this.filtered().length / this.size()));
    return (Math.min(Math.max(1, this.page()), last) - 1) * this.size();
  });
  protected readonly selected = computed<ExpItem | null>(() => this.scoped().find((i) => i.id === this.selectedId()) ?? this.filtered()[0] ?? null);
  protected readonly allChecked = computed(() => this.paged().length > 0 && this.paged().every((i) => this.checked().has(i.id)));

  /* Renewal history list */
  protected readonly historyPage = signal(1);
  protected readonly historySize = signal(6);
  protected readonly historyRows = computed(() => {
    const q = this.search().trim().toLowerCase();
    return this.renewals().filter((r) => (this.type() === 'All' || r.expiryType === this.type()) && (!q || `${r.id} ${r.name} ${r.expiryType}`.toLowerCase().includes(q)));
  });
  protected readonly historyPaged = computed(() => pageRows(this.historyRows(), this.historyPage(), this.historySize()));

  protected readonly kpis = computed<Kpi[]>(() => {
    const total = this.scoped().length;
    const c = this.counts();
    const share = (v: number) => `(${pct(total ? (v / total) * 100 : 0)})`;
    return [
      { label: 'Total Items', value: num(total), icon: Layers, tone: 'purple' },
      { label: 'Valid', value: num(c.valid), suffix: share(c.valid), icon: CircleCheck, tone: 'green' },
      { label: 'Expiring (≤ 30 Days)', value: num(c.soon), suffix: share(c.soon), icon: TriangleAlert, tone: 'amber' },
      { label: 'Expiring (31–90 Days)', value: num(c.d90), suffix: share(c.d90), icon: Hourglass, tone: 'amber' },
      { label: 'Expired', value: num(c.expired), suffix: share(c.expired), icon: CircleX, tone: 'red' },
      { label: 'In Renewal', value: num(c.renewal), suffix: share(c.renewal), icon: RefreshCw, tone: 'blue' }
    ];
  });

  /* ----- detail ----- */
  protected readonly timeline = computed<TimelineStep[]>(() => {
    const i = this.selected();
    const stage = i?.stage ?? -1;
    return RENEWAL_STEPS.map((label, idx) => ({
      label,
      time: i?.stageDates[idx] ? dLabel(i.stageDates[idx]!) : '',
      state: idx < stage ? 'done' : idx === stage ? (idx === 0 && stage === 0 ? 'done' : 'current') : 'todo'
    }));
  });
  protected readonly nextAction = computed(() => {
    const i = this.selected();
    if (!i) return '';
    const d = daysLeft(i.expiry);
    const due = d < 0 ? `(Overdue by ${-d} Days)` : `(Due in ${d} Days)`;
    switch (i.stage) {
      case -1: return `Raise a renewal request for the ${i.expiryType.toLowerCase()} ${due}`;
      case 0: return `Submit renewal documents to ${i.authority} ${due}`;
      case 1: return `Submit renewal documents to ${i.authority} ${due}`;
      default: return `Upload the renewed certificate and close the renewal ${due}`;
    }
  });
  protected readonly nextLabel = computed(() => ['Start Renewal', 'Mark In Progress', 'Mark Approved', 'Complete Renewal'][(this.selected()?.stage ?? -1) + 1]!);

  /* Renewal tab form */
  protected readonly renewAction = signal<RenewAction>('request');
  protected renewExpiry = '';
  protected renewCost: number | null = null;
  protected renewNote = '';
  protected readonly renewTried = signal(false);

  /* ----- create / edit ----- */
  protected readonly formOpen = signal(false);
  protected readonly formTried = signal(false);
  protected readonly editing = signal<string | null>(null);
  protected form: ItemForm = { ...EMPTY_ITEM_FORM };

  protected readonly settingsOpen = signal(false);
  protected settingsDraft: RenewalConfig = { ...this.config(), alerts: [...this.config().alerts] };

  constructor() {
    const first = this.selected();
    if (first) this.select(first);
    if (!LIVE) return;
    effect(() => {
      if (!this.toOpen()) return;
      untracked(() => {
        const i = this.selected()!;
        if (i.id !== this.selectedId()) this.select(i);
        if (!i.loaded) void this.api.read(() => this.load(i));
      });
    });
    void this.api.read(async () => {
      const options = await this.api.get<{ categories: string[]; kindOptions: { kind: ItemKind; label: string }[]; authorities: string[]; teams: string[]; places: { sites: string[]; locations: string[] } }>(`${RENEWALS}/options`);
      fill(CATEGORIES, options.categories);
      fill(KIND_OPTIONS, options.kindOptions);
      this.options = { authorities: options.authorities, teams: options.teams, places: [...options.places.sites, ...options.places.locations] };
      this.fillLists();
    });
    void this.api.read(() => this.loadConfig());
    void this.api.read(() => this.reload());
    void this.api.read(() => this.loadRenewals());
  }

  /* ----- live data ----- */
  private options: { authorities: string[]; teams: string[]; places: string[] } = { authorities: AUTHORITIES, teams: TEAMS, places: [] };
  /** The item shown, while it isn't the selected one or parts of it are still to be loaded */
  private readonly toOpen = computed(() => {
    const i = this.selected();
    return i && (!i.loaded || i.id !== this.selectedId()) ? i.key ?? '' : '';
  });

  private async reload(): Promise<void> {
    this.items.set((await this.api.all<object>(RENEWALS)).map(rowOf));
    this.fillLists();
  }

  private async loadRenewals(): Promise<void> {
    const rows = await this.api.all<object>(`${RENEWALS}/history`);
    this.renewals.set(rows.map((r) => withDefaults({ by: '–', cost: 0 } as RenewalRecord, r)));
  }

  private async loadConfig(): Promise<RenewalConfig> {
    this.config.set(await this.api.get<RenewalConfig>(`${RENEWALS}/settings`));
    this.fillLists();
    return this.config();
  }

  /** Pick lists: what the service offers, with the values already in use */
  private fillLists(): void {
    const rows = this.items();
    fill(LOCATIONS, distinct([...this.options.places, ...rows.map((i) => i.location)]));
    fill(AUTHORITIES, [...new Set([...this.options.authorities, ...rows.map((i) => i.authority)])]);
    fill(TEAMS, [...new Set([...this.options.teams, ...(this.config() === NO_CONFIG ? [] : [this.config().team])])]);
  }

  private async load(i: ExpItem): Promise<void> {
    const full = detailOf(await this.api.get<ItemDetail>(pathOf(i)));
    this.update(i.id, () => full);
  }

  /** Sends a change of one item; the service answers with the item as it is now */
  private change(i: ExpItem, send: (path: string) => Promise<ItemDetail>, done: (saved: ExpItem) => string): void {
    this.menuId.set(null);
    this.dpMenu.set(false);
    void this.api.run(async () => {
      const saved = detailOf(await send(pathOf(i)));
      this.update(i.id, () => saved);
      if (this.selected()?.id === saved.id) this.select(saved);
      return done(saved);
    });
  }

  /** Moves a renewal to a stage or finishes it; without a new date a finished one is valid for a year more */
  private step(i: ExpItem, action: RenewAction, form: { newExpiry?: string; cost?: number | null; note?: string } = {}): void {
    this.change(i, (path) => this.api.put(`${path}/renewal`, { action, ...form }), (saved) => {
      this.renewNote = '';
      this.renewCost = null;
      if (action !== 'completed') return `${i.id} – renewal ${{ request: 'requested', progress: 'in progress', approved: 'approved' }[action]}`;
      void this.api.read(() => this.loadRenewals());
      return `${i.id} renewed – valid until ${dLabel(saved.expiry)}`;
    });
  }

  /** Changes the settings as they are now, which somebody else may have changed since the page was opened */
  private changeConfig(change: (now: RenewalConfig) => Partial<RenewalConfig>, done: string): void {
    void this.api.run(async () => {
      this.config.set(await this.api.put<RenewalConfig>(`${RENEWALS}/settings`, change(await this.loadConfig())));
      return done;
    });
  }

  protected bucket(i: ExpItem): Bucket {
    return this.buckets().get(i.id) ?? bucketOf(i);
  }

  protected look(i: ExpItem): StatusLook {
    return STATUS_LOOK[this.bucket(i)];
  }

  protected daysTone(i: ExpItem): Tone {
    const d = daysLeft(i.expiry);
    return d <= 7 ? 'red' : d <= 30 ? 'amber' : 'green';
  }

  protected daysText(i: ExpItem): string {
    const d = daysLeft(i.expiry);
    return d < 0 ? `${-d} Days Overdue` : `${d} Day${d === 1 ? '' : 's'}`;
  }

  protected setFilter(sig: { set(v: string): void }, value: string): void {
    sig.set(value);
    this.page.set(1);
    this.historyPage.set(1);
  }

  protected setTab(t: ExpTab): void {
    this.tab.set(t);
    this.page.set(1);
    if (t === 'history') return;
    const first = this.filtered()[0];
    if (first && !this.filtered().some((i) => i.id === this.selectedId())) this.select(first);
  }

  protected select(i: ExpItem, tab?: ExpDetailTab): void {
    this.selectedId.set(i.id);
    this.menuId.set(null);
    this.dpMenu.set(false);
    this.renewTried.set(false);
    this.renewAction.set((['request', 'progress', 'approved', 'completed'] as RenewAction[])[Math.min(3, i.stage + 1)]!);
    this.renewExpiry = addDays(i.expiry < REF_TODAY ? REF_TODAY : i.expiry, 365);
    if (tab) this.detailTab.set(tab);
  }

  protected toggleCheck(id: string, on: boolean): void {
    const next = new Set(this.checked());
    if (on) next.add(id); else next.delete(id);
    this.checked.set(next);
  }

  protected toggleAll(on: boolean): void {
    const next = new Set(this.checked());
    for (const i of this.paged()) { if (on) next.add(i.id); else next.delete(i.id); }
    this.checked.set(next);
  }

  private update(id: string, change: (i: ExpItem) => ExpItem): void {
    this.items.update((rows) => rows.map((i) => (i.id === id ? change(i) : i)));
  }

  private log(i: ExpItem, text: string): ExpItem {
    return { ...i, history: [{ date: REF_TODAY, text, by: 'Demo Admin' }, ...i.history] };
  }

  private setStage(i: ExpItem, stage: RenewalStage, note: string): void {
    this.update(i.id, (x) => {
      const dates = [...x.stageDates.slice(0, Math.max(0, stage))];
      while (dates.length < stage + 1) dates.push(REF_TODAY);
      return this.log({ ...x, stage, stageDates: dates }, note);
    });
  }

  /** Finishes the renewal: new expiry date, back to valid, recorded in the renewal history */
  private complete(i: ExpItem, newExpiry: string, cost: number, note = ''): void {
    this.update(i.id, (x) => this.log({ ...x, expiry: newExpiry, issueDate: REF_TODAY, stage: -1, stageDates: [], inRenewal: false },
      `Renewal completed – new expiry ${dLabel(newExpiry)}${note ? ' (' + note + ')' : ''}`));
    this.renewals.update((rows) => [{
      id: i.id, name: i.name, expiryType: i.expiryType, oldExpiry: i.expiry, newExpiry, completed: REF_TODAY, by: this.config().team, cost
    }, ...rows]);
    this.toast.show(`${i.id} renewed – valid until ${dLabel(newExpiry)}`);
  }

  /** "Start Renewal" button: moves the renewal one step on */
  protected advance(i: ExpItem): void {
    if (LIVE) return this.step(i, (['request', 'progress', 'approved', 'completed'] as const)[i.stage + 1]!);
    if (i.stage === 2) {
      this.complete(i, addDays(i.expiry < REF_TODAY ? REF_TODAY : i.expiry, 365), 0);
      return;
    }
    const next = (i.stage + 1) as RenewalStage;
    this.setStage(i, next, `Renewal ${RENEWAL_STEPS[next]!.toLowerCase()}`);
    this.toast.show(`${i.id} – renewal ${next === 0 ? 'requested' : RENEWAL_STEPS[next]!.toLowerCase()}`);
    this.select(this.scoped().find((x) => x.id === i.id)!);
  }

  protected submitRenewal(): void {
    const i = this.selected();
    if (!i) return;
    this.renewTried.set(true);
    const note = this.renewNote.trim();
    if (LIVE) {
      const action = this.renewAction();
      if (action !== 'completed') return this.step(i, action, { note });
      if (!this.renewExpiryBad()) this.step(i, action, { note, newExpiry: this.renewExpiry, cost: this.renewCost });
      return;
    }
    switch (this.renewAction()) {
      case 'request': this.setStage(i, 0, `Renewal requested${note ? ': ' + note : ''}`); this.toast.show(`${i.id} – renewal requested`); break;
      case 'progress': this.setStage(i, 1, `Renewal in progress${note ? ': ' + note : ''}`); this.toast.show(`${i.id} – renewal in progress`); break;
      case 'approved': this.setStage(i, 2, `Renewal approved${note ? ': ' + note : ''}`); this.toast.show(`${i.id} – renewal approved`); break;
      case 'completed':
        if (!this.renewExpiry || this.renewExpiry <= REF_TODAY) return;
        this.complete(i, this.renewExpiry, Number(this.renewCost) || 0, note);
        break;
    }
    this.renewNote = '';
    this.renewCost = null;
    this.renewTried.set(false);
  }

  protected renewExpiryBad(): boolean {
    return this.renewTried() && this.renewAction() === 'completed' && (!this.renewExpiry || this.renewExpiry <= REF_TODAY);
  }

  protected markInRenewal(i: ExpItem, on: boolean): void {
    if (LIVE) {
      this.change(i, (path) => this.api.put(`${path}/in-renewal`, { inRenewal: on }), () => `${i.id} ${on ? 'moved to In Renewal' : 'removed from renewal'}`);
      return;
    }
    this.update(i.id, (x) => this.log({ ...x, inRenewal: on, stage: on && x.stage < 0 ? 0 : x.stage, stageDates: on && x.stage < 0 ? [REF_TODAY] : x.stageDates },
      on ? 'Moved to renewal' : 'Removed from renewal'));
    this.menuId.set(null);
    this.dpMenu.set(false);
    this.toast.show(`${i.id} ${on ? 'moved to In Renewal' : 'removed from renewal'}`);
  }

  protected renewNow(i: ExpItem): void {
    if (LIVE) return this.step(i, 'completed');
    this.menuId.set(null);
    this.dpMenu.set(false);
    this.complete(i, addDays(i.expiry < REF_TODAY ? REF_TODAY : i.expiry, 365), 0);
  }

  protected remove(i: ExpItem): void {
    if (LIVE) {
      this.menuId.set(null);
      this.dpMenu.set(false);
      if (!confirm(`Remove ${i.id} – ${i.name} from expiry tracking?`)) return;
      void this.api.run(async () => {
        await this.api.delete(pathOf(i));
        this.items.update((rows) => rows.filter((x) => x.id !== i.id));
        this.toggleCheck(i.id, false);
        return `${i.id} removed from expiry tracking`;
      });
      return;
    }
    this.items.update((rows) => rows.filter((x) => x.id !== i.id));
    this.menuId.set(null);
    this.dpMenu.set(false);
    this.toast.show(`${i.id} removed from expiry tracking`);
  }

  protected bulkRenew(): void {
    const ids = [...this.checked()];
    if (!ids.length) {
      this.toast.show('Select items in the list to renew them together');
      return;
    }
    if (LIVE) {
      void this.api.run(async () => {
        const keys = this.items().filter((x) => this.checked().has(x.id)).map((x) => x.key);
        const { done, failed } = await this.api.put<{ done: number; failed: { message: string }[] }>(`${RENEWALS}/bulk-renew`, { ids: keys });
        this.checked.set(new Set());
        await this.reload();
        const refused = failed.length ? `, ${failed.length} refused: ${failed[0]!.message}` : '';
        return `${done} item${done === 1 ? '' : 's'} moved to In Renewal${refused}`;
      });
      return;
    }
    this.items.update((rows) => rows.map((x) => ids.includes(x.id)
      ? this.log({ ...x, inRenewal: true, stage: x.stage < 0 ? 0 : x.stage, stageDates: x.stage < 0 ? [REF_TODAY] : x.stageDates }, 'Bulk renewal requested')
      : x));
    this.checked.set(new Set());
    this.toast.show(`${ids.length} item${ids.length > 1 ? 's' : ''} moved to In Renewal`);
  }

  protected toggleAlert(idx: number): void {
    if (LIVE) {
      const on = !this.config().alerts[idx];
      return this.changeConfig((now) => ({ alerts: now.alerts.map((a, i) => (i === idx ? on : a)) }), `${this.alertLabels[idx]} ${on ? 'enabled' : 'disabled'}`);
    }
    this.config.update((c) => ({ ...c, alerts: c.alerts.map((a, i) => (i === idx ? !a : a)) }));
    this.toast.show(`${this.alertLabels[idx]} ${this.config().alerts[idx] ? 'enabled' : 'disabled'}`);
  }

  protected toggleAuto(): void {
    if (LIVE) {
      const autoRenewal = !this.config().autoRenewal;
      return this.changeConfig(() => ({ autoRenewal }), `Auto renewal ${autoRenewal ? 'enabled' : 'disabled'}`);
    }
    this.config.update((c) => ({ ...c, autoRenewal: !c.autoRenewal }));
    this.toast.show(`Auto renewal ${this.config().autoRenewal ? 'enabled' : 'disabled'}`);
  }

  protected openSettings(): void {
    if (LIVE) {
      void this.api.read(async () => {
        const c = await this.loadConfig();
        this.settingsDraft = { ...c, alerts: [...c.alerts] };
        this.settingsOpen.set(true);
      });
      return;
    }
    const c = this.config();
    this.settingsDraft = { ...c, alerts: [...c.alerts] };
    this.settingsOpen.set(true);
  }

  protected saveSettings(): void {
    if (LIVE) {
      void this.api.run(async () => {
        this.config.set(await this.api.put<RenewalConfig>(`${RENEWALS}/settings`, { ...this.settingsDraft, leadTime: Math.round(Number(this.settingsDraft.leadTime)) }));
        this.settingsOpen.set(false);
        return 'Renewal configuration saved';
      });
      return;
    }
    this.config.set({ ...this.settingsDraft, leadTime: Math.max(1, Number(this.settingsDraft.leadTime) || 30), alerts: [...this.settingsDraft.alerts] });
    this.settingsOpen.set(false);
    this.toast.show('Renewal configuration saved');
  }

  /* ----- documents ----- */
  protected downloadDoc(name: string, url?: string): void {
    if (LIVE) return openDoc(this.api, name, url);
    downloadText(name.replace(/\.\w+$/, '') + '.txt', `${name}\nItem: ${this.selected()?.id ?? ''}\nExported from Asset360 Expiry & Renewal`);
    this.toast.show(`Downloading ${name}`);
  }

  protected upload(event: Event): void {
    const input = event.target as HTMLInputElement;
    const i = this.selected();
    const files = Array.from(input.files ?? []);
    if (!i || !files.length) return;
    if (LIVE) {
      input.value = '';
      void this.api.run(async () => {
        await attachFiles(this.api, pathOf(i), files);
        await this.load(i);
        return `${files.length} document${files.length > 1 ? 's' : ''} attached to ${i.id}`;
      });
      return;
    }
    this.update(i.id, (x) => this.log({ ...x, docs: [...x.docs, ...files.map((f) => ({ name: f.name, size: fileSize(f.size), date: REF_TODAY }))] },
      `${files.length} document${files.length > 1 ? 's' : ''} uploaded`));
    input.value = '';
    this.toast.show(`${files.length} document${files.length > 1 ? 's' : ''} attached to ${i.id}`);
  }

  /* ----- create / edit ----- */
  protected openCreate(): void {
    this.form = { ...EMPTY_ITEM_FORM, issueDate: REF_TODAY, expiry: addDays(REF_TODAY, 365) };
    this.editing.set(null);
    this.formTried.set(false);
    this.formOpen.set(true);
  }

  protected openEdit(i: ExpItem): void {
    this.form = {
      id: i.id, name: i.name, kind: i.kind, expiryType: i.expiryType, category: i.category, location: i.location, authority: i.authority, certNo: i.certNo,
      issueDate: i.issueDate, expiry: i.expiry
    };
    this.editing.set(i.id);
    this.selectedId.set(i.id);
    this.menuId.set(null);
    this.dpMenu.set(false);
    this.formTried.set(false);
    this.formOpen.set(true);
  }

  protected invalid(key: keyof ItemForm): boolean {
    return this.formTried() && !String(this.form[key]).trim();
  }

  protected idTaken(): boolean {
    const id = this.form.id.trim().toUpperCase();
    return this.formTried() && !this.editing() && !!id && this.scoped().some((i) => i.id === id);
  }

  protected saveForm(): void {
    this.formTried.set(true);
    const f = this.form;
    const required: (keyof ItemForm)[] = ['id', 'name', 'expiryType', 'category', 'location', 'authority', 'issueDate', 'expiry'];
    if (required.some((k) => !String(f[k]).trim()) || this.idTaken() || f.expiry < f.issueDate) return;
    if (LIVE) {
      const old = this.items().find((x) => x.id === this.editing());
      void this.api.run(async () => {
        const saved = detailOf(old ? await this.api.put<ItemDetail>(pathOf(old), f) : await this.api.post<ItemDetail>(RENEWALS, f));
        this.items.update((rows) => (old ? rows.map((x) => (x.id === old.id ? saved : x)) : [saved, ...rows]));
        this.fillLists();
        this.select(saved);
        this.formOpen.set(false);
        if (old) return `${saved.id} updated`;
        this.tab.set('all');
        this.page.set(1);
        return `${saved.id} added – ${STATUS_LOOK[bucketOf(saved)].label.toLowerCase()}`;
      });
      return;
    }
    const values = {
      name: f.name.trim(), kind: f.kind, expiryType: f.expiryType as ExpiryType, category: f.category, location: f.location, authority: f.authority,
      certNo: f.certNo.trim() || '–', issueDate: f.issueDate, expiry: f.expiry
    };
    const id = this.editing();
    if (id) {
      this.update(id, (x) => this.log({ ...x, ...values }, 'Item details updated'));
      this.toast.show(`${id} updated`);
    } else {
      const newId = f.id.trim().toUpperCase();
      this.items.update((rows) => [makeItem({ id: newId, ...values }), ...rows]);
      const added = this.scoped()[0]!;
      this.tab.set('all');
      this.page.set(1);
      this.select(added);
      this.toast.show(`${newId} added – ${STATUS_LOOK[bucketOf(added)].label.toLowerCase()}`);
    }
    this.formOpen.set(false);
  }

  protected exportCsv(): void {
    if (LIVE) {
      const past = this.tab() === 'history';
      const shown = this.checked().size ? this.filtered().filter((i) => this.checked().has(i.id)) : this.filtered();
      const keys = (past ? this.historyRows() : shown).map((r) => r.key!);
      void this.api.run(async () => {
        await this.api.exportRows(past ? `${RENEWALS}/history/export` : `${RENEWALS}/export`, past ? 'renewal-history.csv' : 'expiry-renewal.csv', keys);
        return `${num(keys.length)} ${past ? 'renewals' : 'items'} exported`;
      });
      return;
    }
    if (this.tab() === 'history') {
      downloadCsv('renewal-history', ['Asset ID', 'Asset', 'Expiry Type', 'Previous Expiry', 'New Expiry', 'Completed', 'Team', 'Cost (INR)'],
        this.historyRows().map((r) => [r.id, r.name, r.expiryType, dLabel(r.oldExpiry), dLabel(r.newExpiry), dLabel(r.completed), r.by, r.cost]));
      this.toast.show(`${this.historyRows().length} renewals exported`);
      return;
    }
    const rows = this.checked().size ? this.filtered().filter((i) => this.checked().has(i.id)) : this.filtered();
    downloadCsv('expiry-renewal', ['Asset ID', 'Asset / Item', 'Expiry Type', 'Category', 'Location', 'Issuing Authority', 'Certificate No.', 'Current Expiry', 'Days Left', 'Status'],
      rows.map((i) => [i.id, i.name, i.expiryType, i.category, i.location, i.authority, i.certNo, dLabel(i.expiry), daysLeft(i.expiry), this.look(i).label]));
    this.toast.show(`${num(rows.length)} items exported`);
  }
}
