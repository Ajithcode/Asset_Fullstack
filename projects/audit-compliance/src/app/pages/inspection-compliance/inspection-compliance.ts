import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DateScopeService, SiteScopeService, siteOfLocation } from 'shared-ui';
import {
  CalendarDays, ChartColumn, ChartPie, Check, CircleCheck, CircleX, ClipboardCheck, ClipboardList, Download, EllipsisVertical, FilePen, FileText,
  History, Info, LucideAngularModule, Maximize2, Pencil, Plus, RefreshCw, Search, Settings, ShieldCheck, TriangleAlert, Upload, X, CircleAlert
} from 'lucide-angular';
import { CartesianChart, DonutChart, Kpi, MkCard, MkKpis, MkPageHead, MkToast, RA_COLORS, Toast, downloadCsv, nextId, num, pct } from '../../kit';
import { CP_TODAY, CpPager, CpStatus, CpThumb, CpTone, addDays, breakdown, isoLabel, pageRows, thumbOf } from '../capa-management/cp-common';
import {
  CHECK_RESULTS, CheckItem, CheckResult, Compliance, DUE_NEXT_30, EMPTY_INS_FORM, INSPECTORS, INS_ASSETS, INS_LOCATIONS, INS_PLANS, INS_SEED, INS_STATUSES,
  INS_TYPES, InsDetailTab, InsForm, InsPlan, InsStatus, InsType, InsView, Inspection, OVERDUE_PLANNED, checklistItems, outcomeOf
} from './inspection-compliance.data';
import { AcApi, ImportResult, LIVE, distinct, fill, importNote, seg, withDefaults } from '../../api/ac-api';
import { LogEntry, historyLines } from '../../api/capa-live';

const PATH = 'inspection-compliance/inspections';
type SentAsset = { code: string; name: string; category: string | null };
interface Detail { inspection: { id: string }; correctiveActions: { id: string; status: string }[]; history: LogEntry[]; }

function withPicture<T>(sent: object): T {
  const r = sent as { asset: SentAsset };
  return { ...withDefaults({ location: '–', inspector: '–', actual: null, history: [] } as object, r), asset: { ...r.asset, kind: thumbOf(r.asset.name, r.asset.category) } } as T;
}

const TYPE_TONES: Record<InsType, CpTone> = { Safety: 'purple', Statutory: 'purple', Preventive: 'blue', Regulatory: 'purple', Operational: 'amber' };
const STATUS_TONES: Record<InsStatus, CpTone> = { Closed: 'blue', 'Action Open': 'amber', 'In Progress': 'amber', Scheduled: 'purple' };

@Component({
  selector: 'ac-inspection-compliance',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkKpis, MkCard, MkToast, DonutChart, CartesianChart, CpPager, CpStatus, CpThumb],
  styleUrls: ['../../shared/mnt-base.css', '../../kit/kit.css', '../capa-management/cp-common.css', './inspection-compliance.css'],
  templateUrl: './inspection-compliance.html'
})
export class InspectionCompliancePage {
  private readonly toast = inject(Toast);
  private readonly api = inject(AcApi);
  /** Date range chosen in the header (inspections, by the date performed; not yet performed ones stay) */
  private readonly dateScope = inject(DateScopeService);
  private readonly siteScope = inject(SiteScopeService);

  protected readonly crumbs = [{ label: 'Audit & Compliance', link: '/audit-compliance' }, { label: 'Inspection Compliance' }];
  protected readonly icons = {
    ClipboardCheck, ClipboardList, Plus, Upload, Download, Settings, ShieldCheck, CircleAlert, FilePen, ChartPie, FileText, Search, Pencil,
    EllipsisVertical, Info, TriangleAlert, History, Check, CircleCheck, CircleX, Maximize2, X, CalendarDays, ChartColumn
  };
  protected readonly types = INS_TYPES;
  protected readonly statuses = INS_STATUSES;
  protected readonly locations = INS_LOCATIONS;
  protected readonly inspectors = INSPECTORS;
  protected readonly assets = INS_ASSETS;
  protected readonly results = CHECK_RESULTS;
  protected readonly isoLabel = isoLabel;
  protected readonly typeTone = (t: InsType) => TYPE_TONES[t];
  protected readonly statusTone = (s: InsStatus) => STATUS_TONES[s];
  protected readonly detailTabs: { key: InsDetailTab; label: string; icon: typeof Info }[] = [
    { key: 'details', label: 'Details', icon: Info },
    { key: 'checklist', label: 'Checklist', icon: ClipboardList },
    { key: 'findings', label: 'Findings', icon: TriangleAlert },
    { key: 'capa', label: 'Corrective Action', icon: FilePen },
    { key: 'history', label: 'History', icon: History }
  ];

  protected readonly rows = signal<Inspection[]>(INS_SEED);
  private readonly livePlans = signal<InsPlan[]>([]);
  /** Status of the corrective actions raised from the opened inspection */
  private readonly capaStates = signal<Record<string, string>>({});
  /** Inspections performed in the header date range, plus those not performed yet */
  protected readonly scoped = computed(() => this.dateScope.filter(this.siteScope.filter(this.rows(), (r) => siteOfLocation(r.location)), (r) => r.actual));
  protected readonly view = signal<InsView>('main');
  protected readonly detailTab = signal<InsDetailTab>('details');
  protected readonly selectedId = signal<string>(INS_SEED[0]?.id ?? '');
  protected readonly selected = computed(() => this.rows().find((r) => r.id === this.selectedId()) ?? null);

  /* ----- list ----- */
  protected readonly search = signal('');
  protected readonly type = signal('All');
  protected readonly status = signal('All');
  protected readonly location = signal('All');
  protected readonly inspector = signal('All');
  protected readonly page = signal(1);
  protected readonly size = signal(6);
  protected readonly menuId = signal<string | null>(null);
  protected readonly headMenu = signal(false);
  protected readonly checked = signal<Set<string>>(new Set());

  protected readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    return this.scoped().filter((r) =>
      (this.type() === 'All' || r.type === this.type()) &&
      (this.status() === 'All' || r.status === this.status()) &&
      (this.location() === 'All' || r.location === this.location()) &&
      (this.inspector() === 'All' || r.inspector === this.inspector()) &&
      (!q || `${r.id} ${r.asset.code} ${r.asset.name} ${r.location} ${r.inspector}`.toLowerCase().includes(q)));
  });
  protected readonly paged = computed(() => pageRows(this.filtered(), this.page(), this.size()));
  protected readonly offset = computed(() => {
    const last = Math.max(1, Math.ceil(this.filtered().length / this.size()));
    return (Math.min(this.page(), last) - 1) * this.size();
  });

  /** What is due: the plans and the inspections waiting to be performed */
  private readonly due = computed(() => {
    if (!LIVE) return { soon: DUE_NEXT_30, overdue: OVERDUE_PLANNED };
    const waiting = this.scoped().filter((r) => !r.actual && r.status !== 'Closed').map((r) => r.planned);
    const days = [...waiting, ...this.siteScope.filter(this.livePlans(), (p) => siteOfLocation(p.location)).map((p) => p.nextDue)];
    return { soon: days.filter((d) => d >= CP_TODAY && d <= addDays(CP_TODAY, 30)).length, overdue: days.filter((d) => d < CP_TODAY).length };
  });

  protected readonly kpis = computed<Kpi[]>(() => {
    const rows = this.scoped();
    const total = rows.length || 1;
    const comp = (c: Compliance) => rows.filter((r) => r.compliance === c).length;
    const inProgress = rows.filter((r) => r.status === 'In Progress').length;
    const share = (n: number) => `(${pct((n / total) * 100)})`;
    return [
      { label: 'Total Inspections', value: num(rows.length), icon: ClipboardList, tone: 'purple' },
      { label: 'Compliant', value: num(comp('Compliant')), suffix: share(comp('Compliant')), icon: CircleCheck, tone: 'green' },
      { label: 'In Progress', value: num(inProgress), suffix: share(inProgress), icon: RefreshCw, tone: 'amber' },
      { label: 'Non-Compliant', value: num(comp('Non-Compliant')), suffix: share(comp('Non-Compliant')), icon: TriangleAlert, tone: 'red' },
      { label: 'Due Next 30 Days', value: num(this.due().soon), icon: CalendarDays, tone: 'purple' },
      { label: 'Overdue', value: num(this.due().overdue), icon: ClipboardList, tone: 'red' }
    ];
  });

  /* ----- selected record ----- */
  protected readonly counts = computed(() => {
    const list = this.selected()?.checklist ?? [];
    const n = (r: CheckResult) => list.filter((c) => c.result === r).length;
    return { pass: n('Pass'), fail: n('Fail'), na: n('N/A'), pending: n('Pending'), total: list.length };
  });
  protected readonly summarySlices = computed(() => {
    const c = this.counts();
    return [
      { name: 'Compliant', value: c.pass, color: '#16a34a' },
      { name: 'Non-Compliant', value: c.fail, color: RA_COLORS.red },
      { name: 'Not Applicable', value: c.na, color: RA_COLORS.grey },
      { name: 'Pending', value: c.pending, color: '#e5e7eb' }
    ];
  });
  protected readonly compliancePct = computed(() => {
    const c = this.counts();
    const assessed = c.pass + c.fail;
    return assessed ? `${Math.round((c.pass / assessed) * 100)}%` : '–';
  });
  protected readonly findings = computed(() => (this.selected()?.checklist ?? []).filter((c) => c.result === 'Fail'));
  protected readonly nextActions = computed(() => {
    const r = this.selected();
    if (!r) return [];
    const done = r.status === 'Closed';
    switch (r.compliance) {
      case 'Compliant':
        return [
          { label: 'Close inspection record', done }, { label: 'Update compliance register', done },
          { label: 'Archive inspection evidence', done }, { label: 'No corrective action required', done: true }
        ];
      case 'Non-Compliant':
        return [
          { label: 'Raise corrective action for findings', done: r.capas.length > 0 }, { label: 'Notify asset owner', done: r.capas.length > 0 },
          { label: 'Schedule re-inspection', done: false }, { label: 'Update compliance register', done: false }
        ];
      case 'Partial':
        return [
          { label: 'Complete remaining checklist items', done: false }, { label: 'Record findings', done: this.counts().fail > 0 },
          { label: 'Submit inspection result', done: false }
        ];
      default:
        return [{ label: 'Perform inspection on planned date', done: false }, { label: 'Fill in checklist', done: false }];
    }
  });

  /** Editable copy of the selected checklist (radio buttons) */
  protected draft: CheckResult[] = [];

  /* ----- secondary views ----- */
  protected get dueNote(): string {
    return `${this.due().soon} due in the next 30 days · ${this.due().overdue} overdue`;
  }
  protected readonly plans = computed(() => (LIVE ? this.siteScope.filter(this.livePlans(), (p) => siteOfLocation(p.location)) : INS_PLANS).map((p) => ({
    ...p, state: p.nextDue < CP_TODAY ? 'Overdue' : p.nextDue <= addDays(CP_TODAY, 30) ? 'Due Soon' : 'Scheduled'
  })));
  protected readonly templates = computed(() => this.types.map((t) => ({
    type: t, name: `${t} Inspection Checklist`, items: checklistItems(t), used: this.scoped().filter((r) => r.type === t).length
  })));
  protected readonly openTemplate = signal<InsType | null>(null);
  protected readonly findingRows = computed(() => this.scoped().filter((r) => r.compliance === 'Non-Compliant' || (r.compliance === 'Partial' && r.checklist.some((c) => c.result === 'Fail'))));
  protected readonly fPage = signal(1);
  protected readonly fSize = signal(6);
  protected readonly fPaged = computed(() => pageRows(this.findingRows(), this.fPage(), this.fSize()));
  protected readonly complianceSlices = computed(() => {
    const n = (c: Compliance) => this.scoped().filter((r) => r.compliance === c).length;
    return [
      { name: 'Compliant', value: n('Compliant'), color: '#16a34a' },
      { name: 'Non-Compliant', value: n('Non-Compliant'), color: RA_COLORS.red },
      { name: 'Partial', value: n('Partial'), color: RA_COLORS.orange },
      { name: 'Pending', value: n('Pending'), color: RA_COLORS.grey }
    ];
  });
  protected readonly overallRate = computed(() => {
    const done = this.scoped().filter((r) => r.compliance === 'Compliant' || r.compliance === 'Non-Compliant');
    return done.length ? pct((done.filter((r) => r.compliance === 'Compliant').length / done.length) * 100) : '–';
  });
  protected readonly byType = computed(() => breakdown(this.scoped(), (r) => r.type, (r) => r.compliance === 'Compliant')
    .map((b) => ({ ...b, rate: b.total ? Math.round((b.closed / b.total) * 100) : 0 })));
  protected readonly byLocation = computed(() => breakdown(this.scoped(), (r) => r.location, (r) => r.compliance === 'Compliant')
    .map((b) => ({ ...b, rate: b.total ? Math.round((b.closed / b.total) * 100) : 0 })));
  /** Inspections per month (last 6 months) by outcome */
  protected readonly monthly = computed(() => {
    const months: string[] = [];
    const [y, m] = CP_TODAY.split('-').map(Number);
    for (let k = 5; k >= 0; k--) {
      const d = new Date(Date.UTC(y!, m! - 1 - k, 1));
      months.push(d.toISOString().slice(0, 7));
    }
    const done = this.scoped().filter((r) => r.actual);
    const count = (mo: string, c: Compliance) => done.filter((r) => r.actual!.startsWith(mo) && r.compliance === c).length;
    return {
      labels: months.map((mo) => new Date(`${mo}-01T00:00:00Z`).toLocaleDateString('en-GB', { month: 'short', timeZone: 'UTC' })),
      series: [
        { name: 'Compliant', values: months.map((mo) => count(mo, 'Compliant')), color: '#16a34a' },
        { name: 'Partial', values: months.map((mo) => count(mo, 'Partial')), color: RA_COLORS.orange },
        { name: 'Non-Compliant', values: months.map((mo) => count(mo, 'Non-Compliant')), color: RA_COLORS.red }
      ]
    };
  });

  /* ----- drawer ----- */
  protected readonly drawerOpen = signal(false);
  protected readonly editingId = signal<string | null>(null);
  protected readonly submitted = signal(false);
  protected form: InsForm = { ...EMPTY_INS_FORM };

  /** Plan the new inspection is scheduled from */
  private planId: string | null = null;

  /* ----- live data ----- */
  private async loadRows(): Promise<void> {
    const [rows, plans] = await Promise.all([this.api.all<object>(PATH), this.api.all<object>('inspection-compliance/plans')]);
    const old = new Map(this.rows().map((r) => [r.id, r]));
    this.rows.set(rows.map((r) => withPicture<Inspection>(r)).map((r) => ({ ...r, history: old.get(r.id)?.history ?? [] })));
    this.livePlans.set(plans.map((p) => withPicture<InsPlan>(p)));
    this.fillPlaces();
  }

  private fillPlaces(): void {
    fill(INS_LOCATIONS, distinct([...INS_LOCATIONS, ...this.rows().map((r) => r.location), ...this.livePlans().map((p) => p.location)]).filter((l) => l !== '–'));
    fill(INSPECTORS, distinct([...INSPECTORS, ...this.rows().map((r) => r.inspector), ...this.livePlans().map((p) => p.inspector)]).filter((n) => n !== '–'));
  }

  private startLive(): void {
    fill(INS_LOCATIONS, []);
    fill(INSPECTORS, []);
    void this.api.read(async () => {
      const o = await this.api.get<{ assets: SentAsset[]; inspectors: { name: string }[]; places: { locations: string[] } }>('inspection-compliance/options');
      fill(INS_ASSETS, o.assets.map((a) => ({ code: a.code, name: a.name, kind: thumbOf(a.name, a.category) })));
      fill(INS_LOCATIONS, [...INS_LOCATIONS, ...o.places.locations]);
      fill(INSPECTORS, [...INSPECTORS, ...o.inspectors.map((u) => u.name)]);
      this.fillPlaces();
    });
    void this.api.read(async () => {
      await this.loadRows();
      if (!this.selected()) this.selectedId.set(this.rows()[0]?.id ?? '');
    });
    effect(() => {
      const id = this.selectedId();
      if (id) untracked(() => void this.api.read(async () => this.put(await this.api.get<Detail>(`${PATH}/${seg(id)}`))));
    });
  }

  /** Puts the answer of a change in the list (a new inspection on top) and returns its row */
  private put(d: Detail): Inspection {
    const row = { ...withPicture<Inspection>(d.inspection), history: historyLines(d.history) };
    this.rows.update((list) => (list.some((r) => r.id === row.id) ? list.map((r) => (r.id === row.id ? row : r)) : [row, ...list]));
    this.capaStates.update((s) => ({ ...s, ...Object.fromEntries(d.correctiveActions.map((a) => [a.id, a.status])) }));
    return row;
  }

  protected capaStatus(id: string): string {
    return LIVE ? this.capaStates()[id] ?? 'Open' : 'In Progress';
  }

  constructor() {
    if (LIVE) this.startLive();
    // New header date range: back to page 1, and untick inspections out of range
    effect(() => {
      this.dateScope.value();
      untracked(() => {
        this.page.set(1);
        this.fPage.set(1);
        const inScope = new Set(this.scoped().map((r) => r.id));
        this.checked.update((set) => new Set([...set].filter((id) => inScope.has(id))));
      });
    });
    // Reset the radio draft whenever another record is selected or the record changes
    effect(() => {
      const r = this.selected();
      untracked(() => (this.draft = r ? r.checklist.map((c) => c.result) : []));
    });
  }

  protected setFilter(sig: { set: (v: string) => void }, value: string): void {
    sig.set(value);
    this.page.set(1);
  }

  protected select(r: Inspection, tab?: InsDetailTab): void {
    this.selectedId.set(r.id);
    if (tab) this.detailTab.set(tab);
    this.menuId.set(null);
  }

  protected openFromView(r: Inspection, tab: InsDetailTab): void {
    this.select(r, tab);
    this.view.set('main');
  }

  protected toggleCheck(id: string, on: boolean): void {
    const next = new Set(this.checked());
    if (on) next.add(id); else next.delete(id);
    this.checked.set(next);
  }

  protected toggleAll(on: boolean): void {
    const next = new Set(this.checked());
    this.paged().forEach((r) => (on ? next.add(r.id) : next.delete(r.id)));
    this.checked.set(next);
  }

  protected allChecked(): boolean {
    return this.paged().length > 0 && this.paged().every((r) => this.checked().has(r.id));
  }

  private patch(id: string, fn: (r: Inspection) => Inspection, note?: string, by = 'Demo Admin'): void {
    this.rows.update((list) => list.map((r) => {
      if (r.id !== id) return r;
      const next = fn(r);
      return note ? { ...next, history: [...next.history, { at: isoLabel(CP_TODAY), text: note, by }] } : next;
    }));
  }

  protected submitChecklist(): void {
    const r = this.selected();
    if (!r) return;
    const list: CheckItem[] = r.checklist.map((c, i) => ({ ...c, result: this.draft[i] ?? c.result }));
    if (LIVE) {
      void this.api.run(async () => {
        const row = this.put(await this.api.put<Detail>(`${PATH}/${seg(r.id)}/checklist`, { results: list.map((c) => c.result) }));
        return `${r.id}: ${row.compliance} (${row.status})`;
      });
      return;
    }
    const out = outcomeOf(list);
    this.patch(r.id, (x) => ({ ...x, checklist: list, ...out, actual: out.compliance === 'Pending' ? x.actual : x.actual ?? CP_TODAY }),
      `Checklist submitted – ${out.compliance}`, r.inspector);
    this.toast.show(`${r.id}: ${out.compliance} (${out.status})`);
  }

  protected markAll(result: CheckResult): void {
    this.draft = this.draft.map(() => result);
  }

  protected raiseCapa(r: Inspection): void {
    if (LIVE) {
      this.menuId.set(null);
      void this.api.run(async () => {
        const row = this.put(await this.api.post<Detail>(`${PATH}/${seg(r.id)}/corrective-actions`));
        return `${row.capas[row.capas.length - 1]} raised from ${r.id}`;
      });
      return;
    }
    const id = nextId(['CAPA-2026-0147', ...this.rows().flatMap((x) => x.capas)], 'CAPA-2026-', 4);
    this.patch(r.id, (x) => ({ ...x, capas: [...x.capas, id] }), `${id} raised for findings`);
    this.menuId.set(null);
    this.toast.show(`${id} raised from ${r.id}`);
  }

  protected setStatus(r: Inspection, status: InsStatus): void {
    if (status === 'Closed' && r.compliance === 'Non-Compliant' && !r.capas.length) {
      this.toast.show('Raise a corrective action before closing a non-compliant inspection');
      return;
    }
    if (LIVE) {
      this.menuId.set(null);
      this.headMenu.set(false);
      void this.api.run(async () => {
        this.put(await this.api.put<Detail>(`${PATH}/${seg(r.id)}/status`, { status }));
        return `${r.id} marked ${status}`;
      });
      return;
    }
    this.patch(r.id, (x) => ({ ...x, status }), `Status set to ${status}`);
    this.menuId.set(null);
    this.headMenu.set(false);
    this.toast.show(`${r.id} marked ${status}`);
  }

  protected remove(r: Inspection): void {
    if (LIVE) {
      this.menuId.set(null);
      this.headMenu.set(false);
      if (!confirm(`Delete ${r.id} – ${r.asset.name}?`)) return;
      void this.api.run(async () => {
        await this.api.delete(`${PATH}/${seg(r.id)}`);
        this.rows.update((list) => list.filter((x) => x.id !== r.id));
        this.toggleCheck(r.id, false);
        if (this.selectedId() === r.id) this.selectedId.set(this.rows()[0]?.id ?? '');
        return `${r.id} deleted`;
      });
      return;
    }
    this.rows.update((list) => list.filter((x) => x.id !== r.id));
    if (this.selectedId() === r.id) this.selectedId.set(this.rows()[0]?.id ?? '');
    this.menuId.set(null);
    this.headMenu.set(false);
    this.toast.show(`${r.id} deleted`);
  }

  protected expandPhoto(r: Inspection): void {
    this.toast.show(`${r.asset.code} ${r.asset.name} – ${r.location}`);
  }

  /* ----- create / edit ----- */
  protected openCreate(plan?: InsPlan): void {
    this.form = plan
      ? { assetCode: plan.asset.code, type: plan.type, planned: plan.nextDue < CP_TODAY ? CP_TODAY : plan.nextDue, location: plan.location, inspector: plan.inspector }
      : LIVE ? { assetCode: '', type: 'Safety', planned: addDays(CP_TODAY, 7), location: '', inspector: '' } : { ...EMPTY_INS_FORM };
    this.planId = plan?.id ?? null;
    this.editingId.set(null);
    this.submitted.set(false);
    this.drawerOpen.set(true);
  }

  protected openEdit(r: Inspection): void {
    this.form = { assetCode: r.asset.code, type: r.type, planned: r.planned, location: r.location, inspector: r.inspector };
    this.editingId.set(r.id);
    this.submitted.set(false);
    this.menuId.set(null);
    this.headMenu.set(false);
    this.drawerOpen.set(true);
  }

  protected save(): void {
    this.submitted.set(true);
    const f = this.form;
    if (LIVE) {
      const id = this.editingId();
      if (!f.planned) return;
      if (!f.assetCode) return this.toast.show('Choose the asset to inspect');
      void this.api.run(async () => {
        const row = this.put(id ? await this.api.put<Detail>(`${PATH}/${seg(id)}`, f) : await this.api.post<Detail>(PATH, { ...f, plan: this.planId }));
        this.drawerOpen.set(false);
        if (id) return `${id} updated`;
        this.selectedId.set(row.id);
        this.page.set(1);
        this.view.set('main');
        // Scheduling from a plan moves its next date
        if (this.planId) await this.loadRows();
        return `${row.id} scheduled for ${isoLabel(row.planned)}`;
      });
      return;
    }
    const asset = INS_ASSETS.find((a) => a.code === f.assetCode);
    if (!asset || !f.planned) return;
    const id = this.editingId();
    if (id) {
      this.patch(id, (x) => ({
        ...x, asset, location: f.location, inspector: f.inspector, planned: f.planned,
        // Changing the type swaps the checklist only while nothing has been recorded yet
        ...(x.type !== f.type && x.compliance === 'Pending' ? { type: f.type, checklist: checklistItems(f.type).map((item) => ({ item, result: 'Pending' as CheckResult })) } : {})
      }), 'Inspection details updated');
      this.toast.show(`${id} updated`);
    } else {
      const newId = nextId(this.rows().map((r) => r.id), 'INS-2026-', 4);
      const row: Inspection = {
        id: newId, asset, type: f.type, location: f.location, inspector: f.inspector, planned: f.planned, actual: null, compliance: 'Pending',
        status: 'Scheduled', checklist: checklistItems(f.type).map((item) => ({ item, result: 'Pending' })), capas: [],
        history: [{ at: isoLabel(CP_TODAY), text: `${newId} scheduled (${f.type})`, by: 'Demo Admin' }]
      };
      this.rows.update((list) => [row, ...list]);
      this.selectedId.set(newId);
      this.page.set(1);
      this.view.set('main');
      this.toast.show(`${newId} scheduled for ${isoLabel(f.planned)}`);
    }
    this.drawerOpen.set(false);
  }

  protected exportCsv(): void {
    const picked = this.checked();
    const rows = picked.size ? this.filtered().filter((r) => picked.has(r.id)) : this.filtered();
    if (LIVE) {
      void this.api.run(async () => {
        await this.api.exportRows(`${PATH}/export`, 'inspection-records.csv', rows.map((r) => r.id));
        return `Exported ${rows.length} inspection record(s)`;
      });
      return;
    }
    downloadCsv('inspection-records', ['Inspection No.', 'Asset', 'Asset Name', 'Location', 'Type', 'Planned', 'Actual', 'Inspector', 'Compliance', 'Status', 'Findings', 'CAPA'],
      rows.map((r) => [r.id, r.asset.code, r.asset.name, r.location, r.type, isoLabel(r.planned), isoLabel(r.actual), r.inspector, r.compliance, r.status,
        r.checklist.filter((c) => c.result === 'Fail').length, r.capas.join(' ')]));
    this.toast.show(`Exported ${rows.length} inspection record(s)`);
  }

  protected exportFindings(): void {
    if (LIVE) {
      void this.api.run(async () => {
        await this.api.download('inspection-compliance/findings/export', 'inspection-findings.csv', this.api.scope());
        return 'Findings exported';
      });
      return;
    }
    const rows = this.findingRows();
    downloadCsv('inspection-findings', ['Inspection No.', 'Asset', 'Finding', 'CAPA'],
      rows.flatMap((r) => r.checklist.filter((c) => c.result === 'Fail').map((c) => [r.id, `${r.asset.code} ${r.asset.name}`, c.item, r.capas.join(' ') || '–'])));
    this.toast.show('Findings exported');
  }

  protected exportByType(): void {
    if (LIVE) {
      void this.api.run(async () => {
        await this.api.download(`${PATH}/export/by-type`, 'compliance-by-type.csv', this.api.scope());
        return 'Compliance by type exported';
      });
      return;
    }
    downloadCsv('compliance-by-type', ['Type', 'Inspections', 'Compliant', 'Compliance %'], this.byType().map((b) => [b.name, b.total, b.closed, b.rate]));
    this.toast.show('Compliance by type exported');
  }

  protected importFile(event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    if (!file) return;
    input.value = '';
    if (LIVE) {
      void this.api.run(async () => {
        const result = await this.api.sendFile<ImportResult>(`${PATH}/import`, file);
        await this.loadRows();
        return importNote(file.name, result);
      });
      return;
    }
    this.toast.show(`${file.name} received – import queued for validation`);
  }

  protected settings(): void {
    if (LIVE) {
      void this.api.read(async () => {
        const s = await this.api.get<{ numbering: string; reminderDays: number }>('inspection-compliance/settings');
        this.toast.show(`Inspection settings: reminders ${s.reminderDays} day${s.reminderDays === 1 ? '' : 's'} before planned date, numbering ${s.numbering.replace('{year}', CP_TODAY.slice(0, 4))}`);
      });
      return;
    }
    this.toast.show('Inspection settings: reminders 7 days before planned date, numbering INS-2026-####');
  }
}
