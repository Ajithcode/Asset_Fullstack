import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DateScopeService } from 'shared-ui';
import { RouterLink } from '@angular/router';
import {
  ChartColumnIncreasing, CircleCheck, Clock, Download, EllipsisVertical, Flag, Hourglass, Layers, LayoutGrid, List, LucideAngularModule, Paperclip,
  Pencil, Plus, RefreshCw, Search, Upload, Wrench, X, TriangleAlert
} from 'lucide-angular';
import { Kpi, MkKpis, MkPageHead, MkToast, Toast, dateTimeLabel, num } from '../../../kit';
import { IeeRecord, InvPhase, Preliminary, REC_TYPES } from '../iee-data';
import {
  Filled, IEE_BASE, IEE_CRUMBS, IeeExtraView, IeePager, IeeStatus, IeeStore, IeeTabs, IeeType, IeeView, KIND_ICONS, avatarOf, downloadText, ieeTone,
  isoDateLabel, isoDateTimeLabel, pageRows, zeroBase
} from '../iee-common';
import { average, figure, fromLocal, lately } from '../iee-api';
import { AVG_INVESTIGATION, EMPTY_START, INVESTIGATION_KPI_BASE, INV_DETAIL_TABS, InvDetailTab, InvForm, StartForm } from './investigation.data';

const NEXT_PHASE: Record<InvPhase, InvPhase> = {
  Investigation: 'Analysis', 'In Progress': 'Analysis', 'Awaiting Input': 'Analysis', Cancelled: 'Cancelled', Analysis: 'Audit', Audit: 'Completed', Completed: 'Completed'
};
const EMPTY_PRELIM: Preliminary = { state: '', faultCode: '', temperature: '', pressure: '', runHours: '', observation: '' };

@Component({
  selector: 'sps-issue-exception-investigation',
  standalone: true,
  imports: [FormsModule, RouterLink, LucideAngularModule, MkPageHead, MkKpis, MkToast, IeeTabs, IeeExtraView, IeeType, IeeStatus, IeePager],
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../iee-common.css', './investigation.css'],
  templateUrl: './investigation.html'
})
export class InvestigationPage {
  protected readonly store = inject(IeeStore);
  private readonly toast = inject(Toast);
  /** Date range chosen in the header (by the record's created date) */
  private readonly dateScope = inject(DateScopeService);

  protected readonly crumbs = [...IEE_CRUMBS, { label: 'Investigation' }];
  protected readonly base = IEE_BASE;
  protected readonly icons = {
    Wrench, CircleCheck, Plus, Search, List, LayoutGrid, Pencil, EllipsisVertical, X, Download, Upload, Paperclip, Clock, TriangleAlert, Layers, ChartColumnIncreasing
  };
  protected readonly kindIcons = KIND_ICONS;
  protected readonly types = REC_TYPES;
  protected readonly priorities = this.store.priorities;
  protected readonly phases = this.store.invPhases;
  protected readonly invTypes = this.store.invTypes;
  protected readonly currentPhases = this.store.currentPhases;
  protected readonly people = this.store.people;
  protected readonly detailTabs = INV_DETAIL_TABS;
  protected readonly avatarOf = avatarOf;
  protected readonly tone = ieeTone;
  protected readonly isoDateLabel = isoDateLabel;
  protected readonly isoDateTimeLabel = isoDateTimeLabel;

  protected readonly view = signal<IeeView>('main');
  protected readonly detailTab = signal<InvDetailTab>('investigation');

  /* ----- list ----- */
  protected readonly search = signal('');
  protected readonly type = signal('All');
  protected readonly priority = signal('All');
  protected readonly phase = signal('All');
  protected readonly layout = signal<'list' | 'grid'>('list');
  protected readonly page = signal(1);
  protected readonly size = signal(10);
  protected readonly menuRef = signal<string | null>(null);
  protected readonly checked = signal<Set<string>>(new Set());

  /** Records with an investigation */
  private readonly withInv = computed(() => this.store.lifecycle().filter((r) => !!r.inv));
  protected readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    return this.withInv().filter((r) => this.dateScope.matches(r.createdOn) &&
      (this.type() === 'All' || r.type === this.type()) &&
      (this.priority() === 'All' || r.priority === this.priority()) &&
      (this.phase() === 'All' || r.inv?.phase === this.phase()) &&
      (!q || `${r.ref} ${r.title} ${r.asset} ${r.inv?.owner}`.toLowerCase().includes(q))
    );
  });
  protected readonly paged = computed(() => pageRows(this.filtered(), this.page(), this.size()));
  protected readonly selected = computed(() => (this.store.selected()?.inv ? this.store.selected() : this.withInv()[0] ?? null));

  protected readonly kpis = computed<Kpi[]>(() => {
    const rows = this.withInv().filter((r) => this.dateScope.matches(r.createdOn));
    const count = (fn: (r: IeeRecord) => boolean) => rows.filter(fn).length;
    if (this.store.api) {
      const phases = (...p: InvPhase[]) => num(count((r) => p.includes(r.inv!.phase)));
      const all = this.store.lifecycle().filter((r) => this.dateScope.matches(r.createdOn));
      return [
        { label: 'Under Investigation', value: num(count((r) => r.inv!.phase !== 'Completed' && r.inv!.phase !== 'Cancelled')), icon: Search, tone: 'white' },
        { label: 'In Progress', value: phases('Investigation', 'In Progress', 'Analysis', 'Audit'), icon: RefreshCw, tone: 'white' },
        { label: 'Awaiting Input', value: phases('Awaiting Input'), icon: Hourglass, tone: 'white' },
        { label: 'Root Cause Identified', value: num(all.filter((r) => r.rca?.status === 'Completed').length), icon: CircleCheck, tone: 'white' },
        { label: 'Avg. Investigation Time', value: figure(average(rows.filter((r) => r.inv!.phase === 'Completed').map((r) => r.inv!.hours)), ' hrs'), icon: Clock, tone: 'white' },
        { label: 'Closed (7 Days)', value: num(all.filter((r) => lately(r.closedAt)).length), icon: Flag, tone: 'white' }
      ];
    }
    // The base figures are for all dates; a header date range counts only its records
    const b = this.dateScope.isAll() ? INVESTIGATION_KPI_BASE : zeroBase(INVESTIGATION_KPI_BASE);
    return [
      { label: 'Under Investigation', value: num(b.under + count((r) => r.inv?.phase !== 'Completed')), icon: Search, tone: 'white' },
      { label: 'In Progress', value: num(b.inProgress + count((r) => r.inv?.phase === 'Investigation')), icon: RefreshCw, tone: 'white' },
      { label: 'Awaiting Input', value: num(b.awaiting + count((r) => r.inv?.phase === 'Audit')), icon: Hourglass, tone: 'white' },
      { label: 'Root Cause Identified', value: num(b.rootCause + count((r) => r.rca?.status === 'Completed')), icon: CircleCheck, tone: 'white' },
      { label: 'Avg. Investigation Time', value: AVG_INVESTIGATION, icon: Clock, tone: 'white' },
      { label: 'Closed (7 Days)', value: num(b.closed + count((r) => r.closure?.status === 'Closed')), icon: Flag, tone: 'white' }
    ];
  });

  /* ----- investigation form (detail panel) ----- */
  protected form: InvForm = this.formOf(null);
  protected readonly formSubmitted = signal(false);
  private readonly filled = new Filled<InvForm>(this.store.api);

  /* ----- preliminary analysis (typed in here in api mode) ----- */
  protected readonly prelimRef = signal<string | null>(null);
  protected prelim: Preliminary = { ...EMPTY_PRELIM };

  /* ----- start investigation drawer ----- */
  protected readonly drawerOpen = signal(false);
  protected start: StartForm = { ...EMPTY_START };
  protected readonly startSubmitted = signal(false);
  /** Records that are not under investigation yet */
  protected readonly candidates = computed(() => this.store.records().filter((r) => (!r.inv || r.inv.phase === 'Cancelled') && r.status !== 'Closed' && r.status !== 'Cancelled'));

  constructor() {
    this.store.open();
    // New header date range: back to page 1
    effect(() => {
      this.dateScope.value();
      untracked(() => this.page.set(1));
    });
    // Reload the form whenever another record is selected
    effect(() => {
      const r = this.selected();
      untracked(() => {
        const form = this.filled.fill(r?.ref, this.form, this.formOf(r));
        if (form === this.form) return;
        this.form = form;
        this.formSubmitted.set(false);
      });
    });
  }

  protected setFilter(sig: { set: (v: string) => void }, value: string): void {
    sig.set(value);
    this.page.set(1);
  }

  protected select(r: IeeRecord, tab?: InvDetailTab): void {
    this.store.selectedRef.set(r.ref);
    if (tab) this.detailTab.set(tab);
    this.menuRef.set(null);
  }

  protected toggleCheck(ref: string, on: boolean): void {
    const next = new Set(this.checked());
    if (on) next.add(ref); else next.delete(ref);
    this.checked.set(next);
  }

  protected toggleAll(on: boolean): void {
    this.checked.set(on ? new Set(this.paged().map((r) => r.ref)) : new Set());
  }

  protected allChecked(): boolean {
    return this.paged().length > 0 && this.paged().every((r) => this.checked().has(r.ref));
  }

  protected advance(r: IeeRecord): void {
    if (!r.inv) return;
    const next = NEXT_PHASE[r.inv.phase];
    if (this.store.api) { this.setPhase(r, next); return; }
    this.store.update(r.ref, (x) => ({
      ...x, inv: { ...x.inv!, phase: next },
      history: [...x.history, { at: dateTimeLabel(), text: `Investigation moved to ${next}`, by: 'Demo Admin' }]
    }));
    this.menuRef.set(null);
    this.toast.show(`${r.ref} moved to ${next}`);
  }

  /** Api mode: any phase, e.g. Awaiting Input */
  protected setPhase(r: IeeRecord, phase: InvPhase): void {
    this.store.change('investigations', r.inv!.id!, r.id!, { status: phase }, () => {
      this.menuRef.set(null);
      this.toast.show(`${r.ref} moved to ${phase}`);
    });
  }

  protected editPrelim(r: IeeRecord): void {
    const p = r.prelim ?? EMPTY_PRELIM;
    this.prelim = Object.fromEntries(Object.entries(p).map(([k, v]) => [k, v === '–' ? '' : v])) as unknown as Preliminary;
    this.prelimRef.set(r.ref);
  }

  protected savePrelim(r: IeeRecord): void {
    const p = this.prelim;
    const preliminary = { operatingState: p.state, faultCode: p.faultCode, temperature: p.temperature, pressure: p.pressure, runHours: p.runHours, observation: p.observation };
    this.store.change('investigations', r.inv!.id!, r.id!, { preliminary }, () => {
      this.prelimRef.set(null);
      this.toast.show(`Preliminary analysis of ${r.ref} saved`);
    });
  }

  protected saveForm(): void {
    this.formSubmitted.set(true);
    const r = this.selected();
    if (!r || !this.form.owner || !this.form.startTime) return;
    if (this.store.api) {
      const f = this.form;
      const i = r.inv!;
      this.store.change('investigations', i.id!, r.id!, {
        owner: f.owner === i.ownerKey ? null : f.owner, startedAt: f.startTime === i.startTime ? null : fromLocal(f.startTime), investigationType: f.type, severity: f.severity,
        currentPhase: f.currentPhase || null, notes: f.notes.trim()
      }, () => { this.resetForm(); this.toast.show(`Investigation ${r.ref} saved`); });
      return;
    }
    this.store.update(r.ref, (x) => ({
      ...x, inv: { ...x.inv!, ...this.form },
      history: [...x.history, { at: dateTimeLabel(), text: 'Investigation details updated', by: 'Demo Admin' }]
    }));
    this.toast.show(`Investigation ${r.ref} saved`);
  }

  protected resetForm(): void {
    this.form = this.filled.again(this.selected()?.ref, this.formOf(this.selected()));
    this.formSubmitted.set(false);
  }

  protected addEvidence(event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    const r = this.selected();
    if (!file || !r) return;
    if (this.store.api) {
      input.value = '';
      this.store.attach(r, 'investigations', file, () => this.toast.show(`${file.name} added as evidence`));
      return;
    }
    const added = dateTimeLabel().replace(/ \d{4},/, '');
    this.store.update(r.ref, (x) => ({
      ...x, evidence: [...(x.evidence ?? []), { name: file.name, source: 'Upload', addedOn: added, kind: file.type.startsWith('image') ? 'photo' : 'doc' }]
    }));
    input.value = '';
    this.toast.show(`${file.name} added as evidence`);
  }

  protected download(name: string, url?: string | null): void {
    if (this.store.api) { this.store.openFile({ name, url }); return; }
    downloadText(`${name.replace(/\W+/g, '_')}.txt`, `${name}\nRecord: ${this.selected()?.ref ?? ''}`);
    this.toast.show(`Downloading ${name}`);
  }

  protected openStart(): void {
    this.start = { ...EMPTY_START, ref: this.candidates()[0]?.ref ?? '', ...(this.store.api ? { type: this.invTypes()[0] ?? '' } : {}) };
    this.startSubmitted.set(false);
    this.drawerOpen.set(true);
  }

  protected startInvalid(field: keyof StartForm): boolean {
    return this.startSubmitted() && !String(this.start[field]).trim();
  }

  protected saveStart(): void {
    this.startSubmitted.set(true);
    const s = this.start;
    if (!s.ref || !s.owner || !s.type || !s.severity) return;
    const severity = s.severity;
    const r = this.store.find(s.ref);
    if (this.store.api) {
      if (r) this.store.create('investigations', '', r.id!, { record: r.id, owner: s.owner, investigationType: s.type, severity, notes: s.notes.trim() || null }, () => {
        this.store.selectedRef.set(s.ref);
        this.drawerOpen.set(false);
        this.toast.show(`Investigation started for ${s.ref}`);
      });
      return;
    }
    const now = dateTimeLabel();
    this.store.update(s.ref, (x) => ({
      ...x, status: 'In Progress',
      inv: { phase: 'Investigation', owner: s.owner, startTime: new Date().toISOString().slice(0, 16), type: s.type, severity, currentPhase: 'Evidence Collection', notes: s.notes, age: '0h 00m' },
      evidence: [],
      timeline: [
        { label: 'Investigation Started', detail: `${now} – By ${s.owner}`, state: 'done' },
        { label: 'Evidence Collected', detail: 'In progress', state: 'current' },
        { label: 'Analysis In Progress', detail: 'Pending', state: 'todo' },
        { label: 'RCA & Recommendations (Next)', detail: 'Pending', state: 'todo' }
      ],
      history: [...x.history, { at: now, text: 'Investigation started', by: s.owner }]
    }));
    this.store.selectedRef.set(s.ref);
    this.drawerOpen.set(false);
    this.toast.show(`Investigation started for ${s.ref}`);
  }

  private formOf(r: IeeRecord | null): InvForm {
    const i = r?.inv;
    return {
      owner: i?.ownerKey ?? i?.owner ?? '', startTime: i?.startTime ?? '', type: i?.type ?? 'Technical',
      severity: i?.severity ?? 'Medium', currentPhase: i?.currentPhase ?? 'Evidence Collection', notes: i?.notes ?? ''
    };
  }
}
