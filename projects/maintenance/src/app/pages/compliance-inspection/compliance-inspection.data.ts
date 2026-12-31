import { sampleDay, sampleDate, samplePeriodLabels, SAMPLE_ASSETS, SAMPLE_INSPECTION_COUNTS, mockOnly } from 'shared-ui';
import { RA_COLORS } from '../../kit';

export type InspectionType = 'Safety (HSE)' | 'Regulatory' | 'Environmental' | 'Quality (ISO)' | 'Others';
export type ChecklistResult = 'Pass' | 'Fail';
export type ThumbKind = 'fire' | 'chiller' | 'generator' | 'lift' | 'other';

export interface ChecklistItem {
  item: string;
  result: ChecklistResult;
  remarks: string;
}

export interface Inspection {
  id: string;
  asset: string;
  /** Asset code shown in the checklist title, e.g. "FP-01" */
  code: string;
  type: InspectionType;
  /** "YYYY-MM-DD" */
  due: string;
  /** Assigned inspector; without one the inspection is not yet scheduled */
  inspector: string;
  thumb: ThumbKind;
  checklist: ChecklistItem[];
  /** api mode: Mongo id of the record */
  apiId?: string;
  /** api mode: overall result once inspected (Pass / Fail) */
  result?: string | null;
}

export interface ComplianceSettings {
  dueSoonDays: number;
  complianceTarget: number;
}

/** Reference "today" of the design */
export const CI_TODAY = sampleDate(0, 0);

export const CI_PERIODS = samplePeriodLabels();

/** Period figures before any inspections are scheduled on this page */
const IC = SAMPLE_INSPECTION_COUNTS;
export const CI_BASE = mockOnly(
  () => ({
    total: IC.total, totalDelta: '+8.4%',
    completed: IC.completed,
    pending: IC.scheduled + IC.inProgress,
    overdue: IC.overdue,
    complianceRate: IC.completed ? +(((IC.completed - IC.failed) / IC.completed) * 100).toFixed(1) : 0, complianceDelta: '+1.9 pp',
    certificates: SAMPLE_ASSETS.filter((a) => a.status !== 'Disposed' && a.criticality !== 'Low').length, certificatesDelta: '+4.8%',
  }),
  { total: 0, totalDelta: '', completed: 0, pending: 0, overdue: 0, complianceRate: 0, complianceDelta: '', certificates: 0, certificatesDelta: '' },
);

export const CI_TREND = mockOnly(
  () => ({
    labels: ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov'],
    // sums = the dataset's 16 completed / 15 pending / 4 overdue inspections
    completed: [1, 1, 1, 1, 1, 1, 2, 1, 2, 2, 3],
    pending: [1, 1, 1, 1, 1, 1, 1, 1, 2, 2, 3],
    overdue: [0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1],
    compliance: [86.0, 86.5, 86.9, 87.0, 87.2, 87.3, 87.4, 87.5, 87.5, 87.5, 87.5],
  }),
  { labels: [] as string[], completed: [] as number[], pending: [] as number[], overdue: [] as number[], compliance: [] as number[] },
);

export const CI_CATEGORIES: { type: InspectionType; name: string; inspections: number; compliance: number; color: string }[] = [
  { type: 'Safety (HSE)', name: 'Safety (HSE)', inspections: 12, compliance: 93.3, color: '#7c3aed' },
  { type: 'Regulatory', name: 'Regulatory (Civil/Authority)', inspections: 9, compliance: 88.9, color: RA_COLORS.lavender },
  { type: 'Environmental', name: 'Environmental', inspections: 5, compliance: 90.0, color: '#facc15' },
  { type: 'Quality (ISO)', name: 'Quality (ISO)', inspections: 4, compliance: 100.0, color: RA_COLORS.blue },
  { type: 'Others', name: 'Others', inspections: 5, compliance: 87.5, color: '#9ca3af' }
];

export const CI_STANDARDS = mockOnly(() => [
  { name: 'ISO 55001 (Asset Management)', scope: 'Critical Assets', compliance: 93.8 },
  { name: 'ISO 14001 (Environmental)', scope: 'Buildings & Utilities', compliance: 91.7 },
  { name: 'ISO 45001 (Health & Safety)', scope: 'Workplace & Facilities', compliance: 94.4 },
  { name: 'Local Authority (Civil Defence)', scope: 'Fire & Life Safety Systems', compliance: 88.9 }
], [] as { name: string; scope: string; compliance: number }[]);

/** Default checklist for a newly scheduled inspection, by type */
export const CI_TEMPLATES: Record<InspectionType, string[]> = {
  'Safety (HSE)': ['Visual condition & guarding', 'Safety devices & interlocks', 'Emergency stop / alarms', 'Signage & documentation'],
  Regulatory: ['Permit / licence on display', 'Statutory test certificate', 'Logbook up to date', 'Authority remarks closed'],
  Environmental: ['Emissions within limits', 'Leaks & spill containment', 'Waste / oil disposal records', 'Noise level check'],
  'Quality (ISO)': ['Procedure followed', 'Calibration records', 'Non-conformities closed', 'Records & traceability'],
  Others: ['General condition', 'Operation check', 'Documentation & tags']
};

const items = (rows: [string, ChecklistResult, string][]): ChecklistItem[] => rows.map(([item, result, remarks]) => ({ item, result, remarks }));

export const CI_UPCOMING: Inspection[] = mockOnly<Inspection[]>(() => [
  {
    id: 'INSP-01786', asset: 'Fire Pump – AST-0025', code: 'AST-0025', type: 'Safety (HSE)', due: sampleDay(1), inspector: 'Kavya Menon', thumb: 'fire',
    checklist: items([
      ['Pump condition & operation', 'Pass', 'Within limits'],
      ['Suction & discharge pressure', 'Pass', '8.5 bar / 10.2 bar'],
      ['Control panel & alarms', 'Pass', 'No abnormalities'],
      ['Safety devices (relief valve, NRV)', 'Pass', 'Functional'],
      ['Documentation & tags', 'Pass', 'Updated']
    ])
  },
  {
    id: 'INSP-01787', asset: 'HVAC Chiller 120 TR – AST-0004', code: 'AST-0004', type: 'Regulatory', due: sampleDay(2), inspector: 'Isha Verma', thumb: 'chiller',
    checklist: items([
      ['Refrigerant leak test', 'Pass', 'No leaks detected'],
      ['Pressure vessel certificate', 'Pass', 'Valid till Mar 2027'],
      ['Condenser & evaporator condition', 'Pass', 'Clean'],
      ['Safety cut-outs (HP / LP)', 'Pass', 'Tested OK']
    ])
  },
  {
    id: 'INSP-01788', asset: 'Diesel Generator 500 kVA – AST-0002', code: 'AST-0002', type: 'Environmental', due: sampleDay(3), inspector: 'Rohan Desai', thumb: 'generator',
    checklist: items([
      ['Exhaust emissions', 'Pass', 'Within permit limits'],
      ['Fuel tank bund & spill kit', 'Pass', 'In place'],
      ['Waste oil disposal records', 'Fail', 'October manifest missing'],
      ['Noise level at boundary', 'Pass', '68 dB(A)']
    ])
  },
  {
    id: 'INSP-01789', asset: 'Forklift – AST-0012', code: 'AST-0012', type: 'Safety (HSE)', due: sampleDay(5), inspector: '', thumb: 'lift',
    checklist: items([
      ['Brakes & ropes', 'Pass', ''],
      ['Door interlocks', 'Pass', ''],
      ['Emergency alarm & intercom', 'Pass', ''],
      ['Load test certificate', 'Pass', '']
    ])
  }
], [] as Inspection[]);

export const CI_DEFAULT_SETTINGS: ComplianceSettings = { dueSoonDays: 7, complianceTarget: 85 };
