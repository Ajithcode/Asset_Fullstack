import { mockOnly, sampleDMY } from 'shared-ui';
export type LinkStatus = 'Active' | 'Inactive' | 'Expired' | 'Archived' | 'Draft';

export interface BizRecord {
  id: string;
  /** Api mode: the number shown (the id is internal) */
  no?: string;
  name: string;
  module: string;
  category: string;
  location: string;
  /** Lucide icon key used for the record photo placeholder */
  icon: 'zap' | 'fan' | 'flame' | 'wrench' | 'user' | 'badge' | 'search';
}

export interface LinkedDoc {
  id: string;
  /** Api mode: the document (the id is the link's), its exact size, and whether the link is off */
  doc?: string;
  bytes?: number;
  off?: boolean;
  record: string;
  name: string;
  type: string;
  version: string;
  from: string;
  linkedOn: string;
  linkedBy: string;
  status: LinkStatus;
  size: string;
}

export interface LinkEvent {
  record: string;
  time: string;
  user: string;
  action: string;
  document: string;
}

export interface RelatedRecord {
  record: string;
  id: string;
  no?: string;
  /** Api mode: its module as chosen in the form */
  def?: string;
  title: string;
  module: string;
  relation: string;
  status: string;
}

export interface ModuleDef {
  name: string;
  /** Labels of the record header fields */
  noLabel: string;
  nameLabel: string;
  /** "Linked From" value for documents linked through this module */
  from: string;
  /** Api mode: what its records are kept under */
  module?: string;
  recordType?: string;
}

export const MODULES: ModuleDef[] = [
  { name: 'Asset360 – Assets', noLabel: 'Asset No.', nameLabel: 'Asset Name', from: 'Assets' },
  { name: 'Maintenance – Work Orders', noLabel: 'Work Order No.', nameLabel: 'Title', from: 'Work Order' },
  { name: 'Inspection – Inspections', noLabel: 'Inspection No.', nameLabel: 'Title', from: 'Inspection' },
  { name: 'People360 – Employees', noLabel: 'Employee ID', nameLabel: 'Name', from: 'People360' },
  { name: 'People360 – Visitors', noLabel: 'Visitor ID', nameLabel: 'Name', from: 'People360' }
];

export const RECORDS: BizRecord[] = mockOnly<BizRecord[]>(() => [
  { id: 'AST-0002', name: 'Generator', module: 'Asset360 – Assets', category: 'Power Equipment', location: 'Riverside Plant – Block A', icon: 'zap' },
  { id: 'AST-0012', name: 'Chiller Unit 02', module: 'Asset360 – Assets', category: 'HVAC', location: 'Riverside Plant – Roof', icon: 'fan' },
  { id: 'AST-0008', name: 'Fire Pump', module: 'Asset360 – Assets', category: 'Fire Safety', location: 'Utility Building', icon: 'flame' },
  { id: 'WO-10234', name: 'Generator PM Service', module: 'Maintenance – Work Orders', category: 'Preventive', location: 'Riverside Plant – Block A', icon: 'wrench' },
  { id: 'WO-10310', name: 'Chiller Compressor Repair', module: 'Maintenance – Work Orders', category: 'Corrective', location: 'Riverside Plant – Roof', icon: 'wrench' },
  { id: 'INS-00981', name: 'Fire Panel Inspection', module: 'Inspection – Inspections', category: 'Safety', location: 'Utility Building', icon: 'search' },
  { id: 'EMP-00218', name: 'Aarav Mehta Kumar', module: 'People360 – Employees', category: 'Engineering', location: 'Tech Park Office', icon: 'user' },
  { id: 'VIS-04512', name: 'Ananya Rao', module: 'People360 – Visitors', category: 'Contractor Visit', location: 'Main Gate', icon: 'badge' }
], []);

export const DOC_TYPES: { label: string; short: string }[] = [
  { label: 'Technical Document', short: 'Technical' },
  { label: 'Warranty Document', short: 'Warranty' },
  { label: 'Contract', short: 'Contract' },
  { label: 'Report', short: 'Report' },
  { label: 'Compliance Certificate', short: 'Compliance' },
  { label: 'Image / Photo', short: 'Image' }
];

/** Pill colour per document type */
export const TYPE_TONES: Record<string, string> = {
  Technical: 'purple', Warranty: 'sky', Contract: 'green', Report: 'green', Compliance: 'blue', Image: 'amber'
};

const l = (n: number, record: string, name: string, type: string, version: string, from: string, linkedOn: string, linkedBy: string, size: string): LinkedDoc =>
  ({ id: `LNK-${String(n).padStart(5, '0')}`, record, name, type, version, from, linkedOn, linkedBy, status: 'Active', size });

export const SEED_LINKS: LinkedDoc[] = [
  l(1, 'AST-0002', 'Generator_Manual.pdf', 'Technical', 'v2.0', 'Assets', `${sampleDMY(-7)} 10:24`, 'Aarav Mehta', '5.2 MB'),
  l(2, 'AST-0002', 'Warranty_Certificate.pdf', 'Warranty', 'v1.0', 'Assets', `${sampleDMY(-7)} 10:25`, 'Aarav Mehta', '1.8 MB'),
  l(3, 'AST-0002', 'AMC_Agreement.pdf', 'Contract', 'v1.1', 'Maintenance', `${sampleDMY(-43)} 14:10`, 'Isha Verma', '2.3 MB'),
  l(4, 'AST-0002', 'Installation_Report.pdf', 'Report', 'v1.0', 'Work Order', `${sampleDMY(-76)} 11:08`, 'Rohan Desai', '1.4 MB'),
  l(5, 'AST-0002', 'Calibration_Certificate.pdf', 'Compliance', 'v1.0', 'Inspection', `${sampleDMY(-83)} 09:40`, 'Ananya Rao', '760 KB'),
  l(6, 'AST-0002', 'Asset_Photo.jpg', 'Image', 'v1.0', 'Assets', `${sampleDMY(-87)} 16:20`, 'Aarav Mehta', '2.9 MB'),
  l(7, 'AST-0012', 'Chiller_Datasheet.pdf', 'Technical', 'v1.0', 'Assets', `${sampleDMY(-11)} 12:10`, 'Ananya Rao', '2.4 MB'),
  l(8, 'AST-0012', 'Chiller_AMC_2026.pdf', 'Contract', 'v1.0', 'Maintenance', `${sampleDMY(-329)} 10:00`, 'Isha Verma', '1.1 MB'),
  l(9, 'AST-0008', 'Fire_Pump_Test_Report.pdf', 'Report', 'v1.2', 'Inspection', `${sampleDMY(-18)} 14:45`, 'Rohan Desai', '1.2 MB'),
  l(10, 'WO-10234', 'WO-10234_Completion_Report.pdf', 'Report', 'v1.0', 'Work Order', `${sampleDMY(-6)} 17:05`, 'Isha Verma', '1.7 MB'),
  l(11, 'WO-10234', 'Generator_Manual.pdf', 'Technical', 'v2.0', 'Assets', `${sampleDMY(-6)} 08:30`, 'Aarav Mehta', '5.2 MB'),
  l(12, 'INS-00981', 'Fire_Panel_Inspection.pdf', 'Compliance', 'v1.0', 'Inspection', `${sampleDMY(-18)} 14:45`, 'Rohan Desai', '1.2 MB'),
  l(13, 'EMP-00218', 'Aarav Mehta_Offer_Letter.pdf', 'Contract', 'v1.0', 'People360', `${sampleDMY(-662)} 09:00`, 'Admin', '320 KB'),
  l(14, 'VIS-04512', 'Visitor_NDA_Daniel_Smith.pdf', 'Contract', 'v1.0', 'People360', `${sampleDMY(-2)} 08:50`, 'Ananya Rao', '180 KB')
];

export const SEED_EVENTS: LinkEvent[] = mockOnly<LinkEvent[]>(() => [
  { record: 'AST-0002', time: `${sampleDMY(-7)} 10:25`, user: 'Aarav Mehta', action: 'Linked', document: 'Warranty_Certificate.pdf' },
  { record: 'AST-0002', time: `${sampleDMY(-7)} 10:24`, user: 'Aarav Mehta', action: 'Version updated (v1.0 → v2.0)', document: 'Generator_Manual.pdf' },
  { record: 'AST-0002', time: `${sampleDMY(-43)} 14:10`, user: 'Isha Verma', action: 'Linked', document: 'AMC_Agreement.pdf' },
  { record: 'AST-0002', time: `${sampleDMY(-76)} 11:08`, user: 'Rohan Desai', action: 'Linked', document: 'Installation_Report.pdf' },
  { record: 'AST-0002', time: `${sampleDMY(-83)} 09:40`, user: 'Ananya Rao', action: 'Linked', document: 'Calibration_Certificate.pdf' },
  { record: 'AST-0002', time: `${sampleDMY(-86)} 12:00`, user: 'Isha Verma', action: 'Unlinked', document: 'Old_Warranty_2023.pdf' },
  { record: 'AST-0002', time: `${sampleDMY(-87)} 16:20`, user: 'Aarav Mehta', action: 'Linked', document: 'Asset_Photo.jpg' },
  { record: 'AST-0012', time: `${sampleDMY(-11)} 12:10`, user: 'Ananya Rao', action: 'Linked', document: 'Chiller_Datasheet.pdf' },
  { record: 'WO-10234', time: `${sampleDMY(-6)} 17:05`, user: 'Isha Verma', action: 'Linked', document: 'WO-10234_Completion_Report.pdf' }
], []);

export const RELATED: RelatedRecord[] = mockOnly<RelatedRecord[]>(() => [
  { record: 'AST-0002', id: 'WO-10234', title: 'Generator PM Service', module: 'Maintenance', relation: 'Work order on asset', status: 'Completed' },
  { record: 'AST-0002', id: 'INS-00981', title: 'Fire Panel Inspection', module: 'Inspection', relation: 'Same location', status: 'Completed' },
  { record: 'AST-0002', id: 'PO-55120', title: 'Generator spare parts', module: 'Inventory', relation: 'Purchase order', status: 'In Progress' },
  { record: 'AST-0002', id: 'CTR-0091', title: 'Generator AMC 2026', module: 'Financial', relation: 'Service contract', status: 'Active' },
  { record: 'AST-0012', id: 'WO-10310', title: 'Chiller Compressor Repair', module: 'Maintenance', relation: 'Work order on asset', status: 'In Progress' },
  { record: 'WO-10234', id: 'AST-0002', title: 'Generator', module: 'Asset360', relation: 'Asset of work order', status: 'Active' },
  { record: 'WO-10234', id: 'EMP-00218', title: 'Aarav Mehta Kumar', module: 'People360', relation: 'Assigned technician', status: 'Active' },
  { record: 'WO-10310', id: 'AST-0012', title: 'Chiller Unit 02', module: 'Asset360', relation: 'Asset of work order', status: 'Active' },
  { record: 'INS-00981', id: 'AST-0008', title: 'Fire Pump', module: 'Asset360', relation: 'Inspected asset', status: 'Active' },
  { record: 'EMP-00218', id: 'WO-10234', title: 'Generator PM Service', module: 'Maintenance', relation: 'Assigned work order', status: 'Completed' },
  { record: 'VIS-04512', id: 'WO-10310', title: 'Chiller Compressor Repair', module: 'Maintenance', relation: 'Contractor visit for', status: 'In Progress' }
], []);

export const KPI_SEED = { linkedDocs: 48720, recordsLinked: 12840, modules: 12, compliance: 100 };

export interface LinkForm {
  module: string;
  record: string;
  files: { name: string; size: number; file?: File }[];
  docType: string;
  tags: string[];
}

export const INITIAL_FORM: LinkForm = {
  module: 'Asset360 – Assets',
  record: 'AST-0002',
  files: [
    { name: 'Generator_Manual.pdf', size: Math.round(5.2 * 1024 * 1024) },
    { name: 'Warranty_Certificate.pdf', size: Math.round(1.8 * 1024 * 1024) }
  ],
  docType: 'Technical Document',
  tags: ['Manual', 'Warranty', 'Generator']
};

export const ROWS_PER_PAGE = [5, 10, 25];
