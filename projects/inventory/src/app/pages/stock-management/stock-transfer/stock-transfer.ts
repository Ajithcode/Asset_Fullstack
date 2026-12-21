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

type Field = 'date' | 'from' | 'to' | 'type';

const clone = (d: TransferDoc): TransferDoc => ({ ...d, lines: d.lines.map((l) => ({ ...l })), files: [...d.files] });
const STAGE: Record<TransferStatus, number> = { Draft: 1, 'Pending Approval': 2, Approved: 3 };

@Component({
  selector: 'inv-stock-transfer',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkTimeline, MkToast, QtyStepper, ItemPicker, ScanBar, Attachments],
  templateUrl: './stock-transfer.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../stock-receipt/stock-doc.css', './stock-transfer.css']
})
export class StockTransferPage {
  private readonly toast = inject(Toast);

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
    return this.stock[`${location}|${code}`] ?? hashQty(`${location}|${code}`, 10, 150);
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
    this.settings.set({ ...this.draftSettings() });
    this.settingsOpen.set(false);
    this.toast.show('Transfer settings saved');
  }

  // ===== Document actions =====

  protected saveDraft(): void {
    this.tried.set(true);
    if (Object.keys(this.fieldErrors()).length) return this.toast.show('Fill in the required fields to save the draft');
    this.initial = clone(this.doc());
    this.toast.show(`${this.doc().no} saved as draft`);
  }

  protected submit(): void {
    this.tried.set(true);
    if (Object.keys(this.fieldErrors()).length || this.lineErrors().length) return this.toast.show('Fix the highlighted errors before submitting');
    const status: TransferStatus = this.settings().requireApproval ? 'Pending Approval' : 'Approved';
    this.patch('status', status);
    this.menuOpen.set(false);
    this.toast.show(status === 'Approved' ? `${this.doc().no} approved – ${this.totals().qty} units transferred` : `${this.doc().no} submitted for approval`);
  }

  protected approve(): void {
    this.patch('status', 'Approved');
    this.toast.show(`${this.doc().no} approved by manager`);
  }

  protected cancel(): void {
    this.doc.set(clone(this.initial));
    this.tried.set(false);
    this.selected.set(new Set());
    this.scanOpen.set(false);
    this.toast.show('Changes discarded');
  }

  protected duplicate(): void {
    const copy = clone(this.doc());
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
    this.newTransfer();
    this.toast.show(`${no} deleted`);
  }
}
