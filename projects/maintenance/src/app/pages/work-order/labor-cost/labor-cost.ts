import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { isMockMode } from 'shared-ui';
import { MntRecordsApi } from '../../../shared/mnt-records-api';
import { MntRecordTable } from '../../../shared/mnt-record-table';
import { COST_RECORD_FIELDS } from '../../../shared/mnt-record-fields';
import {
  ArrowDown, ArrowUp, Boxes, ChartColumn, ChevronDown, Calculator, Check, Cog, Coins, EllipsisVertical, FileText, Layers, LucideAngularModule,
  LucideIconData, Package, Paperclip, Plus, Truck, Upload, Users, Wrench, X
} from 'lucide-angular';
import {
  LaborEntry, MkToast, MkWoHeader, OtherCost, Toast, WorkOrderStore, inr, dateLabel, dateTimeLabel, downloadCsv, initials, laborCost,
  laborHours, nextId, num, otherCostTotal
} from '../../../kit';
import {
  COST_ATTACHMENTS, COST_CATEGORIES, COST_HISTORY, LABOR_DATE, LABOR_ROLES, TECHNICIAN_DIRECTORY, WO_STATUSES, WoAttachment, WoEvent, WoStatus
} from './labor-cost.data';

type LocalTab = 'Labor / Cost' | 'Overview' | 'History' | 'Attachments';

interface LaborForm {
  name: string;
  empId: string;
  role: string;
  date: string;
  start: string;
  end: string;
  rate: number | null;
}

interface CostForm {
  item: string;
  category: string;
  description: string;
  qty: number | null;
  unitCost: number | null;
}

const EMPTY_LABOR: LaborForm = { name: '', empId: '', role: '', date: LABOR_DATE, start: '09:00', end: '13:00', rate: null };
const EMPTY_COST: CostForm = { item: '', category: '', description: '', qty: 1, unitCost: null };

const CATEGORY_ICONS: Record<string, LucideIconData> = { 'Service Cost': Truck, 'Equipment Rental': Wrench, Consumables: Cog };

@Component({
  selector: 'mnt-labor-cost',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkWoHeader, MkToast, MntRecordTable],
  templateUrl: './labor-cost.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', './labor-cost.css']
})
export class LaborCostPage {
  readonly wo = inject(WorkOrderStore);
  private readonly toast = inject(Toast);
  /** api mode: this work order's asset in /api/cost-tracking (list, add, edit, delete) */
  protected readonly live = !isMockMode();
  protected readonly costStore = inject(MntRecordsApi).costs;
  protected readonly costFields = COST_RECORD_FIELDS;
  /** A new cost line starts from this work order's figures */
  readonly costDefaults = computed(() => ({
    assetId: this.wo.header.asset,
    assetName: this.wo.header.assetName,
    laborCost: this.wo.laborTotal(),
    sparePartsCost: this.wo.materialsCost(),
    totalMaintenanceCost: this.wo.actualCost(),
    budgetAllocation: this.wo.estimatedCost(),
    costPerAsset: this.wo.actualCost()
  }));

  readonly tab = signal<LocalTab>('Labor / Cost');
  readonly menu = signal<string | null>(null);
  readonly laborChecked = signal<Set<string>>(new Set());
  readonly costChecked = signal<Set<string>>(new Set());
  readonly history = signal<WoEvent[]>(COST_HISTORY.map((h) => ({ ...h })));
  readonly attachments = signal<WoAttachment[]>(COST_ATTACHMENTS.map((a) => ({ ...a })));

  // Cost summary (all derived from the shared work order store)
  readonly variance = computed(() => this.wo.estimatedCost() - this.wo.actualCost());
  readonly variancePct = computed(() => (this.wo.estimatedCost() ? (Math.abs(this.variance()) / this.wo.estimatedCost()) * 100 : 0));
  readonly barMax = computed(() => Math.max(this.wo.estimatedCost(), this.wo.actualCost(), 1));

  // Drawers
  readonly drawer = signal<'labor' | 'cost' | null>(null);
  editingId: string | null = null;
  laborForm: LaborForm = { ...EMPTY_LABOR };
  costForm: CostForm = { ...EMPTY_COST };
  submitted = false;

  readonly statuses = WO_STATUSES;
  readonly categories = COST_CATEGORIES;
  readonly roles = LABOR_ROLES;
  readonly directory = TECHNICIAN_DIRECTORY;

  readonly inr = inr;
  readonly abs = Math.abs;
  readonly noErrors: Record<string, string> = {};
  readonly num = num;
  readonly initials = initials;
  readonly hours = laborHours;
  readonly cost = laborCost;
  readonly otherCost = otherCostTotal;
  categoryIcon = (c: string) => CATEGORY_ICONS[c] ?? Package;

  onTab(label: string): void {
    this.tab.set(label as LocalTab);
  }

  /** The header's "Labor / Cost" tab links to this same route, so the router ignores it; switch back to the main view here */
  onHeaderClick(event: MouseEvent): void {
    const link = (event.target as HTMLElement).closest('a.utab');
    if (link?.textContent?.trim() === 'Labor / Cost') this.tab.set('Labor / Cost');
  }

  toggleMenu(id: string): void {
    this.menu.set(this.menu() === id ? null : id);
  }

  private log(label: string): void {
    this.history.update((h) => [...h, { label, by: 'Demo Admin', time: dateTimeLabel() }]);
  }

  setStatus(status: WoStatus): void {
    this.menu.set(null);
    if (status === this.wo.status()) return;
    this.wo.status.set(status);
    this.log(`Status changed to ${status}`);
    this.toast.show(`Work order status set to ${status}`);
  }

  // ===== Selection =====
  toggle(set: 'labor' | 'cost', id: string): void {
    const sig = set === 'labor' ? this.laborChecked : this.costChecked;
    const next = new Set(sig());
    if (next.has(id)) next.delete(id); else next.add(id);
    sig.set(next);
  }

  toggleAll(set: 'labor' | 'cost'): void {
    const sig = set === 'labor' ? this.laborChecked : this.costChecked;
    const ids = set === 'labor' ? this.wo.labor().map((l) => l.id) : this.wo.otherCosts().map((c) => c.id);
    sig.set(sig().size === ids.length ? new Set() : new Set(ids));
  }

  // ===== Labor =====
  openLabor(entry?: LaborEntry): void {
    this.menu.set(null);
    this.editingId = entry?.id ?? null;
    this.laborForm = entry ? { name: entry.name, empId: entry.empId, role: entry.role, date: entry.date, start: entry.start, end: entry.end, rate: entry.rate } : { ...EMPTY_LABOR };
    this.submitted = false;
    this.drawer.set('labor');
  }

  /** Picking a known technician fills in the employee id, role and rate */
  pickTechnician(name: string): void {
    const t = this.directory.find((d) => d.name === name);
    this.laborForm.name = name;
    if (t) this.laborForm = { ...this.laborForm, empId: t.empId, role: t.role, rate: t.rate };
  }

  laborErrors(): Record<string, string> {
    const f = this.laborForm;
    const e: Record<string, string> = {};
    if (!f.name.trim()) e['name'] = 'Technician is required';
    if (!f.empId.trim()) e['empId'] = 'Employee ID is required';
    if (!f.role) e['role'] = 'Role is required';
    if (!f.date.trim()) e['date'] = 'Work date is required';
    if (!f.start || !f.end) e['time'] = 'Start and end time are required';
    else if (laborHours({ start: f.start, end: f.end }) <= 0) e['time'] = 'End time must be after start time';
    if (!f.rate || f.rate <= 0) e['rate'] = 'Enter a rate above 0';
    return e;
  }

  get laborPreview(): { hours: number; cost: number } {
    const h = laborHours({ start: this.laborForm.start || '00:00', end: this.laborForm.end || '00:00' });
    return { hours: h, cost: h * (this.laborForm.rate || 0) };
  }

  saveLabor(): void {
    this.submitted = true;
    if (Object.keys(this.laborErrors()).length) return;
    const f = this.laborForm;
    const entry: LaborEntry = { id: this.editingId ?? nextId(this.wo.labor().map((l) => l.id), 'L', 3), name: f.name.trim(), empId: f.empId.trim(), role: f.role, date: f.date.trim(), start: f.start, end: f.end, rate: Number(f.rate) };
    if (this.editingId) {
      this.wo.labor.update((rows) => rows.map((r) => (r.id === entry.id ? entry : r)));
      this.log(`Labor entry updated: ${entry.name}`);
      this.toast.show(`Labor entry for ${entry.name} updated`);
    } else {
      this.wo.labor.update((rows) => [...rows, entry]);
      this.log(`Labor added: ${entry.name} (${num(laborHours(entry), 2)} h)`);
      this.toast.show(`${entry.name} added – ${inr(laborCost(entry), 2)}`);
    }
    this.drawer.set(null);
  }

  deleteLabor(entry: LaborEntry): void {
    this.menu.set(null);
    this.wo.labor.update((rows) => rows.filter((r) => r.id !== entry.id));
    this.log(`Labor entry removed: ${entry.name}`);
    this.toast.show(`Labor entry for ${entry.name} removed`);
  }

  // ===== Other costs =====
  openCost(c?: OtherCost): void {
    this.menu.set(null);
    this.editingId = c?.id ?? null;
    this.costForm = c ? { item: c.item, category: c.category, description: c.description, qty: c.qty, unitCost: c.unitCost } : { ...EMPTY_COST };
    this.submitted = false;
    this.drawer.set('cost');
  }

  costErrors(): Record<string, string> {
    const f = this.costForm;
    const e: Record<string, string> = {};
    if (!f.item.trim()) e['item'] = 'Cost item is required';
    if (!f.category) e['category'] = 'Category is required';
    if (!f.qty || f.qty <= 0) e['qty'] = 'Quantity must be above 0';
    if (f.unitCost === null || f.unitCost < 0) e['unitCost'] = 'Enter a unit cost';
    return e;
  }

  saveCost(): void {
    this.submitted = true;
    if (Object.keys(this.costErrors()).length) return;
    const f = this.costForm;
    const c: OtherCost = { id: this.editingId ?? nextId(this.wo.otherCosts().map((o) => o.id), 'O', 3), item: f.item.trim(), category: f.category, description: f.description.trim(), qty: Number(f.qty), unitCost: Number(f.unitCost) };
    if (this.editingId) {
      this.wo.otherCosts.update((rows) => rows.map((r) => (r.id === c.id ? c : r)));
      this.log(`Other cost updated: ${c.item}`);
      this.toast.show(`${c.item} updated`);
    } else {
      this.wo.otherCosts.update((rows) => [...rows, c]);
      this.log(`Other cost added: ${c.item} (${inr(otherCostTotal(c), 2)})`);
      this.toast.show(`${c.item} added – ${inr(otherCostTotal(c), 2)}`);
    }
    this.drawer.set(null);
  }

  deleteCost(c: OtherCost): void {
    this.menu.set(null);
    this.wo.otherCosts.update((rows) => rows.filter((r) => r.id !== c.id));
    this.log(`Other cost removed: ${c.item}`);
    this.toast.show(`${c.item} removed`);
  }

  /** Cancel resets the open form to its initial values and closes the drawer */
  cancel(): void {
    this.laborForm = { ...EMPTY_LABOR };
    this.costForm = { ...EMPTY_COST };
    this.submitted = false;
    this.drawer.set(null);
  }

  // ===== Summary actions =====
  updateCost(): void {
    this.log(`Actual cost updated to ${inr(this.wo.actualCost(), 2)}`);
    this.toast.show(`Cost updated – actual ${inr(this.wo.actualCost(), 2)} vs. estimate ${inr(this.wo.estimatedCost(), 2)}`);
  }

  saveChanges(): void {
    if (!this.wo.labor().length) {
      this.toast.show('Add at least one labor entry before saving');
      return;
    }
    this.log('Labor and cost changes saved');
    this.toast.show(`Saved: ${this.wo.labor().length} labor entries, ${this.wo.otherCosts().length} other costs`);
  }

  exportCsv(which: 'labor' | 'cost'): void {
    this.menu.set(null);
    if (which === 'labor') {
      downloadCsv('WO-0004-labor', ['Technician', 'Employee ID', 'Role', 'Work Date', 'Start Time', 'End Time', 'Hours', 'Rate (INR/hr)', 'Cost (INR)'],
        this.wo.labor().map((l) => [l.name, l.empId, l.role, l.date, l.start, l.end, num(laborHours(l), 2), num(l.rate, 2), num(laborCost(l), 2)]));
    } else {
      downloadCsv('WO-0004-other-costs', ['Cost Item', 'Category', 'Description', 'Qty', 'Unit Cost (INR)', 'Cost (INR)'],
        this.wo.otherCosts().map((c) => [c.item, c.category, c.description, c.qty, num(c.unitCost, 2), num(otherCostTotal(c), 2)]));
    }
  }

  addAttachments(input: HTMLInputElement): void {
    const files = Array.from(input.files ?? []);
    if (!files.length) return;
    this.attachments.update((a) => [
      ...a,
      ...files.map((f) => ({ name: f.name, type: f.name.split('.').pop()?.toUpperCase() ?? 'File', size: f.size > 1048576 ? `${num(f.size / 1048576, 1)} MB` : `${Math.max(1, Math.round(f.size / 1024))} KB`, by: 'Demo Admin', date: dateLabel() }))
    ]);
    this.log(`${files.length} attachment(s) uploaded`);
    this.toast.show(`${files.length} file(s) attached`);
    input.value = '';
  }

  removeAttachment(name: string): void {
    this.attachments.update((a) => a.filter((x) => x.name !== name));
    this.toast.show(`${name} removed`);
  }

  protected readonly I = {
    ArrowDown, ArrowUp, Boxes, ChartColumn, ChevronDown, Calculator, Check, Cog, Coins, EllipsisVertical, FileText, Layers, Package, Paperclip,
    Plus, Upload, Users, Wrench, X
  };
}
