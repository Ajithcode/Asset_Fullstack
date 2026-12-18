export type LinkStatus = 'Active' | 'Inactive';

export interface BizRecord {
  id: string;
  name: string;
  module: string;
  category: string;
  location: string;
  /** Lucide icon key used for the record photo placeholder */
  icon: 'zap' | 'fan' | 'flame' | 'wrench' | 'user' | 'badge' | 'search';
}

export interface LinkedDoc {
  id: string;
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
}

export const MODULES: ModuleDef[] = [
  { name: 'Asset360 – Assets', noLabel: 'Asset No.', nameLabel: 'Asset Name', from: 'Assets' },
  { name: 'Maintenance – Work Orders', noLabel: 'Work Order No.', nameLabel: 'Title', from: 'Work Order' },
  { name: 'Inspection – Inspections', noLabel: 'Inspection No.', nameLabel: 'Title', from: 'Inspection' },
  { name: 'People360 – Employees', noLabel: 'Employee ID', nameLabel: 'Name', from: 'People360' },
  { name: 'People360 – Visitors', noLabel: 'Visitor ID', nameLabel: 'Name', from: 'People360' }
];

export const RECORDS: BizRecord[] = [
  { id: 'AST-000873', name: 'Generator', module: 'Asset360 – Assets', category: 'Power Equipment', location: 'Main Plant – Block A', icon: 'zap' },
  { id: 'AST-000412', name: 'Chiller Unit 02', module: 'Asset360 – Assets', category: 'HVAC', location: 'Main Plant – Roof', icon: 'fan' },
  { id: 'AST-001120', name: 'Fire Pump', module: 'Asset360 – Assets', category: 'Fire Safety', location: 'Utility Building', icon: 'flame' },
  { id: 'WO-10234', name: 'Generator PM Service', module: 'Maintenance – Work Orders', category: 'Preventive', location: 'Main Plant – Block A', icon: 'wrench' },
  { id: 'WO-10310', name: 'Chiller Compressor Repair', module: 'Maintenance – Work Orders', category: 'Corrective', location: 'Main Plant – Roof', icon: 'wrench' },
  { id: 'INS-00981', name: 'Fire Panel Inspection', module: 'Inspection – Inspections', category: 'Safety', location: 'Utility Building', icon: 'search' },
  { id: 'EMP-00218', name: 'Ananth Kumar', module: 'People360 – Employees', category: 'Engineering', location: 'Tech Park Office', icon: 'user' },
  { id: 'VIS-04512', name: 'Daniel Smith', module: 'People360 – Visitors', category: 'Contractor Visit', location: 'Main Gate', icon: 'badge' }
];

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
  l(1, 'AST-000873', 'Generator_Manual.pdf', 'Technical', 'v2.0', 'Assets', '20 Nov 2026 10:24', 'Ananth', '5.2 MB'),
  l(2, 'AST-000873', 'Warranty_Certificate.pdf', 'Warranty', 'v1.0', 'Assets', '20 Nov 2026 10:25', 'Ananth', '1.8 MB'),
  l(3, 'AST-000873', 'AMC_Agreement.pdf', 'Contract', 'v1.1', 'Maintenance', '15 Oct 2026 14:10', 'Vijith', '2.3 MB'),
  l(4, 'AST-000873', 'Installation_Report.pdf', 'Report', 'v1.0', 'Work Order', '12 Sep 2026 11:08', 'Syed Ali', '1.4 MB'),
  l(5, 'AST-000873', 'Calibration_Certificate.pdf', 'Compliance', 'v1.0', 'Inspection', '05 Sep 2026 09:40', 'Karima', '760 KB'),
  l(6, 'AST-000873', 'Asset_Photo.jpg', 'Image', 'v1.0', 'Assets', '01 Sep 2026 16:20', 'Ananth', '2.9 MB'),
  l(7, 'AST-000412', 'Chiller_Datasheet.pdf', 'Technical', 'v1.0', 'Assets', '16 Nov 2026 12:10', 'Karima', '2.4 MB'),
  l(8, 'AST-000412', 'Chiller_AMC_2026.pdf', 'Contract', 'v1.0', 'Maintenance', '02 Jan 2026 10:00', 'Vijith', '1.1 MB'),
  l(9, 'AST-001120', 'Fire_Pump_Test_Report.pdf', 'Report', 'v1.2', 'Inspection', '09 Nov 2026 14:45', 'Syed Ali', '1.2 MB'),
  l(10, 'WO-10234', 'WO-10234_Completion_Report.pdf', 'Report', 'v1.0', 'Work Order', '21 Nov 2026 17:05', 'Vijith', '1.7 MB'),
  l(11, 'WO-10234', 'Generator_Manual.pdf', 'Technical', 'v2.0', 'Assets', '21 Nov 2026 08:30', 'Ananth', '5.2 MB'),
  l(12, 'INS-00981', 'Fire_Panel_Inspection.pdf', 'Compliance', 'v1.0', 'Inspection', '09 Nov 2026 14:45', 'Syed Ali', '1.2 MB'),
  l(13, 'EMP-00218', 'Ananth_Offer_Letter.pdf', 'Contract', 'v1.0', 'People360', '03 Feb 2025 09:00', 'Admin', '320 KB'),
  l(14, 'VIS-04512', 'Visitor_NDA_Daniel_Smith.pdf', 'Contract', 'v1.0', 'People360', '25 Nov 2026 08:50', 'Karima', '180 KB')
];

export const SEED_EVENTS: LinkEvent[] = [
  { record: 'AST-000873', time: '20 Nov 2026 10:25', user: 'Ananth', action: 'Linked', document: 'Warranty_Certificate.pdf' },
  { record: 'AST-000873', time: '20 Nov 2026 10:24', user: 'Ananth', action: 'Version updated (v1.0 → v2.0)', document: 'Generator_Manual.pdf' },
  { record: 'AST-000873', time: '15 Oct 2026 14:10', user: 'Vijith', action: 'Linked', document: 'AMC_Agreement.pdf' },
  { record: 'AST-000873', time: '12 Sep 2026 11:08', user: 'Syed Ali', action: 'Linked', document: 'Installation_Report.pdf' },
  { record: 'AST-000873', time: '05 Sep 2026 09:40', user: 'Karima', action: 'Linked', document: 'Calibration_Certificate.pdf' },
  { record: 'AST-000873', time: '02 Sep 2026 12:00', user: 'Vijith', action: 'Unlinked', document: 'Old_Warranty_2023.pdf' },
  { record: 'AST-000873', time: '01 Sep 2026 16:20', user: 'Ananth', action: 'Linked', document: 'Asset_Photo.jpg' },
  { record: 'AST-000412', time: '16 Nov 2026 12:10', user: 'Karima', action: 'Linked', document: 'Chiller_Datasheet.pdf' },
  { record: 'WO-10234', time: '21 Nov 2026 17:05', user: 'Vijith', action: 'Linked', document: 'WO-10234_Completion_Report.pdf' }
];

export const RELATED: RelatedRecord[] = [
  { record: 'AST-000873', id: 'WO-10234', title: 'Generator PM Service', module: 'Maintenance', relation: 'Work order on asset', status: 'Completed' },
  { record: 'AST-000873', id: 'INS-00981', title: 'Fire Panel Inspection', module: 'Inspection', relation: 'Same location', status: 'Completed' },
  { record: 'AST-000873', id: 'PO-55120', title: 'Generator spare parts', module: 'Inventory', relation: 'Purchase order', status: 'In Progress' },
  { record: 'AST-000873', id: 'CTR-0091', title: 'Generator AMC 2026', module: 'Financial', relation: 'Service contract', status: 'Active' },
  { record: 'AST-000412', id: 'WO-10310', title: 'Chiller Compressor Repair', module: 'Maintenance', relation: 'Work order on asset', status: 'In Progress' },
  { record: 'WO-10234', id: 'AST-000873', title: 'Generator', module: 'Asset360', relation: 'Asset of work order', status: 'Active' },
  { record: 'WO-10234', id: 'EMP-00218', title: 'Ananth Kumar', module: 'People360', relation: 'Assigned technician', status: 'Active' },
  { record: 'WO-10310', id: 'AST-000412', title: 'Chiller Unit 02', module: 'Asset360', relation: 'Asset of work order', status: 'Active' },
  { record: 'INS-00981', id: 'AST-001120', title: 'Fire Pump', module: 'Asset360', relation: 'Inspected asset', status: 'Active' },
  { record: 'EMP-00218', id: 'WO-10234', title: 'Generator PM Service', module: 'Maintenance', relation: 'Assigned work order', status: 'Completed' },
  { record: 'VIS-04512', id: 'WO-10310', title: 'Chiller Compressor Repair', module: 'Maintenance', relation: 'Contractor visit for', status: 'In Progress' }
];

export const KPI_SEED = { linkedDocs: 48720, recordsLinked: 12840, modules: 12, compliance: 100 };

export interface LinkForm {
  module: string;
  record: string;
  files: { name: string; size: number }[];
  docType: string;
  tags: string[];
}

export const INITIAL_FORM: LinkForm = {
  module: 'Asset360 – Assets',
  record: 'AST-000873',
  files: [
    { name: 'Generator_Manual.pdf', size: Math.round(5.2 * 1024 * 1024) },
    { name: 'Warranty_Certificate.pdf', size: Math.round(1.8 * 1024 * 1024) }
  ],
  docType: 'Technical Document',
  tags: ['Manual', 'Warranty', 'Generator']
};

export const ROWS_PER_PAGE = [5, 10, 25];
