import { mockOnly, sampleDMY } from 'shared-ui';
/** Digital Signature page: envelope figures and signing requests from the design */

export type RequestStatus = 'Completed' | 'In Progress' | 'Draft' | 'Declined' | 'Cancelled';
export type SignerStatus = 'Signed' | 'Pending' | 'Declined';

export interface RequestSigner {
  name: string;
  role: string;
  email: string;
  status: SignerStatus;
  at?: string;
  /** The signed-in user can sign now (api mode) */
  myTurn?: boolean;
  reason?: string;
}

export interface AuditEntry {
  at: string;
  text: string;
  done?: boolean;
}

export interface SigningRequest {
  id: string;
  /** Number shown, when the id is the server's */
  no?: string;
  title: string;
  module: string;
  record: string;
  workflow: string;
  document: string;
  pages: number;
  status: RequestStatus;
  createdBy: string;
  createdOn: string;
  hash: string;
  signers: RequestSigner[];
  audit: AuditEntry[];
  /** Api mode: the stored file and what the signed-in user may do */
  documentId?: string;
  file?: { name: string; size: number };
  can?: { remind: boolean; cancel: boolean; send: boolean };
}

/** Headline figures; page counts move from these as requests change status */
export const ENVELOPE_FIGURES = { total: 3428, completed: 3102, inProgress: 246, declined: 32, avgDays: '2.4 Days' };

export const E_SIGNATURE = {
  type: 'Digital Signature (PKI)',
  provider: 'National PASS / Qualified e-Sign',
  method: 'OTP + Certificate',
  timestamp: 'RFC 3161 (Trusted Timestamp)',
  compliance: 'IT Act 2000, eIDAS Compliant'
};

export const SIGNING_MODULES = ['Maintenance', 'Asset360 – Asset', 'Procurement', 'Inspection', 'Inventory', 'People360 – People', 'Financial'];
export const SIGNING_WORKFLOW_NAMES = ['Contract Approval & e-Sign', 'Work Order Approval (L2)', 'Asset Handover', 'Supplier Onboarding'];

export const SIGNING_REQUESTS: SigningRequest[] = mockOnly<SigningRequest[]>(() => [
  {
    id: 'DSR-2026-00456', title: 'AMC Agreement – Generator', module: 'Maintenance', record: 'AST-0002 (Asset)', workflow: 'Contract Approval & e-Sign',
    document: 'Annual Maintenance Contract', pages: 12, status: 'Completed', createdBy: 'Aarav Mehta', createdOn: `${sampleDMY(-7)} 10:24`,
    hash: '9f3a7e1b4c5d2e8a0b6c4f7d1e2a9b3c5d8e6f0a1b2c3d4e5f6a7b8c9d0ea8f0',
    signers: [
      { name: 'Aarav Mehta Raj', role: 'Service Provider', email: 'ananth@example.com', status: 'Signed', at: `${sampleDMY(-7)} 14:06` },
      { name: 'Neha Kulkarni', role: 'Client', email: 'neha.kulkarni@client.example.com', status: 'Signed', at: `${sampleDMY(-7)} 14:18` }
    ],
    audit: [
      { at: `${sampleDMY(-7)} 10:24`, text: 'Document created by Aarav Mehta' },
      { at: `${sampleDMY(-7)} 10:25`, text: 'Sent for signing (2 signers)' },
      { at: `${sampleDMY(-7)} 14:06`, text: 'Signed by Aarav Mehta Raj' },
      { at: `${sampleDMY(-7)} 14:18`, text: 'Signed by Neha Kulkarni –', done: true }
    ]
  },
  {
    id: 'DSR-2026-00455', title: 'Supplier Contract – HVAC Spares', module: 'Procurement', record: 'PO-2026-001873 (Purchase Order)', workflow: 'Supplier Onboarding',
    document: 'Supplier Contract', pages: 8, status: 'In Progress', createdBy: 'Demo Admin', createdOn: `${sampleDMY(-1)} 09:12`,
    hash: '41c08d2e7f9a3b5c6d1e8f2a0b4c7d9e3f5a6b8c1d2e4f7a9b0c3d5e6f8a1b2c',
    signers: [
      { name: 'Sara Haddad', role: 'Supplier', email: 'sara@gulfsupplies.example.com', status: 'Signed', at: `${sampleDMY(-1)} 15:40` },
      { name: 'Vikram Joshi', role: 'Approver', email: 'vikram.joshi@example.com', status: 'Pending' }
    ],
    audit: [
      { at: `${sampleDMY(-1)} 09:12`, text: 'Document created by Demo Admin' },
      { at: `${sampleDMY(-1)} 09:15`, text: 'Sent for signing (2 signers)' },
      { at: `${sampleDMY(-1)} 15:40`, text: 'Signed by Sara Haddad' }
    ]
  },
  {
    id: 'DSR-2026-00454', title: 'Asset Handover – Chiller AST-0005', module: 'Asset360 – Asset', record: 'AST-0005 (Asset)', workflow: 'Asset Handover',
    document: 'Asset Handover Form', pages: 3, status: 'Declined', createdBy: 'Vikram Joshi', createdOn: `${sampleDMY(-3)} 11:02`,
    hash: '7be2f9c1d3a5e8b0c4d6f1a2e9b7c3d5f8a0b1c2d4e6f7a9b8c0d1e3f5a7b9c2',
    signers: [
      { name: 'Kabir Shah', role: 'Issuer', email: 'kabir.shah@example.com', status: 'Signed', at: `${sampleDMY(-3)} 11:30` },
      { name: 'Neha Kulkarni', role: 'Receiver', email: 'neha.kulkarni@client.example.com', status: 'Declined', at: `${sampleDMY(-3)} 16:05` }
    ],
    audit: [
      { at: `${sampleDMY(-3)} 11:02`, text: 'Document created by Vikram Joshi' },
      { at: `${sampleDMY(-3)} 11:30`, text: 'Signed by Kabir Shah' },
      { at: `${sampleDMY(-3)} 16:05`, text: 'Declined by Neha Kulkarni – serial number mismatch' }
    ]
  },
  {
    id: 'DSR-2026-00457', title: 'Work Order Completion – WO-S03-001245', module: 'Maintenance', record: 'WO-S03-001245 (Work Order)', workflow: 'Work Order Approval (L2)',
    document: 'Work Order Completion', pages: 2, status: 'Draft', createdBy: 'Demo Admin', createdOn: `${sampleDMY(0)} 17:20`,
    hash: 'c5d7e9f1a3b5c7d9e1f3a5b7c9d1e3f5a7b9c1d3e5f7a9b1c3d5e7f9a1b3c5d7',
    signers: [
      { name: 'Aarav Mehta Raj', role: 'Technician', email: 'ananth@example.com', status: 'Pending' },
      { name: 'Neha Kulkarni', role: 'Client', email: 'neha.kulkarni@client.example.com', status: 'Pending' }
    ],
    audit: [{ at: `${sampleDMY(0)} 17:20`, text: 'Document created by Demo Admin' }]
  }
], []);
