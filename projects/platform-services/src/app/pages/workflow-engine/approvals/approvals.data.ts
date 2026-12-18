export type Priority = 'High' | 'Medium' | 'Low';
export type ApprovalStatus = 'Pending' | 'Approved' | 'Rejected' | 'Sent Back';

export interface TrailEntry {
  label: string;
  by: string;
  time: string;
  state: 'done' | 'current' | 'todo';
}

export interface ApprovalRequest {
  id: string;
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
  slaHrs: number;
  attachments: string[];
  trail: TrailEntry[];
}

export interface HistoryEntry {
  id: string;
  title: string;
  action: ApprovalStatus | 'Submitted';
  by: string;
  at: string;
  comment: string;
}

export interface Delegation {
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
  'Finance Approval': 'Divya Prakash',
  'Store Approval': 'Mohammed Faisal',
  'HOD Approval': 'Sanjay Menon',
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
  { id: 'WF-000874', title: 'Maintenance Work Order Approval', module: 'Maintenance', workflow: 'Maintenance Approval', requester: 'Ananth S.', submitted: '27 Nov 2026 10:24', priority: 'High', stage: 'Manager Approval', agingHrs: 6,
    refLabel: 'Work Order No.', refNo: 'WO-2026-03421', asset: 'AST-000245 – Chiller – 300 TR', requestType: 'Corrective Maintenance', location: 'Block A, Plant Room', requiredBy: '30 Nov 2026', cost: 12500, description: 'Replace condenser fan motor and perform system testing.' },
  { id: 'WF-000873', title: 'Asset Purchase (CAPEX) Approval', module: 'Financial', workflow: 'CAPEX Approval', requester: 'Vijith K.', submitted: '27 Nov 2026 09:40', priority: 'High', stage: 'Finance Approval', agingHrs: 7,
    refLabel: 'Purchase Request', refNo: 'PR-2026-00446', asset: 'New – Network Core Switch (2 Nos.)', requestType: 'Capital Expenditure', location: 'Data Centre, Level 2', requiredBy: '05 Dec 2026', cost: 86400, description: 'Purchase of two core switches to replace end-of-life network hardware.' },
  { id: 'WF-000872', title: 'Spare Parts Release Approval', module: 'Inventory', workflow: 'Inventory Release', requester: 'Mudassar K.', submitted: '27 Nov 2026 09:15', priority: 'Medium', stage: 'Store Approval', agingHrs: 5,
    refLabel: 'Issue Request', refNo: 'SP-000872', asset: 'AST-000318 – AHU Unit – 03', requestType: 'Spare Parts Issue', location: 'Central Store', requiredBy: '28 Nov 2026', cost: 2350, description: 'Release filter kit and V-belts for AHU-03 preventive maintenance.' },
  { id: 'WF-000871', title: 'Asset Disposal Approval', module: 'Asset Lifecycle', workflow: 'Asset Disposal', requester: 'Gaurang A.', submitted: '26 Nov 2026 17:30', priority: 'Medium', stage: 'HOD Approval', agingHrs: 12,
    refLabel: 'Disposal Request', refNo: 'DSP-2026-0112', asset: 'AST-000097 – Diesel Generator 250 kVA', requestType: 'Asset Disposal', location: 'Block C, Utility Yard', requiredBy: '10 Dec 2026', cost: 0, description: 'Dispose of generator beyond economical repair; scrap value to be recovered.' },
  { id: 'WF-000870', title: 'Contract / AMC Renewal Approval', module: 'Contract', workflow: 'Contract Renewal', requester: 'Syed Ali', submitted: '26 Nov 2026 16:05', priority: 'High', stage: 'Management Approval', agingHrs: 14,
    refLabel: 'Contract No.', refNo: 'CN-000233', asset: 'AMC – HVAC Systems', requestType: 'AMC Renewal', location: 'All Sites', requiredBy: '01 Dec 2026', cost: 145000, description: 'Renew annual maintenance contract for HVAC systems for 2027.' },
  { id: 'WF-000869', title: 'Energy Cost Budget Approval', module: 'Financial', workflow: 'Budget Approval', requester: 'Kamal M.', submitted: '26 Nov 2026 15:20', priority: 'Low', stage: 'Finance Approval', agingHrs: 16,
    refLabel: 'Budget Ref.', refNo: 'EN-2026-047', asset: 'Facility – Block A', requestType: 'Budget Revision', location: 'Block A', requiredBy: '15 Dec 2026', cost: 48000, description: 'Revise Q1 2027 energy budget based on updated tariff.' },
  { id: 'WF-000868', title: 'Calibration Schedule Approval', module: 'Inspection', workflow: 'Calibration Approval', requester: 'Linsa N.', submitted: '26 Nov 2026 14:10', priority: 'Medium', stage: 'QA Approval', agingHrs: 18,
    refLabel: 'Schedule No.', refNo: 'CAL-000189', asset: 'Flow Meter – FM-12', requestType: 'Calibration Plan', location: 'Pump House', requiredBy: '03 Dec 2026', cost: 1800, description: 'Approve 2027 calibration schedule for flow and pressure instruments.' },
  { id: 'WF-000867', title: 'New Asset Registration Approval', module: 'Assets', workflow: 'Asset Registration', requester: 'Prasad R.', submitted: '26 Nov 2026 11:50', priority: 'Low', stage: 'Manager Approval', agingHrs: 20,
    refLabel: 'Asset No.', refNo: 'AST-000927', asset: 'AST-000927 – Air Compressor', requestType: 'Asset Registration', location: 'Workshop', requiredBy: '04 Dec 2026', cost: 32000, description: 'Register newly received air compressor and attach warranty documents.' },
  { id: 'WF-000866', title: 'Project Work Order Approval', module: 'WIP / Operations', workflow: 'Project Approval', requester: 'Bharadwaj R.', submitted: '25 Nov 2026 17:30', priority: 'High', stage: 'Management Approval', agingHrs: 30,
    refLabel: 'Work Order No.', refNo: 'WO-2026-03390', asset: 'Project – Car Park Lighting Upgrade', requestType: 'Project Work', location: 'Car Park P2', requiredBy: '02 Dec 2026', cost: 64000, description: 'LED retrofit of car park lighting including controls.' },
  { id: 'WF-000865', title: 'Vendor Onboarding Approval', module: 'Vendor / AMC', workflow: 'Vendor Onboarding', requester: 'Siraj I.', submitted: '25 Nov 2026 16:05', priority: 'Medium', stage: 'Compliance Approval', agingHrs: 31,
    refLabel: 'Vendor No.', refNo: 'VEN-000112', asset: 'Service Vendor – CoolTech LLC', requestType: 'Vendor Onboarding', location: 'Procurement', requiredBy: '06 Dec 2026', cost: 0, description: 'Onboard CoolTech LLC as approved HVAC service vendor.' }
];

/** Older pending requests (pages 2 and 3): [title, module, workflow, requester, submitted, priority, stage, agingHrs] */
const OLDER: [string, string, string, string, string, Priority, string, number][] = [
  ['Preventive Plan Change Approval', 'Maintenance', 'Maintenance Approval', 'Ananth S.', '25 Nov 2026 11:20', 'Medium', 'Manager Approval', 36],
  ['Budget Transfer Approval', 'Financial', 'Budget Approval', 'Kamal M.', '25 Nov 2026 10:05', 'Low', 'Finance Approval', 37],
  ['Stock Write-off Approval', 'Inventory', 'Inventory Release', 'Mudassar K.', '24 Nov 2026 16:40', 'High', 'Store Approval', 42],
  ['Asset Transfer Approval', 'Asset Lifecycle', 'Asset Disposal', 'Gaurang A.', '24 Nov 2026 15:10', 'Medium', 'HOD Approval', 44],
  ['Lift AMC Renewal Approval', 'Contract', 'Contract Renewal', 'Syed Ali', '24 Nov 2026 12:30', 'High', 'Management Approval', 46],
  ['Inspection NCR Closure Approval', 'Inspection', 'Calibration Approval', 'Linsa N.', '24 Nov 2026 09:45', 'Medium', 'QA Approval', 49],
  ['Fire Pump Overhaul Approval', 'Maintenance', 'Maintenance Approval', 'Bharadwaj R.', '23 Nov 2026 17:15', 'High', 'Manager Approval', 54],
  ['Vehicle Registration Approval', 'Assets', 'Asset Registration', 'Prasad R.', '23 Nov 2026 14:00', 'Low', 'Manager Approval', 57],
  ['Petty Cash Replenishment', 'Financial', 'Budget Approval', 'Vijith K.', '23 Nov 2026 10:30', 'Low', 'Finance Approval', 60],
  ['Cleaning Vendor Onboarding', 'Vendor / AMC', 'Vendor Onboarding', 'Siraj I.', '22 Nov 2026 16:20', 'Medium', 'Compliance Approval', 66],
  ['Shutdown Work Permit Approval', 'WIP / Operations', 'Project Approval', 'Bharadwaj R.', '22 Nov 2026 13:10', 'High', 'Management Approval', 69],
  ['Chiller Spare Purchase Approval', 'Financial', 'CAPEX Approval', 'Vijith K.', '22 Nov 2026 09:00', 'Medium', 'Finance Approval', 74],
  ['Tool Crib Release Approval', 'Inventory', 'Inventory Release', 'Mudassar K.', '21 Nov 2026 15:35', 'Low', 'Store Approval', 79],
  ['Generator Load Test Approval', 'Maintenance', 'Maintenance Approval', 'Ananth S.', '21 Nov 2026 11:15', 'Medium', 'Manager Approval', 84],
  ['Pest Control Contract Approval', 'Contract', 'Contract Renewal', 'Syed Ali', '20 Nov 2026 16:45', 'Low', 'Management Approval', 90],
  ['Pressure Gauge Calibration', 'Inspection', 'Calibration Approval', 'Linsa N.', '20 Nov 2026 10:10', 'Medium', 'QA Approval', 96],
  ['IT Asset Disposal Approval', 'Asset Lifecycle', 'Asset Disposal', 'Gaurang A.', '19 Nov 2026 14:30', 'Low', 'HOD Approval', 114],
  ['Security Vendor Onboarding', 'Vendor / AMC', 'Vendor Onboarding', 'Siraj I.', '19 Nov 2026 09:50', 'High', 'Compliance Approval', 120]
];

function toRequest(s: Seed): ApprovalRequest {
  return {
    ...s,
    status: 'Pending',
    slaHrs: s.priority === 'High' ? 24 : s.priority === 'Medium' ? 48 : 72,
    attachments: [`${s.refNo}-request.pdf`, 'Supporting-quotation.pdf'],
    trail: trail(s.requester, s.submitted, s.stage)
  };
}

export function seedApprovals(): ApprovalRequest[] {
  const older: Seed[] = OLDER.map(([title, module, workflow, requester, submitted, priority, stage, agingHrs], i) => {
    const n = 864 - i;
    return {
      id: `WF-000${n}`, title, module, workflow, requester, submitted, priority, stage, agingHrs,
      refLabel: 'Request No.', refNo: `REQ-2026-0${n}`, asset: '—', requestType: workflow, location: 'Tech Park Office',
      requiredBy: '05 Dec 2026', cost: 0, description: `${title} raised by ${requester}.`
    };
  });
  return [...DESIGN_ROWS, ...older].map(toRequest);
}

export const SEED_HISTORY: HistoryEntry[] = [
  { id: 'WF-000861', title: 'HVAC Filter Replacement Approval', action: 'Approved', by: 'Demo Admin', at: '26 Nov 2026 18:10', comment: 'Approved as per PM plan.' },
  { id: 'WF-000858', title: 'Office Furniture Purchase', action: 'Rejected', by: 'Divya Prakash', at: '26 Nov 2026 12:45', comment: 'Not in current budget.' },
  { id: 'WF-000855', title: 'Water Tank Cleaning Work Order', action: 'Approved', by: 'Demo Admin', at: '25 Nov 2026 16:20', comment: '' },
  { id: 'WF-000852', title: 'UPS Battery Replacement', action: 'Sent Back', by: 'Sanjay Menon', at: '25 Nov 2026 10:05', comment: 'Attach vendor quotation.' },
  { id: 'WF-000849', title: 'Elevator Modernisation CAPEX', action: 'Approved', by: 'Aarav Mehta', at: '24 Nov 2026 15:40', comment: 'Proceed with phase 1.' }
];

export const SEED_DELEGATIONS: Delegation[] = [
  { to: 'Divya Prakash', scope: 'Finance Approval', from: '2026-12-10', until: '2026-12-20', reason: 'Annual leave', status: 'Scheduled' },
  { to: 'Sanjay Menon', scope: 'All Workflows', from: '2026-11-02', until: '2026-11-06', reason: 'Business travel', status: 'Ended' }
];

export const DELEGATES = ['Divya Prakash', 'Sanjay Menon', 'Mohammed Faisal', 'Neha Joseph', 'Neha Kulkarni', 'Aarav Mehta'];
