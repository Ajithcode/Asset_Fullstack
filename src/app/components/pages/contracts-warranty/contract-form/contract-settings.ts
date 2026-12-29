import { Component, EventEmitter, OnInit, Output, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { LucideAngularModule, X, RefreshCw } from 'lucide-angular';
import { AssetFinancialDto, AssetRef, ContractsApi, CostCenterDto, ErpOutboxItem, ErpStatus, assetIndex, contractsError, fmtDay } from '../contracts.api';

type Tab = 'costCenters' | 'erp';
interface CcForm { code: string; name: string; company: string; isActive: boolean; }

/**
 * Contracts settings, opened from the pages' Settings button (api mode):
 * - Cost Centers: GET /api/cost-centers, POST, PUT /{code} (manual ones only; ERP ones are read only), POST /sync,
 *   and the assets booked to a cost center (GET /api/asset-financials?costCenter=).
 * - ERP Sync: GET /api/erp/status, GET /api/erp/outbox (?status), POST /api/erp/outbox/{id}/retry for failed events.
 */
@Component({
  selector: 'app-contract-settings',
  standalone: true,
  imports: [FormsModule, LucideAngularModule],
  templateUrl: './contract-settings.html',
  styleUrls: ['./contract-form.css']
})
export class ContractSettings implements OnInit {
  private readonly api = inject(ContractsApi);
  @Output() closed = new EventEmitter<void>();
  readonly I = { X, RefreshCw };
  readonly fmt = fmtDay;

  tab = signal<Tab>('costCenters');
  error = signal('');
  note = signal('');
  busy = signal(false);

  costCenters = signal<CostCenterDto[]>([]);
  ccQuery = signal('');
  ccForm = signal<CcForm | null>(null);
  ccEditing = signal<string | null>(null);
  ccErrors = signal<Record<string, string>>({});
  /** Cost center whose assets are listed, and those assets. */
  ccAssetsOf = signal<string | null>(null);
  ccAssets = signal<AssetFinancialDto[]>([]);
  private assetMap = new Map<string, AssetRef>();

  erp = signal<ErpStatus | null>(null);
  outbox = signal<ErpOutboxItem[]>([]);
  outboxStatus = signal('');

  readonly ccFiltered = computed(() => {
    const q = this.ccQuery().trim().toLowerCase();
    return this.costCenters().filter((c) => !q || [c.code, c.name, c.company ?? ''].some((v) => v.toLowerCase().includes(q)));
  });

  ngOnInit(): void {
    this.loadCostCenters();
    this.loadErp();
    this.api.assets().subscribe((l) => (this.assetMap = assetIndex(l)));
  }

  setTab(t: Tab): void { this.tab.set(t); this.error.set(''); this.note.set(''); }
  assetName(id: string): string { const a = this.assetMap.get(id); return a ? `${a.tag} – ${a.name}` : id; }
  ccName(code: string | null): string { return code ? (this.costCenters().find((c) => c.code === code)?.name ?? '') : ''; }

  // ---- Cost centers ----
  loadCostCenters(): void {
    this.api.costCenters().subscribe({ next: (l) => this.costCenters.set(l), error: (e) => this.error.set(contractsError(e, 'Cost centers could not be loaded.')) });
  }
  newCostCenter(): void { this.ccEditing.set(null); this.ccErrors.set({}); this.ccForm.set({ code: '', name: '', company: '', isActive: true }); }
  editCostCenter(c: CostCenterDto): void {
    this.ccErrors.set({});
    this.api.costCenter(c.code).subscribe({
      next: (fresh) => { this.ccEditing.set(fresh.code); this.ccForm.set({ code: fresh.code, name: fresh.name, company: fresh.company ?? '', isActive: fresh.isActive }); },
      error: (e) => this.error.set(contractsError(e))
    });
  }
  saveCostCenter(): void {
    const f = this.ccForm();
    if (!f) return;
    const e: Record<string, string> = {};
    const editing = this.ccEditing();
    if (!editing && (!f.code.trim() || f.code.trim().length > 50)) e['code'] = 'Code is required (at most 50 characters).';
    if (!f.name.trim()) e['name'] = 'Name is required.';
    this.ccErrors.set(e);
    if (Object.keys(e).length) return;
    const body = { name: f.name.trim(), company: f.company.trim() || null, isActive: f.isActive };
    const call = editing ? this.api.updateCostCenter(editing, body) : this.api.createCostCenter({ ...body, code: f.code.trim() });
    this.busy.set(true);
    call.subscribe({
      next: (saved) => { this.busy.set(false); this.ccForm.set(null); this.note.set(`Cost center ${saved.code} saved.`); this.loadCostCenters(); },
      error: (err) => { this.busy.set(false); this.error.set(contractsError(err, 'The cost center could not be saved.')); }
    });
  }
  sync(): void {
    this.busy.set(true);
    this.error.set('');
    this.api.syncCostCenters().subscribe({
      next: () => { this.busy.set(false); this.note.set('Cost centers synced from the ERP.'); this.loadCostCenters(); },
      error: (err) => { this.busy.set(false); this.error.set(contractsError(err, 'The ERP sync failed.')); }
    });
  }
  showAssets(code: string): void {
    if (this.ccAssetsOf() === code) { this.ccAssetsOf.set(null); return; }
    this.ccAssetsOf.set(code);
    this.ccAssets.set([]);
    this.api.financialsByCostCenter(code).subscribe({ next: (l) => this.ccAssets.set(l), error: (e) => this.error.set(contractsError(e)) });
  }

  // ---- ERP ----
  loadErp(): void {
    this.api.erpStatus().subscribe({ next: (s) => this.erp.set(s), error: () => this.erp.set(null) });
    this.loadOutbox();
  }
  loadOutbox(): void {
    this.api.outbox(this.outboxStatus() || undefined).subscribe({ next: (l) => this.outbox.set(l), error: (e) => this.error.set(contractsError(e, 'The ERP outbox could not be loaded.')) });
  }
  setOutboxStatus(s: string): void { this.outboxStatus.set(s); this.loadOutbox(); }
  retry(item: ErpOutboxItem): void {
    this.api.retry(item.id).subscribe({
      next: () => { this.note.set(`${item.eventType} queued again.`); this.loadOutbox(); },
      error: (err) => this.error.set(contractsError(err, 'The event could not be retried.'))
    });
  }
}
