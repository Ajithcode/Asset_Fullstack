import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DateScopeService } from 'shared-ui';
import {
  Barcode, ChartNoAxesColumn, ChevronDown, ChevronUp, CircleCheck, Clock, Download, EllipsisVertical, FileText, History, LucideAngularModule,
  LucideIconData, Package, Paperclip, Plus, Save, Search, Send, Settings, SlidersHorizontal, Trash2, Upload, Warehouse, Workflow, X, CircleX
} from 'lucide-angular';
import {
  Crumb, ITEM_CATALOG, MkPageHead, MkTimeline, MkToast, TimelineStep, Toast, Tone, catalogItem, dateTimeLabel, downloadCsv, itemIcon, nextId, num, sumBy
} from '../../../kit';
import {
  ADJ_TYPES, AdjHeader, AdjLine, AdjStatus, Adjustment, Attachment, CURRENT_ADJUSTMENT, PAST_ADJUSTMENTS, REASONS, STORES, SYSTEM_STOCK, WAREHOUSES
} from './stock-adjustment.data';
import { InventoryApi, LIVE } from '../../../api/inventory-api';
import { DocDto } from '../../../api/stock-docs';
import { DocKpis, DocPanel } from '../doc-panel';
import { openStored, placeOf, stockAt } from '../../../api/stock-docs';
import { storesOf } from '../stock-receipt/stock-doc';
import { actOnAdjustment, adjustmentOf, blankAdjustment, loadAdjustments, saveAdjustment } from './stock-adjustment.api';

type HeaderField = 'date' | 'warehouse' | 'store' | 'type' | 'reason';

const REQUIRED: { key: HeaderField; label: string }[] = [
  { key: 'date', label: 'Adjustment date' },
  { key: 'warehouse', label: 'Warehouse/Store' },
  { key: 'store', label: 'Store' },
  { key: 'type', label: 'Adjustment type' },
  { key: 'reason', label: 'Reason category' }
];

const STATUS_TONE: Record<AdjStatus, Tone> = { Draft: 'green', 'Pending Approval': 'amber', Approved: 'blue', Rejected: 'red' };

/** Deep copy so edits never leak into the seed / history records */
function clone(a: Adjustment): Adjustment {
  return { ...a, header: { ...a.header }, items: a.items.map((l) => ({ ...l })), attachments: a.attachments.map((f) => ({ ...f })) };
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

@Component({
  selector: 'inv-stock-adjustment',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkTimeline, MkToast, DocPanel, DocKpis],
  templateUrl: './stock-adjustment.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', './stock-adjustment.css'],
  host: { '(document:click)': 'menuOpen.set(false)' }
})
export class StockAdjustmentPage {
  private readonly toast = inject(Toast);
  private readonly api = inject(InventoryApi);
  /** Date range chosen in the header (adjustment history, by adjustment date) */
  private readonly dateScope = inject(DateScopeService);

  protected readonly crumbs: Crumb[] = [
    { label: 'Inventory', link: '/inventory' },
    { label: 'Stock Management', link: '/inventory/stock-management' },
    { label: 'Stock Adjustment' }
  ];
  protected readonly warehouses = WAREHOUSES;
  protected get stores(): string[] {
    return LIVE ? storesOf(this.form.warehouse) : STORES;
  }
  protected readonly types = ADJ_TYPES;
  protected readonly reasons = REASONS;

  // ---- Current adjustment ----
  /** Server id of the adjustment on the form, once saved (api mode) */
  private docId = CURRENT_ADJUSTMENT.id;
  /** api mode: the stored adjustment shown in the document panel, and the key figures */
  protected readonly live = LIVE;
  protected readonly panelId = signal<string | undefined>(CURRENT_ADJUSTMENT.id);
  /** Bumped after a change so the key figures are read again */
  protected readonly kpiTick = signal(0);

  /**
   * After a step in the document panel (withdraw, cancel, reverse, delete, attach …): the form shows the adjustment as
   * stored now; a cancelled, reversed or deleted one leaves the screen for a new adjustment.
   */
  protected afterDocChange(d: DocDto | null): void {
    this.kpiTick.update((n) => n + 1);
    void this.api.read(async () => {
      if (d && d.status !== 'Cancelled' && d.status !== 'Reversed') this.show(adjustmentOf(d));
      else this.show(await blankAdjustment(this.api));
      await this.reload();
    });
  }
  protected form: AdjHeader = { ...CURRENT_ADJUSTMENT.header };
  protected readonly items = signal<AdjLine[]>(CURRENT_ADJUSTMENT.items.map((l) => ({ ...l })));
  protected readonly attachments = signal<Attachment[]>(CURRENT_ADJUSTMENT.attachments.map((f) => ({ ...f })));
  protected readonly status = signal<AdjStatus>(CURRENT_ADJUSTMENT.status);
  private readonly stamps = signal({ createdAt: CURRENT_ADJUSTMENT.createdAt, submittedAt: '', approvedAt: '' });
  /** What Cancel returns to */
  private initial: Adjustment = clone(CURRENT_ADJUSTMENT);
  /** Files picked in this session, so Download returns the real file */
  private readonly files = new Map<string, Blob>();

  protected readonly history = signal<Adjustment[]>(PAST_ADJUSTMENTS.map(clone));
  protected readonly errors = signal<Partial<Record<HeaderField | 'items', string>>>({});
  protected readonly checked = signal<Set<string>>(new Set());

  // ---- UI state ----
  protected readonly menuOpen = signal(false);
  protected readonly historyOpen = signal(false);
  protected readonly settingsOpen = signal(false);
  protected readonly addOpen = signal(false);
  protected readonly addQuery = signal('');
  protected readonly addPicked = signal<Set<string>>(new Set());
  protected readonly scanOpen = signal(false);
  protected scanCode = '';
  protected readonly requireApproval = signal(this.api.settings?.stockAdjustment.requireApproval ?? true);
  protected readonly requireLineRemarks = signal(this.api.settings?.stockAdjustment.requireLineRemarks ?? false);

  protected readonly locked = computed(() => this.status() === 'Pending Approval' || this.status() === 'Approved');
  protected readonly statusTone = computed(() => STATUS_TONE[this.status()]);

  protected readonly summary = computed(() => {
    const changes = this.items().map((l) => l.adjQty * l.unitCost);
    const increase = sumBy(changes.filter((v) => v > 0), (v) => v);
    const decrease = -sumBy(changes.filter((v) => v < 0), (v) => v);
    return { count: this.items().length, increase, decrease, net: increase - decrease };
  });

  protected readonly steps = computed<TimelineStep[]>(() => {
    const s = this.status();
    const t = this.stamps();
    return [
      { label: 'Created (Initiator)', time: t.createdAt, state: 'done' },
      {
        label: 'Pending (Manager)',
        time: s === 'Rejected' ? 'Rejected' : t.submittedAt || 'Awaiting submission',
        state: s === 'Approved' ? 'done' : 'current'
      },
      { label: 'Approved (Inventory)', time: s === 'Approved' ? t.approvedAt : '', state: s === 'Approved' ? 'done' : 'todo' }
    ];
  });

  protected readonly allChecked = computed(() => this.items().length > 0 && this.items().every((l) => this.checked().has(l.code)));

  protected readonly catalogChoices = computed(() => {
    const q = this.addQuery().trim().toLowerCase();
    const have = new Set(this.items().map((l) => l.code));
    return ITEM_CATALOG.filter((i) => !have.has(i.code) && (!q || `${i.code} ${i.name} ${i.category}`.toLowerCase().includes(q)));
  });

  protected readonly historyRows = computed(() => this.dateScope.filter(this.history(), (a) => a.header.date).map((a) => ({
    rec: a,
    net: sumBy(a.items, (l) => l.adjQty * l.unitCost),
    tone: STATUS_TONE[a.status]
  })));

  // ---- Formatting helpers for the template ----
  protected readonly num = num;
  protected readonly itemIcon = itemIcon;
  protected signed(v: number, decimals = 0): string {
    return `${v > 0 ? '+' : v < 0 ? '-' : ''}${num(Math.abs(v), decimals)}`;
  }
  protected dateText(iso: string): string {
    return iso ? new Date(`${iso}T00:00:00`).toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' }) : '–';
  }
  protected sysQty(code: string): number {
    if (LIVE) return stockAt(placeOf(this.form.warehouse, this.form.store), code).onHand;
    return SYSTEM_STOCK[code] ?? 0;
  }
  protected toastSaved(): void {
    if (LIVE) {
      void this.api.run(async () => {
        await this.api.saveSettings({ stockAdjustment: { requireApproval: this.requireApproval(), requireLineRemarks: this.requireLineRemarks() } });
        return 'Adjustment settings saved';
      });
      return;
    }
    this.toast.show('Adjustment settings saved');
  }
  protected sizeText(kb: number): string {
    return kb >= 1024 ? `${num(kb / 1024, 1)} MB` : `${num(kb)} KB`;
  }

  // ---- Line editing ----
  /** Adjusted quantity may not go below zero, so the change is clamped at -systemQty */
  private setAdj(code: string, value: number): number {
    let applied = 0;
    this.items.update((list) => list.map((l) => {
      if (l.code !== code) return l;
      applied = Math.max(-l.systemQty, Math.round(Number.isFinite(value) ? value : 0));
      return { ...l, adjQty: applied };
    }));
    return applied;
  }

  protected stepAdj(line: AdjLine, delta: number): void {
    if (line.systemQty + line.adjQty + delta < 0) {
      this.toast.show('Adjusted quantity cannot go below 0');
      return;
    }
    this.setAdj(line.code, line.adjQty + delta);
  }

  protected typeAdj(line: AdjLine, event: Event): void {
    const input = event.target as HTMLInputElement;
    const wanted = Number(input.value.replace(/\s/g, ''));
    const applied = this.setAdj(line.code, wanted);
    if (Number.isFinite(wanted) && applied !== Math.round(wanted)) this.toast.show('Adjusted quantity cannot go below 0');
    input.value = this.signed(applied);
  }

  protected setRemarks(code: string, remarks: string): void {
    this.items.update((list) => list.map((l) => (l.code === code ? { ...l, remarks } : l)));
  }

  protected removeLine(code: string): void {
    this.items.update((list) => list.filter((l) => l.code !== code));
    this.checked.update((s) => { const n = new Set(s); n.delete(code); return n; });
  }

  protected removeChecked(): void {
    const gone = this.checked();
    this.items.update((list) => list.filter((l) => !gone.has(l.code)));
    this.toast.show(`${gone.size} item(s) removed`);
    this.checked.set(new Set());
  }

  protected toggleRow(code: string): void {
    this.checked.update((s) => { const n = new Set(s); n.has(code) ? n.delete(code) : n.add(code); return n; });
  }

  protected toggleAll(): void {
    this.checked.set(this.allChecked() ? new Set() : new Set(this.items().map((l) => l.code)));
  }

  private lineFor(code: string): AdjLine | null {
    const c = catalogItem(code);
    if (!c) return null;
    return { code: c.code, name: c.name, spec: c.spec, uom: c.uom, systemQty: this.sysQty(c.code), adjQty: 0, unitCost: c.unitCost, remarks: '' };
  }

  // ---- Add items / scan ----
  protected openAdd(): void {
    this.addQuery.set('');
    this.addPicked.set(new Set());
    this.addOpen.set(true);
  }

  protected togglePick(code: string): void {
    this.addPicked.update((s) => { const n = new Set(s); n.has(code) ? n.delete(code) : n.add(code); return n; });
  }

  protected addSelected(): void {
    const lines = [...this.addPicked()].map((c) => this.lineFor(c)).filter((l): l is AdjLine => !!l);
    this.items.update((list) => [...list, ...lines]);
    this.errors.update((e) => ({ ...e, items: undefined }));
    this.addOpen.set(false);
    this.toast.show(`${lines.length} item(s) added`);
  }

  /** A scanned code adds the item, or counts one more if it is already listed */
  protected scan(): void {
    const code = this.scanCode.trim();
    if (!code) return;
    const existing = this.items().find((l) => l.code.toLowerCase() === code.toLowerCase());
    if (existing) {
      this.setAdj(existing.code, existing.adjQty + 1);
      this.toast.show(`${existing.code}: adjustment +1`);
    } else {
      const line = this.lineFor(code);
      if (!line) {
        this.toast.show(`No item found for barcode "${code}"`);
        return;
      }
      this.items.update((list) => [...list, line]);
      this.toast.show(`${line.code} added`);
    }
    this.scanCode = '';
  }

  // ---- Attachments ----
  protected attach(event: Event): void {
    const input = event.target as HTMLInputElement;
    const picked = Array.from(input.files ?? []);
    picked.forEach((f) => this.files.set(f.name, f));
    this.attachments.update((list) => [
      ...list.filter((a) => !picked.some((f) => f.name === a.name)),
      ...picked.map((f) => ({ name: f.name, sizeKb: Math.max(1, Math.round(f.size / 1024)) }))
    ]);
    if (picked.length) this.toast.show(`${picked.length} attachment(s) added`);
    input.value = '';
  }

  protected downloadAttachment(a: Attachment): void {
    if (!this.files.has(a.name) && openStored(a)) return;
    const blob = this.files.get(a.name) ?? new Blob([`${a.name}\nAttached to ${this.form.no}`], { type: 'text/plain' });
    const url = URL.createObjectURL(blob);
    const link = document.createElement('a');
    link.href = url;
    link.download = a.name;
    link.click();
    URL.revokeObjectURL(url);
  }

  protected removeAttachment(a: Attachment): void {
    this.attachments.update((list) => list.filter((x) => x !== a));
    this.files.delete(a.name);
  }

  // ---- Save / submit / approve ----
  private validate(full: boolean): boolean {
    const e: Partial<Record<HeaderField | 'items', string>> = {};
    for (const f of REQUIRED) if (!String(this.form[f.key] ?? '').trim()) e[f.key] = `${f.label} is required`;
    if (full) {
      if (!this.items().length) e.items = 'Add at least one item';
      else if (this.items().every((l) => l.adjQty === 0)) e.items = 'Enter an adjustment quantity for at least one item';
      else if (this.requireLineRemarks() && this.items().some((l) => !l.remarks.trim())) e.items = 'Every line needs a remark';
    }
    this.errors.set(e);
    return Object.keys(e).length === 0;
  }

  protected clearError(key: HeaderField): void {
    if (this.errors()[key]) this.errors.update((e) => ({ ...e, [key]: undefined }));
    if (!LIVE || (key !== 'warehouse' && key !== 'store')) return;
    // Another place: its own stores, and the stock kept there
    if (this.form.store && !this.stores.includes(this.form.store)) this.form.store = '';
    this.items.update((list) => list.map((l) => {
      const systemQty = this.sysQty(l.code);
      return { ...l, systemQty, adjQty: Math.max(-systemQty, l.adjQty) };
    }));
  }

  private snapshot(): Adjustment {
    const t = this.stamps();
    return clone({
      id: this.docId, header: this.form, items: this.items(), attachments: this.attachments(), status: this.status(),
      createdAt: t.createdAt, submittedAt: t.submittedAt || undefined, approvedAt: t.approvedAt || undefined
    });
  }

  /** Saves the form as a draft. The form then holds the saved document, so saving again updates it. */
  private async save(): Promise<Adjustment> {
    const files = this.attachments().map((a) => ({ ...a, file: a.id ? undefined : (this.files.get(a.name) as File | undefined) }));
    const saved = await saveAdjustment(this.api, this.snapshot(), files, this.initial.attachments);
    this.show(saved);
    return saved;
  }

  private show(a: Adjustment): void {
    this.load(a);
    this.initial = clone(a);
    this.files.clear();
  }

  /** A workflow step of the saved adjustment, then the history and stock as they are now. */
  private act(id: string, action: 'submit' | 'approve' | 'reject', message: (a: Adjustment) => string): Promise<string> {
    return actOnAdjustment(this.api, id, action).then(async (done) => {
      this.show(done);
      await this.reload();
      return message(done);
    });
  }

  private async reload(): Promise<void> {
    await loadAdjustments(this.api);
    this.history.set(PAST_ADJUSTMENTS.map(clone));
  }

  /** Insert or replace the current adjustment in the history list */
  private store(): void {
    const rec = this.snapshot();
    this.history.update((list) => [rec, ...list.filter((a) => a.header.no !== rec.header.no)]);
    this.initial = clone(rec);
  }

  protected saveDraft(): void {
    if (!this.validate(false)) {
      this.toast.show('Please fill in the required fields');
      return;
    }
    if (LIVE) {
      void this.api.run(async () => {
        const saved = await this.save();
        await this.reload();
        return `${saved.header.no} saved as draft`;
      });
      return;
    }
    this.status.set('Draft');
    this.store();
    this.toast.show(`${this.form.no} saved as draft`);
  }

  protected submit(): void {
    if (!this.validate(true)) {
      this.toast.show('Please complete the adjustment before submitting');
      return;
    }
    if (LIVE) {
      void this.api.run(async () => {
        const { id } = await this.save();
        return this.act(id!, 'submit', (a) => `${a.header.no} ${a.status === 'Approved' ? 'approved and posted to stock' : 'submitted for manager approval'}`);
      });
      return;
    }
    const now = dateTimeLabel();
    if (this.requireApproval()) {
      this.status.set('Pending Approval');
      this.stamps.update((t) => ({ ...t, submittedAt: now }));
      this.toast.show(`${this.form.no} submitted for manager approval`);
    } else {
      this.status.set('Approved');
      this.stamps.update((t) => ({ ...t, submittedAt: now, approvedAt: now }));
      this.toast.show(`${this.form.no} approved and posted to stock`);
    }
    this.checked.set(new Set());
    this.store();
  }

  protected approve(): void {
    if (LIVE) {
      void this.api.run(() => this.act(this.docId!, 'approve', (a) => `${a.header.no} approved – stock quantities updated`));
      return;
    }
    this.status.set('Approved');
    this.stamps.update((t) => ({ ...t, approvedAt: dateTimeLabel() }));
    this.store();
    this.toast.show(`${this.form.no} approved – stock quantities updated`);
  }

  protected reject(): void {
    if (LIVE) {
      void this.api.run(() => this.act(this.docId!, 'reject', (a) => `${a.header.no} rejected and returned for correction`));
      return;
    }
    this.status.set('Rejected');
    this.store();
    this.toast.show(`${this.form.no} rejected and returned for correction`);
  }

  protected cancel(): void {
    this.load(this.initial);
    this.toast.show('Changes discarded');
  }

  protected newAdjustment(): void {
    if (LIVE) {
      void this.api.run(async () => {
        this.show(await blankAdjustment(this.api));
        return `New adjustment ${this.form.no} started`;
      });
      return;
    }
    const no = nextId([this.form.no, ...this.history().map((a) => a.header.no)], 'ADJ-', 6);
    const blank: Adjustment = {
      header: { no, date: new Date().toISOString().slice(0, 10), warehouse: WAREHOUSES[0], store: '', type: '', reason: '', refNo: '', remarks: '' },
      items: [], attachments: [], status: 'Draft', createdAt: dateTimeLabel()
    };
    this.load(blank);
    this.initial = clone(blank);
    this.toast.show(`New adjustment ${no} started`);
  }

  protected open(rec: Adjustment): void {
    this.load(rec);
    this.initial = clone(rec);
    this.historyOpen.set(false);
    this.toast.show(`${rec.header.no} opened`);
  }

  private load(rec: Adjustment): void {
    const a = clone(rec);
    this.docId = a.id;
    this.panelId.set(a.id);
    this.form = a.header;
    this.items.set(a.items);
    this.attachments.set(a.attachments);
    this.status.set(a.status);
    this.stamps.set({ createdAt: a.createdAt, submittedAt: a.submittedAt ?? '', approvedAt: a.approvedAt ?? '' });
    this.errors.set({});
    this.checked.set(new Set());
    this.scanOpen.set(false);
  }

  // ---- Import / export ----
  private readonly csvHeaders = ['#', 'Item Code', 'Item Name', 'Specification', 'UoM', 'System Qty', 'Adjustment Qty', 'Adjusted Qty', 'Unit Cost (INR)', 'Value Change (INR)', 'Remarks'];

  protected exportCsv(): void {
    downloadCsv(`${this.form.no}-items`, this.csvHeaders, this.items().map((l, i) => [
      i + 1, l.code, l.name, l.spec, l.uom, l.systemQty, l.adjQty, l.systemQty + l.adjQty, l.unitCost.toFixed(2), (l.adjQty * l.unitCost).toFixed(2), l.remarks
    ]));
  }

  /** Reads "Item Code, Adjustment Qty, Remarks" (other columns optional) into the items table */
  protected importCsv(event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    input.value = '';
    if (!file) return;
    if (this.locked()) {
      this.toast.show('This adjustment is locked for editing');
      return;
    }
    file.text().then((text) => {
      const [head, ...rows] = parseCsv(text);
      const col = (name: string) => (head ?? []).findIndex((h) => h.trim().toLowerCase() === name.toLowerCase());
      const iCode = col('Item Code');
      const iQty = col('Adjustment Qty');
      const iRem = col('Remarks');
      if (iCode < 0 || iQty < 0) {
        this.toast.show('CSV needs "Item Code" and "Adjustment Qty" columns');
        return;
      }
      let count = 0;
      const list = [...this.items()];
      for (const r of rows) {
        const base = list.find((l) => l.code.toLowerCase() === (r[iCode] ?? '').trim().toLowerCase()) ?? this.lineFor(r[iCode] ?? '');
        if (!base) continue;
        const line = { ...base, adjQty: Math.max(-base.systemQty, Math.round(Number(r[iQty]) || 0)), remarks: iRem >= 0 ? (r[iRem] ?? '').trim() : base.remarks };
        const at = list.findIndex((l) => l.code === line.code);
        if (at >= 0) list[at] = line; else list.push(line);
        count++;
      }
      this.items.set(list);
      this.toast.show(count ? `${count} line(s) imported` : 'No matching items found in the file');
    });
  }

  // ---- Icons ----
  protected readonly SlidersHorizontal = SlidersHorizontal;
  protected readonly Plus = Plus;
  protected readonly Upload = Upload;
  protected readonly Download = Download;
  protected readonly Settings = Settings;
  protected readonly FileText = FileText;
  protected readonly EllipsisVertical = EllipsisVertical;
  protected readonly Warehouse = Warehouse;
  protected readonly Package = Package;
  protected readonly Barcode = Barcode;
  protected readonly ChevronUp = ChevronUp;
  protected readonly ChevronDown = ChevronDown;
  protected readonly Trash2 = Trash2;
  protected readonly ChartNoAxesColumn = ChartNoAxesColumn;
  protected readonly Paperclip = Paperclip;
  protected readonly Workflow = Workflow;
  protected readonly Save = Save;
  protected readonly Send = Send;
  protected readonly X = X;
  protected readonly Search = Search;
  protected readonly History = History;
  protected readonly statusIcon = computed<LucideIconData>(() => ({ Draft: CircleCheck, 'Pending Approval': Clock, Approved: CircleCheck, Rejected: CircleX })[this.status()]);
}
