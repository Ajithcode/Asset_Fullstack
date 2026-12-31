import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DateScopeService } from 'shared-ui';
import { RouterLink } from '@angular/router';
import {
  Armchair, Box, ChartColumn, Check, CircleCheck, CircleX, ClipboardCheck, Clock, Download, Laptop, Layers, LucideAngularModule, LucideIconData,
  Monitor, Phone, Printer, Projector, RotateCcw, Search, Server, Settings, Tablet, TriangleAlert, FolderCheck
} from 'lucide-angular';
import { DonutChart, Kpi, MkKpis, MkPageHead, MkToast, Toast, dateLabel, downloadCsv, num, pct } from '../../../kit';
import { AC_BASE, AC_CRUMB, Aa2Modal, Aa2Pager, isoDateLabel, pageRows } from '../aa2-common';
import {
  ACTIONS, ApprovalStatus, ApprovalTab, AssetKind, CAMPAIGN, CATEGORIES, CLOSED_CAMPAIGNS, ClosedCampaign, ClosureAction, LOCATIONS, VARIANCE_TYPES,
  VarianceRow, VarianceType, buildRows
} from './approval-closure.data';
import { ActivatedRoute } from '@angular/router';
import { AcApi, LIVE, distinct, fill, localDay, seg, withDefaults } from '../../../api/ac-api';
import { kindOf } from '../aa1-common';

const KIND_ICONS: Record<AssetKind, LucideIconData> = {
  chair: Armchair, projector: Projector, laptop: Laptop, tablet: Tablet, monitor: Monitor, printer: Printer, server: Server, phone: Phone, asset: Box
};

/** This screen has pictures for some kinds of assets only */
function iconOf(kind: string): AssetKind {
  return kind in KIND_ICONS ? (kind as AssetKind) : 'asset';
}

const VARIANCE_TONES: Record<VarianceType, string> = {
  'Location Mismatch': 'amber', 'Not Found': 'red', 'Condition Variance': 'purple', 'Found (Not in System)': 'purple', 'Quantity Variance': 'blue', 'Details Variance': 'amber'
};

const STATUS_TONES: Record<ApprovalStatus, string> = { Pending: 'amber', Approved: 'green', Rework: 'blue', Rejected: 'red' };

type CampaignState = 'Pending Approval' | 'Closed' | 'Rejected';

const NO_CAMPAIGN: typeof CAMPAIGN = {
  id: '–', name: 'No campaign to approve', type: '–', period: '–', preparedBy: '–', approvers: '–', totalAssets: 0, matched: 0, variance: 0, notFound: 0
};

interface Card extends Omit<typeof CAMPAIGN, 'period'> { start: string; end: string; state: string; }
interface Item extends Omit<VarianceRow, 'kind'> { assetId: string; assetType: string | null; }
interface Bulk { done: number; failed: { asset: string; message: string }[]; }

function refused(r: Bulk | null): string {
  return r?.failed.length ? ` – ${r.failed.length} refused: ${r.failed[0]!.message}` : '';
}

@Component({
  selector: 'ac-approval-closure',
  standalone: true,
  imports: [FormsModule, RouterLink, LucideAngularModule, MkPageHead, MkKpis, MkToast, DonutChart, Aa2Pager, Aa2Modal],
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../aa2-common.css', './approval-closure.css'],
  templateUrl: './approval-closure.html'
})
export class ApprovalClosurePage {
  private readonly toast = inject(Toast);
  private readonly api = inject(AcApi);
  private readonly route = inject(ActivatedRoute);
  /** Date range chosen in the header (closed campaigns, by closed date) */
  private readonly dateScope = inject(DateScopeService);

  protected readonly crumbs = [AC_CRUMB, { label: 'Asset Audit', link: `${AC_BASE}/asset-audit` }, { label: 'Approval / Closure' }];
  protected readonly icons = { ClipboardCheck, Check, ChartColumn, Download, Settings, Search, Clock, RotateCcw, FolderCheck, CircleCheck, CircleX };
  protected readonly kindIcons = KIND_ICONS;
  protected readonly varianceTypes = VARIANCE_TYPES;
  protected readonly categories = CATEGORIES;
  protected readonly locations = LOCATIONS;
  protected readonly actions = ACTIONS;
  /** The campaign up for approval */
  private readonly current = signal(LIVE ? NO_CAMPAIGN : CAMPAIGN);
  protected get campaign(): typeof CAMPAIGN {
    return this.current();
  }
  protected readonly isoDateLabel = isoDateLabel;
  protected readonly steps = [
    { label: 'Plan & Schedule', link: `${AC_BASE}/asset-audit/audit-campaign` },
    { label: 'Physical Verification', link: `${AC_BASE}/asset-audit/physical-verification` },
    { label: 'Reconciliation', link: `${AC_BASE}/asset-audit/reconciliation` }
  ];

  protected readonly rows = signal<VarianceRow[]>(LIVE ? [] : buildRows());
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
    const c = this.campaign;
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
    const c = this.campaign;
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
  protected readonly remarks = signal(LIVE ? '' : 'Approve the variances and close the audit campaign.');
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

  /* ----- live data ----- */
  constructor() {
    if (!LIVE) return;
    void this.api.read(async () => Object.assign(ACTIONS, await this.api.get<Partial<typeof ACTIONS>>('asset-audit/approvals/actions')));
    void this.api.read(async () => this.settings.set(await this.api.get('asset-audit/settings')));
    void this.api.read(() => this.reload());
  }

  /** The campaign named in the address (?campaign=…), else the one completed first that waits for approval */
  private async reload(): Promise<void> {
    const [cards, closed] = await Promise.all([this.api.get<Card[]>('asset-audit/approvals'), this.api.get<(ClosedCampaign & { start: string; end: string })[]>('asset-audit/approvals/closed')]);
    this.closed.set(closed.map((c) => ({ ...withDefaults({ assets: 0, matched: 0, variances: 0, closedBy: '' } as ClosedCampaign, c), period: `${isoDateLabel(c.start)} – ${isoDateLabel(c.end)}`, closedOn: localDay(c.closedOn) })));
    const wanted = this.route.snapshot.queryParamMap.get('campaign');
    const card = cards.find((c) => c.id === wanted) ?? cards.find((c) => c.state === 'Pending Approval') ?? cards[0];
    const rows = card ? await this.api.all<Item>(`asset-audit/approvals/${seg(card.id)}/items`) : [];
    if (card) this.show(card);
    else {
      this.current.set(NO_CAMPAIGN);
      this.state.set('Pending Approval');
    }
    this.rows.set(rows.map((r) => ({ ...withDefaults({ category: '', location: '' } as VarianceRow, r), id: r.assetId, kind: iconOf(kindOf(r.name, r.assetType, r.category)) })));
    fill(CATEGORIES, distinct(rows.map((r) => r.category)));
    fill(LOCATIONS, distinct(rows.map((r) => r.location)));
  }

  private show(card: Card): void {
    this.current.set({ ...withDefaults(NO_CAMPAIGN, card), period: `${isoDateLabel(card.start)} – ${isoDateLabel(card.end)}` });
    this.state.set(card.state === 'Closed' || card.state === 'Rejected' ? card.state : 'Pending Approval');
  }

  /** Sends a decision on the checked rows, or the selected one when nothing is checked */
  private decide(status: ApprovalStatus, done: (n: number) => string, none: string): void {
    const ids = this.checked().size ? [...this.checked()] : this.selectedId() ? [this.selectedId()!] : [];
    if (!ids.length) return this.toast.show(none);
    void this.api.run(async () => {
      const result = await this.api.post<Bulk>(`asset-audit/approvals/${seg(this.campaign.id)}/items/decision`, { ids, status, remarks: this.remarks().trim() });
      this.checked.set(new Set());
      await this.reload();
      return done(result.done) + refused(result);
    });
  }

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
    if (LIVE) {
      const put = (value: string) => this.rows.update((rows) => rows.map((x) => (x.id === r.id ? { ...x, action: value } : x)));
      put(action);
      void this.api.run(async () => {
        await this.api.put(`asset-audit/approvals/${seg(this.campaign.id)}/items/${seg(r.id)}/action`, { action });
        return `${r.id}: proposed action set to "${action}"`;
      }).then((ok) => ok || put(r.action));
      return;
    }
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
    if (LIVE) return this.decide(status, (n) => `${n} item${n === 1 ? '' : 's'} marked ${status}`, 'Select one or more items first');
    const n = this.setStatusOfChosen(status);
    this.toast.show(n ? `${n} item${n > 1 ? 's' : ''} marked ${status}` : 'Select one or more items first');
  }

  protected submit(): void {
    if (LIVE && this.current() === NO_CAMPAIGN) return this.toast.show('There is no completed campaign to approve');
    if (this.state() !== 'Pending Approval') {
      this.toast.show(`Campaign ${this.campaign.id} is already ${this.state().toLowerCase()}`);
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
        if (LIVE) return this.decide('Rework', (n) => `${n} item${n === 1 ? '' : 's'} sent back for re-verification`, 'Select the items to send for rework');
        const n = this.setStatusOfChosen('Rework');
        this.toast.show(n ? `${n} item${n > 1 ? 's' : ''} sent back for re-verification` : 'Select the items to send for rework');
        break;
      }
      case 'reject':
        if (LIVE) {
          const id = this.campaign.id;
          void this.api.run(async () => {
            this.show(await this.api.post<Card>(`asset-audit/approvals/${seg(id)}/reject`, { remarks: this.remarks().trim() }));
            return `Campaign ${id} rejected and raised for further review`;
          });
          return;
        }
        this.state.set('Rejected');
        this.toast.show(`Campaign ${this.campaign.id} rejected and raised for further review`);
        break;
    }
  }

  protected closeCampaign(): void {
    this.modal.set(null);
    if (this.state() !== 'Pending Approval') {
      this.toast.show(`Campaign ${this.campaign.id} is already ${this.state().toLowerCase()}`);
      return;
    }
    const pending = this.counts().Pending;
    if (LIVE) {
      const id = this.campaign.id;
      void this.api.run(async () => {
        const result = await this.api.post<{ register: Bulk | null }>(`asset-audit/approvals/${seg(id)}/approve`, { remarks: this.remarks().trim() });
        this.checked.set(new Set());
        this.remarks.set('');
        await this.reload();
        const register = result.register?.failed.length ? `; asset register${refused(result.register)}` : '';
        return `${pending} variances approved – campaign ${id} closed on ${dateLabel()}${register}`;
      });
      return;
    }
    this.rows.update((rows) => rows.map((r) => (r.status === 'Pending' ? { ...r, status: 'Approved' } : r)));
    this.state.set('Closed');
    const today = new Date();
    const iso = `${today.getFullYear()}-${String(today.getMonth() + 1).padStart(2, '0')}-${String(today.getDate()).padStart(2, '0')}`;
    this.closed.update((list) => [
      { id: this.campaign.id, name: this.campaign.name, period: this.campaign.period, assets: this.campaign.totalAssets, matched: this.campaign.matched, variances: this.campaign.variance + this.campaign.notFound, closedOn: iso, closedBy: 'Demo Admin' },
      ...list
    ]);
    this.checked.set(new Set());
    this.toast.show(`${pending} variances approved – campaign ${this.campaign.id} closed on ${dateLabel()}`);
  }

  protected cancel(): void {
    this.closureAction.set('approve');
    this.remarks.set('');
    this.checked.set(new Set());
    this.toast.show('Closure action cleared');
  }

  protected exportRows(): void {
    if (LIVE) {
      const id = this.campaign.id;
      if (this.current() === NO_CAMPAIGN) return this.toast.show('There is no campaign to export');
      void this.api.run(async () => {
        await this.api.download(`asset-audit/approvals/${seg(id)}/export`, `${id}-variances.csv`);
        return 'Variance list exported';
      });
      return;
    }
    downloadCsv(`${this.campaign.id}-variances`, ['Asset ID', 'Asset Name', 'Variance Type', 'Audit Remark', 'Proposed Action', 'Approval Status', 'Category', 'Location'],
      this.rows().map((r) => [r.id, r.name, r.variance, r.remark.replace(/\n/g, ' '), r.action, r.status, r.category, r.location]));
    this.toast.show('Variance list exported');
  }

  protected saveSettings(): void {
    if (LIVE) {
      const { requireRemarks, notifyOwners, autoAdjust } = this.settings();
      void this.api.run(async () => {
        await this.api.put('asset-audit/settings', { requireRemarks, notifyOwners, autoAdjust });
        this.modal.set(null);
        return 'Approval settings saved';
      });
      return;
    }
    this.modal.set(null);
    this.toast.show('Approval settings saved');
  }

  protected patchSettings(key: 'requireRemarks' | 'notifyOwners' | 'autoAdjust', value: boolean): void {
    this.settings.update((s) => ({ ...s, [key]: value }));
  }
}
