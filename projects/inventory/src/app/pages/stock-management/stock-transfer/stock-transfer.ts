import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  ArrowRightLeft, ChartColumn, CircleCheck, Copy, EllipsisVertical, Lock, LucideAngularModule, Package, Pencil, Play, Plus, Save, ScanBarcode,
  Settings, Trash2, Upload, Warehouse, Workflow, X, Check
} from 'lucide-angular';
import { CatalogItem, Crumb, MkPageHead, MkTimeline, MkToast, Toast, catalogItem, downloadCsv, itemIcon, nextId, num, sumBy } from '../../../kit';
import { Attachments, DocFile, ItemPicker, QtyStepper, ScanBar, hashQty, isoDate, workflowSteps } from '../stock-receipt/stock-doc';
import {
  DEFAULT_SETTINGS, SEED_DOC, SEED_STOCK, TRANSFER_POINTS, TRANSFER_TYPES, TransferDoc, TransferLine, TransferSettings, TransferStatus, USED_NUMBERS, WORKFLOW
} from './stock-transfer.data';
import { InventoryApi, LIVE } from '../../../api/inventory-api';
import { DocDto } from '../../../api/stock-docs';
import { DocKpis, DocPanel } from '../doc-panel';
import { loadStock, pointOf, stockAt } from '../../../api/stock-docs';
import { actOnTransfer, blankTransfer, deleteTransfer, saveTransfer, saveTransferSettings, transferOf } from './stock-transfer.api';

type Field = 'date' | 'from' | 'to' | 'type';

const clone = (d: TransferDoc): TransferDoc => ({ ...d, lines: d.lines.map((l) => ({ ...l })), files: [...d.files] });
const STAGE: Record<TransferStatus, number> = { Draft: 1, 'Pending Approval': 2, Approved: 3 };

@Component({
  selector: 'inv-stock-transfer',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkTimeline, MkToast, QtyStepper, ItemPicker, ScanBar, Attachments, DocPanel, DocKpis],
  templateUrl: './stock-transfer.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../stock-receipt/stock-doc.css', './stock-transfer.css']
})
export class StockTransferPage {
  private readonly toast = inject(Toast);
  private readonly api = inject(InventoryApi);

  protected readonly crumbs: Crumb[] = [
    { label: 'Inventory', link: '/inventory' },
    { label: 'Stock Management', link: '/inventory/stock-management' },
    { label: 'Stock Transfer' }
  ];
  protected readonly icons = {
    ArrowRightLeft, ChartColumn, Check, CircleCheck, Copy, EllipsisVertical, Lock, Package, Pencil, Play, Plus, Save, ScanBarcode, Settings, Trash2, Upload, Warehouse, Workflow, X
  };
  protected readonly types = TRANSFER_TYPES;
  protected readonly points = TRANSFER_POINTS;
  protected readonly icon = itemIcon;
  protected readonly num = num;

  private initial = clone(SEED_DOC);
  protected readonly doc = signal<TransferDoc>(clone(SEED_DOC));
  /** api mode: the document panel and key figures read the Inventory service */
  protected readonly live = LIVE;
  /** Bumped after a change so the key figures are read again */
  protected readonly kpiTick = signal(0);

  /**
   * After a step in the document panel (reject, cancel, reverse, attach …): the form shows the transfer as stored now;
   * a cancelled or reversed one leaves the screen for a new transfer.
   */
  protected afterDocChange(d: DocDto | null): void {
    this.kpiTick.update((n) => n + 1);
    void this.api.read(async () => {
      await loadStock(this.api);
      if (d && d.status !== 'Cancelled' && d.status !== 'Reversed') this.show(transferOf(d));
      else this.show(await blankTransfer(this.api));
    });
  }
  private readonly used = signal<string[]>([...USED_NUMBERS]);
  protected readonly tried = signal(false);
  protected readonly selected = signal(new Set<string>());
  protected readonly pickerOpen = signal(false);
  protected readonly scanOpen = signal(false);
  protected readonly menuOpen = signal(false);
  protected readonly confirmDelete = signal(false);
  protected readonly settingsOpen = signal(false);
  protected readonly settings = signal<TransferSettings>({ ...DEFAULT_SETTINGS });
  /** Working copy edited in the Settings drawer */
  protected readonly draftSettings = signal<TransferSettings>({ ...DEFAULT_SETTINGS });
  private readonly stock = SEED_STOCK;

  /** Submitted transfers are read-only until cancelled back to the draft */
  protected readonly locked = computed(() => this.doc().status !== 'Draft');
  protected readonly codes = computed(() => this.doc().lines.map((l) => l.code));
  protected readonly allSelected = computed(() => !!this.doc().lines.length && this.selected().size === this.doc().lines.length);
  protected readonly totals = computed(() => ({ items: this.doc().lines.length, qty: sumBy(this.doc().lines, (l) => l.qty) }));
  protected readonly workflow = computed(() => workflowSteps(WORKFLOW, STAGE[this.doc().status]));

  protected availableAt(location: string, code: string): number {
    if (!location) return 0;
    if (LIVE) return this.liveAvailable(location, code);
    return this.stock[`${location}|${code}`] ?? hashQty(`${location}|${code}`, 10, 150);
  }

  /** What already lies in a store is not moved again when its own warehouse is the source. */
  private liveAvailable(location: string, code: string): number {
    const at = pointOf(location);
    const to = pointOf(this.doc().to);
    const there = location === this.doc().from && !at.storeId && to.storeId && to.warehouseId === at.warehouseId ? stockAt(to, code).available : 0;
    return stockAt(at, code).available - there;
  }

  private show(d: TransferDoc): void {
    this.initial = clone(d);
    this.doc.set(clone(d));
    this.tried.set(false);
    this.selected.set(new Set());
  }

  private async store(): Promise<TransferDoc> {
    const saved = await saveTransfer(this.api, this.doc(), this.initial.files);
    this.show(saved);
    return saved;
  }

  protected readonly fieldErrors = computed(() => {
    const d = this.doc();
    const e: Partial<Record<Field, string>> = {};
    if (!d.date) e.date = 'Transfer date is required.';
    if (!d.from) e.from = 'Select the source warehouse/store.';
    if (!d.to) e.to = 'Select the destination warehouse/store.';
    else if (d.to === d.from) e.to = 'Destination must differ from the source.';
    if (!d.type) e.type = 'Select a transfer type.';
    return e;
  });

  protected readonly lineErrors = computed(() => {
    const d = this.doc();
    const errs: string[] = [];
    if (!d.lines.length) errs.push('Add at least one item.');
    const over = d.lines.filter((l) => l.qty > this.availableAt(d.from, l.code));
    if (over.length) errs.push(`Qty exceeds available stock at the source for ${over.map((l) => l.code).join(', ')}.`);
    const zero = d.lines.filter((l) => l.qty <= 0);
    if (zero.length) errs.push(`Enter a quantity for ${zero.map((l) => l.code).join(', ')}.`);
    return errs;
  });

  protected err(f: Field): string {
    return this.tried() || (f === 'to' && this.doc().to === this.doc().from) ? (this.fieldErrors()[f] ?? '') : '';
  }

  protected patch<K extends keyof TransferDoc>(key: K, value: TransferDoc[K]): void {
    this.doc.update((d) => ({ ...d, [key]: value }));
  }

  protected setLine(code: string, change: Partial<TransferLine>): void {
    this.doc.update((d) => ({ ...d, lines: d.lines.map((l) => (l.code === code ? { ...l, ...change } : l)) }));
  }

  protected lineOver(l: TransferLine): boolean {
    return l.qty > this.availableAt(this.doc().from, l.code);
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

  private lineFrom(i: CatalogItem, qty = 1, remarks = ''): TransferLine {
    return { code: i.code, name: i.name, spec: i.spec, uom: i.uom, qty, remarks };
  }

  protected addItems(items: CatalogItem[]): void {
    this.doc.update((d) => ({ ...d, lines: [...d.lines, ...items.map((i) => this.lineFrom(i))] }));
    this.pickerOpen.set(false);
    this.toast.show(`${items.length} item${items.length === 1 ? '' : 's'} added`);
  }

  protected scanned(i: CatalogItem): void {
    const line = this.doc().lines.find((l) => l.code === i.code);
    if (line) this.setLine(i.code, { qty: line.qty + 1 });
    else this.doc.update((d) => ({ ...d, lines: [...d.lines, this.lineFrom(i)] }));
    this.toast.show(line ? `${i.code}: qty is now ${line.qty + 1}` : `${i.code} – ${i.name} added`);
  }

  protected setFiles(files: DocFile[]): void {
    this.patch('files', files);
  }

  // ===== Header actions =====

  protected newTransfer(): void {
    if (LIVE) {
      void this.api.run(async () => {
        this.show(await blankTransfer(this.api));
        return `New transfer ${this.doc().no} started`;
      });
      return;
    }
    const no = nextId([...this.used(), this.doc().no], 'ST-', 6);
    this.used.update((u) => [...u, no]);
    this.initial = { no, date: isoDate(), from: '', to: '', type: this.settings().defaultType, reference: '', remarks: '', lines: [], files: [], status: 'Draft' };
    this.doc.set(clone(this.initial));
    this.tried.set(false);
    this.selected.set(new Set());
    this.toast.show(`New transfer ${no} started`);
  }

  protected exportCsv(): void {
    const d = this.doc();
    downloadCsv(`${d.no}-items`, ['Item Code', 'Item Name', 'UoM', 'Qty', 'Available Qty (From)', 'Available Qty (To)', 'Remarks'],
      d.lines.map((l) => [l.code, l.name, l.uom, l.qty, this.availableAt(d.from, l.code), this.availableAt(d.to, l.code), l.remarks]));
  }

  /** Import rows "Item Code, Qty, Remarks" (a header row is skipped); known codes update existing lines */
  protected importCsv(input: HTMLInputElement): void {
    const file = input.files?.[0];
    input.value = '';
    if (!file) return;
    file.text().then((text) => {
      let added = 0;
      let skipped = 0;
      const lines = this.doc().lines.map((l) => ({ ...l }));
      for (const row of text.split(/\r?\n/).filter((r) => r.trim())) {
        const [code = '', qty = '', remarks = ''] = row.split(',').map((c) => c.trim().replace(/^"|"$/g, ''));
        const item = catalogItem(code);
        if (!item) {
          if (!/item code/i.test(code)) skipped++;
          continue;
        }
        const q = Math.max(1, Math.floor(Number(qty) || 1));
        const existing = lines.find((l) => l.code === item.code);
        if (existing) Object.assign(existing, { qty: q, remarks: remarks || existing.remarks });
        else lines.push(this.lineFrom(item, q, remarks));
        added++;
      }
      this.patch('lines', lines);
      this.toast.show(`Imported ${added} item${added === 1 ? '' : 's'}${skipped ? `, ${skipped} unknown code${skipped === 1 ? '' : 's'} skipped` : ''}`);
    });
  }

  protected openSettings(): void {
    this.draftSettings.set({ ...this.settings() });
    this.settingsOpen.set(true);
  }

  protected setSetting<K extends keyof TransferSettings>(key: K, value: TransferSettings[K]): void {
    this.draftSettings.update((s) => ({ ...s, [key]: value }));
  }

  protected saveSettings(): void {
    if (LIVE) {
      void this.api.run(async () => {
        await saveTransferSettings(this.api, this.draftSettings());
        this.settings.set({ ...this.draftSettings() });
        Object.assign(DEFAULT_SETTINGS, this.settings());
        this.settingsOpen.set(false);
        return 'Transfer settings saved';
      });
      return;
    }
    this.settings.set({ ...this.draftSettings() });
    this.settingsOpen.set(false);
    this.toast.show('Transfer settings saved');
  }

  // ===== Document actions =====

  protected saveDraft(): void {
    this.tried.set(true);
    if (Object.keys(this.fieldErrors()).length) return this.toast.show('Fill in the required fields to save the draft');
    if (LIVE) {
      void this.api.run(async () => `${(await this.store()).no} saved as draft`);
      return;
    }
    this.initial = clone(this.doc());
    this.toast.show(`${this.doc().no} saved as draft`);
  }

  protected submit(): void {
    this.tried.set(true);
    if (Object.keys(this.fieldErrors()).length || this.lineErrors().length) return this.toast.show('Fix the highlighted errors before submitting');
    if (LIVE) {
      const units = this.totals().qty;
      this.menuOpen.set(false);
      void this.api.run(async () => {
        const { id } = await this.store();
        const sent = await actOnTransfer(this.api, id!, 'submit');
        this.show(sent);
        await loadStock(this.api);
        return sent.status === 'Approved' ? `${sent.no} approved – ${units} units transferred` : `${sent.no} submitted for approval`;
      });
      return;
    }
    const status: TransferStatus = this.settings().requireApproval ? 'Pending Approval' : 'Approved';
    this.patch('status', status);
    this.menuOpen.set(false);
    this.toast.show(status === 'Approved' ? `${this.doc().no} approved – ${this.totals().qty} units transferred` : `${this.doc().no} submitted for approval`);
  }

  protected approve(): void {
    if (LIVE) {
      void this.api.run(async () => {
        this.show(await actOnTransfer(this.api, this.doc().id!, 'approve'));
        await loadStock(this.api);
        return `${this.doc().no} approved by manager`;
      });
      return;
    }
    this.patch('status', 'Approved');
    this.toast.show(`${this.doc().no} approved by manager`);
  }

  protected cancel(): void {
    if (LIVE && this.doc().status === 'Pending Approval') {
      void this.api.run(async () => {
        this.show(await actOnTransfer(this.api, this.doc().id!, 'withdraw'));
        return `${this.doc().no} is a draft again`;
      });
      return;
    }
    this.doc.set(clone(this.initial));
    this.tried.set(false);
    this.selected.set(new Set());
    this.scanOpen.set(false);
    this.toast.show('Changes discarded');
  }

  protected duplicate(): void {
    const copy = clone(this.doc());
    if (LIVE) {
      this.menuOpen.set(false);
      void this.api.run(async () => {
        const blank = await blankTransfer(this.api);
        // Stored files belong to the original
        this.show({ ...copy, id: undefined, no: blank.no, date: blank.date, status: 'Draft', files: copy.files.map((f) => ({ ...f, id: undefined })) });
        return `Duplicated as ${blank.no}`;
      });
      return;
    }
    const no = nextId([...this.used(), copy.no], 'ST-', 6);
    this.used.update((u) => [...u, no]);
    this.initial = { ...copy, no, date: isoDate(), status: 'Draft' };
    this.doc.set(clone(this.initial));
    this.menuOpen.set(false);
    this.toast.show(`Duplicated as ${no}`);
  }

  protected deleteDoc(): void {
    const no = this.doc().no;
    this.menuOpen.set(false);
    this.confirmDelete.set(false);
    if (LIVE) {
      void this.api.run(async () => {
        await deleteTransfer(this.api, this.doc());
        this.show(await blankTransfer(this.api));
        return `${no} deleted`;
      });
      return;
    }
    this.newTransfer();
    this.toast.show(`${no} deleted`);
  }
}
