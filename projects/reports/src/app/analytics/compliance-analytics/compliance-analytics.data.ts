import { PageData, axisLabels, chartValues, orDash } from '../shared/analytics-api.service';

// Compliance figures: api/compliance-analytics in api mode (mapCompliance); in demo mode every widget renders empty.
// null means nothing is recorded, shown as "—".

export const COMPLIANCE_AREAS = ['Safety', 'Environmental', 'Quality', 'Maintenance', 'Operations'];
export const SCORE_TARGET = 90;
export const CAPA_TARGET = 90;

export interface Regulation {
  name: string;
  area: string;
  weight: number;
  requirements: string[];
}

/** Regulations / standards (to be loaded from Master Data Management > Compliance) */
export const REGULATIONS: Regulation[] = [];
export const REGULATION_OPTIONS = ['All regulations', ...REGULATIONS.map((r) => r.name)];
export const AREA_OPTIONS = ['All areas', ...COMPLIANCE_AREAS];
export const RISK_LEVELS = ['All risk levels', 'Critical', 'High', 'Medium', 'Low'];

export type RiskLevel = 'Critical' | 'High' | 'Medium' | 'Low';
export const LEVEL_RANK: Record<RiskLevel, number> = { Critical: 4, High: 3, Medium: 2, Low: 1 };
export const LEVEL_TONE: Record<RiskLevel, string> = { Critical: 'red', High: 'pink', Medium: 'orange', Low: 'blue' };

export const EXPIRY_TYPES = ['Permits', 'Certifications', 'Licenses', 'Other'];
/** Upcoming expiry months (next 10 months from today); '\n' splits the axis label onto two lines. */
export const EXPIRY_LABELS: string[] = Array.from({ length: 10 }, (_, i) => {
  const now = new Date();
  const d = new Date(now.getFullYear(), now.getMonth() + 1 + i, 1);
  return `${d.toLocaleDateString('en-GB', { month: 'short' })}\n${d.getFullYear()}`;
});

export interface ComplianceFinding {
  id: string;
  requirement: string;
  regulation: string;
  area: string;
  assetId: string;
  asset: string;
  site: string;
  severity: RiskLevel;
  month: number;
  dueInDays: number;
  due: string;
  owner: string;
  status: 'Open' | 'In Progress';
}

export interface CapaAction {
  id: string;
  /** null when the action was raised without a finding */
  finding: ComplianceFinding | null;
  title: string;
  owner: string;
  dueInDays: number;
  due: string;
}

export interface ExpiringItem {
  id: string;
  name: string;
  type: string;
  regulation: string;
  area: string;
  site: string;
  monthIndex: number;
  daysLeft: number;
  expires: string;
}

export interface ComplianceRisk {
  id: string;
  title: string;
  regulation: string;
  area: string;
  site: string;
  level: RiskLevel;
  owner: string;
}

export interface ComplianceFilters {
  period: string;
  organization: string;
  location: string;
  area: string;
  regulation: string;
  risk: string;
}

export interface LocationRow {
  site: string;
  /** null when no inspection was completed at the site */
  score: number | null;
  openFindings: number;
  critical: number;
  expiring: number;
  risk: 'Low' | 'Medium' | 'High';
  status: 'Compliant' | 'At Risk';
}

export interface ComplianceView {
  labels: string[];
  score: number | null;
  scoreSeries: { overall: number[]; regulatory: number[]; safety: number[]; environmental: number[]; previous: number[] };
  raised: Record<RiskLevel, number[]>;
  status: { compliant: number; partial: number; nonCompliant: number; notAssessed: number };
  findings: ComplianceFinding[];
  capaOpen: CapaAction[];
  capaOverdue: CapaAction[];
  capaClosed: number;
  capaRate: number | null;
  capaSeries: number[];
  expiring: ExpiringItem[];
  expiringSoon: ExpiringItem[];
  risks: ComplianceRisk[];
  locations: LocationRow[];
  environmental: { site: string; score: number }[];
}

/** Empty view until the compliance reporting API is available. */
export function buildComplianceView(_f: ComplianceFilters): ComplianceView {
  return {
    labels: [],
    score: 0,
    scoreSeries: { overall: [], regulatory: [], safety: [], environmental: [], previous: [] },
    raised: { Critical: [], High: [], Medium: [], Low: [] },
    status: { compliant: 0, partial: 0, nonCompliant: 0, notAssessed: 0 },
    findings: [],
    capaOpen: [],
    capaOverdue: [],
    capaClosed: 0,
    capaRate: 0,
    capaSeries: [],
    expiring: [],
    expiringSoon: [],
    risks: [],
    locations: [],
    environmental: []
  };
}

// ===== API =====

type Nullable<T, K extends keyof T> = Omit<T, K> & { [P in K]: T[P] | null };
type FindingDto = Nullable<ComplianceFinding, 'regulation' | 'assetId' | 'asset' | 'site' | 'dueInDays' | 'due' | 'owner'>;
type CapaDto = Nullable<Omit<CapaAction, 'finding'>, 'owner' | 'dueInDays' | 'due'> & { finding: FindingDto | null };
type ExpiringDto = Nullable<ExpiringItem, 'regulation' | 'site'>;
type Points = (number | null)[];

/** `view` of GET api/compliance-analytics/overview */
export interface ComplianceViewDto extends Pick<ComplianceView, 'labels' | 'score' | 'raised' | 'status' | 'capaClosed' | 'capaRate' | 'locations' | 'environmental'> {
  scoreSeries: Record<keyof ComplianceView['scoreSeries'], Points>;
  findings: FindingDto[];
  capaOpen: CapaDto[];
  capaOverdue: CapaDto[];
  capaSeries: Points;
  expiring: ExpiringDto[];
  expiringSoon: ExpiringDto[];
  risks: Nullable<ComplianceRisk, 'regulation' | 'site' | 'owner'>[];
}

/** Stands for "no due date" in dueInDays, so those rows sort after the dated ones and never read as overdue */
const NO_DUE_DATE = 900;

export function mapCompliance(d: PageData<ComplianceViewDto>): ComplianceView {
  const v = d.view;
  const finding = (f: FindingDto): ComplianceFinding => ({
    ...f, regulation: orDash(f.regulation), assetId: orDash(f.assetId), asset: orDash(f.asset), site: orDash(f.site),
    dueInDays: f.dueInDays ?? NO_DUE_DATE, due: orDash(f.due), owner: orDash(f.owner)
  });
  const capa = (c: CapaDto): CapaAction => ({
    ...c, finding: c.finding && finding(c.finding), owner: orDash(c.owner), dueInDays: c.dueInDays ?? NO_DUE_DATE, due: orDash(c.due)
  });
  const expiry = (e: ExpiringDto): ExpiringItem => ({ ...e, regulation: orDash(e.regulation), site: orDash(e.site) });
  const s = v.scoreSeries;
  return {
    ...v,
    labels: axisLabels(v.labels),
    scoreSeries: {
      overall: chartValues(s.overall), regulatory: chartValues(s.regulatory), safety: chartValues(s.safety),
      environmental: chartValues(s.environmental), previous: chartValues(s.previous)
    },
    findings: v.findings.map(finding),
    capaOpen: v.capaOpen.map(capa),
    capaOverdue: v.capaOverdue.map(capa),
    capaSeries: chartValues(v.capaSeries),
    expiring: v.expiring.map(expiry),
    expiringSoon: v.expiringSoon.map(expiry),
    risks: v.risks.map((r) => ({ ...r, regulation: orDash(r.regulation), site: orDash(r.site), owner: orDash(r.owner) }))
  };
}
