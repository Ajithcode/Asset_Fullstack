/** Work permits and their compliance evidence for WIP jobs. */
export type PermitStatus = 'Active' | 'In Progress' | 'Expiring Soon' | 'Expired' | 'Closed' | 'Draft';

export interface PermitCheck {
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
  name: string;
  size: string;
}

export interface Permit {
  id: string;
  title: string;
  type: string;
  category: string;
  job: string;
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
}
