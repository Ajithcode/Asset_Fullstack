import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  Award, Bookmark, BookOpen, CalendarCheck, CalendarX, Check, CircleCheck, CircleX, Download, EllipsisVertical, FileText, GitCompareArrows, Import,
  Info, Layers, List, LucideAngularModule, Plus, RefreshCw, Search, Settings, SquareCheckBig, Target, TriangleAlert, X
} from 'lucide-angular';
import { MkPageHead, MkToast, Toast, downloadCsv, num, pct } from '../../../kit';
import { DonutChart, RA_COLORS } from '../../../kit/charts';
import {
  CheckSet, Cm1Kpi, Cm1Kpis, Cm1Logo, Cm1Modal, Cm1Pager, Cm1Status, Cm1Tab, Cm1Tabs, addMonthsIso, cmCrumbs, daysBetween, isoLabel, pageRows
} from '../cm1-common';
import {
  ASSET_CLASSES, CATEGORIES, CATEGORY_CLASSES, CATEGORY_TONE, ComplianceCheck, EMPTY_STANDARD, ISSUERS, Requirement, STANDARDS, STATUSES, Standard, StandardForm,
  StdDocument, StdStatus, TODAY_ISO, checksOf, documentsOf, issuerLogo, requirementsOf
} from './regulation-standard.data';
import { AcApi, ImportResult, LIVE, distinct, fill, importNote, openFile, today, withDefaults } from '../../../api/ac-api';

const API = 'compliance-management/standards';
/** Linked assets shown at once; the count beside them gives the full total */
const MAX_ASSETS = 200;

interface LinkedAsset { id: string; cls: string; site: string; status: StdStatus | '–'; }

/** A standard as the service sends it on its own and after every change */
interface StandardDetail {
  standard: Standard;
  requirements: Requirement[];
  checks: ComplianceCheck[];
  documents: { name: string; type: string; date: string; url: string }[];
  assets: LinkedAsset[];
}
interface Settings { reviewWindow: number; hideRetired: boolean; autoCheck: boolean; }

function toStandard(row: Standard): Standard {
  return withDefaults({ effective: '', nextReview: '', issuer: '', description: '' }, row) as Standard;
}

type MainTab = 'standards' | 'categories' | 'mapping' | 'review';
type DetailTab = 'overview' | 'requirements' | 'assets' | 'checks' | 'documents';

@Component({
  selector: 'ac-regulation-standard',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkToast, DonutChart, Cm1Kpis, Cm1Tabs, Cm1Pager, Cm1Status, Cm1Logo, Cm1Modal],
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../cm1-common.css', './regulation-standard.css'],
  templateUrl: './regulation-standard.html'
})
export class RegulationStandardPage {
  private readonly toast = inject(Toast);
  private readonly api = inject(AcApi);

  protected readonly crumbs = cmCrumbs('Regulation / Standard');
  protected readonly icons = {
    Award, Plus, Import, Download, Settings, Search, EllipsisVertical, FileText, Check, X, CircleCheck, Target, Info, RefreshCw, CalendarCheck
  };
  protected readonly categories = CATEGORIES;
  protected readonly statuses = STATUSES;
  protected readonly issuers = ISSUERS;
  protected readonly assetClasses = ASSET_CLASSES;
  protected readonly categoryClasses = CATEGORY_CLASSES;
  protected readonly isoLabel = isoLabel;
  protected readonly issuerLogo = issuerLogo;
  protected readonly num = num;

  protected readonly mainTabs: Cm1Tab<MainTab>[] = [
    { key: 'standards', label: 'Regulations / Standards', icon: Bookmark },
    { key: 'categories', label: 'Categories', icon: List },
    { key: 'mapping', label: 'Applicability Mapping', icon: GitCompareArrows },
    { key: 'review', label: 'Review & Update', icon: RefreshCw }
  ];

  protected readonly standards = signal<Standard[]>(STANDARDS.map((s) => ({ ...s })));

  /* ----- list ----- */
  protected readonly tab = signal<string>('standards');
  protected readonly search = signal('');
  protected readonly category = signal('All');
  protected readonly status = signal('All');
  protected readonly page = signal(1);
  protected readonly size = signal(6);
  protected readonly checked = signal(new CheckSet());
  protected readonly menuCode = signal<string | null>(null);
  protected readonly headMenu = signal(false);
  protected readonly settings = signal({ reviewWindow: 30, hideRetired: false, autoCheck: true });

  protected readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    return this.standards().filter((s) =>
      (!this.settings().hideRetired || s.lifecycle === 'Current') &&
      (this.category() === 'All' || s.category === this.category()) &&
      (this.status() === 'All' || s.status === this.status()) &&
      (!q || `${s.code} ${s.name} ${s.category} ${s.owner} ${s.issuer}`.toLowerCase().includes(q))
    );
  });
  protected readonly reviewRows = computed(() =>
    this.filtered().map((s) => ({ s, days: s.nextReview ? daysBetween(TODAY_ISO, s.nextReview) : 99_999 })).sort((a, b) => a.days - b.days));
  protected readonly listRows = computed(() => (this.tab() === 'review' ? this.reviewRows().map((r) => r.s) : this.filtered()));
  protected readonly paged = computed(() => pageRows(this.listRows(), this.page(), this.size()));
  protected readonly pagedReview = computed(() => pageRows(this.reviewRows(), this.page(), this.size()));

  protected readonly categoryCards = computed(() => CATEGORIES.map((c) => {
    const rows = this.standards().filter((s) => s.category === c);
    return {
      name: c, tone: CATEGORY_TONE[c] ?? 'grey', total: rows.length,
      compliant: rows.filter((s) => s.status === 'Compliant').length,
      partial: rows.filter((s) => s.status === 'Partial').length,
      nc: rows.filter((s) => s.status === 'Non-Compliant').length
    };
  }).filter((c) => c.total > 0));

  protected readonly kpis = computed<Cm1Kpi[]>(() => {
    const rows = this.standards();
    const total = rows.length;
    const count = (st: StdStatus) => rows.filter((s) => s.status === st).length;
    const share = (n: number) => `(${pct(total ? (n / total) * 100 : 0)})`;
    const window = this.settings().reviewWindow;
    const due = rows.filter((s) => s.lifecycle === 'Current' && this.daysTo(s.nextReview) >= 0 && this.daysTo(s.nextReview) <= window).length;
    return [
      { label: 'Total Standards', value: num(total), icon: BookOpen, tone: 'purple' },
      { label: 'Compliant', value: num(count('Compliant')), suffix: share(count('Compliant')), icon: CircleCheck, tone: 'green' },
      { label: 'Partially Compliant', value: num(count('Partial')), suffix: share(count('Partial')), icon: TriangleAlert, tone: 'amber' },
      { label: 'Non-Compliant', value: num(count('Non-Compliant')), suffix: share(count('Non-Compliant')), icon: CircleX, tone: 'red' },
      { label: `Reviews Due (${window} Days)`, value: num(due), icon: CalendarCheck, tone: 'purple' },
      { label: 'Expired / Obsolete', value: num(rows.filter((s) => s.lifecycle !== 'Current').length), icon: CalendarX, tone: 'red' }
    ];
  });

  /* ----- detail ----- */
  protected readonly selectedCode = signal(STANDARDS[0]?.code ?? '');
  protected readonly selected = computed(() => this.standards().find((s) => s.code === this.selectedCode()) ?? this.standards()[0] ?? null);
  protected readonly detailTab = signal<string>('overview');
  protected readonly detailTabs = computed<Cm1Tab<DetailTab>[]>(() => {
    const s = this.selected();
    const reqTotal = s ? s.req.reduce((a, b) => a + b, 0) : 0;
    return [
      { key: 'overview', label: 'Overview', icon: Info },
      { key: 'requirements', label: `Requirements (${reqTotal})`, icon: List },
      { key: 'assets', label: `Linked Assets (${num(s?.linkedAssets ?? 0)})`, icon: Layers },
      { key: 'checks', label: 'Compliance Checks', icon: SquareCheckBig },
      { key: 'documents', label: `Documents (${s?.documents ?? 0})`, icon: FileText }
    ];
  });
  protected readonly requirements = computed(() => (LIVE ? this.detail()?.requirements ?? [] : this.selected() ? requirementsOf(this.selected()!) : []));
  protected readonly documents = computed<StdDocument[]>(() => (LIVE ? this.detail()?.documents ?? [] : this.selected() ? documentsOf(this.selected()!) : []));
  /** Checks run on this page, newest first, per standard */
  private readonly extraChecks = signal<Record<string, ComplianceCheck[]>>({});
  protected readonly checks = computed(() => {
    if (LIVE) return this.detail()?.checks ?? [];
    const s = this.selected();
    return s ? [...(this.extraChecks()[s.code] ?? []), ...checksOf(s)] : [];
  });
  protected readonly progress = computed(() => {
    const s = this.selected();
    const [c, p, n, na] = s?.req ?? [0, 0, 0, 0];
    const applicable = c + p + n;
    return {
      pct: applicable ? `${(Math.floor((c / applicable) * 1000) / 10).toFixed(1)}%` : '–',
      slices: [
        { name: 'Compliant', value: c, color: RA_COLORS.green },
        { name: 'Partial', value: p, color: '#facc15' },
        { name: 'Non-Compliant', value: n, color: RA_COLORS.red },
        { name: 'Not Applicable', value: na, color: '#cbd5e1' }
      ]
    };
  });
  protected readonly assetSample = computed<LinkedAsset[]>(() => {
    if (LIVE) return this.detail()?.assets ?? [];
    const s = this.selected();
    if (!s) return [];
    const classes = CATEGORY_CLASSES[s.category] ?? ASSET_CLASSES;
    return Array.from({ length: Math.min(8, s.linkedAssets) }, (_, i) => ({
      id: `AST-${String(2000 + i * 37 + s.code.length * 11).padStart(5, '0')}`,
      cls: classes[i % classes.length]!,
      site: ['Tech Park Office', 'Central Warehouse', 'Riverside Plant'][i % 3]!,
      status: (i < s.req[2] ? 'Non-Compliant' : i < s.req[2] + s.req[1] ? 'Partial' : 'Compliant') as StdStatus
    }));
  });

  /* ----- modals ----- */
  protected readonly modal = signal<'standard' | 'settings' | null>(null);
  protected readonly editingCode = signal<string | null>(null);
  protected readonly submitted = signal(false);
  protected form: StandardForm = { ...EMPTY_STANDARD };
  protected settingsForm = { ...this.settings() };

  /* ----- live data ----- */
  private readonly liveDetail = signal<{ key?: string; requirements: Requirement[]; checks: ComplianceCheck[]; documents: StdDocument[]; assets: LinkedAsset[] } | null>(null);
  /** The loaded detail, once it is that of the selected standard */
  private readonly detail = computed(() => (this.liveDetail()?.key === this.selected()?.key ? this.liveDetail() : null));
  private readonly selectedKey = computed(() => this.selected()?.key);

  constructor() {
    if (!LIVE) return;
    void this.api.read(() => this.reload());
    effect(() => {
      const key = this.selectedKey();
      if (key) untracked(() => this.loadDetail(key));
    });
  }

  private async reload(): Promise<void> {
    const [settings, rows, options] = await Promise.all([
      this.api.get<Settings>(`${API}/settings`), this.api.all<Standard>(API, { all: true }),
      this.api.get<{ assetClasses: string[]; categoryClasses: Record<string, string[]> }>(`${API}/options`)
    ]);
    fill(ASSET_CLASSES, options.assetClasses);
    Object.assign(CATEGORY_CLASSES, options.categoryClasses);
    const standards = rows.map(toStandard);
    fill(ISSUERS, [...ISSUERS, ...distinct(standards.map((s) => s.issuer)).filter((i) => !ISSUERS.includes(i))]);
    this.settings.set(settings);
    this.standards.set(standards);
  }

  private loadDetail(key: string): void {
    void this.api.read(async () => {
      const detail = await this.api.get<StandardDetail>(`${API}/${key}`);
      if (this.selectedKey() === key) this.apply(detail);
    });
  }

  /** Shows the standard as the service has it now; a new one comes first. */
  private apply(d: StandardDetail): Standard {
    const saved = toStandard(d.standard);
    this.standards.update((list) => (list.some((s) => s.key === saved.key) ? list.map((s) => (s.key === saved.key ? saved : s)) : [saved, ...list]));
    if (saved.key === this.selectedKey()) this.liveDetail.set({
      key: saved.key,
      requirements: d.requirements.map((r) => withDefaults({ evidence: '–' }, r) as Requirement),
      checks: d.checks.map((c) => withDefaults({ by: '–' }, c) as ComplianceCheck),
      documents: d.documents.map((f) => ({ name: f.name, type: f.type, updated: f.date, url: f.url })),
      assets: d.assets.slice(0, MAX_ASSETS).map((a) => withDefaults({ cls: '–', site: '–', status: '–' }, a) as LinkedAsset)
    });
    return saved;
  }

  /** Sends one change of a standard and shows the result; `message` gets the standard as saved. */
  private change(send: () => Promise<StandardDetail>, message: (saved: Standard, detail: StandardDetail) => string): void {
    this.menuCode.set(null);
    this.headMenu.set(false);
    void this.api.run(async () => {
      const detail = await send();
      return message(this.apply(detail), detail);
    });
  }

  protected catTone(c: string): string {
    return CATEGORY_TONE[c] ?? 'grey';
  }

  protected daysTo(iso: string): number {
    return daysBetween(TODAY_ISO, iso);
  }

  protected applies(s: Standard, cls: string): boolean {
    return (CATEGORY_CLASSES[s.category] ?? []).includes(cls);
  }

  protected setFilter(sig: { set: (v: string) => void }, value: string): void {
    sig.set(value);
    this.page.set(1);
  }

  protected setTab(key: string): void {
    this.tab.set(key);
    this.page.set(1);
    this.menuCode.set(null);
  }

  protected openCategory(name: string): void {
    this.category.set(name);
    this.setTab('standards');
  }

  protected select(s: Standard, tab?: DetailTab): void {
    this.selectedCode.set(s.code);
    if (tab) this.detailTab.set(tab);
    this.menuCode.set(null);
    this.headMenu.set(false);
  }

  protected toggleCheck(code: string, on: boolean): void {
    this.checked.set(this.checked().toggle(code, on));
  }

  protected toggleAll(on: boolean): void {
    this.checked.set(this.checked().setAll(this.paged().map((s) => s.code), on));
  }

  protected allChecked(): boolean {
    return this.checked().all(this.paged().map((s) => s.code));
  }

  protected setStatus(s: Standard, status: StdStatus): void {
    if (LIVE) {
      this.change(() => this.api.put(`${API}/${s.key}/status`, { status }), () => `${s.code} marked ${status}`);
      return;
    }
    this.patch(s.code, { status });
    this.menuCode.set(null);
    this.headMenu.set(false);
    this.toast.show(`${s.code} marked ${status}`);
  }

  protected markReviewed(s: Standard): void {
    if (LIVE) {
      this.change(() => this.api.put(`${API}/${s.key}/review`), (saved) => `${s.code} reviewed – next review ${isoLabel(saved.nextReview)}`);
      return;
    }
    this.patch(s.code, { nextReview: addMonthsIso(TODAY_ISO, 12), lifecycle: s.lifecycle === 'Expired' ? 'Current' : s.lifecycle });
    this.menuCode.set(null);
    this.headMenu.set(false);
    this.toast.show(`${s.code} reviewed – next review ${isoLabel(addMonthsIso(TODAY_ISO, 12))}`);
  }

  protected setLifecycle(s: Standard, lifecycle: Standard['lifecycle']): void {
    if (LIVE) {
      this.change(() => this.api.put(`${API}/${s.key}/lifecycle`, { lifecycle }), () => `${s.code} set to ${lifecycle}`);
      return;
    }
    this.patch(s.code, { lifecycle });
    this.headMenu.set(false);
    this.menuCode.set(null);
    this.toast.show(`${s.code} set to ${lifecycle}`);
  }

  protected remove(s: Standard): void {
    if (LIVE) {
      this.menuCode.set(null);
      this.headMenu.set(false);
      if (!confirm(`Delete ${s.code} – ${s.name}?`)) return;
      void this.api.run(async () => {
        await this.api.delete(`${API}/${s.key}`);
        this.standards.update((list) => list.filter((x) => x.key !== s.key));
        this.checked.set(this.checked().toggle(s.code, false));
        if (this.selectedCode() === s.code) this.selectedCode.set(this.standards()[0]?.code ?? '');
        return `${s.code} deleted`;
      });
      return;
    }
    this.standards.update((list) => list.filter((x) => x.code !== s.code));
    this.checked.set(this.checked().toggle(s.code, false));
    if (this.selectedCode() === s.code) this.selectedCode.set(this.standards()[0]?.code ?? '');
    this.menuCode.set(null);
    this.headMenu.set(false);
    this.toast.show(`${s.code} deleted`);
  }

  protected runCheck(s: Standard): void {
    if (LIVE) {
      this.change(() => this.api.post(`${API}/${s.key}/checks`), (_, { checks }) => `Compliance check completed: ${checks[0]!.score}% – ${checks[0]!.result}`);
      return;
    }
    const [c, p, n] = s.req;
    const score = Math.round((c / Math.max(1, c + p + n)) * 1000) / 10;
    const result: StdStatus = score >= 90 ? 'Compliant' : score >= 70 ? 'Partial' : 'Non-Compliant';
    const list = this.extraChecks()[s.code] ?? [];
    const check: ComplianceCheck = { id: `CHK-${s.code.replace(/\W/g, '').slice(0, 8)}-${5 + list.length}`, date: TODAY_ISO, by: 'Demo Admin', score, result };
    this.extraChecks.update((m) => ({ ...m, [s.code]: [check, ...list] }));
    this.patch(s.code, { status: result });
    this.toast.show(`Compliance check completed: ${score}% – ${result}`);
  }

  protected download(name: string, url?: string): void {
    if (LIVE) {
      if (url) openFile(url);
      return;
    }
    this.toast.show(`Downloading "${name}"`);
  }

  /* ----- create / edit ----- */
  protected openCreate(): void {
    this.form = LIVE ? { ...EMPTY_STANDARD, effective: '', nextReview: addMonthsIso(today(), 12) } : { ...EMPTY_STANDARD };
    this.editingCode.set(null);
    this.submitted.set(false);
    this.modal.set('standard');
  }

  protected openEdit(s: Standard): void {
    this.form = {
      code: s.code, name: s.name, category: s.category, version: s.version, status: s.status, effective: s.effective, nextReview: s.nextReview,
      owner: s.owner, issuer: s.issuer, description: s.description
    };
    this.editingCode.set(s.code);
    this.selectedCode.set(s.code);
    this.submitted.set(false);
    this.menuCode.set(null);
    this.headMenu.set(false);
    this.modal.set('standard');
  }

  protected invalid(value: string): boolean {
    return this.submitted() && !value.trim();
  }

  protected codeTaken(): boolean {
    const code = this.form.code.trim();
    return !!code && code !== this.editingCode() && this.standards().some((s) => s.code.toLowerCase() === code.toLowerCase());
  }

  protected save(): void {
    this.submitted.set(true);
    const f = this.form;
    if (!f.code.trim() || !f.name.trim() || !f.category || !f.version.trim() || this.codeTaken()) return;
    const code = f.code.trim();
    const editing = this.editingCode();
    if (LIVE) {
      const key = this.standards().find((s) => s.code === editing)?.key;
      void this.api.run(async () => {
        const saved = this.apply(editing ? await this.api.put<StandardDetail>(`${API}/${key}`, f) : await this.api.post<StandardDetail>(API, f));
        this.selectedCode.set(saved.code);
        if (!editing) {
          this.page.set(1);
          this.detailTab.set('overview');
        } else if (saved.code !== editing) {
          this.checked.set(this.checked().toggle(editing, false));
        }
        this.modal.set(null);
        return `${saved.code} ${editing ? 'updated' : 'added'}`;
      });
      return;
    }
    const fields = {
      code, name: f.name.trim(), category: f.category, version: f.version.trim(), status: f.status, effective: f.effective, nextReview: f.nextReview,
      owner: f.owner.trim() || 'Compliance Team', issuer: f.issuer, description: f.description.trim()
    };
    if (editing) {
      this.standards.update((list) => list.map((s) => (s.code === editing ? { ...s, ...fields, applicability: s.category === f.category ? s.applicability : [] } : s)));
      this.toast.show(`${code} updated`);
    } else {
      const s: Standard = {
        ...fields, lifecycle: 'Current', applicability: [], req: f.status === 'Compliant' ? [10, 0, 0, 0] : f.status === 'Partial' ? [6, 3, 1, 0] : [4, 2, 4, 0],
        linkedAssets: 0, documents: 0, description: fields.description || 'No description yet.'
      };
      this.standards.update((list) => [s, ...list]);
      this.page.set(1);
      this.detailTab.set('overview');
      this.toast.show(`${code} added`);
    }
    this.selectedCode.set(code);
    this.modal.set(null);
  }

  protected openSettings(): void {
    if (LIVE) {
      void this.api.read(async () => {
        this.settings.set(await this.api.get<Settings>(`${API}/settings`));
        this.settingsForm = { ...this.settings() };
        this.modal.set('settings');
      });
      return;
    }
    this.settingsForm = { ...this.settings() };
    this.modal.set('settings');
  }

  protected saveSettings(): void {
    if (LIVE) {
      void this.api.run(async () => {
        this.settings.set(await this.api.put<Settings>(`${API}/settings`, this.settingsForm));
        this.page.set(1);
        this.modal.set(null);
        return 'Settings saved';
      });
      return;
    }
    this.settings.set({ ...this.settingsForm });
    this.page.set(1);
    this.modal.set(null);
    this.toast.show('Settings saved');
  }

  protected onImport(input: HTMLInputElement): void {
    const file = input.files?.[0];
    if (LIVE) {
      input.value = '';
      if (!file) return;
      void this.api.run(async () => {
        const r = await this.api.sendFile<ImportResult>(`${API}/import`, file);
        await this.api.read(() => this.reload());
        return importNote(file.name, r);
      });
      return;
    }
    if (file) this.toast.show(`${file.name} uploaded – standards queued for validation`);
    input.value = '';
  }

  protected export(): void {
    const chosen = this.filtered().filter((s) => this.checked().has(s.code));
    const rows = chosen.length ? chosen : this.filtered();
    if (LIVE) {
      void this.api.run(async () => {
        await this.api.exportRows(`${API}/export`, 'regulations-standards.csv', rows.map((s) => s.key!), { all: true });
        return `Exported ${rows.length} standards`;
      });
      return;
    }
    downloadCsv('regulations-standards', ['Code', 'Regulation / Standard', 'Category', 'Version', 'Status', 'Lifecycle', 'Effective Date', 'Next Review', 'Owner'],
      rows.map((s) => [s.code, s.name, s.category, s.version, s.status, s.lifecycle, isoLabel(s.effective), isoLabel(s.nextReview), s.owner]));
    this.toast.show(`Exported ${rows.length} standards`);
  }

  protected exportRequirements(s: Standard): void {
    if (LIVE) {
      this.headMenu.set(false);
      void this.api.run(async () => {
        await this.api.download(`${API}/${s.key}/requirements/export`, `requirements-${s.code.replace(/\W+/g, '-').toLowerCase()}.csv`);
        return `${s.code} requirements exported`;
      });
      return;
    }
    downloadCsv(`requirements-${s.code.replace(/\W+/g, '-').toLowerCase()}`, ['Clause', 'Requirement', 'Status', 'Evidence'],
      requirementsOf(s).map((r) => [r.clause, r.title, r.status, r.evidence]));
    this.headMenu.set(false);
    this.toast.show(`${s.code} requirements exported`);
  }

  private patch(code: string, patch: Partial<Standard>): void {
    this.standards.update((list) => list.map((s) => (s.code === code ? { ...s, ...patch } : s)));
  }
}
