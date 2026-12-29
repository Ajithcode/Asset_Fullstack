import { NgTemplateOutlet } from '@angular/common';
import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  Building2, ChartColumn, CircleCheck, Clock, Coins, Download, EllipsisVertical, Eye, FileInput, FileText, Layers, LucideAngularModule,
  Package, Pencil, Plus, Search, Settings, ShoppingCart, Truck, UserRound, Users, X
} from 'lucide-angular';
import { CartesianChart, ChartSeries, ITEM_CATALOG, Kpi, MkKpis, MkPageHead, MkToast, RA_COLORS, Toast, inr, dateLabel, downloadCsv, initials, itemIcon, nextId, num, sumBy, toneOf } from '../../kit';
import {
  CATEGORIES, CATEGORY_ITEMS, CURRENCIES, MONTHS, PAYMENT_TERMS, STATUSES, SUPPLIERS, Supplier, SupplierStatus, TODAY, contacts, performanceTrend, purchaseOrders
} from './supplier.data';
import { InventoryApi, LIVE, detailOf, refusedNote } from '../../api/inventory-api';
import { NO_DETAIL, SupplierSummary, fetchSupplier, loadSuppliers, saveSupplier, supplierContacts, supplierDetail, supplierSummary } from './supplier.api';

type DetailTab = 'overview' | 'contacts' | 'contracts' | 'items' | 'performance';
type DrawerKind = 'supplier' | 'settings';

const EMAIL_RE = /^[^\s@]+@[^\s@]+\.[^\s@]{2,}$/;
const PAGE_SIZE = 5;

/** yyyy-mm-dd → local Date (avoids the UTC shift of `new Date(iso)`) */
function parseIso(iso: string): Date | null {
  const m = /^(\d{4})-(\d{2})-(\d{2})$/.exec(iso);
  return m ? new Date(Number(m[1]), Number(m[2]) - 1, Number(m[3])) : null;
}

/** Shown until the first supplier is added */
const NO_SUPPLIER: Supplier = {
  code: '', name: 'No supplier yet', category: '', contact: '', phone: '', email: '', address: '', status: 'Active', contractNo: '', contractStart: '', contractEnd: '',
  paymentTerms: '', currency: '', spendYtd: 0, totalOrders: 0, onTime: 0, quality: 0, price: 0, rating: 0
};

@Component({
  selector: 'inv-supplier',
  standalone: true,
  imports: [FormsModule, NgTemplateOutlet, LucideAngularModule, MkPageHead, MkKpis, MkToast, CartesianChart],
  templateUrl: './supplier.html',
  styleUrls: ['../../shared/mnt-base.css', '../../kit/kit.css', './supplier.css']
})
export class SupplierPage {
  private readonly toast = inject(Toast);
  private readonly api = inject(InventoryApi);
  private readonly prefs = this.api.settings?.supplier;

  protected readonly I = { Building2, ChartColumn, CircleCheck, Clock, Coins, Download, EllipsisVertical, Eye, FileInput, FileText, Layers, Package, Pencil, Plus, Search, Settings, ShoppingCart, Truck, UserRound, Users, X };
  protected readonly crumbs = [{ label: 'Inventory', link: '/inventory' }, { label: 'Supplier' }];
  protected readonly categories = CATEGORIES;
  protected readonly statuses = STATUSES;
  protected readonly paymentTerms = PAYMENT_TERMS;
  protected readonly currencies = CURRENCIES;
  protected readonly months = MONTHS;
  protected readonly inr = inr;
  protected readonly num = num;
  protected readonly toneOf = toneOf;
  protected readonly itemIcon = itemIcon;
  protected readonly pctFmt = (v: number) => `${v}%`;

  protected readonly suppliers = signal<Supplier[]>(SUPPLIERS.map((s) => ({ ...s })));
  protected readonly selectedCode = signal(LIVE ? SUPPLIERS[0]?.code ?? '' : 'SUP-0001');
  protected readonly tab = signal<DetailTab>('overview');
  protected readonly checked = signal<Set<string>>(new Set());
  protected readonly rowMenu = signal<string | null>(null);
  protected readonly headMenu = signal(false);
  protected readonly showAllPos = signal(false);

  // Settings
  protected readonly expiryWindow = signal(this.prefs?.expiryWindowDays ?? 90);
  protected readonly defaultTerms = signal(this.prefs?.defaultPaymentTerms ?? '30 Days');
  protected readonly defaultCurrency = signal(this.prefs?.defaultCurrency ?? 'INR');

  // ----- KPIs -----
  protected readonly expiringCount = computed(() => {
    const limit = TODAY.getTime() + this.expiryWindow() * 86_400_000;
    return this.suppliers().filter((s) => {
      const end = s.contractNo ? parseIso(s.contractEnd) : null;
      return !!end && end.getTime() >= TODAY.getTime() && end.getTime() <= limit;
    }).length;
  });

  constructor() {
    if (LIVE) void this.loadSummary();
  }

  private async loadSummary(): Promise<void> {
    await this.api.read(async () => this.summary.set(await supplierSummary(this.api)));
  }

  /** KPI figures counted by the service (GET suppliers/summary); null until loaded or when not live */
  protected readonly summary = signal<SupplierSummary | null>(null);

  protected readonly kpis = computed<Kpi[]>(() => {
    const list = this.suppliers();
    const s = this.summary();
    if (s) {
      return [
        { label: 'Total Suppliers', value: num(s.totalSuppliers), icon: Users, tone: 'purple' },
        { label: 'Active Suppliers', value: num(s.activeSuppliers), icon: CircleCheck, tone: 'green' },
        { label: 'With Contract', value: num(s.withContract), icon: FileText, tone: 'amber' },
        { label: `Contracts Expiring (Next ${this.expiryWindow()} Days)`, value: num(s.contractsExpiring), icon: Clock, tone: 'red' },
        { label: 'Total Spend (YTD)', value: inr(s.totalSpendYtd), icon: Layers, tone: 'purple' }
      ];
    }
    return [
      { label: 'Total Suppliers', value: num(list.length), icon: Users, tone: 'purple' },
      { label: 'Active Suppliers', value: num(list.filter((s) => s.status === 'Active').length), icon: CircleCheck, tone: 'green' },
      { label: 'With Contract', value: num(list.filter((s) => s.contractNo).length), icon: FileText, tone: 'amber' },
      { label: `Contracts Expiring (Next ${this.expiryWindow()} Days)`, value: num(this.expiringCount()), icon: Clock, tone: 'red' },
      { label: 'Total Spend (YTD)', value: inr(sumBy(list, (s) => s.spendYtd)), icon: Layers, tone: 'purple' }
    ];
  });

  // ----- Table: search, filters, paging -----
  protected readonly search = signal('');
  protected readonly category = signal('All');
  protected readonly status = signal('All');
  protected readonly page = signal(1);

  protected readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    return this.suppliers().filter(
      (s) =>
        (this.category() === 'All' || s.category === this.category()) &&
        (this.status() === 'All' || s.status === this.status()) &&
        (!q || `${s.code} ${s.name} ${s.contact} ${s.email}`.toLowerCase().includes(q))
    );
  });
  protected readonly pageCount = computed(() => Math.max(1, Math.ceil(this.filtered().length / PAGE_SIZE)));
  protected readonly pageRows = computed(() => {
    const p = Math.min(this.page(), this.pageCount());
    return this.filtered().slice((p - 1) * PAGE_SIZE, p * PAGE_SIZE);
  });
  protected readonly pageStart = computed(() => (Math.min(this.page(), this.pageCount()) - 1) * PAGE_SIZE);
  /** Up to five page numbers around the current page */
  protected readonly pageNumbers = computed(() => {
    const total = this.pageCount();
    const start = Math.max(1, Math.min(this.page() - 2, total - 4));
    return Array.from({ length: Math.min(5, total) }, (_, k) => start + k);
  });

  protected setFilter(which: 'search' | 'category' | 'status', value: string): void {
    this[which].set(value);
    this.page.set(1);
  }

  protected goPage(p: number): void {
    this.page.set(Math.min(Math.max(1, p), this.pageCount()));
  }

  protected readonly allChecked = computed(() => this.pageRows().length > 0 && this.pageRows().every((s) => this.checked().has(s.code)));

  protected toggleCheck(code: string): void {
    this.checked.update((set) => {
      const next = new Set(set);
      if (next.has(code)) next.delete(code);
      else next.add(code);
      return next;
    });
  }

  protected toggleAll(): void {
    const codes = this.pageRows().map((s) => s.code);
    const all = this.allChecked();
    this.checked.update((set) => {
      const next = new Set(set);
      codes.forEach((c) => (all ? next.delete(c) : next.add(c)));
      return next;
    });
  }

  protected select(s: Supplier): void {
    if (s.code !== this.selectedCode()) this.showAllPos.set(false);
    this.selectedCode.set(s.code);
  }

  // ----- Selected supplier -----
  protected readonly sel = computed(() => this.suppliers().find((s) => s.code === this.selectedCode()) ?? this.suppliers()[0] ?? NO_SUPPLIER);
  private readonly detail = detailOf(this.api, this.sel, (id) => supplierDetail(this.api, id), NO_DETAIL);
  protected readonly pos = computed(() => (LIVE ? this.detail().orders : purchaseOrders(this.sel())));
  protected readonly visiblePos = computed(() => (this.showAllPos() ? this.pos() : this.pos().slice(0, 3)));
  protected readonly contactList = computed(() => (LIVE ? supplierContacts(this.sel()) : contacts(this.sel())));
  protected readonly perf = computed(() => {
    const s = this.sel();
    return [
      { label: 'Delivery Performance', value: s.onTime, text: `${s.onTime}%` },
      { label: 'Quality (Defect Free)', value: s.quality, text: `${s.quality}%` },
      { label: 'Price Competitiveness', value: s.price, text: `${s.price}%` },
      { label: 'Overall Rating', value: (s.rating / 5) * 100, text: `${s.rating} / 5`, rating: true }
    ];
  });
  protected readonly trendSeries = computed<ChartSeries[]>(() => {
    const t = LIVE ? this.detail().trend : performanceTrend(this.sel());
    return [
      { name: 'On-time Delivery %', values: t.delivery, color: RA_COLORS.purple, type: 'line', area: true },
      { name: 'Quality %', values: t.quality, color: RA_COLORS.green, type: 'line' }
    ];
  });
  protected readonly suppliedItems = computed(() => {
    if (LIVE) return this.detail().items;
    const s = this.sel();
    const cats = CATEGORY_ITEMS[s.category] ?? [];
    const seed = Number(s.code.replace(/\D/g, ''));
    return ITEM_CATALOG.filter((i) => cats.includes(i.category)).map((i, k) => ({
      item: i,
      // Supplier price is a deterministic offset from the catalog cost
      price: Math.round(i.unitCost * (0.92 + ((seed + k) % 5) * 0.03) * 100) / 100,
      leadDays: 3 + ((seed + k * 2) % 9)
    }));
  });

  protected contactInitials(name: string): string {
    return initials(name.replace(/^(Mr|Ms|Mrs|Dr)\.\s*/, ''));
  }

  protected contractValidity(s: Supplier): string {
    const a = parseIso(s.contractStart);
    const b = parseIso(s.contractEnd);
    return a && b ? `${dateLabel(a)} – ${dateLabel(b)}` : '—';
  }

  protected contractState(s: Supplier): string {
    const end = parseIso(s.contractEnd);
    if (!s.contractNo || !end) return 'No Contract';
    if (end < TODAY) return 'Expired';
    return end.getTime() - TODAY.getTime() <= this.expiryWindow() * 86_400_000 ? 'Expiring' : 'Active';
  }

  protected daysLeft(s: Supplier): number {
    const end = parseIso(s.contractEnd);
    return end ? Math.round((end.getTime() - TODAY.getTime()) / 86_400_000) : 0;
  }

  protected statusTone(status: string): string {
    if (status === 'Received' || status === 'Active') return 'green';
    if (status === 'Closed' || status === 'Inactive' || status === 'No Contract') return 'grey';
    if (status === 'Open') return 'blue';
    return toneOf(status) === 'grey' ? 'amber' : toneOf(status);
  }

  // ----- Row / header actions -----
  /** Reads the suppliers again after a change, keeping (or moving) the selection */
  private async reload(code = this.selectedCode()): Promise<void> {
    await loadSuppliers(this.api);
    void this.loadSummary();
    this.suppliers.set([...SUPPLIERS]);
    this.selectedCode.set(SUPPLIERS.some((s) => s.code === code) ? code : SUPPLIERS[0]?.code ?? '');
    this.goPage(this.page());
  }

  protected setStatus(s: Supplier, status: SupplierStatus): void {
    if (LIVE) {
      this.rowMenu.set(null);
      this.headMenu.set(false);
      if (!s.id) return;
      void this.api.run(async () => {
        await this.api.put(`suppliers/${s.id}/status`, { status });
        await this.reload();
        return `${s.name} set to ${status}`;
      });
      return;
    }
    this.suppliers.update((list) => list.map((x) => (x.code === s.code ? { ...x, status } : x)));
    this.rowMenu.set(null);
    this.headMenu.set(false);
    this.toast.show(`${s.name} set to ${status}`);
  }

  protected remove(s: Supplier): void {
    if (LIVE) {
      this.rowMenu.set(null);
      this.headMenu.set(false);
      if (!s.id) return;
      void this.api.run(async () => {
        await this.api.delete(`suppliers/${s.id}`);
        await this.reload();
        return `${s.name} removed`;
      });
      return;
    }
    this.suppliers.update((list) => list.filter((x) => x.code !== s.code));
    this.rowMenu.set(null);
    this.headMenu.set(false);
    if (this.selectedCode() === s.code) this.selectedCode.set(this.suppliers()[0]?.code ?? '');
    this.goPage(this.page());
    this.toast.show(`${s.name} removed`);
  }

  // ----- Add / edit drawer -----
  protected readonly drawer = signal<DrawerKind | null>(null);
  protected readonly errors = signal<Record<string, string>>({});
  protected editing: string | null = null;
  protected form = this.blank();
  protected settingsForm = { expiryWindow: 90, terms: '30 Days', currency: 'INR' };

  private blank() {
    return {
      name: '', category: '', contact: '', phone: '', email: '', address: '', status: 'Active' as SupplierStatus,
      contractNo: '', contractStart: '', contractEnd: '', paymentTerms: this.defaultTerms(), currency: this.defaultCurrency()
    };
  }

  protected openAdd(): void {
    this.editing = null;
    this.form = this.blank();
    this.errors.set({});
    this.drawer.set('supplier');
  }

  /** Edit starts from the supplier as saved now (GET suppliers/{id}). */
  protected openEdit(s: Supplier): void {
    if (LIVE && s.id) {
      void this.api.read(async () => {
        const fresh = { ...s, ...(await fetchSupplier(this.api, s.id!)) };
        this.suppliers.update((list) => list.map((x) => (x.code === s.code ? fresh : x)));
        this.fillEdit(fresh);
      });
      return;
    }
    this.fillEdit(s);
  }

  private fillEdit(s: Supplier): void {
    this.select(s);
    this.rowMenu.set(null);
    this.headMenu.set(false);
    this.editing = s.code;
    const { name, category, contact, phone, email, address, status, contractNo, contractStart, contractEnd, paymentTerms, currency } = s;
    this.form = { name, category, contact, phone, email, address, status, contractNo, contractStart, contractEnd, paymentTerms, currency };
    this.errors.set({});
    this.drawer.set('supplier');
  }

  protected openSettings(): void {
    this.settingsForm = { expiryWindow: this.expiryWindow(), terms: this.defaultTerms(), currency: this.defaultCurrency() };
    this.errors.set({});
    this.drawer.set('settings');
  }

  protected closeDrawer(): void {
    this.drawer.set(null);
  }

  protected save(): void {
    const f = this.form;
    const e: Record<string, string> = {};
    if (!f.name.trim()) e['name'] = 'Supplier name is required';
    if (!f.category) e['category'] = 'Select a category';
    if (!f.contact.trim()) e['contact'] = 'Contact person is required';
    if (!f.email.trim()) e['email'] = 'Email is required';
    else if (!EMAIL_RE.test(f.email.trim())) e['email'] = 'Enter a valid email address';
    if (f.contractNo.trim()) {
      if (!f.contractStart || !f.contractEnd) e['contractEnd'] = 'Contract start and end dates are required';
      else if (f.contractEnd < f.contractStart) e['contractEnd'] = 'End date must be after the start date';
    }
    this.errors.set(e);
    if (Object.keys(e).length) return;

    const data = { ...f, name: f.name.trim(), contact: f.contact.trim(), email: f.email.trim(), contractNo: f.contractNo.trim() };
    if (LIVE) {
      const before = this.suppliers().find((s) => s.code === this.editing);
      void this.api.run(async () => {
        const { code } = await saveSupplier(this.api, data, before?.id);
        if (!before) {
          this.search.set('');
          this.category.set('All');
          this.status.set('All');
        }
        await this.reload(code);
        if (!before) this.page.set(this.pageCount());
        this.closeDrawer();
        return before ? `${data.name} updated` : `Supplier ${code} added`;
      });
      return;
    }
    if (this.editing) {
      const code = this.editing;
      this.suppliers.update((list) => list.map((s) => (s.code === code ? { ...s, ...data } : s)));
      this.toast.show(`${data.name} updated`);
    } else {
      const code = nextId(this.suppliers().map((s) => s.code), 'SUP-', 4);
      this.suppliers.update((list) => [...list, { code, ...data, spendYtd: 0, totalOrders: 0, onTime: 0, quality: 0, price: 0, rating: 0 }]);
      this.selectedCode.set(code);
      this.search.set('');
      this.category.set('All');
      this.status.set('All');
      this.page.set(this.pageCount());
      this.toast.show(`Supplier ${code} added`);
    }
    this.closeDrawer();
  }

  protected saveSettings(): void {
    const f = this.settingsForm;
    if (!(f.expiryWindow >= 7 && f.expiryWindow <= 365)) {
      this.errors.set({ expiryWindow: 'Enter between 7 and 365 days' });
      return;
    }
    this.expiryWindow.set(f.expiryWindow);
    this.defaultTerms.set(f.terms);
    this.defaultCurrency.set(f.currency);
    if (LIVE) {
      void this.api.run(async () => {
        await this.api.saveSettings({ supplier: { expiryWindowDays: f.expiryWindow, defaultPaymentTerms: f.terms, defaultCurrency: f.currency } });
        this.closeDrawer();
        return 'Supplier settings saved';
      });
      return;
    }
    this.toast.show('Supplier settings saved');
    this.closeDrawer();
  }

  // ----- Import / export -----
  private readonly csvHeaders = ['Supplier Code', 'Supplier Name', 'Category', 'Contact Person', 'Phone', 'Email', 'Status', 'Contract No', 'Spend YTD'];

  protected exportCsv(): void {
    downloadCsv('suppliers', this.csvHeaders, this.filtered().map((s) => [s.code, s.name, s.category, s.contact, s.phone, s.email, s.status, s.contractNo, s.spendYtd]));
  }

  protected importCsv(event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    if (!file) return;
    file.text().then((text) => {
      const known = new Set(this.suppliers().map((s) => s.code));
      const added: Supplier[] = [];
      for (const line of text.split(/\r?\n/).slice(1)) {
        if (!line.trim()) continue;
        const [code, name, category, contact, phone, email, status, contractNo] = line.split(',').map((c) => c.trim().replace(/^"|"$/g, ''));
        if (!name || !email || !EMAIL_RE.test(email)) continue;
        const id = code && !known.has(code) ? code : nextId([...known], 'SUP-', 4);
        known.add(id);
        added.push({
          code: id, name, category: category || CATEGORIES[0]!, contact: contact || '—', phone: phone || '', email, address: '',
          status: STATUSES.includes(status as SupplierStatus) ? (status as SupplierStatus) : 'Active',
          contractNo: contractNo || '', contractStart: '', contractEnd: '', paymentTerms: this.defaultTerms(), currency: this.defaultCurrency(),
          spendYtd: 0, totalOrders: 0, onTime: 0, quality: 0, price: 0, rating: 0
        });
      }
      if (LIVE && added.length) {
        void this.api.run(async () => {
          const r = await this.api.each(added, (s) => saveSupplier(this.api, s, undefined, s.code));
          await this.reload();
          return `Imported ${r.saved} supplier(s)${refusedNote(r)}`;
        });
        return;
      }
      this.suppliers.update((list) => [...list, ...added]);
      this.toast.show(added.length ? `Imported ${added.length} supplier(s)` : 'No valid rows found (needs Supplier Name and Email columns)');
    });
    input.value = '';
  }
}
