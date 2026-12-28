import { InventoryApi, dayOf, fill } from '../../../api/inventory-api';
import { DocDto, FileRef, actOn, docOptions, filesOf, labelsOf, listDocs, loadStockForm, placeOf, saveDoc, stepAt } from '../../../api/stock-docs';
import { ITEM_CATALOG, dateTimeLabel } from '../../../kit';
import { WAREHOUSE_NAMES, isoDate } from '../stock-receipt/stock-doc';
import { ON_ORDER, PROJECTS, RESERVATION, RsvHeader, WAREHOUSES } from './reservation.data';

export type Reservation = Pick<typeof RESERVATION, 'id' | 'items' | 'attachments' | 'status' | 'stamps'> & { header: RsvHeader };

/** The screen shows one reservation: the newest one still open, else a new one. */
export async function loadReservation(api: InventoryApi): Promise<void> {
  // Nothing of the demo is left when the service cannot be read
  fill(WAREHOUSES, []);
  fill(PROJECTS, []);
  Object.assign(RESERVATION, blankReservation(null, 10));
  const [docs, options] = await Promise.all([listDocs(api, 'reservations'), docOptions(api, 'reservations'), loadStockForm(api)]);
  fill(WAREHOUSES, WAREHOUSE_NAMES);
  fill(PROJECTS, [...options.projects.map((p) => p.value), ...options.workOrders.map((w) => `${w.value} – ${w.label}`)]);
  for (const i of ITEM_CATALOG) ON_ORDER[i.code] = i.onOrder ?? 0;
  const open = docs.find((d) => ['Draft', 'Pending Approval', 'Rejected', 'Reserved'].includes(d.status));
  Object.assign(RESERVATION, open ? reservationOf(open) : blankReservation(options.nextNumber, api.settings?.reservation.defaultDays ?? 10), { approver: 'Manager' });
}

export async function newReservationDoc(api: InventoryApi, days: number): Promise<Reservation> {
  return blankReservation((await docOptions(api, 'reservations')).nextNumber, days);
}

function blankReservation(no: string | null, days: number): Reservation {
  const end = new Date();
  end.setDate(end.getDate() + Math.max(0, days - 1));
  return {
    id: undefined,
    header: { no: no ?? '', date: isoDate(), type: '', from: isoDate(), to: isoDate(end), requestedBy: '', department: '', project: '', warehouse: WAREHOUSES[0] ?? '', purpose: '' },
    items: [], attachments: [], status: 'Draft', stamps: { requestedAt: '', approvedAt: '', issuedAt: '' },
  };
}

const at = (iso: string) => (iso ? dateTimeLabel(new Date(iso)) : '');

export function reservationOf(d: DocDto): Reservation {
  const status = d.status === 'Reserved' ? 'Approved' : d.status === 'Issued' || d.status === 'Pending Approval' ? d.status : 'Draft';
  const held = status === 'Approved' || status === 'Issued';
  if (d.project && !PROJECTS.includes(d.project)) PROJECTS.push(d.project);
  return {
    id: d.id,
    header: {
      no: d.documentNumber, date: dayOf(d.documentDate), type: d.type ?? '', from: dayOf(d.requiredFrom), to: dayOf(d.requiredTo), requestedBy: d.requestedBy ?? '',
      department: d.department ?? '', project: d.project ?? '', warehouse: labelsOf(d.warehouse).warehouse, purpose: d.remarks ?? '',
    },
    // The screen shows "available" as what was free before this reservation, less what it takes
    items: d.items.map((l) => ({
      code: l.itemCode, name: l.itemName, spec: l.specification ?? '', uom: l.uom, onHand: l.availableQty + (held ? l.quantity : 0), reserveQty: l.quantity,
    })),
    attachments: filesOf(d), status,
    stamps: { requestedAt: status === 'Draft' ? '' : at(stepAt(d, 'Submitted')), approvedAt: held ? at(stepAt(d, 'Approved')) : '', issuedAt: status === 'Issued' ? at(stepAt(d, 'Issued')) : '' },
  };
}

export async function saveReservation(api: InventoryApi, r: Reservation, files: FileRef[], stored: FileRef[]): Promise<Reservation> {
  const h = r.header;
  return reservationOf(await saveDoc(api, 'reservations', r.id, {
    date: h.date, type: h.type, requiredFrom: h.from, requiredTo: h.to, requestedBy: h.requestedBy, department: h.department, project: h.project, remarks: h.purpose,
    from: placeOf(h.warehouse), items: r.items.map((l) => ({ itemCode: l.code, quantity: l.reserveQty })),
  }, files, stored));
}

export async function actOnReservation(api: InventoryApi, id: string, action: 'submit' | 'approve' | 'issue'): Promise<Reservation> {
  return reservationOf(await actOn(api, 'reservations', id, action));
}

export type DayState = 'reserved' | 'available' | 'na';

/** Days of a month on which the item is free, taken by reservations, or used up. */
export async function reservationCalendar(api: InventoryApi, code: string, warehouse: string, month: string): Promise<Record<string, DayState>> {
  const itemId = ITEM_CATALOG.find((i) => i.code === code)?.id;
  if (!itemId) return {};
  const c = await api.get<{ days: { date: string; status: string }[] }>('stock-management/reservations/calendar', { itemId, warehouseId: placeOf(warehouse).warehouseId, month });
  return Object.fromEntries(c.days.map((d) => [d.date, d.status === 'Reserved' ? 'reserved' : d.status === 'Available' ? 'available' : 'na']));
}
