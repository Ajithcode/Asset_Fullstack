import { Component, ElementRef, computed, inject, signal, viewChild } from '@angular/core';
import { sampleDay } from 'shared-ui';
import { FormsModule } from '@angular/forms';
import {
  Box, ChartColumn, Clock, Coins, Download, EllipsisVertical, FileInput, LucideAngularModule, Pencil, Plus, Search, Settings, TriangleAlert, X
} from 'lucide-angular';
import { ITEM_CATALOG, Kpi, MkKpis, MkPageHead, MkToast, Toast, inr, catalogItem, dateLabel, downloadCsv, itemIcon, num, sumBy } from '../../kit';
import { CostHistory, CostRow, METHODS, METHOD_SHORT, OTHER_ITEMS, ROWS, ValuationMethod, WAREHOUSES } from './unit-cost.data';
import { InventoryApi, LIVE, detailOf } from '../../api/inventory-api';
import { CATEGORY_OPTIONS, UnitCostDetail, UnitCostSummary, addCostEntry, costHistory, deleteCostEntry, exportUnitCosts, loadUnitCosts, openingStock, setCost, unitCostDetail, unitCostSummary } from './unit-cost.api';
import { HttpClient } from '@angular/common/http';

type DrawerKind = 'add' | 'settings';

const PAGE_SIZE = 5;
const TODAY_ISO = sampleDay(0);

function parseIso(iso: string): Date | null {
  const m = /^(\d{4})-(\d{2})-(\d{2})$/.exec(iso);
  return m ? new Date(Number(m[1]), Number(m[2]) - 1, Number(m[3])) : null;
}

/** Row joined with its catalog item */
interface ViewRow extends CostRow {
  name: string;
  spec: string;
  category: string;
  uom: string;
  value: number;
}

@Component({
  selector: 'inv-unit-cost',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkKpis, MkToast],
  templateUrl: './unit-cost.html',
  styleUrls: ['../../shared/mnt-base.css', '../../kit/kit.css', './unit-cost.css']
})
export class UnitCostPage {
  private readonly toast = inject(Toast);
  private readonly api = inject(InventoryApi);
  private readonly http = inject(HttpClient);
  private readonly costInput = viewChild<ElementRef<HTMLInputElement>>('costInput');
  private readonly detailsCard = viewChild<ElementRef<HTMLElement>>('detailsCard');

  protected readonly I = { Box, ChartColumn, Clock, Coins, Download, EllipsisVertical, FileInput, Pencil, Plus, Search, Settings, X };
  protected readonly crumbs = [{ label: 'Inventory', link: '/inventory' }, { label: 'Unit Cost' }];
  protected readonly methods = METHODS;
  protected readonly methodShort = METHOD_SHORT;
  protected readonly warehouses = WAREHOUSES;
  protected readonly num = num;
  protected readonly inr = inr;
  protected readonly itemIcon = itemIcon;

  protected readonly rows = signal<CostRow[]>(ROWS.map((r) => ({ ...r, history: [...r.history] })));
  protected readonly selectedCode = signal(LIVE ? ROWS[0]?.code ?? '' : 'SP-000184');
  protected readonly checked = signal<Set<string>>(new Set());
  protected readonly rowMenu = signal<string | null>(null);
  protected readonly defaultMethod = signal<ValuationMethod>((this.api.settings?.unitCost.defaultValuationMethod as ValuationMethod) ?? 'Weighted Average');

  protected readonly view = computed<ViewRow[]>(() =>
    this.rows().map((r) => {
      const c = catalogItem(r.code);
      return { ...r, name: c?.name ?? r.code, spec: c?.spec ?? '', category: c?.category ?? '—', uom: c?.uom ?? 'Nos', value: r.unitCost * r.stock };
    })
  );

  /** Catalog items that have no unit cost yet (candidates for Add Unit Cost) */
  protected readonly uncosted = computed(() => ITEM_CATALOG.filter((i) => !this.rows().some((r) => r.code === i.code)));

  // ----- KPIs (listed rows + rest of the register) -----
  protected readonly withCost = computed(() => OTHER_ITEMS.withCost + this.rows().length);
  protected readonly kpis = computed<Kpi[]>(() => {
    const rows = this.view();
    const withCost = this.withCost();
    const avg = (OTHER_ITEMS.costSum + sumBy(rows, (r) => r.unitCost)) / (withCost || 1);
    const s = this.summary();
    if (s) {
      return [
        { label: 'Total Items', value: num(s.items), icon: Box, tone: 'purple' },
        { label: 'Items with Unit Cost', value: num(s.items - s.withoutCost), icon: Coins, tone: 'green' },
        { label: 'Items without Unit Cost', value: num(s.withoutCost), icon: TriangleAlert, tone: 'red' },
        { label: 'Average Unit Cost', value: inr(avg, 2), icon: ChartColumn, tone: 'purple' },
        { label: 'Total Inventory Value', value: inr(s.totalValue), icon: Coins, tone: 'blue' }
      ];
    }
    return [
      { label: 'Total Items', value: num(OTHER_ITEMS.total + ITEM_CATALOG.length), icon: Box, tone: 'purple' },
      { label: 'Items with Unit Cost', value: num(withCost), icon: Coins, tone: 'green' },
      { label: 'Items without Unit Cost', value: num(OTHER_ITEMS.withoutCost + this.uncosted().length), icon: TriangleAlert, tone: 'red' },
      { label: 'Average Unit Cost', value: inr(avg, 2), icon: ChartColumn, tone: 'purple' },
      { label: 'Total Inventory Value', value: inr(OTHER_ITEMS.value + sumBy(rows, (r) => r.value)), icon: Coins, tone: 'blue' }
    ];
  });

  // ----- Table filters & paging -----
  protected readonly search = signal('');
  protected readonly category = signal('All');
  protected readonly warehouse = signal('All');
  protected readonly page = signal(1);
  protected readonly categories = computed(() => (LIVE ? [...CATEGORY_OPTIONS] : [...new Set(ITEM_CATALOG.map((i) => i.category))].sort()));

  protected readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    return this.view().filter(
      (r) =>
        (this.category() === 'All' || r.category === this.category()) &&
        (this.warehouse() === 'All' || r.warehouse === this.warehouse()) &&
        (!q || `${r.code} ${r.name} ${r.spec} ${r.category}`.toLowerCase().includes(q))
    );
  });
  protected readonly pageCount = computed(() => Math.max(1, Math.ceil(this.filtered().length / PAGE_SIZE)));
  protected readonly pageStart = computed(() => (Math.min(this.page(), this.pageCount()) - 1) * PAGE_SIZE);
  protected readonly pageRows = computed(() => this.filtered().slice(this.pageStart(), this.pageStart() + PAGE_SIZE));
  protected readonly pages = computed(() => Array.from({ length: this.pageCount() }, (_, k) => k + 1));

  protected setFilter(which: 'search' | 'category' | 'warehouse', value: string): void {
    this[which].set(value);
    this.page.set(1);
  }

  protected readonly allChecked = computed(() => this.pageRows().length > 0 && this.pageRows().every((r) => this.checked().has(r.code)));

  protected toggleCheck(code: string): void {
    this.checked.update((s) => {
      const next = new Set(s);
      if (next.has(code)) next.delete(code);
      else next.add(code);
      return next;
    });
  }

  protected toggleAll(): void {
    const all = this.allChecked();
    const codes = this.pageRows().map((r) => r.code);
    this.checked.update((s) => {
      const next = new Set(s);
      codes.forEach((c) => (all ? next.delete(c) : next.add(c)));
      return next;
    });
  }

  // ----- Selected item & details form -----
  private readonly selRow = computed<ViewRow | null>(() => this.view().find((r) => r.code === this.selectedCode()) ?? this.view()[0] ?? null);
  /** The open item, keyed with the change counter so a saved change is read again */
  private readonly selKey = computed(() => {
    const id = this.selRow()?.id;
    return { id: id ? `${id}#${this.costVersion()}` : undefined };
  });
  private readonly liveHistory = detailOf<CostHistory[]>(this.api, this.selKey, (key) => costHistory(this.api, key.split('#')[0]), []);
  /** Previous cost and cost under each method (GET unit-cost/{itemId}) */
  protected readonly liveDetail = detailOf<UnitCostDetail | null>(this.api, this.selKey, (key) => unitCostDetail(this.api, key.split('#')[0]), null);
  protected readonly sel = computed<ViewRow | null>(() => {
    const row = this.selRow();
    return LIVE && row && this.liveHistory().length ? { ...row, history: this.liveHistory() } : row;
  });
  protected form = { method: 'Weighted Average' as ValuationMethod | '', cost: 0 as number | null, date: '', remarks: '' };
  protected readonly errors = signal<Record<string, string>>({});

  constructor() {
    this.resetForm();
    if (LIVE) void this.loadSummary();
  }

  /** Inventory Valuation totals counted by the service (GET unit-cost/summary); null until loaded or when not live */
  protected readonly summary = signal<UnitCostSummary | null>(null);
  /** Bumped after a change so the open item's history and detail are read again */
  private readonly costVersion = signal(0);

  private async loadSummary(): Promise<void> {
    await this.api.read(async () => this.summary.set(await unitCostSummary(this.api)));
  }

  /** Reads the costs again after a change and shows the given item */
  private async reload(code = this.selectedCode()): Promise<void> {
    await loadUnitCosts(this.api);
    this.rows.set([...ROWS]);
    this.costVersion.update((v) => v + 1);
    void this.loadSummary();
    this.select(ROWS.some((r) => r.code === code) ? code : ROWS[0]?.code ?? '');
  }

  protected previousCost(r: ViewRow): number | null {
    const d = this.liveDetail();
    if (LIVE && d) return d.previousUnitCost || null;
    return r.history[1]?.cost ?? null;
  }

  protected select(code: string, focus = false): void {
    this.selectedCode.set(code);
    this.resetForm();
    this.rowMenu.set(null);
    if (focus) this.focusForm();
  }

  protected resetForm(): void {
    const r = this.sel();
    this.errors.set({});
    if (LIVE) this.form = { method: r?.method ?? '', cost: r?.unitCost ?? null, date: r ? TODAY_ISO : '', remarks: '' };
    else this.form = r
      ? { method: r.method, cost: r.unitCost, date: r.history[0]?.date ?? TODAY_ISO, remarks: r.history[0]?.source === 'Manual Update' ? 'Price revised as per latest supplier quotation.' : '' }
      : { method: '', cost: null, date: '', remarks: '' };
  }

  protected focusForm(): void {
    // Wait a tick so a newly selected row has rendered into the form
    setTimeout(() => {
      this.detailsCard()?.nativeElement.scrollIntoView({ behavior: 'smooth', block: 'center' });
      this.costInput()?.nativeElement.focus();
      this.costInput()?.nativeElement.select();
    });
  }

  protected updateCost(): void {
    const r = this.sel();
    if (!r) return;
    const f = this.form;
    const e: Record<string, string> = {};
    if (!f.method) e['method'] = 'Valuation method is required';
    if (f.cost === null || !(f.cost > 0)) e['cost'] = 'Enter a unit cost above 0';
    if (!f.date) e['date'] = 'Effective date is required';
    else if (f.date > TODAY_ISO) e['date'] = 'Effective date cannot be in the future';
    this.errors.set(e);
    if (Object.keys(e).length) return;

    const cost = Math.round(f.cost! * 100) / 100;
    const costChanged = cost !== r.unitCost;
    const methodChanged = f.method !== r.method;
    if (!costChanged && !methodChanged) {
      this.toast.show('No changes to update');
      return;
    }
    if (LIVE) {
      void this.api.run(async () => {
        // A new cost is a history entry (POST .../history); a method-only change updates the item (PUT)
        const inUse = costChanged
          ? await addCostEntry(this.api, r.id!, f.method, cost, f.date, 'Manual Update', f.remarks)
          : await setCost(this.api, r.id!, f.method, cost, f.date, 'Manual Update', f.remarks);
        await this.reload();
        if (!costChanged) return `${r.code} valuation method set to ${f.method}`;
        return inUse === cost ? `${r.code} unit cost updated to INR ${num(cost, 2)}`
          : `Cost recorded for ${this.dateOf(f.date)}; the later cost of INR ${num(inUse, 2)} stays in use`;
      });
      return;
    }
    const entry: CostHistory = { cost, date: f.date, source: 'Manual Update' };
    this.rows.update((list) =>
      list.map((x) =>
        x.code === r.code
          ? { ...x, method: f.method as ValuationMethod, unitCost: cost, history: costChanged ? [entry, ...x.history] : x.history }
          : x
      )
    );
    this.resetForm();
    this.toast.show(costChanged ? `${r.code} unit cost updated to INR ${num(cost, 2)}` : `${r.code} valuation method set to ${f.method}`);
  }

  /** DELETE unit-cost/{itemId}/history/{entryId}: removes a scheduled cost or the latest manual cost. */
  protected deleteEntry(r: ViewRow, h: CostHistory): void {
    if (!r.id || !h.id) return;
    void this.api.run(async () => {
      await deleteCostEntry(this.api, r.id!, h.id!);
      await this.reload(r.code);
      return `Cost entry of INR ${num(h.cost, 2)} (${this.dateOf(h.date)}) removed`;
    });
  }

  protected lastUpdate(r: CostRow): string {
    const d = parseIso(r.history[0]?.date ?? '');
    return d ? dateLabel(d) : '—';
  }

  protected dateOf(iso: string): string {
    const d = parseIso(iso);
    return d ? dateLabel(d) : iso;
  }

  protected methodTone(m: ValuationMethod): string {
    return m === 'FIFO' ? 'fifo' : m === 'LIFO' ? 'lifo' : 'wavg';
  }

  protected readonly valueByMethod = computed(() => {
    const rows = this.view();
    const total = sumBy(rows, (r) => r.value) || 1;
    return METHODS.map((m) => {
      const v = sumBy(rows.filter((r) => r.method === m), (r) => r.value);
      return { method: m, value: v, share: Math.round((v / total) * 100) };
    });
  });

  protected removeCost(r: CostRow): void {
    if (LIVE) {
      this.rowMenu.set(null);
      void this.api.run(async () => {
        await this.api.delete(`unit-cost/${r.id}`);
        await this.reload();
        return `Unit cost removed for ${r.code}`;
      });
      return;
    }
    this.rows.update((list) => list.filter((x) => x.code !== r.code));
    this.rowMenu.set(null);
    if (this.selectedCode() === r.code) this.select(this.rows()[0]?.code ?? '');
    this.toast.show(`Unit cost removed for ${r.code}`);
  }

  // ----- Drawers -----
  protected readonly drawer = signal<DrawerKind | null>(null);
  protected readonly todayIso = TODAY_ISO;
  protected addForm = { code: '', method: 'Weighted Average' as ValuationMethod, cost: null as number | null, stock: 0, warehouse: WAREHOUSES[0]!, date: TODAY_ISO };
  protected settingsForm: { method: ValuationMethod } = { method: 'Weighted Average' };

  protected openAdd(): void {
    const first = this.uncosted()[0];
    this.addForm = { code: first?.code ?? '', method: this.defaultMethod(), cost: first?.unitCost || null, stock: first?.onHand ?? 0, warehouse: WAREHOUSES[0]!, date: TODAY_ISO };
    this.errors.set({});
    this.drawer.set('add');
  }

  protected onAddItem(code: string): void {
    this.addForm.code = code;
    this.addForm.cost = catalogItem(code)?.unitCost || null;
    if (LIVE) this.addForm.stock = catalogItem(code)?.onHand ?? 0;
  }

  protected openSettings(): void {
    this.settingsForm = { method: this.defaultMethod() };
    this.drawer.set('settings');
  }

  protected closeDrawer(): void {
    this.drawer.set(null);
    this.resetForm();
  }

  protected saveAdd(): void {
    const f = this.addForm;
    const e: Record<string, string> = {};
    if (!f.code) e['code'] = 'Select an item';
    if (f.cost === null || !(f.cost > 0)) e['addCost'] = 'Enter a unit cost above 0';
    if (f.stock === null || f.stock < 0) e['stock'] = 'Stock cannot be negative';
    if (!f.date) e['addDate'] = 'Effective date is required';
    const held = catalogItem(f.code)?.onHand ?? 0;
    if (LIVE && held > 0 && f.stock !== held) e['stock'] = `${num(held)} in stock; change it in Stock Adjustment`;
    this.errors.set(e);
    if (Object.keys(e).length) return;
    if (LIVE) {
      void this.api.run(async () => {
        const id = catalogItem(f.code)?.id ?? '';
        await setCost(this.api, id, f.method, f.cost!, f.date, 'Initial Cost');
        if (f.stock && !held) await openingStock(this.api, id, f.warehouse, f.stock, f.cost!);
        this.search.set('');
        this.category.set('All');
        this.warehouse.set('All');
        this.page.set(1);
        this.drawer.set(null);
        await this.reload(f.code);
        return `Unit cost added for ${f.code}`;
      });
      return;
    }
    const row: CostRow = { code: f.code, method: f.method, unitCost: f.cost!, stock: f.stock || 0, warehouse: f.warehouse, history: [{ cost: f.cost!, date: f.date, source: 'Initial Cost' }] };
    this.rows.update((list) => [row, ...list]);
    this.search.set('');
    this.category.set('All');
    this.warehouse.set('All');
    this.page.set(1);
    this.drawer.set(null);
    this.select(f.code);
    this.toast.show(`Unit cost added for ${f.code}`);
  }

  protected saveSettings(): void {
    this.defaultMethod.set(this.settingsForm.method);
    this.drawer.set(null);
    if (LIVE) {
      const method = this.settingsForm.method;
      void this.api.run(async () => {
        await this.api.saveSettings({ unitCost: { defaultValuationMethod: method } });
        return `Default valuation method: ${method}`;
      });
      return;
    }
    this.toast.show(`Default valuation method: ${this.settingsForm.method}`);
  }

  // ----- Import / export -----
  private readonly csvHeaders = ['Item Code', 'Item Name', 'Category', 'Valuation Method', 'Unit Cost (INR)', 'Current Stock', 'Inventory Value (INR)', 'Last Cost Update'];

  protected exportCsv(): void {
    if (LIVE) {
      void this.api.read(() => exportUnitCosts(this.http, { search: this.search().trim(), category: this.category() === 'All' ? '' : this.category() }));
      return;
    }
    downloadCsv('item-unit-cost', this.csvHeaders, this.filtered().map((r) => [r.code, r.name, r.category, r.method, r.unitCost.toFixed(2), r.stock, r.value.toFixed(2), this.lastUpdate(r)]));
  }

  /** Accepts the exported layout: Item Code, (Item Name), (Category), Valuation Method, Unit Cost, Current Stock */
  protected importCsv(event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    if (!file) return;
    file.text().then((text) => {
      if (LIVE) {
        void this.api.run(async () => {
          const r = await this.api.post<{ updated: number; unchanged: number; skipped: { itemCode: string | null; reason: string }[] }>('unit-cost/import', { csv: text });
          await this.reload();
          const s = r.skipped[0];
          return `Import: ${r.updated} updated, ${r.unchanged} unchanged${s ? `, ${r.skipped.length} skipped (${s.itemCode ?? 'row'}: ${s.reason})` : ''}`;
        });
        return;
      }
      let updated = 0;
      let added = 0;
      const list = this.rows().map((r) => ({ ...r }));
      for (const line of text.split(/\r?\n/).slice(1)) {
        const [code, , , method, costText, stockText] = line.split(',').map((c) => c.trim().replace(/^"|"$/g, ''));
        const cost = Number(costText);
        if (!code || !(cost > 0)) continue;
        const m: ValuationMethod = METHODS.includes(method as ValuationMethod) ? (method as ValuationMethod) : this.defaultMethod();
        const existing = list.find((r) => r.code === code.toUpperCase());
        const entry: CostHistory = { cost, date: TODAY_ISO, source: 'Import' };
        if (existing) {
          if (existing.unitCost !== cost) existing.history = [entry, ...existing.history];
          existing.unitCost = cost;
          existing.method = m;
          if (stockText) existing.stock = Number(stockText) || existing.stock;
          updated++;
        } else if (catalogItem(code)) {
          list.unshift({ code: catalogItem(code)!.code, method: m, unitCost: cost, stock: Number(stockText) || 0, warehouse: WAREHOUSES[0]!, history: [entry] });
          added++;
        }
      }
      this.rows.set(list);
      this.resetForm();
      this.toast.show(updated + added ? `Import: ${updated} updated, ${added} added` : 'No matching rows (needs Item Code and Unit Cost columns)');
    });
    input.value = '';
  }
}
