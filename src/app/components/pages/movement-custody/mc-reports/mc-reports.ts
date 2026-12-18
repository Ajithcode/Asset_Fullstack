import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { McBreadcrumb } from '../mc-breadcrumb/mc-breadcrumb';
import { mockOnly, shellDates, shellDateText, SAMPLE_ASSETS, SAMPLE_PEOPLE, SAMPLE_SITES, SiteScopeService, shellAssetFacts, shellStamp } from 'shared-ui';

type Cat = 'Location & Tracking' | 'Movement & Security' | 'Assignment & Custody' | 'Usage & Availability';
type Fmt = 'PDF' | 'Excel' | 'CSV';
interface Report {
  id: string; name: string; icon: string; category: Cat; purpose: string; sources: string[];
  formats: Fmt[]; lastGenerated: string; schedule: string; preview: string;
}
interface Preview { cols: string[]; rows: string[][]; }

const CATS: Cat[] = ['Location & Tracking', 'Movement & Security', 'Assignment & Custody', 'Usage & Availability'];

const REPORTS: Report[] = mockOnly(() => shellDates<Report[]>([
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
], '2026-11-20'), []);

/** Sample preview rows per report kind (columns Site / Category / Custodian are used by the filters). */
const buildPreviews = (): Record<string, Preview> => ({
  location: { cols: ['Asset ID', 'Asset Name', 'Category', 'Site', 'Current Location', 'Source', 'Confidence', 'Last Seen', 'Custodian'], rows: [
    ['AST-0015', 'Electric Pallet Jack', 'Production Equipment', 'Riverside Plant', 'Zone B', 'BLE', '94%', shellDateText('20 Nov, 05:28 PM', '2026-11-20'), 'Rohan Desai'],
    ['AST-0012', 'Electric Forklift 2 Ton', 'Material Handling', 'Riverside Plant', 'Central Warehouse › Zone B', 'GPS', '88%', shellDateText('20 Nov, 05:27 PM', '2026-11-20'), 'Vikram Joshi'],
    ['AST-0049', 'Business Laptop', 'IT Equipment', 'Tech Park Office', 'Floor 1 › Workspace', 'Wi-Fi', '76%', shellDateText('20 Nov, 05:26 PM', '2026-11-20'), 'Neha Kulkarni'],
    ['AST-0025', 'Fire Pump', 'Utility', 'Central Warehouse', 'Utility Room', 'BLE', '91%', shellDateText('20 Nov, 04:52 PM', '2026-11-20'), 'Meera Iyer'],
    ['AST-0053', 'UPS 60 kVA', 'IT Equipment', 'Tech Park Office', 'Floor 1 › Store', 'RFID', '60% (stale)', shellDateText('16 Nov, 03:11 PM', '2026-11-20'), '—'],
    ['AST-0022', 'Tugger Trolley', 'MHE', 'Central Warehouse', 'Zone A', 'GPS', '92%', shellDateText('20 Nov, 02:32 PM', '2026-11-20'), 'Kabir Shah']] },
  history: { cols: ['Event Time', 'Asset ID', 'Event Type', 'From', 'To', 'Site', 'Source', 'Custodian'], rows: [
    [shellDateText('20 Nov, 03:42 PM', '2026-11-20'), 'AST-0012', 'Electric Forklift 2 Ton', 'Central Warehouse', 'Central Warehouse › Zone B', 'Riverside Plant', 'GPS', 'Vikram Joshi'],
    [shellDateText('20 Nov, 02:05 PM', '2026-11-20'), 'AST-0017', 'Platform Trolley', 'Zone C', 'Zone C', 'Riverside Plant', 'BLE AoA', 'Sanjay Patil'],
    [shellDateText('20 Nov, 12:18 PM', '2026-11-20'), 'AST-0049', 'Business Laptop', 'Floor 1', 'Main Gate G1', 'Tech Park Office', 'RFID', 'Neha Kulkarni'],
    [shellDateText('20 Nov, 08:12 AM', '2026-11-20'), 'AST-0015', 'Electric Pallet Jack', 'Zone A', 'Zone B', 'Riverside Plant', 'BLE', 'Rohan Desai'],
    [shellDateText('19 Nov, 01:20 PM', '2026-11-20'), 'AST-0056', 'Split AC 2 Ton', 'Floor 2', 'Floor 2', 'Tech Park Office', 'BLE', 'Ananya Rao']] },
  dwell: { cols: ['Location', 'Site', 'Category', 'Assets Seen', 'Avg Dwell', 'Max Dwell', 'Longest Asset'], rows: [
    ['Central Warehouse', 'Riverside Plant', 'Material Handling', '42', '6h 20m', '3d 4h', 'AST-0012'],
    ['Zone B', 'Riverside Plant', 'Production Equipment', '18', '2d 6h', '30d', 'AST-0015'],
    ['Store', 'Tech Park Office', 'IT Equipment', '120', '5d 2h', '41d', 'AST-0053'],
    ['Utility Room', 'Central Warehouse', 'Utility', '9', '3d', '12d', 'AST-0025'],
    ['Zone A', 'Central Warehouse', 'MHE', '27', '1h 50m', '9h', 'AST-0014']] },
  recon: { cols: ['Asset ID', 'Asset Name', 'Site', 'Expected Location', 'Observed Location', 'Result', 'Reason', 'Custodian'], rows: [
    ['AST-0013', 'Electric Forklift 2 Ton', 'Riverside Plant', 'Central Warehouse', 'Central Warehouse › Zone B', 'Mismatch', 'No authorized movement', 'Vikram Joshi'],
    ['AST-0016', 'Electric Pallet Jack', 'Riverside Plant', 'Zone A', 'Zone B', 'Mismatch', 'MR-2026-0118 not completed', 'Rohan Desai'],
    ['AST-0026', 'Fire Pump', 'Central Warehouse', 'Utility Room', 'Utility Room', 'Matched', '—', 'Meera Iyer'],
    ['AST-0017', 'Platform Trolley', 'Tech Park Office', 'Meeting Room 1402', 'Not located', 'Missing', shellDateText('No signal since 02 Nov', '2026-11-20'), '—'],
    ['AST-0011', 'UPS 100 kVA', 'Tech Park Office', 'Floor 1', 'Floor 1', 'Matched', '—', '—']] },
  movement: { cols: ['Reference', 'Asset ID', 'Type', 'From', 'To', 'Site', 'Authorized', 'Observed', 'Status'], rows: [
    ['MR-2026-0118', 'AST-0015', 'Electric Pallet Jack', 'Zone A', 'Zone B', 'Riverside Plant', 'Yes', 'Yes', 'In Progress'],
    ['DIS-000454', 'AST-0001', 'Diesel Generator 250 kVA', 'Riverside Plant', 'Central Warehouse', 'Central Warehouse', 'Yes', 'In transit', 'Delayed'],
    ['MR-2026-0116', 'AST-0038', 'Platform Trolley', 'Riverside Plant', 'Central Warehouse', 'Riverside Plant', 'Yes', 'Yes', 'Received (partial)'],
    ['—', 'AST-0012', 'Electric Forklift 2 Ton', 'Central Warehouse', 'Central Warehouse', 'Riverside Plant', 'No', 'Yes', 'Exception EXC-0231'],
    ['MR-2026-0114', 'AST-0012', 'Electric Forklift 2 Ton', 'Riverside Plant', 'External site', 'Riverside Plant', 'Yes', 'Yes', 'Completed']] },
  unauth: { cols: ['Exception ID', 'Asset ID', 'Type', 'Site', 'Expected', 'Observed', 'Detected', 'Custodian', 'Status'], rows: [
    ['EXC-0231', 'AST-0012', 'Electric Forklift 2 Ton', 'Riverside Plant', 'Central Warehouse', 'Central Warehouse › Zone B', shellDateText('20 Nov, 03:42 PM', '2026-11-20'), 'Vikram Joshi', 'Detected'],
    ['EXC-0230', 'AST-0017', 'Platform Trolley', 'Riverside Plant', 'Zone C', 'Zone C', shellDateText('20 Nov, 02:05 PM', '2026-11-20'), 'Sanjay Patil', 'Investigating'],
    ['EXC-0229', 'AST-0049', 'Business Laptop', 'Tech Park Office', 'Floor 1', 'Main Gate G1', shellDateText('20 Nov, 12:18 PM', '2026-11-20'), 'Neha Kulkarni', 'Assigned'],
    ['EXC-0216', 'AST-0056', 'Split AC 2 Ton', 'Tech Park Office', 'Floor 2', 'Floor 2', shellDateText('19 Nov, 01:20 PM', '2026-11-20'), 'Ananya Rao', 'Verification']] },
  gate: { cols: ['Gate Pass', 'Type', 'Assets', 'Site', 'Valid Until', 'Exit', 'Entry', 'RFID Check', 'Status'], rows: [
    ['GP-2026-0087', 'Returnable', 'AST-0049', 'Business Laptop', shellDateText('19 Nov, 06:00 PM', '2026-11-20'), shellDateText('20 Nov, 12:18 PM', '2026-11-20'), '—', 'Matched', 'Expired'],
    ['GP-2026-0086', 'Non-returnable', 'AST-0017, AST-0018', 'Tech Park Office', shellDateText('18 Nov, 06:00 PM', '2026-11-20'), shellDateText('18 Nov, 10:02 AM', '2026-11-20'), 'n/a', 'Matched', 'Closed'],
    ['GP-2026-0085', 'Returnable', 'AST-0001', 'Diesel Generator 250 kVA', shellDateText('21 Nov, 06:00 PM', '2026-11-20'), shellDateText('19 Nov, 07:30 AM', '2026-11-20'), '—', '1 extra tag', 'Out'],
    ['GP-2026-0084', 'Returnable', 'AST-0012', 'Electric Forklift 2 Ton', shellDateText('18 Nov, 06:00 PM', '2026-11-20'), shellDateText('17 Nov, 10:40 PM', '2026-11-20'), shellDateText('18 Nov, 04:10 AM', '2026-11-20'), 'Matched', 'Returned']] },
  assign: { cols: ['Asset ID', 'Asset Name', 'Category', 'Assigned To', 'Cost Centre', 'Site', 'Assigned Location', 'Since'], rows: [
    ['AST-0014', 'Electric Forklift 2 Ton', 'Material Handling', 'Operations Department', 'CC-OPS-110', 'Riverside Plant', 'Central Warehouse', '12 Mar 2025'],
    ['AST-0050', 'Business Laptop', 'IT Equipment', 'IT Department', 'CC-IT-200', 'Tech Park Office', 'IT Department', shellDateText('10 Oct 2026', '2026-11-20')],
    ['AST-0031', 'Electric Forklift 2 Ton', 'Healthcare Equipment', 'Operations', 'CC-OPS-410', 'Tech Park Office', 'Floor 2', shellDateText('02 Feb 2026', '2026-11-20')],
    ['AST-0046', 'Fire Pump', 'Utility', 'Utilities', 'CC-UTL-150', 'Central Warehouse', 'Utility Room', '20 Jun 2024']] },
  owner: { cols: ['Asset ID', 'Asset Name', 'Category', 'Owner', 'Ownership Type', 'Site', 'Acquired', 'Book Value (INR)'], rows: [
    ['AST-0034', 'Electric Pallet Jack', 'Production Equipment', 'Demo Manufacturing Co.', 'Owned', 'Riverside Plant', shellDateText('14 Jan 2023', '2026-11-20'), '412,500'],
    ['AST-0032', 'Electric Forklift 2 Ton', 'Material Handling', 'Northwind Leasing', 'Leased', 'Riverside Plant', '12 Mar 2025', '—'],
    ['AST-0023', 'Tugger Trolley', 'MHE', 'Apex Industrial Supplies', 'Owned', 'Central Warehouse', shellDateText('05 Aug 2022', '2026-11-20'), '96,200'],
    ['AST-0011', 'UPS 100 kVA', 'IT Infrastructure', 'Demo Manufacturing Co.', 'Owned', 'Tech Park Office', shellDateText('30 Sep 2021', '2026-11-20'), '18,700']] },
  custody: { cols: ['Custody Txn', 'Asset ID', 'Asset Name', 'Category', 'Custodian', 'Custody Type', 'Site', 'Since', 'Expected Until'], rows: [
    ['CT-2026-01452', 'AST-0051', 'Business Laptop', 'IT Equipment', 'Rohan Desai', 'Temporary', 'Tech Park Office', shellDateText('10 Oct 2026', '2026-11-20'), shellDateText('20 Nov 2026', '2026-11-20')],
    ['CT-2026-01431', 'AST-0033', 'Electric Forklift 2 Ton', 'Material Handling', 'Neha Kulkarni', 'Permanent', 'Riverside Plant', shellDateText('08 Oct 2026', '2026-11-20'), '—'],
    ['CT-2026-01418', 'AST-0020', 'Cage Trolley', 'Office Equipment', 'Vikram Joshi', 'Temporary', 'Tech Park Office', shellDateText('05 Oct 2026', '2026-11-20'), shellDateText('19 Nov 2026', '2026-11-20')],
    ['CT-2026-01503', 'AST-0041', 'Tugger Trolley', 'Tools', 'Sanjay Patil', 'Temporary', 'Riverside Plant', shellDateText('28 Sep 2026', '2026-11-20'), shellDateText('18 Nov 2026', '2026-11-20')],
    ['CT-2026-01497', 'AST-0052', 'Business Laptop', 'Power Equipment', 'Northwind Logistics (Transit)', 'Transit', 'Riverside Plant', shellDateText('19 Nov 2026', '2026-11-20'), shellDateText('21 Nov 2026', '2026-11-20')],
    ['CT-2026-01340', 'AST-0035', 'Electric Pallet Jack', 'Tools', 'Kabir Shah', 'Temporary', 'Central Warehouse', shellDateText('12 Sep 2026', '2026-11-20'), shellDateText('15 Nov 2026', '2026-11-20')]] },
  chain: { cols: ['Asset ID', 'Handover Date', 'Previous Custodian', 'New Custodian', 'Site', 'Reason', 'Condition', 'Evidence', 'Acceptance'], rows: [
    ['AST-0012', shellDateText('08 Oct 2026, 10:15 AM', '2026-11-20'), 'Sanjay Patil', 'Neha Kulkarni', 'Riverside Plant', 'Team reassignment', 'Good', 'Signatures + 4 photos', 'Accepted'],
    ['AST-0017', shellDateText('05 Oct 2026, 02:30 PM', '2026-11-20'), 'Meera Iyer', 'Vikram Joshi', 'Tech Park Office', 'Cover during leave', 'Fair', 'Signatures + 1 photo', 'Accepted'],
    ['AST-0017', shellDateText('02 Oct 2026, 09:10 AM', '2026-11-20'), 'Store', 'Meera Iyer', 'Tech Park Office', 'Issue', 'Good', 'Signatures', 'Accepted'],
    ['AST-0037', shellDateText('19 Nov 2026, 03:20 PM', '2026-11-20'), 'Sanjay Patil', 'Neha Kulkarni', 'Riverside Plant', 'Shift change', 'Good', 'Sender signature + 1 photo', 'Pending']] },
  accountability: { cols: ['Custodian', 'Department', 'Site', 'Assets Held', 'Value (INR)', 'Overdue', 'Pending Handovers', 'Open Exceptions'], rows: [
    ['Rohan Desai', 'IT Department', 'Tech Park Office', '6', '48,300', '1', '0', '2'],
    ['Neha Kulkarni', 'Warehouse', 'Riverside Plant', '11', '262,000', '0', '1', '1'],
    ['Vikram Joshi', 'Admin', 'Tech Park Office', '4', '12,900', '1', '0', '3'],
    ['Sanjay Patil', 'Maintenance', 'Riverside Plant', '9', '31,450', '1', '1', '1'],
    ['Meera Iyer', 'Maintenance', 'Central Warehouse', '7', '58,600', '0', '1', '3'],
    ['Kabir Shah', 'Utilities', 'Central Warehouse', '5', '22,100', '1', '0', '2']] },
  checkout: { cols: ['Reference', 'Asset ID', 'Asset Name', 'Category', 'Custodian', 'Site', 'Checked Out', 'Checked In', 'Condition Out / In'], rows: [
    ['CO-2026-0456', 'AST-0022', 'Tugger Trolley', 'MHE', 'Kabir Shah', 'Central Warehouse', shellDateText('19 Nov, 08:30 AM', '2026-11-20'), '—', 'Good / —'],
    ['CO-2026-0455', 'AST-0044', 'CCTV Camera - Bullet', 'Test & Measurement', 'Meera Iyer', 'Central Warehouse', shellDateText('20 Nov, 09:15 AM', '2026-11-20'), '—', 'Good / —'],
    ['CO-2026-0454', 'AST-0021', 'Cage Trolley', 'Office Equipment', 'Vikram Joshi', 'Tech Park Office', shellDateText('16 Nov, 09:00 AM', '2026-11-20'), shellDateText('18 Nov, 04:05 PM', '2026-11-20'), 'Good / Damaged'],
    ['CO-2026-0453', 'AST-0049', 'Business Laptop', 'IT Equipment', 'Rohan Desai', 'Tech Park Office', shellDateText('10 Nov, 09:30 AM', '2026-11-20'), '—', 'Good / —'],
    ['CO-2026-0451', 'AST-0036', 'Electric Pallet Jack', 'Tools', 'Kabir Shah', 'Central Warehouse', shellDateText('12 Sep, 08:00 AM', '2026-11-20'), '—', 'Good / —']] },
  overdue: { cols: ['Reference', 'Asset ID', 'Asset Name', 'Custodian', 'Site', 'Expected Return', 'Days Overdue', 'Source'], rows: [
    ['CO-2026-0451', 'AST-0015', 'Electric Pallet Jack', 'Kabir Shah', 'Central Warehouse', shellDateText('15 Nov 2026', '2026-11-20'), '5', 'Check-Out'],
    ['CT-2026-01503', 'AST-0023', 'Tugger Trolley', 'Sanjay Patil', 'Riverside Plant', shellDateText('18 Nov 2026', '2026-11-20'), '2', 'Custody'],
    ['CT-2026-01418', 'AST-0039', 'Cage Trolley', 'Vikram Joshi', 'Tech Park Office', shellDateText('19 Nov 2026', '2026-11-20'), '1', 'Custody'],
    ['GP-2026-0087', 'AST-0050', 'Business Laptop', 'Neha Kulkarni', 'Tech Park Office', shellDateText('19 Nov 2026', '2026-11-20'), '1', 'Gate Pass']] },
  reservation: { cols: ['Reservation', 'Asset ID', 'Asset Name', 'Requested By', 'Site', 'Booked Slot', 'Reserved Hrs', 'Used Hrs', 'Outcome'], rows: [
    ['RV-2026-0145', 'AST-0051', 'Business Laptop', 'Neha Kulkarni', 'Tech Park Office', shellDateText('19 Nov, 08:30–17:30', '2026-11-20'), '9.0', '8.5', 'Used'],
    ['RV-2026-0146', 'AST-0018', 'Platform Trolley', 'Rohan Desai', 'Tech Park Office', shellDateText('20 Nov, 09:00–17:00', '2026-11-20'), '8.0', '6.0', 'Alternative asset'],
    ['RV-2026-0144', 'AST-0028', 'CCTV Camera - Dome', 'Rohan Desai', 'Riverside Plant', shellDateText('19 Nov, 10:00–16:00', '2026-11-20'), '6.0', '0.0', 'No-show'],
    ['RV-2026-0147', 'AST-0052', 'Business Laptop', 'Meera Iyer', 'Tech Park Office', shellDateText('21 Nov, 08:00–13:00', '2026-11-20'), '5.0', '—', 'Upcoming']] },
  availability: { cols: ['Asset ID', 'Asset Name', 'Category', 'Site', 'Availability', 'Blocking Reason', 'Available From'], rows: [
    ['AST-0012', 'Electric Forklift 2 Ton', 'Material Handling', 'Riverside Plant', 'Unavailable', 'Location exception EXC-0231', '—'],
    ['AST-0045', 'CCTV Camera - Bullet', 'Test & Measurement', 'Central Warehouse', 'Unavailable', 'Maintenance WO-0001', shellDateText('22 Nov 2026', '2026-11-20')],
    ['AST-0013', 'Electric Forklift 2 Ton', 'AV Equipment', 'Tech Park Office', 'Reserved', 'RV-2026-0147', shellDateText('21 Nov, 01:00 PM', '2026-11-20')],
    ['AST-0019', 'Platform Trolley', 'Tools', 'Riverside Plant', 'Available', '—', 'Now'],
    ['AST-0037', 'Platform Trolley', 'IT Equipment', 'Tech Park Office', 'Unavailable', 'Missing (EXC-0222)', '—']] },
  utilization: { cols: ['Asset ID', 'Asset Name', 'Category', 'Site', 'Available Hrs', 'In Use Hrs', 'Idle Hrs', 'Utilization'], rows: [
    ['AST-0014', 'Electric Forklift 2 Ton', 'Material Handling', 'Riverside Plant', '208', '164', '44', '79%'],
    ['AST-0016', 'Electric Pallet Jack', 'Production Equipment', 'Riverside Plant', '416', '371', '45', '89%'],
    ['AST-0049', 'Business Laptop', 'IT Equipment', 'Tech Park Office', '176', '142', '34', '81%'],
    ['AST-0029', 'CCTV Camera - Dome', 'AV Equipment', 'Riverside Plant', '176', '22', '154', '13%'],
    ['AST-0041', 'Tugger Trolley', 'MHE', 'Central Warehouse', '480', '298', '182', '62%']] }
});

/** Asset name, category and site of every preview row come from the register, so they always agree with the Asset ID. */
function alignPreviews(src: Record<string, Preview>): Record<string, Preview> {
  const out: Record<string, Preview> = {};
  for (const [k, p] of Object.entries(src)) {
    const ci = (n: string) => p.cols.indexOf(n);
    const [id, nm, cat, site] = [ci('Asset ID'), ci('Asset Name'), ci('Category'), ci('Site')];
    out[k] = { cols: p.cols, rows: p.rows.map((row) => {
      const r = [...row];
      if (id >= 0 && /^AST-\d{4}$/.test(r[id])) {
        const f = shellAssetFacts(r[id]);
        if (nm >= 0) r[nm] = f.name;
        if (cat >= 0) r[cat] = f.category;
        if (site >= 0) r[site] = f.site;
      }
      return r;
    }) };
  }
  return out;
}
const PREVIEWS: Record<string, Preview> = mockOnly(() => alignPreviews(buildPreviews()), {} as Record<string, Preview>);

@Component({
  selector: 'app-mc-reports',
  standalone: true,
  imports: [McBreadcrumb, FormsModule],
  templateUrl: './mc-reports.html',
  styleUrls: ['../mc-shared.css', './mc-reports.css']
})
export class McReports {
  /** Site chosen in the header: preview rows of other sites are hidden. */
  private readonly siteScope = inject(SiteScopeService);
  readonly reports = signal<Report[]>(REPORTS);
  readonly sites = SAMPLE_SITES.map((x) => x.name);
  readonly assetCats = mockOnly(() => [...new Set(SAMPLE_ASSETS.map((a) => a.category))], [] as string[]);
  readonly custodians = mockOnly(() => SAMPLE_PEOPLE.map((p) => p.name), [] as string[]);
  readonly allFormats: Fmt[] = ['PDF', 'Excel', 'CSV'];

  q = signal(''); catF = signal<Cat | ''>(''); selectedId = signal('RPT-MC-01'); toast = signal('');
  from = signal(shellDateText('2026-11-01', '2026-11-20')); to = signal(shellDateText('2026-11-20', '2026-11-20')); site = signal(''); assetCat = signal(''); custodian = signal('');
  /** Report id whose preview is shown (set by Run). */
  ranId = signal(''); ranAt = signal('');
  schedOpen = signal(false);
  sFreq = signal('Daily'); sTime = signal('07:00'); sDay = signal('Mon'); sFormat = signal<Fmt>('PDF'); sTo = signal('asset.control@demo-manufacturing.example');

  readonly groups = computed(() => {
    const q = this.q().trim().toLowerCase(), c = this.catF();
    const list = this.reports().filter((r) => (!c || r.category === c) && (!q || [r.name, r.purpose, r.category, ...r.sources].some((v) => v.toLowerCase().includes(q))));
    return CATS.map((cat) => ({ cat, items: list.filter((r) => r.category === cat) })).filter((g) => g.items.length);
  });
  readonly cats = CATS;
  readonly catCount = (c: Cat): number => this.reports().filter((r) => r.category === c).length;
  readonly kpis = computed(() => {
    const r = this.reports();
    const todayTxt = shellStamp(0).slice(0, 6);
    return [
      { label: 'Reports in Catalogue', value: String(r.length), tone: 'purple' },
      { label: 'Scheduled', value: String(r.filter((x) => x.schedule !== 'On demand').length), tone: 'green' },
      { label: 'On Demand', value: String(r.filter((x) => x.schedule === 'On demand').length), tone: 'blue' },
      { label: `Generated Today (${todayTxt})`, value: String(r.filter((x) => x.lastGenerated.startsWith(todayTxt)).length), tone: 'amber' },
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
    const siteCol = p.cols.indexOf('Site');
    const rows = p.rows.filter((row) => (siteCol < 0 || this.siteScope.matches(row[siteCol])) && filt.every(([names, v]) => {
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
  clearFilters(): void { this.site.set(''); this.assetCat.set(''); this.custodian.set(''); this.from.set(shellDateText('2026-11-01', '2026-11-20')); this.to.set(shellDateText('2026-11-20', '2026-11-20')); }
  modClass(m: string): string {
    return m.startsWith('Movement') ? 'm1' : m.startsWith('Tracking') || m.startsWith('Location') ? 'm2' : m.startsWith('Check') || m.startsWith('Reservation') || m.startsWith('Availability') ? 'm3' : m.startsWith('People') ? 'm4' : m.startsWith('Alerts') ? 'm5' : 'm0';
  }

  private generic(r: Report): Preview {
    return { cols: ['Asset ID', 'Asset Name', 'Site', 'Custodian', 'Value'], rows: [['AST-0034', 'Electric Pallet Jack', 'Riverside Plant', 'Rohan Desai', r.name], ['AST-0025', 'Fire Pump', 'Central Warehouse', 'Meera Iyer', r.name]] };
  }
  private stamp(): string {
    const d = new Date(), h = d.getHours() % 12 || 12, p = (n: number): string => String(n).padStart(2, '0');
    return `${p(d.getDate())} ${d.toLocaleString('en-US', { month: 'short' })} ${d.getFullYear()}, ${p(h)}:${p(d.getMinutes())} ${d.getHours() < 12 ? 'AM' : 'PM'}`;
  }
  private flash(m: string): void { this.toast.set(m); setTimeout(() => this.toast.set(''), 2800); }
}
