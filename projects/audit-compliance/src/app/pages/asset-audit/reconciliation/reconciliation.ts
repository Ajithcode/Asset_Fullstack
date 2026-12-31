import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  ArrowLeftRight, Check, CircleCheck, CircleCheckBig, CirclePlus, CircleX, ClipboardPenLine, Database, Download, Eye, FileText, Layers,
  LucideAngularModule, LucideIconData, Scale, Search, TriangleAlert, Upload, WandSparkles, X
} from 'lucide-angular';
import { MkCrumbs, MkToast, Toast, downloadCsv, nextId, num, pct } from '../../../kit';
import { AA_CRUMBS, AaKpi, AaKpis, AaPager, AaStatus, HQ_LOCATIONS, KIND_ICONS, aaDateTime, kindOf, aaPageRows } from '../aa1-common';
import { RECON_STATUSES, ReconAction, ReconItem, ReconStatus, SEED_ITEMS, shortLoc } from './reconciliation.data';
import { SiteScopeService, siteOfLocation } from 'shared-ui';
import { AcApi, LIVE, distinct, localDateTime, seg, withDefaults } from '../../../api/ac-api';

type Tab = 'all' | ReconStatus;
interface ReconRow extends Omit<ReconItem, 'key' | 'kind' | 'system' | 'audit'> { id: string; assetType: string | null; system: object | null; audit: { verifiedOn: string | null } | null; }
interface Bulk { done: number; failed: { asset: string; message: string }[]; }

/** An audited asset as the service sends it, for this page */
function itemOf(r: ReconRow): ReconItem {
  const text = { assetId: '', category: '', variance: '–', remarks: '', resolution: null };
  return {
    ...withDefaults(text as unknown as ReconItem, r), key: r.id, kind: kindOf(r.name, r.assetType, r.category),
    system: r.system && withDefaults({ qty: 0, location: '–', condition: '–', status: '–', owner: '–' }, r.system),
    audit: { ...withDefaults({ qty: 0, location: '–', condition: '–', verifiedBy: '–', verifiedOn: '' }, r.audit ?? {}), verifiedOn: localDateTime(r.audit?.verifiedOn) }
  };
}

@Component({
  selector: 'ac-reconciliation',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkCrumbs, MkToast, AaKpis, AaPager, AaStatus],
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../aa1-common.css', './reconciliation.css'],
  templateUrl: './reconciliation.html'
})
export class ReconciliationPage {
  private readonly toast = inject(Toast);
  private readonly api = inject(AcApi);

  protected readonly crumbs = [...AA_CRUMBS, { label: 'Reconciliation' }];
  protected readonly icons = {
    ArrowLeftRight, Check, CircleCheck, CircleCheckBig, CirclePlus, CircleX, ClipboardPenLine, Database, Download, Eye, FileText, Scale, Search,
    TriangleAlert, Upload, WandSparkles, X
  };
  /** Pick lists; with live data, the values the audited assets have */
  protected locations = LIVE ? [] : HQ_LOCATIONS;
  protected categories = LIVE ? [] : ['IT Equipment', 'Furniture', 'Audio Visual', 'Network'];
  protected readonly statuses = RECON_STATUSES;
  protected readonly shortLoc = shortLoc;
  protected readonly dateTime = aaDateTime;
  protected readonly actions: { value: ReconAction; label: string; hint: string }[] = [
    { value: 'Update System', label: 'Update System', hint: '(Use audit record)' },
    { value: 'Create New Asset', label: 'Create New Asset', hint: '(Add to register)' },
    { value: 'Mark as Missing', label: 'Mark as Missing', hint: '(Remove/Dispose)' },
    { value: 'Keep as Is', label: 'Keep as Is', hint: '(No change)' }
  ];

  protected readonly items = signal<ReconItem[]>(structuredClone(SEED_ITEMS));

  private readonly siteScope = inject(SiteScopeService);

  /** Rows of the site chosen in the header site selector. */

  protected readonly scoped = computed(() => this.siteScope.filter(this.items(), (r) => siteOfLocation(r.system?.location)));
  protected readonly tab = signal<Tab>('all');

  /* ----- list ----- */
  protected readonly search = signal('');
  protected readonly location = signal('All');
  protected readonly category = signal('All');
  protected readonly status = signal('All');
  protected readonly page = signal(1);
  protected readonly size = signal(6);
  protected readonly checked = signal<Set<string>>(new Set());

  protected count(s: ReconStatus): number {
    return this.scoped().filter((r) => r.status === s).length;
  }

  protected readonly tabs = computed(() => [
    { key: 'all' as Tab, label: 'Reconciliation', icon: ArrowLeftRight },
    { key: 'Matched' as Tab, label: `Matched (${num(this.count('Matched'))})`, icon: Check },
    { key: 'Variance' as Tab, label: `Variance (${num(this.count('Variance'))})`, icon: TriangleAlert },
    { key: 'Not Found' as Tab, label: `Not Found (${num(this.count('Not Found'))})`, icon: CircleX },
    { key: 'Found (Not in System)' as Tab, label: `Found (${num(this.count('Found (Not in System)'))})`, icon: CirclePlus }
  ]);

  protected readonly kpis = computed<AaKpi[]>(() => {
    const total = this.scoped().length;
    const share = (n: number) => `(${pct((n / (total || 1)) * 100)})`;
    const k = (s: ReconStatus) => this.count(s);
    return [
      { label: 'Total Audited Assets', value: num(total), icon: Layers, tone: 'purple' },
      { label: 'Matched', value: num(k('Matched')), suffix: share(k('Matched')), icon: CircleCheck, tone: 'green' },
      { label: 'Variance', value: num(k('Variance')), suffix: share(k('Variance')), icon: TriangleAlert, tone: 'amber' },
      { label: 'Not Found (in System)', value: num(k('Not Found')), suffix: share(k('Not Found')), icon: CircleX, tone: 'red' },
      { label: 'Found (Not in System)', value: num(k('Found (Not in System)')), suffix: share(k('Found (Not in System)')), icon: CirclePlus, tone: 'purple' }
    ];
  });

  protected readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    const tab = this.tab();
    const st = this.status();
    return this.scoped().filter((r) =>
      (tab === 'all' || r.status === tab) &&
      (this.location() === 'All' || r.audit.location === this.location() || r.system?.location === this.location()) &&
      (this.category() === 'All' || r.category === this.category()) &&
      (st === 'All' || (st === 'Reconciled' ? !!r.resolution : st === 'Pending' ? !r.resolution && r.status !== 'Matched' : r.status === st)) &&
      (!q || `${r.assetId} ${r.name} ${r.key}`.toLowerCase().includes(q))
    );
  });
  protected readonly paged = computed(() => aaPageRows(this.filtered(), this.page(), this.size()));
  protected readonly pageStart = computed(() => (Math.min(this.page(), Math.max(1, Math.ceil(this.filtered().length / this.size()))) - 1) * this.size());
  protected readonly allChecked = computed(() => this.paged().length > 0 && this.paged().every((r) => this.checked().has(r.key)));

  /* ----- detail ----- */
  protected readonly selectedKey = signal<string | null>(LIVE ? null : 'R-0003');
  protected readonly selected = computed(() => this.scoped().find((r) => r.key === this.selectedKey()) ?? null);
  protected action: ReconAction = 'Update System';
  protected remarks = '';

  /* ----- live data: the audited assets of every open campaign ----- */
  private async reload(): Promise<void> {
    const items = (await this.api.all<ReconRow>('asset-audit/reconciliation')).map(itemOf);
    this.locations = distinct(items.flatMap((r) => [r.system?.location, r.audit.location]).filter((l) => l !== '–'));
    this.categories = distinct(items.map((r) => r.category));
    this.items.set(items);
  }

  constructor() {
    if (LIVE) void this.api.read(() => this.reload());
    effect(() => {
      const r = this.selected();
      untracked(() => {
        this.action = r ? r.resolution ?? this.defaultAction(r) : 'Keep as Is';
        this.remarks = r?.remarks ?? '';
      });
    });
  }

  private defaultAction(r: ReconItem): ReconAction {
    switch (r.status) {
      case 'Variance': return 'Update System';
      case 'Not Found': return 'Mark as Missing';
      case 'Found (Not in System)': return 'Create New Asset';
      default: return 'Keep as Is';
    }
  }

  /** Actions that make sense for the item (e.g. nothing to update when the asset is not in the register) */
  protected allowed(r: ReconItem, a: ReconAction): boolean {
    if (a === 'Update System') return !!r.system && r.status !== 'Not Found';
    if (a === 'Create New Asset') return !r.system;
    if (a === 'Mark as Missing') return !!r.system;
    return true;
  }

  protected iconOf(r: ReconItem): LucideIconData {
    return KIND_ICONS[r.kind];
  }

  protected varianceText(r: ReconItem): string {
    if (r.status === 'Matched') return 'No variance – records match';
    if (r.status === 'Not Found') return 'Asset not found during physical audit';
    if (r.status === 'Found (Not in System)') return 'Asset not in the asset register';
    return r.variance;
  }

  protected setTab(t: Tab): void {
    this.tab.set(t);
    if (t !== 'all' && (RECON_STATUSES as string[]).includes(this.status())) this.status.set('All');
    this.page.set(1);
  }

  protected toggleCheck(key: string): void {
    const s = new Set(this.checked());
    if (s.has(key)) s.delete(key); else s.add(key);
    this.checked.set(s);
  }

  protected toggleAll(): void {
    const s = new Set(this.checked());
    const all = this.allChecked();
    this.paged().forEach((r) => (all ? s.delete(r.key) : s.add(r.key)));
    this.checked.set(s);
  }

  protected clearChecked(): void {
    this.checked.set(new Set());
  }

  /** Applies a reconciliation action to one item */
  private apply(r: ReconItem, action: ReconAction, remarks: string, ids: string[]): ReconItem {
    const base = { ...r, resolution: action, remarks };
    switch (action) {
      case 'Update System':
        return r.system ? { ...base, system: { ...r.system, qty: r.audit.qty, location: r.audit.location, condition: r.audit.condition } } : base;
      case 'Create New Asset': {
        const id = nextId(ids, 'A-', 6);
        ids.push(id);
        return { ...base, assetId: id, system: { qty: r.audit.qty, location: r.audit.location, condition: r.audit.condition, status: 'In Use', owner: 'Unassigned' } };
      }
      case 'Mark as Missing':
        return r.system ? { ...base, system: { ...r.system, qty: 0, status: 'Missing' } } : base;
      default:
        return base;
    }
  }

  protected reconcile(): void {
    const r = this.selected();
    if (!r) return;
    if (!this.allowed(r, this.action)) {
      this.toast.show(`"${this.action}" does not apply to this record`);
      return;
    }
    if (LIVE) {
      const action = this.action;
      void this.api.run(async () => {
        const saved = await this.api.post<ReconRow & { registerMessage: string | null }>(`asset-audit/reconciliation/${seg(r.key)}/resolve`, { action, remarks: this.remarks.trim() });
        const item = itemOf(saved);
        this.items.update((rows) => rows.map((x) => (x.key === r.key ? item : x)));
        const done = action === 'Keep as Is' ? 'kept as it is' : `${action} – asset register updated`;
        return `${item.assetId || item.name}: ${saved.registerMessage ?? done}`;
      });
      return;
    }
    const ids = this.scoped().map((x) => x.assetId).filter(Boolean);
    const updated = this.apply(r, this.action, this.remarks.trim(), ids);
    this.items.update((rows) => rows.map((x) => (x.key === r.key ? updated : x)));
    this.toast.show(`${updated.assetId || updated.name}: ${this.action} – asset register updated`);
  }

  protected cancel(): void {
    this.selectedKey.set(null);
  }

  /* ----- header actions ----- */
  protected autoReconcile(): void {
    if (LIVE) {
      void this.api.run(async () => {
        const { done, failed } = await this.api.post<Bulk>('asset-audit/reconciliation/auto');
        await this.reload();
        const refused = failed.length ? `, ${failed.length} refused: ${failed[0]!.message}` : '';
        return done || failed.length ? `Auto-reconciled ${done} location variance${done === 1 ? '' : 's'}${refused}` : 'Nothing left to auto-reconcile';
      });
      return;
    }
    const ids = this.scoped().map((x) => x.assetId).filter(Boolean);
    let n = 0;
    this.items.update((rows) => rows.map((r) => {
      if (r.status === 'Variance' && !r.resolution && r.variance === 'Location Mismatch') {
        n++;
        return this.apply(r, 'Update System', 'Auto-reconciled: location updated from audit record.', ids);
      }
      return r;
    }));
    this.toast.show(n ? `Auto-reconciled ${n} location variance${n === 1 ? '' : 's'}` : 'Nothing left to auto-reconcile');
  }

  protected importAudit(input: HTMLInputElement): void {
    const file = input.files?.[0];
    if (LIVE) {
      input.value = '';
      if (!file) return;
      void this.api.run(async () => {
        const r = await this.api.sendFile<{ updated: number; created: number; failed: number; errors: { row: number; message: string }[] }>('asset-audit/reconciliation/import', file);
        await this.reload();
        const refused = r.failed ? `, ${r.failed} refused (row ${r.errors[0]!.row}: ${r.errors[0]!.message})` : '';
        return `${file.name} imported – ${r.updated} updated, ${r.created} new${refused}`;
      });
      return;
    }
    if (file) this.toast.show(`${file.name} imported – no new audit records found`);
    input.value = '';
  }

  protected exportCsv(): void {
    const picked = this.checked();
    const rows = picked.size ? this.scoped().filter((r) => picked.has(r.key)) : this.filtered();
    if (LIVE) {
      void this.api.run(async () => {
        await this.api.exportRows('asset-audit/reconciliation/export', 'reconciliation.csv', rows.map((r) => r.key));
        return `Exported ${num(rows.length)} record${rows.length === 1 ? '' : 's'}`;
      });
      return;
    }
    downloadCsv('reconciliation', ['Asset ID', 'Asset Name', 'Category', 'System Qty', 'System Location', 'Audit Qty', 'Audit Location', 'Status', 'Variance', 'Resolution', 'Remarks'],
      rows.map((r) => [r.assetId || '–', r.name, r.category, r.system?.qty ?? '', r.system?.location ?? '', r.audit.qty, r.audit.location, r.status, r.variance, r.resolution ?? 'Pending', r.remarks]));
    this.toast.show(`Exported ${num(rows.length)} record${rows.length === 1 ? '' : 's'}`);
  }

  protected auditReport(): void {
    if (LIVE) {
      void this.api.run(async () => {
        await this.api.download('asset-audit/reconciliation/report', 'asset-audit-report.csv');
        return 'Audit report downloaded';
      });
      return;
    }
    const rows = this.scoped();
    const total = rows.length;
    const line = (label: string, n: number): (string | number)[] => [label, n, pct((n / (total || 1)) * 100)];
    downloadCsv('asset-audit-report', ['Measure', 'Count', 'Share'], [
      line('Total Audited Assets', total),
      ...RECON_STATUSES.map((s) => line(s, this.count(s))),
      line('Reconciled', rows.filter((r) => r.resolution).length),
      line('Pending Reconciliation', rows.filter((r) => !r.resolution && r.status !== 'Matched').length)
    ]);
    this.toast.show('Audit report downloaded');
  }
}
