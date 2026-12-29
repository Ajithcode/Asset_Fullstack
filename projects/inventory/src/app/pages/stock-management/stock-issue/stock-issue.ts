import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DateScopeService } from 'shared-ui';
import {
  ChartColumn, Check, CircleAlert, CircleCheck, Download, FileText, History, Layers, LucideAngularModule, Package, Plus, Save, ScanBarcode, Search,
  SquareArrowOutUpRight, Trash2, Undo2, User, Workflow, X
} from 'lucide-angular';
import { CatalogItem, Crumb, MkCard, MkPageHead, MkTimeline, MkToast, Toast, inr, downloadCsv, itemIcon, nextId, num, sumBy } from '../../../kit';
import {
  ItemPicker, Lookup, QtyStepper, ScanBar, WAREHOUSE_NAMES, binsOf, hashQty, isoDate, isoLabel, money, storesOf, workflowSteps
} from '../stock-receipt/stock-doc';
import {
  DEPARTMENTS, ISSUE_HISTORY, ISSUE_TARGETS, ISSUE_TO_TYPES, ISSUE_TYPES, IssueDoc, IssueLine, IssueRecord, PROJECTS, REFERENCES, RETURNS,
  RETURN_CONDITIONS, ReturnRecord, SEED_DOC, SEED_STOCK, WORKFLOW
} from './stock-issue.data';
import { InventoryApi, LIVE } from '../../../api/inventory-api';
import { DocKpis, DocPanel } from '../doc-panel';
import { placeOf, stockAt } from '../../../api/stock-docs';
import { deleteIssue, loadIssues, postIssue, returnIssued, saveIssue } from './stock-issue.api';

type Tab = 'issue' | 'history' | 'return';
type HeaderField = 'date' | 'type' | 'warehouse' | 'store' | 'bin' | 'issueToType' | 'issueTo';

const clone = (d: IssueDoc): IssueDoc => ({ ...d, lines: d.lines.map((l) => ({ ...l })) });
const stockKey = (bin: string, code: string) => `${bin}|${code}`;

@Component({
  selector: 'inv-stock-issue',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkCard, MkTimeline, MkToast, QtyStepper, Lookup, ItemPicker, ScanBar, DocPanel, DocKpis],
  templateUrl: './stock-issue.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../stock-receipt/stock-doc.css', './stock-issue.css']
})
export class StockIssuePage {
  private readonly toast = inject(Toast);
  private readonly api = inject(InventoryApi);
  /** Date range chosen in the header (issue history and returns, by date) */
  private readonly dateScope = inject(DateScopeService);

  protected readonly crumbs: Crumb[] = [
    { label: 'Inventory', link: '/inventory' },
    { label: 'Stock Management', link: '/inventory/stock-management' },
    { label: 'Stock Issue' }
  ];
  protected readonly icons = {
    ChartColumn, Check, CircleAlert, CircleCheck, Download, FileText, History, Layers, Package, Plus, Save, ScanBarcode, Search, SquareArrowOutUpRight, Trash2, Undo2, User, Workflow, X
  };
  protected readonly types = ISSUE_TYPES;
  protected readonly issueToTypes = ISSUE_TO_TYPES;
  protected readonly departments = DEPARTMENTS;
  protected readonly projects = PROJECTS;
  protected readonly references = REFERENCES;
  protected readonly conditions = RETURN_CONDITIONS;
  protected readonly warehouses = WAREHOUSE_NAMES;
  protected readonly icon = itemIcon;
  protected readonly money = money;
  protected readonly inr = inr;
  protected readonly num = num;
  protected readonly dateOf = isoLabel;

  protected readonly tab = signal<Tab>('issue');
  /** api mode: the document panel and key figures read the Inventory service */
  protected readonly live = LIVE;
  /** Bumped after a change so the key figures are read again */
  protected readonly kpiTick = signal(0);

  /** After a step in the document panel (submit, approve, reject, cancel, reverse, attach …): lists and figures are read again */
  protected afterDocChange(): void {
    void this.api.read(async () => {
      await this.reload();
      this.kpiTick.update((n) => n + 1);
    });
  }

  /** Stock on hand per bin + item; posting an issue deducts, a return adds back */
  private readonly stock = signal<Record<string, number>>({ ...SEED_STOCK });

  protected available(code: string, bin = this.doc().bin): number {
    if (LIVE) return stockAt(placeOf(this.doc().warehouse, this.doc().store, bin), code).available;
    return this.stock()[stockKey(bin, code)] ?? hashQty(stockKey(bin, code), 6, 120);
  }

  // ===== Issue form =====
  private initial = clone(SEED_DOC);
  protected readonly doc = signal<IssueDoc>(clone(SEED_DOC));
  protected readonly tried = signal(false);
  protected readonly selected = signal(new Set<string>());
  protected readonly activeCode = signal(SEED_DOC.lines[0]?.code ?? '');
  protected readonly pickerOpen = signal(false);
  protected readonly scanOpen = signal(false);

  protected readonly stores = computed(() => storesOf(this.doc().warehouse));
  protected readonly bins = computed(() => binsOf(this.doc().warehouse, this.doc().store));
  protected readonly targets = computed(() => ISSUE_TARGETS[this.doc().issueToType] ?? []);
  protected readonly codes = computed(() => this.doc().lines.map((l) => l.code));
  protected readonly allSelected = computed(() => !!this.doc().lines.length && this.selected().size === this.doc().lines.length);

  protected readonly totals = computed(() => {
    const lines = this.doc().lines;
    return { items: lines.length, qty: sumBy(lines, (l) => l.qty), value: sumBy(lines, (l) => l.qty * l.unitCost) };
  });

  /** Stock Availability card: the clicked row (or the first one) */
  protected readonly active = computed(() => {
    const lines = this.doc().lines;
    const line = lines.find((l) => l.code === this.activeCode()) ?? lines[0];
    if (!line) return null;
    const avail = this.available(line.code);
    return { line, avail, balance: avail - line.qty, ok: line.qty <= avail };
  });

  protected readonly fieldErrors = computed(() => {
    const d = this.doc();
    const e: Partial<Record<HeaderField, string>> = {};
    if (!d.date) e.date = 'Issue date is required.';
    if (!d.type) e.type = 'Select an issue type.';
    if (!d.warehouse) e.warehouse = 'Select a warehouse.';
    if (!d.store) e.store = 'Select a store.';
    if (!d.bin) e.bin = 'Select a bin.';
    if (!d.issueToType) e.issueToType = 'Select who the items are issued to.';
    if (!d.issueTo.trim()) e.issueTo = `Enter the ${d.issueToType || 'recipient'}.`;
    return e;
  });

  protected readonly lineErrors = computed(() => {
    const lines = this.doc().lines;
    const errs: string[] = [];
    if (!lines.length) errs.push('Add at least one item.');
    const over = lines.filter((l) => l.qty > this.available(l.code));
    if (over.length) errs.push(`Issue qty exceeds available stock for ${over.map((l) => l.code).join(', ')}.`);
    const zero = lines.filter((l) => l.qty <= 0);
    if (zero.length) errs.push(`Enter an issue qty for ${zero.map((l) => l.code).join(', ')}.`);
    return errs;
  });

  protected readonly workflow = computed(() => workflowSteps(WORKFLOW, this.doc().lines.length ? 1 : 0));

  protected err(f: HeaderField): string {
    return this.tried() ? (this.fieldErrors()[f] ?? '') : '';
  }

  protected patch<K extends keyof IssueDoc>(key: K, value: IssueDoc[K]): void {
    this.doc.update((d) => {
      const next = { ...d, [key]: value };
      if (key === 'warehouse') { next.store = ''; next.bin = ''; }
      if (key === 'store') next.bin = '';
      if (key === 'issueToType') next.issueTo = '';
      return next;
    });
  }

  protected lineMsg(l: IssueLine): { tone: 'bad' | 'warn'; text: string } | null {
    const avail = this.available(l.code);
    if (l.qty > avail) return { tone: 'bad', text: `Exceeds available (${avail})` };
    if (l.qty <= 0) return { tone: 'warn', text: 'Enter a quantity' };
    return null;
  }

  protected setQty(code: string, qty: number): void {
    this.doc.update((d) => ({ ...d, lines: d.lines.map((l) => (l.code === code ? { ...l, qty } : l)) }));
    this.activeCode.set(code);
  }

  protected removeLine(code: string): void {
    this.doc.update((d) => ({ ...d, lines: d.lines.filter((l) => l.code !== code) }));
    this.toggleSelect(code, false);
  }

  protected removeSelected(): void {
    const sel = this.selected();
    this.doc.update((d) => ({ ...d, lines: d.lines.filter((l) => !sel.has(l.code)) }));
    this.toast.show(`${sel.size} item${sel.size === 1 ? '' : 's'} removed`);
    this.selected.set(new Set());
  }

  protected toggleSelect(code: string, on: boolean): void {
    const next = new Set(this.selected());
    if (on) next.add(code);
    else next.delete(code);
    this.selected.set(next);
  }

  protected toggleAll(on: boolean): void {
    this.selected.set(new Set(on ? this.codes() : []));
  }

  private lineFrom(i: CatalogItem): IssueLine {
    return { code: i.code, name: i.name, spec: i.spec, uom: i.uom, qty: 1, unitCost: i.unitCost };
  }

  protected addItems(items: CatalogItem[]): void {
    this.doc.update((d) => ({ ...d, lines: [...d.lines, ...items.map((i) => this.lineFrom(i))] }));
    this.pickerOpen.set(false);
    if (items.length) this.activeCode.set(items[0].code);
    this.toast.show(`${items.length} item${items.length === 1 ? '' : 's'} added`);
  }

  protected scanned(i: CatalogItem): void {
    const line = this.doc().lines.find((l) => l.code === i.code);
    if (line) this.setQty(i.code, line.qty + 1);
    else {
      this.doc.update((d) => ({ ...d, lines: [...d.lines, this.lineFrom(i)] }));
      this.activeCode.set(i.code);
    }
    this.toast.show(line ? `${i.code}: issue qty is now ${line.qty + 1}` : `${i.code} – ${i.name} added`);
  }

  // ===== Header actions =====

  protected saveDraft(): void {
    this.tried.set(true);
    if (Object.keys(this.fieldErrors()).length) return this.toast.show('Fill in the required fields to save the draft');
    if (LIVE) {
      void this.api.run(async () => {
        const no = await this.store();
        await this.reload();
        this.historyNo.set(no);
        return `${no} saved as draft`;
      });
      return;
    }
    this.upsertHistory('Draft');
    this.toast.show(`${this.doc().no} saved as draft`);
  }

  protected cancel(): void {
    this.doc.set(clone(this.initial));
    this.tried.set(false);
    this.selected.set(new Set());
    this.scanOpen.set(false);
    this.toast.show('Changes discarded');
  }

  protected post(): void {
    this.tried.set(true);
    if (Object.keys(this.fieldErrors()).length || this.lineErrors().length) return this.toast.show('Fix the highlighted errors before posting');
    const d = this.doc();
    if (LIVE) {
      const units = this.totals().qty;
      void this.api.run(async () => {
        const no = await this.store();
        try {
          await postIssue(this.api, this.doc().id!);
        } finally {
          await this.reload();
        }
        this.historyNo.set(no);
        this.startNew();
        return `${no} posted – ${units} units issued to ${d.issueTo}`;
      });
      return;
    }
    this.stock.update((s) => {
      const next = { ...s };
      for (const l of d.lines) next[stockKey(d.bin, l.code)] = this.available(l.code) - l.qty;
      return next;
    });
    this.upsertHistory('Issued');
    this.toast.show(`${d.no} posted – ${this.totals().qty} units issued to ${d.issueTo}`);
    const no = nextId([d.no, ...this.history().map((h) => h.no)], 'SI-', 6);
    this.initial = { ...clone(d), no, date: isoDate(), reference: '', issueTo: '', remarks: '', lines: [] };
    this.doc.set(clone(this.initial));
    this.tried.set(false);
    this.selected.set(new Set());
  }

  /** Saves the form as a draft; its number. The form then holds the saved document, so saving again updates it. */
  private async store(): Promise<string> {
    const saved = await saveIssue(this.api, this.doc());
    this.initial = clone(saved);
    this.doc.set(clone(saved));
    return saved.no;
  }

  private async reload(): Promise<void> {
    await loadIssues(this.api);
    this.history.set(ISSUE_HISTORY.map((h) => ({ ...h, lines: [...h.lines] })));
    this.returns.set([...RETURNS]);
  }

  private startNew(): void {
    this.initial = { ...clone(this.doc()), id: undefined, no: SEED_DOC.no, date: isoDate(), reference: '', issueTo: '', remarks: '', lines: [] };
    this.doc.set(clone(this.initial));
    this.tried.set(false);
    this.selected.set(new Set());
  }

  private upsertHistory(status: IssueRecord['status']): void {
    const d = this.doc();
    const rec: IssueRecord = {
      no: d.no, date: d.date, type: d.type, reference: d.reference, bin: d.bin, issueTo: `${d.issueToType} · ${d.issueTo}`,
      requestedBy: d.requestedBy, lines: d.lines.map((l) => ({ ...l })), status, doc: status === 'Draft' ? clone(d) : undefined
    };
    this.history.update((h) => [rec, ...h.filter((x) => x.no !== d.no)]);
    this.historyNo.set(d.no);
  }

  // ===== Issue History =====
  protected readonly history = signal<IssueRecord[]>(ISSUE_HISTORY.map((h) => ({ ...h, lines: [...h.lines] })));
  protected readonly hq = signal('');
  protected readonly historyNo = signal(ISSUE_HISTORY[0]?.no ?? '');
  protected readonly historyRows = computed(() => {
    const q = this.hq().trim().toLowerCase();
    return this.history().filter((h) => this.dateScope.matches(h.date) && (!q || `${h.no} ${h.reference} ${h.issueTo} ${h.requestedBy} ${h.type}`.toLowerCase().includes(q)));
  });
  protected readonly historyRec = computed(() => this.history().find((h) => h.no === this.historyNo()) ?? null);
  protected readonly historySteps = computed(() => workflowSteps(WORKFLOW, this.historyRec()?.status === 'Issued' ? 3 : 0));

  protected qtyOf(r: IssueRecord): number {
    return sumBy(r.lines, (l) => l.qty);
  }

  protected valueOf(r: IssueRecord): number {
    return sumBy(r.lines, (l) => l.qty * l.unitCost);
  }

  protected resume(r: IssueRecord): void {
    if (!r.doc) return;
    this.initial = clone(r.doc);
    this.doc.set(clone(r.doc));
    this.tried.set(false);
    this.tab.set('issue');
    this.toast.show(`Draft ${r.no} opened`);
  }

  protected deleteDraft(r: IssueRecord): void {
    if (LIVE) {
      void this.api.run(async () => {
        await deleteIssue(this.api, r.id!);
        await this.reload();
        if (this.doc().id === r.id) this.startNew();
        return `Draft ${r.no} deleted`;
      });
      return;
    }
    this.history.update((h) => h.filter((x) => x.no !== r.no));
    this.toast.show(`Draft ${r.no} deleted`);
  }

  protected exportHistory(): void {
    downloadCsv('issue-history', ['Issue No.', 'Date', 'Type', 'Reference', 'Issued To', 'Requested By', 'Items', 'Qty', 'Value (INR)', 'Status'],
      this.historyRows().map((h) => [h.no, isoLabel(h.date), h.type, h.reference, h.issueTo, h.requestedBy, h.lines.length, this.qtyOf(h), this.valueOf(h).toFixed(2), h.status]));
  }

  // ===== Return (GRN) =====
  protected readonly returns = signal<ReturnRecord[]>([...RETURNS]);
  /** Returns made in the header date range (the return form checks against all of them) */
  protected readonly returnRows = computed(() => this.dateScope.filter(this.returns(), (r) => r.date));
  protected readonly issued = computed(() => this.history().filter((h) => h.status === 'Issued'));
  protected readonly rIssue = signal('');
  protected readonly rCode = signal('');
  protected readonly rQty = signal(1);
  protected readonly rCondition = signal(RETURN_CONDITIONS[0]);
  protected readonly rReason = signal('');
  protected readonly rTried = signal(false);

  protected readonly rLines = computed(() => this.issued().find((h) => h.no === this.rIssue())?.lines ?? []);
  /** Issued qty minus what has already been returned for that issue line */
  protected readonly rMax = computed(() => {
    const line = this.rLines().find((l) => l.code === this.rCode());
    if (!line) return 0;
    const back = sumBy(this.returns().filter((r) => r.issueNo === this.rIssue() && r.code === line.code), (r) => r.qty);
    return Math.max(0, line.qty - back);
  });
  protected readonly rErrors = computed(() => {
    const e: Record<string, string> = {};
    if (!this.rIssue()) e['issue'] = 'Select an issue.';
    if (!this.rCode()) e['code'] = 'Select an item.';
    else if (this.rMax() === 0) e['qty'] = 'All issued quantity has already been returned.';
    else if (this.rQty() < 1 || this.rQty() > this.rMax()) e['qty'] = `Return qty must be between 1 and ${this.rMax()}.`;
    if (!this.rReason().trim()) e['reason'] = 'Enter a reason.';
    return e;
  });
  protected readonly returnedQty = computed(() => sumBy(this.returnRows(), (r) => r.qty));

  protected rErr(k: string): string {
    return this.rTried() ? (this.rErrors()[k] ?? '') : '';
  }

  protected pickIssue(no: string): void {
    this.rIssue.set(no);
    this.rCode.set('');
    this.rQty.set(1);
  }

  protected addReturn(): void {
    this.rTried.set(true);
    if (Object.keys(this.rErrors()).length) return;
    const issue = this.issued().find((h) => h.no === this.rIssue())!;
    const line = issue.lines.find((l) => l.code === this.rCode())!;
    if (LIVE) {
      const back = { code: line.code, qty: this.rQty(), condition: this.rCondition(), reason: this.rReason().trim() };
      void this.api.run(async () => {
        const no = await returnIssued(this.api, issue.id!, back);
        await this.reload();
        this.rCode.set('');
        this.rQty.set(1);
        this.rReason.set('');
        this.rTried.set(false);
        return `${no}: ${back.qty} ${line.uom} of ${line.name} returned`;
      });
      return;
    }
    const rec: ReturnRecord = {
      no: nextId(this.returns().map((r) => r.no), 'RT-', 6), date: isoDate(), issueNo: issue.no, code: line.code, name: line.name,
      qty: this.rQty(), uom: line.uom, condition: this.rCondition(), reason: this.rReason().trim()
    };
    this.returns.update((r) => [rec, ...r]);
    // Only items in good condition go back on the shelf
    if (rec.condition.startsWith('Good') || rec.condition.startsWith('Unused')) {
      this.stock.update((s) => ({ ...s, [stockKey(issue.bin, line.code)]: this.available(line.code, issue.bin) + rec.qty }));
    }
    this.toast.show(`${rec.no}: ${rec.qty} ${rec.uom} of ${rec.name} returned`);
    this.rCode.set('');
    this.rQty.set(1);
    this.rReason.set('');
    this.rTried.set(false);
  }

  protected exportReturns(): void {
    downloadCsv('stock-returns', ['Return No.', 'Date', 'Issue No.', 'Item Code', 'Item', 'Qty', 'UoM', 'Condition', 'Reason'],
      this.returnRows().map((r) => [r.no, isoLabel(r.date), r.issueNo, r.code, r.name, r.qty, r.uom, r.condition, r.reason]));
  }
}
