import { sampleDMY } from 'shared-ui';
export type DocStatus = 'Active' | 'Draft' | 'Archived';

export interface StoredDoc {
  id: string;
  name: string;
  size: string;
  version: string;
  tags: string[];
  uploadedBy: string;
  uploadedOn: string;
  status: DocStatus;
  /** Folder id from FOLDERS */
  folder: string;
  /** Api mode: number shown, folder path, type, exact size and date (for sorting), and records it is linked to */
  code?: string;
  folderPath?: string;
  docType?: string;
  bytes?: number;
  at?: string | null;
  links?: number;
}

export interface FolderNode {
  id: string;
  name: string;
  /** Count shown in the tree (documents in the whole repository) */
  count?: number;
  children?: FolderNode[];
  /** Api mode: documents can't be added to an inactive folder */
  inactive?: boolean;
}

export const FOLDERS: FolderNode[] = [
  {
    id: 'org', name: 'Organization Documents', children: [
      { id: 'policies', name: 'Policies', count: 24 },
      { id: 'sops', name: 'SOPs', count: 37 }
    ]
  },
  {
    id: 'a360', name: 'Asset360', children: [
      { id: 'assets', name: 'Assets', count: 1245 },
      { id: 'maintenance', name: 'Maintenance', count: 980 },
      { id: 'inspection', name: 'Inspection', count: 412 }
    ]
  },
  {
    id: 'p360', name: 'People360', children: [
      { id: 'employees', name: 'Employees', count: 2183 },
      { id: 'visitors', name: 'Visitors', count: 684 },
      { id: 'access', name: 'Access Control', count: 326 }
    ]
  },
  { id: 'projects', name: 'Projects', count: 182 },
  { id: 'compliance', name: 'Compliance & Certificates', count: 98 },
  { id: 'shared', name: 'Shared', count: 56 },
  { id: 'archive', name: 'Archive', count: 112 }
];

export const KPI_SEED = {
  totalDocs: 12680,
  storageUsedGb: 486,
  storageTotalGb: 2048,
  fileTypes: 18,
  totalVersions: 5432,
  activePolicies: 8
};

const d = (id: number, name: string, size: string, version: string, tags: string[], uploadedBy: string, uploadedOn: string, folder: string, status: DocStatus = 'Active'): StoredDoc =>
  ({ id: `DOC-${String(id).padStart(6, '0')}`, name, size, version, tags, uploadedBy, uploadedOn, status, folder });

/** First five rows are the design's; the rest fill the other pages and folders */
export const SEED_DOCS: StoredDoc[] = [
  d(458, 'HR_Policy_v2.0.pdf', '2.8 MB', 'v2.0', ['HR', 'Policy'], 'Admin', `${sampleDMY(-7)} 10:24`, 'policies'),
  d(457, 'Maintenance_SOP.docx', '1.4 MB', 'v1.3', ['Maintenance', 'SOP'], 'Aarav Mehta', `${sampleDMY(-8)} 16:03`, 'sops'),
  d(456, 'Asset_Register_Template.xlsx', '512 KB', 'v1.1', ['Asset', 'Template'], 'Ananya Rao', `${sampleDMY(-9)} 11:27`, 'policies'),
  d(455, 'Safety_Induction.pptx', '5.6 MB', 'v3.0', ['Safety', 'Training'], 'Isha Verma', `${sampleDMY(-10)} 15:40`, 'sops'),
  d(454, 'Compliance_Certificate.pdf', '1.9 MB', 'v1.0', ['Compliance', 'Certificate'], 'Rohan Desai', `${sampleDMY(-12)} 09:12`, 'policies'),
  d(453, 'Leave_Policy_2026.pdf', '1.1 MB', 'v1.2', ['HR', 'Policy'], 'Admin', `${sampleDMY(-13)} 13:05`, 'policies'),
  d(452, 'IT_Security_Policy.pdf', '2.2 MB', 'v2.1', ['IT', 'Policy'], 'Admin', `${sampleDMY(-14)} 10:40`, 'policies'),
  d(451, 'Chiller_Maintenance_SOP.docx', '980 KB', 'v1.0', ['Maintenance', 'SOP'], 'Aarav Mehta', `${sampleDMY(-15)} 09:15`, 'sops'),
  d(450, 'Procurement_Policy.pdf', '1.6 MB', 'v1.4', ['Finance', 'Policy'], 'Ananya Rao', `${sampleDMY(-16)} 14:22`, 'policies'),
  d(449, 'Fire_Safety_SOP.docx', '1.2 MB', 'v2.0', ['Safety', 'SOP'], 'Isha Verma', `${sampleDMY(-17)} 11:48`, 'sops'),
  d(448, 'Code_of_Conduct.pdf', '3.4 MB', 'v3.1', ['HR', 'Policy'], 'Admin', `${sampleDMY(-19)} 16:30`, 'policies'),
  d(447, 'Waste_Disposal_SOP.docx', '760 KB', 'v1.1', ['Environment', 'SOP'], 'Rohan Desai', `${sampleDMY(-20)} 10:02`, 'sops'),
  d(446, 'Travel_Expense_Policy.pdf', '890 KB', 'v1.0', ['Finance', 'Policy'], 'Ananya Rao', `${sampleDMY(-22)} 12:44`, 'policies', 'Draft'),
  d(445, 'Vendor_Onboarding_SOP.docx', '1.3 MB', 'v1.2', ['Procurement', 'SOP'], 'Aarav Mehta', `${sampleDMY(-23)} 09:37`, 'sops'),
  d(444, 'Data_Privacy_Policy.pdf', '2.0 MB', 'v2.2', ['IT', 'Policy'], 'Admin', `${sampleDMY(-25)} 15:10`, 'policies'),
  d(443, 'Generator_Startup_SOP.docx', '640 KB', 'v1.0', ['Maintenance', 'SOP'], 'Isha Verma', `${sampleDMY(-27)} 08:55`, 'sops'),
  d(442, 'Recruitment_Policy.pdf', '1.5 MB', 'v1.3', ['HR', 'Policy'], 'Admin', `${sampleDMY(-29)} 14:18`, 'policies'),
  d(441, 'Permit_to_Work_SOP.docx', '1.8 MB', 'v2.0', ['Safety', 'SOP'], 'Rohan Desai', `${sampleDMY(-31)} 10:26`, 'sops'),
  d(440, 'Asset_Disposal_Policy.pdf', '1.0 MB', 'v1.1', ['Asset', 'Policy'], 'Ananya Rao', `${sampleDMY(-34)} 11:33`, 'policies'),
  d(439, 'Spare_Parts_Issue_SOP.docx', '720 KB', 'v1.0', ['Inventory', 'SOP'], 'Aarav Mehta', `${sampleDMY(-36)} 13:09`, 'sops'),
  d(438, 'Remote_Work_Policy.pdf', '840 KB', 'v1.0', ['HR', 'Policy'], 'Admin', `${sampleDMY(-38)} 09:41`, 'policies', 'Draft'),
  d(437, 'Lockout_Tagout_SOP.docx', '1.1 MB', 'v1.4', ['Safety', 'SOP'], 'Isha Verma', `${sampleDMY(-41)} 16:12`, 'sops'),
  d(436, 'Anti_Bribery_Policy.pdf', '1.3 MB', 'v1.0', ['Compliance', 'Policy'], 'Rohan Desai', `${sampleDMY(-43)} 10:50`, 'policies'),
  d(435, 'Old_Leave_Policy_2024.pdf', '1.0 MB', 'v1.0', ['HR', 'Policy'], 'Admin', `${sampleDMY(-684)} 09:00`, 'policies', 'Archived'),
  d(434, 'AST-0002_Generator_Manual.pdf', '5.2 MB', 'v2.0', ['Asset', 'Manual'], 'Aarav Mehta', `${sampleDMY(-7)} 10:24`, 'assets'),
  d(433, 'Chiller_Datasheet.pdf', '2.4 MB', 'v1.0', ['Asset', 'Datasheet'], 'Ananya Rao', `${sampleDMY(-11)} 12:10`, 'assets'),
  d(432, 'WO-10234_Completion_Report.pdf', '1.7 MB', 'v1.0', ['Maintenance', 'Report'], 'Isha Verma', `${sampleDMY(-6)} 17:05`, 'maintenance'),
  d(431, 'PM_Schedule_Q4.xlsx', '430 KB', 'v1.2', ['Maintenance', 'Schedule'], 'Aarav Mehta', `${sampleDMY(-24)} 08:20`, 'maintenance'),
  d(430, 'Fire_Panel_Inspection.pdf', '1.2 MB', 'v1.0', ['Inspection', 'Safety'], 'Rohan Desai', `${sampleDMY(-18)} 14:45`, 'inspection'),
  d(429, 'Employee_Handbook.pdf', '4.6 MB', 'v4.0', ['HR', 'Handbook'], 'Admin', `${sampleDMY(-26)} 09:00`, 'employees'),
  d(428, 'Visitor_NDA_Template.docx', '210 KB', 'v1.1', ['Visitor', 'Template'], 'Ananya Rao', `${sampleDMY(-30)} 11:15`, 'visitors'),
  d(427, 'Access_Card_Register.xlsx', '380 KB', 'v2.3', ['Access', 'Register'], 'Isha Verma', `${sampleDMY(-2)} 10:05`, 'access'),
  d(426, 'Block_B_Fitout_Drawings.pdf', '18.4 MB', 'v1.0', ['Project', 'Drawing'], 'Rohan Desai', `${sampleDMY(-39)} 15:30`, 'projects'),
  d(425, 'Trade_License_2026.pdf', '900 KB', 'v1.0', ['Compliance', 'Certificate'], 'Admin', `${sampleDMY(-326)} 09:30`, 'compliance'),
  d(424, 'Team_Offsite_Photo.jpg', '3.1 MB', 'v1.0', ['Shared', 'Image'], 'Aarav Mehta', `${sampleDMY(-5)} 18:40`, 'shared'),
  d(423, 'Fire_Plan_2023.pdf', '2.0 MB', 'v1.0', ['Safety', 'Plan'], 'Rohan Desai', `${sampleDMY(-3)} 17:02`, 'archive', 'Archived')
];

export const ROWS_PER_PAGE = [5, 10, 25];
