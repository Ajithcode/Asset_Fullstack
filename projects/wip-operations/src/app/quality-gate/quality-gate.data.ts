/**
 * Sample data for Quality Gate & Rework (until the WIP quality API is wired up).
 * Jobs, work centers and WIP items come from ../shared/wip-reference.data; gate definitions, checklists, inspections,
 * NCRs and rework orders below refer to them by ID.
 */
import { DataSource, QualityStatus, WIP_ITEMS, jobRef } from '../shared/wip-reference.data';
import { rd } from '../shared/wip-dates';
import { mockOnly } from 'shared-ui';

export type GateResult = 'Pending' | 'Pass' | 'Fail' | 'Hold' | 'Conditional Pass';
export type Decision = Exclude<GateResult, 'Pending'>;
export type NcrSeverity = 'Minor' | 'Major' | 'Critical';
export type RootCause = 'Man' | 'Machine' | 'Method' | 'Material' | 'Measurement' | 'Environment';
export type Disposition = 'Rework' | 'Scrap' | 'Use-as-is' | 'Return to supplier';
export type ReworkStatus = 'Open' | 'In Progress' | 'Awaiting Re-inspection' | 'Closed' | 'Escalated';
export type ReinspectResult = 'Pending' | 'Pass' | 'Fail' | 'N/A';
export type VisualResult = '' | 'Pass' | 'Fail';

/** Simulated "now" for the sample data (matches the latest IoT read in the reference data). */
export const QG_NOW = rd('2026-11-18T08:41');

/** Quality gate (inspection checkpoint) on a process stage */
export interface GateDef {
  code: string;
  name: string;
  stage: string;
  station: string;
  workCenter: string;
  /** Rework route used when a failed item is dispositioned to Rework */
  reworkRoute: string[];
}

export const GATES: GateDef[] = [
  { code: 'QG-10', name: 'Kitting completeness', stage: 'STG-01 Kitting', station: 'ST-02 Kitting', workCenter: 'WC-ASM-01', reworkRoute: ['Re-kit missing parts', 'Re-inspect QG-10'] },
  { code: 'QG-20', name: 'Post-assembly AOI', stage: 'STG-02 Assembly', station: 'ST-03 Assembly', workCenter: 'WC-ASM-01', reworkRoute: ['Remove / replace part', 'Reflow touch-up', 'Clean board', 'Re-inspect QG-20'] },
  { code: 'QG-30', name: 'Functional test', stage: 'STG-03 Functional Test', station: 'ST-04 Testing', workCenter: 'WC-ASM-01', reworkRoute: ['Fault diagnosis', 'Component swap', 'Re-flash firmware', 'Re-inspect QG-30'] },
  { code: 'QG-40', name: 'Final QC release', stage: 'STG-04 Quality Inspection', station: 'ST-05 QC', workCenter: 'WC-ASM-01', reworkRoute: ['Desolder / repair', 'Clean & recoat', 'Re-inspect QG-40'] },
  { code: 'QG-M20', name: 'Mix viscosity check', stage: 'STG-02 Mixing', station: 'ST-M2 Mixing', workCenter: 'WC-MIX-01', reworkRoute: ['Adjust additive', 'Re-blend 20 min', 'Re-inspect QG-M20'] },
  { code: 'QG-P20', name: 'Label & pack audit', stage: 'STG-02 Label', station: 'ST-P2 Label', workCenter: 'WC-PKG-01', reworkRoute: ['Re-label carton', 'Re-inspect QG-P20'] }
];

/** One checklist parameter. Numeric parameters are auto-evaluated against min / max; visual ones are judged by the inspector. */
export interface CheckDef {
  param: string;
  spec: string;
  kind: 'num' | 'visual';
  min: number | null;
  max: number | null;
  unit: string;
  /** Who supplies the measured value: FD = test rig / gauge, FE = inspector */
  src: DataSource;
  /** Defect code suggested for the NCR when this check fails */
  defect: string;
}

export interface Check extends CheckDef {
  measured: string;
  visual: VisualResult;
}

export const GATE_CHECKS: Record<string, CheckDef[]> = {
  'QG-10': [
    { param: 'Kit completeness vs BOM', spec: 'All lines picked', kind: 'visual', min: null, max: null, unit: '', src: 'FE', defect: 'D-CMP-01' },
    { param: 'ESD bag intact', spec: 'No damage', kind: 'visual', min: null, max: null, unit: '', src: 'FE', defect: 'D-COS-01' },
    { param: 'MSL floor life used', spec: '≤ 168 h', kind: 'num', min: null, max: 168, unit: 'h', src: 'CM', defect: 'D-MST-01' /* MSL floor life from Material Consumption */ }
  ],
  'QG-20': [
    { param: 'Solder joint defects (AOI)', spec: '0', kind: 'num', min: null, max: 0, unit: 'count', src: 'FD', defect: 'D-SOL-02' },
    { param: 'Component offset', spec: '≤ 0.10 mm', kind: 'num', min: null, max: 0.1, unit: 'mm', src: 'FD', defect: 'D-CMP-01' },
    { param: 'Polarity / orientation', spec: 'Matches silkscreen', kind: 'visual', min: null, max: null, unit: '', src: 'FE', defect: 'D-CMP-04' },
    { param: 'Board cleanliness', spec: 'No flux residue', kind: 'visual', min: null, max: null, unit: '', src: 'FE', defect: 'D-COS-01' }
  ],
  'QG-30': [
    { param: 'Supply voltage (3V3 rail)', spec: '3.20 – 3.40 V', kind: 'num', min: 3.2, max: 3.4, unit: 'V', src: 'FD', defect: 'D-FT-03' },
    { param: 'Idle current draw', spec: '≤ 120 mA', kind: 'num', min: null, max: 120, unit: 'mA', src: 'FD', defect: 'D-FT-03' },
    { param: 'Boot time', spec: '≤ 2.5 s', kind: 'num', min: null, max: 2.5, unit: 's', src: 'FD', defect: 'D-FT-03' },
    { param: 'Firmware CRC verified', spec: 'Matches release', kind: 'visual', min: null, max: null, unit: '', src: 'EXT', defect: 'D-FT-03' }
  ],
  'QG-40': [
    { param: 'Overall visual', spec: 'IPC-A-610 Class 2', kind: 'visual', min: null, max: null, unit: '', src: 'FE', defect: 'D-SOL-02' },
    { param: 'Conformal coat thickness', spec: '25 – 75 µm', kind: 'num', min: 25, max: 75, unit: 'µm', src: 'FD', defect: 'D-COS-01' },
    { param: 'Insulation resistance', spec: '≥ 100 MΩ', kind: 'num', min: 100, max: null, unit: 'MΩ', src: 'FD', defect: 'D-MST-01' },
    { param: 'Serial label matches MES', spec: 'Scan = MES serial', kind: 'visual', min: null, max: null, unit: '', src: 'EXT', defect: 'D-LBL-01' }
  ],
  'QG-M20': [
    { param: 'Viscosity @ 25 °C', spec: '1800 – 2200 cP', kind: 'num', min: 1800, max: 2200, unit: 'cP', src: 'FD', defect: 'D-VIS-01' },
    { param: 'Batch temperature', spec: '60 – 70 °C', kind: 'num', min: 60, max: 70, unit: '°C', src: 'FD', defect: 'D-VIS-01' },
    { param: 'Homogeneity (no lumps)', spec: 'Uniform', kind: 'visual', min: null, max: null, unit: '', src: 'FE', defect: 'D-VIS-01' }
  ],
  'QG-P20': [
    { param: 'Label legible & scannable', spec: 'Grade ≥ C', kind: 'visual', min: null, max: null, unit: '', src: 'FE', defect: 'D-LBL-01' },
    { param: 'Carton gross weight', spec: '11.5 – 12.5 kg', kind: 'num', min: 11.5, max: 12.5, unit: 'kg', src: 'FD', defect: 'D-LBL-01' },
    { param: 'Seal integrity', spec: 'Fully sealed', kind: 'visual', min: null, max: null, unit: '', src: 'FE', defect: 'D-COS-01' }
  ]
};

export interface DefectCode {
  code: string;
  name: string;
  /** NCRs in the last 30 days before the current sample (history from the QMS) */
  history: number;
}

export const DEFECT_CODES: DefectCode[] = [
  { code: 'D-SOL-02', name: 'Solder bridge / short', history: 14 },
  { code: 'D-CMP-01', name: 'Missing / misplaced component', history: 9 },
  { code: 'D-FT-03', name: 'Functional test out of limits', history: 7 },
  { code: 'D-CMP-04', name: 'Wrong polarity', history: 5 },
  { code: 'D-COS-01', name: 'Cosmetic / contamination', history: 4 },
  { code: 'D-VIS-01', name: 'Viscosity out of spec', history: 3 },
  { code: 'D-MST-01', name: 'Moisture exposure', history: 2 },
  { code: 'D-LBL-01', name: 'Label / serial mismatch', history: 2 }
];

/** First-pass history per gate (last 30 days, before the current sample) */
export const GATE_HISTORY: Record<string, { inspected: number; firstPass: number; failed: number }> = {
  'QG-10': { inspected: 96, firstPass: 95, failed: 1 },
  'QG-20': { inspected: 92, firstPass: 81, failed: 11 },
  'QG-30': { inspected: 88, firstPass: 80, failed: 8 },
  'QG-40': { inspected: 84, firstPass: 79, failed: 4 },
  'QG-M20': { inspected: 22, firstPass: 19, failed: 3 },
  'QG-P20': { inspected: 60, firstPass: 59, failed: 1 }
};

export interface GateInspection {
  id: string;
  gate: string;
  jobCode: string;
  itemId: string;
  product: string;
  qty: number;
  uom: string;
  inspector: string;
  /** Arrival at the gate, from IoT & Tracking (FD) */
  arrived: string;
  result: GateResult;
  quality: QualityStatus;
  remarks: string;
  decidedAt: string;
  ncr: string;
  evidence: string[];
  checks: Check[];
}

function checks(gate: string, measured: string[], visual: VisualResult[] = []): Check[] {
  let v = 0;
  return (GATE_CHECKS[gate] || []).map((d, i) => ({
    ...d,
    measured: d.kind === 'num' ? measured[i] || '' : '',
    visual: d.kind === 'visual' ? visual[v++] || '' : ''
  }));
}

function product(itemId: string, jobCode: string): string {
  const it = WIP_ITEMS.find((i) => i.id === itemId);
  if (it) return it.productCode;
  const j = jobRef(jobCode);
  return j ? j.product : '—';
}

function insp(
  id: string,
  gate: string,
  jobCode: string,
  itemId: string,
  arrived: string,
  inspector: string,
  result: GateResult,
  quality: QualityStatus,
  c: Check[],
  extra: Partial<GateInspection> = {}
): GateInspection {
  const j = jobRef(jobCode);
  const it = WIP_ITEMS.find((i) => i.id === itemId);
  return {
    id,
    gate,
    jobCode,
    itemId,
    product: product(itemId, jobCode),
    qty: it ? it.qty : 1,
    uom: it ? it.uom : j && j.uom !== 'job' ? j.uom : 'pcs',
    inspector,
    arrived: rd(`2026-11-18T${arrived}`),
    result,
    quality,
    remarks: '',
    decidedAt: '',
    ncr: '',
    evidence: [],
    checks: c,
    ...extra
  };
}

export const INSPECTIONS: GateInspection[] = [
  insp('QI-2026-0412', 'QG-30', 'JO-000785', 'WIP-B27-0058', '07:52', 'R. Mehta', 'Pending', 'Not Tested', checks('QG-30', ['3.31', '118'])),
  insp('QI-2026-0421', 'QG-30', 'JO-000785', 'WIP-B27-0064', '08:05', 'R. Mehta', 'Pending', 'Not Tested', checks('QG-30', ['3.29', '131', '2.1'], ['Pass'])),
  insp('QI-2026-0423', 'QG-30', 'JO-000785', 'WIP-B27-0066', '08:12', 'R. Mehta', 'Pending', 'Not Tested', checks('QG-30', ['3.30', '112', '2.2'], ['Pass']), { evidence: ['IMG_0066_rig.jpg'] }),
  insp('QI-2026-0415', 'QG-20', 'JO-000785', 'WIP-B27-0061', '08:30', 'S. Iyer', 'Pending', 'Not Tested', checks('QG-20', ['0'])),
  insp('QI-2026-0416', 'QG-20', 'JO-000785', 'WIP-B27-0062', '08:32', 'S. Iyer', 'Pending', 'Not Tested', checks('QG-20', [])),
  insp('QI-2026-0418', 'QG-10', 'JO-000785', 'WIP-B27-0071', '08:30', 'A. Khan', 'Pending', 'Not Tested', checks('QG-10', ['', '', '42'])),
  insp('QI-2026-0419', 'QG-10', 'JO-000785', 'WIP-B27-0072', '08:31', 'A. Khan', 'Conditional Pass', 'Passed', checks('QG-10', ['', '', '172'], ['Pass', 'Pass']), {
    remarks: 'MSL limit exceeded by 4 h – bake 8 h @ 125 °C before reflow (deviation DV-118).',
    decidedAt: rd('2026-11-18T08:36')
  }),
  insp('QI-2026-0413', 'QG-40', 'JO-000785', 'WIP-B27-0049', '08:20', 'P. Nair', 'Fail', 'Rework', checks('QG-40', ['', '48', '310'], ['Fail', 'Pass']), {
    remarks: 'Solder bridge between U7 pins 4–5.',
    decidedAt: rd('2026-11-18T08:33'),
    ncr: 'NCR-2026-0087',
    evidence: ['IMG_0049_U7.jpg', 'IMG_0049_xray.jpg']
  }),
  insp('QI-2026-0414', 'QG-40', 'JO-000785', 'WIP-B27-0035', '07:40', 'P. Nair', 'Hold', 'Quarantine', checks('QG-40', ['', '52', '64'], ['Pass', 'Pass']), {
    remarks: 'Low insulation resistance – suspected moisture. Quarantined pending lab bake-out.',
    decidedAt: rd('2026-11-18T07:58')
  }),
  insp('QI-2026-0410', 'QG-40', 'JO-000785', 'WIP-B27-0040', '07:58', 'P. Nair', 'Pass', 'Passed', checks('QG-40', ['', '44', '420'], ['Pass', 'Pass']), { decidedAt: rd('2026-11-18T08:04') }),
  insp('QI-2026-0420', 'QG-M20', 'JO-000783', 'WIP-B27-L01', '08:20', 'K. Rao', 'Pending', 'Not Tested', checks('QG-M20', ['2260', '64'])),
  insp('QI-2026-0408', 'QG-P20', 'JO-000780', 'WIP-A15-0112', '07:15', 'M. Das', 'Pass', 'Passed', checks('QG-P20', ['', '12.1'], ['Pass', 'Pass']), { decidedAt: rd('2026-11-18T07:21') })
];

export interface Ncr {
  id: string;
  inspection: string;
  itemId: string;
  gate: string;
  defect: string;
  severity: NcrSeverity;
  rootCause: RootCause;
  disposition: Disposition;
  qty: number;
  uom: string;
  status: 'Open' | 'Closed';
  raised: string;
}

export const NCRS: Ncr[] = mockOnly(() => [
  { id: 'NCR-2026-0087', inspection: 'QI-2026-0413', itemId: 'WIP-B27-0049', gate: 'QG-40', defect: 'D-SOL-02', severity: 'Major', rootCause: 'Machine', disposition: 'Rework', qty: 1, uom: 'pcs', status: 'Open', raised: rd('2026-11-18T08:33') },
  { id: 'NCR-2026-0086', inspection: 'QI-2026-0398', itemId: 'WIP-B27-0044', gate: 'QG-20', defect: 'D-CMP-01', severity: 'Major', rootCause: 'Method', disposition: 'Rework', qty: 1, uom: 'pcs', status: 'Open', raised: rd('2026-11-18T06:50') },
  { id: 'NCR-2026-0085', inspection: 'QI-2026-0391', itemId: 'WIP-B27-0031', gate: 'QG-30', defect: 'D-FT-03', severity: 'Critical', rootCause: 'Material', disposition: 'Scrap', qty: 1, uom: 'pcs', status: 'Closed', raised: rd('2026-11-17T22:10') },
  { id: 'NCR-2026-0084', inspection: 'QI-2026-0377', itemId: 'WIP-B26-L03', gate: 'QG-M20', defect: 'D-VIS-01', severity: 'Minor', rootCause: 'Material', disposition: 'Return to supplier', qty: 25, uom: 'kg', status: 'Closed', raised: rd('2026-11-17T15:30') }
], []);

export interface ReworkOrder {
  id: string;
  itemId: string;
  jobCode: string;
  ncr: string;
  gate: string;
  reason: string;
  steps: string[];
  /** Index of the current route step (steps.length = route finished) */
  step: number;
  workCenter: string;
  status: ReworkStatus;
  reinspect: ReinspectResult;
  /** How many times the item has been sent to rework */
  count: number;
}

export const REWORK_ORDERS: ReworkOrder[] = mockOnly(() => [
  { id: 'RW-2026-041', itemId: 'WIP-B27-0049', jobCode: 'JO-000785', ncr: 'NCR-2026-0087', gate: 'QG-40', reason: 'Solder bridge U7 pins 4–5', steps: ['Desolder / repair', 'Clean & recoat', 'Re-inspect QG-40'], step: 0, workCenter: 'WC-ASM-01', status: 'Open', reinspect: 'Pending', count: 1 },
  { id: 'RW-2026-039', itemId: 'WIP-B27-0044', jobCode: 'JO-000785', ncr: 'NCR-2026-0086', gate: 'QG-20', reason: 'C12 missing after reflow', steps: ['Remove / replace part', 'Reflow touch-up', 'Clean board', 'Re-inspect QG-20'], step: 3, workCenter: 'WC-ASM-01', status: 'Awaiting Re-inspection', reinspect: 'Fail', count: 2 },
  { id: 'RW-2026-037', itemId: 'WIP-B27-0027', jobCode: 'JO-000785', ncr: 'NCR-2026-0081', gate: 'QG-30', reason: 'Boot time 3.4 s (limit 2.5 s)', steps: ['Fault diagnosis', 'Component swap', 'Re-flash firmware', 'Re-inspect QG-30'], step: 4, workCenter: 'WC-ASM-01', status: 'Closed', reinspect: 'Pass', count: 1 },
  { id: 'RW-2026-036', itemId: 'WIP-B26-L02', jobCode: 'JO-000783', ncr: 'NCR-2026-0079', gate: 'QG-M20', reason: 'Viscosity 2340 cP', steps: ['Adjust additive', 'Re-blend 20 min', 'Re-inspect QG-M20'], step: 1, workCenter: 'WC-MIX-01', status: 'In Progress', reinspect: 'Pending', count: 1 }
], []);
