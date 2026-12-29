/** Work permits and their compliance evidence for WIP jobs. */
/** Permit statuses from the API (Expiring Soon = Active and Valid To within 7 days). */
export type PermitStatus = 'Pending' | 'In Progress' | 'Active' | 'Expiring Soon' | 'Suspended' | 'Expired' | 'Closed' | 'Cancelled' | 'Draft';

export interface PermitCheck {
  /** Checklist sequence in the API */
  seq?: number;
  item: string;
  done: boolean;
}

export interface PermitApproval {
  step: string;
  by: string;
  at: string;
  /** Step finished (green tick) vs. current/pending */
  done: boolean;
}

export interface PermitDoc {
  id?: string;
  name: string;
  size: string;
}

export interface Permit {
  /** API record id (the permit no. is shown as `id`) */
  uid?: string;
  id: string;
  title: string;
  type: string;
  category: string;
  job: string;
  /** Job order id (for GET /api/wip-permits/jobs/{id}/check) */
  jobId?: string;
  jobTitle: string;
  location: string;
  /** Local date-time yyyy-MM-ddTHH:mm */
  validFrom: string;
  validTo: string;
  status: PermitStatus;
  owner: string;
  description: string;
  maxDuration: string;
  area: string;
  conditions: string[];
  checklist: PermitCheck[];
  approvals: PermitApproval[];
  assets: { code: string; name: string }[];
  docs: PermitDoc[];
  activity: { at: string; by: string; text: string }[];
  /** Compliance % calculated by the API */
  compliance?: number;
  /** Lifecycle actions the API allows now (edit, checklist, activate, suspend, resume, close, cancel, delete, review, approve) */
  allowed?: string[];
}
