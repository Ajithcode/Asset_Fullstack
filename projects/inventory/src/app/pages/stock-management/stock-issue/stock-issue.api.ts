import { InventoryApi, dayOf, fill } from '../../../api/inventory-api';
import { DocDto, actOn, deleteDoc, docOptions, labelsOf, listDocs, loadStockForm, placeOf, saveDoc } from '../../../api/stock-docs';
import { isoDate } from '../stock-receipt/stock-doc';
import { ISSUE_HISTORY, ISSUE_TARGETS, IssueDoc, IssueLine, IssueRecord, PROJECTS, REFERENCES, RETURNS, ReturnRecord, SEED_DOC } from './stock-issue.data';

interface ReturnDto { returnNumber: string; returnDate: string; issueNumber: string; itemCode: string; itemName: string | null; quantity: number; uom: string | null; condition: string; reason: string }
interface RequestDto { requestNumber: string; referenceNo: string | null; itemName: string | null }

export async function loadIssues(api: InventoryApi): Promise<void> {
  // Nothing of the demo is left when the service cannot be read
  Object.assign(SEED_DOC, {
    id: undefined, no: '', date: isoDate(), type: 'General Issue', reference: '', warehouse: '', store: '', bin: '', issueToType: 'Work Order',
    issueTo: '', requestedBy: '', department: '', project: '', remarks: '', lines: [],
  } satisfies IssueDoc);
  fill(PROJECTS, []);
  fill(REFERENCES, []);
  Object.assign(ISSUE_TARGETS, { 'Work Order': [], User: [], Project: [] });
  const [docs, returns, options, requests] = await Promise.all([
    listDocs(api, 'stock-issues'),
    api.all<ReturnDto>('stock-management/stock-issues/returns'),
    docOptions(api, 'stock-issues'),
    api.all<RequestDto>('integration-wo-wip/material-requests', { status: 'Pending' }),
    loadStockForm(api),
  ]);
  fill(PROJECTS, options.projects.map((p) => p.value));
  fill(REFERENCES, [
    ...options.workOrders,
    ...requests.map((r) => ({ value: r.requestNumber, label: ['Material request', r.referenceNo, r.itemName].filter(Boolean).join(' · ') })),
  ]);
  ISSUE_TARGETS['Work Order'] = options.workOrders;
  ISSUE_TARGETS['User'] = options.people;
  ISSUE_TARGETS['Project'] = PROJECTS.map((p) => ({ value: p.split(' – ')[0], label: p.split(' – ').slice(1).join(' – ') || p }));
  fill(ISSUE_HISTORY, docs.map(recordOf));
  fill(RETURNS, returns.map((r): ReturnRecord => ({
    no: r.returnNumber, date: dayOf(r.returnDate), issueNo: r.issueNumber, code: r.itemCode, name: r.itemName ?? '', qty: r.quantity, uom: r.uom ?? '',
    condition: r.condition, reason: r.reason,
  })));
  SEED_DOC.no = options.nextNumber ?? '';
}

const linesOf = (d: DocDto): IssueLine[] => d.items.map((l) => ({ code: l.itemCode, name: l.itemName, spec: l.specification ?? '', uom: l.uom, qty: l.quantity, unitCost: l.unitCost }));

export function issueOf(d: DocDto): IssueDoc {
  if (d.project && !PROJECTS.includes(d.project)) PROJECTS.push(d.project);
  return {
    id: d.id, no: d.documentNumber, date: dayOf(d.documentDate), type: d.type ?? '', reference: d.referenceNo ?? '', ...labelsOf(d.warehouse), issueToType: d.issueToType ?? '',
    issueTo: d.issueTo ?? '', requestedBy: d.requestedBy ?? '', department: d.department ?? '', project: d.project ?? '', remarks: d.remarks ?? '', lines: linesOf(d),
  };
}

function recordOf(d: DocDto): IssueRecord {
  const status = d.displayStatus === 'Issued' ? 'Issued' : 'Draft';
  return {
    id: d.id, no: d.documentNumber, date: dayOf(d.documentDate), type: d.type ?? '', reference: d.referenceNo ?? '', bin: labelsOf(d.warehouse).bin,
    issueTo: `${d.issueToType ?? ''} · ${d.issueTo ?? ''}`, requestedBy: d.requestedBy ?? '', lines: linesOf(d), status, doc: status === 'Draft' ? issueOf(d) : undefined,
  };
}

export async function saveIssue(api: InventoryApi, d: IssueDoc): Promise<IssueDoc> {
  return issueOf(await saveDoc(api, 'stock-issues', d.id, {
    date: d.date, type: d.type, referenceNo: d.reference, issueToType: d.issueToType, issueTo: d.issueTo, requestedBy: d.requestedBy, department: d.department,
    project: d.project, remarks: d.remarks, from: placeOf(d.warehouse, d.store, d.bin), items: d.lines.map((l) => ({ itemCode: l.code, quantity: l.qty })),
  }));
}

export const postIssue = (api: InventoryApi, id: string) => actOn(api, 'stock-issues', id, 'post');
export const deleteIssue = (api: InventoryApi, id: string) => deleteDoc(api, 'stock-issues', id);

export async function returnIssued(api: InventoryApi, issueId: string, r: { code: string; qty: number; condition: string; reason: string }): Promise<string> {
  const saved = await api.post<ReturnDto>(`stock-management/stock-issues/${issueId}/returns`, { itemCode: r.code, quantity: r.qty, condition: r.condition, reason: r.reason });
  return saved.returnNumber;
}
