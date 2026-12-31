import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DateScopeService, SiteScopeService, siteOfLocation } from 'shared-ui';
import {
  Calendar, CalendarDays, ChartColumn, ChartNoAxesCombined, CircleCheck, ClipboardCheck, ClipboardList, Download, EllipsisVertical, Eye, Files,
  ListChecks, LucideAngularModule, Pencil, Play, Plus, Search, Settings, Target, TriangleAlert, X, ChartPie
} from 'lucide-angular';
import { MkCrumbs, MkToast, Toast, downloadCsv, nextId, num } from '../../../kit';
import { CartesianChart, ChartSeries, ChartSlice, DonutChart, RA_COLORS } from '../../../kit/charts';
import { AA_CRUMBS, AA_TODAY, AaKpi, AaKpis, AaPager, AaStatus, aaDate, aaPageRows } from '../aa1-common';
import {
  AUDIT_TYPES, AuditType, CAMPAIGN_STATUSES, CATEGORY_OPTIONS, Campaign, CampaignForm, CampaignStatus, CampaignTemplate, EMPTY_FORM, Finding,
  LOCATION_OPTIONS, OWNERS, PERIODS, Period, SEED_CAMPAIGNS, SEED_FINDINGS, TEMPLATES, TYPE_TONES
} from './audit-campaign.data';
import { AcApi, LIVE, distinct, fill, seg, today, withDefaults } from '../../../api/ac-api';

type Tab = 'campaigns' | 'tasks' | 'findings' | 'reports';

/** A task as the service sends it: the campaign by its code */
interface TaskRow extends Omit<AuditTask, 'campaign'> {
  campaign: string;
}

interface AuditTask {
  id: string;
  campaign: Campaign;
  task: string;
  location: string;
  assignee: string;
  due: string;
  progress: number;
  status: string;
}

@Component({
  selector: 'ac-audit-campaign',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkCrumbs, MkToast, AaKpis, AaPager, AaStatus, DonutChart, CartesianChart],
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../aa1-common.css', './audit-campaign.css'],
  templateUrl: './audit-campaign.html'
})
export class AuditCampaignPage {
  private readonly toast = inject(Toast);
  private readonly api = inject(AcApi);
  /** Date range chosen in the header (campaigns, by start date); intersects the page's own period */
  private readonly dateScope = inject(DateScopeService);

  protected readonly crumbs = [...AA_CRUMBS, { label: 'Audit Campaigns' }];
  protected readonly icons = {
    ClipboardCheck, Plus, Files, Download, Settings, CalendarDays, ListChecks, TriangleAlert, ChartColumn, Search, Calendar, Eye, Pencil,
    EllipsisVertical, X, Play, CircleCheck, ChartNoAxesCombined, ChartPie, ClipboardList
  };
  protected readonly statuses = CAMPAIGN_STATUSES;
  protected readonly types = AUDIT_TYPES;
  protected readonly locations = LOCATION_OPTIONS;
  protected readonly categories = CATEGORY_OPTIONS;
  protected readonly owners = OWNERS;
  protected readonly periods = PERIODS;
  protected readonly templates = TEMPLATES;
  protected readonly typeTones = TYPE_TONES;
  protected readonly date = aaDate;
  protected readonly tabs: { key: Tab; label: string; icon: typeof CalendarDays }[] = [
    { key: 'campaigns', label: 'Campaigns', icon: CalendarDays },
    { key: 'tasks', label: 'Audit Tasks', icon: ListChecks },
    { key: 'findings', label: 'Findings & Actions', icon: TriangleAlert },
    { key: 'reports', label: 'Reports', icon: ChartColumn }
  ];

  protected readonly tab = signal<Tab>('campaigns');
  protected readonly campaigns = signal<Campaign[]>(structuredClone(SEED_CAMPAIGNS));
  private readonly siteScope = inject(SiteScopeService);
  /** Rows of the site chosen in the header site selector. */
  protected readonly scoped = computed(() => this.campaigns().filter((r) => r.locations === 'All Locations' || r.locations.split(',').some((t) => this.siteScope.matches(t.trim()))));
  protected readonly findings = signal<Finding[]>(structuredClone(SEED_FINDINGS));

  /* ----- filters / list ----- */
  protected readonly search = signal('');
  protected readonly status = signal('All');
  protected readonly location = signal('All');
  protected readonly category = signal('All');
  protected readonly period = signal<Period>('This Year');
  protected readonly page = signal(1);
  protected readonly size = signal(5);
  protected readonly checked = signal<Set<string>>(new Set());
  protected readonly menuCode = signal<string | null>(null);

  constructor() {
    if (LIVE) this.loadPage();
    // New header date range: back to page 1, and untick campaigns out of range
    effect(() => {
      this.dateScope.value();
      untracked(() => {
        this.page.set(1);
        this.checked.update((set) => new Set([...set].filter((code) => this.dateScope.matches(this.scoped().find((c) => c.code === code)?.start))));
      });
    });
  }

  /* ----- live data ----- */
  private readonly liveTasks = signal<TaskRow[]>([]);

  private loadPage(): void {
    void this.api.read(async () => {
      const [options, templates] = await Promise.all([
        this.api.get<{ categories: string[]; locations: string[]; owners: { name: string }[] }>('asset-audit/campaigns/options'),
        this.api.get<CampaignTemplate[]>('asset-audit/campaigns/templates')
      ]);
      fill(CATEGORY_OPTIONS, [...options.categories, 'All Assets']);
      fill(LOCATION_OPTIONS, [...options.locations, 'All Locations']);
      fill(OWNERS, distinct(options.owners.map((o) => o.name)));
      fill(TEMPLATES, templates);
    });
    void this.api.read(() => this.reload());
  }

  private async reload(): Promise<void> {
    const [campaigns, findings, tasks] = await Promise.all([
      this.api.all<Campaign>('asset-audit/campaigns'), this.api.get<Finding[]>('asset-audit/findings'), this.api.get<TaskRow[]>('asset-audit/campaigns/tasks')
    ]);
    this.campaigns.set(campaigns.map((c) => ({ ...withDefaults({ owner: '' }, c) } as Campaign)));
    this.findings.set(findings.map((f) => withDefaults({ action: '', owner: '' }, f) as Finding));
    this.liveTasks.set(tasks);
  }

  protected readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    return this.scoped().filter((c) =>
      (this.status() === 'All' || c.status === this.status()) &&
      (this.location() === 'All' || c.locations.includes(this.location()) || c.locations === 'All Locations') &&
      (this.category() === 'All' || c.scope.includes(this.category()) || c.scope.startsWith('All Assets')) &&
      this.inPeriod(c) && this.dateScope.matches(c.start) &&
      (!q || `${c.code} ${c.name}`.toLowerCase().includes(q))
    );
  });
  protected readonly paged = computed(() => aaPageRows(this.filtered(), this.page(), this.size()));
  protected readonly pageStart = computed(() => (Math.min(this.page(), Math.max(1, Math.ceil(this.filtered().length / this.size()))) - 1) * this.size());
  protected readonly allChecked = computed(() => this.paged().length > 0 && this.paged().every((c) => this.checked().has(c.code)));

  /** Campaigns counted in the figures (drafts are not live yet), started in the header date range */
  private readonly live = computed(() => this.scoped().filter((c) => c.status !== 'Draft' && this.dateScope.matches(c.start)));
  protected readonly liveTotal = computed(() => this.live().length);
  protected share(value: number): string {
    return `${Math.round((value / (this.liveTotal() || 1)) * 100)}%`;
  }
  protected clearChecked(): void {
    this.checked.set(new Set());
  }
  private count(s: CampaignStatus): number {
    return this.live().filter((c) => c.status === s).length;
  }

  protected readonly accuracy = computed(() => {
    const done = this.live().filter((c) => c.accuracy !== undefined);
    return done.length ? done.reduce((a, c) => a + c.accuracy!, 0) / done.length : 0;
  });

  protected readonly kpis = computed<AaKpi[]>(() => [
    { label: 'Total Campaigns', value: num(this.live().length), icon: CalendarDays, tone: 'purple' },
    { label: 'Active Campaigns', value: num(this.count('In Progress')), icon: Play, tone: 'green' },
    { label: 'Completed Campaigns', value: num(this.count('Completed')), icon: CircleCheck, tone: 'teal' },
    { label: 'Overdue Campaigns', value: num(this.count('Overdue')), icon: TriangleAlert, tone: 'red' },
    { label: 'Audit Accuracy', value: `${this.accuracy().toFixed(1)}%`, icon: Target, tone: 'purple' }
  ]);

  protected readonly progressSlices = computed<ChartSlice[]>(() => [
    { name: 'Completed', value: this.count('Completed'), color: '#16a34a' },
    { name: 'In Progress', value: this.count('In Progress'), color: '#3b82f6' },
    { name: 'Planned', value: this.count('Planned'), color: '#b8b8c2' },
    { name: 'Overdue', value: this.count('Overdue'), color: RA_COLORS.red }
  ]);

  private readonly typeColors: Record<AuditType, string> = {
    'Physical Audit': '#a259f5', 'Stock Audit': '#3b8ff0', 'Condition Audit': '#facc15', 'Compliance Audit': '#c39bf7', 'Cycle Count': '#34d399'
  };
  protected readonly typeLabels = computed(() => this.typesInUse().map((t) => t.replace(' ', '\n')));
  private readonly typesInUse = computed(() => AUDIT_TYPES.filter((t) => this.live().some((c) => c.type === t)));
  /** One series per type so every bar gets its own colour (stacked: one bar per column) */
  protected readonly typeSeries = computed<ChartSeries[]>(() => {
    const types = this.typesInUse();
    return types.map((t, i) => ({
      name: t, color: this.typeColors[t], type: 'bar' as const,
      values: types.map((_, k) => (k === i ? this.live().filter((c) => c.type === t).length : 0))
    }));
  });

  protected readonly upcoming = computed(() =>
    this.scoped().filter((c) => c.status === 'Planned' || c.status === 'Draft').sort((a, b) => a.start.localeCompare(b.start))
  );
  protected readonly showAllUpcoming = signal(false);

  /* ----- Audit Tasks tab: one task per location of each open campaign ----- */
  protected readonly taskSearch = signal('');
  protected readonly tasks = computed<AuditTask[]>(() => {
    if (LIVE) {
      const byCode = new Map(this.scoped().map((c) => [c.code, c]));
      const text = this.taskSearch().trim().toLowerCase();
      return this.liveTasks()
        .flatMap((t) => (byCode.has(t.campaign) ? [{ ...t, assignee: t.assignee ?? '', campaign: byCode.get(t.campaign)! }] : []))
        .filter((t) => !text || `${t.id} ${t.campaign.code} ${t.task} ${t.assignee}`.toLowerCase().includes(text));
    }
    const auditors = OWNERS;
    const out: AuditTask[] = [];
    this.scoped().filter((c) => c.status !== 'Completed' && c.status !== 'Draft').forEach((c, ci) => {
      c.locations.split(',').map((l) => l.trim()).forEach((loc, li) => {
        const progress = c.status === 'Planned' ? 0 : Math.min(100, Math.max(0, c.progress + (li % 2 ? -10 : 10)));
        out.push({
          id: `TSK-${String(301 + out.length).padStart(4, '0')}`, campaign: c, task: `Verify ${c.scope.toLowerCase()} at ${loc}`, location: loc,
          assignee: auditors[(ci + li) % auditors.length]!, due: c.end, progress,
          status: c.status === 'Overdue' ? 'Overdue' : progress >= 100 ? 'Completed' : progress > 0 ? 'In Progress' : 'Planned'
        });
      });
    });
    const q = this.taskSearch().trim().toLowerCase();
    return out.filter((t) => !q || `${t.id} ${t.campaign.code} ${t.task} ${t.assignee}`.toLowerCase().includes(q));
  });

  /* ----- Reports tab ----- */
  protected readonly completed = computed(() => this.live().filter((c) => c.status === 'Completed').sort((a, b) => b.start.localeCompare(a.start)));
  protected readonly accuracyLabels = computed(() => this.completed().slice(0, 8).reverse().map((c) => c.code.slice(-3)));
  protected readonly accuracySeries = computed<ChartSeries[]>(() => [
    { name: 'Accuracy (%)', color: RA_COLORS.purple, type: 'bar', values: this.completed().slice(0, 8).reverse().map((c) => c.accuracy ?? 0) }
  ]);
  protected readonly pctFormat = (v: number) => `${v.toFixed(0)}%`;

  /* ----- modals ----- */
  protected readonly formOpen = signal(false);
  protected readonly editCode = signal<string | null>(null);
  protected form: CampaignForm = { ...EMPTY_FORM };
  protected readonly formSubmitted = signal(false);
  protected readonly viewCode = signal<string | null>(null);
  protected readonly viewed = computed(() => this.scoped().find((c) => c.code === this.viewCode()) ?? null);
  protected readonly templatesOpen = signal(false);
  protected readonly settingsOpen = signal(false);
  protected settings = { reminders: true, autoClose: false, photoEvidence: true, tolerance: 2 };

  private inPeriod(c: Campaign): boolean {
    const p = this.period();
    if (p === 'All Time') return true;
    const year = AA_TODAY.slice(0, 4);
    if (p === 'This Year') return c.start.startsWith(year) || c.end.startsWith(year);
    if (p === 'This Month') return c.start.slice(0, 7) <= AA_TODAY.slice(0, 7) && c.end.slice(0, 7) >= AA_TODAY.slice(0, 7);
    if (LIVE) {
      const first = Math.floor((Number(AA_TODAY.slice(5, 7)) - 1) / 3) * 3 + 1;
      const month = (n: number) => `${year}-${String(n).padStart(2, '0')}`;
      return c.end >= `${month(first)}-01` && c.start <= `${month(first + 2)}-31`;
    }
    // This Quarter (Oct – Dec)
    return c.end >= `${year}-10-01` && c.start <= `${year}-12-31`;
  }

  protected typeTone(t: AuditType): string {
    return this.typeTones[t];
  }

  protected progressColor(c: Campaign): string {
    return c.status === 'Overdue' ? '#ef4444' : '#4318ff';
  }

  protected toggleCheck(code: string): void {
    const s = new Set(this.checked());
    if (s.has(code)) s.delete(code); else s.add(code);
    this.checked.set(s);
  }

  protected toggleAll(): void {
    const s = new Set(this.checked());
    const all = this.allChecked();
    this.paged().forEach((c) => (all ? s.delete(c.code) : s.add(c.code)));
    this.checked.set(s);
  }

  protected resetFilters(): void {
    this.search.set(''); this.status.set('All'); this.location.set('All'); this.category.set('All'); this.period.set('This Year');
    this.page.set(1);
  }

  /* ----- create / edit ----- */
  protected openCreate(template?: CampaignTemplate): void {
    this.editCode.set(null);
    this.form = LIVE ? { ...EMPTY_FORM, type: 'Physical Audit', status: 'Planned', locations: '', owner: '', start: today(), end: today() } : { ...EMPTY_FORM };
    if (template) {
      const start = new Date(`${this.form.start}T00:00`);
      start.setDate(start.getDate() + template.days - 1);
      this.form = { ...this.form, name: template.name, type: template.type, scope: template.scope, end: start.toISOString().slice(0, 10) };
    }
    this.templatesOpen.set(false);
    this.formSubmitted.set(false);
    this.formOpen.set(true);
  }

  protected openEdit(c: Campaign): void {
    this.menuCode.set(null);
    this.editCode.set(c.code);
    this.form = { name: c.name, type: c.type, scope: c.scope, locations: c.locations, start: c.start, end: c.end, owner: c.owner, status: c.status, notes: c.notes ?? '' };
    this.formSubmitted.set(false);
    this.formOpen.set(true);
  }

  protected formInvalid(): boolean {
    const f = this.form;
    return !f.name.trim() || !f.scope.trim() || !f.locations.trim() || !f.start || !f.end || f.end < f.start;
  }

  protected saveForm(): void {
    this.formSubmitted.set(true);
    if (this.formInvalid()) return;
    const f = this.form;
    const code = this.editCode();
    if (LIVE) {
      void this.api.run(async () => {
        const saved = code
          ? await this.api.put<Campaign>(`asset-audit/campaigns/${seg(code)}`, f)
          : await this.api.post<Campaign>('asset-audit/campaigns', f);
        this.formOpen.set(false);
        await this.reload();
        if (code) return `${code} updated`;
        this.resetFilters();
        this.page.set(Math.floor(Math.max(0, this.filtered().findIndex((c) => c.code === saved.code)) / this.size()) + 1);
        return `Campaign ${saved.code} created`;
      });
      return;
    }
    if (code) {
      this.campaigns.update((rows) => rows.map((c) => (c.code === code ? {
        ...c, name: f.name.trim(), type: f.type, scope: f.scope.trim(), locations: f.locations.trim(), start: f.start, end: f.end, owner: f.owner,
        status: f.status, notes: f.notes, progress: f.status === 'Completed' ? 100 : c.progress
      } : c)));
      this.toast.show(`${code} updated`);
    } else {
      const newCode = nextId(this.scoped().map((c) => c.code), 'AUD-2026-', 3);
      this.campaigns.update((rows) => [...rows, {
        code: newCode, name: f.name.trim(), type: f.type, scope: f.scope.trim(), locations: f.locations.trim(), start: f.start, end: f.end,
        owner: f.owner, status: f.status, notes: f.notes, progress: f.status === 'Completed' ? 100 : 0
      }]);
      this.resetFilters();
      this.page.set(Math.ceil(this.scoped().length / this.size()));
      this.toast.show(`Campaign ${newCode} created`);
    }
    this.formOpen.set(false);
  }

  /* ----- row actions ----- */
  protected setStatus(c: Campaign, status: CampaignStatus): void {
    this.menuCode.set(null);
    if (LIVE) {
      const left = (c.totalAssets ?? 0) - (c.checkedAssets ?? 0);
      if (status === 'Completed' && left > 0 && !confirm(`${left} asset${left === 1 ? ' has' : 's have'} not been checked yet. Complete ${c.code} anyway?`)) return;
      const step = status === 'Planned' ? 'plan' : status === 'Completed' ? 'complete' : 'start';
      void this.api.run(async () => {
        await this.api.post(`asset-audit/campaigns/${seg(c.code)}/${step}`, status === 'Completed' ? { acceptUnchecked: left > 0 } : {});
        await this.reload();
        return `${c.code} marked ${status}`;
      });
      return;
    }
    this.campaigns.update((rows) => rows.map((r) => (r.code === c.code ? {
      ...r, status, progress: status === 'Completed' ? 100 : status === 'In Progress' ? Math.max(r.progress, 5) : r.progress,
      accuracy: status === 'Completed' ? r.accuracy ?? 98.6 : r.accuracy
    } : r)));
    this.toast.show(`${c.code} marked ${status}`);
  }

  protected duplicate(c: Campaign): void {
    this.menuCode.set(null);
    if (LIVE) {
      void this.api.run(async () => {
        const copy = await this.api.post<Campaign>(`asset-audit/campaigns/${seg(c.code)}/duplicate`);
        await this.reload();
        return `${c.code} duplicated as ${copy.code} (Draft)`;
      });
      return;
    }
    const code = nextId(this.scoped().map((r) => r.code), 'AUD-2026-', 3);
    this.campaigns.update((rows) => [...rows, { ...c, code, name: `${c.name} (Copy)`, status: 'Draft', progress: 0, accuracy: undefined }]);
    this.toast.show(`${c.code} duplicated as ${code} (Draft)`);
  }

  protected remove(c: Campaign): void {
    this.menuCode.set(null);
    if (LIVE) {
      if (!confirm(`Delete ${c.code} – ${c.name}?`)) return;
      void this.api.run(async () => {
        await this.api.delete(`asset-audit/campaigns/${seg(c.code)}`);
        this.checked.update((set) => new Set([...set].filter((code) => code !== c.code)));
        await this.reload();
        return `${c.code} deleted`;
      });
      return;
    }
    this.campaigns.update((rows) => rows.filter((r) => r.code !== c.code));
    const s = new Set(this.checked()); s.delete(c.code); this.checked.set(s);
    this.toast.show(`${c.code} deleted`);
  }

  protected exportCsv(): void {
    const picked = this.checked();
    const rows = picked.size ? this.scoped().filter((c) => picked.has(c.code)) : this.filtered();
    if (LIVE) {
      void this.api.run(async () => {
        await this.api.exportRows('asset-audit/campaigns/export', 'audit-campaigns.csv', rows.map((c) => c.code));
        return `Exported ${rows.length} campaign${rows.length === 1 ? '' : 's'}`;
      });
      return;
    }
    downloadCsv('audit-campaigns', ['Campaign Code', 'Campaign Name', 'Audit Type', 'Asset Scope', 'Locations', 'Start Date', 'End Date', 'Progress %', 'Status', 'Owner'],
      rows.map((c) => [c.code, c.name, c.type, c.scope, c.locations, aaDate(c.start), aaDate(c.end), c.progress, c.status, c.owner]));
    this.toast.show(`Exported ${rows.length} campaign${rows.length === 1 ? '' : 's'}`);
  }

  protected openSettings(): void {
    this.settingsOpen.set(true);
    if (LIVE) void this.api.read(async () => (this.settings = await this.api.get('asset-audit/settings')));
  }

  protected saveSettings(): void {
    if (LIVE) {
      const { reminders, autoClose, photoEvidence, tolerance } = this.settings;
      void this.api.run(async () => {
        await this.api.put('asset-audit/settings', { reminders, autoClose, photoEvidence, tolerance });
        this.settingsOpen.set(false);
        return 'Audit campaign settings saved';
      });
      return;
    }
    this.settingsOpen.set(false);
    this.toast.show('Audit campaign settings saved');
  }

  /* ----- findings ----- */
  protected setFinding(f: Finding, status: Finding['status']): void {
    if (LIVE) {
      void this.api.run(async () => {
        await this.api.put(`asset-audit/findings/${seg(f.id)}/status`, { status });
        this.findings.update((rows) => rows.map((r) => (r.id === f.id ? { ...r, status } : r)));
        return `${f.id} marked ${status}`;
      });
      return;
    }
    this.findings.update((rows) => rows.map((r) => (r.id === f.id ? { ...r, status } : r)));
    this.toast.show(`${f.id} marked ${status}`);
  }

  protected exportReport(): void {
    if (LIVE) {
      void this.api.run(async () => {
        await this.api.download('asset-audit/campaigns/reports/accuracy/export', 'audit-campaign-accuracy.csv');
        return 'Campaign accuracy report exported';
      });
      return;
    }
    downloadCsv('audit-campaign-accuracy', ['Campaign Code', 'Campaign Name', 'Audit Type', 'End Date', 'Accuracy %'],
      this.completed().map((c) => [c.code, c.name, c.type, aaDate(c.end), c.accuracy ?? '']));
    this.toast.show('Campaign accuracy report exported');
  }
}
