/**
 * Static demo tag registry (what /api/tag-ids returned): RFID, barcode, QR, NFC and BLE identifiers, assigned to the
 * demo assets or held as stock at the demo sites.
 */
import { isMockMode } from 'shared-ui';
import { DEMO_ASSETS, assetByRef, siteById } from '../shared/master-data.data';
import { hashOf, isoDaysAgo, isoMinutesAgo } from '../shared/tracking-api';
import type { TagEventDto, TagIdDto, TagTechnologyOption } from './tag-id-api.service';

export const TAG_TECHNOLOGIES: TagTechnologyOption[] = [
  { technology: 'Barcode', idPrefix: 'BC', valueLabel: 'Barcode Number', tagTypes: ['Barcode Label'] },
  { technology: 'QR Code', idPrefix: 'QR', valueLabel: 'Encoded Value', tagTypes: ['QR Label'] },
  { technology: 'Passive RFID', idPrefix: 'RFID', valueLabel: 'EPC', tagTypes: ['Label', 'Hard Tag'] },
  { technology: 'Active RFID', idPrefix: 'RFID', valueLabel: 'EPC', tagTypes: ['Hard Tag'] },
  { technology: 'BLE', idPrefix: 'BLE', valueLabel: 'MAC Address', tagTypes: ['Beacon'] },
  { technology: 'NFC', idPrefix: 'NFC', valueLabel: 'UID', tagTypes: ['Label'] },
];

const hex = (seed: string, n: number) => {
  let out = '';
  for (let i = 0; out.length < n; i++) out += hashOf(`${seed}|${i}`).toString(16).toUpperCase().padStart(8, '0');
  return out.slice(0, n);
};

function ean13(seed: string): string {
  const body = ('890' + String(hashOf(seed)).padStart(10, '0')).slice(0, 12);
  const sum = [...body].reduce((s, c, i) => s + Number(c) * (i % 2 ? 3 : 1), 0);
  return body + ((10 - (sum % 10)) % 10);
}

function valueOf(tech: string, id: string): string {
  switch (tech) {
    case 'Barcode': return ean13(id);
    case 'QR Code': return `https://assets360.example.com/a/${id.toLowerCase()}`;
    case 'BLE': return `00:00:5E:00:53:${hex(id, 2)}`;
    case 'NFC': return '04' + hex(id, 12);
    default: return 'E280' + hex(id, 20);
  }
}

type Row = [id: string, tech: string, tagType: string, asset: string | null, site: string, location: string, status: string, regDays: number, seenMin: number | null];

const ROWS: Row[] = [];
if (isMockMode()) {
// every tracked asset carries a passive RFID hard tag and a barcode label
DEMO_ASSETS.forEach((a, i) => {
  ROWS.push([`RFID-${String(100101 + i)}`, 'Passive RFID', 'Hard Tag', a.regId, a.siteId, a.zone, 'Assigned', 380 - i * 7, 30 + i * 47]);
  ROWS.push([`BC-${String(200101 + i)}`, 'Barcode', 'Barcode Label', a.regId, a.siteId, a.zone, 'Assigned', 400 - i * 6, i % 3 ? 60 * 24 * (i % 9 + 1) : null]);
});
// BLE beacons on the mobile assets (the BLE asset tag devices)
const BLE: [string, string | null, string, string, number | null][] = [
  ['BLE-002001', 'REG-000101', 'site-01', 'Zone A', 1], ['BLE-002002', 'REG-000102', 'site-01', 'Zone B', 1],
  ['BLE-002003', 'REG-000201', 'site-02', 'Zone A', 1], ['BLE-002004', 'REG-000202', 'site-02', 'Zone A', 1],
  ['BLE-002005', 'REG-000304', 'site-01', 'Zone A', 1], ['BLE-002006', 'REG-000405', 'site-02', 'Zone B', 1],
  ['BLE-002007', null, 'site-02', 'Zone B', 5760],
];
for (const [id, a, site, loc, seen] of BLE) ROWS.push([id, 'BLE', 'Beacon', a, site, loc, a ? 'Assigned' : 'Available', 330, seen]);
// QR / NFC labels on mobile tools and vehicles
ROWS.push(['QR-000041', 'QR Code', 'QR Label', 'REG-000305', 'site-01', 'Zone A', 'Assigned', 120, 300]);
ROWS.push(['QR-000042', 'QR Code', 'QR Label', 'REG-000203', 'site-02', 'Zone B', 'Assigned', 118, 2900]);
ROWS.push(['QR-000043', 'QR Code', 'QR Label', 'REG-000204', 'site-02', 'Zone B', 'Assigned', 118, 4300]);
ROWS.push(['NFC-000012', 'NFC', 'Label', 'REG-000403', 'site-02', 'Zone B', 'Assigned', 95, 600]);
ROWS.push(['NFC-000013', 'NFC', 'Label', 'REG-000502', 'site-02', 'Zone B', 'Assigned', 80, 1500]);
ROWS.push(['RFID-300011', 'Active RFID', 'Hard Tag', 'REG-000403', 'site-02', 'Zone B', 'Assigned', 210, 15]);
// stock and retired tags
const STOCK: [string, string, string, string, string, string, number][] = [
  ['RFID-100190', 'Passive RFID', 'Hard Tag', 'site-01', 'Stores – Tag stock', 'Available', 40],
  ['RFID-100191', 'Passive RFID', 'Hard Tag', 'site-01', 'Stores – Tag stock', 'Available', 40],
  ['RFID-100192', 'Passive RFID', 'Label', 'site-02', 'Admin Office', 'Available', 25],
  ['RFID-100193', 'Passive RFID', 'Label', 'site-02', 'Admin Office', 'Available', 25],
  ['BC-200190', 'Barcode', 'Barcode Label', 'site-01', 'Stores – Tag stock', 'Available', 18],
  ['BC-200191', 'Barcode', 'Barcode Label', 'site-01', 'Stores – Tag stock', 'Available', 18],
  ['QR-000050', 'QR Code', 'QR Label', 'site-02', 'Security Desk', 'Available', 12],
  ['BLE-002020', 'BLE', 'Beacon', 'site-01', 'Stores – Tag stock', 'Available', 9],
  ['BLE-002021', 'BLE', 'Beacon', 'site-02', 'Stores – Tag stock', 'Available', 9],
  ['NFC-000020', 'NFC', 'Label', 'site-02', 'Admin Office', 'Available', 6],
  ['RFID-100150', 'Passive RFID', 'Hard Tag', 'site-01', 'Scrap bin', 'Inactive', 520],
  ['BC-200150', 'Barcode', 'Barcode Label', 'site-02', 'Scrap bin', 'Inactive', 610],
  ['BLE-001990', 'BLE', 'Beacon', 'site-02', 'Returned to vendor', 'Inactive', 700],
];
for (const [id, tech, type, site, loc, status, days] of STOCK) ROWS.push([id, tech, type, null, site, loc, status, days, null]);
}

export const TAG_IDS: TagIdDto[] = ROWS.map(([tagId, tech, tagType, assetRef, siteId, location, status, regDays, seenMin], i) => {
  const a = assetByRef(assetRef);
  const site = siteById(siteId);
  const registered = isoDaysAgo(regDays);
  // two labels were printed with a bad value, so they fail validation
  const bad = tagId === 'BC-200107' || tagId === 'RFID-100192';
  return {
    id: `6650b8c7f6a9d0${String(i + 1).padStart(10, '0')}`,
    tagId,
    tagType,
    technology: tech,
    valueLabel: TAG_TECHNOLOGIES.find((t) => t.technology === tech)?.valueLabel ?? null,
    value: bad ? (tech === 'Barcode' ? '89012345' : 'E2801160') : valueOf(tech, tagId),
    registeredOn: registered,
    validation: bad ? 'Invalid' : 'Valid',
    validationMessage: bad ? (tech === 'Barcode' ? 'Barcode must be 12 or 13 digits' : 'EPC must be 24 hex characters (96-bit)') : null,
    assetRegistrationId: a?.regId ?? null,
    assetCode: a?.tag ?? null,
    assetName: a?.name ?? null,
    siteId: site?.id ?? null,
    siteName: site?.name ?? null,
    locationName: a ? a.zone : location,
    status,
    assignedAt: a ? isoDaysAgo(Math.max(1, regDays - 3)) : null,
    lastSeenAt: seenMin === null ? null : isoMinutesAgo(seenMin),
    createdBy: i % 2 ? 'priya.raman' : 'kavya.nair',
    createdAt: registered,
    clientId: 'demo-client',
    tenantId: 'demo-tenant',
  };
});


/**
 * Static demo tag audit trail (what /api/tag-ids/audit-trail and /api/tag-ids/{tagId}/history returned): registration,
 * assignment and last read of every tag, plus the reassignments, unassignments and deactivations that led to today's
 * registry. Tag Management appends to it on every change.
 */
export const TAG_EVENTS: TagEventDto[] = [];

let eventSeq = 0;

/** Records a tag event (newest first). */
export function recordTagEvent(e: Omit<TagEventDto, 'id'>): TagEventDto {
  const row: TagEventDto = { ...e, id: `6650e1a2b3c4d5${String(++eventSeq).padStart(10, '0')}` };
  TAG_EVENTS.push(row);
  return row;
}

const PEOPLE = ['priya.raman', 'kavya.nair', 'isha.verma', 'rahul.verma'];

TAG_IDS.forEach((t, i) => {
  const regDays = (Date.now() - Date.parse(t.registeredOn ?? '')) / 86_400_000;
  const by = t.createdBy ?? PEOPLE[i % PEOPLE.length];
  const base = { tagId: t.tagId, technology: t.technology, performedBy: by };
  recordTagEvent({ ...base, when: t.registeredOn ?? isoDaysAgo(30), event: 'Registered', details: `Registered as ${t.technology} ${t.tagType.toLowerCase()}`, assetRegistrationId: null, assetCode: null, assetName: null, statusAfter: 'Available' });
  if (t.validation === 'Invalid') {
    recordTagEvent({ ...base, when: isoDaysAgo(Math.max(0.5, regDays - 0.2)), event: 'Updated', details: `Validation failed: ${t.validationMessage ?? 'invalid value'}`, assetRegistrationId: null, assetCode: null, assetName: null, statusAfter: t.status, performedBy: 'System' });
  }
  if (t.assetRegistrationId && t.assignedAt) {
    // every fifth assigned tag sat on another asset first
    const prior = i % 5 === 0 ? DEMO_ASSETS[(i + 3) % DEMO_ASSETS.length] : null;
    const assignedDays = (Date.now() - Date.parse(t.assignedAt)) / 86_400_000;
    if (prior && prior.regId !== t.assetRegistrationId && regDays - assignedDays > 2) {
      const firstDays = regDays - 1;
      recordTagEvent({ ...base, when: isoDaysAgo(firstDays), event: 'Assigned', details: `Assigned to ${prior.name} (${prior.tag})`, assetRegistrationId: prior.regId, assetCode: prior.tag, assetName: prior.name, statusAfter: 'Assigned', performedBy: PEOPLE[(i + 1) % PEOPLE.length] });
      recordTagEvent({ ...base, when: t.assignedAt, event: 'Reassigned', details: `Reassigned from ${prior.tag} to ${t.assetName} (${t.assetCode})`, assetRegistrationId: t.assetRegistrationId, assetCode: t.assetCode ?? null, assetName: t.assetName, statusAfter: 'Assigned', performedBy: PEOPLE[(i + 2) % PEOPLE.length] });
    } else {
      recordTagEvent({ ...base, when: t.assignedAt, event: 'Assigned', details: `Assigned to ${t.assetName} (${t.assetCode})`, assetRegistrationId: t.assetRegistrationId, assetCode: t.assetCode ?? null, assetName: t.assetName, statusAfter: 'Assigned' });
    }
  }
  if (t.status === 'Inactive') {
    const was = DEMO_ASSETS[i % DEMO_ASSETS.length];
    recordTagEvent({ ...base, when: isoDaysAgo(regDays * 0.6), event: 'Assigned', details: `Assigned to ${was.name} (${was.tag})`, assetRegistrationId: was.regId, assetCode: was.tag, assetName: was.name, statusAfter: 'Assigned' });
    recordTagEvent({ ...base, when: isoDaysAgo(regDays * 0.2), event: 'Unassigned', details: `Unassigned from ${was.name} (${was.tag}): tag damaged`, assetRegistrationId: was.regId, assetCode: was.tag, assetName: was.name, statusAfter: 'Available', performedBy: 'isha.verma' });
    recordTagEvent({ ...base, when: isoDaysAgo(regDays * 0.2 - 0.01), event: 'Deactivated', details: t.locationName === 'Returned to vendor' ? 'Deactivated: returned to vendor (battery fault)' : 'Deactivated: tag damaged, moved to scrap', assetRegistrationId: null, assetCode: null, assetName: null, statusAfter: 'Inactive', performedBy: 'isha.verma' });
  }
  if (t.lastSeenAt) {
    recordTagEvent({ ...base, when: t.lastSeenAt, event: 'Read', details: t.siteName ? `Read at ${t.siteName}${t.locationName ? ' · ' + t.locationName : ''}` : 'Read by a reader', assetRegistrationId: t.assetRegistrationId, assetCode: t.assetCode ?? null, assetName: t.assetName, statusAfter: t.status, performedBy: 'System' });
  }
});

// a tag that was registered by mistake and deleted (it only remains in the audit trail)
recordTagEvent({ tagId: 'BC-200199', technology: 'Barcode', when: isoDaysAgo(21), event: 'Registered', details: 'Registered as Barcode barcode label', assetRegistrationId: null, assetCode: null, assetName: null, statusAfter: 'Available', performedBy: 'kavya.nair' });
recordTagEvent({ tagId: 'BC-200199', technology: 'Barcode', when: isoDaysAgo(20.8), event: 'Deleted', details: 'Deleted: duplicate label printed', assetRegistrationId: null, assetCode: null, assetName: null, statusAfter: null, performedBy: 'kavya.nair' });
