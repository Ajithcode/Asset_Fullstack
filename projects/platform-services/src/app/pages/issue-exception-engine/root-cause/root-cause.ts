import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DateScopeService } from 'shared-ui';
import { RouterLink } from '@angular/router';
import {
  ChartColumn, ChartColumnIncreasing, CircleCheck, ClipboardList, ExternalLink, Funnel, Hourglass, Leaf, LucideAngularModule, LucideIconData, Network,
  Package, Plus, RefreshCw, Search, Settings, Target, Trash2, Users, X
} from 'lucide-angular';
import { Kpi, MkKpis, MkPageHead, MkToast, Toast, dateTimeLabel, num } from '../../../kit';
import { FISHBONE_KEYS, FishboneKey, IeeRecord, RcaStatus, Why } from '../iee-data';
import { Filled, IEE_BASE, IEE_CRUMBS, IeeExtraView, IeePager, IeeStatus, IeeStore, IeeTabs, IeeView, avatarOf, ieeTone, isoDateLabel, pageRows, zeroBase } from '../iee-common';
import { average, figure, rcaStatusToApi, share } from '../iee-api';
import {
  AVG_RCA_CLOSURE, EMPTY_RCA, FISHBONE_BOTTOM, FISHBONE_TOP, NewRcaForm, RCA_KPI_BASE, RCA_PAGE_SIZE, RCA_TABS, RECURRENCE_PREVENTED, RcaTab
} from './root-cause.data';

const FISH_ICONS: Record<FishboneKey, LucideIconData> = {
  'Man (People)': Users, Machine: Settings, Method: Network, Material: Package, Measurement: ChartColumn, Environment: Leaf
};

@Component({
  selector: 'sps-issue-exception-root-cause',
  standalone: true,
  imports: [FormsModule, RouterLink, LucideAngularModule, MkPageHead, MkKpis, MkToast, IeeTabs, IeeExtraView, IeeStatus, IeePager],
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../iee-common.css', './root-cause.css'],
  templateUrl: './root-cause.html'
})
export class RootCausePage {
  protected readonly store = inject(IeeStore);
  private readonly toast = inject(Toast);
  /** Date range chosen in the header (by the record's created date) */
  private readonly dateScope = inject(DateScopeService);

  protected readonly crumbs = [...IEE_CRUMBS, { label: 'Root Cause (RCA)' }];
  protected readonly base = IEE_BASE;
  protected readonly icons = { Settings, Plus, Search, Funnel, ExternalLink, Target, ChartColumnIncreasing, CircleCheck, Trash2, X, ClipboardList, Network };
  protected readonly fishIcons = FISH_ICONS;
  protected readonly fishTop = FISHBONE_TOP;
  protected readonly fishBottom = FISHBONE_BOTTOM;
  protected readonly fishKeys = FISHBONE_KEYS;
  protected readonly rcaTabs = RCA_TABS;
  protected readonly statuses = this.store.rcaStatuses;
  protected readonly people = this.store.people;
  protected readonly avatarOf = avatarOf;
  protected readonly tone = ieeTone;
  protected readonly isoDateLabel = isoDateLabel;

  protected readonly view = signal<IeeView>('main');
  protected readonly rcaTab = signal<RcaTab>('analysis');

  /* ----- RCA list ----- */
  protected readonly showSearch = signal(false);
  protected readonly showFilter = signal(false);
  protected readonly search = signal('');
  protected readonly statusFilter = signal('All');
  protected readonly page = signal(1);
  protected readonly size = signal(RCA_PAGE_SIZE);

  /** Records that have an RCA */
  protected readonly withRca = computed(() => this.store.lifecycle().filter((r) => !!r.rca && this.dateScope.matches(r.createdOn)));
  protected readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    return this.withRca().filter((r) =>
      (this.statusFilter() === 'All' || r.rca!.status === this.statusFilter()) &&
      (!q || `${r.rca!.id} ${r.ref} ${r.title}`.toLowerCase().includes(q))
    );
  });
  protected readonly paged = computed(() => pageRows(this.filtered(), this.page(), this.size()));
  protected readonly selected = computed(() => (this.store.api && !this.store.selected()?.rca ? this.withRca()[0] ?? null : this.store.selected()));

  protected readonly kpis = computed<Kpi[]>(() => {
    const rows = this.withRca();
    const count = (s: string) => rows.filter((r) => r.rca!.status === s).length;
    if (this.store.api) {
      const known = rows.filter((r) => typeof r.rca!.prevented === 'boolean');
      return [
        { label: 'Total RCAs', value: num(rows.length), icon: ClipboardList, tone: 'white' },
        { label: 'Completed', value: num(count('Completed')), icon: CircleCheck, tone: 'white' },
        { label: 'In Progress', value: num(count('In Progress') + count('Open')), icon: RefreshCw, tone: 'white' },
        { label: 'Awaiting Approval', value: num(count('Awaiting Approval')), icon: Hourglass, tone: 'white' },
        { label: 'Recurrence Prevented', value: share(known.filter((r) => r.rca!.prevented).length, known.length), icon: Target, tone: 'white' },
        { label: 'Avg. Closure Time', value: figure(average(rows.map((r) => r.rca!.days)), ' days'), icon: ChartColumnIncreasing, tone: 'white' }
      ];
    }
    // The base figures are for all dates; a header date range counts only its records
    const b = this.dateScope.isAll() ? RCA_KPI_BASE : zeroBase(RCA_KPI_BASE);
    return [
      { label: 'Total RCAs', value: num(b.total + rows.length), icon: ClipboardList, tone: 'white' },
      { label: 'Completed', value: num(b.completed + count('Completed')), icon: CircleCheck, tone: 'white' },
      { label: 'In Progress', value: num(b.inProgress + count('In Progress')), icon: RefreshCw, tone: 'white' },
      { label: 'Awaiting Approval', value: num(b.awaiting + count('Awaiting Approval')), icon: Hourglass, tone: 'white' },
      { label: 'Recurrence Prevented', value: RECURRENCE_PREVENTED, icon: Target, tone: 'white' },
      { label: 'Avg. Closure Time', value: AVG_RCA_CLOSURE, icon: ChartColumnIncreasing, tone: 'white' }
    ];
  });

  /* ----- editable copies of the selected RCA ----- */
  protected whys: Why[] = [];
  protected rootCause = '';
  protected readonly whysSubmitted = signal(false);
  private readonly filledWhys = new Filled<Why[]>(this.store.api);
  private readonly filledCause = new Filled<string>(this.store.api);
  /** Outcome & Impact (typed in here in api mode) */
  protected readonly outcomeRef = signal<string | null>(null);
  protected outcome = { downtime: '', impact: '', risk: '' };
  protected factorKey: FishboneKey = 'Man (People)';
  protected factorText = '';

  /* ----- New RCA drawer ----- */
  protected readonly drawerOpen = signal(false);
  protected newRca: NewRcaForm = { ...EMPTY_RCA };
  protected readonly newSubmitted = signal(false);
  protected readonly candidates = computed(() => this.store.records().filter((r) => !r.rca && r.status !== 'Closed' && r.status !== 'Cancelled'));

  constructor() {
    this.store.open();
    // New header date range: back to page 1
    effect(() => {
      this.dateScope.value();
      untracked(() => this.page.set(1));
    });
    effect(() => {
      const rca = this.selected()?.rca;
      untracked(() => {
        const whys = this.filledWhys.fill(rca?.id, this.whys, this.whysOf(rca));
        if (whys !== this.whys) {
          this.whys = whys;
          this.whysSubmitted.set(false);
        }
        this.rootCause = this.filledCause.fill(rca?.id, this.rootCause, rca?.rootCause ?? '');
      });
    });
  }

  protected setFilter(sig: { set: (v: string) => void }, value: string): void {
    sig.set(value);
    this.page.set(1);
  }

  protected select(r: IeeRecord): void {
    this.store.selectedRef.set(r.ref);
  }

  protected whysComplete(): boolean {
    // Fewer than five may do (api mode): rows left empty don't count
    return this.whys.every((w) => (w.q.trim() && w.a.trim()) || (this.store.api && !w.q.trim() && !w.a.trim()));
  }

  protected saveWhys(): void {
    this.whysSubmitted.set(true);
    const r = this.selected();
    if (!r?.rca || !this.whysComplete()) return;
    if (this.store.api) {
      const whys = this.whys.filter((w) => w.q.trim()).map((w) => ({ question: w.q.trim(), answer: w.a.trim() }));
      this.send(r, { whys }, `5 Whys saved for ${r.rca.id}`, () => this.resetWhys());
      return;
    }
    this.patchRca(r.ref, { whys: this.whys.map((w) => ({ q: w.q.trim(), a: w.a.trim() })) }, '5 Whys updated');
    this.toast.show(`5 Whys saved for ${r.rca.id}`);
  }

  protected resetWhys(): void {
    const rca = this.selected()?.rca;
    this.whys = this.filledWhys.again(rca?.id, this.whysOf(rca));
    this.whysSubmitted.set(false);
  }

  /** The rows of the 5 Whys form: five of them, also when fewer are saved (api mode) */
  private whysOf(rca: IeeRecord['rca']): Why[] {
    const whys = rca?.whys.map((w) => ({ ...w })) ?? [];
    while (rca && this.store.api && whys.length < 5) whys.push({ q: '', a: '' });
    return whys;
  }

  protected resetRootCause(): void {
    const rca = this.selected()?.rca;
    this.rootCause = this.filledCause.again(rca?.id, rca?.rootCause ?? '');
  }

  protected editOutcome(r: IeeRecord): void {
    const text = (v: string) => (v === '–' ? '' : v);
    this.outcome = { downtime: text(r.rca!.downtime), impact: text(r.rca!.impact), risk: text(r.rca!.recurrenceRisk) };
    this.outcomeRef.set(r.ref);
  }

  protected saveOutcome(r: IeeRecord): void {
    const o = this.outcome;
    this.send(r, { downtime: o.downtime, productionImpact: o.impact, recurrenceRisk: o.risk }, `Outcome saved for ${r.rca!.id}`, () => this.outcomeRef.set(null));
  }

  private send(r: IeeRecord, body: object, done: string, ok?: () => void, after?: () => void): void {
    this.store.change('root-causes', r.rca!.key!, r.id!, body, () => { ok?.(); this.toast.show(done); }, after);
  }

  protected saveRootCause(): void {
    const r = this.selected();
    if (!r?.rca) return;
    if (!this.rootCause.trim()) {
      this.toast.show('Root cause cannot be empty');
      return;
    }
    if (this.store.api) { this.send(r, { rootCause: this.rootCause.trim() }, `Root cause saved for ${r.rca.id}`, () => this.resetRootCause()); return; }
    this.patchRca(r.ref, { rootCause: this.rootCause.trim() }, 'Root cause updated');
    this.toast.show(`Root cause saved for ${r.rca.id}`);
  }

  protected addFactor(): void {
    const r = this.selected();
    const text = this.factorText.trim();
    if (!r?.rca || !text) return;
    const fishbone = { ...r.rca.fishbone, [this.factorKey]: [...r.rca.fishbone[this.factorKey].filter((f) => f !== '–'), text] };
    if (this.store.api) { this.sendFactors(r, fishbone, 'Contributing factor added', () => { this.factorText = ''; }); return; }
    this.patchRca(r.ref, { fishbone }, `Contributing factor added (${this.factorKey})`);
    this.factorText = '';
    this.toast.show('Contributing factor added');
  }

  protected removeFactor(key: FishboneKey, factor: string): void {
    const r = this.selected();
    if (!r?.rca) return;
    const fishbone = { ...r.rca.fishbone, [key]: r.rca.fishbone[key].filter((f) => f !== factor) };
    if (this.store.api) { this.sendFactors(r, fishbone, 'Contributing factor removed'); return; }
    this.patchRca(r.ref, { fishbone }, `Contributing factor removed (${key})`);
  }

  private sendFactors(r: IeeRecord, fishbone: Record<FishboneKey, string[]>, done: string, ok?: () => void): void {
    this.send(r, { fishbone: FISHBONE_KEYS.map((category) => ({ category, causes: fishbone[category] })) }, done, ok);
  }

  protected setStatus(status: string, list?: HTMLSelectElement): void {
    const r = this.selected();
    if (!r?.rca) return;
    const s = this.statuses.find((x) => x === status) as RcaStatus | undefined;
    if (!s) return;
    if (this.store.api) {
      // The list goes back to what the RCA is when the server refuses
      this.send(r, { status: rcaStatusToApi(s) }, `${r.rca.id} set to ${s}`, undefined, () => { if (list) list.value = this.store.find(r.ref)?.rca?.status ?? ''; });
      return;
    }
    this.patchRca(r.ref, { status: s, closureDate: s === 'Completed' ? dateTimeLabel().replace(',', '') : r.rca.closureDate }, `RCA status set to ${s}`);
    this.toast.show(`${r.rca.id} set to ${s}`);
  }

  protected openNew(): void {
    this.newRca = { ...EMPTY_RCA, ref: this.candidates()[0]?.ref ?? '' };
    this.newSubmitted.set(false);
    this.drawerOpen.set(true);
  }

  protected newInvalid(field: keyof NewRcaForm): boolean {
    return this.newSubmitted() && !String(this.newRca[field]).trim();
  }

  protected saveNew(): void {
    this.newSubmitted.set(true);
    const f = this.newRca;
    if (!f.ref || !f.owner || !f.rootCause.trim()) return;
    const r = this.store.find(f.ref);
    if (this.store.api) {
      if (r) this.store.create<{ rootCause: { number: string } }>('root-causes', '', r.id!, { relatedRecord: r.id, owner: f.owner, status: rcaStatusToApi(f.status), rootCause: f.rootCause.trim() }, (saved) => {
        this.store.selectedRef.set(f.ref);
        this.drawerOpen.set(false);
        this.toast.show(`${saved.rootCause.number} created`);
      });
      return;
    }
    const now = dateTimeLabel().replace(',', '');
    const id = `RCA-${f.ref.replace(/\D/g, '')}`;
    const empty = Object.fromEntries(FISHBONE_KEYS.map((k) => [k, [] as string[]])) as unknown as Record<FishboneKey, string[]>;
    this.store.update(f.ref, (x) => ({
      ...x,
      // A record needs an investigation to appear in the lifecycle lists
      inv: x.inv ?? { phase: 'Analysis', owner: f.owner, startTime: new Date().toISOString().slice(0, 16), type: 'Technical', severity: x.priority, currentPhase: 'Data Analysis', notes: '', age: '0h 00m' },
      rca: {
        id, status: f.status, owner: f.owner, date: now, closureDate: f.status === 'Completed' ? now : '–', fishbone: empty,
        whys: Array.from({ length: 5 }, () => ({ q: '', a: '' })), rootCause: f.rootCause.trim(), downtime: '–', impact: '–', recurrenceRisk: 'Medium'
      },
      history: [...x.history, { at: now, text: `${id} created`, by: f.owner }]
    }));
    this.store.selectedRef.set(f.ref);
    this.drawerOpen.set(false);
    this.toast.show(`${id} created`);
  }

  private patchRca(ref: string, patch: Partial<NonNullable<IeeRecord['rca']>>, note: string): void {
    this.store.update(ref, (x) => ({
      ...x, rca: { ...x.rca!, ...patch }, history: [...x.history, { at: dateTimeLabel(), text: note, by: 'Demo Admin' }]
    }));
  }
}
