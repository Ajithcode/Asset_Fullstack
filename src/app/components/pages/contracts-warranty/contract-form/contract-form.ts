import { Component, EventEmitter, Input, OnInit, Output, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { LucideAngularModule, X } from 'lucide-angular';
import { AssetRef, ContractDto, ContractsApi, CostCenterDto, SaveContractRequest, SiteRef, contractsError, isoDay } from '../contracts.api';

interface Form {
  contractType: string; direction: string; title: string; counterparty: string; counterpartyReference: string; assetIds: string[];
  legalOwner: string; startDate: string; endDate: string; returnDueDate: string; returnLocation: string; allowedSiteIds: string[];
  costCenterCode: string; value: number | null; currency: string; billingFrequency: string; noticeDays: number | null; terms: string;
  erpReference: string; activate: boolean;
}

const RETURNABLE = ['Lease', 'Rental', 'Loan'];
const BILLING = ['One-time', 'Monthly', 'Quarterly', 'Half-yearly', 'Yearly'];

/**
 * Create / edit an asset contract (POST / PUT /api/asset-contracts). PUT replaces every field, so the form carries the
 * whole record. Checks mirror the API's validation; the server's own message is shown when it still refuses.
 */
@Component({
  selector: 'app-contract-form',
  standalone: true,
  imports: [FormsModule, LucideAngularModule],
  templateUrl: './contract-form.html',
  styleUrls: ['./contract-form.css']
})
export class ContractForm implements OnInit {
  private readonly api = inject(ContractsApi);
  /** The contract to edit; null creates a new one. */
  @Input() contract: ContractDto | null = null;
  /** Clone: prefill from `contract` but create a new record. */
  @Input() clone = false;
  /** Type preset for a new contract (e.g. Warranty on the Warranty page). */
  @Input() defaultType = 'Warranty';
  /** Types offered (default: every type the API accepts). */
  @Input() allowedTypes: string[] | null = null;
  @Output() saved = new EventEmitter<ContractDto>();
  @Output() closed = new EventEmitter<void>();

  readonly X = X;
  readonly billing = BILLING;
  types = signal<string[]>([]);
  directions = signal<string[]>(['In', 'Out']);
  costCenters = signal<CostCenterDto[]>([]);
  assets = signal<AssetRef[]>([]);
  sites = signal<SiteRef[]>([]);
  assetQuery = signal('');
  saving = signal(false);
  error = signal('');
  errors = signal<Record<string, string>>({});
  f!: Form;

  get editing(): boolean { return !!this.contract && !this.clone; }
  get returnable(): boolean { return this.f.direction === 'In' && RETURNABLE.includes(this.f.contractType); }

  readonly assetMatches = computed(() => {
    const q = this.assetQuery().trim().toLowerCase();
    const picked = new Set(this.f?.assetIds ?? []);
    return this.assets().filter((a) => !picked.has(a.regId) && (!q || [a.tag, a.name, a.regId].some((v) => v.toLowerCase().includes(q)))).slice(0, 8);
  });

  ngOnInit(): void {
    const c = this.contract;
    this.f = {
      contractType: c?.contractType ?? this.defaultType, direction: c?.direction ?? 'In', title: c ? (this.clone ? `${c.title} (copy)` : c.title) : '',
      counterparty: c?.counterparty ?? '', counterpartyReference: c?.counterpartyReference ?? '', assetIds: [...(c?.assetIds ?? [])],
      legalOwner: c?.legalOwner ?? '', startDate: isoDay(c?.startDate), endDate: isoDay(c?.endDate), returnDueDate: isoDay(c?.returnDueDate),
      returnLocation: c?.returnLocation ?? '', allowedSiteIds: [...(c?.allowedSiteIds ?? [])], costCenterCode: c?.costCenterCode ?? '',
      value: c?.value ?? null, currency: c?.currency ?? 'INR', billingFrequency: c?.billingFrequency ?? '', noticeDays: c?.noticeDays ?? null,
      terms: c?.terms ?? '', erpReference: c?.erpReference ?? '', activate: false
    };
    this.api.options().subscribe({
      next: (o) => {
        this.types.set(this.allowedTypes ? o.types.filter((t) => this.allowedTypes!.includes(t)) : o.types);
        if (o.directions?.length) this.directions.set(o.directions);
      },
      error: () => this.types.set(this.allowedTypes ?? [this.f.contractType])
    });
    this.api.costCenters(true).subscribe({ next: (l) => this.costCenters.set(l), error: () => this.costCenters.set([]) });
    this.api.assets().subscribe((l) => this.assets.set(l));
    this.api.sites().subscribe((l) => this.sites.set(l));
  }

  assetLabel(id: string): string {
    const a = this.assets().find((x) => x.regId === id || x.id === id || x.tag === id);
    return a ? `${a.tag} – ${a.name}` : id;
  }
  addAsset(a: AssetRef): void { this.f.assetIds = [...this.f.assetIds, a.regId]; this.assetQuery.set(''); }
  removeAsset(id: string): void { this.f.assetIds = this.f.assetIds.filter((x) => x !== id); }
  toggleSite(id: string): void {
    this.f.allowedSiteIds = this.f.allowedSiteIds.includes(id) ? this.f.allowedSiteIds.filter((x) => x !== id) : [...this.f.allowedSiteIds, id];
  }
  siteName(id: string): string { return this.sites().find((s) => s.id === id)?.name ?? id; }
  siteKnown(id: string): boolean { return this.sites().some((s) => s.id === id); }

  private validate(): boolean {
    const e: Record<string, string> = {};
    const f = this.f;
    if (!f.contractType) e['contractType'] = 'Choose the contract type.';
    if (!f.title.trim()) e['title'] = 'Title is required.';
    if (!f.counterparty.trim()) e['counterparty'] = 'Counterparty is required.';
    if (!f.startDate) e['startDate'] = 'Start date is required.';
    if (f.endDate && f.startDate && f.endDate < f.startDate) e['endDate'] = 'End date cannot be before the start date.';
    if (f.returnDueDate && f.startDate && f.returnDueDate < f.startDate) e['returnDueDate'] = 'Return date cannot be before the start date.';
    if (f.value !== null && f.value < 0) e['value'] = 'Value cannot be negative.';
    if (f.noticeDays !== null && (f.noticeDays < 0 || !Number.isInteger(f.noticeDays))) e['noticeDays'] = 'Notice days must be a whole number.';
    if (!f.assetIds.length) e['assetIds'] = 'Select at least one asset.';
    this.errors.set(e);
    return Object.keys(e).length === 0;
  }

  save(): void {
    if (!this.validate()) return;
    const f = this.f;
    const t = (v: string) => (v.trim() ? v.trim() : null);
    const body: SaveContractRequest = {
      contractType: f.contractType, direction: f.direction, title: f.title.trim(), counterparty: f.counterparty.trim(),
      counterpartyReference: t(f.counterpartyReference), assetIds: f.assetIds, legalOwner: t(f.legalOwner), startDate: f.startDate,
      endDate: f.endDate || null, returnDueDate: this.returnable ? f.returnDueDate || null : this.contract?.returnDueDate ? isoDay(this.contract.returnDueDate) : null,
      returnLocation: this.returnable ? t(f.returnLocation) : (this.contract?.returnLocation ?? null), allowedSiteIds: f.allowedSiteIds,
      costCenterCode: f.costCenterCode || null, value: f.value, currency: t(f.currency), billingFrequency: t(f.billingFrequency),
      noticeDays: f.noticeDays, terms: t(f.terms), erpReference: t(f.erpReference)
    };
    if (!this.editing) body.activate = f.activate;
    this.saving.set(true);
    this.error.set('');
    const call = this.editing ? this.api.update(this.contract!.id, body) : this.api.create(body);
    call.subscribe({
      next: (saved) => { this.saving.set(false); this.saved.emit(saved); },
      error: (err) => { this.saving.set(false); this.error.set(contractsError(err, 'The contract could not be saved.')); }
    });
  }
}
