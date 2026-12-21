import { Component, HostListener, OnDestroy, effect, inject, untracked } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router, RouterModule } from '@angular/router';
import {
  LucideAngularModule,
  ArrowUp,
  BellRing,
  Building2,
  CalendarPlus,
  Cctv,
  ChevronDown,
  ChevronLeft,
  ChevronRight,
  Check,
  CircleStop,
  Cog,
  Columns3,
  CreditCard,
  Download,
  EllipsisVertical,
  Forklift,
  Info,
  Laptop,
  Layers,
  MapPin,
  Monitor,
  Plus,
  Projector,
  Repeat,
  RotateCcw,
  ScanBarcode,
  Search,
  ShieldCheck,
  Signature,
  SlidersHorizontal,
  Smartphone,
  Tablet,
  TriangleAlert,
  UserMinus,
  UserRound,
  Wrench,
  X,
  Zap,
} from 'lucide-angular';
import {
  ASSIGNMENTS, ASSIGNMENT_ROLES, AcceptanceStatus, Assignment, AssignmentRole, AssignmentStatus, AssignmentType, AssetKind, CURRENT_ROLE, CURRENT_USER, DEPARTMENTS, HRMS_EXITS, HrmsExit,
  LOCATIONS, TARGET_LABELS, assigneeChoices, assigneeDetails, isoDate, roleOf, stamp,
} from './asset-assignment-data';
import { ASSET_RECORDS, DateScopeService, SiteScopeService, siteIdOf, SAMPLE_ASSETS } from 'shared-ui';

type ColumnKey = 'tag' | 'role' | 'type' | 'assignee' | 'from' | 'to' | 'status' | 'acceptance';
type DetailTab = 'assignment' | 'history' | 'related';

interface AssignForm {
  mode: 'reassign' | 'bulk';
  /** Assignments being reassigned (reassign / bulk). */
  ids: number[];
  assetName: string;
  assetType: string;
  tag: string;
  serial: string;
  type: AssignmentType;
  /** New Assignment Type (role); '' keeps each record's own. */
  role: AssignmentRole | '';
  assignee: string;
  from: string;
  to: string;
  remarks: string;
  /** Reassignment triggered by an HRMS employee exit. */
  exitOf: string;
}

@Component({
  selector: 'app-asset-assignment',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterModule, LucideAngularModule, ExportMenu],
  templateUrl: './asset-assignment.html',
  styleUrls: ['./asset-assignment.css', './asset-assignment-table.css', './asset-assignment-ext.css'],
})
export class AssetAssignment implements OnDestroy {
  readonly icons = {
    ArrowUp, BellRing, Building2, CalendarPlus, Check, ChevronDown, ChevronLeft, ChevronRight, CircleStop, Columns3, Download, EllipsisVertical, Info, Layers, MapPin, Plus,
    Repeat, RotateCcw, Search, ShieldCheck, Signature, SlidersHorizontal, TriangleAlert, UserMinus, UserRound, X,
  };
  readonly kindIcons: Record<AssetKind, typeof Laptop> = {
    laptop: Laptop, phone: Smartphone, scanner: ScanBarcode, projector: Projector, forklift: Forklift, tool: Wrench, card: CreditCard, monitor: Monitor, tablet: Tablet, camera: Cctv, generator: Zap, equipment: Cog,
  };
  readonly roles = ASSIGNMENT_ROLES;
  readonly roleNames: AssignmentRole[] = ASSIGNMENT_ROLES.map((r) => r.role);
  readonly roleOf = roleOf;
  /** Data-source codes shown as small tags on fields (review: common rules). */
  readonly dataSources = [
    { code: 'FE', label: 'Frontend Input' },
    { code: 'LM', label: 'Linked Master' },
    { code: 'BE', label: 'Backend Processing' },
    { code: 'FD', label: 'Field Device' },
    { code: 'EXT', label: 'External Integration (HRMS / ERP)' },
  ];
  readonly assignmentTypes: AssignmentType[] = ['Employee', 'Department', 'Location', 'Other'];
  readonly targetLabels = TARGET_LABELS;
  readonly assigneeChoices = assigneeChoices;
  readonly statuses: AssignmentStatus[] = ['Assigned', 'Overdue', 'Returned'];
  readonly departments = DEPARTMENTS;
  readonly locations = LOCATIONS;
  readonly pageSizes = [10, 25, 50];
  readonly columns: { key: ColumnKey; label: string }[] = [
    { key: 'tag', label: 'Asset Tag / Serial' },
    { key: 'role', label: 'Assignment Type' },
    { key: 'type', label: 'Assignee Type' },
    { key: 'assignee', label: 'Assigned To' },
    { key: 'from', label: 'From Date' },
    { key: 'to', label: 'To Date' },
    { key: 'status', label: 'Status' },
    { key: 'acceptance', label: 'Acceptance' },
  ];
  /** DEMO MODE: month-on-month change shown on the summary cards until the API returns it. */
  readonly trends = { total: 6, Employee: 4, Department: 8, Location: 12 };

  /** DEMO MODE: shared in-memory store, so assignments made on the Assign Asset page show in the list. */
  readonly assignments: Assignment[] = ASSIGNMENTS;

  /** Site chosen in the header */
  private readonly siteScope = inject(SiteScopeService);

  /** Assignments at the header site; a location the site list doesn't know falls back to its site ("Riverside Plant - Zone A" -> Riverside Plant). */
  private get siteAssignments(): Assignment[] {
    return this.siteScope.filter(this.assignments, (a) => (siteIdOf(a.location) ? a.location : a.assigneeSub)).filter((a) => this.dateScope.matches(a.from));
  }

  /** Date range chosen in the header: assignments made (from date) in it. */
  private readonly dateScope = inject(DateScopeService);

  // Filters
  search = '';
  typeFilter: AssignmentType | '' = '';
  roleFilter: AssignmentRole | '' = '';
  /** Attention panel tab. */
  alertTab: 'overdue' | 'hrms' | 'pending' = 'overdue';
  assigneeFilter = '';
  departmentFilter = '';
  locationFilter = '';
  statusFilter: AssignmentStatus | '' = '';
  moreFilters = false;
  fromDate = '';
  toDate = '';
  pageSize = 10;
  page = 0;

  hidden = new Set<ColumnKey>();
  checked = new Set<number>();
  /** Opens on the first sample generator's custodianship, the sample asset that holds several roles at once. */
  selectedId: number | null = (ASSIGNMENTS.find((a) => a.tag === SAMPLE_ASSETS.find((x) => x.typeKey === 'gen')?.tag && a.role === 'Custodianship') ?? ASSIGNMENTS[0])?.id ?? null;
  tab: DetailTab = 'assignment';
  menuOpen = '';
  /** Row actions menu, fixed to the viewport so the scrolling table doesn't clip it. */
  rowMenu: { row: Assignment; top: number; right: number } | null = null;

  assignForm: AssignForm | null = null;
  formError = '';
  extendTarget: { id: number; to: string } | null = null;
  endTarget: Assignment | null = null;

  toast = '';
  private toastTimer?: ReturnType<typeof setTimeout>;
  private readonly router = inject(Router);

  constructor() {
    // Message handed over by the Assign Asset page after saving
    const message = this.router.getCurrentNavigation()?.extras.state?.['toast'];
    if (typeof message === 'string') this.showToast(message);
    // New header site or date range: back to the first page
    effect(() => {
      this.siteScope.selected();
      this.dateScope.value();
      untracked(() => (this.page = 0));
    });
  }

  ngOnDestroy(): void {
    clearTimeout(this.toastTimer);
  }

  // ===== Summary =====

  get active(): Assignment[] {
    return this.siteAssignments.filter((a) => a.status !== 'Returned');
  }

  countOf(type: AssignmentType): number {
    return this.active.filter((a) => a.type === type).length;
  }

  // ===== KPI counting rules (review §11: records vs assets) =====

  /** Distinct assets with at least one active (not returned) assignment record. */
  get activeAssets(): number {
    return new Set(this.active.map((a) => a.tag)).size;
  }

  /** Assets holding more than one active role (e.g. owner + custodian + location). */
  get multiRoleAssets(): number {
    const per = new Map<string, number>();
    for (const a of this.active) per.set(a.tag, (per.get(a.tag) ?? 0) + 1);
    return [...per.values()].filter((n) => n > 1).length;
  }

  /** Asset List (register) assets with an active assignment, and assigned items that are not in the register. */
  get registerSplit(): { total: number; assigned: number; other: number } {
    const register = new Set(ASSET_RECORDS.map((a) => a.tag));
    const tags = new Set(this.active.map((a) => a.tag));
    const assigned = [...tags].filter((t) => register.has(t)).length;
    return { total: register.size, assigned, other: tags.size - assigned };
  }

  roleCount(role: AssignmentRole): number {
    return this.active.filter((a) => roleOf(a) === role).length;
  }

  /** Active roles of one asset, for the "roles per asset" chips. */
  rolesOfTag(tag: string): AssignmentRole[] {
    return [...new Set(this.active.filter((a) => a.tag === tag).map((a) => roleOf(a)))];
  }

  /** Active records of the selected asset (all its simultaneous roles). */
  get assetRoles(): Assignment[] {
    const s = this.selected;
    return s ? this.assignments.filter((a) => a.tag === s.tag && a.status !== 'Returned') : [];
  }

  roleDesc(role: AssignmentRole): string {
    return ASSIGNMENT_ROLES.find((r) => r.role === role)?.desc ?? '';
  }

  // ===== Attention: overdue, HRMS exits, pending acceptance / approval =====

  get overdue(): Assignment[] {
    return this.active.filter((a) => a.status === 'Overdue').sort((a, b) => a.to.localeCompare(b.to));
  }

  daysOverdue(a: Assignment): number {
    return a.to ? Math.max(0, Math.round((new Date(isoDate(new Date())).getTime() - new Date(a.to).getTime()) / 86_400_000)) : 0;
  }

  get exits(): { exit: HrmsExit; rows: Assignment[] }[] {
    return HRMS_EXITS.map((exit) => ({ exit, rows: this.active.filter((a) => a.type === 'Employee' && a.assignee === exit.name) }));
  }

  readonly tagOf = (a: Assignment): string => a.tag;

  get exitAssets(): number {
    return this.exits.reduce((n, e) => n + e.rows.length, 0);
  }

  get pending(): Assignment[] {
    return this.active.filter((a) => a.acceptance === 'Pending' || a.acceptance === 'Declined' || a.approval === 'Pending');
  }

  acceptanceOf(a: Assignment): AcceptanceStatus {
    return a.acceptance ?? (a.type === 'Employee' || a.type === 'Other' ? 'Pending' : 'Not Required');
  }

  remind(a: Assignment): void {
    this.closeMenus();
    a.history.push({ at: stamp(new Date()), action: 'Reminder sent', by: CURRENT_USER, note: a.status === 'Overdue' ? `Return overdue since ${a.to}` : 'Please accept the assignment' });
    this.showToast(`Reminder sent to ${a.assignee} for ${a.tag}.`);
  }

  /** Records the assignee's digital signature (DEMO MODE: in production the assignee signs in the mobile app or e-mail link). */
  recordAcceptance(a: Assignment): void {
    const now = stamp(new Date());
    a.acceptance = 'Accepted';
    a.signedBy = a.assignee;
    a.signedOn = now;
    a.history.push({ at: now, action: 'Accepted & signed', by: a.assignee, note: 'Digital signature captured' });
    this.showToast(`${a.assignee} accepted ${a.tag} (signature captured).`);
  }

  approve(a: Assignment, ok: boolean): void {
    a.approval = ok ? 'Approved' : 'Rejected';
    a.approvedBy = CURRENT_USER;
    a.history.push({ at: stamp(new Date()), action: ok ? 'Approved' : 'Rejected', by: CURRENT_USER, note: ok ? 'Assignment approved' : 'Assignment rejected' });
    this.showToast(`Assignment of ${a.tag} ${ok ? 'approved' : 'rejected'}.`);
  }

  /** HRMS exit: reassign everything the leaver holds in one go. */
  reassignExit(e: { exit: HrmsExit; rows: Assignment[] }): void {
    if (!e.rows.length) return;
    this.formError = '';
    this.assignForm = {
      mode: 'bulk', ids: e.rows.map((a) => a.id), assetName: '', assetType: '', tag: '', serial: '', type: 'Employee', role: '', assignee: '', from: isoDate(new Date()), to: '',
      remarks: `HRMS exit: ${e.exit.name} (${e.exit.id}) leaves on ${e.exit.lastDay}`, exitOf: e.exit.name,
    };
  }

  // ===== Filters & paging =====

  /** "Assignee Type" narrows by the kind of assignee: employees by job title, others by department / site. */
  get assigneeOptions(): string[] {
    return [...new Set(this.assignments.filter((a) => !this.typeFilter || a.type === this.typeFilter).map((a) => a.assigneeSub))].sort();
  }

  get filtered(): Assignment[] {
    const q = this.search.trim().toLowerCase();
    return this.siteAssignments.filter(
      (a) =>
        (!this.typeFilter || a.type === this.typeFilter) &&
        (!this.roleFilter || roleOf(a) === this.roleFilter) &&
        (!this.assigneeFilter || a.assigneeSub === this.assigneeFilter) &&
        (!this.departmentFilter || a.department === this.departmentFilter) &&
        (!this.locationFilter || a.location === this.locationFilter) &&
        (!this.statusFilter || a.status === this.statusFilter) &&
        (!this.fromDate || a.from >= this.fromDate) &&
        (!this.toDate || a.from <= this.toDate) &&
        (!q || `${a.assetName} ${a.assetType} ${a.tag} ${a.serial} ${a.assignee}`.toLowerCase().includes(q)),
    );
  }

  get pageRows(): Assignment[] {
    return this.filtered.slice(this.page * this.pageSize, (this.page + 1) * this.pageSize);
  }

  get pageCount(): number {
    return Math.max(1, Math.ceil(this.filtered.length / this.pageSize));
  }

  get pages(): number[] {
    return Array.from({ length: this.pageCount }, (_, i) => i);
  }

  get showingLabel(): string {
    const n = this.filtered.length;
    if (!n) return 'No records';
    return `Showing ${this.page * this.pageSize + 1} - ${Math.min(n, (this.page + 1) * this.pageSize)} of ${n.toLocaleString()} records`;
  }

  rowNo(i: number): number {
    return this.page * this.pageSize + i + 1;
  }

  onFilter(): void {
    this.page = 0;
  }

  onTypeFilter(): void {
    if (this.assigneeFilter && !this.assigneeOptions.includes(this.assigneeFilter)) this.assigneeFilter = '';
    this.onFilter();
  }

  resetFilters(): void {
    this.search = this.typeFilter = this.roleFilter = this.assigneeFilter = this.departmentFilter = this.locationFilter = this.statusFilter = this.fromDate = this.toDate = '';
    this.moreFilters = false;
    this.onFilter();
  }

  get visibleColumnCount(): number {
    return 4 + this.columns.length - this.hidden.size;
  }

  show(key: ColumnKey): boolean {
    return !this.hidden.has(key);
  }

  toggleColumn(key: ColumnKey): void {
    if (this.hidden.has(key)) this.hidden.delete(key);
    else this.hidden.add(key);
  }

  // ===== Selection =====

  get allPageChecked(): boolean {
    return this.pageRows.length > 0 && this.pageRows.every((a) => this.checked.has(a.id));
  }

  togglePage(on: boolean): void {
    for (const a of this.pageRows) {
      if (on) this.checked.add(a.id);
      else this.checked.delete(a.id);
    }
  }

  toggleCheck(id: number): void {
    if (this.checked.has(id)) this.checked.delete(id);
    else this.checked.add(id);
  }

  get selected(): Assignment | undefined {
    return this.siteAssignments.find((a) => a.id === this.selectedId);
  }

  select(a: Assignment): void {
    this.selectedId = a.id;
    this.tab = 'assignment';
  }

  /** Other assignments of the same asset or to the same assignee. */
  get related(): Assignment[] {
    const s = this.selected;
    if (!s) return [];
    return this.assignments.filter((a) => a.id !== s.id && (a.tag === s.tag || a.assignee === s.assignee)).slice(0, 8);
  }

  // ===== Display helpers =====

  initials(name: string): string {
    return name.split(/\s+/).filter(Boolean).slice(0, 2).map((w) => w[0].toUpperCase()).join('');
  }

  /** Stable avatar colour per name. */
  avatarHue(name: string): number {
    let h = 0;
    for (const ch of name) h = (h * 31 + ch.charCodeAt(0)) % 360;
    return h;
  }

  // ===== Assign / reassign / bulk =====

  /** Opens the Assign Asset page, optionally for one kind of assignee. */
  goAssign(type?: AssignmentType): void {
    this.closeMenus();
    this.router.navigate(['/movement-custody/assignment-ownership/assign-asset'], { queryParams: { type: type ?? null } });
  }

  openReassign(a: Assignment): void {
    this.closeMenus();
    this.formError = '';
    this.assignForm = {
      mode: 'reassign', ids: [a.id], assetName: a.assetName, assetType: a.assetType, tag: a.tag, serial: a.serial, type: a.type, role: roleOf(a), assignee: '', from: isoDate(new Date()), to: '', remarks: '', exitOf: '',
    };
  }

  openBulk(): void {
    this.menuOpen = '';
    this.formError = '';
    const ids = [...this.checked].filter((id) => this.assignments.some((a) => a.id === id && a.status !== 'Returned'));
    if (!ids.length) return this.showToast('Tick the assignments to move in the table first.');
    this.assignForm = { mode: 'bulk', ids, assetName: '', assetType: '', tag: '', serial: '', type: 'Employee', role: '', assignee: '', from: isoDate(new Date()), to: '', remarks: '', exitOf: '' };
  }

  onFormType(): void {
    if (this.assignForm) this.assignForm.assignee = '';
  }

  saveAssign(): void {
    const f = this.assignForm;
    if (!f) return;
    if (!f.assignee) return void (this.formError = `Choose the ${f.type.toLowerCase()} to assign to.`);
    if (f.exitOf && f.type === 'Employee' && f.assignee === f.exitOf) return void (this.formError = `${f.exitOf} is leaving: choose another employee.`);
    if (!f.from) return void (this.formError = 'Choose the from date.');
    if (f.to && f.to < f.from) return void (this.formError = 'The to date must be on or after the from date.');

    const target = assigneeDetails(f.type, f.assignee);
    const now = stamp(new Date());
    for (const a of this.assignments.filter((x) => f.ids.includes(x.id))) {
      a.history.push({ at: now, action: 'Reassigned', by: CURRENT_USER, note: `From ${a.assignee} to ${target.assignee}` });
      Object.assign(a, { type: f.type, ...target, from: f.from, to: f.to, status: 'Assigned', assignedBy: CURRENT_USER, assignedByRole: CURRENT_ROLE, assignedOn: now });
      // New assignee has to accept again; the role is kept unless one was chosen
      a.role = f.role || roleOf(a);
      a.acceptance = f.type === 'Employee' || f.type === 'Other' ? 'Pending' : 'Not Required';
      a.signedBy = a.signedOn = undefined;
      if (f.remarks.trim()) a.remarks = f.remarks.trim();
    }
    this.checked.clear();
    this.showToast(f.ids.length === 1 ? `Reassigned to ${target.assignee}.` : `${f.ids.length} assets reassigned to ${target.assignee}.`);
    this.assignForm = null;
    this.page = 0;
  }

  // ===== Extend / end =====

  openExtend(a: Assignment): void {
    this.closeMenus();
    this.formError = '';
    this.extendTarget = { id: a.id, to: a.to };
  }

  saveExtend(): void {
    const t = this.extendTarget;
    const a = this.assignments.find((x) => x.id === t?.id);
    if (!t || !a) return;
    if (!t.to) return void (this.formError = 'Choose the new to date.');
    if (t.to < a.from) return void (this.formError = 'The to date must be on or after the from date.');
    a.history.push({ at: stamp(new Date()), action: 'Extended', by: CURRENT_USER, note: `To date ${a.to || 'open'} → ${t.to}` });
    a.to = t.to;
    if (a.status === 'Overdue' && t.to >= isoDate(new Date())) a.status = 'Assigned';
    this.extendTarget = null;
    this.showToast(`${a.tag} extended to ${t.to}.`);
  }

  openEnd(a: Assignment): void {
    this.closeMenus();
    this.endTarget = a;
  }

  confirmEnd(): void {
    const a = this.endTarget;
    if (!a) return;
    const today = isoDate(new Date());
    a.history.push({ at: stamp(new Date()), action: 'Assignment ended', by: CURRENT_USER, note: `Returned by ${a.assignee}` });
    a.status = 'Returned';
    a.to = today;
    this.endTarget = null;
    this.showToast(`Assignment of ${a.tag} ended.`);
  }

  /** Dates edited in the details panel. */
  onDatesChange(a: Assignment): void {
    if (a.to && a.to < a.from) {
      a.to = '';
      return this.showToast('The to date must be on or after the from date.');
    }
    a.history.push({ at: stamp(new Date()), action: 'Dates updated', by: CURRENT_USER, note: `${a.from} → ${a.to || 'open'}` });
  }

  // ===== Export =====

  export(): void {
    const source = this.checked.size ? this.filtered.filter((a) => this.checked.has(a.id)) : this.filtered;
    const rows = source.map((a, i) => ({
      '#': i + 1, Asset: a.assetName, 'Asset Type': a.assetType, 'Asset Tag': a.tag, 'Serial Number': a.serial, 'Assignment Type': roleOf(a), 'Assignee Type': a.type, 'Assigned To': a.assignee,
      Department: a.department, Location: a.location, 'From Date': a.from, 'To Date': a.to, Status: a.status, Acceptance: this.acceptanceOf(a), 'Signed On': a.signedOn ?? '',
      Approval: a.approval ?? '', 'Assigned By': a.assignedBy, Remarks: a.remarks,
    }));
    const book = XLSX.utils.book_new();
    XLSX.utils.book_append_sheet(book, XLSX.utils.json_to_sheet(rows), 'Asset Assignments');
    XLSX.writeFile(book, 'Asset_Assignments.xlsx');
    this.menuOpen = '';
  }

  toggleMenu(name: string, event: Event): void {
    event.stopPropagation();
    this.rowMenu = null;
    this.menuOpen = this.menuOpen === name ? '' : name;
  }

  openRowMenu(row: Assignment, event: MouseEvent): void {
    event.stopPropagation();
    this.menuOpen = '';
    if (this.rowMenu?.row === row) return void (this.rowMenu = null);
    const r = (event.currentTarget as HTMLElement).getBoundingClientRect();
    // Opens below the button, or above it near the bottom of the window
    const top = r.bottom + 190 > window.innerHeight ? r.top - 186 : r.bottom + 6;
    this.rowMenu = { row, top, right: window.innerWidth - r.right };
  }

  @HostListener('document:click')
  @HostListener('window:scroll')
  @HostListener('window:resize')
  @HostListener('document:wheel')
  closeMenus(): void {
    this.menuOpen = '';
    this.rowMenu = null;
  }

  @HostListener('document:keydown.escape')
  onEscape(): void {
    this.closeMenus();
    this.assignForm = this.extendTarget = this.endTarget = null;
  }

  private showToast(message: string): void {
    // shared toast: durations, hover-pause and close button live in shared-ui (toast.ts)
    pushToast(message);
  }
}
