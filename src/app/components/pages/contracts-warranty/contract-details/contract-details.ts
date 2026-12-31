import { Component, computed, inject, signal } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { FormsModule } from '@angular/forms';
import {
  LucideAngularModule, FileText, ArrowLeft, Pencil, Copy, Download, Ellipsis, Wrench, ShieldCheck, CalendarDays, Calendar, Building2,
  Tag, ChartColumn, Database, Target, CircleCheck, TriangleAlert, Bell, Box, Info, Layers, History, RefreshCw, CalendarClock, Search
} from 'lucide-angular';
import { AMCS, LINKED_ASSETS, inr, statusClass } from '../cw.data';
import { SiteScopeService, isMockMode } from 'shared-ui';
import {
  AssetFinancialDto, AssetRef, ContractDto, ContractsApi, CostCenterDto, assetIndex, contractsError, daysUntil, displayStatus, fmtDay,
  money, monthsBetween, remainingText, typeLabel
} from '../contracts.api';
import { renewalDue } from '../contract-view';
import { ContractForm } from '../contract-form/contract-form';
import { TerminateDialog } from '../contract-form/terminate-dialog';

type Tab = 'overview' | 'scope' | 'assets' | 'sla' | 'schedule' | 'history' | 'costs' | 'documents' | 'renewal';
type ApiTab = 'overview' | 'assets' | 'terms' | 'renewal';
interface FinForm { legalOwner: string; costCenterCode: string; effectiveDate: string; reason: string; }

/**
 * Contract details. Mock mode: the first sample contract of the selected site. Api mode: the contract in ?id=
 * (GET /api/asset-contracts/{id}) with edit / clone / activate / terminate, its covered assets with each asset's legal
 * owner and cost center (GET / PUT /api/asset-financials/{assetId}); without an id, every contract is listed to pick from.
 */
@Component({
  selector: 'app-contract-details',
  standalone: true,
  imports: [RouterLink, FormsModule, LucideAngularModule, ContractForm, TerminateDialog],
  templateUrl: './contract-details.html',
  styleUrls: ['../cw.css']
})
export class ContractDetails {
  private router = inject(Router);
  private route = inject(ActivatedRoute);
  private readonly contractsApi = inject(ContractsApi);
  readonly I = { FileText, ArrowLeft, Pencil, Copy, Download, Ellipsis, Wrench, ShieldCheck, CalendarDays, Calendar, Building2, Tag, ChartColumn, Database, Target, CircleCheck, TriangleAlert, Bell, Box, CalendarClock, Search };
  readonly cls = statusClass; readonly inr = inr;
  private readonly siteScope = inject(SiteScopeService);
  /** The first contract of the site chosen in the header (all sites: the first contract). */
  get c() { return AMCS.find((a) => this.siteScope.matches(a.location)) ?? AMCS[0]; }
  readonly assets = LINKED_ASSETS;
  readonly coverage = ['Preventive Maintenance (PM)', 'Corrective Maintenance (CM)', 'Spare Parts (Standard)', 'Labour & Service Visits', '24×7 Helpdesk & Remote Support', 'Onsite Response (≤ 4 Hours)'];
  readonly tabs: { key: Tab; label: string; icon: typeof FileText }[] = [
    { key: 'overview', label: 'Overview', icon: Info }, { key: 'scope', label: 'Scope & Coverage', icon: Layers },
    { key: 'assets', label: 'Assets (12)', icon: Box }, { key: 'sla', label: 'SLA & Terms', icon: ShieldCheck },
    { key: 'schedule', label: 'Service Schedule', icon: CalendarDays }, { key: 'history', label: 'Service History', icon: History },
    { key: 'costs', label: 'Costs & Billing', icon: Database }, { key: 'documents', label: 'Documents (6)', icon: FileText },
    { key: 'renewal', label: 'Renewal & Expiry', icon: RefreshCw }
  ];
  readonly schedule = [['15 Dec 2026', 'Preventive Maintenance (PM)', 'Scheduled'], ['15 Sep 2026', 'Preventive Maintenance (PM)', 'Completed'], ['15 Jun 2026', 'Preventive Maintenance (PM)', 'Completed'], ['15 Mar 2026', 'Preventive Maintenance (PM)', 'Completed']];
  readonly docs = ['Signed Contract.pdf', 'Scope of Work.pdf', 'Rate Card.xlsx', 'SLA Schedule.pdf', 'Insurance Certificate.pdf', 'Vendor Licence.pdf'];
  readonly invoices = [['INV-2026-0101', '01 Jan 2026', 21250, 'Paid'], ['INV-2026-0402', '01 Apr 2026', 21250, 'Paid'], ['INV-2026-0703', '01 Jul 2026', 21250, 'Paid'], ['INV-2026-1004', '01 Oct 2026', 21250, 'Pending']] as const;

  tab = signal<Tab>('overview'); toast = signal('');
  readonly billed = computed(() => (this.c?.value ?? 0) * 0.75);
  act(msg: string) { this.toast.set(msg); setTimeout(() => this.toast.set(''), 2600); }
  back() { this.router.navigateByUrl(this.api && this.contract()?.contractType === 'Warranty' ? '/contracts-warranty/warranty-management' : '/contracts-warranty/amc-service-contract'); }

  // ======== Api mode ========
  readonly api = !isMockMode();
  readonly fmt = fmtDay; readonly money = money; readonly typeLabel = typeLabel; readonly remaining = remainingText; readonly renewalDue = renewalDue;
  readonly apiTabs: { key: ApiTab; label: string; icon: typeof FileText }[] = [
    { key: 'overview', label: 'Overview', icon: Info }, { key: 'assets', label: 'Covered Assets', icon: Box },
    { key: 'terms', label: 'Terms & Conditions', icon: ShieldCheck }, { key: 'renewal', label: 'Renewal & Expiry', icon: RefreshCw }
  ];
  apiTab = signal<ApiTab>('overview');
  readonly loading = signal(false);
  readonly notFound = signal(false);
  readonly contract = signal<ContractDto | null>(null);
  private readonly assetMap = signal<Map<string, AssetRef>>(new Map());
  readonly costCenters = signal<CostCenterDto[]>([]);
  /** No ?id: every contract, to pick one. */
  readonly all = signal<ContractDto[]>([]);
  readonly pickQuery = signal('');
  readonly picked = computed(() => {
    const q = this.pickQuery().trim().toLowerCase();
    return this.all().filter((c) => !q || [c.contractNumber, c.title, c.counterparty, c.contractType].some((v) => v.toLowerCase().includes(q)));
  });

  readonly status = computed(() => { const c = this.contract(); return c ? displayStatus(c) : ''; });
  readonly months = computed(() => { const c = this.contract(); return c ? monthsBetween(c.startDate, c.endDate) : 0; });
  readonly daysLeft = computed(() => daysUntil(this.contract()?.endDate));
  readonly covered = computed(() => (this.contract()?.assetIds ?? []).map((id) => this.assetMap().get(id) ?? { id, regId: id, tag: id, name: id, category: '', site: '', status: '', manufacturer: '' }));
  readonly costCenterName = computed(() => { const code = this.contract()?.costCenterCode; return code ? this.costCenters().find((c) => c.code === code)?.name ?? '' : ''; });

  /** Dialogs. */
  readonly formOpen = signal(false);
  readonly cloning = signal(false);
  readonly terminating = signal(false);

  /** Asset financials (legal owner / cost center) for one covered asset. */
  readonly finAsset = signal<AssetRef | null>(null);
  readonly fin = signal<AssetFinancialDto | null>(null);
  readonly finForm = signal<FinForm | null>(null);
  readonly finError = signal('');
  readonly finSaving = signal(false);

  constructor() {
    if (!this.api) return;
    this.contractsApi.assets().subscribe((l) => this.assetMap.set(assetIndex(l)));
    this.contractsApi.costCenters().subscribe({ next: (l) => this.costCenters.set(l), error: () => this.costCenters.set([]) });
    this.route.queryParamMap.subscribe((q) => {
      const id = q.get('id');
      this.closeFinancials();
      if (id) this.load(id);
      else { this.contract.set(null); this.notFound.set(false); this.loadAll(); }
    });
  }

  load(id: string): void {
    this.loading.set(true);
    this.notFound.set(false);
    this.contractsApi.get(id).subscribe({
      next: (c) => { this.contract.set(c); this.loading.set(false); },
      error: (err) => { this.loading.set(false); this.contract.set(null); this.notFound.set(true); this.act(contractsError(err, 'The contract could not be loaded.')); }
    });
  }
  loadAll(): void {
    this.loading.set(true);
    this.contractsApi.list().subscribe({
      next: (l) => { this.all.set(l); this.loading.set(false); },
      error: (err) => { this.loading.set(false); this.act(contractsError(err, 'Contracts could not be loaded.')); }
    });
  }
  open(id: string) { this.router.navigate([], { relativeTo: this.route, queryParams: { id } }); }
  statusOf(c: ContractDto) { return displayStatus(c); }

  edit() {
    const c = this.contract();
    if (!c) return;
    if (c.status === 'Terminated') { this.act('A terminated contract cannot be changed.'); return; }
    this.cloning.set(false); this.formOpen.set(true);
  }
  clone() { if (this.contract()) { this.cloning.set(true); this.formOpen.set(true); } }
  saved(c: ContractDto) {
    this.formOpen.set(false);
    this.act(`${c.contractNumber} saved.`);
    if (this.cloning()) this.open(c.id); else this.contract.set(c);
  }
  activate() {
    const c = this.contract();
    if (!c) return;
    this.contractsApi.activate(c.id).subscribe({
      next: (x) => { this.contract.set(x); this.act(`${x.contractNumber} activated.`); },
      error: (err) => this.act(contractsError(err, 'The contract could not be activated.'))
    });
  }
  terminated(c: ContractDto) { this.terminating.set(false); this.contract.set(c); this.act(`${c.contractNumber} terminated.`); }

  // ---- Asset financials ----
  openFinancials(a: AssetRef) {
    this.finAsset.set(a); this.fin.set(null); this.finForm.set(null); this.finError.set('');
    this.contractsApi.financials(a.regId).subscribe({
      next: (f) => this.fin.set(f),
      error: (err) => this.finError.set(contractsError(err, 'The asset financials could not be loaded.'))
    });
  }
  closeFinancials() { this.finAsset.set(null); this.fin.set(null); this.finForm.set(null); this.finError.set(''); }
  editFinancials() {
    const f = this.fin();
    this.finForm.set({ legalOwner: f?.legalOwner ?? '', costCenterCode: f?.costCenterCode ?? '', effectiveDate: '', reason: '' });
  }
  /** PUT /api/asset-financials/{assetId}: only changed fields are sent (null keeps, "" clears); the reason is required. */
  saveFinancials() {
    const a = this.finAsset(), f = this.finForm(), cur = this.fin();
    if (!a || !f) return;
    const reason = f.reason.trim();
    if (!reason || reason.length > 500) { this.finError.set('Give the reason (at most 500 characters).'); return; }
    const owner = f.legalOwner.trim(), cc = f.costCenterCode;
    const legalOwner = owner !== (cur?.legalOwner ?? '') ? owner : null;
    const costCenterCode = cc !== (cur?.costCenterCode ?? '') ? cc : null;
    if (legalOwner === null && costCenterCode === null) { this.finError.set('Change the legal owner or the cost center.'); return; }
    this.finSaving.set(true); this.finError.set('');
    this.contractsApi.updateFinancials(a.regId, { legalOwner, costCenterCode, effectiveDate: f.effectiveDate || null, reason }).subscribe({
      next: (saved) => { this.finSaving.set(false); this.fin.set(saved); this.finForm.set(null); this.act(`Financials of ${a.tag} saved.`); },
      error: (err) => { this.finSaving.set(false); this.finError.set(contractsError(err, 'The asset financials could not be saved.')); }
    });
  }
  fieldLabel(field: string) { return field === 'legal_owner' ? 'Legal owner' : field === 'cost_center_code' ? 'Cost center' : field; }
}
