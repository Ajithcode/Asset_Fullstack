import { LookupOption, WorkflowStage } from '../stock-receipt/stock-doc';
import { SAMPLE_WORK_ORDERS, mockOnly, rdIso, sampleUnitCost } from 'shared-ui';

export interface IssueLine {
  code: string;
  name: string;
  spec: string;
  uom: string;
  qty: number;
  unitCost: number;
}

export interface IssueDoc {
  /** Server id once saved (api mode) */
  id?: string;
  no: string;
  date: string;
  type: string;
  reference: string;
  warehouse: string;
  store: string;
  bin: string;
  issueToType: string;
  issueTo: string;
  requestedBy: string;
  department: string;
  project: string;
  remarks: string;
  lines: IssueLine[];
}

export interface IssueRecord {
  id?: string;
  no: string;
  date: string;
  type: string;
  reference: string;
  bin: string;
  issueTo: string;
  requestedBy: string;
  lines: IssueLine[];
  status: 'Draft' | 'Issued';
  doc?: IssueDoc;
}

export interface ReturnRecord {
  no: string;
  date: string;
  issueNo: string;
  code: string;
  name: string;
  qty: number;
  uom: string;
  condition: string;
  reason: string;
}

export const ISSUE_TYPES = ['General Issue', 'Work Order Issue', 'Project Issue', 'Department Issue'];
export const ISSUE_TO_TYPES = ['Work Order', 'User', 'Department', 'Project'];
export const DEPARTMENTS = ['Maintenance', 'Facilities', 'Operations', 'HSE', 'Projects'];
export const PROJECTS = ['PRJ-0102 – Chiller Plant Upgrade', 'PRJ-0108 – Warehouse Racking Extension', 'PRJ-0115 – Fire System Retrofit'];
export const RETURN_CONDITIONS = ['Good – Restock', 'Damaged', 'Expired', 'Unused – Sealed'];

export const WORKFLOW: WorkflowStage[] = [
  { label: 'Created', role: 'Requester' },
  { label: 'Approved', role: 'Supervisor' },
  { label: 'Issued', role: 'Inventory' }
];

/** Open sample work orders (api mode: none) plus one material request. */
const OPEN_WOS = mockOnly(() => SAMPLE_WORK_ORDERS.filter((w) => w.status !== 'Completed').slice(0, 3), []);
export const REFERENCES: LookupOption[] = [
  ...OPEN_WOS.map((w) => ({ value: w.code, label: w.title })),
  ...mockOnly(() => [{ value: 'MR-000318', label: 'Material request · Facilities' }], [])
];
const WO_A = OPEN_WOS[0]?.code ?? '';
const WO_B = OPEN_WOS[1]?.code ?? WO_A;
const WO_C = OPEN_WOS[2]?.code ?? WO_A;

/** Lookup lists for the "Issue To" target, by Issue To type */
export const ISSUE_TARGETS: Record<string, LookupOption[]> = {
  'Work Order': REFERENCES.filter((r) => r.value.startsWith('WO-')),
  User: [
    { value: 'Rohan Desai', label: 'Maintenance Technician' },
    { value: 'Isha Verma', label: 'Maintenance Planner' },
    { value: 'Kabir Shah', label: 'Facilities Lead' }
  ],
  Department: DEPARTMENTS.map((d) => ({ value: d, label: 'Department' })),
  Project: PROJECTS.map((p) => ({ value: p.split(' – ')[0], label: p.split(' – ')[1] }))
};

/** Stock on hand at the seed bin; other bins/items get a stable generated level */
export const SEED_STOCK: Record<string, number> = {
  'BIN-A11 – Mechanical|SP-000184': 56,
  'BIN-A11 – Mechanical|CS-000321': 24,
  'BIN-A11 – Mechanical|SP-000186': 18,
  'BIN-A11 – Mechanical|SP-000187': 14
};

export const SEED_DOC: IssueDoc = {
  no: 'SI-000784',
  date: rdIso('2026-11-27'),
  type: 'General Issue',
  reference: WO_A,
  warehouse: 'WH-01 – Central Warehouse',
  store: 'ST-01 – Spare Parts Store',
  bin: 'BIN-A11 – Mechanical',
  issueToType: 'Work Order',
  issueTo: WO_A,
  requestedBy: 'Kabir Shah',
  department: 'Maintenance',
  project: '',
  remarks: `Issue of spare parts for maintenance (${WO_A}).`,
  lines: [
    { code: 'SP-000184', name: 'Ball Bearing 6205', spec: 'Deep groove, 25 mm (ID) × 52 mm (OD)', uom: 'Nos', qty: 4, unitCost: sampleUnitCost('SP-000184') },
    { code: 'CS-000321', name: 'Engine Oil 5L', spec: 'SAE 15W-40, 5 Liter', uom: 'Ltr', qty: 2, unitCost: sampleUnitCost('CS-000321') },
    { code: 'SP-000186', name: 'Air Filter AF-200', spec: 'For HVAC units', uom: 'Nos', qty: 2, unitCost: sampleUnitCost('SP-000186') },
    { code: 'SP-000187', name: 'V-Belt A42', spec: 'Industrial V-Belt, A42', uom: 'Nos', qty: 2, unitCost: sampleUnitCost('SP-000187') }
  ]
};

export const ISSUE_HISTORY: IssueRecord[] = mockOnly(() => [
  {
    no: 'SI-000783', date: rdIso('2026-11-26'), type: 'Work Order Issue', reference: WO_B, bin: 'BIN-A13 – HVAC', issueTo: `Work Order · ${WO_B}`, requestedBy: 'Isha Verma', status: 'Issued',
    lines: [
      { code: 'SP-000186', name: 'Air Filter AF-200', spec: 'For HVAC units', uom: 'Nos', qty: 6, unitCost: sampleUnitCost('SP-000186') },
      { code: 'SP-000191', name: 'Fan Motor 0.5 HP', spec: 'For AHU / FCU', uom: 'Nos', qty: 1, unitCost: sampleUnitCost('SP-000191') }
    ]
  },
  {
    no: 'SI-000782', date: rdIso('2026-11-25'), type: 'Department Issue', reference: 'MR-000318', bin: 'BIN-A22 – PPE & Cleaning', issueTo: 'Department · Facilities', requestedBy: 'Meera Iyer', status: 'Issued',
    lines: [
      { code: 'CS-000322', name: 'Nitrile Gloves (Box)', spec: 'Powder-free, Size L (100 pcs)', uom: 'Box', qty: 10, unitCost: sampleUnitCost('CS-000322') },
      { code: 'CS-000325', name: 'Reflective Vest', spec: 'Hi-vis, Class 2', uom: 'Nos', qty: 12, unitCost: sampleUnitCost('CS-000325') }
    ]
  },
  {
    no: 'SI-000781', date: rdIso('2026-11-24'), type: 'Work Order Issue', reference: WO_C, bin: 'BIN-A11 – Mechanical', issueTo: `Work Order · ${WO_C}`, requestedBy: 'Kabir Shah', status: 'Issued',
    lines: [
      { code: 'FL-000144', name: 'Fuel Filter FF-120', spec: 'For Diesel Engines', uom: 'Nos', qty: 2, unitCost: sampleUnitCost('FL-000144') },
      { code: 'CS-000321', name: 'Engine Oil 5L', spec: 'SAE 15W-40, 5 Liter', uom: 'Ltr', qty: 4, unitCost: sampleUnitCost('CS-000321') },
      { code: 'SP-000187', name: 'V-Belt A42', spec: 'Industrial V-Belt, A42', uom: 'Nos', qty: 2, unitCost: sampleUnitCost('SP-000187') }
    ]
  }
], []);

export const RETURNS: ReturnRecord[] = mockOnly(() => [
  { no: 'RT-000041', date: rdIso('2026-11-26'), issueNo: 'SI-000782', code: 'CS-000325', name: 'Reflective Vest', qty: 2, uom: 'Nos', condition: 'Unused – Sealed', reason: 'Excess quantity issued' },
  { no: 'RT-000040', date: rdIso('2026-11-25'), issueNo: 'SI-000781', code: 'CS-000321', name: 'Engine Oil 5L', qty: 1, uom: 'Ltr', condition: 'Good – Restock', reason: 'Job completed with less oil' }
], []);
