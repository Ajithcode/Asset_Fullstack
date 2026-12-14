import { Component, computed, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { McBreadcrumb } from '../mc-breadcrumb/mc-breadcrumb';

type Cat = 'Location & Tracking' | 'Movement & Security' | 'Assignment & Custody' | 'Usage & Availability';
type Fmt = 'PDF' | 'Excel' | 'CSV';
interface Report {
  id: string; name: string; icon: string; category: Cat; purpose: string; sources: string[];
  formats: Fmt[]; lastGenerated: string; schedule: string; preview: string;
}
interface Preview { cols: string[]; rows: string[][]; }

const CATS: Cat[] = ['Location & Tracking', 'Movement & Security', 'Assignment & Custody', 'Usage & Availability'];

const REPORTS: Report[] = [
  { id: 'RPT-MC-01', name: 'Current Asset Location', icon: '📍', category: 'Location & Tracking', purpose: 'Snapshot of where every asset is now, with location source, confidence and freshness.', sources: ['Assets', 'Location Service', 'Tracking & IoT'], formats: ['PDF', 'Excel', 'CSV'], lastGenerated: '20 Nov 2026, 07:00 AM', schedule: 'Daily · 07:00', preview: 'location' },
  { id: 'RPT-MC-02', name: 'Location History', icon: '🕘', category: 'Location & Tracking', purpose: 'Chronological location events per asset, including geofence entry/exit and data gaps.', sources: ['Location Service', 'Tracking & IoT'], formats: ['Excel', 'CSV'], lastGenerated: '19 Nov 2026, 06:00 PM', schedule: 'On demand', preview: 'history' },
  { id: 'RPT-MC-03', name: 'Location Dwell Time', icon: '⏳', category: 'Location & Tracking', purpose: 'Time spent by assets in each zone / location to spot bottlenecks and idle storage.', sources: ['Location Service', 'Tracking & IoT'], formats: ['PDF', 'Excel'], lastGenerated: '18 Nov 2026, 08:00 AM', schedule: 'Weekly · Mon 08:00', preview: 'dwell' },
  { id: 'RPT-MC-04', name: 'Location Reconciliation', icon: '⚖', category: 'Location & Tracking', purpose: 'Expected (assigned / authorized) vs actual observed location, with mismatch reasons.', sources: ['Assets', 'Location Service', 'Movement & Custody', 'Alerts & Notifications'], formats: ['PDF', 'Excel', 'CSV'], lastGenerated: '20 Nov 2026, 06:30 AM', schedule: 'Daily · 06:30', preview: 'recon' },
  { id: 'RPT-MC-05', name: 'Asset Movement', icon: '🚚', category: 'Movement & Security', purpose: 'Authorized movements (requests, dispatches, receipts) alongside observed movements.', sources: ['Movement & Custody', 'Tracking & IoT', 'Location Service'], formats: ['PDF', 'Excel', 'CSV'], lastGenerated: '20 Nov 2026, 08:00 AM', schedule: 'Daily · 08:00', preview: 'movement' },
  { id: 'RPT-MC-06', name: 'Unauthorized Movement', icon: '🚫', category: 'Movement & Security', purpose: 'Assets moved, exited a site or entered restricted zones without an authorizing record.', sources: ['Alerts & Notifications', 'Tracking & IoT', 'Movement & Custody'], formats: ['PDF', 'Excel'], lastGenerated: '20 Nov 2026, 09:00 AM', schedule: 'Daily · 09:00', preview: 'unauth' },
  { id: 'RPT-MC-07', name: 'Gate Pass', icon: '🎫', category: 'Movement & Security', purpose: 'Gate passes issued, exit / entry confirmations, RFID verification results and overdue returnables.', sources: ['Movement & Custody', 'Tracking & IoT', 'People360 Access Control'], formats: ['PDF', 'Excel', 'CSV'], lastGenerated: '19 Nov 2026, 05:00 PM', schedule: 'Weekly · Fri 17:00', preview: 'gate' },
  { id: 'RPT-MC-08', name: 'Assignment Register', icon: '🗂', category: 'Assignment & Custody', purpose: 'Organisational assignment of assets to departments, cost centres and locations.', sources: ['Assets', 'Movement & Custody', 'People360 HR'], formats: ['PDF', 'Excel', 'CSV'], lastGenerated: '01 Nov 2026, 07:00 AM', schedule: 'Monthly · 1st 07:00', preview: 'assign' },
  { id: 'RPT-MC-09', name: 'Ownership Register', icon: '🏢', category: 'Assignment & Custody', purpose: 'Legal / financial owner of each asset, ownership type and ownership changes.', sources: ['Assets', 'Finance', 'Movement & Custody'], formats: ['PDF', 'Excel'], lastGenerated: '01 Nov 2026, 07:00 AM', schedule: 'Monthly · 1st 07:00', preview: 'owner' },
  { id: 'RPT-MC-10', name: 'Custody Register', icon: '🤝', category: 'Assignment & Custody', purpose: 'Who physically holds each asset now, custody type, since when and expected return.', sources: ['Movement & Custody', 'People360 HR'], formats: ['PDF', 'Excel', 'CSV'], lastGenerated: '20 Nov 2026, 07:30 AM', schedule: 'Daily · 07:30', preview: 'custody' },
  { id: 'RPT-MC-11', name: 'Chain of Custody', icon: '🔗', category: 'Assignment & Custody', purpose: 'Complete handover ledger per asset: previous → new custodian, condition, evidence and acceptance.', sources: ['Movement & Custody', 'Assets'], formats: ['PDF'], lastGenerated: '17 Nov 2026, 03:12 PM', schedule: 'On demand', preview: 'chain' },
  { id: 'RPT-MC-12', name: 'Custodian Accountability', icon: '👤', category: 'Assignment & Custody', purpose: 'Assets under each custodian with value, overdue items and open exceptions.', sources: ['Movement & Custody', 'Assets', 'People360 HR', 'Alerts & Notifications'], formats: ['PDF', 'Excel'], lastGenerated: '15 Nov 2026, 08:00 AM', schedule: 'Weekly · Mon 08:00', preview: 'accountability' },
  { id: 'RPT-MC-13', name: 'Check-Out / Check-In', icon: '↔', category: 'Usage & Availability', purpose: 'All check-out and check-in transactions with purpose, condition out / in and duration.', sources: ['Check-Out', 'Assets'], formats: ['PDF', 'Excel', 'CSV'], lastGenerated: '20 Nov 2026, 06:00 AM', schedule: 'Daily · 06:00', preview: 'checkout' },
  { id: 'RPT-MC-14', name: 'Overdue Asset', icon: '⏰', category: 'Usage & Availability', purpose: 'Check-outs, custody and returnable gate passes past their expected return.', sources: ['Check-Out', 'Movement & Custody', 'Reservation'], formats: ['PDF', 'Excel', 'CSV'], lastGenerated: '20 Nov 2026, 09:00 AM', schedule: 'Daily · 09:00', preview: 'overdue' },
  { id: 'RPT-MC-15', name: 'Reservation', icon: '📅', category: 'Usage & Availability', purpose: 'Booking and usage history: reserved vs actually used hours, no-shows and cancellations.', sources: ['Reservation', 'Check-Out'], formats: ['PDF', 'Excel', 'CSV'], lastGenerated: '18 Nov 2026, 08:00 AM', schedule: 'Weekly · Mon 08:00', preview: 'reservation' },
  { id: 'RPT-MC-16', name: 'Asset Availability', icon: '✅', category: 'Usage & Availability', purpose: 'Availability status by asset with the blocking reason (in use, reserved, maintenance, missing).', sources: ['Availability Engine', 'Maintenance', 'Reservation', 'Check-Out'], formats: ['PDF', 'Excel'], lastGenerated: '20 Nov 2026, 07:00 AM', schedule: 'Daily · 07:00', preview: 'availability' },
  { id: 'RPT-MC-17', name: 'Asset Utilization', icon: '📊', category: 'Usage & Availability', purpose: 'Actual usage and idle time per asset from check-outs and motion / usage telemetry.', sources: ['Check-Out', 'Tracking & IoT', 'Assets'], formats: ['PDF', 'Excel', 'CSV'], lastGenerated: '01 Nov 2026, 07:00 AM', schedule: 'Monthly · 1st 07:00', preview: 'utilization' }
];

/** Sample preview rows per report kind (columns Site / Category / Custodian are used by the filters). */
const PREVIEWS: Record<string, Preview> = {
  location: { cols: ['Asset ID', 'Asset Name', 'Category', 'Site', 'Current Location', 'Source', 'Confidence', 'Last Seen', 'Custodian'], rows: [
    ['CNC-00123', 'CNC Machine', 'Production Equipment', 'Plant A', 'Shop Floor › Line-02', 'BLE', '94%', '20 Nov, 05:28 PM', 'Rohan Desai'],
    ['AST-0012', 'Forklift', 'Material Handling', 'Plant A', 'Warehouse B – Zone 03', 'GPS', '88%', '20 Nov, 05:27 PM', 'Vikram J.'],
    ['LAP-03211', 'Laptop', 'IT Equipment', 'HQ', 'Floor 16 › Workspace-1624', 'Wi-Fi', '76%', '20 Nov, 05:26 PM', 'Neha K.'],
    ['PMP-00211', 'Water Pump', 'Utility', 'Plant B', 'Utility Room', 'BLE', '91%', '20 Nov, 04:52 PM', 'Meera I.'],
    ['MON-07710', 'Monitor', 'IT Equipment', 'HQ', 'Floor 16 › IT Store', 'RFID', '60% (stale)', '16 Nov, 03:11 PM', '—'],
    ['GSE-00567', 'Baggage Tug (GSE)', 'GSE', 'Airport', 'GSE Yard Zone-A', 'GPS', '92%', '20 Nov, 02:32 PM', 'Kabir S.']] },
  history: { cols: ['Event Time', 'Asset ID', 'Event Type', 'From', 'To', 'Site', 'Source', 'Custodian'], rows: [
    ['20 Nov, 03:42 PM', 'AST-0012', 'Movement', 'Warehouse A', 'Warehouse B – Zone 03', 'Plant A', 'GPS', 'Vikram J.'],
    ['20 Nov, 02:05 PM', 'AST-0017', 'Geofence Entry', 'Assembly S3', 'Clean Room CR-1', 'Plant A', 'BLE AoA', 'Sanjay P.'],
    ['20 Nov, 12:18 PM', 'LAP-03211', 'Exit', 'Floor 16', 'Main Gate G1', 'HQ', 'RFID', 'Neha K.'],
    ['20 Nov, 08:12 AM', 'CNC-00123', 'Movement', 'Line-01', 'Line-02', 'Plant A', 'BLE', 'Rohan Desai'],
    ['19 Nov, 01:20 PM', 'MED-00118', 'Movement', 'OT-03', 'Ward 4B', 'Hospital', 'BLE', 'Dr. Reem']] },
  dwell: { cols: ['Location', 'Site', 'Category', 'Assets Seen', 'Avg Dwell', 'Max Dwell', 'Longest Asset'], rows: [
    ['Warehouse A', 'Plant A', 'Material Handling', '42', '6h 20m', '3d 4h', 'FL-00056'],
    ['Shop Floor › Line-02', 'Plant A', 'Production Equipment', '18', '2d 6h', '30d', 'CNC-00123'],
    ['IT Store', 'HQ', 'IT Equipment', '120', '5d 2h', '41d', 'MON-07710'],
    ['Utility Room', 'Plant B', 'Utility', '9', '3d', '12d', 'PMP-00211'],
    ['GSE Yard Zone-A', 'Airport', 'GSE', '27', '1h 50m', '9h', 'GSE-00567']] },
  recon: { cols: ['Asset ID', 'Asset Name', 'Site', 'Expected Location', 'Observed Location', 'Result', 'Reason', 'Custodian'], rows: [
    ['AST-0012', 'Forklift', 'Plant A', 'Warehouse A', 'Warehouse B – Zone 03', 'Mismatch', 'No authorized movement', 'Vikram J.'],
    ['CNC-00123', 'CNC Machine', 'Plant A', 'Line-01', 'Line-02', 'Mismatch', 'MR-2026-0118 not completed', 'Rohan Desai'],
    ['PMP-00211', 'Water Pump', 'Plant B', 'Utility Room', 'Utility Room', 'Matched', '—', 'Meera I.'],
    ['PRJ-00310', 'Projector', 'HQ', 'Meeting Room 1402', 'Not located', 'Missing', 'No signal since 02 Nov', '—'],
    ['RCK-00045', 'Server Rack', 'DC-01', 'Row-B Rack-12', 'Row-B Rack-12', 'Matched', '—', '—']] },
  movement: { cols: ['Reference', 'Asset ID', 'Type', 'From', 'To', 'Site', 'Authorized', 'Observed', 'Status'], rows: [
    ['MR-2026-0118', 'CNC-00123', 'Relocation', 'Line-01', 'Line-02', 'Plant A', 'Yes', 'Yes', 'In Progress'],
    ['DIS-000454', 'AST-0001', 'Transfer', 'Plant A', 'Plant B', 'Plant B', 'Yes', 'In transit', 'Delayed'],
    ['MR-2026-0116', 'TB-00992', 'Transfer', 'Plant A', 'Plant B', 'Plant A', 'Yes', 'Yes', 'Received (partial)'],
    ['—', 'AST-0012', 'Observed only', 'Warehouse A', 'Warehouse B', 'Plant A', 'No', 'Yes', 'Exception EXC-2026-0231'],
    ['MR-2026-0114', 'FL-00056', 'Deployment', 'Plant A', 'External site', 'Plant A', 'Yes', 'Yes', 'Completed']] },
  unauth: { cols: ['Exception ID', 'Asset ID', 'Type', 'Site', 'Expected', 'Observed', 'Detected', 'Custodian', 'Status'], rows: [
    ['EXC-2026-0231', 'AST-0012', 'Unauthorized Movement', 'Plant A', 'Warehouse A', 'Warehouse B – Zone 03', '20 Nov, 03:42 PM', 'Vikram J.', 'Detected'],
    ['EXC-2026-0230', 'AST-0017', 'Restricted Zone Entry', 'Plant A', 'Assembly S3', 'Clean Room CR-1', '20 Nov, 02:05 PM', 'Sanjay P.', 'Investigating'],
    ['EXC-2026-0229', 'LAP-03211', 'Unexpected Site Exit', 'HQ', 'Floor 16', 'Main Gate G1', '20 Nov, 12:18 PM', 'Neha K.', 'Assigned'],
    ['EXC-2026-0216', 'MED-00118', 'Unauthorized Movement', 'Hospital', 'OT-03', 'Ward 4B', '19 Nov, 01:20 PM', 'Dr. Reem', 'Verification']] },
  gate: { cols: ['Gate Pass', 'Type', 'Assets', 'Site', 'Valid Until', 'Exit', 'Entry', 'RFID Check', 'Status'], rows: [
    ['GP-2026-0087', 'Returnable', 'LAP-03211', 'HQ', '19 Nov, 06:00 PM', '20 Nov, 12:18 PM', '—', 'Matched', 'Expired'],
    ['GP-2026-0086', 'Non-returnable', 'PR-00119, PR-00120', 'HQ', '18 Nov, 06:00 PM', '18 Nov, 10:02 AM', 'n/a', 'Matched', 'Closed'],
    ['GP-2026-0085', 'Returnable', 'AST-0001', 'Plant A', '21 Nov, 06:00 PM', '19 Nov, 07:30 AM', '—', '1 extra tag', 'Out'],
    ['GP-2026-0084', 'Returnable', 'FL-00056', 'Plant A', '18 Nov, 06:00 PM', '17 Nov, 10:40 PM', '18 Nov, 04:10 AM', 'Matched', 'Returned']] },
  assign: { cols: ['Asset ID', 'Asset Name', 'Category', 'Assigned To', 'Cost Centre', 'Site', 'Assigned Location', 'Since'], rows: [
    ['AST-0012', 'Forklift', 'Material Handling', 'Operations Department', 'CC-OPS-110', 'Plant A', 'Warehouse A', '12 Mar 2025'],
    ['LT-00341', 'Laptop', 'IT Equipment', 'IT Department', 'CC-IT-200', 'HQ', 'IT Department', '10 Oct 2026'],
    ['MED-00118', 'Medical Cart', 'Healthcare Equipment', 'Surgery', 'CC-MED-410', 'Hospital', 'OT Block OT-03', '02 Feb 2026'],
    ['PMP-00211', 'Water Pump', 'Utility', 'Utilities', 'CC-UTL-150', 'Plant B', 'Utility Room', '20 Jun 2024']] },
  owner: { cols: ['Asset ID', 'Asset Name', 'Category', 'Owner', 'Ownership Type', 'Site', 'Acquired', 'Book Value (INR)'], rows: [
    ['CNC-00123', 'CNC Machine', 'Production Equipment', 'Demo Manufacturing Co.', 'Owned', 'Plant A', '14 Jan 2023', '412,500'],
    ['AST-0012', 'Forklift', 'Material Handling', 'Northwind Leasing', 'Leased', 'Plant A', '12 Mar 2025', '—'],
    ['GSE-00567', 'Baggage Tug (GSE)', 'GSE', 'Airport Services Co.', 'Owned', 'Airport', '05 Aug 2022', '96,200'],
    ['RCK-00045', 'Server Rack', 'IT Infrastructure', 'Demo Manufacturing Co.', 'Owned', 'DC-01', '30 Sep 2021', '18,700']] },
  custody: { cols: ['Custody Txn', 'Asset ID', 'Asset Name', 'Category', 'Custodian', 'Custody Type', 'Site', 'Since', 'Expected Until'], rows: [
    ['CT-2026-01452', 'LT-00341', 'Laptop', 'IT Equipment', 'Rohan Desai', 'Temporary', 'HQ', '10 Oct 2026', '20 Nov 2026'],
    ['CT-2026-01431', 'FL-00056', 'Forklift', 'Material Handling', 'Neha K.', 'Permanent', 'Plant A', '08 Oct 2026', '—'],
    ['CT-2026-01418', 'PR-00218', 'Printer', 'Office Equipment', 'Vikram J.', 'Temporary', 'HQ', '05 Oct 2026', '19 Nov 2026'],
    ['CT-2026-01503', 'TL-00127', 'Tool Kit (Heavy Duty)', 'Tools', 'Sanjay P.', 'Temporary', 'Plant A', '28 Sep 2026', '18 Nov 2026'],
    ['CT-2026-01497', 'AST-0001', 'Generator', 'Power Equipment', 'Northwind Logistics (Transit)', 'Transit', 'Plant A', '19 Nov 2026', '21 Nov 2026'],
    ['CT-2026-01340', 'DR-00412', 'Drill', 'Tools', 'Kabir S.', 'Temporary', 'Plant B', '12 Sep 2026', '15 Nov 2026']] },
  chain: { cols: ['Asset ID', 'Handover Date', 'Previous Custodian', 'New Custodian', 'Site', 'Reason', 'Condition', 'Evidence', 'Acceptance'], rows: [
    ['FL-00056', '08 Oct 2026, 10:15 AM', 'Sanjay P.', 'Neha K.', 'Plant A', 'Team reassignment', 'Good', 'Signatures + 4 photos', 'Accepted'],
    ['PR-00218', '05 Oct 2026, 02:30 PM', 'Meera I.', 'Vikram J.', 'HQ', 'Cover during leave', 'Fair', 'Signatures + 1 photo', 'Accepted'],
    ['PR-00218', '02 Oct 2026, 09:10 AM', 'Facilities Store', 'Meera I.', 'HQ', 'Issue', 'Good', 'Signatures', 'Accepted'],
    ['TL-00127', '19 Nov 2026, 03:20 PM', 'Sanjay P.', 'Neha K.', 'Plant A', 'Shift change', 'Good', 'Sender signature + 1 photo', 'Pending']] },
  accountability: { cols: ['Custodian', 'Department', 'Site', 'Assets Held', 'Value (INR)', 'Overdue', 'Pending Handovers', 'Open Exceptions'], rows: [
    ['Rohan Desai', 'IT Department', 'HQ', '6', '48,300', '1', '0', '2'],
    ['Neha K.', 'Warehouse', 'Plant A', '11', '262,000', '0', '1', '1'],
    ['Vikram J.', 'Admin', 'HQ', '4', '12,900', '1', '0', '3'],
    ['Sanjay P.', 'Maintenance', 'Plant A', '9', '31,450', '1', '1', '1'],
    ['Meera I.', 'Maintenance', 'Plant B', '7', '58,600', '0', '1', '3'],
    ['Kabir S.', 'Utilities', 'Plant B', '5', '22,100', '1', '0', '2']] },
  checkout: { cols: ['Reference', 'Asset ID', 'Asset Name', 'Category', 'Custodian', 'Site', 'Checked Out', 'Checked In', 'Condition Out / In'], rows: [
    ['CO-2026-0456', 'GSE-00567', 'Baggage Tug (GSE)', 'GSE', 'Kabir S.', 'Airport', '19 Nov, 08:30 AM', '—', 'Good / —'],
    ['CO-2026-0455', 'CAM-00088', 'Thermal Camera', 'Test & Measurement', 'Meera I.', 'Plant B', '20 Nov, 09:15 AM', '—', 'Good / —'],
    ['CO-2026-0454', 'PR-00218', 'Printer', 'Office Equipment', 'Vikram J.', 'HQ', '16 Nov, 09:00 AM', '18 Nov, 04:05 PM', 'Good / Damaged'],
    ['CO-2026-0453', 'LT-00341', 'Laptop', 'IT Equipment', 'Rohan Desai', 'HQ', '10 Nov, 09:30 AM', '—', 'Good / —'],
    ['CO-2026-0451', 'DR-00412', 'Drill', 'Tools', 'Kabir S.', 'Plant B', '12 Sep, 08:00 AM', '—', 'Good / —']] },
  overdue: { cols: ['Reference', 'Asset ID', 'Asset Name', 'Custodian', 'Site', 'Expected Return', 'Days Overdue', 'Source'], rows: [
    ['CO-2026-0451', 'DR-00412', 'Drill', 'Kabir S.', 'Plant B', '15 Nov 2026', '5', 'Check-Out'],
    ['CT-2026-01503', 'TL-00127', 'Tool Kit (Heavy Duty)', 'Sanjay P.', 'Plant A', '18 Nov 2026', '2', 'Custody'],
    ['CT-2026-01418', 'PR-00218', 'Printer', 'Vikram J.', 'HQ', '19 Nov 2026', '1', 'Custody'],
    ['GP-2026-0087', 'LAP-03211', 'Laptop', 'Neha K.', 'HQ', '19 Nov 2026', '1', 'Gate Pass']] },
  reservation: { cols: ['Reservation', 'Asset ID', 'Asset Name', 'Requested By', 'Site', 'Booked Slot', 'Reserved Hrs', 'Used Hrs', 'Outcome'], rows: [
    ['RV-2026-0145', 'LT-00341', 'Laptop (ThinkPad T14)', 'Neha K.', 'HQ', '19 Nov, 08:30–17:30', '9.0', '8.5', 'Used'],
    ['RV-2026-0146', 'PR-00218', 'Projector (HP M506)', 'Rohan Desai', 'HQ', '20 Nov, 09:00–17:00', '8.0', '6.0', 'Alternative asset'],
    ['RV-2026-0144', 'CM-00125', 'Camera (4K)', 'Rohan Desai', 'Plant A', '19 Nov, 10:00–16:00', '6.0', '0.0', 'No-show'],
    ['RV-2026-0147', 'AV-00056', 'AV System', 'Meera I.', 'HQ', '21 Nov, 08:00–13:00', '5.0', '—', 'Upcoming']] },
  availability: { cols: ['Asset ID', 'Asset Name', 'Category', 'Site', 'Availability', 'Blocking Reason', 'Available From'], rows: [
    ['AST-0012', 'Forklift', 'Material Handling', 'Plant A', 'Unavailable', 'Location exception EXC-2026-0231', '—'],
    ['CAM-00088', 'Thermal Camera', 'Test & Measurement', 'Plant B', 'Unavailable', 'Maintenance WO-2026-0871', '22 Nov 2026'],
    ['AV-00056', 'AV System', 'AV Equipment', 'HQ', 'Reserved', 'RV-2026-0147', '21 Nov, 01:00 PM'],
    ['TB-00992', 'Tool Box', 'Tools', 'Plant A', 'Available', '—', 'Now'],
    ['PRJ-00310', 'Projector', 'IT Equipment', 'HQ', 'Unavailable', 'Missing (EXC-2026-0222)', '—']] },
  utilization: { cols: ['Asset ID', 'Asset Name', 'Category', 'Site', 'Available Hrs', 'In Use Hrs', 'Idle Hrs', 'Utilization'], rows: [
    ['AST-0012', 'Forklift', 'Material Handling', 'Plant A', '208', '164', '44', '79%'],
    ['CNC-00123', 'CNC Machine', 'Production Equipment', 'Plant A', '416', '371', '45', '89%'],
    ['LT-00341', 'Laptop', 'IT Equipment', 'HQ', '176', '142', '34', '81%'],
    ['CM-00125', 'Camera (4K)', 'AV Equipment', 'Plant A', '176', '22', '154', '13%'],
    ['GSE-00567', 'Baggage Tug (GSE)', 'GSE', 'Airport', '480', '298', '182', '62%']] }
};

@Component({
  selector: 'app-mc-reports',
  standalone: true,
  imports: [McBreadcrumb, FormsModule],
  templateUrl: './mc-reports.html',
  styleUrls: ['../mc-shared.css', './mc-reports.css']
})
export class McReports {
  readonly reports = signal<Report[]>(REPORTS);
  readonly sites = ['Plant A', 'Plant B', 'HQ', 'Airport', 'Hospital', 'DC-01'];
  readonly assetCats = ['IT Equipment', 'Material Handling', 'Production Equipment', 'Tools', 'Utility', 'GSE', 'Healthcare Equipment', 'Office Equipment'];
  readonly custodians = ['Rohan Desai', 'Neha K.', 'Vikram J.', 'Sanjay P.', 'Meera I.', 'Kabir S.', 'Dr. Reem'];
  readonly allFormats: Fmt[] = ['PDF', 'Excel', 'CSV'];

  q = signal(''); catF = signal<Cat | ''>(''); selectedId = signal('RPT-MC-01'); toast = signal('');
  from = signal('2026-11-01'); to = signal('2026-11-20'); site = signal(''); assetCat = signal(''); custodian = signal('');
  /** Report id whose preview is shown (set by Run). */
  ranId = signal(''); ranAt = signal('');
  schedOpen = signal(false);
  sFreq = signal('Daily'); sTime = signal('07:00'); sDay = signal('Mon'); sFormat = signal<Fmt>('PDF'); sTo = signal('asset.control@dcs.ae');

  readonly groups = computed(() => {
    const q = this.q().trim().toLowerCase(), c = this.catF();
    const list = this.reports().filter((r) => (!c || r.category === c) && (!q || [r.name, r.purpose, r.category, ...r.sources].some((v) => v.toLowerCase().includes(q))));
    return CATS.map((cat) => ({ cat, items: list.filter((r) => r.category === cat) })).filter((g) => g.items.length);
  });
  readonly cats = CATS;
  readonly catCount = (c: Cat): number => this.reports().filter((r) => r.category === c).length;
  readonly kpis = computed(() => {
    const r = this.reports();
    return [
      { label: 'Reports in Catalogue', value: String(r.length), tone: 'purple' },
      { label: 'Scheduled', value: String(r.filter((x) => x.schedule !== 'On demand').length), tone: 'green' },
      { label: 'On Demand', value: String(r.filter((x) => x.schedule === 'On demand').length), tone: 'blue' },
      { label: 'Generated Today (20 Nov)', value: String(r.filter((x) => x.lastGenerated.startsWith('20 Nov')).length), tone: 'amber' },
      { label: 'Categories', value: String(CATS.length), tone: 'lilac' }
    ];
  });

  readonly sel = computed(() => this.reports().find((r) => r.id === this.selectedId()) ?? this.reports()[0]);
  /** Preview of the last run, with Site / Category / Custodian filters applied where the report has such a column. */
  readonly preview = computed<Preview | null>(() => {
    const r = this.sel();
    if (this.ranId() !== r.id) return null;
    const p = PREVIEWS[r.preview] ?? this.generic(r);
    const filt: [string[], string][] = [[['Site'], this.site()], [['Category'], this.assetCat()], [['Custodian', 'Requested By', 'New Custodian'], this.custodian()]];
    const rows = p.rows.filter((row) => filt.every(([names, v]) => {
      if (!v) return true;
      const i = p.cols.findIndex((c) => names.includes(c));
      return i < 0 || row[i] === v;
    }));
    return { cols: p.cols, rows };
  });
  readonly applicable = computed(() => {
    const p = PREVIEWS[this.sel().preview];
    const cols = p ? p.cols : [];
    return { site: cols.includes('Site'), cat: cols.includes('Category'), cust: cols.some((c) => ['Custodian', 'Requested By', 'New Custodian'].includes(c)) };
  });

  pick(id: string): void { this.selectedId.set(id); }
  run(): void {
    const r = this.sel(), now = this.stamp();
    this.ranId.set(r.id); this.ranAt.set(now);
    this.reports.update((l) => l.map((x) => (x.id === r.id ? { ...x, lastGenerated: now } : x)));
    this.flash(`${r.name} report generated by the central reporting engine.`);
  }
  exportAs(f: Fmt): void {
    const r = this.sel();
    if (!r.formats.includes(f)) { this.flash(`${f} is not enabled for ${r.name}.`); return; }
    this.flash(`Export queued: ${r.name} (${this.from()} → ${this.to()}) as ${f}. You will be notified when it is ready.`);
  }
  openSchedule(): void { this.sFormat.set(this.sel().formats[0]); this.schedOpen.set(true); }
  saveSchedule(): void {
    const r = this.sel(), when = this.sFreq() === 'Weekly' ? `Weekly · ${this.sDay()} ${this.sTime()}` : this.sFreq() === 'Monthly' ? `Monthly · 1st ${this.sTime()}` : this.sFreq() === 'On demand' ? 'On demand' : `Daily · ${this.sTime()}`;
    this.reports.update((l) => l.map((x) => (x.id === r.id ? { ...x, schedule: when } : x)));
    this.schedOpen.set(false);
    this.flash(`${r.name}: schedule saved (${when}, ${this.sFormat()} to ${this.sTo()}).`);
  }
  clearFilters(): void { this.site.set(''); this.assetCat.set(''); this.custodian.set(''); this.from.set('2026-11-01'); this.to.set('2026-11-20'); }
  modClass(m: string): string {
    return m.startsWith('Movement') ? 'm1' : m.startsWith('Tracking') || m.startsWith('Location') ? 'm2' : m.startsWith('Check') || m.startsWith('Reservation') || m.startsWith('Availability') ? 'm3' : m.startsWith('People') ? 'm4' : m.startsWith('Alerts') ? 'm5' : 'm0';
  }

  private generic(r: Report): Preview {
    return { cols: ['Asset ID', 'Asset Name', 'Site', 'Custodian', 'Value'], rows: [['CNC-00123', 'CNC Machine', 'Plant A', 'Rohan Desai', r.name], ['PMP-00211', 'Water Pump', 'Plant B', 'Meera I.', r.name]] };
  }
  private stamp(): string {
    const d = new Date(), h = d.getHours() % 12 || 12, p = (n: number): string => String(n).padStart(2, '0');
    return `${p(d.getDate())} ${d.toLocaleString('en-US', { month: 'short' })} ${d.getFullYear()}, ${p(h)}:${p(d.getMinutes())} ${d.getHours() < 12 ? 'AM' : 'PM'}`;
  }
  private flash(m: string): void { this.toast.set(m); setTimeout(() => this.toast.set(''), 2800); }
}
