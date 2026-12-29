import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  Barcode, Calendar, CalendarCheck, ChartNoAxesColumn, ChevronDown, ChevronLeft, ChevronRight, ChevronUp, CircleCheck, Clock, Download,
  EllipsisVertical, FileText, LucideAngularModule, LucideIconData, Package, PackageCheck, Paperclip, Plus, Save, Search, Send, Settings, Trash2,
  Upload, User, Warehouse, Workflow, X
} from 'lucide-angular';
import { Crumb, ITEM_CATALOG, MkPageHead, MkTimeline, MkToast, TimelineStep, Toast, Tone, catalogItem, dateTimeLabel, downloadCsv, itemIcon, nextId, num, sumBy } from '../../../kit';
import { Attachment, DEPARTMENTS, FREE_STOCK, ON_ORDER, PROJECTS, RESERVATION, RSV_TYPES, RsvHeader, RsvLine, RsvStatus, WAREHOUSES, WorkflowStamps } from './reservation.data';
import { InventoryApi, LIVE } from '../../../api/inventory-api';
import { DocDto, loadStock, openStored, placeOf, stockAt } from '../../../api/stock-docs';
import { DayState, Reservation, actOnReservation, newReservationDoc, reservationCalendar, reservationOf, saveReservation } from './reservation.api';
import { DocKpis, DocPanel } from '../doc-panel';

type HeaderField = 'date' | 'type' | 'from' | 'to' | 'requestedBy' | 'warehouse';
type Errors = Partial<Record<HeaderField | 'items', string>>;

interface Snapshot {
  id?: string;
  header: RsvHeader;
  items: RsvLine[];
  attachments: Attachment[];
  status: RsvStatus;
  stamps: WorkflowStamps;
}

interface CalendarDay {
  iso: string;
  day: number;
  weekday: string;
  state: 'reserved' | 'available' | 'na';
}

const REQUIRED: { key: HeaderField; label: string }[] = [
  { key: 'date', label: 'Reservation date' },
  { key: 'type', label: 'Reservation type' },
  { key: 'from', label: 'Required from' },
  { key: 'to', label: 'Required to' },
  { key: 'requestedBy', label: 'Requested by' },
  { key: 'warehouse', label: 'Warehouse / Store' }
];

const STATUS_TONE: Record<RsvStatus, Tone> = { Draft: 'grey', 'Pending Approval': 'amber', Approved: 'green', Issued: 'blue' };
const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
const WEEKDAYS = ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat'];

/** Local yyyy-mm-dd */
function isoOf(d: Date): string {
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
}

function parseIso(iso: string): Date {
  return new Date(`${iso}T00:00:00`);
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
  selector: 'inv-reservation',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkTimeline, MkToast, DocKpis, DocPanel],
  templateUrl: './reservation.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', './reservation.css'],
  host: { '(document:click)': 'menuOpen.set(false)' }
})
export class ReservationPage {
  private readonly toast = inject(Toast);
  private readonly api = inject(InventoryApi);

  protected readonly crumbs: Crumb[] = [
    { label: 'Inventory', link: '/inventory' },
    { label: 'Stock Management', link: '/inventory/stock-management' },
    { label: 'Reservation' }
  ];
  protected readonly types = RSV_TYPES;
  protected readonly departments = DEPARTMENTS;
  protected readonly projects = PROJECTS;
  protected readonly warehouses = WAREHOUSES;
  protected readonly num = num;
  protected readonly itemIcon = itemIcon;

  // ---- Reservation state ----
  /** Server id of the reservation on the form, once saved (api mode) */
  private docId = RESERVATION.id;
  /** Same id as a signal, for the document panel */
  protected readonly panelId = signal(RESERVATION.id);
  protected readonly live = LIVE;
  protected readonly kpiTick = signal(0);
  protected form: RsvHeader = { ...RESERVATION.header };
  protected readonly items = signal<RsvLine[]>(RESERVATION.items.map((l) => ({ ...l })));
  protected readonly attachments = signal<Attachment[]>(RESERVATION.attachments.map((a) => ({ ...a })));
  protected readonly status = signal<RsvStatus>(RESERVATION.status);
  protected readonly stamps = signal<WorkflowStamps>({ ...RESERVATION.stamps });
  /** Reservation numbers already used (for New Reservation numbering) */
  private readonly usedNos = new Set<string>(['RSV-000427', RESERVATION.header.no]);
  private initial = this.snapshot();
  private readonly files = new Map<string, Blob>();

  protected readonly errors = signal<Errors>({});
  protected readonly selectedCode = signal<string>(RESERVATION.items[0]?.code ?? '');
  protected readonly checked = signal<Set<string>>(new Set());

  // ---- UI state ----
  protected readonly menuOpen = signal(false);
  protected readonly settingsOpen = signal(false);
  protected readonly addOpen = signal(false);
  protected readonly addQuery = signal('');
  protected readonly addPicked = signal<Set<string>>(new Set());
  protected readonly scanOpen = signal(false);
  protected scanCode = '';
  protected readonly requireApproval = signal(this.api.settings?.reservation.requireApproval ?? true);
  protected defaultDays = this.api.settings?.reservation.defaultDays ?? 10;
  protected readonly calMonth = signal(this.monthOf(RESERVATION.header.from));

  protected readonly locked = computed(() => this.status() !== 'Draft');
  protected readonly statusTone = computed(() => STATUS_TONE[this.status()]);
  protected readonly statusIcon = computed<LucideIconData>(() => (this.status() === 'Pending Approval' || this.status() === 'Draft' ? Clock : CircleCheck));
  /** Line status follows the reservation status */
  protected readonly lineStatus = computed(() => ({ Draft: 'Draft', 'Pending Approval': 'Pending', Approved: 'Reserved', Issued: 'Issued' })[this.status()]);
  protected readonly totalQty = computed(() => sumBy(this.items(), (l) => l.reserveQty));
  protected readonly allChecked = computed(() => this.items().length > 0 && this.items().every((l) => this.checked().has(l.code)));

  protected readonly selected = computed<RsvLine | null>(() => this.items().find((l) => l.code === this.selectedCode()) ?? this.items()[0] ?? null);
  protected readonly availability = computed(() => {
    const l = this.selected();
    return l ? { available: l.onHand - l.reserveQty, reserved: l.reserveQty, onOrder: ON_ORDER[l.code] ?? 0 } : null;
  });

  protected readonly steps = computed<TimelineStep[]>(() => {
    const s = this.status();
    const t = this.stamps();
    const requested = s !== 'Draft';
    const approved = s === 'Approved' || s === 'Issued';
    return [
      { label: `Requested (${this.form.requestedBy || 'Requester'})`, time: requested ? t.requestedAt : 'Not submitted', state: requested ? 'done' : 'current' },
      { label: `Approved (${RESERVATION.approver})`, time: approved ? t.approvedAt : '', state: approved ? 'done' : requested ? 'current' : 'todo' },
      { label: 'Material Issuance (Stores)', time: s === 'Issued' ? t.issuedAt : '', state: s === 'Issued' ? 'done' : approved ? 'current' : 'todo' }
    ];
  });

  protected readonly catalogChoices = computed(() => {
    const q = this.addQuery().trim().toLowerCase();
    const have = new Set(this.items().map((l) => l.code));
    return ITEM_CATALOG.filter((i) => !have.has(i.code) && (!q || `${i.code} ${i.name} ${i.category}`.toLowerCase().includes(q)));
  });

  // ---- Header-derived values (form is a plain object, so these are methods) ----
  protected dateText(iso: string): string {
    return iso ? parseIso(iso).toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' }) : '–';
  }

  /** "01 – 10 Dec 2026", "28 Nov – 05 Dec 2026" or full dates across years */
  protected period(): string {
    const { from, to } = this.form;
    if (!from || !to) return '–';
    const a = parseIso(from);
    const b = parseIso(to);
    const dd = (d: Date) => String(d.getDate()).padStart(2, '0');
    if (a.getFullYear() !== b.getFullYear()) return `${this.dateText(from)} – ${this.dateText(to)}`;
    if (a.getMonth() !== b.getMonth()) return `${dd(a)} ${MONTHS[a.getMonth()]} – ${dd(b)} ${MONTHS[b.getMonth()]} ${b.getFullYear()}`;
    return `${dd(a)} – ${dd(b)} ${MONTHS[b.getMonth()]} ${b.getFullYear()}`;
  }

  protected calLabel(): string {
    const { y, m } = this.calMonth();
    return `${MONTHS[m]} ${y}`;
  }

  protected calendarDays(): CalendarDay[] {
    const { y, m } = this.calMonth();
    const today = isoOf(new Date());
    const count = new Date(y, m + 1, 0).getDate();
    const { from, to } = this.form;
    if (LIVE) this.loadCalendar();
    const taken = this.calendar();
    return Array.from({ length: count }, (_, i) => {
      const d = new Date(y, m, i + 1);
      const iso = isoOf(d);
      const inRange = !!from && !!to && iso >= from && iso <= to && (this.selected()?.reserveQty ?? 0) > 0;
      return { iso, day: i + 1, weekday: WEEKDAYS[d.getDay()], state: inRange ? 'reserved' : taken[iso] ?? (iso < today ? 'na' : 'available') };
    });
  }

  /** What other reservations take of the selected item in the month shown (api mode) */
  private readonly calendar = signal<Record<string, DayState>>({});
  private calendarOf = '';

  private loadCalendar(): void {
    const { y, m } = this.calMonth();
    const code = this.selected()?.code ?? '';
    const month = `${y}-${String(m + 1).padStart(2, '0')}`;
    const key = [code, this.form.warehouse, month, this.status()].join('|');
    if (key === this.calendarOf) return;
    this.calendarOf = key;
    const warehouse = this.form.warehouse;
    queueMicrotask(() => void this.api.read(async () => {
      const days = code ? await reservationCalendar(this.api, code, warehouse, month) : {};
      if (key === this.calendarOf) this.calendar.set(days);
    }));
  }

  protected shiftMonth(delta: number): void {
    this.calMonth.update(({ y, m }) => {
      const d = new Date(y, m + delta, 1);
      return { y: d.getFullYear(), m: d.getMonth() };
    });
  }

  private monthOf(iso: string): { y: number; m: number } {
    const d = iso ? parseIso(iso) : new Date();
    return { y: d.getFullYear(), m: d.getMonth() };
  }

  protected rangeChanged(field: 'from' | 'to'): void {
    this.clearError(field);
    if (this.form.from && this.form.to && this.form.to < this.form.from) this.errors.update((e) => ({ ...e, to: 'Required To must be on or after Required From' }));
    else this.clearError('to');
    if (field === 'from' && this.form.from) this.calMonth.set(this.monthOf(this.form.from));
  }

  protected clearError(key: HeaderField): void {
    if (this.errors()[key]) this.errors.update((e) => ({ ...e, [key]: undefined }));
    if (LIVE && key === 'warehouse') this.items.update((list) => list.map((l) => ({ ...l, onHand: this.freeStock(l.code) })));
  }

  // ---- Lines ----
  /** Reserve quantity is kept between 1 and the free stock */
  private setQty(code: string, value: number): number {
    let applied = 0;
    this.items.update((list) => list.map((l) => {
      if (l.code !== code) return l;
      applied = Math.min(l.onHand, Math.max(1, Math.round(Number.isFinite(value) ? value : 1)));
      return { ...l, reserveQty: applied };
    }));
    return applied;
  }

  protected stepQty(line: RsvLine, delta: number): void {
    const want = line.reserveQty + delta;
    if (want > line.onHand) this.toast.show(`Only ${line.onHand} ${line.uom} available for ${line.code}`);
    else if (want >= 1) this.setQty(line.code, want);
    this.selectedCode.set(line.code);
  }

  protected typeQty(line: RsvLine, event: Event): void {
    const input = event.target as HTMLInputElement;
    const want = Number(input.value);
    const applied = this.setQty(line.code, want);
    if (want > line.onHand) this.toast.show(`Only ${line.onHand} ${line.uom} available for ${line.code}`);
    input.value = String(applied);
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

  private lineFor(code: string): RsvLine | null {
    const c = catalogItem(code);
    const free = c ? this.freeStock(c.code) : 0;
    return c && free > 0 ? { code: c.code, name: c.name, spec: c.spec, uom: c.uom, onHand: free, reserveQty: 1 } : null;
  }

  protected freeStock(code: string): number {
    if (LIVE) return stockAt(placeOf(this.form.warehouse), code).available;
    return FREE_STOCK[code] ?? 0;
  }

  protected openAdd(): void {
    this.addQuery.set('');
    this.addPicked.set(new Set());
    this.addOpen.set(true);
  }

  protected togglePick(code: string): void {
    this.addPicked.update((s) => { const n = new Set(s); n.has(code) ? n.delete(code) : n.add(code); return n; });
  }

  protected addSelected(): void {
    const lines = [...this.addPicked()].map((c) => this.lineFor(c)).filter((l): l is RsvLine => !!l);
    this.items.update((list) => [...list, ...lines]);
    if (lines[0]) this.selectedCode.set(lines[0].code);
    this.errors.update((e) => ({ ...e, items: undefined }));
    this.addOpen.set(false);
    this.toast.show(`${lines.length} item(s) added`);
  }

  protected scan(): void {
    const code = this.scanCode.trim();
    if (!code) return;
    const existing = this.items().find((l) => l.code.toLowerCase() === code.toLowerCase());
    if (existing) {
      this.stepQty(existing, 1);
    } else {
      const line = this.lineFor(code);
      if (!line) {
        this.toast.show(`No available item found for barcode "${code}"`);
        return;
      }
      this.items.update((list) => [...list, line]);
      this.selectedCode.set(line.code);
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

  protected sizeText(kb: number): string {
    return kb >= 1024 ? `${num(kb / 1024, 1)} MB` : `${num(kb)} KB`;
  }

  // ---- Save / submit / workflow ----
  private validate(full: boolean): boolean {
    const e: Errors = {};
    for (const f of REQUIRED) if (!String(this.form[f.key] ?? '').trim()) e[f.key] = `${f.label} is required`;
    if (!e.to && !e.from && this.form.to < this.form.from) e.to = 'Required To must be on or after Required From';
    if (full && !this.items().length) e.items = 'Add at least one item to reserve';
    this.errors.set(e);
    return Object.keys(e).length === 0;
  }

  /** Saves the form as a draft. The form then holds the saved document, so saving again updates it. */
  private async save(): Promise<Reservation> {
    const files = this.attachments().map((a) => ({ ...a, file: a.id ? undefined : (this.files.get(a.name) as File | undefined) }));
    const saved = await saveReservation(this.api, { ...this.snapshot(), id: this.docId }, files, this.initial.attachments);
    this.show(saved);
    return saved;
  }

  private show(r: Reservation): void {
    this.restore(r);
    this.initial = this.snapshot();
    this.files.clear();
  }

  private async act(action: 'submit' | 'approve' | 'issue', message: (r: Reservation) => string): Promise<string> {
    const done = await actOnReservation(this.api, this.docId!, action);
    this.show(done);
    await loadStock(this.api);
    return message(done);
  }

  protected saveDraft(): void {
    if (!this.validate(false)) {
      this.toast.show('Please fill in the required fields');
      return;
    }
    if (LIVE) {
      void this.api.run(async () => `${(await this.save()).header.no} saved as draft`);
      return;
    }
    this.usedNos.add(this.form.no);
    this.initial = this.snapshot();
    this.toast.show(`${this.form.no} saved as draft`);
  }

  protected submit(): void {
    if (!this.validate(true)) {
      this.toast.show('Please complete the reservation before submitting');
      return;
    }
    if (LIVE) {
      void this.api.run(async () => {
        await this.save();
        return this.act('submit', (r) => `${r.header.no} ${r.status === 'Approved' ? 'approved – stock reserved' : 'submitted for approval'}`);
      });
      return;
    }
    const now = dateTimeLabel();
    this.usedNos.add(this.form.no);
    if (this.requireApproval()) {
      this.status.set('Pending Approval');
      this.stamps.set({ requestedAt: now, approvedAt: '', issuedAt: '' });
      this.toast.show(`${this.form.no} submitted for approval`);
    } else {
      this.status.set('Approved');
      this.stamps.set({ requestedAt: now, approvedAt: now, issuedAt: '' });
      this.toast.show(`${this.form.no} approved – stock reserved`);
    }
    this.initial = this.snapshot();
  }

  protected approve(): void {
    if (LIVE) {
      void this.api.run(() => this.act('approve', (r) => `${r.header.no} approved – stock reserved`));
      return;
    }
    this.status.set('Approved');
    this.stamps.update((t) => ({ ...t, approvedAt: dateTimeLabel() }));
    this.initial = this.snapshot();
    this.toast.show(`${this.form.no} approved – stock reserved`);
  }

  protected issueMaterials(): void {
    if (LIVE) {
      void this.api.run(() => this.act('issue', (r) => `${this.totalQty()} units issued against ${r.header.no}`));
      return;
    }
    this.status.set('Issued');
    this.stamps.update((t) => ({ ...t, issuedAt: dateTimeLabel() }));
    this.initial = this.snapshot();
    this.toast.show(`${this.totalQty()} units issued against ${this.form.no}`);
  }

  protected cancel(): void {
    this.restore(this.initial);
    this.toast.show('Changes discarded');
  }

  /** After the document panel acted on the reservation: show the result, or start a new one once it is closed. */
  protected afterDocChange(d: DocDto | null): void {
    this.kpiTick.update((n) => n + 1);
    void this.api.read(async () => {
      this.show(d && !['Cancelled', 'Released', 'Reversed', 'Closed'].includes(d.status) ? reservationOf(d) : await newReservationDoc(this.api, this.defaultDays));
      await loadStock(this.api);
    });
  }

  protected newReservation(): void {
    if (LIVE) {
      void this.api.run(async () => {
        this.show(await newReservationDoc(this.api, this.defaultDays));
        return `New reservation ${this.form.no} started`;
      });
      return;
    }
    const no = nextId([...this.usedNos, this.form.no], 'RSV-', 6);
    const today = new Date();
    const end = new Date(today);
    end.setDate(end.getDate() + Math.max(0, this.defaultDays - 1));
    this.restore({
      header: { no, date: isoOf(today), type: '', from: isoOf(today), to: isoOf(end), requestedBy: '', department: '', project: '', warehouse: WAREHOUSES[0], purpose: '' },
      items: [], attachments: [], status: 'Draft', stamps: { requestedAt: '', approvedAt: '', issuedAt: '' }
    });
    this.initial = this.snapshot();
    this.toast.show(`New reservation ${no} started`);
  }

  private snapshot(): Snapshot {
    return {
      id: this.docId,
      header: { ...this.form },
      items: this.items().map((l) => ({ ...l })),
      attachments: this.attachments().map((a) => ({ ...a })),
      status: this.status(),
      stamps: { ...this.stamps() }
    };
  }

  private restore(s: Snapshot): void {
    this.docId = s.id;
    this.panelId.set(s.id);
    this.form = { ...s.header };
    this.items.set(s.items.map((l) => ({ ...l })));
    this.attachments.set(s.attachments.map((a) => ({ ...a })));
    this.status.set(s.status);
    this.stamps.set({ ...s.stamps });
    this.selectedCode.set(s.items[0]?.code ?? '');
    this.calMonth.set(this.monthOf(s.header.from));
    this.errors.set({});
    this.checked.set(new Set());
    this.scanOpen.set(false);
  }

  // ---- Import / export ----
  protected exportCsv(): void {
    downloadCsv(`${this.form.no}-items`, ['#', 'Item Code', 'Item Name', 'Specification', 'UoM', 'Available Qty', 'Reserve Qty', 'From', 'To', 'Status'],
      this.items().map((l, i) => [i + 1, l.code, l.name, l.spec, l.uom, l.onHand - l.reserveQty, l.reserveQty, this.dateText(this.form.from), this.dateText(this.form.to), this.lineStatus()]));
  }

  /** Reads "Item Code, Reserve Qty" (other columns optional) into the reserved items */
  protected importCsv(event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    input.value = '';
    if (!file) return;
    if (this.locked()) {
      this.toast.show('Only draft reservations can be edited – start a New Reservation first');
      return;
    }
    file.text().then((text) => {
      const [head, ...rows] = parseCsv(text);
      const col = (name: string) => (head ?? []).findIndex((h) => h.trim().toLowerCase() === name.toLowerCase());
      const iCode = col('Item Code');
      const iQty = col('Reserve Qty');
      if (iCode < 0 || iQty < 0) {
        this.toast.show('CSV needs "Item Code" and "Reserve Qty" columns');
        return;
      }
      const list = [...this.items()];
      let count = 0;
      for (const r of rows) {
        const base = list.find((l) => l.code.toLowerCase() === (r[iCode] ?? '').trim().toLowerCase()) ?? this.lineFor(r[iCode] ?? '');
        if (!base) continue;
        const line = { ...base, reserveQty: Math.min(base.onHand, Math.max(1, Math.round(Number(r[iQty]) || 1))) };
        const at = list.findIndex((l) => l.code === line.code);
        if (at >= 0) list[at] = line; else list.push(line);
        count++;
      }
      this.items.set(list);
      this.toast.show(count ? `${count} line(s) imported` : 'No matching items found in the file');
    });
  }

  protected saveSettings(): void {
    this.defaultDays = Math.max(1, Math.round(this.defaultDays || 1));
    if (LIVE) {
      void this.api.run(async () => {
        await this.api.saveSettings({ reservation: { requireApproval: this.requireApproval(), defaultDays: this.defaultDays } });
        this.settingsOpen.set(false);
        return 'Reservation settings saved';
      });
      return;
    }
    this.settingsOpen.set(false);
    this.toast.show('Reservation settings saved');
  }

  // ---- Icons ----
  protected readonly CalendarCheck = CalendarCheck;
  protected readonly Calendar = Calendar;
  protected readonly Plus = Plus;
  protected readonly Upload = Upload;
  protected readonly Download = Download;
  protected readonly Settings = Settings;
  protected readonly EllipsisVertical = EllipsisVertical;
  protected readonly User = User;
  protected readonly Warehouse = Warehouse;
  protected readonly Package = Package;
  protected readonly PackageCheck = PackageCheck;
  protected readonly Barcode = Barcode;
  protected readonly ChevronUp = ChevronUp;
  protected readonly ChevronDown = ChevronDown;
  protected readonly ChevronLeft = ChevronLeft;
  protected readonly ChevronRight = ChevronRight;
  protected readonly Trash2 = Trash2;
  protected readonly ChartNoAxesColumn = ChartNoAxesColumn;
  protected readonly Paperclip = Paperclip;
  protected readonly Workflow = Workflow;
  protected readonly FileText = FileText;
  protected readonly Save = Save;
  protected readonly Send = Send;
  protected readonly Search = Search;
  protected readonly X = X;
}
