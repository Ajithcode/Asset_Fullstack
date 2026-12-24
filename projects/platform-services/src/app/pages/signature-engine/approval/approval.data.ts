import { sampleDMY } from 'shared-ui';
import type { StampLook } from '../signature-common';
/** Approval page: approval requests and figures from the design */

export type ApprovalStatus = 'Approved' | 'Pending' | 'Rejected' | 'Sent Back' | 'Cancelled';

export interface ApprovalStep {
  label: string;
  by: string;
  at?: string;
  state: 'done' | 'current' | 'todo';
  note?: string;
}

export interface ApprovalRequest {
  id: string;
  /** Number shown, when the id is the server's */
  no?: string;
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
  /** Api mode: the stored file, its stamp and what the signed-in user may do */
  documentId?: string;
  file?: { name: string; size: number };
  look?: StampLook;
  stamped?: boolean;
  myTurn?: boolean;
  canResubmit?: boolean;
  requester?: string;
}

export const APPROVAL_FIGURES = { total: 1248, approved: 1082, rejected: 46, pending: 120, avgTime: '4.2 Hours' };

export const APPROVAL_MODULES = ['Maintenance', 'Inspection', 'Procurement', 'Asset360 – Asset', 'Inventory', 'Financial'];
export const APPROVAL_WORKFLOWS = ['Work Order Approval (L2)', 'Contract Approval & e-Sign', 'Inspection Sign-off (L1)', 'Procurement Approval (L3)'];
export const APPROVERS = ['Vikram Joshi', 'Kabir Shah', 'Demo Admin', 'Neha Kulkarni'];

const flow = (state: ApprovalStatus, approver: string, at: string, submittedAt = '20 Nov 10:24', reviewedAt = '20 Nov 12:10'): ApprovalStep[] => [
  { label: 'Submitted', by: 'Aarav Mehta', at: submittedAt, state: 'done' },
  { label: 'Reviewed', by: 'Vikram Joshi', at: reviewedAt, state: 'done' },
  state === 'Pending'
    ? { label: 'Approval', by: approver.split(' ')[0]!, state: 'current', note: 'Pending' }
    : { label: state === 'Rejected' ? 'Rejected' : 'Approval', by: approver.split(' ')[0]!, at, state: 'done' },
  { label: 'Completed', by: '', at: state === 'Pending' ? undefined : at, state: state === 'Pending' ? 'todo' : 'done' }
];

const req = (n: number, document: string, docTitle: string, module: string, status: ApprovalStatus, workflow = 'Work Order Approval (L2)', approver = 'Vikram Joshi', due = `${sampleDMY(-7)} 18:00`, stampAt = `${sampleDMY(-7)} 16:24`, pages = 5): ApprovalRequest => ({
  id: `APR-2026-0${n}`, document, docTitle, module, workflow, approver, due, pages, status, stampAt, steps: flow(status, approver, stampAt.replace(' 2026', ''))
});

export const APPROVAL_REQUESTS: ApprovalRequest[] = [
  req(456, 'AMC_Agreement.pdf', 'Annual Maintenance Contract', 'Maintenance', 'Approved', 'Contract Approval & e-Sign', 'Vikram Joshi', `${sampleDMY(-8)} 18:00`, `${sampleDMY(-8)} 15:02`, 12),
  req(457, 'Work_Order_0823.pdf', 'Work Order', 'Maintenance', 'Pending'),
  req(458, 'Inspection_Report.pdf', 'Inspection Report', 'Inspection', 'Approved', 'Inspection Sign-off (L1)', 'Kabir Shah', `${sampleDMY(-6)} 12:00`, `${sampleDMY(-6)} 10:45`, 4),
  req(459, 'Maintenance_Plan.pdf', 'Maintenance Plan 2027', 'Maintenance', 'Rejected', 'Work Order Approval (L2)', 'Vikram Joshi', `${sampleDMY(-5)} 17:00`, `${sampleDMY(-5)} 11:30`, 9),
  req(460, 'Supplier_Contract.pdf', 'Supplier Contract', 'Procurement', 'Pending', 'Procurement Approval (L3)', 'Demo Admin', `${sampleDMY(6)} 17:00`, `${sampleDMY(6)} 17:00`, 8),
  req(461, 'SLA_Agreement.pdf', 'Service Level Agreement', 'Maintenance', 'Approved', 'Contract Approval & e-Sign', 'Vikram Joshi', `${sampleDMY(-4)} 18:00`, `${sampleDMY(-4)} 09:40`, 6),
  req(462, 'Asset_Disposal_Form.pdf', 'Asset Disposal Form', 'Asset360 – Asset', 'Pending', 'Procurement Approval (L3)', 'Neha Kulkarni', `${sampleDMY(7)} 12:00`, `${sampleDMY(7)} 12:00`, 2),
  req(463, 'PO_2026_001873.pdf', 'Purchase Order', 'Procurement', 'Approved', 'Procurement Approval (L3)', 'Demo Admin', `${sampleDMY(-3)} 18:00`, `${sampleDMY(-3)} 14:12`, 3),
  req(464, 'Stock_Adjustment.pdf', 'Stock Adjustment', 'Inventory', 'Pending', 'Work Order Approval (L2)', 'Kabir Shah', `${sampleDMY(8)} 10:00`, `${sampleDMY(8)} 10:00`, 2),
  req(465, 'Invoice_INV_6402.pdf', 'Tax Invoice', 'Financial', 'Rejected', 'Procurement Approval (L3)', 'Vikram Joshi', `${sampleDMY(-2)} 18:00`, `${sampleDMY(-2)} 13:20`, 1),
  req(466, 'Permit_To_Work_0389.pdf', 'Permit to Work', 'Maintenance', 'Approved', 'Work Order Approval (L2)', 'Vikram Joshi', `${sampleDMY(-1)} 09:00`, `${sampleDMY(-1)} 08:31`, 2),
  req(467, 'Calibration_Cert_077.pdf', 'Calibration Certificate', 'Inspection', 'Pending', 'Inspection Sign-off (L1)', 'Kabir Shah', `${sampleDMY(5)} 16:00`, `${sampleDMY(5)} 16:00`, 3)
];
