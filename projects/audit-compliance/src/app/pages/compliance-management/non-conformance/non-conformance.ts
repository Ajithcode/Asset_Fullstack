import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DateScopeService, SiteScopeService, siteOfLocation } from 'shared-ui';
import {
  CalendarDays, ChartColumn, ChartPie, CircleCheck, ClipboardList, CloudUpload, Download, EllipsisVertical, FileText, FireExtinguisher, Gauge, HardHat,
  History, LucideAngularModule, LucideIconData, Network, Paperclip, Pencil, Plus, RefreshCw, Search, Settings, ShieldAlert, Tag, Target, TriangleAlert,
  Upload, Wrench, X, Zap, ZoomIn
} from 'lucide-angular';
import { CartesianChart, DonutChart, Kpi, MkKpis, MkPageHead, MkToast, RA_COLORS, RA_SERIES_COLORS, Toast, Tone, downloadCsv, nextId, pct } from '../../../kit';
import {
  CM2_CRUMBS, Cm2Pager, Cm2Thumb, REF_TODAY, attachFiles, chooseImportFile, dLabel, docsOf, downloadText, dtLabel, eventsOf, fileSize, monthLabel,
  openDoc, pageRows
} from '../cm2-common';
import {
  CATEGORY_TONES, CLOSURE_STEPS, EMPTY_NC_FORM, NC_CATEGORIES, NC_LOCATIONS, NC_STATUSES, Nc, NcDetailTab, NcForm, NcKind, NcStatus, NcTab, PEOPLE,
  RCA_METHODS, SEED_NCS, SEVERITIES, SEVERITY_TONES, SOURCE_TYPES, STATUS_TONES, Severity, SourceType, makeNc
} from './non-conformance.data';
import { AcApi, ImportResult, LIVE, distinct, fill, importNote, seg, withDefaults } from '../../../api/ac-api';

const KIND_ICONS: Record<NcKind, LucideIconData> = {
  extinguisher: FireExtinguisher, gauge: Gauge, signage: TriangleAlert, tag: Tag, permit: ClipboardList, maintenance: Wrench, electrical: Zap, ppe: HardHat
};
const KIND_TONES: Record<NcKind, Tone> = {
  extinguisher: 'red', gauge: 'grey', signage: 'amber', tag: 'grey', permit: 'grey', maintenance: 'grey', electrical: 'amber', ppe: 'amber'
};
const STATUS_ICONS: Record<NcStatus, LucideIconData> = { Open: ClipboardList, 'In Progress': RefreshCw, Overdue: TriangleAlert, Closed: CircleCheck };

type CapaDecision = 'Open' | 'In Progress' | 'Closed';

const NCS = 'compliance-management/non-conformances';

/** One non-conformance as the service sends it; the list has only the `nonConformance` part */
interface NcDetail {
  nonConformance: object;
  attachments: object[];
  history: object[];
}

function rowOf(row: object): Nc {
  const nc = withDefaults({ closedOn: '', photoTag: '', attachments: [], history: [] } as unknown as Nc, row);
  return { ...nc, rootCause: withDefaults({ method: RCA_METHODS[0]!, cause: '', factors: [] as string[] }, nc.rootCause), capa: withDefaults({ action: '', owner: '', due: nc.due, progress: 0 }, nc.capa) };
}

function detailOf(d: NcDetail): Nc {
  return { ...rowOf(d.nonConformance), loaded: true, attachments: docsOf(d.attachments), history: eventsOf(d.history) };
}

const pathOf = (n: Nc) => `${NCS}/${seg(n.key ?? n.id)}`;

interface GroupRow {
  name: string;
  total: number;
  open: number;
  overdue: number;
  closed: number;
}

@Component({
  selector: 'ac-non-conformance',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkKpis, MkToast, DonutChart, CartesianChart, Cm2Pager, Cm2Thumb],
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../cm2-common.css', './non-conformance.css'],
  templateUrl: './non-conformance.html'
})
export class NonConformancePage {
  private readonly toast = inject(Toast);
  private readonly api = inject(AcApi);
  /** Date range chosen in the header (NCs, by raised date) */
  private readonly dateScope = inject(DateScopeService);
  private readonly siteScope = inject(SiteScopeService);

  protected readonly crumbs = [...CM2_CRUMBS, { label: 'Non-Conformance' }];
  protected readonly icons = {
    ShieldAlert, Plus, CloudUpload, Download, Settings, Search, Pencil, EllipsisVertical, FileText, History, Upload, X, CircleCheck, ZoomIn, Target,
    Network, Paperclip, ClipboardList, ChartPie, ChartColumn
  };
  protected readonly kindIcons = KIND_ICONS;
  protected readonly kindTones = KIND_TONES;
  protected readonly statusIcons = STATUS_ICONS;
  protected readonly categoryTones: Partial<Record<string, Tone>> = CATEGORY_TONES;
  protected readonly severityTones = SEVERITY_TONES;
  protected readonly statusTones = STATUS_TONES;
  protected readonly categories = NC_CATEGORIES;
  protected readonly severities = SEVERITIES;
  protected readonly statuses = NC_STATUSES;
  protected readonly locations = NC_LOCATIONS;
  protected readonly sourceTypes = SOURCE_TYPES;
  protected readonly people = PEOPLE;
  protected readonly rcaMethods = RCA_METHODS;
  protected readonly closureSteps = CLOSURE_STEPS;
  protected readonly dLabel = dLabel;
  protected readonly dtLabel = dtLabel;

  protected readonly ncs = signal<Nc[]>(structuredClone(SEED_NCS));
  /** NCs raised in the header date range */
  protected readonly scoped = computed(() => this.dateScope.filter(this.siteScope.filter(this.ncs(), (r) => siteOfLocation(r.location)), (n) => n.raisedOn));

  /* ----- tabs ----- */
  protected readonly tab = signal<NcTab>('list');
  protected readonly detailTab = signal<NcDetailTab>('details');
  protected readonly tabs: { key: NcTab; label: string; icon: LucideIconData }[] = [
    { key: 'list', label: 'Non-Conformances', icon: TriangleAlert },
    { key: 'category', label: 'NC by Category', icon: RefreshCw },
    { key: 'source', label: 'NC by Source', icon: RefreshCw },
    { key: 'capa', label: 'Corrective Actions (CAPA)', icon: CalendarDays },
    { key: 'trends', label: 'Trends & Reports', icon: ChartColumn }
  ];

  /* ----- list ----- */
  protected readonly search = signal('');
  protected readonly category = signal('All');
  protected readonly severity = signal('All');
  protected readonly status = signal('All');
  protected readonly location = signal('All');
  protected readonly source = signal('All');
  protected readonly page = signal(1);
  protected readonly size = signal(6);
  protected readonly checked = signal<Set<string>>(new Set());
  protected readonly menuId = signal<string | null>(null);
  protected readonly dpMenu = signal(false);
  protected readonly selectedId = signal(LIVE ? '' : 'NC-2026-0087');

  protected readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    return this.scoped().filter((n) =>
      (this.category() === 'All' || n.category === this.category()) &&
      (this.severity() === 'All' || n.severity === this.severity()) &&
      (this.status() === 'All' || n.status === this.status()) &&
      (this.location() === 'All' || n.location === this.location()) &&
      (this.source() === 'All' || n.sourceType === this.source()) &&
      (!q || `${n.id} ${n.description} ${n.asset} ${n.location} ${n.sourceRef}`.toLowerCase().includes(q))
    );
  });
  protected readonly paged = computed(() => pageRows(this.filtered(), this.page(), this.size()));
  protected readonly offset = computed(() => {
    const last = Math.max(1, Math.ceil(this.filtered().length / this.size()));
    return (Math.min(Math.max(1, this.page()), last) - 1) * this.size();
  });
  protected readonly selected = computed<Nc | null>(() => this.ncs().find((n) => n.id === this.selectedId()) ?? this.filtered()[0] ?? null);
  protected readonly allChecked = computed(() => this.paged().length > 0 && this.paged().every((n) => this.checked().has(n.id)));

  protected readonly kpis = computed<Kpi[]>(() => {
    const rows = this.scoped();
    const total = rows.length;
    const n = (s: NcStatus) => rows.filter((x) => x.status === s).length;
    const share = (v: number) => `(${pct(total ? (v / total) * 100 : 0)})`;
    return [
      { label: 'Total NCs', value: String(total), icon: ClipboardList, tone: 'purple' },
      { label: 'Closed', value: String(n('Closed')), suffix: share(n('Closed')), icon: CircleCheck, tone: 'green' },
      { label: 'In Progress', value: String(n('In Progress')), suffix: share(n('In Progress')), icon: RefreshCw, tone: 'amber' },
      { label: 'Overdue', value: String(n('Overdue')), suffix: share(n('Overdue')), icon: TriangleAlert, tone: 'red' },
      { label: 'Open (On Time)', value: String(n('Open')), suffix: share(n('Open')), icon: CalendarDays, tone: 'blue' }
    ];
  });

  /* ----- analysis tabs ----- */
  private group(key: (n: Nc) => string, names: string[]): GroupRow[] {
    return names.map((name) => {
      const rows = this.scoped().filter((n) => key(n) === name);
      return {
        name, total: rows.length, closed: rows.filter((n) => n.status === 'Closed').length, overdue: rows.filter((n) => n.status === 'Overdue').length,
        open: rows.filter((n) => n.status === 'Open' || n.status === 'In Progress').length
      };
    });
  }
  protected readonly byCategory = computed(() => this.group((n) => n.category, NC_CATEGORIES));
  protected readonly bySource = computed(() => this.group((n) => n.sourceType, SOURCE_TYPES));
  protected readonly categorySlices = computed(() => this.byCategory().map((g, i) => ({ name: g.name, value: g.total, color: RA_SERIES_COLORS[i % RA_SERIES_COLORS.length]! })));
  protected readonly sourceMax = computed(() => Math.max(1, ...this.bySource().map((g) => g.total)));
  protected readonly severitySlices = computed(() => [
    { name: 'High', value: this.scoped().filter((n) => n.severity === 'High').length, color: RA_COLORS.red },
    { name: 'Medium', value: this.scoped().filter((n) => n.severity === 'Medium').length, color: RA_COLORS.orange },
    { name: 'Low', value: this.scoped().filter((n) => n.severity === 'Low').length, color: RA_COLORS.blue }
  ]);
  /** Raised vs closed per month, last six months */
  private readonly months = computed(() => {
    const [y, m] = REF_TODAY.split('-').map(Number);
    return Array.from({ length: 6 }, (_, i) => {
      const d = new Date(Date.UTC(y!, m! - 1 - (5 - i), 1));
      return d.toISOString().slice(0, 7);
    });
  });
  protected readonly trendLabels = computed(() => this.months().map(monthLabel));
  protected readonly trendSeries = computed(() => {
    const rows = this.scoped();
    return [
      { name: 'Raised', type: 'bar' as const, color: RA_COLORS.purple, values: this.months().map((k) => rows.filter((n) => n.raisedOn.startsWith(k)).length) },
      { name: 'Closed', type: 'line' as const, color: RA_COLORS.green, values: this.months().map((k) => rows.filter((n) => n.closedOn.startsWith(k)).length) }
    ];
  });
  protected readonly closureRate = computed(() => {
    const total = this.scoped().length;
    return pct(total ? (this.scoped().filter((n) => n.status === 'Closed').length / total) * 100 : 0);
  });
  protected readonly openCapas = computed(() => this.scoped().filter((n) => n.status !== 'Closed'));
  protected readonly capaPage = signal(1);
  protected readonly capaSize = signal(6);
  protected readonly capaPaged = computed(() => pageRows(this.openCapas(), this.capaPage(), this.capaSize()));

  /* ----- detail forms ----- */
  protected rcaMethod = '';
  protected rcaCause = '';
  protected rcaFactor = '';
  protected rcaFactors: string[] = [];
  protected capaAction = '';
  protected capaOwner = '';
  protected capaDue = '';
  protected capaProgress = 0;
  protected readonly capaDecision = signal<CapaDecision>('In Progress');
  protected readonly photoOpen = signal(false);

  /* ----- create / edit ----- */
  protected readonly formOpen = signal(false);
  protected readonly formTried = signal(false);
  protected readonly editing = signal<string | null>(null);
  protected form: NcForm = { ...EMPTY_NC_FORM };

  constructor() {
    const first = this.selected();
    if (first) this.select(first);
    if (LIVE) this.loadPage();
    // New header date range: back to page 1, and untick NCs out of range
    effect(() => {
      this.dateScope.value();
      untracked(() => {
        this.page.set(1);
        this.capaPage.set(1);
        const inScope = new Set(this.scoped().map((n) => n.id));
        this.checked.update((set) => new Set([...set].filter((id) => inScope.has(id))));
      });
    });
  }

  /* ----- live data ----- */
  private userNames: string[] = [];
  private places: string[] = [];
  /** The non-conformance shown, while it isn't the selected one or parts of it are still to be loaded */
  private readonly toOpen = computed(() => {
    const n = this.selected();
    return n && (!n.loaded || n.id !== this.selectedId()) ? n.key ?? '' : '';
  });

  private loadPage(): void {
    effect(() => {
      if (!this.toOpen()) return;
      untracked(() => {
        const n = this.selected()!;
        if (n.id !== this.selectedId()) this.select(n);
        if (!n.loaded) void this.api.read(() => this.load(n));
      });
    });
    void this.api.read(async () => {
      const options = await this.api.get<{ people: { name: string }[]; places: { sites: string[]; locations: string[] } }>(`${NCS}/options`);
      this.userNames = options.people.map((p) => p.name);
      this.places = [...options.places.sites, ...options.places.locations];
      this.fillLists();
    });
    void this.api.read(() => this.reload());
  }

  private async reload(): Promise<void> {
    this.ncs.set((await this.api.all<object>(NCS)).map(rowOf));
    this.fillLists();
  }

  /** Pick lists: the register's places and the users, with those the non-conformances have */
  private fillLists(): void {
    const rows = this.ncs();
    fill(NC_LOCATIONS, distinct([...this.places, ...rows.map((n) => n.location)]));
    fill(PEOPLE, distinct([...this.userNames, ...rows.flatMap((n) => [n.raisedBy, n.capa.owner])]));
  }

  private async load(n: Nc): Promise<void> {
    const full = detailOf(await this.api.get<NcDetail>(pathOf(n)));
    this.update(n.id, () => full);
  }

  /** Sends a change of one non-conformance; the service answers with it as it is now */
  private change(n: Nc, send: (path: string) => Promise<NcDetail>, done: (saved: Nc) => string | void): void {
    this.menuId.set(null);
    this.dpMenu.set(false);
    void this.api.run(async () => {
      const saved = detailOf(await send(pathOf(n)));
      this.update(n.id, () => saved);
      return done(saved);
    });
  }

  protected setFilter(sig: { set(v: string): void }, value: string): void {
    sig.set(value);
    this.page.set(1);
  }

  protected setTab(t: NcTab): void {
    this.tab.set(t);
    this.menuId.set(null);
  }

  /** From the category / source views: show the list filtered on that group */
  protected drill(kind: 'category' | 'source', name: string): void {
    this.category.set(kind === 'category' ? name : 'All');
    this.source.set(kind === 'source' ? name : 'All');
    this.status.set('All');
    this.severity.set('All');
    this.page.set(1);
    this.tab.set('list');
    const first = this.filtered()[0];
    if (first) this.select(first);
  }

  protected clearSource(): void {
    this.source.set('All');
    this.page.set(1);
  }

  protected select(n: Nc, tab?: NcDetailTab): void {
    this.selectedId.set(n.id);
    this.menuId.set(null);
    this.dpMenu.set(false);
    this.rcaMethod = n.rootCause.method;
    this.rcaCause = n.rootCause.cause;
    this.rcaFactors = [...n.rootCause.factors];
    this.rcaFactor = '';
    this.capaAction = n.capa.action;
    this.capaOwner = n.capa.owner;
    this.capaDue = n.capa.due;
    this.capaProgress = n.capa.progress;
    this.capaDecision.set(n.status === 'Overdue' ? 'In Progress' : n.status);
    if (tab) this.detailTab.set(tab);
  }

  protected openFromCapa(n: Nc): void {
    this.tab.set('list');
    this.select(n, 'capa');
  }

  protected toggleCheck(id: string, on: boolean): void {
    const next = new Set(this.checked());
    if (on) next.add(id); else next.delete(id);
    this.checked.set(next);
  }

  protected toggleAll(on: boolean): void {
    const next = new Set(this.checked());
    for (const n of this.paged()) { if (on) next.add(n.id); else next.delete(n.id); }
    this.checked.set(next);
  }

  protected isLate(n: Nc): boolean {
    return n.status !== 'Closed' && n.due < REF_TODAY;
  }

  private update(id: string, change: (n: Nc) => Nc): void {
    this.ncs.update((rows) => rows.map((n) => (n.id === id ? change(n) : n)));
  }

  private log(n: Nc, text: string): Nc {
    return { ...n, history: [{ date: REF_TODAY, text, by: 'Demo Admin' }, ...n.history] };
  }

  /** Open / In Progress past the due date become Overdue */
  private effective(status: NcStatus, due: string): NcStatus {
    return (status === 'Open' || status === 'In Progress') && due < REF_TODAY ? 'Overdue' : status;
  }

  protected setStatus(n: Nc, status: NcStatus): void {
    if (LIVE) {
      this.change(n, (path) => this.api.put(`${path}/status`, { status }), (saved) => {
        if (this.selectedId() === n.id) this.select(saved);
        return `${n.id} – ${saved.status === status ? 'marked ' + status : saved.status + ' (due date has passed)'}`;
      });
      return;
    }
    const s = this.effective(status, n.capa.due);
    this.update(n.id, (x) => this.log({
      ...x, status: s, closedOn: s === 'Closed' ? REF_TODAY : '', checklist: s === 'Closed' ? x.checklist.map(() => true) : x.checklist,
      capa: s === 'Closed' ? { ...x.capa, progress: 100 } : x.capa
    }, `Status changed to ${s}`));
    this.menuId.set(null);
    this.dpMenu.set(false);
    if (this.selectedId() === n.id) this.select(this.ncs().find((x) => x.id === n.id)!);
    this.toast.show(`${n.id} – ${s === status ? 'marked ' + s : s + ' (due date has passed)'}`);
  }

  protected remove(n: Nc): void {
    if (LIVE) {
      this.menuId.set(null);
      this.dpMenu.set(false);
      if (!confirm(`Delete ${n.id} – ${n.title}?`)) return;
      void this.api.run(async () => {
        await this.api.delete(pathOf(n));
        this.ncs.update((rows) => rows.filter((x) => x.id !== n.id));
        this.toggleCheck(n.id, false);
        return `${n.id} deleted`;
      });
      return;
    }
    this.ncs.update((rows) => rows.filter((x) => x.id !== n.id));
    this.menuId.set(null);
    this.dpMenu.set(false);
    if (this.selectedId() === n.id) {
      const first = this.filtered()[0];
      if (first) this.select(first);
    }
    this.toast.show(`${n.id} deleted`);
  }

  /** Closure checklist; the last step closes the NC once the others are done */
  protected toggleStep(n: Nc, i: number): void {
    if (n.status === 'Closed') {
      this.toast.show(`${n.id} is already closed`);
      return;
    }
    const last = CLOSURE_STEPS.length - 1;
    if (i === last && !n.checklist[last]) {
      if (!n.checklist.slice(0, last).every(Boolean)) {
        this.toast.show('Complete the other closure steps before verifying');
        return;
      }
      this.setStatus(n, 'Closed');
      return;
    }
    if (LIVE) {
      this.change(n, (path) => this.api.put(`${path}/checklist/${i}`, { done: !n.checklist[i] }), (saved) => {
        if (this.selectedId() === n.id) this.capaProgress = saved.capa.progress;
      });
      return;
    }
    const checklist = n.checklist.map((c, j) => (j === i ? !c : c));
    const progress = Math.max(n.capa.progress, Math.round((checklist.slice(0, last).filter(Boolean).length / last) * 100));
    this.update(n.id, (x) => this.log({ ...x, checklist, capa: { ...x.capa, progress } }, `${checklist[i] ? 'Completed' : 'Reopened'}: ${CLOSURE_STEPS[i]}`));
    if (this.selectedId() === n.id) this.capaProgress = progress;
  }

  protected addFactor(): void {
    const f = this.rcaFactor.trim();
    if (f && !this.rcaFactors.includes(f)) this.rcaFactors = [...this.rcaFactors, f];
    this.rcaFactor = '';
  }

  protected removeFactor(f: string): void {
    this.rcaFactors = this.rcaFactors.filter((x) => x !== f);
  }

  protected saveRootCause(): void {
    const n = this.selected();
    if (!n) return;
    if (!this.rcaCause.trim()) {
      this.toast.show('Describe the root cause before saving');
      return;
    }
    if (LIVE) {
      this.change(n, (path) => this.api.put(`${path}/root-cause`, { method: this.rcaMethod, cause: this.rcaCause.trim(), factors: this.rcaFactors }), () => `Root cause saved for ${n.id}`);
      return;
    }
    this.update(n.id, (x) => this.log({ ...x, rootCause: { method: this.rcaMethod, cause: this.rcaCause.trim(), factors: [...this.rcaFactors] } }, `Root cause recorded (${this.rcaMethod})`));
    this.toast.show(`Root cause saved for ${n.id}`);
  }

  protected submitCapa(): void {
    const n = this.selected();
    if (!n) return;
    if (!this.capaAction.trim() || !this.capaOwner || !this.capaDue) {
      this.toast.show('Action, owner and due date are required');
      return;
    }
    const decision = this.capaDecision();
    if (LIVE) {
      const form = { action: this.capaAction.trim(), owner: this.capaOwner, due: this.capaDue, progress: Number(this.capaProgress) || 0, status: decision };
      this.change(n, (path) => this.api.put(`${path}/corrective-action`, form), (saved) => {
        if (this.selectedId() === n.id) this.capaProgress = saved.capa.progress;
        return `${n.id} – CAPA saved, status ${saved.status}`;
      });
      return;
    }
    const status = this.effective(decision, this.capaDue);
    const progress = status === 'Closed' ? 100 : Math.min(100, Math.max(0, Number(this.capaProgress) || 0));
    this.update(n.id, (x) => this.log({
      ...x,
      status,
      due: this.capaDue,
      closedOn: status === 'Closed' ? REF_TODAY : '',
      checklist: status === 'Closed' ? x.checklist.map(() => true) : x.checklist,
      capa: { action: this.capaAction.trim(), owner: this.capaOwner, due: this.capaDue, progress }
    }, `CAPA updated – ${status} (${progress}%)`));
    this.capaProgress = progress;
    this.toast.show(`${n.id} – CAPA saved, status ${status}`);
  }

  /* ----- attachments ----- */
  /** The demo draws a photo; with live data it is the first picture among the attachments */
  protected openPhoto(n: Nc): void {
    if (!LIVE) return this.photoOpen.set(true);
    const photo = n.attachments.find((a) => /\.(jpe?g|png|webp|gif|bmp)$/i.test(a.name));
    if (photo) openDoc(this.api, photo.name, photo.url);
    else this.toast.show(`No photo is attached to ${n.id} yet`);
  }

  protected downloadDoc(name: string, url?: string): void {
    if (LIVE) return openDoc(this.api, name, url);
    downloadText(name.replace(/\.\w+$/, '') + '.txt', `${name}\nNC: ${this.selected()?.id ?? ''}\nExported from Asset360 Non-Conformance`);
    this.toast.show(`Downloading ${name}`);
  }

  protected upload(event: Event): void {
    const input = event.target as HTMLInputElement;
    const n = this.selected();
    const files = Array.from(input.files ?? []);
    if (!n || !files.length) return;
    if (LIVE) {
      input.value = '';
      void this.api.run(async () => {
        await attachFiles(this.api, pathOf(n), files);
        await this.load(n);
        return `${files.length} file${files.length > 1 ? 's' : ''} attached to ${n.id}`;
      });
      return;
    }
    this.update(n.id, (x) => this.log({ ...x, attachments: [...x.attachments, ...files.map((f) => ({ name: f.name, size: fileSize(f.size), date: REF_TODAY }))] },
      `${files.length} attachment${files.length > 1 ? 's' : ''} added`));
    input.value = '';
    this.toast.show(`${files.length} file${files.length > 1 ? 's' : ''} attached to ${n.id}`);
  }

  /* ----- create / edit ----- */
  protected openCreate(): void {
    this.form = { ...EMPTY_NC_FORM };
    this.editing.set(null);
    this.formTried.set(false);
    this.formOpen.set(true);
  }

  protected openEdit(n: Nc): void {
    this.form = {
      title: n.title, category: n.category, severity: n.severity, asset: n.asset, location: n.location, sourceType: n.sourceType, sourceRef: n.sourceRef,
      raisedBy: n.raisedBy, due: n.due, action: n.capa.action, owner: n.capa.owner
    };
    this.editing.set(n.id);
    this.select(n);
    this.formTried.set(false);
    this.formOpen.set(true);
  }

  protected invalid(key: keyof NcForm): boolean {
    return this.formTried() && !String(this.form[key]).trim();
  }

  protected saveForm(): void {
    this.formTried.set(true);
    const f = this.form;
    const required: (keyof NcForm)[] = ['title', 'category', 'severity', 'asset', 'location', 'sourceType', 'due'];
    if (required.some((k) => !String(f[k]).trim())) return;
    if (LIVE) {
      const old = this.ncs().find((n) => n.id === this.editing());
      void this.api.run(async () => {
        const saved = detailOf(old ? await this.api.put<NcDetail>(pathOf(old), f) : await this.api.post<NcDetail>(NCS, f));
        this.ncs.update((rows) => (old ? rows.map((n) => (n.id === old.id ? saved : n)) : [saved, ...rows]));
        this.fillLists();
        this.select(saved, old ? undefined : 'details');
        this.formOpen.set(false);
        if (old) return `${saved.id} updated`;
        this.tab.set('list');
        this.page.set(1);
        return `${saved.id} raised`;
      });
      return;
    }
    const title = f.title.trim();
    const values = {
      title, description: title.charAt(0).toUpperCase() + title.slice(1).toLowerCase(), category: f.category, severity: f.severity as Severity,
      asset: f.asset.trim(), location: f.location, sourceType: f.sourceType as SourceType, sourceRef: f.sourceRef.trim() || (f.sourceType as string), raisedBy: f.raisedBy || 'Demo Admin', due: f.due
    };
    const id = this.editing();
    if (id) {
      this.update(id, (x) => this.log({
        ...x, ...values, status: this.effective(x.status === 'Overdue' ? 'In Progress' : x.status, f.due),
        capa: { ...x.capa, action: f.action.trim() || x.capa.action, owner: f.owner || x.capa.owner, due: f.due }
      }, 'NC details updated'));
      this.select(this.ncs().find((x) => x.id === id)!);
      this.toast.show(`${id} updated`);
    } else {
      const newId = nextId(this.ncs().filter((n) => n.id.startsWith('NC-2026-')).map((n) => n.id), 'NC-2026-', 4);
      const nc = makeNc({
        id: newId, ...values, kind: 'signage', raisedOn: `${REF_TODAY}T${new Date().toTimeString().slice(0, 5)}`, status: this.effective('Open', f.due),
        rootCause: { method: '5 Whys', cause: '', factors: [] },
        capa: { action: f.action.trim() || 'To be defined', owner: f.owner || 'Demo Admin', due: f.due, progress: 0 }
      });
      this.ncs.update((rows) => [nc, ...rows]);
      this.tab.set('list');
      this.page.set(1);
      this.select(nc, 'details');
      this.toast.show(`${newId} raised`);
    }
    this.formOpen.set(false);
  }

  protected exportCsv(): void {
    const rows = this.checked().size ? this.filtered().filter((n) => this.checked().has(n.id)) : this.filtered();
    if (LIVE) {
      void this.api.run(async () => {
        await this.api.exportRows(`${NCS}/export`, 'non-conformances.csv', rows.map((n) => n.id));
        return `${rows.length} non-conformances exported`;
      });
      return;
    }
    downloadCsv('non-conformances', ['NC No.', 'Description', 'Category', 'Severity', 'Source', 'Asset', 'Location', 'Raised On', 'Due Date', 'Status', 'CAPA Owner', 'CAPA Progress %'],
      rows.map((n) => [n.id, n.description, n.category, n.severity, n.sourceRef, n.asset, n.location, dLabel(n.raisedOn), dLabel(n.due), n.status, n.capa.owner, n.capa.progress]));
    this.toast.show(`${rows.length} non-conformances exported`);
  }

  protected importNcs(): void {
    if (LIVE) {
      chooseImportFile((file) => void this.api.run(async () => {
        const result = await this.api.sendFile<ImportResult>(`${NCS}/import`, file);
        await this.reload();
        return importNote(file.name, result);
      }));
      return;
    }
    this.toast.show('Import: upload NCs from an audit export using the NC template (coming soon)');
  }

  protected settings(): void {
    if (LIVE) return this.toast.show('Non-conformance settings are not available yet');
    this.toast.show('NC settings: categories, severities and due-date rules are managed by the compliance administrator');
  }
}
