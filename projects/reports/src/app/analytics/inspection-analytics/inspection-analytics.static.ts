import type { AnalyticsQuery, CountBreakdownDto, InsightAssetDto, SeriesDto } from '../shared/analytics-api.service';
import type { AnalyticsStaticSource } from '../shared/analytics-static';
import type { DemoAsset, DemoMonth } from '../shared/analytics-demo';
import type { IaFiltersDto, IaFindingDto, IaInsightDto, IaOverviewDto } from './inspection-analytics.data';
import {
  DEMO_ASSETS, DEMO_ASSET_TYPES, DEMO_CATEGORIES, DEMO_INSPECTORS, DEMO_ORGANIZATIONS, DEMO_SITES, DEMO_TECHNICIANS, clamp, dayFromToday, kpi,
  mean, monthlySeries, options, pickOf, queryText, resolvePeriod, rnd, rndInt, round1, scopeAssets
} from '../shared/analytics-demo';

// STATIC DEMO: GET api/inspection-analytics/{filters, overview}, built from a deterministic inspection history of the
// demo asset register (DEMO_ASSETS): each asset is inspected 0-3 times a month, completed inspections raise findings,
// and findings are closed some days after they were raised. Every figure is derived from that one history, so the
// KPIs, charts, tables and insights agree with each other and with the previous period.

const DAY = 86_400_000;
const HISTORY_MONTHS = 48;
const COMPLIANCE_TARGET = 90;
const DUE_WITHIN_DAYS = 7;
const REPEAT_WINDOW_DAYS = 90;

export const INSPECTION_TYPES = ['Routine Inspection', 'Preventive Inspection', 'Safety Inspection', 'Statutory Compliance', 'Condition Assessment'];
const SAFETY_TYPE = 'Safety Inspection';

const FINDING_CATEGORIES = ['Mechanical', 'Electrical', 'Safety', 'Structural', 'Leaks & Corrosion', 'Housekeeping', 'Documentation'];
const SEVERITIES = ['Critical', 'High', 'Medium', 'Low'] as const;
type Sev = (typeof SEVERITIES)[number];
const SEVERITY_RANK: Record<Sev, number> = { Critical: 4, High: 3, Medium: 2, Low: 1 };
const DUE_DAYS: Record<Sev, number> = { Critical: 3, High: 7, Medium: 14, Low: 30 };

/** Finding category most likely for each asset category. */
const AFFINITY: Record<string, string> = {
  'HVAC': 'Leaks & Corrosion',
  'Electrical': 'Electrical',
  'Power Generation': 'Mechanical',
  'Renewable Energy': 'Electrical',
  'Material Handling': 'Mechanical',
  'IT Equipment': 'Electrical',
  'Security': 'Documentation',
  'Safety & Security': 'Safety'
};

const DESCRIPTIONS: Record<string, string[]> = {
  'Mechanical': ['Abnormal vibration on drive bearing', 'Belt wear beyond tolerance', 'Coupling misalignment detected', 'Excessive noise from gearbox'],
  'Electrical': ['Loose terminal connection in panel', 'Hot spot found on thermal scan', 'Earth continuity below limit', 'Damaged cable insulation'],
  'Safety': ['Guard missing on rotating part', 'Emergency stop not functional', 'Expired safety certification tag', 'Fire extinguisher overdue for service'],
  'Structural': ['Corrosion on support frame', 'Cracked mounting base', 'Loose anchor bolts', 'Damaged access ladder rung'],
  'Leaks & Corrosion': ['Refrigerant leak at service valve', 'Oil seepage at gasket', 'Condensate drain blocked', 'Pitting corrosion on pipework'],
  'Housekeeping': ['Debris accumulation around unit', 'Obstructed access route', 'Improper storage of consumables', 'Labels faded or missing'],
  'Documentation': ['Maintenance log not updated', 'Missing calibration certificate', 'Operating manual not on site', 'Permit records incomplete']
};

/** Extra share of missed / late inspections per site (some locations struggle more). */
const SITE_PENALTY: Record<string, number> = {
  'Riverside Plant': 0.01, 'Central Warehouse': 0.03, 'Tech Park Office': 0
};

type InspStatus = 'Completed' | 'In Progress' | 'Scheduled' | 'Overdue';

interface Inspection {
  id: string;
  asset: DemoAsset;
  type: string;
  inspector: string;
  /** Planned date (UTC midnight, ms) */
  date: number;
  status: InspStatus;
  /** Completed within its window */
  onTime: boolean;
  hours: number;
  findings: Finding[];
}

interface Finding {
  id: string;
  findingId: string;
  asset: DemoAsset;
  inspection: Inspection;
  category: string;
  severity: Sev;
  description: string;
  raised: number;
  due: number;
  /** Day the finding was closed (may be in the future = still open today) */
  closed: number;
  owner: string;
  /** Same asset had a finding of the same category within the repeat window */
  repeat: boolean;
}

interface History {
  key: string;
  today: number;
  inspections: Inspection[];
  findings: Finding[];
}

let cache: History | null = null;

function todayMs(): number {
  return Date.parse(dayFromToday(0));
}

function pickSeverity(k: number, health: number): Sev {
  const r = rnd(k, 31);
  const crit = 0.06 + (health < 40 ? 0.06 : 0);
  return r < crit ? 'Critical' : r < crit + 0.2 ? 'High' : r < crit + 0.55 ? 'Medium' : 'Low';
}

/** The deterministic inspection / finding history up to today (rebuilt when the day changes). */
function history(): History {
  const today = todayMs();
  const key = String(today);
  if (cache && cache.key === key) return cache;
  const t = new Date(today);
  const inspections: Inspection[] = [];
  DEMO_ASSETS.forEach((asset, ai) => {
    const penalty = SITE_PENALTY[asset.site.name] ?? 0.02;
    for (let back = HISTORY_MONTHS; back >= 0; back--) {
      const y = t.getUTCFullYear();
      const mIdx = t.getUTCMonth() - back;
      const monthStart = Date.UTC(y, mIdx, 1);
      const monthDays = Math.round((Date.UTC(y, mIdx + 1, 1) - monthStart) / DAY);
      const seed = ai * 1000 + back;
      const planned = rndInt(seed, 11, 0, 3);
      for (let j = 0; j < planned; j++) {
        const k = seed * 4 + j;
        const date = monthStart + rndInt(k, 12, 0, monthDays - 1) * DAY;
        if (date > today) continue;
        const age = Math.round((today - date) / DAY);
        const pOverdue = clamp(0.03 + penalty * 0.6 + back * 0.002 + (asset.health < 40 ? 0.02 : 0), 0, 0.2);
        const r = rnd(k, 13);
        let status: InspStatus;
        if (age <= 2) status = r < 0.45 ? 'Scheduled' : r < 0.75 ? 'In Progress' : 'Completed';
        else if (age <= 10) status = r < 0.12 ? 'In Progress' : r < 0.12 + pOverdue * 1.5 ? 'Overdue' : 'Completed';
        else status = r < pOverdue ? 'Overdue' : 'Completed';
        const pLate = clamp(0.03 + penalty * 0.5 + back * 0.002, 0, 0.2);
        const type = asset.category === 'Safety & Security' && rnd(k, 14) < 0.5 ? SAFETY_TYPE : pickOf(INSPECTION_TYPES, k, 15);
        inspections.push({
          id: '',
          asset,
          type,
          inspector: pickOf(DEMO_INSPECTORS, k, 16),
          date,
          status,
          onTime: status === 'Completed' && rnd(k, 17) >= pLate,
          hours: round1(1.2 + rnd(k, 18) * 3.2 + (type === 'Statutory Compliance' ? 1.5 : 0) + (type === 'Condition Assessment' ? 0.8 : 0)),
          findings: []
        });
      }
    }
  });
  inspections.sort((a, b) => a.date - b.date || a.asset.id.localeCompare(b.asset.id));

  const findings: Finding[] = [];
  const perYear = new Map<number, number>();
  const lastByAssetCategory = new Map<string, number>();
  inspections.forEach((ins, i) => {
    const year = new Date(ins.date).getUTCFullYear();
    ins.id = `INS-${year}-${String(i + 1).padStart(5, '0')}`;
    if (ins.status !== 'Completed' && ins.status !== 'In Progress') return;
    const pFinding = 0.22 + (100 - ins.asset.health) / 220;
    const n = rnd(i, 21) < pFinding ? (rnd(i, 22) < 0.3 ? 2 : 1) : 0;
    for (let j = 0; j < n; j++) {
      const k = i * 3 + j;
      const category = rnd(k, 23) < 0.45 ? AFFINITY[ins.asset.category] ?? 'Mechanical' : pickOf(FINDING_CATEGORIES, k, 24);
      const severity = pickSeverity(k, ins.asset.health);
      const raised = ins.date;
      const due = raised + DUE_DAYS[severity] * DAY;
      const resolveDays = Math.max(1, Math.round(DUE_DAYS[severity] * (0.3 + rnd(k, 25) * 1.3) + (rnd(k, 26) < 0.12 ? rndInt(k, 27, 10, 45) : 0)));
      const seq = (perYear.get(year) ?? 0) + 1;
      perYear.set(year, seq);
      const ac = `${ins.asset.id}|${category}`;
      const last = lastByAssetCategory.get(ac);
      lastByAssetCategory.set(ac, raised);
      const f: Finding = {
        id: `f-${year}-${seq}`,
        findingId: `FND-${year}-${String(seq).padStart(4, '0')}`,
        asset: ins.asset,
        inspection: ins,
        category,
        severity,
        description: pickOf(DESCRIPTIONS[category] ?? DESCRIPTIONS['Mechanical'], k, 28),
        raised,
        due,
        closed: raised + resolveDays * DAY,
        owner: pickOf(DEMO_TECHNICIANS, k, 29),
        repeat: last !== undefined && raised - last <= REPEAT_WINDOW_DAYS * DAY
      };
      ins.findings.push(f);
      findings.push(f);
    }
  });
  cache = { key, today, inspections, findings };
  return cache;
}

// ----- Scope -----

interface Scope {
  inspections: Inspection[];
  findings: Finding[];
}

function scopeOf(query: AnalyticsQuery): Scope {
  const assets = new Set(scopeAssets(query).map((a) => a.id));
  const type = queryText(query, 'inspectionType');
  const inspector = queryText(query, 'inspector');
  const inspections = history().inspections.filter(
    (i) => assets.has(i.asset.id) && (!type || i.type === type) && (!inspector || i.inspector === inspector)
  );
  return { inspections, findings: inspections.flatMap((i) => i.findings) };
}

const inRange = (ms: number, from: number, end: number) => ms >= from && ms < end;
const isOpenAt = (f: Finding, t: number) => f.raised < t && f.closed >= t;

interface Stats {
  total: number;
  completed: number;
  inProgress: number;
  scheduled: number;
  overdue: number;
  completionRate: number | null;
  compliance: number | null;
  open: Finding[];
  critical: number;
  actionsDue: Finding[];
}

function count(list: Inspection[], status: InspStatus): number {
  return list.reduce((n, i) => n + (i.status === status ? 1 : 0), 0);
}

function rate(part: number, whole: number): number | null {
  return whole > 0 ? round1((part / whole) * 100) : null;
}

function complianceOf(list: Inspection[]): number | null {
  const due = list.filter((i) => i.status === 'Completed' || i.status === 'Overdue').length;
  return rate(list.filter((i) => i.onTime).length, due);
}

/** Figures of a period [from, end) with open findings as of `at` (the end of the period, at most the end of today). */
function stats(s: Scope, from: number, end: number, at: number): Stats {
  const list = s.inspections.filter((i) => inRange(i.date, from, end));
  const completed = count(list, 'Completed');
  const inProgress = count(list, 'In Progress');
  const overdue = count(list, 'Overdue');
  const open = s.findings.filter((f) => isOpenAt(f, at));
  const lastDay = at - DAY;
  return {
    total: list.length,
    completed,
    inProgress,
    scheduled: count(list, 'Scheduled'),
    overdue,
    completionRate: rate(completed, completed + overdue + inProgress),
    compliance: complianceOf(list),
    open,
    critical: open.filter((f) => f.severity === 'Critical').length,
    actionsDue: open.filter((f) => f.due >= lastDay && f.due <= lastDay + DUE_WITHIN_DAYS * DAY)
  };
}

function monthRange(m: DemoMonth, from: number, end: number): [number, number] {
  return [Math.max(from, Date.UTC(m.year, m.month, 1)), Math.min(end, Date.UTC(m.year, m.month + 1, 1))];
}

function breakdown(entries: [string, number][]): CountBreakdownDto {
  const total = entries.reduce((n, [, c]) => n + c, 0);
  return { total, items: entries.map(([label, c]) => ({ label, count: c, percentage: total ? round1((c / total) * 100) : 0 })) };
}

const iso = (ms: number) => new Date(ms).toISOString();

function findingDto(f: Finding, at: number): IaFindingDto {
  const lastDay = at - DAY;
  const span = Math.max(DAY, f.closed - f.raised);
  return {
    id: f.id,
    findingId: f.findingId,
    assetRecordId: f.asset.id,
    assetId: f.asset.assetId,
    assetName: f.asset.assetName,
    location: f.asset.site.name,
    category: f.category,
    severity: f.severity,
    description: f.description,
    raisedAt: iso(f.raised),
    dueDate: iso(f.due),
    owner: f.owner,
    status: lastDay - f.raised > span * 0.4 ? 'In Progress' : 'Open',
    isOverdue: f.due < lastDay,
    ageDays: Math.max(0, Math.floor((lastDay - f.raised) / DAY)),
    inspectionId: f.inspection.id
  };
}

function assetDto(a: DemoAsset, reasons: string[]): InsightAssetDto {
  return { id: a.id, assetId: a.assetId, assetName: a.assetName, location: a.site.name, healthScore: a.health, reasons };
}

function dueReason(f: Finding, lastDay: number): string {
  const d = Math.round((f.due - lastDay) / DAY);
  return d < 0 ? `Overdue by ${-d} day${d === -1 ? '' : 's'}` : d === 0 ? 'Due today' : `Due in ${d} day${d === 1 ? '' : 's'}`;
}

function insightFindings(list: Finding[], lastDay: number): IaInsightDto['findings'] {
  return list.slice(0, 20).map((f) => ({
    id: f.id,
    findingId: f.findingId,
    assetId: f.asset.assetId,
    assetName: f.asset.assetName,
    severity: f.severity,
    category: f.category,
    dueDate: iso(f.due),
    reasons: [`${f.severity} ${f.category.toLowerCase()} finding`, dueReason(f, lastDay)]
  }));
}

function uniqueAssets(list: Finding[]): DemoAsset[] {
  return [...new Map(list.map((f) => [f.asset.id, f.asset])).values()];
}

const plural = (n: number, word: string) => `${n} ${word}${n === 1 ? '' : 's'}`;

function insights(s: Scope, cur: Stats, from: number, end: number, at: number, target: number): IaInsightDto[] {
  const out: IaInsightDto[] = [];
  const lastDay = at - DAY;
  const bySeverity = (a: Finding, b: Finding) => SEVERITY_RANK[b.severity] - SEVERITY_RANK[a.severity] || a.due - b.due;

  const critical = cur.open.filter((f) => f.severity === 'Critical').sort((a, b) => a.due - b.due);
  if (critical.length) {
    const late = critical.filter((f) => f.due < lastDay).length;
    const assets = uniqueAssets(critical);
    out.push({
      key: 'critical_findings',
      severity: 'critical',
      title: `${plural(critical.length, 'critical finding')} open`,
      message: `${plural(critical.length, 'critical finding')} across ${plural(assets.length, 'asset')} still need corrective action` +
        (late ? `; ${late} ${late === 1 ? 'is' : 'are'} past the due date.` : '.'),
      count: critical.length,
      findings: insightFindings(critical, lastDay),
      assets: assets.map((a) => assetDto(a, critical.filter((f) => f.asset === a).map((f) => `${f.findingId}: ${f.description}`))),
      locations: [...new Set(critical.map((f) => f.asset.site.name))],
      actions: ['view_findings', 'create_action_plan'],
      query: 'severity=Critical&status=Open'
    });
  }

  const due = cur.actionsDue.slice().sort(bySeverity);
  if (due.length) {
    const highPlus = due.filter((f) => SEVERITY_RANK[f.severity] >= 3).length;
    out.push({
      key: 'corrective_actions_due',
      severity: 'warning',
      title: `${plural(due.length, 'corrective action')} due within ${DUE_WITHIN_DAYS} days`,
      message: `${plural(due.length, 'corrective action')} fall due in the next ${DUE_WITHIN_DAYS} days` +
        (highPlus ? `, including ${highPlus} high or critical.` : '.'),
      count: due.length,
      findings: insightFindings(due, lastDay),
      assets: uniqueAssets(due).map((a) => assetDto(a, due.filter((f) => f.asset === a).map((f) => `${f.findingId} ${dueReason(f, lastDay).toLowerCase()}`))),
      locations: [...new Set(due.map((f) => f.asset.site.name))],
      actions: ['view_findings', 'create_action_plan'],
      query: `dueWithinDays=${DUE_WITHIN_DAYS}&status=Open`
    });
  }

  const repeats = s.findings.filter((f) => f.repeat && inRange(f.raised, from, end));
  if (repeats.length) {
    const byAsset = new Map<string, Finding[]>();
    for (const f of repeats) byAsset.set(f.asset.id, [...(byAsset.get(f.asset.id) ?? []), f]);
    let groups = [...byAsset.values()].sort((a, b) => b.length - a.length || a[0].asset.assetId.localeCompare(b[0].asset.assetId));
    if (groups.some((g) => g.length >= 2)) groups = groups.filter((g) => g.length >= 2);
    const reasons = (g: Finding[]) => {
      const byCat = new Map<string, number>();
      for (const f of g) byCat.set(f.category, (byCat.get(f.category) ?? 0) + 1);
      return [...byCat.entries()].sort((a, b) => b[1] - a[1]).map(([c, n]) => `${plural(n, `repeat ${c.toLowerCase()} finding`)}`);
    };
    const top = groups[0];
    out.push({
      key: 'recurring_findings',
      severity: groups.length >= 5 ? 'warning' : 'info',
      title: `${plural(groups.length, 'asset')} with recurring findings`,
      message: `${plural(groups.length, 'asset')} had the same defect found again within ${REPEAT_WINDOW_DAYS} days; ` +
        `${top[0].asset.assetName} (${top[0].asset.site.name}) has ${plural(top.length, 'repeat finding')}.`,
      count: groups.length,
      findings: [],
      assets: groups.slice(0, 25).map((g) => assetDto(g[0].asset, reasons(g))),
      locations: [...new Set(groups.map((g) => g[0].asset.site.name))],
      actions: ['view_assets', 'open_asset'],
      query: `repeatWindowDays=${REPEAT_WINDOW_DAYS}`
    });
  }

  const safety = s.inspections.filter((i) => i.type === SAFETY_TYPE && inRange(i.date, from, end));
  if (safety.length) {
    const bySite = new Map<string, Inspection[]>();
    for (const i of safety) bySite.set(i.asset.site.name, [...(bySite.get(i.asset.site.name) ?? []), i]);
    const below = [...bySite.entries()]
      .map(([site, list]) => ({ site, value: complianceOf(list) }))
      .filter((x): x is { site: string; value: number } => x.value !== null && x.value < target)
      .sort((a, b) => a.value - b.value);
    const overall = complianceOf(safety);
    out.push({
      key: 'safety_compliance',
      severity: below.length ? (below[0].value < target - 15 ? 'critical' : 'warning') : 'success',
      title: below.length ? 'Safety inspection compliance below target' : 'Safety inspections on target',
      message: below.length
        ? `Safety inspection compliance is below the ${target}% target at ${below.slice(0, 3).map((b) => `${b.site} (${Math.round(b.value)}%)`).join(', ')}` +
          (below.length > 3 ? ` and ${below.length - 3} more.` : '.')
        : `Safety inspection compliance is ${overall === null ? '—' : `${Math.round(overall)}%`} and every location meets the ${target}% target.`,
      count: below.length,
      findings: [],
      assets: [],
      locations: below.map((b) => b.site),
      actions: below.length ? ['view_details', 'create_action_plan'] : ['view_details'],
      query: `inspectionType=${encodeURIComponent(SAFETY_TYPE)}`
    });
  }
  return out;
}

function positiveInt(v: unknown, fallback: number): number {
  const n = Number(v);
  return Number.isFinite(n) && n > 0 ? Math.floor(n) : fallback;
}

function overview(query: AnalyticsQuery): IaOverviewDto {
  const h = history();
  const p = resolvePeriod(query);
  const target = positiveInt(query['complianceTarget'], COMPLIANCE_TARGET);
  const s = scopeOf(query);
  const now = h.today + DAY;
  const from = p.from.getTime();
  const end = p.to.getTime() + DAY;
  const at = Math.min(end, now);
  const prevFrom = p.previous.from.getTime();
  const prevEnd = from;
  const cur = stats(s, from, end, at);
  const prev = stats(s, prevFrom, prevEnd, Math.min(prevEnd, now));

  const inPeriod = s.inspections.filter((i) => inRange(i.date, from, end));
  const findingsInPeriod = s.findings.filter((f) => inRange(f.raised, from, end));
  const months = p.months;
  const perMonth = months.map((m) => {
    const [a, b] = monthRange(m, from, end);
    return {
      inspections: inPeriod.filter((i) => inRange(i.date, a, b)),
      findings: findingsInPeriod.filter((f) => inRange(f.raised, a, b)),
      resolved: s.findings.filter((f) => inRange(f.closed, a, Math.min(b, now))).length
    };
  });

  const completionTrend: SeriesDto = monthlySeries(months, [
    { name: 'Planned', value: (_m, i) => perMonth[i].inspections.length },
    { name: 'Completed', value: (_m, i) => count(perMonth[i].inspections, 'Completed') },
    { name: 'Overdue', value: (_m, i) => count(perMonth[i].inspections, 'Overdue') }
  ]);
  const findingsBySeverity: SeriesDto = monthlySeries(
    months,
    SEVERITIES.map((sev) => ({ name: sev, value: (_m: DemoMonth, i: number) => perMonth[i].findings.filter((f) => f.severity === sev).length }))
  );
  const complianceTrend: SeriesDto = monthlySeries(months, [
    { name: 'Compliance (%)', value: (_m, i) => complianceOf(perMonth[i].inspections) },
    { name: 'Target', value: () => target }
  ]);
  const repeatFindingsTrend: SeriesDto = monthlySeries(months, [
    { name: 'Repeated Defects', value: (_m, i) => perMonth[i].findings.filter((f) => f.repeat).length },
    { name: 'Resolved Defects', value: (_m, i) => perMonth[i].resolved }
  ]);

  const catCounts = FINDING_CATEGORIES.map((c): [string, number] => [c, findingsInPeriod.filter((f) => f.category === c).length])
    .filter(([, n]) => n > 0)
    .sort((a, b) => b[1] - a[1]);

  // Compliance by asset: an asset complies when its on-time share of due inspections meets the target
  const byAsset = new Map<string, Inspection[]>();
  for (const i of inPeriod) if (i.status === 'Completed' || i.status === 'Overdue') byAsset.set(i.asset.id, [...(byAsset.get(i.asset.id) ?? []), i]);
  let compliantAssets = 0;
  for (const list of byAsset.values()) if ((complianceOf(list) ?? 0) >= target) compliantAssets++;

  const openSorted = cur.open.slice().sort((a, b) => SEVERITY_RANK[b.severity] - SEVERITY_RANK[a.severity] || a.due - b.due || a.findingId.localeCompare(b.findingId));
  const findingsSize = positiveInt(query['findingsSize'], 50);
  const findingsPage = positiveInt(query['findingsPage'], 1);

  const byInspector = new Map<string, Inspection[]>();
  for (const i of inPeriod) byInspector.set(i.inspector, [...(byInspector.get(i.inspector) ?? []), i]);
  const inspectors = [...byInspector.entries()]
    .map(([inspector, list]) => {
      const done = list.filter((i) => i.status === 'Completed');
      const raised = list.flatMap((i) => i.findings);
      return {
        inspector,
        inspections: list.length,
        completed: done.length,
        avgDurationHours: done.length ? round1(mean(done.map((i) => i.hours))) : null,
        findingRate: rate(done.filter((i) => i.findings.length > 0).length, done.length),
        closureRate: rate(raised.filter((f) => f.closed < at).length, raised.length)
      };
    })
    .sort((a, b) => b.completed - a.completed || a.inspector.localeCompare(b.inspector))
    .slice(0, positiveInt(query['inspectorLimit'], 10));

  const compliance = cur.compliance;
  const prevCompliance = prev.compliance;
  return {
    generatedAt: new Date().toISOString(),
    filters: { complianceTarget: target, dueWithinDays: DUE_WITHIN_DAYS, repeatWindowDays: REPEAT_WINDOW_DAYS },
    period: p.period,
    summary: {
      totalInspections: kpi(cur.total, prev.total),
      completionRate: kpi(cur.completionRate, prev.completionRate, 'percent', 'points'),
      openFindings: kpi(cur.open.length, prev.open.length),
      criticalFindings: kpi(cur.critical, prev.critical),
      correctiveActionsDue: kpi(cur.actionsDue.length, prev.actionsDue.length)
    },
    completionTrend,
    findingsBySeverity,
    inspectionStatus: breakdown([
      ['Completed', cur.completed],
      ['In Progress', cur.inProgress],
      ['Scheduled', cur.scheduled],
      ['Overdue', cur.overdue]
    ]),
    findingsByCategory: breakdown(catCounts),
    insights: insights(s, cur, from, end, at, target),
    compliance: {
      value: compliance,
      target,
      meetsTarget: compliance === null ? null : compliance >= target,
      previousValue: prevCompliance,
      change: compliance === null || prevCompliance === null ? null : round1(compliance - prevCompliance),
      compliantAssets,
      scheduledAssets: byAsset.size,
      trend: complianceTrend
    },
    repeatFindingsTrend,
    openFindings: openSorted.slice((findingsPage - 1) * findingsSize, findingsPage * findingsSize).map((f) => findingDto(f, at)),
    openFindingsTotal: openSorted.length,
    inspectors
  };
}

function filters(): IaFiltersDto {
  return {
    organizations: options(DEMO_ORGANIZATIONS),
    locations: options(DEMO_SITES.map((s) => s.name)),
    assetCategories: options(DEMO_CATEGORIES),
    assetTypes: options(DEMO_ASSET_TYPES),
    inspectionTypes: options(INSPECTION_TYPES),
    inspectors: options(DEMO_INSPECTORS)
  };
}

export const INSPECTION_ANALYTICS_STATIC: AnalyticsStaticSource = {
  filters,
  overview,
  get: (path: string, query: AnalyticsQuery): unknown => {
    switch (path) {
      case 'filters':
        return filters();
      case 'overview':
        return overview(query);
      case 'findings': {
        const o = overview({ ...query, findingsSize: positiveInt(query['pageSize'], 50), findingsPage: positiveInt(query['page'], 1) });
        return { items: o.openFindings, totalCount: o.openFindingsTotal, page: positiveInt(query['page'], 1), pageSize: positiveInt(query['pageSize'], 50) };
      }
      default:
        return undefined;
    }
  }
};
