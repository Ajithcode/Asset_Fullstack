import { mockOnly, sampleDMY, sampleDay } from 'shared-ui';
import type { FileRef } from '../workflow-api';
export type Priority = 'Critical' | 'High' | 'Medium' | 'Low';
export type ApprovalStatus = 'Pending' | 'Approved' | 'Rejected' | 'Sent Back' | 'Cancelled';

export interface TrailEntry {
  label: string;
  by: string;
  time: string;
  state: 'done' | 'current' | 'todo';
}

export interface ApprovalRequest {
  id: string;
  /** The number shown (in mock mode the id) */
  no: string;
  title: string;
  module: string;
  workflow: string;
  requester: string;
  submitted: string;
  priority: Priority;
  stage: string;
  agingHrs: number;
  status: ApprovalStatus;
  refLabel: string;
  refNo: string;
  asset: string;
  requestType: string;
  location: string;
  requiredBy: string;
  cost: number;
  description: string;
  /** null: no due time */
  slaHrs: number | null;
  attachments: FileRef[];
  trail: TrailEntry[];
  // Of the server (api mode)
  /** Hours the current step has been waiting */
  stepHrs?: number;
  slaState?: string;
  approver?: string;
  taskId?: string | null;
  /** Whose approver the user stands in for */
  actingFor?: string | null;
  mine?: boolean;
  /** What the user may do now */
  can?: { approve: boolean; reject: boolean; back: boolean; resubmit: boolean };
}

export interface HistoryEntry {
  id: string;
  title: string;
  action: string;
  by: string;
  at: string;
  comment: string;
}

export interface Delegation {
  id: string;
  to: string;
  scope: string;
  from: string;
  until: string;
  reason: string;
  status: 'Active' | 'Scheduled' | 'Ended';
}

export const CURRENT_USER = 'Demo Admin';

/** KPI figures from the design that are not derivable from the list on screen */
export const APPROVAL_KPI_BASE = {
  approvedThisMonth: 126,
  rejectedThisMonth: 14,
  avgApprovalHrs: 6.5,
  slaCompliant: 96.2
};

export const MODULES = ['Maintenance', 'Financial', 'Inventory', 'Asset Lifecycle', 'Contract', 'Inspection', 'Assets', 'WIP / Operations', 'Vendor / AMC'];
export const PRIORITIES: Priority[] = ['High', 'Medium', 'Low'];
export const STATUSES: ApprovalStatus[] = ['Pending', 'Approved', 'Rejected', 'Sent Back'];

/** Who acts on each approval stage (Team Approvals tab) */
export const STAGE_APPROVERS: Record<string, string> = {
  'Manager Approval': 'Demo Admin',
  'Finance Approval': 'Isha Verma',
  'Store Approval': 'Vikram Joshi',
  'HOD Approval': 'Sanjay Patil',
  'Management Approval': 'Aarav Mehta',
  'QA Approval': 'Neha Joseph',
  'Compliance Approval': 'Neha Kulkarni'
};

function trail(requester: string, submitted: string, stage: string): TrailEntry[] {
  return [
    { label: 'Request Submitted', by: requester, time: submitted, state: 'done' },
    { label: 'System Validation', by: 'Workflow Engine', time: submitted, state: 'done' },
    { label: stage, by: STAGE_APPROVERS[stage] ?? 'Approver', time: '', state: 'current' },
    { label: 'Closed', by: '', time: '', state: 'todo' }
  ];
}

interface Seed {
  id: string; title: string; module: string; workflow: string; requester: string; submitted: string; priority: Priority; stage: string; agingHrs: number;
  refLabel: string; refNo: string; asset: string; requestType: string; location: string; requiredBy: string; cost: number; description: string;
}

/** The ten requests shown in the design (with full details) */
const DESIGN_ROWS: Seed[] = [
  { id: 'WF-000874', title: 'Maintenance Work Order Approval', module: 'Maintenance', workflow: 'Maintenance Approval', requester: 'Aarav Mehta S.', submitted: `${sampleDMY(0)} 10:24`, priority: 'High', stage: 'Manager Approval', agingHrs: 6,
    refLabel: 'Work Order No.', refNo: 'WO-2026-03421', asset: 'AST-0004 – HVAC Chiller 120 TR', requestType: 'Corrective Maintenance', location: 'Riverside Plant – Plant Room', requiredBy: `${sampleDMY(3)}`, cost: 12500, description: 'Replace condenser fan motor and perform system testing.' },
  { id: 'WF-000873', title: 'Asset Purchase (CAPEX) Approval', module: 'Financial', workflow: 'CAPEX Approval', requester: 'Isha Verma K.', submitted: `${sampleDMY(0)} 09:40`, priority: 'High', stage: 'Finance Approval', agingHrs: 7,
    refLabel: 'Purchase Request', refNo: 'PR-2026-00446', asset: 'New – Network Core Switch (2 Nos.)', requestType: 'Capital Expenditure', location: 'Tech Park Office – Server Room', requiredBy: `${sampleDMY(8)}`, cost: 86400, description: 'Purchase of two core switches to replace end-of-life network hardware.' },
  { id: 'WF-000872', title: 'Spare Parts Release Approval', module: 'Inventory', workflow: 'Inventory Release', requester: 'Kabir Shah K.', submitted: `${sampleDMY(0)} 09:15`, priority: 'Medium', stage: 'Store Approval', agingHrs: 5,
    refLabel: 'Issue Request', refNo: 'SP-000872', asset: 'AST-0006 – Air Handling Unit', requestType: 'Spare Parts Issue', location: 'Central Warehouse – Store', requiredBy: `${sampleDMY(1)}`, cost: 51700, description: 'Release filter kit and V-belts for AHU-03 preventive maintenance.' },
  { id: 'WF-000871', title: 'Asset Disposal Approval', module: 'Asset Lifecycle', workflow: 'Asset Disposal', requester: 'Neha Kulkarni A.', submitted: `${sampleDMY(-1)} 17:30`, priority: 'Medium', stage: 'HOD Approval', agingHrs: 12,
    refLabel: 'Disposal Request', refNo: 'DSP-2026-0112', asset: 'AST-0001 – Diesel Generator 250 kVA', requestType: 'Asset Disposal', location: 'Riverside Plant – Utility Yard', requiredBy: `${sampleDMY(13)}`, cost: 0, description: 'Dispose of generator beyond economical repair; scrap value to be recovered.' },
  { id: 'WF-000870', title: 'Contract / AMC Renewal Approval', module: 'Contract', workflow: 'Contract Renewal', requester: 'Rohan Desai', submitted: `${sampleDMY(-1)} 16:05`, priority: 'High', stage: 'Management Approval', agingHrs: 14,
    refLabel: 'Contract No.', refNo: 'CN-000233', asset: 'AMC – HVAC Systems', requestType: 'AMC Renewal', location: 'Riverside Plant', requiredBy: `${sampleDMY(4)}`, cost: 145000, description: 'Renew annual maintenance contract for HVAC systems for 2027.' },
  { id: 'WF-000869', title: 'Energy Cost Budget Approval', module: 'Financial', workflow: 'Budget Approval', requester: 'Vikram Joshi M.', submitted: `${sampleDMY(-1)} 15:20`, priority: 'Low', stage: 'Finance Approval', agingHrs: 16,
    refLabel: 'Budget Ref.', refNo: 'EN-2026-047', asset: 'Facility – Block A', requestType: 'Budget Revision', location: 'Riverside Plant', requiredBy: `${sampleDMY(18)}`, cost: 48000, description: 'Revise Q1 2027 energy budget based on updated tariff.' },
  { id: 'WF-000868', title: 'Calibration Schedule Approval', module: 'Inspection', workflow: 'Calibration Approval', requester: 'Linsa N.', submitted: `${sampleDMY(-1)} 14:10`, priority: 'Medium', stage: 'QA Approval', agingHrs: 18,
    refLabel: 'Schedule No.', refNo: 'CAL-000189', asset: 'Flow Meter – FM-12', requestType: 'Calibration Plan', location: 'Riverside Plant – Pump House', requiredBy: `${sampleDMY(6)}`, cost: 39600, description: 'Approve 2027 calibration schedule for flow and pressure instruments.' },
  { id: 'WF-000867', title: 'New Asset Registration Approval', module: 'Assets', workflow: 'Asset Registration', requester: 'Kabir Shah R.', submitted: `${sampleDMY(-1)} 11:50`, priority: 'Low', stage: 'Manager Approval', agingHrs: 20,
    refLabel: 'Asset No.', refNo: 'AST-0011', asset: 'AST-0011 – UPS 100 kVA', requestType: 'Asset Registration', location: 'Riverside Plant – Workshop', requiredBy: `${sampleDMY(7)}`, cost: 32000, description: 'Register newly received air compressor and attach warranty documents.' },
  { id: 'WF-000866', title: 'Project Work Order Approval', module: 'WIP / Operations', workflow: 'Project Approval', requester: 'Bharadwaj R.', submitted: `${sampleDMY(-2)} 17:30`, priority: 'High', stage: 'Management Approval', agingHrs: 30,
    refLabel: 'Work Order No.', refNo: 'WO-2026-03390', asset: 'Project – Car Park Lighting Upgrade', requestType: 'Project Work', location: 'Tech Park Office – Car Park', requiredBy: `${sampleDMY(5)}`, cost: 64000, description: 'LED retrofit of car park lighting including controls.' },
  { id: 'WF-000865', title: 'Vendor Onboarding Approval', module: 'Vendor / AMC', workflow: 'Vendor Onboarding', requester: 'Siraj I.', submitted: `${sampleDMY(-2)} 16:05`, priority: 'Medium', stage: 'Compliance Approval', agingHrs: 31,
    refLabel: 'Vendor No.', refNo: 'VEN-000112', asset: 'Service Vendor – CoolTech LLC', requestType: 'Vendor Onboarding', location: 'Central Warehouse – Procurement', requiredBy: `${sampleDMY(9)}`, cost: 0, description: 'Onboard CoolTech LLC as approved HVAC service vendor.' }
];

/** Older pending requests (pages 2 and 3): [title, module, workflow, requester, submitted, priority, stage, agingHrs] */
const OLDER: [string, string, string, string, string, Priority, string, number][] = [
  ['Preventive Plan Change Approval', 'Maintenance', 'Maintenance Approval', 'Aarav Mehta S.', `${sampleDMY(-2)} 11:20`, 'Medium', 'Manager Approval', 36],
  ['Budget Transfer Approval', 'Financial', 'Budget Approval', 'Vikram Joshi M.', `${sampleDMY(-2)} 10:05`, 'Low', 'Finance Approval', 37],
  ['Stock Write-off Approval', 'Inventory', 'Inventory Release', 'Kabir Shah K.', `${sampleDMY(-3)} 16:40`, 'High', 'Store Approval', 42],
  ['Asset Transfer Approval', 'Asset Lifecycle', 'Asset Disposal', 'Neha Kulkarni A.', `${sampleDMY(-3)} 15:10`, 'Medium', 'HOD Approval', 44],
  ['Lift AMC Renewal Approval', 'Contract', 'Contract Renewal', 'Rohan Desai', `${sampleDMY(-3)} 12:30`, 'High', 'Management Approval', 46],
  ['Inspection NCR Closure Approval', 'Inspection', 'Calibration Approval', 'Linsa N.', `${sampleDMY(-3)} 09:45`, 'Medium', 'QA Approval', 49],
  ['Fire Pump Overhaul Approval', 'Maintenance', 'Maintenance Approval', 'Bharadwaj R.', `${sampleDMY(-4)} 17:15`, 'High', 'Manager Approval', 54],
  ['Vehicle Registration Approval', 'Assets', 'Asset Registration', 'Kabir Shah R.', `${sampleDMY(-4)} 14:00`, 'Low', 'Manager Approval', 57],
  ['Petty Cash Replenishment', 'Financial', 'Budget Approval', 'Isha Verma K.', `${sampleDMY(-4)} 10:30`, 'Low', 'Finance Approval', 60],
  ['Cleaning Vendor Onboarding', 'Vendor / AMC', 'Vendor Onboarding', 'Siraj I.', `${sampleDMY(-5)} 16:20`, 'Medium', 'Compliance Approval', 66],
  ['Shutdown Work Permit Approval', 'WIP / Operations', 'Project Approval', 'Bharadwaj R.', `${sampleDMY(-5)} 13:10`, 'High', 'Management Approval', 69],
  ['Chiller Spare Purchase Approval', 'Financial', 'CAPEX Approval', 'Isha Verma K.', `${sampleDMY(-5)} 09:00`, 'Medium', 'Finance Approval', 74],
  ['Tool Crib Release Approval', 'Inventory', 'Inventory Release', 'Kabir Shah K.', `${sampleDMY(-6)} 15:35`, 'Low', 'Store Approval', 79],
  ['Generator Load Test Approval', 'Maintenance', 'Maintenance Approval', 'Aarav Mehta S.', `${sampleDMY(-6)} 11:15`, 'Medium', 'Manager Approval', 84],
  ['Pest Control Contract Approval', 'Contract', 'Contract Renewal', 'Rohan Desai', `${sampleDMY(-7)} 16:45`, 'Low', 'Management Approval', 90],
  ['Pressure Gauge Calibration', 'Inspection', 'Calibration Approval', 'Linsa N.', `${sampleDMY(-7)} 10:10`, 'Medium', 'QA Approval', 96],
  ['IT Asset Disposal Approval', 'Asset Lifecycle', 'Asset Disposal', 'Neha Kulkarni A.', `${sampleDMY(-8)} 14:30`, 'Low', 'HOD Approval', 114],
  ['Security Vendor Onboarding', 'Vendor / AMC', 'Vendor Onboarding', 'Siraj I.', `${sampleDMY(-8)} 09:50`, 'High', 'Compliance Approval', 120]
];

function toRequest(s: Seed): ApprovalRequest {
  return {
    ...s,
    no: s.id,
    status: 'Pending',
    slaHrs: s.priority === 'High' ? 24 : s.priority === 'Medium' ? 48 : 72,
    attachments: [`${s.refNo}-request.pdf`, 'Supporting-quotation.pdf'].map((name) => ({ id: name, name })),
    trail: trail(s.requester, s.submitted, s.stage)
  };
}

export function seedApprovals(): ApprovalRequest[] {
  const older: Seed[] = OLDER.map(([title, module, workflow, requester, submitted, priority, stage, agingHrs], i) => {
    const n = 864 - i;
    return {
      id: `WF-000${n}`, title, module, workflow, requester, submitted, priority, stage, agingHrs,
      refLabel: 'Request No.', refNo: `REQ-2026-0${n}`, asset: '—', requestType: workflow, location: 'Tech Park Office',
      requiredBy: `${sampleDMY(8)}`, cost: 0, description: `${title} raised by ${requester}.`
    };
  });
  return [...DESIGN_ROWS, ...older].map(toRequest);
}

export const SEED_HISTORY: HistoryEntry[] = mockOnly<HistoryEntry[]>(() => [
  { id: 'WF-000861', title: 'HVAC Filter Replacement Approval', action: 'Approved', by: 'Demo Admin', at: `${sampleDMY(-1)} 18:10`, comment: 'Approved as per PM plan.' },
  { id: 'WF-000858', title: 'Office Furniture Purchase', action: 'Rejected', by: 'Isha Verma', at: `${sampleDMY(-1)} 12:45`, comment: 'Not in current budget.' },
  { id: 'WF-000855', title: 'Water Tank Cleaning Work Order', action: 'Approved', by: 'Demo Admin', at: `${sampleDMY(-2)} 16:20`, comment: '' },
  { id: 'WF-000852', title: 'UPS Battery Replacement', action: 'Sent Back', by: 'Sanjay Patil', at: `${sampleDMY(-2)} 10:05`, comment: 'Attach vendor quotation.' },
  { id: 'WF-000849', title: 'Elevator Modernisation CAPEX', action: 'Approved', by: 'Aarav Mehta', at: `${sampleDMY(-3)} 15:40`, comment: 'Proceed with phase 1.' }
], []);

export const SEED_DELEGATIONS: Delegation[] = mockOnly<Delegation[]>(() => [
  { id: 'd1', to: 'Isha Verma', scope: 'Finance Approval', from: sampleDay(44), until: sampleDay(54), reason: 'Annual leave', status: 'Scheduled' },
  { id: 'd2', to: 'Sanjay Patil', scope: 'All Workflows', from: sampleDay(6), until: sampleDay(10), reason: 'Business travel', status: 'Ended' }
], []);

export const DELEGATES = ['Isha Verma', 'Sanjay Patil', 'Vikram Joshi', 'Neha Joseph', 'Neha Kulkarni', 'Aarav Mehta'];
