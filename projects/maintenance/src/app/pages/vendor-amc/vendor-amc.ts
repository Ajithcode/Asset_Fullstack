import { Component, computed, effect, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { SiteScopeService, isMockMode } from 'shared-ui';
import { apiErrorMessage } from '../../shared/maintenance-api';
import { VendorAmcApi, amcFromApi, amcToApi, vendorsFromContracts } from './vendor-amc.api';
import {
  Bell, Box, Building2, ChartColumn, ChevronRight, CircleCheck, Clock, Database, Download, FileText, Funnel, Handshake, Mail, Plus, RefreshCw,
  Search, Settings, Star, Trash2, TriangleAlert, Upload, Users, Wrench, X, LucideAngularModule
} from 'lucide-angular';
import { Kpi, MkKpis, MkPageHead, MkTimeline, MkToast, TimelineStep, Toast, inr, dateLabel, downloadCsv, nextId, num, toneOf } from '../../kit';
import {
  AmcContract, AmcStatus, CONTRACTS, COVERAGE_OPTIONS, EXPIRY_WINDOW_DAYS, REMINDERS_SENT, TODAY, VENDORS, VENDOR_CATEGORIES, VENDOR_TYPES, Vendor, VendorStatus
} from './vendor-amc.data';

const DAY_MS = 86_400_000;
const VENDOR_PAGE = 5;
const AMC_PAGE = 4;

/** Local date from "yyyy-mm-dd" (avoids the UTC shift of new Date(iso)) */
function parseIso(iso: string): Date {
  const [y, m, d] = iso.split('-').map(Number);
  return new Date(y, (m || 1) - 1, d || 1);
}

function toIso(d: Date): string {
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
}

export function daysLeft(c: AmcContract): number {
  return Math.round((parseIso(c.end).getTime() - TODAY.getTime()) / DAY_MS);
}

export function amcStatus(c: AmcContract): AmcStatus {
  const left = daysLeft(c);
  return left < 0 ? 'Expired' : left <= EXPIRY_WINDOW_DAYS ? 'Expiring' : 'Active';
}

/** Minimal CSV parser (handles quoted fields) for the import */
function parseCsv(text: string): string[][] {
  return text.split(/\r?\n/).filter((l) => l.trim()).map((line) => {
    const out: string[] = [];
    let cur = '';
    let quoted = false;
    for (let i = 0; i < line.length; i++) {
      const ch = line[i];
      if (quoted && ch === '"' && line[i + 1] === '"') { cur += '"'; i++; }
      else if (ch === '"') quoted = !quoted;
      else if (ch === ',' && !quoted) { out.push(cur.trim()); cur = ''; }
      else cur += ch;
    }
    out.push(cur.trim());
    return out;
  });
}

interface VendorForm { name: string; category: string; type: string; contact: string; phone: string; email: string; location: string; status: VendorStatus; }
interface AmcForm { vendorId: string; assetGroup: string; start: string; end: string; value: number | null; coverage: string[]; }

/** Stands in while the vendor list is empty (api mode), so the template never reads a property of undefined. */
const NO_AMC: AmcContract = { id: '', vendorId: '', assetGroup: '–', system: '–', start: '', end: '', value: 0, coverage: [] };
const NO_VENDOR: Vendor = { id: '', name: '–', category: '', type: '', contact: '', phone: '', email: '', location: '', status: 'Active', openWorkOrders: 0, sla: 0, avgResponse: 0 };

@Component({
  selector: 'mnt-vendor-amc',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkKpis, MkTimeline, MkToast],
  templateUrl: './vendor-amc.html',
  styleUrls: ['../../shared/mnt-base.css', '../../kit/kit.css', './vendor-amc.css']
})
export class VendorAmcPage {
  private readonly toast = inject(Toast);
  private readonly siteScope = inject(SiteScopeService);
  private readonly api = inject(VendorAmcApi);
  /**
   * api mode: contracts come from the Maintenance service (/api/vendor-amc). It keeps no vendor record and no contract value,
   * so vendors are the vendor names on the contracts and values show as "—".
   */
  protected readonly apiMode = !isMockMode();

  protected readonly icons = {
    Trash2, Plus, Upload, Download, Users, Search, Funnel, Box, Building2, FileText, Wrench, Star, ChartColumn, Bell, TriangleAlert, ChevronRight,
    CircleCheck, Mail, Settings, X, RefreshCw
  };
  protected readonly pageIcon = Handshake;
  protected readonly crumbs = [{ label: 'Maintenance', link: '/maintenance' }, { label: 'Vendor / AMC', link: '/maintenance/vendor-amc' }, { label: 'Vendor / AMC Management' }];
  protected readonly categories = VENDOR_CATEGORIES;
  protected readonly types = VENDOR_TYPES;
  protected readonly coverageOptions = COVERAGE_OPTIONS;
  protected readonly toneOf = toneOf;
  protected readonly inr = inr;
  protected readonly num = num;
  protected readonly daysLeft = daysLeft;
  protected readonly amcStatus = amcStatus;

  readonly vendors = signal<Vendor[]>(VENDORS.map((v) => ({ ...v })));
  readonly contracts = signal<AmcContract[]>(CONTRACTS.map((c) => ({ ...c, coverage: [...c.coverage] })));
  readonly selectedVendorId = signal('VEN-001');
  readonly selectedAmcId = signal('AMC-00126');
  readonly remindersSent = signal(this.apiMode ? 0 : REMINDERS_SENT);
  readonly saving = signal(false);

  constructor() {
    if (!this.apiMode) return;
    this.api.store.load();
    effect(() => {
      const contracts = this.api.store.items().map(amcFromApi);
      this.contracts.set(contracts);
      this.vendors.set(vendorsFromContracts(contracts));
    });
    effect(() => {
      const err = this.api.store.error();
      if (err) this.toast.show(`Could not load AMC contracts: ${err}`);
    });
  }

  /** Saves a contract to the Maintenance service (POST without apiId, else PUT). */
  private persist(c: AmcContract, done: (saved: AmcContract) => void): void {
    this.saving.set(true);
    this.api.store.save(amcToApi(c)).subscribe({
      next: (dto) => { this.saving.set(false); done(amcFromApi(dto)); },
      error: (e) => { this.saving.set(false); this.toast.show(`Could not save ${c.id}: ${apiErrorMessage(e)}`); }
    });
  }

  /** DELETE /api/vendor-amc/{id} */
  deleteAmc(c: AmcContract): void {
    if (!c.apiId || !confirm(`Delete AMC ${c.id}?`)) return;
    this.api.store.remove(c.apiId).subscribe({
      next: () => this.toast.show(`${c.id} deleted`),
      error: (e) => this.toast.show(`Could not delete ${c.id}: ${apiErrorMessage(e)}`)
    });
  }

  /** Vendor names for the AMC form (api mode: free text with these suggestions) */
  readonly vendorNames = computed(() => this.vendors().map((v) => v.name));

  // ===== Vendor list =====
  readonly search = signal('');
  readonly showFilters = signal(false);
  readonly categoryFilter = signal('');
  readonly statusFilter = signal('');
  readonly vendorPage = signal(1);

  /** Active AMCs per vendor = contracts that have not expired */
  readonly amcCount = computed(() => {
    const counts: Record<string, number> = {};
    for (const c of this.contracts()) if (amcStatus(c) !== 'Expired') counts[c.vendorId] = (counts[c.vendorId] ?? 0) + 1;
    return counts;
  });

  /** Vendors in the site scope, before the list's own filters */
  readonly filteredVendorsAll = computed(() => this.vendors().filter((v) => this.siteScope.matches(v.siteName ?? v.location)));

  readonly filteredVendors = computed(() => {
    const q = this.search().trim().toLowerCase();
    return this.vendors().filter((v) =>
      this.siteScope.matches(v.siteName ?? v.location) &&
      (!q || `${v.name} ${v.category} ${v.contact} ${v.email} ${v.phone}`.toLowerCase().includes(q)) &&
      (!this.categoryFilter() || v.category === this.categoryFilter()) &&
      (!this.statusFilter() || v.status === this.statusFilter()));
  });
  readonly vendorPages = computed(() => Math.max(1, Math.ceil(this.filteredVendors().length / VENDOR_PAGE)));
  readonly pagedVendors = computed(() => {
    const page = Math.min(this.vendorPage(), this.vendorPages());
    return this.filteredVendors().slice((page - 1) * VENDOR_PAGE, page * VENDOR_PAGE);
  });

  readonly selectedVendor = computed(() => this.vendors().find((v) => v.id === this.selectedVendorId()) ?? this.vendors()[0] ?? NO_VENDOR);

  // ===== AMC contracts =====
  readonly amcPage = signal(1);
  /** Contracts in the header's site scope */
  readonly scopedContracts = computed(() => this.contracts().filter((c) => this.siteScope.matches(c.siteName ?? c.assetGroup)));
  readonly amcPages = computed(() => Math.max(1, Math.ceil(this.scopedContracts().length / AMC_PAGE)));
  readonly pagedContracts = computed(() => {
    const page = Math.min(this.amcPage(), this.amcPages());
    return this.scopedContracts().slice((page - 1) * AMC_PAGE, page * AMC_PAGE);
  });
  readonly selectedAmc = computed(() => this.scopedContracts().find((c) => c.id === this.selectedAmcId()) ?? this.scopedContracts()[0] ?? this.contracts()[0] ?? NO_AMC);

  readonly timeline = computed<TimelineStep[]>(() => {
    const c = this.selectedAmc();
    const left = daysLeft(c);
    const started = parseIso(c.start) <= TODAY;
    const middle = left < 0 ? 'Completed' : started ? 'In Progress' : 'Not Started';
    const time = left < 0 ? `(Expired ${-left} days ago)` : `(${left} Days Left)`;
    return [
      { label: 'Start', time: dateLabel(parseIso(c.start)), state: started ? 'done' : 'current' },
      { label: middle, time, state: left < 0 ? 'done' : started ? 'current' : 'todo' },
      { label: 'End', time: dateLabel(parseIso(c.end)), state: left < 0 ? 'done' : 'todo' }
    ];
  });

  readonly elapsedPct = computed(() => {
    const c = this.selectedAmc();
    const start = parseIso(c.start).getTime();
    const span = parseIso(c.end).getTime() - start || 1;
    return Math.min(100, Math.max(0, ((TODAY.getTime() - start) / span) * 100));
  });

  readonly vendorName = computed(() => {
    const names: Record<string, string> = {};
    for (const v of this.vendors()) names[v.id] = v.name;
    return names;
  });

  // ===== Renewals & alerts: contracts expiring soonest =====
  readonly showAllAlerts = signal(false);
  readonly expiring = computed(() =>
    this.scopedContracts().filter((c) => amcStatus(c) === 'Expiring').sort((a, b) => daysLeft(a) - daysLeft(b)));
  readonly alerts = computed(() => (this.showAllAlerts() ? this.expiring() : this.expiring().slice(0, 3)));

  readonly kpis = computed<Kpi[]>(() => {
    const live = this.scopedContracts().filter((c) => amcStatus(c) !== 'Expired');
    return [
      { label: 'Total Vendors', value: num(this.filteredVendorsAll().length), icon: Users, tone: 'purple' },
      { label: 'Active AMCs', value: num(live.length), icon: FileText, tone: 'green' },
      { label: `Expiring (≤ ${EXPIRY_WINDOW_DAYS} Days)`, value: num(this.expiring().length), icon: Clock, tone: 'amber' },
      { label: 'Expired', value: num(this.scopedContracts().length - live.length), icon: TriangleAlert, tone: 'red' },
      { label: 'AMC Value (Annual)', value: this.apiMode ? '—' : inr(live.reduce((t, c) => t + c.value, 0)), icon: Database, tone: 'blue' }
    ];
  });

  activeAmcs(vendorId: string): number {
    return this.amcCount()[vendorId] ?? 0;
  }

  selectVendor(id: string): void {
    this.selectedVendorId.set(id);
  }

  selectAmc(c: AmcContract): void {
    this.selectedAmcId.set(c.id);
  }

  setVendorPage(p: number): void {
    this.vendorPage.set(Math.min(Math.max(1, p), this.vendorPages()));
  }

  setAmcPage(p: number): void {
    this.amcPage.set(Math.min(Math.max(1, p), this.amcPages()));
  }

  pageList(count: number): number[] {
    return Array.from({ length: count }, (_, i) => i + 1);
  }

  periodLabel(c: AmcContract): string {
    return `${dateLabel(parseIso(c.start))} – ${dateLabel(parseIso(c.end))}`;
  }

  /** Renew extends the end date by one year */
  renew(c: AmcContract, event?: Event): void {
    event?.stopPropagation();
    const end = parseIso(c.end);
    end.setFullYear(end.getFullYear() + 1);
    if (this.apiMode) {
      if (!c.apiId || !c.end) return;
      this.persist({ ...c, end: toIso(end) }, (saved) => {
        this.selectedAmcId.set(saved.id);
        this.toast.show(`${saved.id} renewed until ${dateLabel(end)}`);
      });
      return;
    }
    this.contracts.update((list) => list.map((x) => (x.id === c.id ? { ...x, end: toIso(end) } : x)));
    this.selectedAmcId.set(c.id);
    this.toast.show(`${c.id} renewed until ${dateLabel(end)}`);
  }

  sendReminders(): void {
    const count = this.expiring().length;
    if (!count) {
      this.toast.show('No contracts are due for renewal');
      return;
    }
    this.remindersSent.update((n) => n + count);
    this.toast.show(`${count} renewal reminder${count > 1 ? 's' : ''} sent to vendors`);
  }

  // ===== Drawers =====
  readonly drawer = signal<'vendor' | 'amc' | null>(null);
  readonly submitted = signal(false);
  vendorForm: VendorForm = this.blankVendor();
  amcForm: AmcForm = this.blankAmc();

  private blankVendor(): VendorForm {
    return { name: '', category: '', type: VENDOR_TYPES[0], contact: '', phone: '', email: '', location: 'Pune, India', status: 'Active' };
  }

  private blankAmc(): AmcForm {
    const vendorId = this.apiMode ? (this.vendors().find((v) => v.id === this.selectedVendorId())?.name ?? '') : this.selectedVendorId();
    return { vendorId, assetGroup: '', start: toIso(TODAY), end: '', value: null, coverage: COVERAGE_OPTIONS.slice(0, 2) };
  }

  get emailInvalid(): boolean {
    return !!this.vendorForm.email.trim() && !/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(this.vendorForm.email.trim());
  }

  get endInvalid(): boolean {
    return !!this.amcForm.start && !!this.amcForm.end && this.amcForm.end <= this.amcForm.start;
  }

  open(kind: 'vendor' | 'amc'): void {
    this.submitted.set(false);
    if (kind === 'vendor') this.vendorForm = this.blankVendor();
    else this.amcForm = this.blankAmc();
    this.drawer.set(kind);
  }

  close(): void {
    this.drawer.set(null);
  }

  /** Cancel resets the form to its initial values and closes the drawer */
  cancel(): void {
    this.vendorForm = this.blankVendor();
    this.amcForm = this.blankAmc();
    this.submitted.set(false);
    this.close();
  }

  toggleCoverage(item: string): void {
    const list = this.amcForm.coverage;
    this.amcForm.coverage = list.includes(item) ? list.filter((x) => x !== item) : [...list, item];
  }

  saveVendor(): void {
    this.submitted.set(true);
    const f = this.vendorForm;
    if (!f.name.trim() || !f.category || !f.contact.trim() || this.emailInvalid) return;
    const vendor: Vendor = {
      id: nextId(this.vendors().map((v) => v.id), 'VEN-', 3), name: f.name.trim(), category: f.category, type: f.type, contact: f.contact.trim(),
      phone: f.phone.trim() || '—', email: f.email.trim() || '—', location: f.location.trim() || '—', status: f.status, openWorkOrders: 0, sla: 100, avgResponse: 0
    };
    this.vendors.update((list) => [vendor, ...list]);
    this.selectedVendorId.set(vendor.id);
    this.vendorPage.set(1);
    this.close();
    this.toast.show(`Vendor ${vendor.name} added`);
  }

  saveAmc(): void {
    this.submitted.set(true);
    const f = this.amcForm;
    // The Maintenance service stores no contract value, so it is only asked for in mock mode
    if (!f.vendorId.trim() || !f.assetGroup.trim() || !f.start || !f.end || this.endInvalid || (!this.apiMode && (!f.value || f.value <= 0))) return;
    const contract: AmcContract = {
      id: nextId(this.contracts().map((c) => c.id), 'AMC-', 5), vendorId: f.vendorId.trim(), assetGroup: f.assetGroup.trim(), system: f.assetGroup.trim(),
      start: f.start, end: f.end, value: f.value ?? 0, coverage: [...f.coverage]
    };
    if (this.apiMode) {
      this.persist(contract, (saved) => {
        this.selectedAmcId.set(saved.id);
        this.close();
        this.toast.show(`${saved.id} created for ${saved.vendorId}`);
      });
      return;
    }
    this.contracts.update((list) => [...list, contract]);
    this.selectedAmcId.set(contract.id);
    this.setAmcPage(this.amcPages());
    this.close();
    this.toast.show(`${contract.id} created for ${this.vendorName()[contract.vendorId]}`);
  }

  // ===== Import / export (vendor list) =====
  importCsv(input: HTMLInputElement): void {
    const file = input.files?.[0];
    if (!file) return;
    file.text().then((text) => {
      const rows = parseCsv(text);
      const header = (rows.shift() ?? []).map((h) => h.toLowerCase());
      const col = (row: string[], name: string) => row[header.findIndex((h) => h.includes(name))] ?? '';
      const ids = this.vendors().map((v) => v.id);
      const added: Vendor[] = rows.filter((r) => col(r, 'name')).map((r) => {
        const id = nextId(ids, 'VEN-', 3);
        ids.push(id);
        const status = col(r, 'status') as VendorStatus;
        return {
          id, name: col(r, 'name'), category: col(r, 'category') || 'General', type: col(r, 'type') || VENDOR_TYPES[0], contact: col(r, 'contact') || '—',
          phone: col(r, 'phone') || '—', email: col(r, 'email') || '—', location: col(r, 'location') || '—',
          status: ['Active', 'Expiring', 'Inactive'].includes(status) ? status : 'Active', openWorkOrders: 0, sla: 100, avgResponse: 0
        };
      });
      this.vendors.update((list) => [...list, ...added]);
      this.toast.show(added.length ? `${added.length} vendor${added.length > 1 ? 's' : ''} imported` : 'No vendor rows found (needs a "Vendor Name" column)');
      input.value = '';
    });
  }

  exportCsv(): void {
    downloadCsv('vendors', ['Vendor Name', 'Category', 'Type', 'Contact', 'Phone', 'Email', 'Location', 'Active AMCs', 'Status'],
      this.filteredVendors().map((v) => [v.name, v.category, v.type, v.contact, v.phone, v.email, v.location, this.activeAmcs(v.id), v.status]));
  }
}
