import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DateScopeService } from 'shared-ui';
import { RouterLink } from '@angular/router';
import {
  Armchair, ChartColumn, Check, CircleCheck, CircleX, ClipboardCheck, Clock, Download, Laptop, Layers, LucideAngularModule, LucideIconData,
  Monitor, Phone, Printer, Projector, RotateCcw, Search, Server, Settings, Tablet, TriangleAlert, FolderCheck
} from 'lucide-angular';
import { DonutChart, Kpi, MkKpis, MkPageHead, MkToast, Toast, dateLabel, downloadCsv, num, pct } from '../../../kit';
import { AC_BASE, AC_CRUMB, Aa2Modal, Aa2Pager, isoDateLabel, pageRows } from '../aa2-common';
import {
  ACTIONS, ApprovalStatus, ApprovalTab, AssetKind, CAMPAIGN, CATEGORIES, CLOSED_CAMPAIGNS, ClosedCampaign, ClosureAction, LOCATIONS, VARIANCE_TYPES,
  VarianceRow, VarianceType, buildRows
} from './approval-closure.data';

const KIND_ICONS: Record<AssetKind, LucideIconData> = {
  chair: Armchair, projector: Projector, laptop: Laptop, tablet: Tablet, monitor: Monitor, printer: Printer, server: Server, phone: Phone
};

const VARIANCE_TONES: Record<VarianceType, string> = {
  'Location Mismatch': 'amber', 'Not Found': 'red', 'Condition Variance': 'purple', 'Found (Not in System)': 'purple', 'Quantity Variance': 'blue'
};

const STATUS_TONES: Record<ApprovalStatus, string> = { Pending: 'amber', Approved: 'green', Rework: 'blue', Rejected: 'red' };

type CampaignState = 'Pending Approval' | 'Closed' | 'Rejected';

@Component({
  selector: 'ac-approval-closure',
  standalone: true,
  imports: [FormsModule, RouterLink, LucideAngularModule, MkPageHead, MkKpis, MkToast, DonutChart, Aa2Pager, Aa2Modal],
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../aa2-common.css', './approval-closure.css'],
  templateUrl: './approval-closure.html'
})
export class ApprovalClosurePage {
  private readonly toast = inject(Toast);
  /** Date range chosen in the header (closed campaigns, by closed date) */
  private readonly dateScope = inject(DateScopeService);

  protected readonly crumbs = [AC_CRUMB, { label: 'Asset Audit', link: `${AC_BASE}/asset-audit` }, { label: 'Approval / Closure' }];
  protected readonly icons = { ClipboardCheck, Check, ChartColumn, Download, Settings, Search, Clock, RotateCcw, FolderCheck, CircleCheck, CircleX };
  protected readonly kindIcons = KIND_ICONS;
  protected readonly varianceTypes = VARIANCE_TYPES;
  protected readonly categories = CATEGORIES;
  protected readonly locations = LOCATIONS;
  protected readonly actions = ACTIONS;
  protected readonly campaign = CAMPAIGN;
  protected readonly isoDateLabel = isoDateLabel;
  protected readonly steps = [
    { label: 'Plan & Schedule', link: `${AC_BASE}/asset-audit/audit-campaign` },
    { label: 'Physical Verification', link: `${AC_BASE}/asset-audit/physical-verification` },
    { label: 'Reconciliation', link: `${AC_BASE}/asset-audit/reconciliation` }
  ];

  protected readonly rows = signal<VarianceRow[]>(buildRows());
  protected readonly closed = signal<ClosedCampaign[]>(CLOSED_CAMPAIGNS);
  /** Campaigns closed in the header date range */
  protected readonly closedRows = computed(() => this.dateScope.filter(this.closed(), (c) => c.closedOn));
  protected readonly state = signal<CampaignState>('Pending Approval');

  /* ----- list ----- */
  protected readonly tab = signal<ApprovalTab>('Pending');
  protected readonly search = signal('');
  protected readonly variance = signal('All');
  protected readonly category = signal('All');
  protected readonly location = signal('All');
  protected readonly page = signal(1);
  protected readonly size = signal(5);
  protected readonly checked = signal<Set<string>>(new Set());
  protected readonly selectedId = signal<string | null>(null);

  protected readonly counts = computed(() => {
    const c: Record<ApprovalStatus, number> = { Pending: 0, Approved: 0, Rework: 0, Rejected: 0 };
    for (const r of this.rows()) c[r.status]++;
    return c;
  });

  protected readonly tabs = computed(() => [
    { key: 'Pending' as ApprovalTab, label: `Pending Approvals (${this.counts().Pending})`, icon: Clock },
    { key: 'Approved' as ApprovalTab, label: `Approved (${this.counts().Approved})`, icon: Check },
    { key: 'Rework' as ApprovalTab, label: `Rework (${this.counts().Rework})`, icon: RotateCcw },
    { key: 'closed' as ApprovalTab, label: 'Closed Campaigns', icon: FolderCheck }
  ]);

  protected readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    const tab = this.tab();
    return this.rows().filter((r) =>
      (tab === 'Pending' ? r.status === 'Pending' : tab === 'Approved' ? r.status === 'Approved' : r.status === 'Rework' || r.status === 'Rejected') &&
      (this.variance() === 'All' || r.variance === this.variance()) &&
      (this.category() === 'All' || r.category === this.category()) &&
      (this.location() === 'All' || r.location === this.location()) &&
      (!q || `${r.id} ${r.name} ${r.remark}`.toLowerCase().includes(q))
    );
  });
  protected readonly paged = computed(() => pageRows(this.filtered(), this.page(), this.size()));
  protected readonly offset = computed(() => {
    const last = Math.max(1, Math.ceil(this.filtered().length / this.size()));
    return (Math.min(Math.max(1, this.page()), last) - 1) * this.size();
  });
  protected readonly allChecked = computed(() => this.paged().length > 0 && this.paged().every((r) => this.checked().has(r.id)));
  protected readonly selectedRow = computed(() => this.rows().find((r) => r.id === this.selectedId()) ?? null);

  /* ----- KPIs + closure summary ----- */
  protected readonly kpis = computed<Kpi[]>(() => {
    const c = CAMPAIGN;
    return [
      { label: 'Campaign', value: c.id, icon: ClipboardCheck, tone: 'purple' },
      { label: 'Total Assets', value: num(c.totalAssets), icon: Layers, tone: 'purple' },
      { label: 'Matched', value: num(c.matched), suffix: `(${pct((c.matched / c.totalAssets) * 100)})`, icon: CircleCheck, tone: 'green' },
      { label: 'Variance', value: num(c.variance), suffix: `(${pct((c.variance / c.totalAssets) * 100)})`, icon: TriangleAlert, tone: 'amber' },
      { label: 'Not Found', value: num(c.notFound), suffix: `(${pct((c.notFound / c.totalAssets) * 100)})`, icon: CircleX, tone: 'red' },
      { label: 'Closure Status', value: this.state(), icon: CircleCheck, tone: 'white' }
    ];
  });

  protected readonly summary = computed(() => {
    const c = CAMPAIGN;
    const pending = this.counts().Pending;
    const share = (v: number) => `${num(v)} (${pct((v / c.totalAssets) * 100)})`;
    return [
      { name: 'Matched', value: c.matched, color: '#16a34a', text: share(c.matched) },
      { name: 'Variance (Approved)', value: c.variance, color: '#facc15', text: share(c.variance) },
      { name: 'Not Found (Approved)', value: c.notFound, color: '#ef4444', text: share(c.notFound) },
      { name: 'Pending Approval', value: pending, color: '#b8b8c4', text: share(pending) }
    ];
  });
  protected readonly summarySlices = computed(() => this.summary().map((s) => ({ name: s.name, value: s.value, color: s.color })));

  /* ----- closure form ----- */
  protected readonly closureAction = signal<ClosureAction>('approve');
  protected readonly remarks = signal('Approve the variances and close the audit campaign.');
  protected readonly closureOptions: { key: ClosureAction; label: string; hint: string }[] = [
    { key: 'approve', label: 'Approve & Close', hint: 'Accept variance and close audit' },
    { key: 'rework', label: 'Request Rework', hint: 'Send back for re-verification' },
    { key: 'reject', label: 'Reject', hint: 'Raise for further review' }
  ];
  protected readonly submitLabel = computed(() =>
    ({ approve: 'Approve & Close Campaign', rework: 'Send for Rework', reject: 'Reject Campaign' })[this.closureAction()]
  );

  protected readonly modal = signal<'summary' | 'settings' | 'confirm' | null>(null);
  protected readonly settings = signal({ requireRemarks: false, notifyOwners: true, autoAdjust: true });

  protected tone(v: VarianceType): string {
    return VARIANCE_TONES[v];
  }

  protected statusTone(s: ApprovalStatus): string {
    return STATUS_TONES[s];
  }

  protected setFilter(sig: { set(v: string): void }, value: string): void {
    sig.set(value);
    this.page.set(1);
  }

  protected setTab(t: ApprovalTab): void {
    this.tab.set(t);
    this.page.set(1);
    this.checked.set(new Set());
  }

  protected select(r: VarianceRow): void {
    this.selectedId.set(r.id === this.selectedId() ? null : r.id);
  }

  protected toggleCheck(id: string, on: boolean): void {
    this.checked.update((s) => {
      const n = new Set(s);
      if (on) n.add(id);
      else n.delete(id);
      return n;
    });
  }

  protected clearChecked(): void {
    this.checked.set(new Set());
  }

  protected toggleAll(on: boolean): void {
    this.checked.update((s) => {
      const n = new Set(s);
      for (const r of this.paged()) {
        if (on) n.add(r.id);
        else n.delete(r.id);
      }
      return n;
    });
  }

  protected setAction(r: VarianceRow, action: string): void {
    this.rows.update((rows) => rows.map((x) => (x.id === r.id ? { ...x, action } : x)));
    this.toast.show(`${r.id}: proposed action set to "${action}"`);
  }

  /** Sets the status of the checked rows (or the selected row when nothing is checked) */
  protected setStatusOfChosen(status: ApprovalStatus): number {
    const ids = this.checked().size ? new Set(this.checked()) : new Set(this.selectedId() ? [this.selectedId()!] : []);
    if (!ids.size) return 0;
    this.rows.update((rows) => rows.map((r) => (ids.has(r.id) ? { ...r, status } : r)));
    this.checked.set(new Set());
    return ids.size;
  }

  protected bulk(status: ApprovalStatus): void {
    const n = this.setStatusOfChosen(status);
    this.toast.show(n ? `${n} item${n > 1 ? 's' : ''} marked ${status}` : 'Select one or more items first');
  }

  protected submit(): void {
    if (this.state() !== 'Pending Approval') {
      this.toast.show(`Campaign ${CAMPAIGN.id} is already ${this.state().toLowerCase()}`);
      return;
    }
    if (this.settings().requireRemarks && !this.remarks().trim()) {
      this.toast.show('Remarks are required');
      return;
    }
    switch (this.closureAction()) {
      case 'approve':
        this.modal.set('confirm');
        break;
      case 'rework': {
        const n = this.setStatusOfChosen('Rework');
        this.toast.show(n ? `${n} item${n > 1 ? 's' : ''} sent back for re-verification` : 'Select the items to send for rework');
        break;
      }
      case 'reject':
        this.state.set('Rejected');
        this.toast.show(`Campaign ${CAMPAIGN.id} rejected and raised for further review`);
        break;
    }
  }

  protected closeCampaign(): void {
    this.modal.set(null);
    if (this.state() !== 'Pending Approval') {
      this.toast.show(`Campaign ${CAMPAIGN.id} is already ${this.state().toLowerCase()}`);
      return;
    }
    const pending = this.counts().Pending;
    this.rows.update((rows) => rows.map((r) => (r.status === 'Pending' ? { ...r, status: 'Approved' } : r)));
    this.state.set('Closed');
    const today = new Date();
    const iso = `${today.getFullYear()}-${String(today.getMonth() + 1).padStart(2, '0')}-${String(today.getDate()).padStart(2, '0')}`;
    this.closed.update((list) => [
      { id: CAMPAIGN.id, name: CAMPAIGN.name, period: CAMPAIGN.period, assets: CAMPAIGN.totalAssets, matched: CAMPAIGN.matched, variances: CAMPAIGN.variance + CAMPAIGN.notFound, closedOn: iso, closedBy: 'Demo Admin' },
      ...list
    ]);
    this.checked.set(new Set());
    this.toast.show(`${pending} variances approved – campaign ${CAMPAIGN.id} closed on ${dateLabel()}`);
  }

  protected cancel(): void {
    this.closureAction.set('approve');
    this.remarks.set('');
    this.checked.set(new Set());
    this.toast.show('Closure action cleared');
  }

  protected exportRows(): void {
    downloadCsv(`${CAMPAIGN.id}-variances`, ['Asset ID', 'Asset Name', 'Variance Type', 'Audit Remark', 'Proposed Action', 'Approval Status', 'Category', 'Location'],
      this.rows().map((r) => [r.id, r.name, r.variance, r.remark.replace(/\n/g, ' '), r.action, r.status, r.category, r.location]));
    this.toast.show('Variance list exported');
  }

  protected saveSettings(): void {
    this.modal.set(null);
    this.toast.show('Approval settings saved');
  }

  protected patchSettings(key: 'requireRemarks' | 'notifyOwners' | 'autoAdjust', value: boolean): void {
    this.settings.update((s) => ({ ...s, [key]: value }));
  }
}
