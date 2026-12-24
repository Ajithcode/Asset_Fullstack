import { mockOnly, sampleDMY, sampleDay } from 'shared-ui';
export type VersionStatus = 'Approved' | 'Pending' | 'Draft' | 'Archived' | 'Rejected';

export interface VersionChanges {
  added: string[];
  removed: string[];
  modified: string[];
}

export interface DocVersion {
  v: string;
  createdOn: string;
  createdBy: string;
  summary: string;
  status: VersionStatus;
  /** Changes compared to the previous version */
  changes: VersionChanges;
  /** Api mode: its number, file, and decision (also when archived) */
  number?: number;
  file?: string;
  bytes?: number;
  approval?: string;
}

export interface VersionedDoc {
  id: string;
  name: string;
  path: string;
  size: string;
  pages: number;
  type: string;
  owner: string;
  /** ISO dates (yyyy-mm-dd) */
  effective: string;
  nextReview: string;
  status: 'Active' | 'Archived' | 'Draft';
  /** Api mode: number shown, decision on the current version, and metadata by field name */
  code?: string;
  approval?: string;
  meta?: Record<string, string>;
  description: string;
  current: string;
  /** Oldest first */
  versions: DocVersion[];
}

export const KPI_SEED = {
  totalDocs: 12680,
  docsWithVersions: 5432,
  totalVersions: 18740,
  latestUpdate: `Today, ${sampleDMY(-7)}`
};

/** Stand-in while there are no documents (api mode, nothing uploaded yet). */
export const NO_DOC: VersionedDoc = {
  id: '', name: '', path: '', size: '', pages: 0, type: '', owner: '', effective: '', nextReview: '',
  status: 'Active', description: '', current: '', versions: []
};

const none: VersionChanges = { added: [], removed: [], modified: [] };

export const SEED_DOCS: VersionedDoc[] = mockOnly<VersionedDoc[]>(() => [
  {
    id: 'DOC-000458', name: 'HR_Policy_v2.0.pdf', path: 'HR / Policies', size: '2.8 MB', pages: 12, type: 'Policy', owner: 'HR Department',
    effective: sampleDay(5), nextReview: sampleDay(370), status: 'Active', current: 'v2.0',
    description: 'Corporate HR policy covering attendance, leave, and access control.',
    versions: [
      { v: 'v1.0', createdOn: `${sampleDMY(-149)} 09:15`, createdBy: 'Admin', summary: 'Initial version.', status: 'Archived', changes: { added: ['Policy document created'], removed: [], modified: [] } },
      { v: 'v1.1', createdOn: `${sampleDMY(-107)} 16:40`, createdBy: 'Compliance', summary: 'Minor updates and formatting.', status: 'Approved',
        changes: { added: [], removed: [], modified: ['Document formatting', 'Section numbering'] } },
      { v: 'v1.2', createdOn: `${sampleDMY(-60)} 11:02`, createdBy: 'HR Manager', summary: 'Added remote work guidelines.', status: 'Approved',
        changes: { added: ['Section 4.4 Remote work guidelines'], removed: [], modified: ['Section 4 Working arrangements'] } },
      { v: 'v1.3', createdOn: `${sampleDMY(-43)} 14:18`, createdBy: 'HR Manager', summary: 'Revised attendance rules and grace period.', status: 'Approved',
        changes: { added: [], removed: [], modified: ['Section 2 Attendance rules', 'Section 3.1 Grace period'] } },
      { v: 'v2.0', createdOn: `${sampleDMY(-7)} 10:24`, createdBy: 'Admin', summary: 'Updated leave policy and approval workflow.', status: 'Approved',
        changes: {
          added: ['Section 4.3 Leave requests via self-service', 'Section 7 Approval workflow', 'Appendix C Leave entitlement matrix'],
          removed: ['Section 5.2 Paper leave forms'],
          modified: ['Section 2 Working hours', 'Section 3.1 Grace period', 'Section 4.1 Annual leave', 'Section 6 Access control', 'Appendix A Contacts']
        } }
    ]
  },
  {
    id: 'DOC-000457', name: 'Maintenance_SOP.docx', path: 'Organization Documents / SOPs', size: '1.4 MB', pages: 18, type: 'SOP', owner: 'Maintenance Department',
    effective: sampleDay(-26), nextReview: sampleDay(156), status: 'Active', current: 'v1.3',
    description: 'Standard operating procedure for planned and corrective maintenance work orders.',
    versions: [
      { v: 'v1.0', createdOn: `${sampleDMY(-262)} 10:00`, createdBy: 'Aarav Mehta', summary: 'Initial version.', status: 'Archived', changes: { added: ['SOP document created'], removed: [], modified: [] } },
      { v: 'v1.1', createdOn: `${sampleDMY(-189)} 15:20`, createdBy: 'Aarav Mehta', summary: 'Added permit-to-work step.', status: 'Approved',
        changes: { added: ['Step 4 Permit to work'], removed: [], modified: ['Step 3 Isolation'] } },
      { v: 'v1.2', createdOn: `${sampleDMY(-89)} 09:45`, createdBy: 'Isha Verma', summary: 'Updated spare parts request flow.', status: 'Approved',
        changes: { added: ['Step 6 Spare parts request'], removed: ['Step 6 Manual store slip'], modified: ['Step 7 Close-out'] } },
      { v: 'v1.3', createdOn: `${sampleDMY(-8)} 16:03`, createdBy: 'Aarav Mehta', summary: 'Aligned with new CMMS screens.', status: 'Approved',
        changes: { added: [], removed: [], modified: ['Screenshots', 'Step 2 Create work order', 'Step 8 Sign-off'] } }
    ]
  },
  {
    id: 'DOC-000455', name: 'Safety_Induction.pptx', path: 'People360 / Employees', size: '5.6 MB', pages: 34, type: 'Training', owner: 'HSE Department',
    effective: sampleDay(21), nextReview: sampleDay(202), status: 'Active', current: 'v3.0',
    description: 'Induction deck for new employees and contractors on site safety rules.',
    versions: [
      { v: 'v1.0', createdOn: `${sampleDMY(-660)} 11:00`, createdBy: 'Isha Verma', summary: 'Initial version.', status: 'Archived', changes: { added: ['Deck created'], removed: [], modified: [] } },
      { v: 'v2.0', createdOn: `${sampleDMY(-317)} 13:30`, createdBy: 'Isha Verma', summary: 'New evacuation routes and assembly points.', status: 'Archived',
        changes: { added: ['Slides 12-15 Evacuation routes'], removed: ['Slide 12 Old floor plan'], modified: ['Slide 3 Emergency contacts'] } },
      { v: 'v3.0', createdOn: `${sampleDMY(-10)} 15:40`, createdBy: 'Isha Verma', summary: 'Rebranded and added PPE quiz.', status: 'Approved',
        changes: { added: ['Slides 30-34 PPE quiz'], removed: [], modified: ['Template branding', 'Slide 8 PPE matrix'] } }
    ]
  }
], []);

export const VERSION_STATUSES: VersionStatus[] = ['Approved', 'Pending', 'Draft'];
export const EMPTY_CHANGES = none;

