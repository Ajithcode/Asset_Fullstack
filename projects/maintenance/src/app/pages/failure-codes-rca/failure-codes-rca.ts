import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { isMockMode } from 'shared-ui';
import { apiErrorMessage } from '../../shared/maintenance-api';
import { MdmFailureCodeDto, MdmFailureCodes } from '../../shared/mdm-failure-codes';
import {
  Activity, Calendar, ChartColumn, CircleCheck, ClipboardList, Clock, Cog, Download, Funnel, Layers, Leaf, List, LucideAngularModule,
  LucideIconData, Network, Package, Pencil, Plus, Search, Settings, TriangleAlert, User, Wrench, X, Zap
} from 'lucide-angular';
import {
  CartesianChart, ChartSeries, Kpi, MkInsights, MkKpis, MkPageHead, MkToast, RA_COLORS, Toast, dateLabel, downloadCsv, nextId, num, pct, sumBy, toneOf
} from '../../kit';
import {
  ACTIONS, ActionStatus, ActionType, CATEGORIES, CAUSE_CATEGORIES, CapaAction, CauseCategory, FAILURE_CODES, FailureCode, HEADLINE, OTHER_FAILURES,
  OWNERS, RCA, RCA_METHODS, RCA_STATUSES, RcaRecord, RcaStatus, SEVERITIES, Severity, WORKFLOW_STEPS, CodeStatus
} from './failure-codes-rca.data';

interface CodeForm { code: string; description: string; category: string; severity: Severity | ''; status: CodeStatus; }
interface ActionForm { type: ActionType; description: string; owner: string; targetDate: string; status: ActionStatus; }
interface RcaForm { workOrder: string; method: string; status: RcaStatus; rootCause: string; }

const CAUSE_ICONS: Record<CauseCategory, LucideIconData> = { Man: User, Machine: Settings, Method: Network, Material: Package, Environment: Leaf };
const KIND_ICONS: Record<RcaRecord['assetKind'], LucideIconData> = { pump: Cog, motor: Settings, sensor: Activity, power: Zap };

const emptyRca = (): RcaRecord => ({
  workOrder: '—', asset: '—', assetKind: 'pump', failureDate: '—', status: 'Pending', method: RCA_METHODS[0], rootCause: 'Not yet analysed', stepsDone: 1,
  causes: { Man: [], Machine: [], Method: [], Material: [], Environment: [] }
});

/** Stands in while the code list is empty (api mode), so the template never reads a property of undefined. */
/** MDM failure code -> page row. MDM severities include Critical; the page scale tops out at High. Failure counts are not tracked by the backend. */
const fromMdm = (d: MdmFailureCodeDto): FailureCode => ({
  code: d.code,
  description: d.failureCodeName || d.description || d.code,
  category: d.category,
  severity: d.severity === 'Critical' || d.severity === 'High' ? 'High' : d.severity === 'Low' ? 'Low' : 'Medium',
  status: d.status === 'Inactive' ? 'Inactive' : 'Active',
  count: 0
});

const NO_CODE: FailureCode = { code: '', description: '–', category: '', severity: 'Low', status: 'Active', count: 0 };

@Component({
  selector: 'mnt-failure-codes-rca',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkKpis, MkInsights, MkToast, CartesianChart],
  templateUrl: './failure-codes-rca.html',
  styleUrls: ['../../shared/mnt-base.css', '../../kit/kit.css', './failure-codes-rca.css']
})
export class FailureCodesRcaPage {
  private readonly toast = inject(Toast);
  private readonly mdm = inject(MdmFailureCodes);
  /** Api mode: the code list comes from Master Data (/api/master-data/failure-codes); RCA / CAPA have no backend and stay empty. */
  protected readonly apiMode = !isMockMode();
  readonly saving = signal(false);

  protected readonly icons = { Plus, ClipboardList, Download, List, Search, Funnel, ChartColumn, Network, Wrench, Calendar, Pencil, X, CircleCheck };
  protected readonly crumbs = [{ label: 'Maintenance', link: '/maintenance' }, { label: 'Failure Codes / RCA' }];
  /** Page categories plus any extra ones the MDM codes use. */
  protected get categories(): string[] {
    return [...new Set([...CATEGORIES, ...this.codes().map((c) => c.category).filter(Boolean)])];
  }
  protected readonly severities = SEVERITIES;
  protected readonly methods = RCA_METHODS;
  protected readonly rcaStatuses = RCA_STATUSES;
  protected readonly causeCategories = CAUSE_CATEGORIES;
  protected readonly causeIcons = CAUSE_ICONS;
  protected readonly workflow = WORKFLOW_STEPS;
  protected readonly owners = OWNERS;
  protected readonly toneOf = toneOf;
  protected readonly pageIcon = Cog;

  readonly codes = signal<FailureCode[]>(FAILURE_CODES.map((c) => ({ ...c })));
  readonly rca = signal<Record<string, RcaRecord>>(structuredClone(RCA));
  readonly actions = signal<CapaAction[]>(ACTIONS.map((a) => ({ ...a })));
  readonly selectedCode = signal('FC-101');

  constructor() {
    if (this.apiMode) this.loadCodes();
  }

  private loadCodes(): void {
    this.mdm.list().subscribe({
      next: (list) => {
        const codes = (list ?? []).map(fromMdm);
        this.codes.set(codes);
        if (!codes.some((c) => c.code === this.selectedCode())) this.selectedCode.set(codes[0]?.code ?? '');
      },
      error: (err) => this.toast.show(`Could not load failure codes: ${apiErrorMessage(err)}`)
    });
  }

  // Failure code table filters
  readonly search = signal('');
  readonly showFilters = signal(false);
  readonly categoryFilter = signal('');
  readonly severityFilter = signal('');

  readonly filteredCodes = computed(() => {
    const q = this.search().trim().toLowerCase();
    return this.codes().filter((c) =>
      (!q || `${c.code} ${c.description} ${c.category}`.toLowerCase().includes(q)) &&
      (!this.categoryFilter() || c.category === this.categoryFilter()) &&
      (!this.severityFilter() || c.severity === this.severityFilter()));
  });

  readonly selected = computed(() => this.codes().find((c) => c.code === this.selectedCode()) ?? this.codes()[0] ?? NO_CODE);
  readonly selectedRca = computed(() => this.rca()[this.selected().code] ?? emptyRca());
  readonly thumbIcon = computed(() => KIND_ICONS[this.selectedRca().assetKind]);
  readonly codeActions = computed(() => this.actions().filter((a) => a.code === this.selected().code));

  readonly totalFailures = computed(() => sumBy(this.codes(), (c) => c.count) + OTHER_FAILURES);
  readonly topCode = computed(() => [...this.codes()].sort((a, b) => b.count - a.count)[0]);

  readonly kpis = computed<Kpi[]>(() => [
    // Api mode: failure counts / RCA timings have no backend, so the sample deltas are not shown.
    { label: 'Total Failures', value: num(this.totalFailures()), icon: Layers, tone: 'purple', ...(this.apiMode ? {} : { delta: HEADLINE.totalDelta, deltaGood: true, deltaNote: 'vs. prior period' }) },
    { label: 'RCA Completed', value: num(HEADLINE.rcaCompleted), suffix: `(${pct((HEADLINE.rcaCompleted / (this.totalFailures() || 1)) * 100)})`, icon: CircleCheck, tone: 'green' },
    { label: 'Avg. Time to RCA', value: this.apiMode ? '—' : HEADLINE.avgTimeToRca, icon: Clock, tone: 'amber', ...(this.apiMode ? {} : { delta: HEADLINE.avgTimeDelta, deltaGood: true }) },
    { label: 'Repeat Failures', value: num(HEADLINE.repeatFailures), icon: TriangleAlert, tone: 'red', ...(this.apiMode ? {} : { delta: HEADLINE.repeatDelta, deltaGood: true }) },
    { label: 'Top Failure Code', value: this.topCode()?.code ?? '—', sub: this.topCode() ? `(${this.topCode().description})` : '', icon: Wrench, tone: 'blue' }
  ]);

  // Pareto: codes by count (desc), "Others" last, with the running share on the right axis
  readonly pareto = computed(() => {
    const sorted = [...this.codes()].sort((a, b) => b.count - a.count);
    const labels = [...sorted.map((c) => c.code), 'Others'];
    const counts = [...sorted.map((c) => c.count), OTHER_FAILURES];
    const total = sumBy(counts, (v) => v) || 1;
    let running = 0;
    const cumulative = counts.map((v) => Math.round(((running += v) / total) * 1000) / 10);
    const series: ChartSeries[] = [
      { name: 'No. of Failures', values: counts, color: RA_COLORS.lavender, type: 'bar' },
      { name: 'Cumulative %', values: cumulative, color: RA_COLORS.purple, type: 'line', axis: 'right' }
    ];
    return { labels, series };
  });
  readonly pctFormat = (v: number) => `${Math.round(v)}%`;

  readonly insights = computed(() => {
    const c = this.selected();
    const r = this.selectedRca();
    const share = (c.count / (this.totalFailures() || 1)) * 100;
    const prev = this.codeActions().find((a) => a.type === 'Preventive');
    const cause = r.rootCause.charAt(0).toLowerCase() + r.rootCause.slice(1);
    return [
      `${c.description} (${c.code}) accounts for ${pct(share)} of total failures.`,
      `Root cause: ${cause}.`,
      prev ? `Preventive action: ${prev.description.charAt(0).toLowerCase() + prev.description.slice(1)}.` : 'Preventive action: not yet defined.',
      ...(this.apiMode ? [] : [HEADLINE.expectedImpact])
    ];
  });

  select(code: string): void {
    this.selectedCode.set(code);
  }

  /** Clicking a workflow step marks it and every earlier step done */
  setStep(index: number): void {
    this.patchRca({ stepsDone: this.selectedRca().stepsDone === index + 1 ? index : index + 1 });
  }

  private patchRca(patch: Partial<RcaRecord>): void {
    const code = this.selected().code;
    this.rca.update((all) => ({ ...all, [code]: { ...(all[code] ?? emptyRca()), ...patch } }));
  }

  // ===== Fishbone cause editing =====
  readonly editCauses = signal(false);
  readonly newCause: Record<CauseCategory, string> = { Man: '', Machine: '', Method: '', Material: '', Environment: '' };

  addCause(cat: CauseCategory): void {
    const text = this.newCause[cat].trim();
    if (!text) return;
    this.patchRca({ causes: { ...this.selectedRca().causes, [cat]: [...this.selectedRca().causes[cat], text] } });
    this.newCause[cat] = '';
  }

  removeCause(cat: CauseCategory, index: number): void {
    this.patchRca({ causes: { ...this.selectedRca().causes, [cat]: this.selectedRca().causes[cat].filter((_, i) => i !== index) } });
  }

  // ===== Actions =====
  toggleActionStatus(a: CapaAction): void {
    const status: ActionStatus = a.status === 'Completed' ? 'In Progress' : 'Completed';
    this.actions.update((list) => list.map((x) => (x.id === a.id ? { ...x, status } : x)));
    this.toast.show(`${a.id} marked ${status}`);
  }

  // ===== Drawers =====
  readonly drawer = signal<'code' | 'rca' | 'action' | null>(null);
  readonly submitted = signal(false);

  codeForm: CodeForm = this.blankCode();
  actionForm: ActionForm = this.blankAction();
  rcaForm: RcaForm = { workOrder: '', method: '', status: 'Pending', rootCause: '' };

  private blankCode(): CodeForm {
    return { code: nextId(this.codes().map((c) => c.code), 'FC-', 3), description: '', category: '', severity: '', status: 'Active' };
  }

  private blankAction(): ActionForm {
    return { type: 'Corrective', description: '', owner: '', targetDate: '', status: 'In Progress' };
  }

  private blankRca(): RcaForm {
    const r = this.selectedRca();
    return { workOrder: r.workOrder === '—' ? '' : r.workOrder, method: r.method, status: r.status, rootCause: r.rootCause };
  }

  open(kind: 'code' | 'rca' | 'action'): void {
    this.submitted.set(false);
    if (kind === 'code') this.codeForm = this.blankCode();
    if (kind === 'action') this.actionForm = this.blankAction();
    if (kind === 'rca') this.rcaForm = this.blankRca();
    this.drawer.set(kind);
  }

  close(): void {
    this.drawer.set(null);
  }

  /** Cancel resets the open form to its initial values and closes the drawer */
  reset(): void {
    const kind = this.drawer();
    if (kind) this.open(kind);
    this.close();
  }

  saveCode(): void {
    this.submitted.set(true);
    const f = this.codeForm;
    if (!f.code.trim() || !f.description.trim() || !f.category || !f.severity) return;
    if (this.codes().some((c) => c.code === f.code.trim())) {
      this.toast.show(`${f.code} already exists`);
      return;
    }
    const code: FailureCode = { code: f.code.trim(), description: f.description.trim(), category: f.category, severity: f.severity, status: f.status, count: 0 };
    if (this.apiMode) {
      if (this.saving()) return;
      this.saving.set(true);
      this.mdm.create({ failureCodeName: code.description, code: code.code, category: code.category, severity: code.severity, description: code.description, status: code.status })
        .subscribe({
          next: (dto) => {
            this.saving.set(false);
            const saved = dto ? fromMdm(dto) : code;
            this.codes.update((list) => [...list, saved]);
            this.selectedCode.set(saved.code);
            this.close();
            this.toast.show(`Failure code ${saved.code} added`);
          },
          error: (err) => {
            this.saving.set(false);
            this.toast.show(`Could not add ${code.code}: ${apiErrorMessage(err)}`);
          }
        });
      return;
    }
    this.codes.update((list) => [...list, code]);
    this.rca.update((all) => ({ ...all, [code.code]: emptyRca() }));
    this.selectedCode.set(code.code);
    this.close();
    this.toast.show(`Failure code ${code.code} added`);
  }

  saveRca(): void {
    this.submitted.set(true);
    const f = this.rcaForm;
    if (!f.method || !f.rootCause.trim()) return;
    const stepsDone = f.status === 'Completed' ? Math.max(this.selectedRca().stepsDone, 2) : this.selectedRca().stepsDone;
    this.patchRca({ workOrder: f.workOrder.trim() || '—', method: f.method, status: f.status, rootCause: f.rootCause.trim(), stepsDone });
    this.close();
    this.toast.show(`RCA updated for ${this.selected().code}`);
  }

  saveAction(): void {
    this.submitted.set(true);
    const f = this.actionForm;
    if (!f.description.trim() || !f.owner || !f.targetDate) return;
    const id = nextId(this.actions().map((a) => a.id), 'ACT-', 3);
    const action: CapaAction = {
      id, code: this.selected().code, type: f.type, description: f.description.trim(), owner: f.owner,
      targetDate: dateLabel(new Date(f.targetDate)), status: f.status
    };
    this.actions.update((list) => [...list, action]);
    this.close();
    this.toast.show(`${f.type} action added for ${action.code}`);
  }

  exportCsv(): void {
    downloadCsv('failure-codes', ['Failure Code', 'Description', 'Category', 'Severity', 'Status', 'Failures'],
      this.filteredCodes().map((c) => [c.code, c.description, c.category, c.severity, c.status, c.count]));
  }
}
