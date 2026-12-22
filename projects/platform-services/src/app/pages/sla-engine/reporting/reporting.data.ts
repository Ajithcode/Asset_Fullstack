import { mockOnly, sampleDMY, sampleDM } from 'shared-ui';
import { ChartColumn, Clock, Flag, Gauge, Layers, LucideIconData, TriangleAlert } from 'lucide-angular';

/** Headline figures for the reporting period */
export const REPORT_KPIS = { compliance: '96.4%', delta: '+2.8%', within: 1243, breaches: 46, atRisk: 21, avgResolution: '3.6 hrs', total: 1310 };

export const BREACHES_BY_SERVICE = [
  { service: 'Incident Management', value: 15, color: '#f87171' },
  { service: 'Service Request', value: 12, color: '#fb9a9a' },
  { service: 'Maintenance', value: 12, color: '#fba5a5' },
  { service: 'Defect Management', value: 7, color: '#b89cf2' }
];
export const BREACH_AXIS = [0, 5, 10, 15, 20];

/** Totals per business service used in report exports */
export const SERVICE_TOTALS: Record<string, number> = { 'Incident Management': 520, 'Service Request': 312, Maintenance: 268, 'Defect Management': 210 };

export const AGING_ROWS = [
  { bucket: '> 4 hrs', open: 12 },
  { bucket: '2 – 4 hrs', open: 18 },
  { bucket: '1 – 2 hrs', open: 32 },
  { bucket: '≤ 1 hr', open: 59 }
];

export type ReportKind = 'compliance' | 'breach' | 'performance' | 'service' | 'priority' | 'aging';

export interface StandardReport {
  kind: ReportKind;
  name: string;
  description: string;
  type: ReportType;
  icon: LucideIconData;
}

export type ReportType = 'Compliance' | 'Breach' | 'Performance' | 'Aging';
export const REPORT_TYPES: { type: ReportType; kind: ReportKind }[] = [
  { type: 'Compliance', kind: 'compliance' },
  { type: 'Breach', kind: 'breach' },
  { type: 'Performance', kind: 'performance' },
  { type: 'Aging', kind: 'aging' }
];

export const STANDARD_REPORTS: StandardReport[] = [
  { kind: 'compliance', name: 'SLA Compliance Report', description: 'Overall compliance, within SLA and breaches', type: 'Compliance', icon: ChartColumn },
  { kind: 'breach', name: 'Breach Analysis Report', description: 'Breach details, trend and root cause', type: 'Breach', icon: TriangleAlert },
  { kind: 'performance', name: 'SLA Performance Report', description: 'Resolution time, target vs. actual', type: 'Performance', icon: Gauge },
  { kind: 'service', name: 'Service-wise SLA Report', description: 'SLA by business service / module', type: 'Compliance', icon: Layers },
  { kind: 'priority', name: 'Priority-wise SLA Report', description: 'Performance by priority levels', type: 'Performance', icon: Flag },
  { kind: 'aging', name: 'Aging & At-Risk Report', description: 'Open items, aging and potential breaches', type: 'Aging', icon: Clock }
];

export type ReportFormat = 'PDF' | 'XLSX' | 'CSV';
export const REPORT_FORMATS: ReportFormat[] = ['PDF', 'XLSX', 'CSV'];

export interface RecentReport {
  id: string;
  name: string;
  type: ReportType;
  kind: ReportKind;
  period: string;
  generatedOn: string;
  generatedBy: string;
  format: ReportFormat;
}

export const SEED_RECENT: RecentReport[] = mockOnly<RecentReport[]>(() => [
  { id: 'RPT-003', name: 'SLA Compliance – Nov 2026', type: 'Compliance', kind: 'compliance', period: `${sampleDM(-26)} – ${sampleDMY(0)}`, generatedOn: `${sampleDMY(0)} 11:50`, generatedBy: 'Demo Admin', format: 'PDF' },
  { id: 'RPT-002', name: 'Breach Analysis – Maintenance', type: 'Breach', kind: 'breach', period: `${sampleDM(-26)} – ${sampleDMY(0)}`, generatedOn: `${sampleDMY(0)} 10:32`, generatedBy: 'Isha Verma K', format: 'XLSX' },
  { id: 'RPT-001', name: 'SLA Performance – All Services', type: 'Performance', kind: 'performance', period: `${sampleDM(-26)} – ${sampleDMY(0)}`, generatedOn: `${sampleDMY(0)} 09:18`, generatedBy: 'Rohan Desai', format: 'PDF' }
], []);

export const CURRENT_USER = 'Demo Admin';
