import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  ChartColumn, Check, CircleCheck, Copy, Download, EllipsisVertical, FileText, History, Image, Info, Layers,
  LucideAngularModule, PenLine, Pencil, Plus, Printer, Share2, ShieldCheck, Trash2, Upload, Users, Wrench, X, Package, Coins, Paperclip
} from 'lucide-angular';
import { DonutChart, MkCrumbs, RA_COLORS, Toast, inr, dateTimeLabel, downloadCsv, initials, num, sumBy } from '../../../kit';
import {
  APPROVER, AuditEntry, CAUSE_CODES, CORRECTIVE_ACTIONS, COST_CENTERS, DocFile, FAILURE_CODES, GL_ACCOUNTS, HistoryEvent, LABOR_ROLES,
  PROJECTS, REVIEW_APPROVALS, REVIEW_AUDIT, REVIEW_CLOSURE, REVIEW_DOCS, REVIEW_HEADER, REVIEW_LABOR, REVIEW_MATERIALS, REVIEW_OTHER_COST,
  REVIEW_SIGNOFFS, REVIEW_STEPS, REVIEW_TOOLS, ReviewClosure, ReviewLabor, ReviewMaterial, ReviewTool, SignOff, TOOL_TYPES, fileSize
} from './closure-approval.data';

type ReviewStatus = 'Completed - Pending Approval' | 'Approved - Closed' | 'Rejected - Reopened';
type TableKind = 'labor' | 'material' | 'tool';

/** Drawer form shared by the three cost tables; only the fields of the open kind are used */
interface LineForm {
  name: string;
  role: string;
  regular: number | null;
  overtime: number | null;
  rate: number | null;
  part: string;
  qty: number | null;
  unitCost: number | null;
  type: string;
  hours: number | null;
}

const EMPTY_LINE: LineForm = { name: '', role: LABOR_ROLES[1], regular: null, overtime: 0, rate: null, part: '', qty: 1, unitCost: null, type: TOOL_TYPES[0], hours: null };

const laborLine = (l: ReviewLabor) => (l.regular + l.overtime) * l.rate;
const materialLine = (m: ReviewMaterial) => m.qty * m.unitCost;
const toolLine = (t: ReviewTool) => t.hours * t.rate;

/** Approval review of WO-0012 (Air Compressor breakdown). All state is local to this view. */
@Component({
  selector: 'mnt-approval-review',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkCrumbs, DonutChart],
  templateUrl: './approval-review.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', './closure-approval.css']
})
export class ApprovalReviewView {
  private readonly toast = inject(Toast);

  readonly h = REVIEW_HEADER;
  readonly crumbs = [{ label: 'Maintenance', link: '/maintenance' }, { label: 'Work Orders', link: '/maintenance/work-order/create-schedule' }, { label: REVIEW_HEADER.no }];
  readonly steps = REVIEW_STEPS;
  readonly roles = LABOR_ROLES;
  readonly toolTypes = TOOL_TYPES;
  readonly costCenters = COST_CENTERS;
  readonly glAccounts = GL_ACCOUNTS;
  readonly projects = PROJECTS;
  readonly failureCodes = FAILURE_CODES;
  readonly causeCodes = CAUSE_CODES;
  readonly correctiveActions = CORRECTIVE_ACTIONS;

  readonly status = signal<ReviewStatus>('Completed - Pending Approval');
  readonly leftTab = signal<'cost' | 'summary'>('cost');
  readonly rightTab = signal<'closure' | 'history' | 'audit'>('closure');
  readonly menuOpen = signal(false);

  readonly labor = signal<ReviewLabor[]>([...REVIEW_LABOR]);
  readonly materials = signal<ReviewMaterial[]>([...REVIEW_MATERIALS]);
  readonly tools = signal<ReviewTool[]>([...REVIEW_TOOLS]);
  readonly otherCost = signal(REVIEW_OTHER_COST);
  /** Ticked rows per table (ids) */
  readonly checked = signal<Record<TableKind, string[]>>({ labor: [], material: [], tool: [] });

  readonly laborTotal = computed(() => sumBy(this.labor(), laborLine));
  readonly materialTotal = computed(() => sumBy(this.materials(), materialLine));
  readonly toolTotal = computed(() => sumBy(this.tools(), toolLine));
  readonly total = computed(() => this.laborTotal() + this.materialTotal() + this.toolTotal() + this.otherCost());
  readonly costSlices = computed(() => [
    { name: 'Labor', value: this.laborTotal(), color: RA_COLORS.purple },
    { name: 'Materials', value: this.materialTotal(), color: RA_COLORS.blue },
    { name: 'Tools & Equipment', value: this.toolTotal(), color: RA_COLORS.green },
    { name: 'Other', value: this.otherCost(), color: RA_COLORS.orange }
  ]);

  /** Progress: steps before Labor / Cost are done while pending; all done once approved */
  readonly stepStates = computed(() => {
    const s = this.status();
    const current = s === 'Approved - Closed' ? REVIEW_STEPS.length : s === 'Rejected - Reopened' ? 2 : 3;
    return REVIEW_STEPS.map((label, i) => ({ label, no: i + 1, state: i < current ? 'done' : i === current ? 'current' : 'todo' }));
  });

  allocation = { costCenter: COST_CENTERS[0], glAccount: GL_ACCOUNTS[0], project: '', chargeToAsset: false };
  closure: ReviewClosure = { ...REVIEW_CLOSURE };
  submitted = false;
  readonly docs = signal<DocFile[]>([...REVIEW_DOCS]);
  readonly signoffs = signal<SignOff[]>(REVIEW_SIGNOFFS.map((s) => ({ ...s })));
  readonly approvals = signal<HistoryEvent[]>([...REVIEW_APPROVALS]);
  readonly audit = signal<AuditEntry[]>([...REVIEW_AUDIT]);

  // Add / edit drawer
  readonly drawer = signal<{ kind: TableKind; id: string | null } | null>(null);
  line: LineForm = { ...EMPTY_LINE };
  lineSubmitted = false;

  protected readonly inr = inr;
  protected readonly num = num;
  protected readonly initials = initials;
  protected readonly fileSize = fileSize;
  protected readonly laborLine = laborLine;
  protected readonly materialLine = materialLine;
  protected readonly toolLine = toolLine;
  protected readonly icons = {
    Wrench, Printer, Share2, Copy, EllipsisVertical, Check, CircleCheck, Users, Plus, Upload, Pencil, Trash2, Package, ChartColumn, Coins,
    Layers, Info, FileText, History, Paperclip, Download, PenLine, ShieldCheck, X, Image
  };

  get locked(): boolean {
    return this.status() === 'Approved - Closed';
  }

  statusTone(): string {
    return { 'Completed - Pending Approval': 'green', 'Approved - Closed': 'blue', 'Rejected - Reopened': 'red' }[this.status()];
  }

  // ----- Header actions -----

  print(): void {
    window.print();
  }

  share(): void {
    navigator.clipboard?.writeText(`${location.origin}${location.pathname}#${this.h.no}`).catch(() => undefined);
    this.toast.show('Link to the work order copied.');
  }

  duplicate(): void {
    this.menuOpen.set(false);
    this.log('Duplicated', `New draft created from ${this.h.no}`);
    this.toast.show(`Draft copy of ${this.h.no} created.`);
  }

  exportCosts(): void {
    this.menuOpen.set(false);
    downloadCsv(`${this.h.no}-costs`, ['Category', 'Item', 'Detail', 'Quantity / Hours', 'Rate (INR)', 'Cost (INR)'], [
      ...this.labor().map((l) => ['Labor', l.name, l.role, l.regular + l.overtime, l.rate, laborLine(l)]),
      ...this.materials().map((m) => ['Material', m.name, m.part, m.qty, m.unitCost, materialLine(m)]),
      ...this.tools().map((t) => ['Tool / Equipment', t.name, t.type, t.hours, t.rate, toolLine(t)]),
      ['Other', 'Other Cost', '', '', '', this.otherCost()],
      ['Total', '', '', '', '', this.total()]
    ]);
  }

  // ----- Row selection -----

  isChecked(kind: TableKind, id: string): boolean {
    return this.checked()[kind].includes(id);
  }

  toggleRow(kind: TableKind, id: string): void {
    this.checked.update((c) => ({ ...c, [kind]: c[kind].includes(id) ? c[kind].filter((x) => x !== id) : [...c[kind], id] }));
  }

  allChecked(kind: TableKind): boolean {
    const ids = this.ids(kind);
    return ids.length > 0 && ids.every((id) => this.isChecked(kind, id));
  }

  toggleAll(kind: TableKind): void {
    const all = this.allChecked(kind);
    this.checked.update((c) => ({ ...c, [kind]: all ? [] : this.ids(kind) }));
  }

  deleteChecked(kind: TableKind): void {
    const ids = this.checked()[kind];
    ids.forEach((id) => this.remove(kind, id, false));
    this.checked.update((c) => ({ ...c, [kind]: [] }));
    this.toast.show(`${ids.length} line${ids.length === 1 ? '' : 's'} deleted.`);
  }

  private ids(kind: TableKind): string[] {
    const rows: { id: string }[] = kind === 'labor' ? this.labor() : kind === 'material' ? this.materials() : this.tools();
    return rows.map((r) => r.id);
  }

  // ----- Add / edit / delete lines -----

  openLine(kind: TableKind, id: string | null = null): void {
    this.line = { ...EMPTY_LINE };
    if (kind === 'labor' && id) {
      const l = this.labor().find((x) => x.id === id)!;
      this.line = { ...this.line, name: l.name, role: l.role, regular: l.regular, overtime: l.overtime, rate: l.rate };
    } else if (kind === 'material' && id) {
      const m = this.materials().find((x) => x.id === id)!;
      this.line = { ...this.line, name: m.name, part: m.part, qty: m.qty, unitCost: m.unitCost };
    } else if (kind === 'tool' && id) {
      const t = this.tools().find((x) => x.id === id)!;
      this.line = { ...this.line, name: t.name, type: t.type, hours: t.hours, rate: t.rate };
    }
    this.lineSubmitted = false;
    this.drawer.set({ kind, id });
  }

  /** Required numbers must be filled in and not negative */
  private bad(v: number | null): boolean {
    return v === null || v === undefined || !Number.isFinite(Number(v)) || Number(v) < 0;
  }

  lineErrors(): Record<string, boolean> {
    const d = this.drawer();
    const l = this.line;
    if (!d) return {};
    const name = !l.name.trim();
    if (d.kind === 'labor') return { name, regular: this.bad(l.regular), overtime: this.bad(l.overtime), rate: this.bad(l.rate) };
    if (d.kind === 'material') return { name, part: !l.part.trim(), qty: this.bad(l.qty) || Number(l.qty) === 0, unitCost: this.bad(l.unitCost) };
    return { name, hours: this.bad(l.hours), rate: this.bad(l.rate) };
  }

  saveLine(): void {
    this.lineSubmitted = true;
    const d = this.drawer();
    if (!d || Object.values(this.lineErrors()).some(Boolean)) return;
    const l = this.line;
    const id = d.id ?? `${d.kind[0].toUpperCase()}-${Date.now()}`;
    if (d.kind === 'labor') {
      const row: ReviewLabor = { id, name: l.name.trim(), role: l.role, regular: Number(l.regular), overtime: Number(l.overtime), rate: Number(l.rate) };
      this.labor.update((list) => (d.id ? list.map((x) => (x.id === id ? row : x)) : [...list, row]));
    } else if (d.kind === 'material') {
      const row: ReviewMaterial = { id, name: l.name.trim(), part: l.part.trim().toUpperCase(), qty: Number(l.qty), unitCost: Number(l.unitCost) };
      this.materials.update((list) => (d.id ? list.map((x) => (x.id === id ? row : x)) : [...list, row]));
    } else {
      const row: ReviewTool = { id, name: l.name.trim(), type: l.type, hours: Number(l.hours), rate: Number(l.rate) };
      this.tools.update((list) => (d.id ? list.map((x) => (x.id === id ? row : x)) : [...list, row]));
    }
    const what = { labor: 'Labor entry', material: 'Material', tool: 'Tool' }[d.kind];
    this.log(d.id ? `${what} updated` : `${what} added`, l.name.trim());
    this.drawer.set(null);
    this.toast.show(`${what} ${d.id ? 'updated' : 'added'}.`);
  }

  remove(kind: TableKind, id: string, notify = true): void {
    let name = '';
    if (kind === 'labor') {
      name = this.labor().find((x) => x.id === id)?.name ?? '';
      this.labor.update((list) => list.filter((x) => x.id !== id));
    } else if (kind === 'material') {
      name = this.materials().find((x) => x.id === id)?.name ?? '';
      this.materials.update((list) => list.filter((x) => x.id !== id));
    } else {
      name = this.tools().find((x) => x.id === id)?.name ?? '';
      this.tools.update((list) => list.filter((x) => x.id !== id));
    }
    this.checked.update((c) => ({ ...c, [kind]: c[kind].filter((x) => x !== id) }));
    this.log('Cost line deleted', name);
    if (notify) this.toast.show(`${name} removed.`);
  }

  /** CSV columns: technician, role, regular hours, overtime hours, hourly rate */
  importLabor(event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    if (!file) return;
    file.text().then((text) => {
      const rows: ReviewLabor[] = [];
      text.split(/\r?\n/).forEach((line, i) => {
        const [name, role, regular, overtime, rate] = line.split(',').map((c) => c.trim().replace(/^"|"$/g, ''));
        const nums = [regular, overtime, rate].map(Number);
        if (!name || nums.some((n) => !Number.isFinite(n) || n < 0) || regular === undefined || rate === undefined) return; // header / bad line
        rows.push({ id: `L-${Date.now()}-${i}`, name, role: role || 'Technician', regular: nums[0], overtime: nums[1] || 0, rate: nums[2] });
      });
      this.labor.update((list) => [...list, ...rows]);
      if (rows.length) this.log('Labor imported', `${rows.length} entries from ${file.name}`);
      this.toast.show(rows.length ? `Imported ${rows.length} labor entr${rows.length === 1 ? 'y' : 'ies'}.` : 'No valid rows found (technician, role, regular, overtime, rate).');
      input.value = '';
    });
  }

  // ----- Attachments / sign-off -----

  isMedia(name: string): boolean {
    return /\.(jpe?g|png|gif|webp|zip)$/i.test(name);
  }

  addDocs(event: Event): void {
    const input = event.target as HTMLInputElement;
    const files = Array.from(input.files ?? []);
    if (!files.length) return;
    this.docs.update((list) => [...list, ...files.map((f, i) => ({ id: `RD-${Date.now()}-${i}`, name: f.name, size: f.size }))]);
    files.forEach((f) => this.log('Attachment added', f.name));
    this.toast.show(files.length === 1 ? `${files[0].name} attached.` : `${files.length} files attached.`);
    input.value = '';
  }

  downloadDoc(doc: DocFile): void {
    this.toast.show(`Downloading ${doc.name}…`);
  }

  removeDoc(doc: DocFile): void {
    this.docs.update((list) => list.filter((d) => d.id !== doc.id));
    this.log('Attachment removed', doc.name);
    this.toast.show(`${doc.name} removed.`);
  }

  /** Clicking an unsigned box signs it now; a signed one is withdrawn */
  toggleSign(index: number): void {
    if (this.locked) return;
    const s = this.signoffs()[index];
    const at = s.at ? '' : dateTimeLabel();
    this.signoffs.update((list) => list.map((x, i) => (i === index ? { ...x, at } : x)));
    this.log(at ? 'Signed' : 'Sign-off withdrawn', `${s.label} – ${s.name}`);
  }

  // ----- Approval actions -----

  closureErrors(): Record<keyof ReviewClosure, boolean> {
    const c = this.closure;
    return { completedAt: !c.completedAt, failureCode: !c.failureCode, causeCode: !c.causeCode, correctiveAction: !c.correctiveAction, notes: !c.notes.trim() };
  }

  approve(): void {
    this.submitted = true;
    if (Object.values(this.closureErrors()).some(Boolean)) {
      this.rightTab.set('closure');
      this.toast.show('Complete the required closure details first.');
      return;
    }
    if (!this.allocation.costCenter || !this.allocation.glAccount) {
      this.toast.show('Select the cost center and GL account under Cost Allocation.');
      return;
    }
    if (this.signoffs().some((s) => !s.at)) {
      this.toast.show('Technician and supervisor sign-off are both required.');
      return;
    }
    this.changeStatus('Approved - Closed', 'Approved & closed', `Total cost ${inr(this.total(), 2)} charged to ${this.allocation.costCenter}`);
    this.toast.show(`${this.h.no} approved and closed.`);
  }

  reject(): void {
    this.submitted = true;
    if (!this.closure.notes.trim()) {
      this.rightTab.set('closure');
      this.toast.show('Add closure notes explaining why the work order is rejected.');
      return;
    }
    // The technician has to redo and sign again; the supervisor re-verifies after
    this.signoffs.update((list) => list.map((s) => ({ ...s, at: '' })));
    this.changeStatus('Rejected - Reopened', 'Rejected & reopened', this.closure.notes.trim());
    this.toast.show(`${this.h.no} rejected and reopened.`);
  }

  saveDraft(): void {
    this.log('Draft saved', 'Closure details and cost allocation saved');
    this.toast.show('Draft saved.');
  }

  /** Re-submits a rejected work order for approval */
  resubmit(): void {
    this.signoffs.update((list) => list.map((s, i) => (i === 0 ? { ...s, at: dateTimeLabel() } : s)));
    this.changeStatus('Completed - Pending Approval', 'Resubmitted for approval', 'Technician sign-off renewed');
    this.submitted = false;
    this.toast.show('Work order resubmitted for approval.');
  }

  private changeStatus(next: ReviewStatus, title: string, note: string): void {
    const prev = this.status();
    this.status.set(next);
    this.approvals.update((list) => [{ at: dateTimeLabel(), title, by: `${APPROVER.name} (${APPROVER.role})`, note }, ...list]);
    this.log('Status changed', `${prev} → ${next}`);
  }

  private log(action: string, details: string): void {
    this.audit.update((list) => [{ at: dateTimeLabel(), user: APPROVER.name, action, details }, ...list]);
  }
}
