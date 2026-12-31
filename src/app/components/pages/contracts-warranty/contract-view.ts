import { Amc, ExpiryRow, Warranty, WStatus } from './cw.data';
import { AssetRef, ContractDto, daysUntil, displayStatus, fmtDay, isoDay, monthsBetween, remainingText, typeLabel } from './contracts.api';

/**
 * Maps Contracts-service records (GET /api/asset-contracts) onto the view rows the Contracts & Warranty pages already
 * render. Fields the API does not hold (SLA, claims, service visits, compliance) are left empty ('—' / 0) and the
 * pages hide the panels built on them in api mode.
 */

const ICON: Record<string, string> = { Warranty: '🛡️', AMC: '🔧', Service: '🛠️', Lease: '📄', Rental: '📄', Loan: '📄', Insurance: '📑' };

function assetsOf(c: ContractDto, assets: Map<string, AssetRef>): AssetRef[] {
  return c.assetIds.map((id) => assets.get(id) ?? { id, regId: id, tag: id, name: id, category: '', site: '', status: '', manufacturer: '' });
}
const more = (n: number) => (n > 1 ? ` +${n - 1}` : '');

function action(status: string): string {
  switch (status) {
    case 'Draft': return 'Activate';
    case 'Expired': return 'Renew Now';
    case 'Expiring': return 'Review & Renew';
    default: return '—';
  }
}

/** Renewal due: end date minus the notice period (or the end date when there is none). */
export function renewalDue(c: ContractDto): string {
  const end = isoDay(c.endDate);
  if (!end) return '—';
  if (!c.noticeDays) return fmtDay(end);
  const [y, m, d] = end.split('-').map(Number);
  const due = new Date(y, m - 1, d - c.noticeDays);
  return fmtDay(`${due.getFullYear()}-${String(due.getMonth() + 1).padStart(2, '0')}-${String(due.getDate()).padStart(2, '0')}`);
}

export function toWarranty(c: ContractDto, assets: Map<string, AssetRef>): Warranty {
  const list = assetsOf(c, assets);
  const first = list[0];
  const status = displayStatus(c) as WStatus;
  return {
    id: c.id, assetId: (first?.tag ?? '—') + more(list.length), asset: (first?.name ?? '—') + more(list.length), icon: ICON[c.contractType] ?? '📦',
    category: first?.category ?? '', manufacturer: c.counterparty, location: first?.site ?? '', warrantyNo: c.contractNumber,
    start: fmtDay(c.startDate), end: fmtDay(c.endDate), months: monthsBetween(c.startDate, c.endDate), status, type: c.title,
    coverage: c.terms || '—', remaining: remainingText(c), provider: c.counterparty, sla: '—', contractNo: c.contractNumber,
    contractType: typeLabel(c.contractType), claims: 0, renewalDue: renewalDue(c), action: action(status)
  };
}

export function toAmc(c: ContractDto, assets: Map<string, AssetRef>): Amc {
  const list = assetsOf(c, assets);
  const first = list[0];
  const category = first?.category ?? '';
  return {
    id: c.id, no: c.contractNumber, name: c.title, icon: ICON[c.contractType] ?? '📦', vendor: c.counterparty,
    scope: `${category || 'Assets'} (${list.length} Unit${list.length === 1 ? '' : 's'})`, type: typeLabel(c.contractType),
    start: fmtDay(c.startDate), end: fmtDay(c.endDate), months: monthsBetween(c.startDate, c.endDate), value: c.value ?? 0,
    status: displayStatus(c) as WStatus, nextService: '—', assetType: category, location: first?.site ?? '', sla: '—',
    compliance: 0, onTimeResponse: 0, onTimeResolution: 0, visits: 0, breaches: 0, serviceType: '—'
  };
}

/** GET /api/asset-contracts/expiring rows for the Expiry & Renewal page; renewal tracking is not stored by the API. */
export function toExpiry(c: ContractDto, assets: Map<string, AssetRef>): ExpiryRow {
  const list = assetsOf(c, assets);
  const first = list[0];
  const endIso = c.direction === 'In' && c.returnDueDate && (!c.endDate || c.returnDueDate < c.endDate) ? c.returnDueDate : c.endDate;
  return {
    id: c.id, no: c.contractNumber, type: typeLabel(c.contractType) as ExpiryRow['type'],
    asset: first ? `${first.tag} – ${first.name}${more(list.length)}` : c.title, vendor: c.counterparty, start: fmtDay(c.startDate),
    end: fmtDay(endIso), days: daysUntil(endIso) ?? 0, renewal: 'Not Initiated', autoRenew: false, value: c.value ?? 0, location: first?.site ?? ''
  };
}
