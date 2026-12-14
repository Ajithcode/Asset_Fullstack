import { signal } from '@angular/core';

/**
 * Shared sample data for the Reservation Management screens.
 * Asset info comes from this one list (standing in for the common Asset Master) so every screen shows the same values.
 */
export interface ResAsset {
  id: string; name: string; category: string; icon: string; status: 'Available' | 'Reserved' | 'In Use';
  location: string; owner: string; custodian: string;
}

export const RES_ASSETS: ResAsset[] = [
  { id: 'LT-00341', name: 'Laptop (ThinkPad T14)', category: 'IT Equipment', icon: '💻', status: 'Available', location: 'HQ › IT Dept.', owner: 'IT Department', custodian: 'Rohan Desai' },
  { id: 'PR-00218', name: 'Projector (HP M506)', category: 'Office Equipment', icon: '📽️', status: 'Available', location: 'HQ › Meeting Rm-1', owner: 'Admin Department', custodian: 'Vikram J.' },
  { id: 'CM-00125', name: 'Camera (4K)', category: 'AV Equipment', icon: '📷', status: 'Available', location: 'Plant A › AV Store', owner: 'Marketing', custodian: 'Rohan Desai' },
  { id: 'TK-00127', name: 'Tool Kit (Heavy Duty)', category: 'Tools', icon: '🧰', status: 'Available', location: 'Plant B › Maintenance', owner: 'Maintenance', custodian: 'Sanjay P.' },
  { id: 'AV-00056', name: 'AV System', category: 'AV Equipment', icon: '🔊', status: 'Reserved', location: 'HQ › Auditorium', owner: 'IT Department', custodian: 'Meera I.' }
];

export function resAsset(id: string): ResAsset {
  return RES_ASSETS.find((a) => a.id === id) ?? RES_ASSETS[0];
}

export const RES_PEOPLE: { name: string; dept: string }[] = [
  { name: 'Rohan Desai', dept: 'Marketing' },
  { name: 'Neha K.', dept: 'Operations' },
  { name: 'Vikram J.', dept: 'IT Department' },
  { name: 'Sanjay P.', dept: 'Maintenance' },
  { name: 'Meera I.', dept: 'IT Department' }
];

export const RES_DEPARTMENTS = ['IT Department', 'Operations', 'Marketing', 'Maintenance'];

/**
 * Schedule entries per asset: bookings (reserved / multi), active check-outs (inuse) and maintenance blocks (maint).
 * Used by the calendar to draw them and by the request form to detect overlaps / maintenance blocks.
 */
export type ResKind = 'reserved' | 'inuse' | 'maint' | 'multi';
export interface ResScheduleEntry { id: number; assetId: string; date: string; start: string; end: string; kind: ResKind; rv?: string; note?: string; }

export const RES_SCHEDULE: ResScheduleEntry[] = [
  { id: 1, assetId: 'LT-00341', date: '2026-11-17', start: '09:00', end: '18:00', kind: 'reserved', rv: 'RV-2026-0141' },
  { id: 2, assetId: 'LT-00341', date: '2026-11-19', start: '08:30', end: '17:30', kind: 'inuse', rv: 'RV-2026-0145', note: 'Checked-out to Neha K. (CO-2026-0456)' },
  { id: 3, assetId: 'PR-00218', date: '2026-11-16', start: '09:00', end: '12:00', kind: 'inuse', note: 'Checked-out to Vikram J.' },
  { id: 4, assetId: 'PR-00218', date: '2026-11-18', start: '14:00', end: '17:00', kind: 'reserved' },
  { id: 5, assetId: 'PR-00218', date: '2026-11-20', start: '09:00', end: '17:00', kind: 'reserved', rv: 'RV-2026-0146' },
  { id: 6, assetId: 'CM-00125', date: '2026-11-17', start: '', end: '', kind: 'maint', note: 'Preventive maintenance – WO-2026-0871' },
  { id: 7, assetId: 'CM-00125', date: '2026-11-19', start: '10:00', end: '16:00', kind: 'reserved' },
  { id: 8, assetId: 'TK-00127', date: '2026-11-21', start: '08:00', end: '17:00', kind: 'multi' },
  { id: 9, assetId: 'AV-00056', date: '2026-11-16', start: '08:00', end: '13:00', kind: 'inuse', note: 'Checked-out to Meera I.' },
  { id: 10, assetId: 'AV-00056', date: '2026-11-16', start: '14:00', end: '18:00', kind: 'reserved' },
  { id: 11, assetId: 'AV-00056', date: '2026-11-21', start: '10:00', end: '16:00', kind: 'reserved', rv: 'RV-2026-0147' },
  { id: 12, assetId: 'LT-00341', date: '2026-11-24', start: '09:00', end: '17:00', kind: 'reserved' },
  { id: 13, assetId: 'CM-00125', date: '2026-11-25', start: '09:00', end: '13:00', kind: 'reserved' },
  { id: 14, assetId: 'PR-00218', date: '2026-11-26', start: '10:00', end: '15:00', kind: 'inuse', note: 'Checked-out to Rohan Desai' },
  { id: 15, assetId: 'CM-00125', date: '2026-11-20', start: '', end: '', kind: 'maint', note: 'Sensor calibration – WO-2026-0884' },
  { id: 16, assetId: 'TK-00127', date: '2026-11-19', start: '', end: '', kind: 'maint', note: 'Tool inspection – WO-2026-0879' },
  { id: 17, assetId: 'AV-00056', date: '2026-11-23', start: '', end: '', kind: 'maint', note: 'Firmware upgrade – WO-2026-0890' },
  { id: 18, assetId: 'TK-00127', date: '2026-11-17', start: '', end: '', kind: 'maint', note: 'Emergency repair – WO-2026-0902 (raised after approval)' }
];

/** Start / end of a schedule entry as 'YYYY-MM-DDTHH:mm' (all-day entries cover the whole day). */
export function entryRange(e: ResScheduleEntry): { from: string; to: string } {
  return { from: `${e.date}T${e.start || '00:00'}`, to: `${e.date}T${e.end || '23:59'}` };
}

/** Reservation policy (configured centrally, shown read-only as an info card). */
export const RES_POLICY: { label: string; value: string }[] = [
  { label: 'Max Booking Duration', value: '3 Days per reservation' },
  { label: 'Advance Booking Period', value: 'Up to 30 Days ahead' },
  { label: 'Max Active Reservations', value: '3 per user' },
  { label: 'Approval Requirement', value: 'Dept. Head + Asset Manager (> 1 day or high value)' },
  { label: 'Cancellation Window', value: 'Free until 24 hrs before start' },
  { label: 'Pickup Grace Period', value: '2 hrs after start time' },
  { label: 'Extension Rules', value: 'Max 1 extension, +2 days, if no conflict' },
  { label: 'Working Hours', value: 'Mon – Sat, 08:00 AM – 06:00 PM' },
  { label: 'Auto No-show Cancellation', value: 'Cancelled when grace period expires' }
];

/** Utilization: reservation (booked) utilization and actual (checked-out) utilization are calculated separately. */
export const RES_UTILIZATION = {
  period: '01 Nov 2026 – 30 Nov 2026 (Month to date)',
  reservation: 78.2,
  actual: 64.5,
  reservationMethod: 'Reserved hours ÷ available working hours',
  actualMethod: 'Checked-out (in use) hours ÷ available working hours',
  basis: 'Available working hours = working hours in period − maintenance block hours'
};

/** Data-source tags: FE user entered, BE system generated / calculated, FD field device, LM linked module. */
export type DsTag = 'FE' | 'BE' | 'FD' | 'LM';

/**
 * Other bookable assets from the Asset Master (not on the calendar grid); used only as alternative-asset candidates
 * when a requested asset has a conflict or maintenance block.
 */
export const RES_ALT_ASSETS: ResAsset[] = [
  { id: 'LT-00352', name: 'Laptop (ThinkPad T14)', category: 'IT Equipment', icon: '💻', status: 'Available', location: 'HQ › IT Dept.', owner: 'IT Department', custodian: 'IT Store' },
  { id: 'LT-00377', name: 'Laptop (Latitude 7440)', category: 'IT Equipment', icon: '💻', status: 'Available', location: 'Plant A › IT Desk', owner: 'IT Department', custodian: 'IT Store' },
  { id: 'PR-00231', name: 'Projector (Epson EB-L200)', category: 'Office Equipment', icon: '📽️', status: 'Available', location: 'HQ › Meeting Rm-3', owner: 'Admin Department', custodian: 'Vikram J.' },
  { id: 'CM-00131', name: 'Camera (4K)', category: 'AV Equipment', icon: '📷', status: 'Available', location: 'HQ › AV Store', owner: 'Marketing', custodian: 'Rohan Desai' },
  { id: 'TK-00140', name: 'Tool Kit (Heavy Duty)', category: 'Tools', icon: '🧰', status: 'In Use', location: 'Plant A › Tool Crib', owner: 'Maintenance', custodian: 'Sanjay P.' },
  { id: 'TK-00146', name: 'Tool Kit (Standard)', category: 'Tools', icon: '🧰', status: 'Available', location: 'Plant B › Tool Crib', owner: 'Maintenance', custodian: 'Sanjay P.' }
];

/** Asset Master lookup across calendar assets and alternative candidates. */
export function anyResAsset(id: string): ResAsset {
  return [...RES_ASSETS, ...RES_ALT_ASSETS].find((a) => a.id === id) ?? RES_ASSETS[0];
}

/** Ranked alternatives for an asset that is not available: same model first, then same category; same site scores higher. */
export function recommendAlternatives(forId: string, exclude: string[], isFree: (id: string) => boolean): { asset: ResAsset; score: number; why: string }[] {
  const base = anyResAsset(forId);
  const model = base.name.replace(/\s*\(.*$/, ''), site = base.location.split(' › ')[0];
  return [...RES_ASSETS, ...RES_ALT_ASSETS]
    .filter((a) => a.id !== forId && !exclude.includes(a.id) && a.category === base.category && a.status === 'Available' && isFree(a.id))
    .map((a) => {
      const sameModel = a.name === base.name, sameType = a.name.startsWith(model), sameSite = a.location.split(' › ')[0] === site;
      const score = 60 + (sameModel ? 25 : sameType ? 15 : 0) + (sameSite ? 15 : 0);
      const why = [sameModel ? 'Same model' : sameType ? 'Same asset type' : 'Same category', sameSite ? 'same site' : 'other site', 'free for the full period'].join(' · ');
      return { asset: a, score, why };
    })
    .sort((x, y) => y.score - x.score);
}

/** Waitlist: requests queued for a slot that is already taken; promoted when the blocking booking frees the slot. */
export type WaitStatus = 'Waiting' | 'Promoted' | 'Withdrawn';
export interface ResWaitEntry {
  id: string; assetId: string; date: string; start: string; end: string; requestor: string; dept: string; purpose: string;
  joined: string; blockingRv: string; status: WaitStatus; promotedRv?: string;
}
export const RES_WAITLIST = signal<ResWaitEntry[]>([
  { id: 'WL-2026-0031', assetId: 'PR-00218', date: '2026-11-20', start: '09:00', end: '17:00', requestor: 'Neha K.', dept: 'Operations', purpose: 'Training Session', joined: '18 Nov 2026, 10:12 AM', blockingRv: 'RV-2026-0146', status: 'Waiting' },
  { id: 'WL-2026-0032', assetId: 'PR-00218', date: '2026-11-20', start: '10:00', end: '13:00', requestor: 'Sanjay P.', dept: 'Maintenance', purpose: 'Client Presentation', joined: '18 Nov 2026, 02:40 PM', blockingRv: 'RV-2026-0146', status: 'Waiting' },
  { id: 'WL-2026-0029', assetId: 'AV-00056', date: '2026-11-16', start: '10:00', end: '16:00', requestor: 'Rohan Desai', dept: 'Marketing', purpose: 'Townhall Meeting', joined: '14 Nov 2026, 09:05 AM', blockingRv: 'RV-2026-0142', status: 'Waiting' },
  { id: 'WL-2026-0030', assetId: 'LT-00341', date: '2026-11-19', start: '09:00', end: '17:00', requestor: 'Vikram J.', dept: 'IT Department', purpose: 'Project Work', joined: '17 Nov 2026, 11:30 AM', blockingRv: 'RV-2026-0145', status: 'Waiting' }
]);
/** 1-based queue position among active (Waiting) entries for the same asset and date, in joining order. */
export function waitPosition(e: ResWaitEntry, all: ResWaitEntry[]): number {
  return all.filter((x) => x.status === 'Waiting' && x.assetId === e.assetId && x.date === e.date).findIndex((x) => x.id === e.id) + 1;
}

/**
 * Reservation Policy configuration (read-only here; maintained in Administration – Reservation Policy master).
 * Values inherit company → site → asset category → asset; an empty level inherits from the level above.
 */
export type PolicyLevel = 'Company' | 'Site' | 'Category' | 'Asset';
export interface ResPolicyRule { label: string; tags: DsTag[]; company: string; site?: string; category?: Record<string, string>; asset?: Record<string, string>; }
export const RES_POLICY_SITE = 'HQ';
export const RES_POLICY_CATEGORIES = ['IT Equipment', 'Office Equipment', 'AV Equipment', 'Tools'];
export const RES_POLICY_CONFIG: ResPolicyRule[] = [
  { label: 'Reservation Enabled', tags: ['FE'], company: 'Yes', asset: { 'TK-00127': 'No (shared crib asset)' } },
  { label: 'Max Booking Duration', tags: ['FE'], company: '3 days', category: { Tools: '5 days', 'AV Equipment': '2 days' } },
  { label: 'Min Booking Duration', tags: ['FE'], company: '1 hour', category: { 'AV Equipment': '2 hours' } },
  { label: 'Advance Booking Period', tags: ['FE'], company: '30 days', site: '45 days', category: { Tools: '14 days' } },
  { label: 'Max Active Bookings per User', tags: ['FE'], company: '3', category: { 'IT Equipment': '2' } },
  { label: 'Approval Required', tags: ['FE', 'LM'], company: '> 1 day or high value', category: { 'AV Equipment': 'Always' }, asset: { 'AV-00056': 'Always (Auditorium)' } },
  { label: 'Cancellation Window', tags: ['FE'], company: '24 hrs before start', category: { 'AV Equipment': '48 hrs before start' } },
  { label: 'Pickup Grace Period', tags: ['FE'], company: '2 hrs', site: '1 hr' },
  { label: 'Auto-cancel No-show', tags: ['FE', 'BE'], company: 'Yes, after grace period' },
  { label: 'Extension Allowed', tags: ['FE'], company: '1 extension, max +2 days', category: { 'AV Equipment': 'Not allowed' } },
  { label: 'Extension Approval', tags: ['FE', 'LM'], company: 'Asset Manager', category: { Tools: 'Not required (≤ 1 day)' } },
  { label: 'Buffer Time', tags: ['FE'], company: '30 min', category: { 'AV Equipment': '1 hr (setup / teardown)' }, asset: { 'LT-00341': '2 hrs (re-imaging)' } },
  { label: 'Allowed Departments', tags: ['FE', 'LM'], company: 'All', category: { Tools: 'Maintenance, Operations' } },
  { label: 'Allowed Working Hours', tags: ['FE', 'LM'], company: 'Mon – Sat, 08:00 – 18:00', site: 'Mon – Fri, 08:00 – 18:00' },
  { label: 'Recurring Booking', tags: ['FE'], company: 'Allowed (max 8 occurrences)', category: { Tools: 'Not allowed' } },
  { label: 'Overdue Booking Restriction', tags: ['FE', 'BE'], company: 'Block new bookings while user has an overdue return' }
];
/** Effective value of a policy for a category / asset, and the level it comes from. */
export function resolvePolicy(p: ResPolicyRule, category: string, assetId: string, site = RES_POLICY_SITE): { value: string; level: PolicyLevel } {
  const a = p.asset ? p.asset[assetId] : undefined;
  if (a) return { value: a, level: 'Asset' };
  const c = p.category ? p.category[category] : undefined;
  if (c) return { value: c, level: 'Category' };
  if (p.site && site === RES_POLICY_SITE) return { value: p.site, level: 'Site' };
  return { value: p.company, level: 'Company' };
}

/** Reserved hours vs actually used (checked-out) hours per asset for the utilization period; calculated separately. */
export interface ResUsageRow { assetId: string; availableH: number; reservedH: number; usedH: number; noShowH: number; earlyReturnH: number; overrunH: number; }
export const RES_USAGE_HOURS: ResUsageRow[] = [
  { assetId: 'LT-00341', availableH: 200, reservedH: 168, usedH: 141, noShowH: 9, earlyReturnH: 22, overrunH: 4 },
  { assetId: 'PR-00218', availableH: 200, reservedH: 152, usedH: 118, noShowH: 16, earlyReturnH: 21, overrunH: 3 },
  { assetId: 'CM-00125', availableH: 176, reservedH: 140, usedH: 116, noShowH: 8, earlyReturnH: 18, overrunH: 2 },
  { assetId: 'TK-00127', availableH: 184, reservedH: 139, usedH: 127, noShowH: 0, earlyReturnH: 18, overrunH: 6 },
  { assetId: 'AV-00056', availableH: 192, reservedH: 156, usedH: 115, noShowH: 24, earlyReturnH: 19, overrunH: 2 }
];

export function initials(n: string): string {
  return n.replace(/[^A-Za-z ]/g, '').split(' ').filter(Boolean).slice(0, 2).map((p) => p[0]).join('').toUpperCase();
}
