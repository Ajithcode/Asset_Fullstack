import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DateScopeService } from 'shared-ui';
import {
  Barcode, Bell, Calendar, ChevronRight, CircleAlert, Download, EllipsisVertical, Eye, FileText, Funnel, History, Layers, LucideAngularModule,
  Network, Package, Pencil, Plus, Printer, Search, Settings, ShieldCheck, Trash2, TriangleAlert, Upload, X, Zap
} from 'lucide-angular';
import { CatalogItem, Crumb, ITEM_CATALOG, MkPageHead, MkToast, Toast, Tone, catalogItem, dateTimeLabel, downloadCsv, itemIcon, nextId, num, sumBy } from '../../kit';
import {
  BATCHES, BINS, Batch, BatchStatus, CATEGORIES, HISTORY, HistoryEvent, ITEM_INFO, ItemInfo, SERIAL_LINKS, SERIAL_STATUSES, SUPPLIERS, Serial,
  SerialStatus, TODAY, TRACE_COUNTS, TRACKING_METHODS, UOMS
} from './batch-lot-serial.data';
import { InventoryApi, LIVE, refusedNote } from '../../api/inventory-api';
import {
  BatchSummaryDto, ItemDetails, batchFormOptions, batchSummary, deleteBatch, deleteSerial, getBatch, getSerial, itemDetails, loadBatches, saveBatch, saveItemInfo, saveSerial,
  saveWarranty
} from './batch-lot-serial.api';

type Tab = 'batch' | 'serial' | 'history';
type ExpiryFilter = '' | 'expired' | 'within' | 'beyond';

interface BatchForm {
  id: string;
  mfg: string;
  exp: string;
  received: number | null;
  available: number | null;
  supplier: string;
  po: string;
}

interface SerialForm {
  serial: string;
  batchId: string;
  status: SerialStatus;
  location: string;
  linkedTo: string;
  warranty: string;
}

/** Shown while there are no items yet (api mode) */
const NO_ITEM: CatalogItem = { code: '', name: 'No items yet', spec: '', uom: '', category: '', type: 'Spare Part', unitCost: 0, icon: Package };

type FormErrors = Partial<Record<string, string>>;

const SERIAL_TONE: Record<SerialStatus, Tone> = { 'In Stock': 'green', Issued: 'blue', Reserved: 'purple', Scrapped: 'red' };
const BATCH_TONE: Record<BatchStatus, Tone> = { Active: 'green', 'Near Expiry': 'amber', Expired: 'red' };

function parseIso(iso: string): Date {
  return new Date(`${iso}T00:00:00`);
}

function isoOf(d: Date): string {
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
}

function addMonths(iso: string, months: number): string {
  const d = parseIso(iso);
  d.setMonth(d.getMonth() + months);
  return isoOf(d);
}

/** Minimal CSV parser (quoted fields, commas, newlines) */
function parseCsv(text: string): string[][] {
  const rows: string[][] = [];
  let row: string[] = [];
  let cell = '';
  let quoted = false;
  for (let i = 0; i < text.length; i++) {
    const c = text[i];
    if (quoted) {
      if (c === '"' && text[i + 1] === '"') { cell += '"'; i++; }
      else if (c === '"') quoted = false;
      else cell += c;
    } else if (c === '"') quoted = true;
    else if (c === ',') { row.push(cell); cell = ''; }
    else if (c === '\n' || c === '\r') {
      if (c === '\r' && text[i + 1] === '\n') i++;
      row.push(cell); rows.push(row); row = []; cell = '';
    } else cell += c;
  }
  if (cell || row.length) { row.push(cell); rows.push(row); }
  return rows.filter((r) => r.some((v) => v.trim()));
}

/**
 * One serial per received unit. Statuses follow the batch split (available / reserved / issued);
 * the 3rd and 4th serials are issued / reserved so the first rows read like the design.
 */
function generateSerials(b: Batch, prefix: string): Serial[] {
  const issued = Math.max(0, b.received - b.available - b.reserved);
  const statuses: SerialStatus[] = Array<SerialStatus>(b.received).fill('In Stock');
  let toIssue = issued;
  let toReserve = b.reserved;
  if (toIssue && b.received > 2) { statuses[2] = 'Issued'; toIssue--; }
  if (toReserve && b.received > 3) { statuses[3] = 'Reserved'; toReserve--; }
  for (let i = b.received - 1; i > 3 && (toIssue || toReserve); i--) {
    if (toIssue) { statuses[i] = 'Issued'; toIssue--; } else { statuses[i] = 'Reserved'; toReserve--; }
  }
  const seq = b.id.slice(-3);
  const warranty = addMonths(b.mfg, 24);
  return statuses.map((status, i) => {
    const serial = `${prefix}-${seq}-${String(i + 1).padStart(4, '0')}`;
    const fallback = status === 'Issued' ? 'WO-001231' : status === 'Reserved' ? 'PR-000789' : '';
    return {
      serial, batchId: b.id, status, warranty,
      location: status === 'Issued' ? '' : BINS[0],
      linkedTo: SERIAL_LINKS[serial] ?? fallback
    };
  });
}

@Component({
  selector: 'inv-batch-lot-serial',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkToast],
  templateUrl: './batch-lot-serial.html',
  styleUrls: ['../../shared/mnt-base.css', '../../kit/kit.css', './batch-lot-serial.css'],
  host: { '(document:click)': 'rowMenu.set(null)' }
})
export class BatchLotSerialPage {
  private readonly toast = inject(Toast);
  private readonly api = inject(InventoryApi);
  /** Date range chosen in the header (History tab, by event date) */
  private readonly dateScope = inject(DateScopeService);

  protected readonly crumbs: Crumb[] = [{ label: 'Inventory', link: '/inventory' }, { label: 'Batch / Lot / Serial Number' }];
  protected readonly catalog = ITEM_CATALOG;
  protected readonly categories = CATEGORIES;
  protected readonly trackingMethods = TRACKING_METHODS;
  protected readonly uoms = UOMS;
  protected readonly suppliers = SUPPLIERS;
  protected readonly serialStatuses = SERIAL_STATUSES;
  protected readonly bins = BINS;
  protected readonly num = num;
  protected readonly itemIcon = itemIcon;

  // ---- Data ----
  protected readonly infos = signal<ItemInfo[]>(ITEM_INFO.map((i) => ({ ...i })));
  protected readonly batches = signal<Batch[]>(BATCHES.map((b) => ({ ...b })));
  protected readonly serials = signal<Serial[]>(LIVE ? [] : BATCHES.flatMap((b) => generateSerials(b, ITEM_INFO.find((i) => i.code === b.itemCode)?.serialPrefix ?? b.itemCode.replace('-', ''))));
  /** Events recorded in this session (batch created, warranty updated...) */
  private readonly log = signal<HistoryEvent[]>([]);
  protected readonly nearMonths = signal(this.api.settings?.batchSerial.nearExpiryMonths ?? 12);
  /** Serials, history and counts of the selected item (api mode) */
  private readonly details = signal<ItemDetails | null>(null);
  /** Stock quantities of the selected item from GET batch-lot-serial/summary (api mode) */
  private readonly apiSummary = signal<BatchSummaryDto | null>(null);
  /** Serial number waiting for Delete to be confirmed, as read from GET batch-lot-serial/serials/{id} */
  protected readonly pendingSerialDelete = signal<Serial | null>(null);

  // ---- Selection / filters ----
  protected readonly itemCode = signal(LIVE ? BATCHES[0]?.itemCode ?? ITEM_CATALOG[0]?.code ?? '' : 'SP-000184');
  protected readonly tab = signal<Tab>('batch');
  protected readonly query = signal('');
  protected readonly expiryFilter = signal<ExpiryFilter>('');
  protected readonly statusFilter = signal<'' | BatchStatus>('');
  protected readonly selectedBatchId = signal(LIVE ? BATCHES[0]?.id ?? '' : 'LOT-2026-001');
  protected readonly checkedBatches = signal<Set<string>>(new Set());
  protected readonly checkedSerials = signal<Set<string>>(new Set());
  protected readonly rowMenu = signal<string | null>(null);
  protected readonly pendingDelete = signal<Batch | null>(null);
  protected readonly serialPage = signal(1);
  protected readonly serialPageSize = 5;
  protected readonly serialQuery = signal('');
  protected readonly serialStatusFilter = signal<'' | SerialStatus>('');
  protected readonly allSerialPage = signal(1);
  protected readonly allSerialPageSize = 10;

  // ---- Drawers ----
  protected readonly batchDrawer = signal<{ mode: 'add' | 'edit'; original: string } | null>(null);
  protected batchForm: BatchForm = this.blankBatch();
  protected readonly batchErrors = signal<FormErrors>({});
  protected readonly serialDrawer = signal(false);
  protected serialForm: SerialForm = this.blankSerial();
  protected readonly serialErrors = signal<FormErrors>({});
  protected readonly warrantyDrawer = signal(false);
  protected warrantyDate = '';
  protected warrantyScope: 'checked' | 'batch' = 'batch';
  protected readonly warrantyError = signal('');
  protected readonly settingsDrawer = signal(false);
  protected settingsMonths = 12;

  // ---- Item ----
  protected readonly item = computed(() => catalogItem(this.itemCode()) ?? ITEM_CATALOG[0] ?? NO_ITEM);
  protected readonly info = computed<ItemInfo>(() => this.infos().find((i) => i.code === this.itemCode()) ?? this.defaultInfo(this.itemCode()));

  constructor() {
    if (LIVE) void this.api.read(() => this.loadItem());
  }

  /** Reads what belongs to the selected item; an answer for an item that is no longer selected is dropped. */
  private async loadItem(): Promise<void> {
    const code = this.itemCode();
    const itemId = catalogItem(code)?.id;
    const [d, s] = await Promise.all([itemDetails(this.api, code), itemId ? batchSummary(this.api, itemId) : Promise.resolve(null)]);
    if (code !== this.itemCode()) return;
    this.details.set(d);
    this.apiSummary.set(s);
    this.serials.set(d?.serials ?? []);
    if (d) this.infos.update((list) => [...list.filter((i) => i.code !== code), d.info]);
  }

  private async reload(): Promise<void> {
    await Promise.all([loadBatches(this.api), this.loadItem()]);
    this.batches.set(BATCHES.map((b) => ({ ...b })));
  }

  // ---- Batches ----
  private readonly nearLimit = computed(() => addMonths(TODAY, this.nearMonths()));

  protected statusOf(b: Batch): BatchStatus {
    if (!b.exp) return 'Active';
    if (b.exp < TODAY) return 'Expired';
    return b.exp <= this.nearLimit() ? 'Near Expiry' : 'Active';
  }

  protected batchTone(b: Batch): Tone {
    return BATCH_TONE[this.statusOf(b)];
  }

  protected readonly itemBatches = computed(() => this.batches().filter((b) => b.itemCode === this.itemCode()));

  protected readonly filteredBatches = computed(() => {
    const q = this.query().trim().toLowerCase();
    const ex = this.expiryFilter();
    const st = this.statusFilter();
    const limit = this.nearLimit();
    return this.itemBatches().filter((b) =>
      (!q || `${b.id} ${b.supplier} ${b.po}`.toLowerCase().includes(q)) &&
      (!st || this.statusOf(b) === st) &&
      (!ex || (ex === 'expired' ? !!b.exp && b.exp < TODAY : ex === 'within' ? b.exp >= TODAY && b.exp <= limit : b.exp > limit)));
  });

  protected readonly selectedBatch = computed<Batch | null>(() => this.itemBatches().find((b) => b.id === this.selectedBatchId()) ?? this.itemBatches()[0] ?? null);
  protected readonly allBatchesChecked = computed(() => this.filteredBatches().length > 0 && this.filteredBatches().every((b) => this.checkedBatches().has(b.id)));

  // ---- Serials ----
  protected readonly itemSerials = computed(() => {
    const ids = new Set(this.itemBatches().map((b) => b.id));
    return this.serials().filter((s) => ids.has(s.batchId));
  });
  protected readonly batchSerials = computed(() => this.serials().filter((s) => s.batchId === this.selectedBatch()?.id));
  protected readonly serialPages = computed(() => Math.max(1, Math.ceil(this.batchSerials().length / this.serialPageSize)));
  protected readonly pagedSerials = computed(() => {
    const start = (Math.min(this.serialPage(), this.serialPages()) - 1) * this.serialPageSize;
    return this.batchSerials().slice(start, start + this.serialPageSize).map((s, i) => ({ s, n: start + i + 1 }));
  });
  protected readonly allPageChecked = computed(() => this.pagedSerials().length > 0 && this.pagedSerials().every((r) => this.checkedSerials().has(r.s.serial)));

  protected readonly filteredItemSerials = computed(() => {
    const q = this.serialQuery().trim().toLowerCase();
    const st = this.serialStatusFilter();
    return this.itemSerials().filter((s) => (!st || s.status === st) && (!q || `${s.serial} ${s.batchId} ${s.linkedTo} ${s.location}`.toLowerCase().includes(q)));
  });
  protected readonly allSerialPages = computed(() => Math.max(1, Math.ceil(this.filteredItemSerials().length / this.allSerialPageSize)));
  protected readonly pagedItemSerials = computed(() => {
    const start = (Math.min(this.allSerialPage(), this.allSerialPages()) - 1) * this.allSerialPageSize;
    return this.filteredItemSerials().slice(start, start + this.allSerialPageSize).map((s, i) => ({ s, n: start + i + 1 }));
  });

  // ---- Side panels ----
  protected readonly summary = computed(() => {
    const s = this.apiSummary();
    if (LIVE) return { total: s?.receivedQty ?? 0, available: s?.availableQty ?? 0, reserved: s?.reservedQty ?? 0, issued: s?.issuedQty ?? 0 };
    const list = this.itemBatches();
    const total = sumBy(list, (b) => b.received);
    const available = sumBy(list, (b) => b.available);
    const reserved = sumBy(list, (b) => b.reserved);
    return { total, available, reserved, issued: total - available - reserved };
  });

  protected readonly trace = computed(() => {
    const t = (LIVE ? this.details()?.counts : TRACE_COUNTS[this.itemCode()]) ?? { issues: 0, workOrders: 0, assetUsage: 0 };
    return [
      { label: 'Purchase Receipts (GRN)', value: LIVE ? this.details()?.counts.receipts ?? 0 : this.itemBatches().length },
      { label: 'Stock Issues', value: t.issues },
      { label: 'Work Orders', value: t.workOrders },
      { label: 'Asset Usage', value: t.assetUsage }
    ];
  });

  /** Alerts cover every item's batches */
  protected readonly alerts = computed(() => ({
    near: this.batches().filter((b) => this.statusOf(b) === 'Near Expiry'),
    expired: this.batches().filter((b) => this.statusOf(b) === 'Expired')
  }));

  protected readonly events = computed<HistoryEvent[]>(() => {
    const code = this.itemCode();
    if (LIVE) return (this.details()?.events ?? []).filter((e) => this.dateScope.matches(e.when));
    const receipts = this.itemBatches().map((b) => ({
      itemCode: code, when: this.dateText(b.mfg), event: `Goods received (GRN) from ${b.supplier}`, reference: b.po, batchId: b.id, qty: b.received
    }));
    return [...this.log().filter((e) => e.itemCode === code), ...HISTORY.filter((e) => e.itemCode === code), ...receipts].filter((e) => this.dateScope.matches(e.when));
  });

  // ---- Helpers ----
  protected dateText(iso: string): string {
    return iso ? parseIso(iso).toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' }) : '–';
  }

  protected serialTone(s: SerialStatus): Tone {
    return SERIAL_TONE[s] ?? 'grey';
  }

  private defaultInfo(code: string): ItemInfo {
    const c = catalogItem(code);
    return { code, category: c?.category ?? '', tracking: 'Batch / Lot / Serial', uom: c?.uom ?? 'Nos', serialPrefix: code.replace('-', '') };
  }

  private record(event: string, reference: string, batchId: string, qty: number): void {
    this.log.update((l) => [{ itemCode: this.itemCode(), when: dateTimeLabel(), event, reference, batchId, qty }, ...l]);
  }

  // ---- Item switching / info edits ----
  protected selectItem(code: string): void {
    this.itemCode.set(code);
    this.selectedBatchId.set(this.batches().find((b) => b.itemCode === code)?.id ?? '');
    this.query.set('');
    this.expiryFilter.set('');
    this.statusFilter.set('');
    this.serialQuery.set('');
    this.serialStatusFilter.set('');
    this.checkedBatches.set(new Set());
    this.checkedSerials.set(new Set());
    this.serialPage.set(1);
    this.allSerialPage.set(1);
    if (LIVE) {
      this.details.set(null);
      this.serials.set([]);
      void this.api.read(() => this.loadItem());
    }
  }

  protected setInfo(field: 'category' | 'tracking' | 'uom', value: string): void {
    const current = this.info();
    this.infos.update((list) => [...list.filter((i) => i.code !== current.code), { ...current, [field]: value }]);
    if (LIVE) {
      void this.api.run(async () => {
        await saveItemInfo(this.api, current.code, field, value);
        await this.reload();
        return `${current.code}: ${field === 'tracking' ? 'tracking method' : field === 'uom' ? 'UoM' : 'category'} updated`;
      }).then((saved) => {
        // Refused: the field shows its old value again
        if (!saved) this.infos.update((list) => [...list.filter((i) => i.code !== current.code), current]);
      });
      return;
    }
    this.toast.show(`${current.code}: ${field === 'tracking' ? 'tracking method' : field === 'uom' ? 'UoM' : 'category'} updated`);
  }

  // ---- Batch table ----
  protected viewBatch(b: Batch): void {
    this.selectedBatchId.set(b.id);
    this.serialPage.set(1);
    this.checkedSerials.set(new Set());
  }

  protected toggleBatch(id: string): void {
    this.checkedBatches.update((s) => { const n = new Set(s); n.has(id) ? n.delete(id) : n.add(id); return n; });
  }

  protected toggleAllBatches(): void {
    this.checkedBatches.set(this.allBatchesChecked() ? new Set() : new Set(this.filteredBatches().map((b) => b.id)));
  }

  protected openMenu(id: string, event: Event): void {
    event.stopPropagation();
    this.rowMenu.set(this.rowMenu() === id ? null : id);
  }

  protected confirmDelete(): void {
    const b = this.pendingDelete();
    if (!b) return;
    if (LIVE) {
      this.pendingDelete.set(null);
      void this.api.run(async () => {
        await deleteBatch(this.api, b.dbId!);
        await this.reload();
        if (this.selectedBatchId() === b.id) this.selectedBatchId.set(this.itemBatches()[0]?.id ?? '');
        return `${b.id} deleted`;
      });
      return;
    }
    this.batches.update((list) => list.filter((x) => x.id !== b.id));
    this.serials.update((list) => list.filter((s) => s.batchId !== b.id));
    if (this.selectedBatchId() === b.id) this.selectedBatchId.set(this.itemBatches()[0]?.id ?? '');
    this.record('Batch deleted', b.po, b.id, b.received);
    this.pendingDelete.set(null);
    this.toast.show(`${b.id} deleted`);
  }

  protected clearFilters(): void {
    this.query.set('');
    this.expiryFilter.set('');
    this.statusFilter.set('');
  }

  protected showAlert(kind: 'near' | 'expired'): void {
    const list = kind === 'near' ? this.alerts().near : this.alerts().expired;
    if (!list.length) return;
    if (!list.some((b) => b.itemCode === this.itemCode())) this.selectItem(list[0].itemCode);
    this.tab.set('batch');
    this.query.set('');
    this.expiryFilter.set('');
    this.statusFilter.set(kind === 'near' ? 'Near Expiry' : 'Expired');
  }

  // ---- Batch drawer ----
  private blankBatch(): BatchForm {
    return { id: '', mfg: '', exp: '', received: null, available: null, supplier: '', po: '' };
  }

  protected openAddBatch(): void {
    if (LIVE) {
      // Next batch no. from GET batch-lot-serial/form-options
      void this.api.read(async () => {
        const o = await batchFormOptions(this.api, { itemId: this.item().id });
        this.batchForm = { ...this.blankBatch(), id: o.nextBatchNo, mfg: TODAY };
        this.batchErrors.set({});
        this.batchDrawer.set({ mode: 'add', original: '' });
      });
      return;
    }
    const year = TODAY.slice(0, 4);
    const ids = this.batches().filter((b) => b.id.startsWith(`LOT-${year}-`)).map((b) => b.id);
    this.batchForm = { ...this.blankBatch(), id: nextId(ids, `LOT-${year}-`, 3), mfg: TODAY };
    this.batchErrors.set({});
    this.batchDrawer.set({ mode: 'add', original: '' });
  }

  protected openEditBatch(b: Batch): void {
    if (LIVE && b.dbId) {
      // Edit starts from the batch as saved now (GET batch-lot-serial/batches/{id})
      void this.api.read(async () => {
        const fresh = await getBatch(this.api, b.dbId!);
        this.batches.update((list) => list.map((x) => (x.dbId === fresh.dbId ? { ...x, ...fresh } : x)));
        this.batchForm = { id: fresh.id, mfg: fresh.mfg, exp: fresh.exp, received: fresh.received, available: fresh.available, supplier: fresh.supplier, po: fresh.po };
        this.batchErrors.set({});
        this.batchDrawer.set({ mode: 'edit', original: b.id });
      });
      return;
    }
    this.batchForm = { id: b.id, mfg: b.mfg, exp: b.exp, received: b.received, available: b.available, supplier: b.supplier, po: b.po };
    this.batchErrors.set({});
    this.batchDrawer.set({ mode: 'edit', original: b.id });
  }

  protected saveBatch(): void {
    const mode = this.batchDrawer();
    if (!mode) return;
    const f = this.batchForm;
    // The service keeps batch numbers per item
    const known = LIVE ? this.itemBatches() : this.batches();
    const original = known.find((b) => b.id === mode.original);
    const reserved = original?.reserved ?? 0;
    const e: FormErrors = {};
    if (!f.id.trim()) e['id'] = 'Batch / Lot No. is required';
    else if (known.some((b) => b.id.toLowerCase() === f.id.trim().toLowerCase() && b.id !== mode.original)) e['id'] = 'This Batch / Lot No. already exists';
    if (!f.mfg) e['mfg'] = 'Manufacturing date is required';
    if (!f.exp) e['exp'] = 'Expiry date is required';
    else if (f.mfg && f.exp <= f.mfg) e['exp'] = 'Expiry date must be after the manufacturing date';
    if (!f.received || f.received < 1) e['received'] = 'Received quantity must be at least 1';
    if (f.available === null || f.available < 0) e['available'] = 'Available quantity is required';
    else if (f.received && f.available + reserved > f.received) e['available'] = `Available${reserved ? ' + reserved (' + reserved + ')' : ''} cannot exceed received quantity`;
    if (!f.supplier) e['supplier'] = 'Supplier is required';
    if (!f.po.trim()) e['po'] = 'PO No. is required';
    this.batchErrors.set(e);
    if (Object.keys(e).length) return;

    const batch: Batch = {
      id: f.id.trim(), itemCode: this.itemCode(), mfg: f.mfg, exp: f.exp, received: Math.round(f.received ?? 0),
      available: Math.round(f.available ?? 0), reserved, supplier: f.supplier, po: f.po.trim()
    };
    if (LIVE) {
      void this.api.run(async () => {
        const serials = await saveBatch(this.api, batch, original?.dbId);
        await this.reload();
        // The service writes batch numbers in capitals
        this.selectedBatchId.set(batch.id.toUpperCase());
        this.batchDrawer.set(null);
        return original ? `${batch.id} updated` : `${batch.id} created${serials ? ` with ${serials} serial numbers` : ''}`;
      });
      return;
    }
    const quantitiesChanged = !original || original.received !== batch.received || original.available !== batch.available || original.mfg !== batch.mfg;
    this.batches.update((list) => (original ? list.map((b) => (b.id === original.id ? batch : b)) : [...list, batch]));
    if (quantitiesChanged || original?.id !== batch.id) {
      // Regenerate the batch's serials so they keep matching its quantities
      this.serials.update((list) => [...list.filter((s) => s.batchId !== mode.original), ...generateSerials(batch, this.info().serialPrefix)]);
    }
    this.selectedBatchId.set(batch.id);
    this.record(original ? 'Batch updated' : 'Batch created', batch.po, batch.id, batch.received);
    this.batchDrawer.set(null);
    this.toast.show(original ? `${batch.id} updated` : `${batch.id} created with ${batch.received} serial numbers`);
  }

  // ---- Register serial ----
  private blankSerial(): SerialForm {
    return { serial: '', batchId: '', status: 'In Stock', location: BINS[0] ?? '', linkedTo: '', warranty: '' };
  }

  protected openRegisterSerial(): void {
    const b = this.selectedBatch();
    this.serialForm = { ...this.blankSerial(), batchId: b?.id ?? '', warranty: b?.mfg ? addMonths(b.mfg, 24) : '' };
    this.serialErrors.set({});
    this.serialDrawer.set(true);
    // Next serial no. of the batch from GET batch-lot-serial/form-options
    if (LIVE && b?.dbId) {
      void this.api.read(async () => {
        const o = await batchFormOptions(this.api, { batchId: b.dbId });
        if (o.nextSerialNumber && this.serialForm.batchId === b.id && !this.serialForm.serial) this.serialForm = { ...this.serialForm, serial: o.nextSerialNumber };
      });
    }
  }

  // ---- Delete serial (api mode) ----
  /** Reads the serial as saved now (GET batch-lot-serial/serials/{id}) and asks to confirm. */
  protected askDeleteSerial(s: Serial): void {
    if (!s.dbId) return;
    void this.api.read(async () => this.pendingSerialDelete.set(await getSerial(this.api, s.dbId!)));
  }

  /** DELETE batch-lot-serial/serials/{id}; the service keeps issued, installed or linked serials. */
  protected confirmDeleteSerial(): void {
    const s = this.pendingSerialDelete();
    if (!s?.dbId) return;
    this.pendingSerialDelete.set(null);
    void this.api.run(async () => {
      await deleteSerial(this.api, s.dbId!);
      await this.reload();
      return `Serial ${s.serial} deleted`;
    });
  }

  protected saveSerial(): void {
    const f = this.serialForm;
    const e: FormErrors = {};
    if (!f.batchId) e['batchId'] = 'Select a batch / lot';
    if (!f.serial.trim()) e['serial'] = 'Serial number is required';
    else if (this.serials().some((s) => s.serial.toLowerCase() === f.serial.trim().toLowerCase())) e['serial'] = 'This serial number is already registered';
    if (!f.warranty) e['warranty'] = 'Warranty date is required';
    if ((f.status === 'Issued' || f.status === 'Reserved') && !f.linkedTo.trim()) e['linkedTo'] = 'Enter the work order / reservation';
    this.serialErrors.set(e);
    if (Object.keys(e).length) return;

    const serial: Serial = { ...f, serial: f.serial.trim(), linkedTo: f.linkedTo.trim(), location: f.status === 'Issued' ? '' : f.location };
    if (LIVE) {
      void this.api.run(async () => {
        await saveSerial(this.api, serial, this.itemBatches().find((b) => b.id === serial.batchId)!.dbId!);
        await this.reload();
        this.selectedBatchId.set(serial.batchId);
        this.serialDrawer.set(false);
        return `Serial ${serial.serial} registered`;
      });
      return;
    }
    this.serials.update((list) => [...list, serial]);
    // A registered unit adds to the batch quantities
    this.batches.update((list) => list.map((b) => (b.id !== f.batchId ? b : {
      ...b,
      received: b.received + 1,
      available: b.available + (f.status === 'In Stock' ? 1 : 0),
      reserved: b.reserved + (f.status === 'Reserved' ? 1 : 0)
    })));
    this.selectedBatchId.set(f.batchId);
    this.record('Serial registered', serial.serial, f.batchId, 1);
    this.serialDrawer.set(false);
    this.toast.show(`Serial ${serial.serial} registered`);
  }

  // ---- Serial selection ----
  protected toggleSerial(serial: string): void {
    this.checkedSerials.update((s) => { const n = new Set(s); n.has(serial) ? n.delete(serial) : n.add(serial); return n; });
  }

  protected togglePageSerials(): void {
    const page = this.pagedSerials().map((r) => r.s.serial);
    const all = this.allPageChecked();
    this.checkedSerials.update((s) => { const n = new Set(s); page.forEach((x) => (all ? n.delete(x) : n.add(x))); return n; });
  }

  protected pageList(count: number): number[] {
    return Array.from({ length: count }, (_, i) => i + 1);
  }

  // ---- Quick actions ----
  /** Serials the quick actions work on: the checked ones, else the selected batch */
  private actionSerials(): Serial[] {
    const checked = this.checkedSerials();
    return checked.size ? this.serials().filter((s) => checked.has(s.serial)) : this.batchSerials();
  }

  protected printLabels(): void {
    const list = this.actionSerials();
    if (!list.length) {
      this.toast.show('No serial numbers to print');
      return;
    }
    const esc = (v: string) => v.replace(/[&<>"]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' })[c] ?? c);
    const it = this.item();
    const labels = list.map((s) => `<div class="l"><b>${esc(s.serial)}</b><span>${esc(it.code)} – ${esc(it.name)}</span><span>Batch ${esc(s.batchId)} · Warranty ${esc(this.dateText(s.warranty))}</span><i>*${esc(s.serial)}*</i></div>`).join('');
    const win = window.open('', '_blank', 'width=900,height=700');
    if (!win) {
      this.toast.show('Allow pop-ups to print labels');
      return;
    }
    win.document.write(`<!doctype html><html><head><title>Labels – ${esc(it.code)}</title><style>
      body{font-family:sans-serif;margin:16px}.g{display:grid;grid-template-columns:repeat(3,1fr);gap:8px}
      .l{border:1px dashed #999;padding:8px;display:flex;flex-direction:column;gap:3px;font-size:11px;break-inside:avoid}
      .l b{font-size:13px}.l i{font-family:monospace;font-style:normal;letter-spacing:2px;font-size:14px}
      </style></head><body><div class="g">${labels}</div></body></html>`);
    win.document.close();
    win.focus();
    win.print();
    this.toast.show(`${list.length} label(s) sent to print`);
  }

  /** CSV with "Serial Number" plus optional Batch / Lot No., Status, Location, Linked To, Warranty Until (yyyy-mm-dd) */
  protected importSerials(event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    input.value = '';
    if (!file) return;
    file.text().then((text) => {
      const [head, ...rows] = parseCsv(text);
      const col = (...names: string[]) => (head ?? []).findIndex((h) => names.includes(h.trim().toLowerCase()));
      const iSerial = col('serial number', 'serial');
      if (iSerial < 0) {
        this.toast.show('CSV needs a "Serial Number" column');
        return;
      }
      const iBatch = col('batch / lot no.', 'batch / lot', 'batch', 'lot');
      const iStatus = col('status');
      const iLoc = col('location', 'location (warehouse / bin)');
      const iLink = col('linked to');
      const iWarranty = col('warranty until', 'warranty');
      const itemBatchIds = new Set(this.itemBatches().map((b) => b.id));
      const fallbackBatch = this.selectedBatch()?.id ?? '';
      const list = [...this.serials()];
      const changed: Serial[] = [];
      let added = 0;
      let updated = 0;
      for (const r of rows) {
        const serial = (r[iSerial] ?? '').trim();
        if (!serial) continue;
        const wantedBatch = iBatch >= 0 ? (r[iBatch] ?? '').trim() : '';
        const batchId = itemBatchIds.has(wantedBatch) ? wantedBatch : fallbackBatch;
        if (!batchId) continue;
        const rawStatus = iStatus >= 0 ? (r[iStatus] ?? '').trim() : '';
        const status = SERIAL_STATUSES.find((s) => s.toLowerCase() === rawStatus.toLowerCase()) ?? 'In Stock';
        const rawWarranty = iWarranty >= 0 ? (r[iWarranty] ?? '').trim() : '';
        const at = list.findIndex((s) => s.serial === serial);
        const base = at >= 0 ? list[at] : null;
        const made = this.itemBatches().find((b) => b.id === batchId)?.mfg;
        const row: Serial = {
          dbId: base?.dbId, serial, batchId: base?.batchId ?? batchId, status,
          location: iLoc >= 0 ? (r[iLoc] ?? '').trim() : base?.location ?? BINS[0],
          linkedTo: iLink >= 0 ? (r[iLink] ?? '').trim().replace(/^-+$/, '') : base?.linkedTo ?? '',
          warranty: /^\d{4}-\d{2}-\d{2}$/.test(rawWarranty) ? rawWarranty : base?.warranty || (LIVE && made ? addMonths(made, 24) : '')
        };
        changed.push(row);
        if (base) { list[at] = row; updated++; } else { list.push(row); added++; }
      }
      if (LIVE) {
        const batchOf = new Map(this.itemBatches().map((b) => [b.id, b.dbId!]));
        void this.api.run(async () => {
          const r = await this.api.each(changed, (s) => saveSerial(this.api, s, batchOf.get(s.batchId)!));
          await this.reload();
          return changed.length ? `${r.saved} of ${changed.length} serial(s) saved${refusedNote(r)}` : 'No serial numbers found in the file';
        });
        return;
      }
      this.serials.set(list);
      if (added || updated) this.record('Serial numbers imported', file.name, fallbackBatch, added + updated);
      this.toast.show(added || updated ? `${added} serial(s) added, ${updated} updated` : 'No serial numbers found in the file');
    });
  }

  /** Exports the table of the active tab */
  protected exportCsv(): void {
    const code = this.itemCode();
    if (this.tab() === 'history') {
      downloadCsv(`${code}-traceability`, ['Date', 'Event', 'Reference', 'Batch / Lot No.', 'Qty'], this.events().map((e) => [e.when, e.event, e.reference, e.batchId, e.qty]));
    } else if (this.tab() === 'serial') {
      downloadCsv(`${code}-serial-numbers`, ['Serial Number', 'Batch / Lot No.', 'Status', 'Location', 'Linked To', 'Warranty Until'],
        this.filteredItemSerials().map((s) => [s.serial, s.batchId, s.status, s.location || '--', s.linkedTo || '--', s.warranty]));
    } else {
      downloadCsv(`${code}-batches`, ['#', 'Batch / Lot No.', 'Manufacturing Date', 'Expiry Date', 'Received Qty', 'Available Qty', 'Supplier', 'PO No.', 'Status'],
        this.filteredBatches().map((b, i) => [i + 1, b.id, b.mfg, b.exp, b.received, b.available, b.supplier, b.po, this.statusOf(b)]));
    }
  }

  protected openWarranty(): void {
    const b = this.selectedBatch();
    if (!b && !this.checkedSerials().size) {
      this.toast.show('Select a batch or serial numbers first');
      return;
    }
    this.warrantyScope = this.checkedSerials().size ? 'checked' : 'batch';
    this.warrantyDate = b?.mfg ? addMonths(b.mfg, 24) : '';
    this.warrantyError.set('');
    this.warrantyDrawer.set(true);
  }

  protected saveWarranty(): void {
    if (!this.warrantyDate) {
      this.warrantyError.set('Warranty date is required');
      return;
    }
    const targets = new Set(
      this.warrantyScope === 'checked' ? this.checkedSerials() : this.batchSerials().map((s) => s.serial)
    );
    if (LIVE) {
      const serialIds = this.serials().filter((s) => targets.has(s.serial)).map((s) => s.dbId!);
      if (!serialIds.length) {
        this.warrantyError.set('This batch has no serial numbers');
        return;
      }
      void this.api.run(async () => {
        await saveWarranty(this.api, this.warrantyDate, { serialIds });
        await this.reload();
        this.warrantyDrawer.set(false);
        return `Warranty updated for ${serialIds.length} serial number(s)`;
      });
      return;
    }
    this.serials.update((list) => list.map((s) => (targets.has(s.serial) ? { ...s, warranty: this.warrantyDate } : s)));
    this.record('Warranty updated', this.dateText(this.warrantyDate), this.selectedBatch()?.id ?? '', targets.size);
    this.warrantyDrawer.set(false);
    this.toast.show(`Warranty updated for ${targets.size} serial number(s)`);
  }

  protected saveSettings(): void {
    if (LIVE) {
      const months = Math.min(60, Math.max(1, Math.round(this.settingsMonths || 12)));
      void this.api.run(async () => {
        await this.api.saveSettings({ batchSerial: { nearExpiryMonths: months } });
        this.nearMonths.set(months);
        this.settingsDrawer.set(false);
        return `Near-expiry window set to ${months} months`;
      });
      return;
    }
    this.nearMonths.set(Math.min(60, Math.max(1, Math.round(this.settingsMonths || 12))));
    this.settingsDrawer.set(false);
    this.toast.show(`Near-expiry window set to ${this.nearMonths()} months`);
  }

  // ---- Icons ----
  protected readonly Barcode = Barcode;
  protected readonly Plus = Plus;
  protected readonly Settings = Settings;
  protected readonly Package = Package;
  protected readonly FileText = FileText;
  protected readonly History = History;
  protected readonly Search = Search;
  protected readonly Calendar = Calendar;
  protected readonly Funnel = Funnel;
  protected readonly Eye = Eye;
  protected readonly Pencil = Pencil;
  protected readonly EllipsisVertical = EllipsisVertical;
  protected readonly Zap = Zap;
  protected readonly Printer = Printer;
  protected readonly Upload = Upload;
  protected readonly Download = Download;
  protected readonly ShieldCheck = ShieldCheck;
  protected readonly Layers = Layers;
  protected readonly Network = Network;
  protected readonly ChevronRight = ChevronRight;
  protected readonly Bell = Bell;
  protected readonly TriangleAlert = TriangleAlert;
  protected readonly CircleAlert = CircleAlert;
  protected readonly X = X;
  protected readonly Trash2 = Trash2;
  protected readonly live = LIVE;
}
