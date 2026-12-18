import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DateScopeService } from 'shared-ui';
import { RouterLink } from '@angular/router';
import {
  ChartColumn, ChartColumnIncreasing, CircleCheck, ClipboardList, ExternalLink, Funnel, Hourglass, Leaf, LucideAngularModule, LucideIconData, Network,
  Package, Plus, RefreshCw, Search, Settings, Target, Trash2, Users, X
} from 'lucide-angular';
import { Kpi, MkKpis, MkPageHead, MkToast, Toast, dateTimeLabel, num } from '../../../kit';
import { FISHBONE_KEYS, FishboneKey, IeeRecord, PEOPLE, RCA_STATUSES, Why } from '../iee-data';
import { IEE_BASE, IEE_CRUMBS, IeeExtraView, IeePager, IeeStatus, IeeStore, IeeTabs, IeeView, avatarOf, ieeTone, isoDateLabel, pageRows, zeroBase } from '../iee-common';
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
  protected readonly statuses = RCA_STATUSES;
  protected readonly people = PEOPLE;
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
  protected readonly selected = this.store.selected;

  protected readonly kpis = computed<Kpi[]>(() => {
    const rows = this.withRca();
    const count = (s: string) => rows.filter((r) => r.rca!.status === s).length;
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
  protected factorKey: FishboneKey = 'Man (People)';
  protected factorText = '';

  /* ----- New RCA drawer ----- */
  protected readonly drawerOpen = signal(false);
  protected newRca: NewRcaForm = { ...EMPTY_RCA };
  protected readonly newSubmitted = signal(false);
  protected readonly candidates = computed(() => this.store.records().filter((r) => !r.rca && r.status !== 'Closed'));

  constructor() {
    // New header date range: back to page 1
    effect(() => {
      this.dateScope.value();
      untracked(() => this.page.set(1));
    });
    effect(() => {
      const rca = this.selected()?.rca;
      untracked(() => {
        this.whys = rca ? rca.whys.map((w) => ({ ...w })) : [];
        this.rootCause = rca?.rootCause ?? '';
        this.whysSubmitted.set(false);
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
    return this.whys.every((w) => w.q.trim() && w.a.trim());
  }

  protected saveWhys(): void {
    this.whysSubmitted.set(true);
    const r = this.selected();
    if (!r?.rca || !this.whysComplete()) return;
    this.patchRca(r.ref, { whys: this.whys.map((w) => ({ q: w.q.trim(), a: w.a.trim() })) }, '5 Whys updated');
    this.toast.show(`5 Whys saved for ${r.rca.id}`);
  }

  protected resetWhys(): void {
    this.whys = this.selected()?.rca?.whys.map((w) => ({ ...w })) ?? [];
    this.whysSubmitted.set(false);
  }

  protected saveRootCause(): void {
    const r = this.selected();
    if (!r?.rca) return;
    if (!this.rootCause.trim()) {
      this.toast.show('Root cause cannot be empty');
      return;
    }
    this.patchRca(r.ref, { rootCause: this.rootCause.trim() }, 'Root cause updated');
    this.toast.show(`Root cause saved for ${r.rca.id}`);
  }

  protected addFactor(): void {
    const r = this.selected();
    const text = this.factorText.trim();
    if (!r?.rca || !text) return;
    const fishbone = { ...r.rca.fishbone, [this.factorKey]: [...r.rca.fishbone[this.factorKey].filter((f) => f !== '–'), text] };
    this.patchRca(r.ref, { fishbone }, `Contributing factor added (${this.factorKey})`);
    this.factorText = '';
    this.toast.show('Contributing factor added');
  }

  protected removeFactor(key: FishboneKey, factor: string): void {
    const r = this.selected();
    if (!r?.rca) return;
    const fishbone = { ...r.rca.fishbone, [key]: r.rca.fishbone[key].filter((f) => f !== factor) };
    this.patchRca(r.ref, { fishbone }, `Contributing factor removed (${key})`);
  }

  protected setStatus(status: string): void {
    const r = this.selected();
    if (!r?.rca) return;
    const s = this.statuses.find((x) => x === status);
    if (!s) return;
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
