import { Component, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import {
  Award, Bookmark, ClipboardCheck, FileSearch, GitCompareArrows, LucideAngularModule, LucideIconData, RefreshCw, ShieldCheck,
  TriangleAlert, Upload
} from 'lucide-angular';
import {
  AnalyticsApiService, AnalyticsGroup, PageData, PageFiltersDto, filterValue, kpiFigure, optionLabels, orDash, periodQuery
} from '../shared/analytics-api.service';
import { LivePage } from '../shared/live-page';
import { RaSavedViews, applyViewFilters } from '../shared/saved-views';
import { AnalyticsPage, LIVE, exportTable, percent, tablesRequest, isExportAction, withExportFormat, formatOfAction } from '../shared/analytics-common';
import { CartesianChart, ChartSeries, ChartSlice, DonutChart, GaugeChart, RA_COLORS } from '../shared/charts';
import {
  ActionPlan, DetailField, RaActionPlanDialog, RaDetailDialog, RaKpiCard, RaListDialog, RaSaveViewDialog, RaWidget
} from '../inspection-analytics/kit';
import {
  AREA_OPTIONS, CAPA_TARGET, COMPLIANCE_AREAS, CapaAction, ComplianceFinding, ComplianceView, ComplianceViewDto, EXPIRY_LABELS, EXPIRY_TYPES,
  ExpiringItem, LocationRow, REGULATION_OPTIONS, RISK_LEVELS, RiskLevel, SCORE_TARGET, buildComplianceView,
  mapCompliance
} from './compliance-analytics.data';
import { ComplianceFindingsTable, ComplianceLocationTable } from './compliance-tables';
import { ExportMenu } from 'shared-ui';

const GROUP: AnalyticsGroup = 'compliance-analytics';

interface KpiTile {
  key: 'score' | 'findings' | 'expiring' | 'capa' | 'risks';
  label: string;
  value: string;
  delta: string;
  up: boolean;
  good: boolean;
  icon: LucideIconData;
  tone: string;
}

type InsightAction = 'capa' | 'register' | 'critical' | 'environmental' | 'plan';

interface Insight {
  tone: string;
  icon: LucideIconData;
  title: string;
  text: string;
  primary: { label: string; action: InsightAction };
  secondary: { label: string; action: InsightAction };
}

interface ListSpec {
  title: string;
  subtitle: string;
  header: string[];
  rows: (string | number)[][];
  fileName: string;
}

interface DetailSpec {
  title: string;
  subtitle: string;
  fields: DetailField[];
  finding: ComplianceFinding | null;
}

const LEVELS: RiskLevel[] = ['Critical', 'High', 'Medium', 'Low'];
const LEVEL_COLORS: Record<RiskLevel, string> = { Critical: RA_COLORS.red, High: RA_COLORS.pink, Medium: RA_COLORS.orange, Low: RA_COLORS.blue };
const EXPIRY_COLORS = [RA_COLORS.purple, RA_COLORS.blue, RA_COLORS.green, RA_COLORS.orange];
const FINDING_HEADER = ['Finding ID', 'Requirement', 'Regulation', 'Area', 'Asset ID', 'Asset', 'Location', 'Severity', 'Due Date', 'Owner', 'Status'];
const CAPA_HEADER = ['CAPA ID', 'Action', 'Finding ID', 'Location', 'Owner', 'Due Date', 'Days Overdue'];
const EXPIRY_HEADER = ['ID', 'Item', 'Type', 'Regulation', 'Location', 'Expires', 'Days Left'];

/** Reports & Analytics > Compliance Analytics */
@Component({
  selector: 'app-ra-compliance-analytics',
  imports: [
    FormsModule, RouterLink, LucideAngularModule, CartesianChart, DonutChart, GaugeChart, RaWidget, RaKpiCard, RaListDialog,
    RaDetailDialog, RaActionPlanDialog, RaSaveViewDialog, ComplianceFindingsTable, ComplianceLocationTable, RaSavedViews
  , ExportMenu],
  templateUrl: './compliance-analytics.html',
  styleUrls: ['../shared/analytics-page.css', './compliance-analytics.css']
})
export class ComplianceAnalyticsPage extends AnalyticsPage {
  private readonly api = inject(AnalyticsApiService);
  private readonly live = LIVE ? new LivePage<ComplianceViewDto>(this.api, GROUP, this, 'compliance analytics') : null;
  /** View dropdown: the built-in view and the user's saved views (api mode only) */
  readonly savedViews = this.live?.views ?? null;
  private data: PageData<ComplianceViewDto> | null = null;
  readonly icons = { Bookmark, GitCompareArrows, RefreshCw, Upload };
  readonly areas = AREA_OPTIONS;
  regulations = REGULATION_OPTIONS;
  readonly riskLevels = RISK_LEVELS;
  readonly areaLabels = COMPLIANCE_AREAS;
  readonly expiryLabels = EXPIRY_LABELS;
  readonly capaTarget = CAPA_TARGET;
  readonly percentFormat = (v: number) => `${Math.round(v)}%`;

  area = '';
  regulation = '';
  risk = '';
  compare = false;

  view!: ComplianceView;
  kpis: KpiTile[] = [];
  insights: Insight[] = [];
  scoreSeries: ChartSeries[] = [];
  severitySeries: ChartSeries[] = [];
  statusSlices: ChartSlice[] = [];
  areaSeries: ChartSeries[] = [];
  capaSeries: ChartSeries[] = [];
  expirySeries: ChartSeries[] = [];

  list: ListSpec | null = null;
  detail: DetailSpec | null = null;
  plan: { context: string; title: string; owner: string } | null = null;
  saveOpen = false;
  /** Lower end of the score and closure axes; lowered when a value is below it */
  scoreMin = 70;
  capaMin = 70;

  constructor() {
    super();
    if (LIVE) {
      this.api.filters<PageFiltersDto>(GROUP).subscribe({
        next: ({ filters: f }) => {
          this.organizations = optionLabels('All organizations', f['organization']);
          this.locations = optionLabels('All locations', f['location']);
          this.regulations = optionLabels('All regulations', f['regulation']);
        },
        error: (err) => console.warn('[compliance-analytics] filters failed', err)
      });
    }
    this.apply();
  }

  override ngOnDestroy(): void {
    this.live?.stop();
    super.ngOnDestroy();
  }

  override refresh(): void {
    if (!LIVE) super.refresh();
    else if (!this.refreshing) this.apply();
  }

  private get filterValues(): Record<string, string | undefined> {
    return {
      organization: filterValue(this.organization), location: filterValue(this.location), area: filterValue(this.area),
      regulation: filterValue(this.regulation), risk: filterValue(this.risk)
    };
  }

  private showData(data: PageData<ComplianceViewDto> | null): void {
    this.data = data;
    this.show(
      data
        ? mapCompliance(data)
        : { ...buildComplianceView({ period: '', organization: '', location: '', area: '', regulation: '', risk: '' }), score: null, capaRate: null }
    );
  }

  /** Recomputes every widget from the filters. */
  apply(): void {
    if (this.live) {
      if (!this.view) this.showData(null);
      this.live.load({ ...periodQuery(this.period), ...this.filterValues }, false, (data) => this.showData(data));
      return;
    }
    const v = buildComplianceView({
      period: this.period,
      organization: this.organization,
      location: this.location,
      area: this.area,
      regulation: this.regulation,
      risk: this.risk
    });
    this.show(v);
  }

  /** The cards in api mode, each with its change against the previous period. */
  private liveKpis(): KpiTile[] {
    const tile = (key: KpiTile['key'], id: string, label: string, goodWhenUp: boolean, icon: LucideIconData, tone: string, format: (v: number) => string = String): KpiTile => {
      const f = kpiFigure(this.data?.kpis, id);
      const d = f.delta;
      return { key, label, value: orDash(f.value, format), delta: d === null ? '' : `${d > 0 ? '+' : ''}${d}%`, up: (d ?? 0) >= 0, good: !d || d > 0 === goodWhenUp, icon, tone };
    };
    return [
      tile('score', 'compliance-score', 'Overall Compliance Score', true, ShieldCheck, 'green', percent),
      tile('findings', 'open-findings', 'Open Audit Findings', false, FileSearch, 'pink'),
      tile('expiring', 'expiring', 'Expiring Certifications', false, Award, 'blue'),
      tile('capa', 'overdue-capa', 'Overdue CAPA Actions', false, ClipboardCheck, 'orange'),
      tile('risks', 'risks', 'Active Compliance Risks', false, TriangleAlert, 'red')
    ];
  }

  private show(v: ComplianceView): void {
    this.view = v;
    const floor = (values: number[]) => Math.min(70, ...values.filter((x) => Number.isFinite(x)).map((x) => Math.floor(x / 10) * 10));
    this.scoreMin = floor([...v.scoreSeries.overall, ...v.scoreSeries.regulatory, ...v.scoreSeries.safety, ...v.scoreSeries.environmental, ...v.scoreSeries.previous]);
    this.capaMin = floor(v.capaSeries);
    this.kpis = LIVE ? this.liveKpis() : [
      { key: 'score', label: 'Overall Compliance Score', value: percent(v.score ?? 0), delta: '', up: true, good: true, icon: ShieldCheck, tone: 'green' },
      { key: 'findings', label: 'Open Audit Findings', value: String(v.findings.length), delta: '', up: false, good: true, icon: FileSearch, tone: 'pink' },
      { key: 'expiring', label: 'Expiring Certifications', value: String(v.expiringSoon.length), delta: '', up: true, good: false, icon: Award, tone: 'blue' },
      { key: 'capa', label: 'Overdue CAPA Actions', value: String(v.capaOverdue.length), delta: '', up: false, good: true, icon: ClipboardCheck, tone: 'orange' },
      { key: 'risks', label: 'Active Compliance Risks', value: String(v.risks.length), delta: '', up: false, good: true, icon: TriangleAlert, tone: 'red' }
    ];
    this.buildScoreSeries();
    this.severitySeries = LEVELS.map((l) => ({ name: l, values: v.raised[l], color: LEVEL_COLORS[l] }));
    this.statusSlices = [
      { name: 'Compliant', value: v.status.compliant, color: RA_COLORS.green },
      { name: 'Partially Compliant', value: v.status.partial, color: RA_COLORS.orange },
      { name: 'Non-Compliant', value: v.status.nonCompliant, color: RA_COLORS.red },
      { name: 'Not Assessed', value: v.status.notAssessed, color: RA_COLORS.grey }
    ];
    this.areaSeries = [{ name: 'Open findings', values: COMPLIANCE_AREAS.map((a) => v.findings.filter((f) => f.area === a).length), color: RA_COLORS.purple }];
    this.capaSeries = [
      { name: 'Closure rate', values: v.capaSeries, color: RA_COLORS.purple },
      { name: 'Target', values: v.capaSeries.map(() => CAPA_TARGET), color: RA_COLORS.grey, dashed: true }
    ];
    this.expirySeries = EXPIRY_TYPES.map((t, k) => ({
      name: t,
      values: EXPIRY_LABELS.map((_, m) => v.expiring.filter((e) => e.type === t && e.monthIndex === m).length),
      color: EXPIRY_COLORS[k]
    }));
    this.buildInsights();
  }

  toggleCompare(): void {
    this.compare = !this.compare;
    this.buildScoreSeries();
    this.notify(this.compare ? LIVE ? 'Comparing the overall score with the same months a year earlier.' : 'Comparing the overall score with the same months of 2025.' : 'Period comparison turned off.');
  }

  private buildScoreSeries(): void {
    const s = this.view.scoreSeries;
    this.scoreSeries = [
      { name: 'Overall', values: s.overall, color: RA_COLORS.purple },
      { name: 'Regulatory', values: s.regulatory, color: RA_COLORS.blue },
      { name: 'Safety', values: s.safety, color: RA_COLORS.green },
      { name: 'Environmental', values: s.environmental, color: RA_COLORS.orange }
    ];
    if (this.compare) this.scoreSeries.push({ name: LIVE ? 'Overall (a year earlier)' : 'Overall (2025)', values: s.previous, color: RA_COLORS.grey, dashed: true });
  }

  private buildInsights(): void {
    const v = this.view;
    // Insights are only meaningful once there is compliance data in scope
    if (!v.findings.length && !v.capaOpen.length && !v.expiring.length && !v.environmental.length) {
      this.insights = [];
      return;
    }
    const critical = v.findings.filter((f) => f.severity === 'Critical').length;
    const soonSites = new Set(v.expiringSoon.map((e) => e.site)).size;
    const envBelow = v.environmental.filter((e) => e.score < SCORE_TARGET);
    const plural = (n: number, word: string) => `${n} ${word}${n === 1 ? '' : 's'}`;
    this.insights = [
      {
        tone: 'red', icon: TriangleAlert,
        title: `${plural(v.capaOverdue.length, 'CAPA action')} overdue`,
        text: `${plural(v.capaOverdue.length, 'corrective action')} ${v.capaOverdue.length === 1 ? 'is' : 'are'} past due and need attention to maintain compliance.`,
        primary: { label: 'View actions', action: 'capa' }, secondary: { label: 'Create action plan', action: 'plan' }
      },
      {
        tone: 'orange', icon: Award,
        title: `${v.expiringSoon.length} permits or certifications expire within 90 days`,
        text: `${v.expiringSoon.length} permits or certifications will expire in the next 90 days across ${plural(soonSites, 'location')}.`,
        primary: { label: 'Open register', action: 'register' }, secondary: { label: 'Create action plan', action: 'plan' }
      },
      {
        tone: 'red', icon: FileSearch,
        title: `${plural(critical, 'critical finding')} require${critical === 1 ? 's' : ''} management review`,
        text: 'Critical audit findings are open and need management review and approval of corrective actions.',
        primary: { label: 'View actions', action: 'critical' }, secondary: { label: 'Create action plan', action: 'plan' }
      },
      envBelow.length
        ? {
            tone: 'orange', icon: ShieldCheck,
            title: `Environmental compliance below target in ${plural(envBelow.length, 'location')}`,
            text: `Environmental compliance is below the ${SCORE_TARGET}% target at ${envBelow.map((e) => e.site).join(' and ')}.`,
            primary: { label: 'View details', action: 'environmental' }, secondary: { label: 'Create action plan', action: 'plan' }
          }
        : {
            tone: 'green', icon: ShieldCheck,
            title: 'Environmental compliance on target',
            text: `Every location in scope meets the ${SCORE_TARGET}% environmental compliance target.`,
            primary: { label: 'View details', action: 'environmental' }, secondary: { label: 'Create action plan', action: 'plan' }
          }
    ];
  }

  get statusTotal(): string {
    const s = this.view.status;
    return (s.compliant + s.partial + s.nonCompliant + s.notAssessed).toLocaleString('en-US');
  }

  get capaTotal(): number {
    return this.view.capaClosed + this.view.capaOpen.length;
  }

  get capaDisplay(): string {
    return orDash(this.view.capaRate, percent);
  }

  // ===== Header actions =====

  /** Page Export (CSV / PDF): the open compliance findings. */
  exportRequest = () =>
    tablesRequest({ title: 'Compliance Analytics', fileBase: 'compliance-analytics-open-findings', filters: this.exportFilters() }, () =>
      exportTable('compliance-analytics-open-findings', FINDING_HEADER, this.findingRows(this.view.findings))
    );

  /** A view picked in the View dropdown: its period and filters, then a reload. */
  applySavedView(filters: Record<string, string>): void {
    applyViewFilters(this, filters);
    this.apply();
  }

  saveNamedView(name: string): void {
    if (this.live) {
      this.live.saveView(name, this.period, this.filterValues, () => {
        this.saveOpen = false;
        this.saveView(name);
      });
      return;
    }
    this.saveOpen = false;
    this.saveView(name);
  }

  // ===== KPI cards =====

  kpiAction(kpi: KpiTile, action: string): void {
    if (isExportAction(action)) {
      withExportFormat(formatOfAction(action), () => exportTable(`compliance-${kpi.key}.csv`, ['KPI', 'Value', 'Change vs previous period', 'Period', 'Location'], [[kpi.label, kpi.value, kpi.delta || '—', this.periodLabel, this.locationLabel]]));
      return;
    }
    const v = this.view;
    let fields: DetailField[];
    switch (kpi.key) {
      case 'score':
        fields = [
          { label: 'Target', value: `${SCORE_TARGET}%` },
          { label: 'Assets compliant', value: `${v.status.compliant.toLocaleString('en-US')} of ${this.statusTotal}` }
        ];
        break;
      case 'findings':
        fields = LEVELS.map((l) => ({ label: l, value: String(v.findings.filter((f) => f.severity === l).length) }));
        break;
      case 'expiring':
        fields = EXPIRY_TYPES.map((t) => ({ label: t, value: String(v.expiringSoon.filter((e) => e.type === t).length) }));
        break;
      case 'capa':
        fields = [
          { label: 'Open CAPA', value: String(v.capaOpen.length) },
          { label: 'Closed CAPA', value: String(v.capaClosed) },
          { label: 'Closure rate', value: this.capaDisplay }
        ];
        break;
      default:
        fields = LEVELS.map((l) => ({ label: l, value: String(v.risks.filter((r) => r.level === l).length) }));
    }
    fields.push({ label: 'Change vs previous period', value: kpi.delta || '—' }, { label: 'Period', value: this.periodLabel }, { label: 'Location', value: this.locationLabel });
    this.detail = { title: kpi.label, subtitle: kpi.value, fields, finding: null };
  }

  // ===== Widget exports =====

  private monthRows(labels: string[], ...cols: number[][]): (string | number)[][] {
    return labels.map((l, i) => [l.replace('\n', ' '), ...cols.map((c) => (Number.isNaN(c[i]) ? '—' : c[i]))]);
  }

  exportScore(): void {
    const s = this.view.scoreSeries;
    exportTable('compliance-score-trend.csv', ['Month', 'Overall %', 'Regulatory %', 'Safety %', 'Environmental %', LIVE ? 'Overall a year earlier %' : 'Overall 2025 %'],
      this.monthRows(this.view.labels, s.overall, s.regulatory, s.safety, s.environmental, s.previous));
  }

  exportSeverity(): void {
    const r = this.view.raised;
    exportTable('audit-findings-by-severity.csv', ['Month', ...LEVELS], this.monthRows(this.view.labels, r.Critical, r.High, r.Medium, r.Low));
  }

  exportStatus(): void {
    exportTable('compliance-status.csv', ['Status', 'Assets'], this.statusSlices.map((s) => [s.name, s.value]));
  }

  exportAreas(): void {
    exportTable('findings-by-compliance-area.csv', ['Area', 'Open findings'], COMPLIANCE_AREAS.map((a, i) => [a, this.areaSeries[0].values[i]]));
  }

  exportCapa(): void {
    exportTable('capa-closure-rate.csv', ['Month', 'Closure rate %', 'Target %'], this.monthRows(this.view.labels, this.view.capaSeries, this.view.capaSeries.map(() => CAPA_TARGET)));
  }

  exportExpiry(): void {
    exportTable('permit-certification-expiry.csv', EXPIRY_HEADER, this.expiryRows(this.view.expiring));
  }

  exportFindings(): void {
    exportTable('open-compliance-findings.csv', FINDING_HEADER, this.findingRows(this.view.findings));
  }

  exportLocations(): void {
    exportTable('regulatory-compliance-by-location.csv', ['Location', 'Score %', 'Open Findings', 'Expiring Items (90 days)', 'Risk', 'Status'],
      this.view.locations.map((r) => [r.site, orDash(r.score), r.openFindings, r.expiring, r.risk, r.status]));
  }

  // ===== Tables =====

  openFinding(row: ComplianceFinding): void {
    const capa = this.view.capaOpen.find((c) => c.finding?.id === row.id);
    this.detail = {
      title: row.id,
      subtitle: `${row.requirement} · ${row.site}`,
      finding: row,
      fields: [
        { label: 'Regulation / standard', value: row.regulation },
        { label: 'Compliance area', value: row.area },
        { label: 'Asset', value: `${row.asset} (${row.assetId})` },
        { label: 'Location', value: row.site },
        { label: 'Severity', value: row.severity },
        { label: 'Status', value: row.status },
        { label: 'Due date', value: row.dueInDays < 0 ? `${row.due} (overdue)` : row.due },
        { label: 'Owner', value: row.owner },
        { label: 'Corrective action', value: capa ? `${capa.id} · due ${capa.due}` : 'Not raised yet' }
      ]
    };
  }

  viewAllFindings(): void {
    this.showFindings('Open compliance findings', this.view.findings);
  }

  openLocation(row: LocationRow): void {
    const env = this.view.environmental.find((e) => e.site === row.site);
    this.detail = {
      title: row.site,
      subtitle: 'Regulatory compliance',
      finding: null,
      fields: [
        { label: 'Compliance score', value: orDash(row.score, (x) => `${x}%`) },
        { label: 'Environmental score', value: env ? `${env.score}%` : '—' },
        { label: 'Open findings', value: String(row.openFindings) },
        { label: 'Critical findings', value: String(row.critical) },
        { label: 'Items expiring within 90 days', value: String(row.expiring) },
        { label: 'Active risks', value: String(this.view.risks.filter((r) => r.site === row.site).length) },
        { label: 'Risk', value: row.risk },
        { label: 'Status', value: row.status }
      ]
    };
  }

  detailAction(): void {
    const f = this.detail?.finding;
    if (!f) return;
    this.detail = null;
    this.plan = { context: `${f.id} · ${f.severity} finding: ${f.requirement} (${f.regulation}, ${f.site}).`, title: `Corrective action for ${f.id}`, owner: f.owner === '—' ? '' : f.owner };
  }

  // ===== Insights =====

  insightAction(insight: Insight, action: InsightAction): void {
    const v = this.view;
    switch (action) {
      case 'capa':
        this.list = {
          title: 'Overdue CAPA actions',
          subtitle: `${v.capaOverdue.length} overdue · ${this.locationLabel}`,
          header: CAPA_HEADER,
          rows: this.capaRows(v.capaOverdue),
          fileName: 'overdue-capa-actions.csv'
        };
        break;
      case 'register':
        this.list = {
          title: 'Permits & certifications expiring within 90 days',
          subtitle: `${v.expiringSoon.length} items · ${this.locationLabel}`,
          header: EXPIRY_HEADER,
          rows: this.expiryRows(v.expiringSoon),
          fileName: 'expiring-certifications.csv'
        };
        break;
      case 'critical':
        this.showFindings('Critical findings for management review', v.findings.filter((f) => f.severity === 'Critical'));
        break;
      case 'environmental':
        this.list = {
          title: 'Environmental compliance by location',
          subtitle: `Target ${SCORE_TARGET}%`,
          header: ['Location', 'Environmental score %', 'Status'],
          rows: v.environmental.map((e) => [e.site, e.score, e.score < SCORE_TARGET ? 'Below target' : 'On target']),
          fileName: 'environmental-compliance-by-location.csv'
        };
        break;
      case 'plan':
        this.plan = { context: insight.title + '.', title: insight.title, owner: '' };
        break;
    }
  }

  private showFindings(title: string, rows: ComplianceFinding[]): void {
    this.list = {
      title,
      subtitle: `${rows.length} finding${rows.length === 1 ? '' : 's'} · ${this.locationLabel} · ${this.periodLabel}`,
      header: FINDING_HEADER,
      rows: this.findingRows(rows),
      fileName: title.toLowerCase().replace(/[^a-z0-9]+/g, '-') + '.csv'
    };
  }

  private findingRows(rows: ComplianceFinding[]): (string | number)[][] {
    return rows.map((r) => [r.id, r.requirement, r.regulation, r.area, r.assetId, r.asset, r.site, r.severity, r.due, r.owner, r.status]);
  }

  private capaRows(rows: CapaAction[]): (string | number)[][] {
    return rows.map((c) => [c.id, c.title, orDash(c.finding?.id), orDash(c.finding?.site), c.owner, c.due, Math.max(0, -c.dueInDays)]);
  }

  private expiryRows(rows: ExpiringItem[]): (string | number)[][] {
    return rows.map((e) => [e.id, e.name, e.type, e.regulation, e.site, e.expires, e.daysLeft]);
  }

  planSaved(plan: ActionPlan): void {
    if (this.live) {
      this.live.savePlan({ ...plan, context: this.plan?.context }, () => (this.plan = null));
      return;
    }
    this.plan = null;
    this.notify(`DEMO MODE: action plan “${plan.title}” created for ${plan.owner}, due ${plan.due}.`);
  }
}
