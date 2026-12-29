import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DateScopeService } from 'shared-ui';
import {
  ChartColumn, Check, ClipboardList, Download, FileText, History, LucideAngularModule, MessageSquareText, Package, Plus, Save, ScanBarcode, Search, Trash2, Truck, Workflow, X
} from 'lucide-angular';
import { CatalogItem, Crumb, MkCard, MkPageHead, MkTimeline, MkToast, Toast, inr, catalogItem, downloadCsv, itemIcon, nextId, num, sumBy, toneOf } from '../../../kit';
import {
  Attachments, DocFile, ItemPicker, Lookup, LookupOption, QtyStepper, ScanBar, WAREHOUSE_NAMES, binsOf, isoDate, isoLabel, money, storesOf, workflowSteps
} from './stock-doc';
import {
  GRN_LIST, GrnRecord, PURCHASE_ORDERS, RECEIPT_HISTORY, RECEIPT_TYPES, ReceiptDoc, ReceiptLine, ReceiptRecord, SEED_DOC, SUPPLIERS, WORKFLOW
} from './stock-receipt.data';
import { InventoryApi, LIVE } from '../../../api/inventory-api';
import { DocKpis, DocPanel } from '../doc-panel';
import { advanceGrn, advanceReceipt, deleteReceipt, loadReceipts, postReceipt, saveReceipt } from './stock-receipt.api';

type Tab = 'receipt' | 'history' | 'grn';
type HeaderField = 'date' | 'type' | 'po' | 'supplier' | 'warehouse' | 'store' | 'bin';

const poOptions = (): LookupOption[] => PURCHASE_ORDERS.map((p) => ({ value: p.no, label: `${p.supplier} · ${p.lines.length} lines` }));

const clone = (d: ReceiptDoc): ReceiptDoc => ({ ...d, lines: d.lines.map((l) => ({ ...l })), files: [...d.files] });

@Component({
  selector: 'inv-stock-receipt',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkCard, MkTimeline, MkToast, QtyStepper, Lookup, ItemPicker, ScanBar, Attachments, DocPanel, DocKpis],
  templateUrl: './stock-receipt.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', './stock-doc.css', './stock-receipt.css']
})
export class StockReceiptPage {
  private readonly toast = inject(Toast);
  private readonly api = inject(InventoryApi);
  /** Date range chosen in the header (receipt history and GRNs, by date) */
  private readonly dateScope = inject(DateScopeService);

  protected readonly crumbs: Crumb[] = [
    { label: 'Inventory', link: '/inventory' },
    { label: 'Stock Management', link: '/inventory/stock-management' },
    { label: 'Stock Receipt' }
  ];
  protected readonly icons = { ChartColumn, Check, ClipboardList, Download, FileText, History, MessageSquareText, Package, Plus, Save, ScanBarcode, Search, Trash2, Truck, Workflow, X };
  protected readonly types = RECEIPT_TYPES;
  protected readonly warehouses = WAREHOUSE_NAMES;
  protected readonly suppliers = SUPPLIERS;
  protected poOptions: LookupOption[] = poOptions();
  protected readonly icon = itemIcon;
  protected readonly money = money;
  protected readonly inr = inr;
  protected readonly num = num;
  protected readonly dateOf = isoLabel;
  protected readonly toneOf = toneOf;

  protected readonly tab = signal<Tab>('receipt');
  /** api mode: the document panel and key figures read the Inventory service */
  protected readonly live = LIVE;
  /** Bumped after a change so the key figures are read again */
  protected readonly kpiTick = signal(0);

  /** After a step in the document panel (submit, reject, cancel, reverse, attach …): lists and figures are read again */
  protected afterDocChange(): void {
    void this.api.read(async () => {
      await this.reload();
      this.kpiTick.update((n) => n + 1);
    });
  }

  // ===== Receipt form =====
  /** Values the form returns to on Cancel (the document as it was opened) */
  private initial = clone(SEED_DOC);
  protected readonly doc = signal<ReceiptDoc>(clone(SEED_DOC));
  protected readonly tried = signal(false);
  protected readonly selected = signal(new Set<string>());
  protected readonly pickerOpen = signal(false);
  protected readonly scanOpen = signal(false);

  protected readonly stores = computed(() => storesOf(this.doc().warehouse));
  protected readonly bins = computed(() => binsOf(this.doc().warehouse, this.doc().store));

  protected readonly totals = computed(() => {
    const lines = this.doc().lines;
    return {
      items: lines.length,
      ordered: sumBy(lines, (l) => l.ordered),
      received: sumBy(lines, (l) => l.received),
      value: sumBy(lines, (l) => l.received * l.unitCost)
    };
  });

  protected readonly fieldErrors = computed(() => {
    const d = this.doc();
    const e: Partial<Record<HeaderField, string>> = {};
    if (!d.date) e.date = 'Receipt date is required.';
    if (!d.type) e.type = 'Select a receipt type.';
    if (!d.po.trim()) e.po = 'PO reference is required.';
    if (!d.supplier.trim()) e.supplier = 'Supplier is required.';
    if (!d.warehouse) e.warehouse = 'Select a warehouse.';
    if (!d.store) e.store = 'Select a store.';
    if (!d.bin) e.bin = 'Select a bin.';
    return e;
  });

  protected readonly lineErrors = computed(() => {
    const lines = this.doc().lines;
    const errs: string[] = [];
    if (!lines.length) errs.push('Add at least one item.');
    const over = lines.filter((l) => l.received > l.ordered);
    if (over.length) errs.push(`Received qty exceeds ordered qty for ${over.map((l) => l.code).join(', ')}.`);
    if (lines.length && !lines.some((l) => l.received > 0)) errs.push('Enter a received quantity for at least one item.');
    return errs;
  });

  // Received is done once any quantity has been received; Verified is then the current step
  protected readonly workflow = computed(() => workflowSteps(WORKFLOW, this.doc().lines.some((l) => l.received > 0) ? 1 : 0));

  protected err(f: HeaderField): string {
    return this.tried() ? (this.fieldErrors()[f] ?? '') : '';
  }

  protected patch<K extends keyof ReceiptDoc>(key: K, value: ReceiptDoc[K]): void {
    this.doc.update((d) => {
      const next = { ...d, [key]: value };
      // Cascading selects: a new warehouse clears store and bin, a new store clears bin
      if (key === 'warehouse') { next.store = ''; next.bin = ''; }
      if (key === 'store') next.bin = '';
      return next;
    });
  }

  protected loadPo(o: LookupOption): void {
    const po = PURCHASE_ORDERS.find((p) => p.no === o.value && o.label.startsWith(p.supplier)) ?? PURCHASE_ORDERS.find((p) => p.no === o.value);
    if (!po) return;
    const lines: ReceiptLine[] = po.lines.map((pl) => {
      const c = catalogItem(pl.code);
      return { code: pl.code, name: c?.name ?? pl.code, spec: c?.spec ?? '', uom: c?.uom ?? 'Nos', ordered: pl.ordered, received: pl.ordered, unitCost: pl.unitCost };
    });
    this.doc.update((d) => ({ ...d, po: po.no, supplier: po.supplier, lines }));
    this.selected.set(new Set());
    this.toast.show(`Loaded ${lines.length} lines from ${po.no}`);
  }

  protected lineMsg(l: ReceiptLine): { tone: 'bad' | 'warn'; text: string } | null {
    if (l.received > l.ordered) return { tone: 'bad', text: `Exceeds ordered qty (${l.ordered})` };
    if (l.received < l.ordered) return { tone: 'warn', text: `Short by ${l.ordered - l.received}` };
    return null;
  }

  protected setLine(code: string, change: Partial<ReceiptLine>): void {
    this.doc.update((d) => ({ ...d, lines: d.lines.map((l) => (l.code === code ? { ...l, ...change } : l)) }));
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
    this.selected.set(new Set(on ? this.doc().lines.map((l) => l.code) : []));
  }

  protected readonly codes = computed(() => this.doc().lines.map((l) => l.code));
  protected readonly allSelected = computed(() => !!this.doc().lines.length && this.selected().size === this.doc().lines.length);

  private lineFrom(i: CatalogItem): ReceiptLine {
    // Items outside the PO: ordered qty is entered on the line
    return { code: i.code, name: i.name, spec: i.spec, uom: i.uom, ordered: 1, received: 1, unitCost: i.unitCost, extra: true };
  }

  protected addItems(items: CatalogItem[]): void {
    this.doc.update((d) => ({ ...d, lines: [...d.lines, ...items.map((i) => this.lineFrom(i))] }));
    this.pickerOpen.set(false);
    this.toast.show(`${items.length} item${items.length === 1 ? '' : 's'} added`);
  }

  protected scanned(i: CatalogItem): void {
    const line = this.doc().lines.find((l) => l.code === i.code);
    if (line) {
      this.setLine(i.code, { received: line.received + 1 });
      this.toast.show(`${i.code}: received qty is now ${line.received + 1}`);
    } else {
      this.doc.update((d) => ({ ...d, lines: [...d.lines, this.lineFrom(i)] }));
      this.toast.show(`${i.code} – ${i.name} added`);
    }
  }

  protected setFiles(files: DocFile[]): void {
    this.patch('files', files);
  }

  // ===== Header actions =====

  protected saveDraft(): void {
    this.tried.set(true);
    if (Object.keys(this.fieldErrors()).length) return this.toast.show('Fill in the required fields to save the draft');
    if (LIVE) {
      void this.api.run(async () => {
        const no = await this.store();
        await this.reload();
        this.selectedNo.set(no);
        return `${no} saved as draft`;
      });
      return;
    }
    this.upsertHistory('Draft', 0);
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
    const t = this.totals();
    if (LIVE) {
      void this.api.run(async () => {
        const no = await this.store();
        try {
          await postReceipt(this.api, this.doc().id!);
        } finally {
          await this.reload();
        }
        this.selectedNo.set(no);
        this.startNew();
        return `${no} posted (${inr(t.value, 2)}) – sent for verification`;
      });
      return;
    }
    this.upsertHistory('Posted', 1);
    this.grns.update((g) => [
      { no: nextId(g.map((x) => x.no), 'GRN-', 6), date: d.date, receipt: d.no, po: d.po, supplier: d.supplier, warehouse: d.warehouse, items: t.items, value: t.value, status: 'Pending QC' },
      ...g
    ]);
    this.toast.show(`${d.no} posted (${inr(t.value, 2)}) – sent for verification`);
    this.startNew();
  }

  /** Saves the form as a draft; its number. The form then holds the saved document, so saving again updates it. */
  private async store(): Promise<string> {
    const saved = await saveReceipt(this.api, this.doc(), this.initial.files);
    this.initial = clone(saved);
    this.doc.set(clone(saved));
    return saved.no;
  }

  private async reload(): Promise<void> {
    await loadReceipts(this.api);
    this.poOptions = poOptions();
    this.history.set([...RECEIPT_HISTORY]);
    this.grns.set([...GRN_LIST]);
  }

  private startNew(): void {
    const d = this.doc();
    const no = LIVE ? SEED_DOC.no : nextId([d.no, ...this.history().map((h) => h.no)], 'SR-', 6);
    this.initial = { no, date: isoDate(), type: 'Purchase Receipt', po: '', supplier: '', warehouse: d.warehouse, store: d.store, bin: d.bin, remarks: '', lines: [], files: [] };
    this.doc.set(clone(this.initial));
    this.tried.set(false);
    this.selected.set(new Set());
  }

  private upsertHistory(status: ReceiptRecord['status'], stage: number): void {
    const d = this.doc();
    const t = this.totals();
    const rec: ReceiptRecord = {
      no: d.no, date: d.date, type: d.type, po: d.po, supplier: d.supplier, warehouse: d.warehouse,
      items: t.items, qty: t.received, value: t.value, status, stage, doc: status === 'Draft' ? clone(d) : undefined
    };
    this.history.update((h) => [rec, ...h.filter((x) => x.no !== d.no)]);
    this.selectedNo.set(d.no);
  }

  // ===== Receipt History =====
  protected readonly history = signal<ReceiptRecord[]>([...RECEIPT_HISTORY]);
  protected readonly hq = signal('');
  protected readonly hStatus = signal('');
  protected readonly selectedNo = signal(RECEIPT_HISTORY[0]?.no ?? '');
  protected readonly statuses = ['Draft', 'Posted', 'Approved'];

  protected readonly historyRows = computed(() => {
    const q = this.hq().trim().toLowerCase();
    return this.history().filter((h) => this.dateScope.matches(h.date) && (!this.hStatus() || h.status === this.hStatus()) && (!q || `${h.no} ${h.po} ${h.supplier} ${h.type}`.toLowerCase().includes(q)));
  });
  protected readonly selectedRec = computed(() => this.history().find((h) => h.no === this.selectedNo()) ?? null);
  protected readonly selectedSteps = computed(() => workflowSteps(WORKFLOW, this.selectedRec()?.stage ?? 0));
  protected readonly historyValue = computed(() => sumBy(this.historyRows(), (h) => h.value));

  protected advance(rec: ReceiptRecord): void {
    const stage = Math.min(3, rec.stage + 1);
    if (LIVE) {
      void this.api.run(async () => {
        await advanceReceipt(this.api, rec.id!, rec.stage);
        await this.reload();
        return `${rec.no} ${stage === 2 ? 'verified by supervisor' : 'approved by inventory'}`;
      });
      return;
    }
    this.history.update((h) => h.map((x) => (x.no === rec.no ? { ...x, stage, status: stage === 3 ? 'Approved' : x.status } : x)));
    this.toast.show(`${rec.no} ${stage === 2 ? 'verified by supervisor' : 'approved by inventory'}`);
  }

  protected resume(rec: ReceiptRecord): void {
    if (!rec.doc) return;
    this.initial = clone(rec.doc);
    this.doc.set(clone(rec.doc));
    this.tried.set(false);
    this.tab.set('receipt');
    this.toast.show(`Draft ${rec.no} opened`);
  }

  protected deleteDraft(rec: ReceiptRecord): void {
    if (LIVE) {
      void this.api.run(async () => {
        await deleteReceipt(this.api, rec.id!);
        await this.reload();
        if (this.doc().id === rec.id) this.startNew();
        return `Draft ${rec.no} deleted`;
      });
      return;
    }
    this.history.update((h) => h.filter((x) => x.no !== rec.no));
    this.toast.show(`Draft ${rec.no} deleted`);
  }

  protected exportHistory(): void {
    downloadCsv('receipt-history', ['Receipt No.', 'Date', 'Type', 'Reference', 'Supplier', 'Warehouse', 'Items', 'Qty', 'Value (INR)', 'Status'],
      this.historyRows().map((h) => [h.no, isoLabel(h.date), h.type, h.po, h.supplier, h.warehouse, h.items, h.qty, h.value.toFixed(2), h.status]));
  }

  // ===== GRN (Inbound) =====
  protected readonly grns = signal<GrnRecord[]>([...GRN_LIST]);
  protected readonly gq = signal('');
  protected readonly gStatus = signal('');
  protected readonly grnStatuses = ['Pending QC', 'Inspected', 'Completed'];
  protected readonly grnRows = computed(() => {
    const q = this.gq().trim().toLowerCase();
    return this.grns().filter((g) => this.dateScope.matches(g.date) && (!this.gStatus() || g.status === this.gStatus()) && (!q || `${g.no} ${g.receipt} ${g.po} ${g.supplier}`.toLowerCase().includes(q)));
  });
  protected readonly grnCounts = computed(() => this.grnStatuses.map((s) => ({ s, n: this.grns().filter((g) => g.status === s && this.dateScope.matches(g.date)).length })));

  protected grnTone(s: GrnRecord['status']): string {
    return s === 'Completed' ? 'green' : s === 'Inspected' ? 'blue' : 'amber';
  }

  protected advanceGrn(g: GrnRecord): void {
    const status: GrnRecord['status'] = g.status === 'Pending QC' ? 'Inspected' : 'Completed';
    if (LIVE) {
      void this.api.run(async () => {
        await advanceGrn(this.api, g.id!);
        await this.reload();
        return `${g.no} marked ${status}`;
      });
      return;
    }
    this.grns.update((all) => all.map((x) => (x.no === g.no ? { ...x, status } : x)));
    this.toast.show(`${g.no} marked ${status}`);
  }

  protected exportGrn(): void {
    downloadCsv('grn-inbound', ['GRN No.', 'Date', 'Receipt No.', 'Reference', 'Supplier', 'Warehouse', 'Items', 'Value (INR)', 'Status'],
      this.grnRows().map((g) => [g.no, isoLabel(g.date), g.receipt, g.po, g.supplier, g.warehouse, g.items, g.value.toFixed(2), g.status]));
  }
}
