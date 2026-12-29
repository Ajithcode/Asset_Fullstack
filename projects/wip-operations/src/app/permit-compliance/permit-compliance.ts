import { Component, DestroyRef, HostListener, OnDestroy, effect, inject, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Observable } from 'rxjs';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import {
  LucideAngularModule,
  Building2,
  Calendar,
  CalendarClock,
  Check,
  ClipboardCheck,
  Copy,
  Download,
  Eye,
  FileText,
  Flame,
  Hammer,
  LayoutGrid,
  Link,
  List,
  MapPin,
  Pencil,
  Plus,
  Printer,
  RotateCcw,
  Search,
  Settings,
  ShieldCheck,
  Upload,
  User,
  X,
  Zap,
} from 'lucide-angular';
import { AuthService, DateScopeService, SiteScopeService, siteIdOf } from 'shared-ui';
import { Permit, PermitStatus } from './permit.model';
import { ExpiringPermit, JobPermitCheck, PermitComplianceApiService, PermitJobOption, PermitOption, SavePermitBody, WipPermitSummary, toApiDate } from './permit-compliance-api.service';

type DetailTab = 'details' | 'checklist' | 'approvals' | 'linked' | 'documents' | 'activity';

/** Default permit types and categories; the API adds the ones already in use (filter-options). */
const TYPES = ['Hot Work Permit', 'Work at Height', 'Confined Space', 'Electrical Permit', 'Lifting Permit'];
const CATEGORIES = ['Health & Safety', 'HSE / Site Safety', 'Regulatory', 'Safety / LOTO', 'Operations / HSE'];
/** Status filters (the API's list); Expiring Soon = active and ending within 7 days. */
const STATUS_FILTERS: PermitStatus[] = ['Pending', 'In Progress', 'Active', 'Expiring Soon', 'Suspended', 'Expired', 'Closed', 'Cancelled'];
/** Statuses that can be set by hand (Pending / In Progress follow the checklist, Expired follows Valid To). */
const SETTABLE: PermitStatus[] = ['Active', 'Suspended', 'Closed', 'Cancelled'];


@Component({
  selector: 'app-permit-compliance',
  standalone: true,
  imports: [CommonModule, FormsModule, LucideAngularModule],
  templateUrl: './permit-compliance.html',
  styleUrls: ['../job-templates/job-master.css', '../job-orders/job-order-page.css', './permit-compliance.css', '../shared/wip-purple-theme.css'],
})
export class PermitCompliance implements OnDestroy {
  readonly icons = {
    Building2, Calendar, CalendarClock, Check, ClipboardCheck, Copy, Download, Eye, FileText, Flame, Hammer, LayoutGrid, Link, List, MapPin, Pencil, Plus, Printer,
    RotateCcw, Search, Settings, ShieldCheck, Upload, User, X, Zap,
  };

  private readonly api = inject(PermitComplianceApiService);
  private readonly auth = inject(AuthService);
  private readonly destroyRef = inject(DestroyRef);

  types = TYPES;
  categories = CATEGORIES;
  /** Location names (Location Management) and permit owners (Resource Management) from filter-options */
  locations: string[] = [];
  owners: string[] = [];
  /** Open job orders for the Related Job field */
  jobOrders: PermitJobOption[] = [];
  private locationRefs: PermitOption[] = [];
  private ownerRefs: PermitOption[] = [];
  private defaultCategories: Record<string, string> = {};
  statuses: PermitStatus[] = STATUS_FILTERS;
  readonly settable = SETTABLE;
  readonly detailTabs: { key: DetailTab; label: string }[] = [
    { key: 'details', label: 'Details' }, { key: 'checklist', label: 'Checklist & Compliance' }, { key: 'approvals', label: 'Approvals & Workflow' },
    { key: 'linked', label: 'Linked Jobs & Assets' }, { key: 'documents', label: 'Documents' }, { key: 'activity', label: 'Activity & History' },
  ];

  permits: Permit[] = [];
  loading = true;
  error = '';
  busy = false;

  search = '';
  fType = '';
  fCategory = '';
  fLocation = '';
  fStatus = '';
  view: 'list' | 'grid' = 'list';
  selected = new Set<string>();
  menuFor = '';

  openId: string | null = null;
  tab: DetailTab = 'details';
  editing = false;
  draft: Permit | null = null;

  dialogOpen = false;
  showErrors = false;
  form = this.blankForm();
  /** Next permit no. (GET /next-no) and the checks the chosen type starts with (GET /default-checklist) */
  nextNo = '';
  defaultChecks: string[] = [];

  /** Permit control figures (GET /api/wip-permits/summary) and permits ending soon (GET /api/wip-permits/expiring) */
  control: WipPermitSummary | null = null;
  expiringList: ExpiringPermit[] = [];
  /** Job permit check of the open permit's job (GET /api/wip-permits/jobs/{id}/check) */
  jobCheck: JobPermitCheck | null = null;
  /** Other permits on an asset of the open permit (GET /api/permit-masters/asset/{assetId}) */
  assetPermits: { code: string; permits: Permit[] } | null = null;

  toast = '';
  toastError = false;
  private toastTimer?: ReturnType<typeof setTimeout>;

  constructor() {
    this.api.options().pipe(takeUntilDestroyed()).subscribe({
      next: (o) => {
        this.types = merge(TYPES, o.permitTypes);
        this.categories = merge(CATEGORIES, o.categories);
        this.locationRefs = o.locations;
        this.locations = merge(o.locations.map((l) => l.name), o.locationNames);
        this.ownerRefs = o.owners;
        this.owners = o.owners.map((p) => p.name);
        this.jobOrders = o.jobOrders;
        this.defaultCategories = o.defaultCategories;
      },
      error: () => undefined,
    });
    this.load();
  }

  ngOnDestroy(): void {
    clearTimeout(this.toastTimer);
  }

  /** Loads the permits (GET /api/permit-masters). */
  load(): void {
    this.loading = true;
    this.error = '';
    this.api.list().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (list) => {
        this.permits = list;
        this.loading = false;
        this.loadControl();
      },
      error: (err) => {
        this.permits = [];
        this.error = this.auth.errorMessage(err, 'Could not load permits. Check that the WIP service is running.');
        this.loading = false;
      },
    });
  }

  /** Permit control figures and the expiring list (their errors do not block the list). */
  private loadControl(): void {
    this.api.controlSummary().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (s) => (this.control = s),
      error: (err) => this.showToast(this.auth.errorMessage(err, 'Could not load the permit compliance summary.'), true),
    });
    this.api.expiring().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (list) => (this.expiringList = list),
      error: (err) => this.showToast(this.auth.errorMessage(err, 'Could not load the expiring permits.'), true),
    });
  }

  /** Opens an expiring permit when it is in the list. */
  openExpiring(e: ExpiringPermit): void {
    const p = this.permits.find((x) => x.uid === e.id || x.id === e.permitId);
    if (p) this.view_(p);
  }

  /** GET /api/wip-permits/jobs/{id}/check for the open permit's job. */
  checkJob(p: Permit): void {
    if (!p.jobId) return void this.showToast(`${p.id} has no job order to check.`, true);
    this.jobCheck = null;
    this.api.jobCheck(p.jobId).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (r) => (this.jobCheck = r),
      error: (err) => this.showToast(this.auth.errorMessage(err, `Could not check the permits of ${p.job}.`), true),
    });
  }

  /** GET /api/permit-masters/asset/{assetId}: every permit that covers the asset. */
  showAssetPermits(code: string): void {
    if (!code) return;
    this.api.byAsset(code).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (permits) => (this.assetPermits = { code, permits }),
      error: (err) => this.showToast(this.auth.errorMessage(err, `Could not load the permits of ${code}.`), true),
    });
  }

  /** Runs a write, replaces the permit with the API's copy and shows a toast. */
  private run(call: Observable<Permit>, done: (p: Permit) => string, fail: string): void {
    if (this.busy) return;
    this.busy = true;
    this.menuFor = '';
    call.pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (saved) => {
        this.busy = false;
        const at = this.permits.findIndex((x) => x.uid === saved.uid);
        this.permits = at >= 0 ? this.permits.map((x, i) => (i === at ? saved : x)) : [saved, ...this.permits];
        this.showToast(done(saved));
      },
      error: (err) => {
        this.busy = false;
        this.showToast(this.auth.errorMessage(err, fail), true);
      },
    });
  }

  // ===== Filtering =====

  /** Site chosen in the header; locations that name no known site stay visible. */
  private readonly siteScope = inject(SiteScopeService);
  private get sitePermits(): Permit[] {
    return this.permits.filter((p) => (!siteIdOf(p.location) || this.siteScope.matches(p.location)) && this.dateScope.matches(p.validFrom));
  }
  /** Date range chosen in the header: permits issued (valid from) in it. */
  private readonly dateScope = inject(DateScopeService);
  /** Close an open permit that the new site or date range no longer shows. */
  private readonly siteSync = effect(() => {
    this.siteScope.selected();
    this.dateScope.value();
    untracked(() => { if (this.openId && !this.sitePermits.some((p) => p.id === this.openId)) this.closeDetail(); });
  });

  get filtered(): Permit[] {
    const q = this.search.trim().toLowerCase();
    return this.sitePermits.filter(
      (p) =>
        (!this.fType || p.type === this.fType) && (!this.fCategory || p.category === this.fCategory) && (!this.fLocation || p.location === this.fLocation) &&
        (!this.fStatus || p.status === this.fStatus) && (!q || `${p.id} ${p.title} ${p.job} ${p.location}`.toLowerCase().includes(q)),
    );
  }

  resetFilters(): void {
    this.search = this.fType = this.fCategory = this.fLocation = this.fStatus = '';
  }

  get total(): number { return this.sitePermits.length; }
  countOf(s: PermitStatus): number { return this.sitePermits.filter((p) => p.status === s).length; }
  /** Active permits, counting those in progress. */
  get activeCount(): number { return this.sitePermits.filter((p) => p.status === 'Active' || p.status === 'In Progress').length; }
  get expiringCount(): number { return this.sitePermits.filter((p) => p.status === 'Expiring Soon').length; }
  /** Average compliance of the permits in scope (cancelled left out), as the API calculates it per permit. */
  get compliance(): number {
    const list = this.sitePermits.filter((p) => p.status !== 'Cancelled');
    return list.length ? Math.round(list.reduce((s, p) => s + this.pct(p), 0) / list.length) : 0;
  }

  get allSelected(): boolean { return this.filtered.length > 0 && this.filtered.every((p) => this.selected.has(p.id)); }
  toggleAll(on: boolean): void { this.filtered.forEach((p) => (on ? this.selected.add(p.id) : this.selected.delete(p.id))); }
  toggleRow(id: string, on: boolean): void { if (on) this.selected.add(id); else this.selected.delete(id); }

  // ===== Per-permit figures =====

  pct(p: Permit): number {
    if (p.compliance !== undefined) return Math.round(p.compliance);
    return p.checklist.length ? Math.round((p.checklist.filter((c) => c.done).length / p.checklist.length) * 100) : 0;
  }
  can(p: Permit, action: string): boolean { return !p.allowed || p.allowed.includes(action); }
  doneCount(p: Permit): number { return p.checklist.filter((c) => c.done).length; }
  approvalsDone(p: Permit): number { return p.approvals.filter((a) => a.done).length; }
  docsRequiredMet(p: Permit): number { return Math.min(p.docs.length, 3); }
  compliant(p: Permit): boolean { return this.pct(p) === 100 && p.docs.length >= 3; }
  pctClass(n: number): string { return n >= 100 ? 'bar--done' : n >= 60 ? 'bar--mid' : 'bar--low'; }

  get open(): Permit | null { return this.permits.find((p) => p.id === this.openId) ?? null; }

  // ===== Display helpers =====

  statusClass(s: PermitStatus): string { return 'ps--' + s.toLowerCase().replace(/\s+/g, '-'); }
  fmtDate(s: string): string {
    if (!s) return '–';
    const [y, m, d] = s.slice(0, 10).split('-').map(Number);
    return `${pad(d)}-${['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'][m - 1]}-${y}`;
  }
  fmt(s: string): string { return s ? `${this.fmtDate(s)}${s.length > 10 ? ' ' + s.slice(11, 16) : ''}` : '–'; }
  typeIcon(t: string) {
    return ({ 'Hot Work Permit': Flame, 'Work at Height': Building2, 'Confined Space': ShieldCheck, 'Electrical Permit': Zap, 'Lifting Permit': Hammer } as Record<string, typeof Flame>)[t] ?? FileText;
  }
  initials(n: string): string { return n.split(/\s+/).map((w) => w[0]).join('').slice(0, 2).toUpperCase(); }

  /** Compliance ring (r=52). */
  readonly ringLen = 2 * Math.PI * 52;
  ring(p: number): number { return this.ringLen * (1 - p / 100); }

  // ===== Open / edit =====

  view_(p: Permit): void {
    if (this.openId !== p.id) { this.jobCheck = null; this.assetPermits = null; }
    this.openId = p.id;
    this.tab = 'details';
    this.editing = false;
    this.menuFor = '';
    setTimeout(() => document.getElementById('pm-detail')?.scrollIntoView({ behavior: 'smooth', block: 'start' }));
  }

  closeDetail(): void { this.openId = null; this.editing = false; }

  edit(p: Permit): void {
    this.view_(p);
    this.draft = structuredClone(p);
    this.editing = true;
  }

  saveEdit(): void {
    const d = this.draft;
    const p = this.open;
    if (!d || !p || !p.uid) return void this.showToast('Click Edit to change this permit.', true);
    if (!d.title.trim() || !d.validFrom || !d.validTo || d.validTo <= d.validFrom) return void this.showToast('Enter a title and a validity end after the start.', true);
    this.run(this.api.update(p.uid, this.body(d)), (saved) => {
      this.editing = false;
      this.draft = null;
      return `${saved.id} saved.`;
    }, `Could not save ${p.id}.`);
  }

  cancelEdit(): void { this.editing = false; this.draft = null; }

  /** Model the details form edits: the draft while editing, otherwise the permit. */
  get f(): Permit { return (this.editing && this.draft) || (this.open as Permit); }

  /** PATCH /checklist: tick or reopen one item. */
  toggleCheck(p: Permit, i: number): void {
    const c = p.checklist[i];
    if (!p.uid || !c) return;
    this.run(this.api.checklist(p.uid, [{ sequence: c.seq, item: c.item, isDone: !c.done }]), () => `${c.item} marked ${c.done ? 'incomplete' : 'complete'}.`, `Could not update the checklist of ${p.id}.`);
  }

  /** PATCH /status: Active, Suspended, Closed or Cancelled (the API applies activate / resume / suspend / close / cancel). */
  setStatus(p: Permit, s: PermitStatus): void {
    if (!p.uid) return;
    // Suspend has its own command (POST /{id}/suspend)
    if (s === 'Suspended') return void this.run(this.api.suspend(p.uid, 'Suspended from the Permit / Compliance screen.'), (saved) => `${saved.id} is now ${saved.status}.`, `Could not suspend ${p.id}.`);
    this.run(this.api.setStatus(p.uid, s), (saved) => `${saved.id} is now ${saved.status}.`, `Could not mark ${p.id} as ${s}.`);
  }

  /** Extend Valid To by one day (PUT). */
  extend(p: Permit): void {
    if (!p.uid || !p.validTo) return;
    const d = new Date(p.validTo);
    d.setDate(d.getDate() + 1);
    const validTo = `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${p.validTo.slice(11, 16)}`;
    this.run(this.api.update(p.uid, this.body({ ...p, validTo })), (saved) => `${saved.id} extended to ${this.fmt(saved.validTo)}.`, `Could not extend ${p.id}.`);
  }

  close(p: Permit): void {
    if (this.pct(p) < 100) return void this.showToast('Complete the checklist before closing the permit.', true);
    this.setStatus(p, 'Closed');
  }

  /** HSE review / operations approval steps. */
  approve(p: Permit, step: 'review' | 'approve'): void {
    if (!p.uid) return;
    this.run(this.api.approval(p.uid, step), (saved) => `${saved.id} ${step === 'review' ? 'reviewed' : 'approved'}.`, `Could not ${step} ${p.id}.`);
  }

  clone(p: Permit): void {
    if (!p.uid) return;
    this.run(this.api.duplicate(p.uid), (copy) => {
      setTimeout(() => this.view_(copy));
      return `${copy.id} created as a copy of ${p.id}.`;
    }, `Could not clone ${p.id}.`);
  }

  /** Only Pending or Cancelled permits can be deleted. */
  remove(p: Permit): void {
    if (!p.uid || this.busy || !confirm(`Delete permit ${p.id}?`)) return;
    this.busy = true;
    this.menuFor = '';
    this.api.remove(p.uid).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: () => {
        this.busy = false;
        this.permits = this.permits.filter((x) => x.uid !== p.uid);
        if (this.openId === p.id) this.closeDetail();
        this.showToast(`${p.id} deleted.`);
      },
      error: (err) => {
        this.busy = false;
        this.showToast(this.auth.errorMessage(err, `Could not delete ${p.id}.`), true);
      },
    });
  }

  print(): void { window.print(); }

  /** Records the document on the permit (name and size; the API keeps no file content). */
  addDoc(p: Permit, e: Event): void {
    const input = e.target as HTMLInputElement;
    const file = input.files?.[0];
    input.value = '';
    if (!file || !p.uid) return;
    const size = file.size > 1_048_576 ? `${(file.size / 1_048_576).toFixed(1)} MB` : `${Math.max(1, Math.round(file.size / 1024))} KB`;
    this.run(this.api.addDocument(p.uid, file.name, size), () => `${file.name} added to ${p.id}.`, `Could not add ${file.name}.`);
  }

  removeDoc(p: Permit, i: number): void {
    const doc = p.docs[i];
    if (!p.uid || !doc?.id || this.busy) return;
    this.busy = true;
    this.api.removeDocument(p.uid, doc.id).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: () => {
        this.busy = false;
        p.docs = p.docs.filter((_, k) => k !== i);
        this.showToast(`${doc.name} removed.`);
      },
      error: (err) => {
        this.busy = false;
        this.showToast(this.auth.errorMessage(err, `Could not remove ${doc.name}.`), true);
      },
    });
  }

  toggleMenu(id: string, e: Event): void { e.stopPropagation(); this.menuFor = this.menuFor === id ? '' : id; }

  // ===== New permit =====

  private blankForm() {
    const type = this.types?.[0] ?? TYPES[0];
    return { title: '', type, category: this.defaultCategories?.[type] ?? this.categories?.[0] ?? CATEGORIES[0], job: '', location: this.locations?.[0] ?? '', validFrom: '', validTo: '', owner: this.owners?.[0] ?? '', description: '' };
  }

  /** Request body from the screen fields; location and owner ids are matched by name. */
  private body(p: Pick<Permit, 'title' | 'type' | 'category' | 'location' | 'validFrom' | 'validTo' | 'owner' | 'description'> & Partial<Permit>, job?: string): SavePermitBody {
    return {
      permitTitle: p.title.trim(),
      permitType: p.type,
      complianceCategory: p.category,
      relatedJob: job ?? null,
      locationId: this.locationRefs.find((l) => l.name === p.location)?.id ?? null,
      locationName: p.location || null,
      validFrom: toApiDate(p.validFrom),
      validTo: toApiDate(p.validTo),
      permitOwnerId: this.ownerRefs.find((o) => o.name === p.owner)?.id ?? null,
      permitOwnerName: p.owner || null,
      description: p.description?.trim() || null,
      maxWorkDuration: p.maxDuration || null,
      areaZone: p.area || null,
      specialConditions: p.conditions,
    };
  }

  openDialog(): void {
    this.form = this.blankForm();
    this.showErrors = false;
    this.dialogOpen = true;
    this.nextNo = '';
    this.api.nextNo().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (no) => (this.nextNo = no),
      error: (err) => this.showToast(this.auth.errorMessage(err, 'Could not get the next permit no.'), true),
    });
    this.loadDefaults(this.form.type);
  }

  /** GET /default-checklist for the chosen type (the checks the new permit starts with). */
  private loadDefaults(type: string): void {
    this.defaultChecks = [];
    this.api.defaultChecklist(type).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (d) => {
        if (this.form.type !== type) return;
        this.defaultChecks = d.checklist ?? [];
        if (d.category) this.form.category = d.category;
      },
      error: (err) => this.showToast(this.auth.errorMessage(err, `Could not load the default checklist of ${type}.`), true),
    });
  }

  /** POST /api/permit-masters: the API assigns the permit no. and the type's default checklist. */
  savePermit(): void {
    const f = this.form;
    this.showErrors = true;
    if (!f.title.trim() || !f.job.trim() || !f.validFrom || !f.validTo || f.validTo <= f.validFrom) return;
    const job = this.jobOrders.find((j) => j.label === f.job || j.jobOrderNo === f.job.trim())?.id ?? f.job.trim();
    this.run(this.api.create(this.body({ ...f, description: f.description.trim() || f.title.trim() }, job)), (p) => {
      this.dialogOpen = false;
      setTimeout(() => this.view_(p));
      return `${p.id} created.`;
    }, 'Could not create the permit.');
  }

  /** New permit: take the type's default category. */
  typeChanged(type: string): void {
    this.form.type = type;
    if (this.defaultCategories[type]) this.form.category = this.defaultCategories[type];
    this.loadDefaults(type);
  }

  // ===== Export =====

  /** GET /api/permit-masters/export with the current filters. */
  exportCsv(): void {
    this.api.exportCsv({ search: this.search.trim(), permitType: this.fType, category: this.fCategory, location: this.fLocation, status: this.fStatus })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (blob) => {
          const a = document.createElement('a');
          a.href = URL.createObjectURL(blob);
          a.download = 'permits.csv';
          a.click();
          URL.revokeObjectURL(a.href);
        },
        error: (err) => this.showToast(this.auth.errorMessage(err, 'Could not export the permits.'), true),
      });
  }

  @HostListener('document:click')
  onDocClick(): void { this.menuFor = ''; }

  @HostListener('document:keydown.escape')
  onEscape(): void { this.dialogOpen = false; this.menuFor = ''; }

  private showToast(message: string, error = false): void {
    this.toast = message;
    this.toastError = error;
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => (this.toast = ''), 4000);
  }
}

function pad(n: number): string { return String(n).padStart(2, '0'); }
/** Defaults first, then the API's values not already listed. */
function merge(base: string[], extra: string[]): string[] {
  return [...base, ...extra.filter((x) => !base.some((b) => b.toLowerCase() === x.toLowerCase()))];
}
