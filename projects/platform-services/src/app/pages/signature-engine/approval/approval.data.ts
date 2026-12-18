/** Approval page: approval requests and figures from the design */

export type ApprovalStatus = 'Approved' | 'Pending' | 'Rejected' | 'Sent Back';

export interface ApprovalStep {
  label: string;
  by: string;
  at?: string;
  state: 'done' | 'current' | 'todo';
  note?: string;
}

export interface ApprovalRequest {
  id: string;
  document: string;
  /** Heading on the document preview */
  docTitle: string;
  module: string;
  workflow: string;
  approver: string;
  due: string;
  pages: number;
  status: ApprovalStatus;
  /** When the decision stamp is (or would be) applied */
  stampAt: string;
  comment?: string;
  steps: ApprovalStep[];
}

export const APPROVAL_FIGURES = { total: 1248, approved: 1082, rejected: 46, pending: 120, avgTime: '4.2 Hours' };

export const APPROVAL_MODULES = ['Maintenance', 'Inspection', 'Procurement', 'Asset360 – Asset', 'Inventory', 'Financial'];
export const APPROVAL_WORKFLOWS = ['Work Order Approval (L2)', 'Contract Approval & e-Sign', 'Inspection Sign-off (L1)', 'Procurement Approval (L3)'];
export const APPROVERS = ['Vikram Joshi', 'Kamal Hassan', 'Demo Admin', 'Karima Krik'];

const flow = (state: ApprovalStatus, approver: string, at: string, submittedAt = '20 Nov 10:24', reviewedAt = '20 Nov 12:10'): ApprovalStep[] => [
  { label: 'Submitted', by: 'Ananth', at: submittedAt, state: 'done' },
  { label: 'Reviewed', by: 'Kamal', at: reviewedAt, state: 'done' },
  state === 'Pending'
    ? { label: 'Approval', by: approver.split(' ')[0]!, state: 'current', note: 'Pending' }
    : { label: state === 'Rejected' ? 'Rejected' : 'Approval', by: approver.split(' ')[0]!, at, state: 'done' },
  { label: 'Completed', by: '', at: state === 'Pending' ? undefined : at, state: state === 'Pending' ? 'todo' : 'done' }
];

const req = (n: number, document: string, docTitle: string, module: string, status: ApprovalStatus, workflow = 'Work Order Approval (L2)', approver = 'Vikram Joshi', due = '20 Nov 2026 18:00', stampAt = '20 Nov 2026 16:24', pages = 5): ApprovalRequest => ({
  id: `APR-2026-0${n}`, document, docTitle, module, workflow, approver, due, pages, status, stampAt, steps: flow(status, approver, stampAt.replace(' 2026', ''))
});

export const APPROVAL_REQUESTS: ApprovalRequest[] = [
  req(456, 'AMC_Agreement.pdf', 'Annual Maintenance Contract', 'Maintenance', 'Approved', 'Contract Approval & e-Sign', 'Vikram Joshi', '19 Nov 2026 18:00', '19 Nov 2026 15:02', 12),
  req(457, 'Work_Order_0823.pdf', 'Work Order', 'Maintenance', 'Pending'),
  req(458, 'Inspection_Report.pdf', 'Inspection Report', 'Inspection', 'Approved', 'Inspection Sign-off (L1)', 'Kamal Hassan', '21 Nov 2026 12:00', '21 Nov 2026 10:45', 4),
  req(459, 'Maintenance_Plan.pdf', 'Maintenance Plan 2027', 'Maintenance', 'Rejected', 'Work Order Approval (L2)', 'Vikram Joshi', '22 Nov 2026 17:00', '22 Nov 2026 11:30', 9),
  req(460, 'Supplier_Contract.pdf', 'Supplier Contract', 'Procurement', 'Pending', 'Procurement Approval (L3)', 'Demo Admin', '03 Dec 2026 17:00', '03 Dec 2026 17:00', 8),
  req(461, 'SLA_Agreement.pdf', 'Service Level Agreement', 'Maintenance', 'Approved', 'Contract Approval & e-Sign', 'Vikram Joshi', '23 Nov 2026 18:00', '23 Nov 2026 09:40', 6),
  req(462, 'Asset_Disposal_Form.pdf', 'Asset Disposal Form', 'Asset360 – Asset', 'Pending', 'Procurement Approval (L3)', 'Karima Krik', '04 Dec 2026 12:00', '04 Dec 2026 12:00', 2),
  req(463, 'PO_2026_001873.pdf', 'Purchase Order', 'Procurement', 'Approved', 'Procurement Approval (L3)', 'Demo Admin', '24 Nov 2026 18:00', '24 Nov 2026 14:12', 3),
  req(464, 'Stock_Adjustment.pdf', 'Stock Adjustment', 'Inventory', 'Pending', 'Work Order Approval (L2)', 'Kamal Hassan', '05 Dec 2026 10:00', '05 Dec 2026 10:00', 2),
  req(465, 'Invoice_INV_6402.pdf', 'Tax Invoice', 'Financial', 'Rejected', 'Procurement Approval (L3)', 'Vikram Joshi', '25 Nov 2026 18:00', '25 Nov 2026 13:20', 1),
  req(466, 'Permit_To_Work_0389.pdf', 'Permit to Work', 'Maintenance', 'Approved', 'Work Order Approval (L2)', 'Vikram Joshi', '26 Nov 2026 09:00', '26 Nov 2026 08:31', 2),
  req(467, 'Calibration_Cert_077.pdf', 'Calibration Certificate', 'Inspection', 'Pending', 'Inspection Sign-off (L1)', 'Kamal Hassan', '02 Dec 2026 16:00', '02 Dec 2026 16:00', 3)
];
