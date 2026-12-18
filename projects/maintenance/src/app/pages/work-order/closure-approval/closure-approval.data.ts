import { SAMPLE_WORK_ORDERS, sampleAsset, sampleAssetLocation, sampleStamp, sampleIso } from 'shared-ui';
/** Seed data and types for the Closure / Approval screen (WO-0004 closure and WO-0012 approval review). */

export interface DocFile {
  id: string;
  name: string;
  /** Bytes */
  size: number;
}

export interface HistoryEvent {
  at: string;
  title: string;
  by: string;
  note?: string;
}

// ===== WO-0004 · Closure =====

export const WORK_OUTCOMES = ['Completed – As Planned', 'Completed – With Deviations', 'Partially Completed', 'Not Completed – Deferred'];

export interface ClosureForm {
  completedAt: string;
  downtime: string;
  outcome: string;
  performed: string;
  remarks: string;
}

export const CLOSURE_FORM: ClosureForm = {
  completedAt: sampleIso(0, '16:30'),
  downtime: '07 Hrs 30 Mins',
  outcome: WORK_OUTCOMES[0],
  performed: 'Completed quarterly preventive maintenance for Chiller (120 TR). Performed inspection, cleaning, filter replacement, refrigerant check and operational test. Unit is running normal.',
  remarks: 'All checklist items completed. No abnormalities found.'
};

export const CLOSURE_DOCS: DocFile[] = [
  { id: 'D1', name: 'PM_Service_Report.pdf', size: 1.2 * 1024 * 1024 },
  { id: 'D2', name: 'Before_Service.jpg', size: 1.1 * 1024 * 1024 },
  { id: 'D3', name: 'After_Service.jpg', size: 1.0 * 1024 * 1024 },
  { id: 'D4', name: 'Checklist_Signed.pdf', size: 620 * 1024 }
];

export interface WorkflowPerson {
  step: string;
  name: string;
  role: string;
}

export const WORKFLOW_PEOPLE: WorkflowPerson[] = [
  { step: 'Work Completed (by Technician)', name: 'Rohan Desai', role: 'Technician' },
  { step: 'Verified (by Supervisor)', name: 'Kabir Shah', role: 'Maintenance Supervisor' },
  { step: 'Approved (by Maintenance Manager)', name: 'Aarav Mehta', role: 'Maintenance Manager' }
];

/** Sign-off times of the steps already done when the page opens */
export const WORKFLOW_SEED_TIMES = [sampleStamp(0, '16:30'), sampleStamp(0, '17:00')];

/** Manager approval time shown when the order is already closed */
export const CLOSED_AT = sampleStamp(0, '17:30');

export const FINAL_REMARKS = 'Work order completed and approved. Asset released to operations.';

export const CLOSURE_HISTORY: HistoryEvent[] = [
  { at: sampleStamp(0, '17:00'), title: 'Completion verified', by: 'Kabir Shah (Maintenance Supervisor)', note: 'Checked site and readings, OK to close.' },
  { at: sampleStamp(0, '16:30'), title: 'Work completed', by: 'Rohan Desai (Technician)', note: 'Closure report and photos uploaded.' },
  { at: sampleStamp(0, '09:00'), title: 'Work started', by: 'Rohan Desai (Technician)' },
  { at: sampleStamp(-1, '15:10'), title: 'Assigned to HVAC Maintenance', by: 'Kabir Shah (Maintenance Supervisor)' },
  { at: sampleStamp(-7, '10:00'), title: 'Work order created from PM schedule', by: 'System' }
];

// ===== WO-0012 · Approval review =====

const REVIEW_WO = SAMPLE_WORK_ORDERS.find((w) => w.code === 'WO-0012') ?? SAMPLE_WORK_ORDERS[0];
const REVIEW_ASSET = sampleAsset(REVIEW_WO?.assetTag ?? '');

export const REVIEW_HEADER = {
  no: REVIEW_WO?.code ?? '',
  type: 'Corrective Maintenance',
  asset: REVIEW_ASSET?.tag ?? '',
  assetName: REVIEW_ASSET?.name ?? '',
  location: REVIEW_ASSET ? sampleAssetLocation(REVIEW_ASSET) : '',
  priority: REVIEW_WO?.priority ?? 'High',
  workType: 'Breakdown',
  team: 'Mechanical – Team A',
  requestedBy: 'Operations',
  plannedDate: sampleStamp(-3),
  completionDate: sampleStamp(0),
  sla: 'Met'
};

export const REVIEW_STEPS = ['Details', 'Assignment', 'Work Execution', 'Labor / Cost', 'Closure / Approval'];

export interface ReviewLabor {
  id: string;
  name: string;
  role: string;
  regular: number;
  overtime: number;
  rate: number;
}

export interface ReviewMaterial {
  id: string;
  name: string;
  part: string;
  qty: number;
  unitCost: number;
}

export interface ReviewTool {
  id: string;
  name: string;
  type: string;
  hours: number;
  rate: number;
}

export const REVIEW_LABOR: ReviewLabor[] = [
  { id: 'RL1', name: 'Rohan Desai', role: 'Senior Technician', regular: 6, overtime: 2, rate: 2800 },
  { id: 'RL2', name: 'Pooja Bhatt', role: 'Technician', regular: 6, overtime: 1, rate: 2100 },
  { id: 'RL3', name: 'Maria Dsouza', role: 'Helper', regular: 6, overtime: 0, rate: 1400 }
];

export const REVIEW_MATERIALS: ReviewMaterial[] = [
  { id: 'RM1', name: 'Air Filter Element', part: 'AF-7520', qty: 1, unitCost: 14300 },
  { id: 'RM2', name: 'Compressor Oil (20 L)', part: 'OIL-20L', qty: 1, unitCost: 10550 }
];

export const REVIEW_TOOLS: ReviewTool[] = [
  { id: 'RT1', name: 'Torque Wrench (Calibrated)', type: 'Tool', hours: 2, rate: 1800 },
  { id: 'RT2', name: 'Lifting Hoist', type: 'Equipment (Owned)', hours: 2, rate: 1200 }
];

export const LABOR_ROLES = ['Senior Technician', 'Technician', 'Helper', 'Electrician', 'Supervisor'];
export const TOOL_TYPES = ['Tool', 'Equipment (Owned)', 'Equipment (Rented)'];

/** Contractor call-out and miscellaneous charges (INR) */
export const REVIEW_OTHER_COST = 36_500;

export const COST_CENTERS = ['IT-MNT (Maintenance)', 'PL-OPS (Plant Operations)', 'FAC-GEN (Facilities General)'];
export const GL_ACCOUNTS = ['523010 – Equipment Maintenance', '523020 – Repairs & Breakdowns', '540100 – Capital Improvements'];
export const PROJECTS = ['PRJ-2026-014 – Compressed Air Upgrade', 'PRJ-2026-021 – Utility Room Retrofit'];

export const FAILURE_CODES = ['FC-001 – Mechanical Failure', 'FC-002 – Electrical Failure', 'FC-003 – Lubrication Failure', 'FC-004 – Overheating'];
export const CAUSE_CODES = ['CC-001 – Design Issue', 'CC-002 – Operator Error', 'CC-003 – Wear & Tear', 'CC-004 – Lack of Maintenance'];
export const CORRECTIVE_ACTIONS = ['CA-011 – Adjust / Calibrate', 'CA-014 – Clean & Lubricate', 'CA-017 – Replace Component', 'CA-020 – Repair Component'];

export interface ReviewClosure {
  completedAt: string;
  failureCode: string;
  causeCode: string;
  correctiveAction: string;
  notes: string;
}

export const REVIEW_CLOSURE: ReviewClosure = {
  completedAt: sampleIso(0, '16:30'),
  failureCode: FAILURE_CODES[0],
  causeCode: CAUSE_CODES[2],
  correctiveAction: CORRECTIVE_ACTIONS[2],
  notes: 'Replaced clogged air filter and refilled compressor oil. Performed functional test; compressor operating within normal parameters. No further issues observed.'
};

export const REVIEW_DOCS: DocFile[] = [
  { id: 'RD1', name: 'Service_Report_WO-0012.pdf', size: 2.4 * 1024 * 1024 },
  { id: 'RD2', name: 'Before_After_Images.zip', size: 8.1 * 1024 * 1024 },
  { id: 'RD3', name: 'Parts_Invoice_INV-88421.pdf', size: 1.1 * 1024 * 1024 }
];

export interface SignOff {
  label: string;
  name: string;
  role: string;
  /** Empty until signed */
  at: string;
}

export const REVIEW_SIGNOFFS: SignOff[] = [
  { label: 'Technician Sign-off', name: 'Rohan Desai', role: 'Senior Technician', at: sampleStamp(0, '16:35') },
  { label: 'Supervisor Sign-off', name: 'Aditya Nair', role: 'Maintenance Supervisor', at: sampleStamp(0, '16:45') }
];

export const REVIEW_APPROVALS: HistoryEvent[] = [
  { at: sampleStamp(0, '16:45'), title: 'Supervisor sign-off', by: 'Aditya Nair (Maintenance Supervisor)', note: 'Verified repair and test results.' },
  { at: sampleStamp(0, '16:35'), title: 'Submitted for approval', by: 'Rohan Desai (Senior Technician)', note: 'Work completed, compressor back in service.' }
];

export interface AuditEntry {
  at: string;
  user: string;
  action: string;
  details: string;
}

export const REVIEW_AUDIT: AuditEntry[] = [
  { at: sampleStamp(0, '16:45'), user: 'Aditya Nair', action: 'Signed', details: 'Supervisor sign-off recorded' },
  { at: sampleStamp(0, '16:35'), user: 'Rohan Desai', action: 'Status changed', details: 'In Progress → Completed – Pending Approval' },
  { at: sampleStamp(0, '16:32'), user: 'Rohan Desai', action: 'Attachment added', details: 'Service_Report_WO-0012.pdf' },
  { at: sampleStamp(0, '16:20'), user: 'Rohan Desai', action: 'Materials issued', details: 'AF-7520 × 1, OIL-20L × 1' },
  { at: sampleStamp(-3, '08:15'), user: 'Operations', action: 'Created', details: 'Breakdown reported: compressor tripping on high temperature' }
];

/** Signed-in approver shown on approval actions */
export const APPROVER = { name: 'Isha Verma', role: 'Maintenance Manager' };

/** 1258291 → "1.2 MB", 634880 → "620 KB" */
export function fileSize(bytes: number): string {
  return bytes >= 1024 * 1024 ? `${(bytes / 1024 / 1024).toFixed(1)} MB` : `${Math.max(1, Math.round(bytes / 1024))} KB`;
}
