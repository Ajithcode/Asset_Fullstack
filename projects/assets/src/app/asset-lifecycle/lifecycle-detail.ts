import { Component, Input, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router, RouterModule } from '@angular/router';
import {
  LucideAngularModule, Activity, AlertTriangle, ArrowLeft, ArrowRightLeft, CalendarClock, CircleDollarSign, FileText, History, Recycle, RefreshCw,
  ShieldCheck, Wrench, X,
} from 'lucide-angular';
import { AssetRecord, LifecycleStage, TODAY, findAsset, toIsoDate } from 'shared-ui';
import {
  LifecycleEvent, LifecycleRecord, TransitionInput, accumulatedDepreciation, ageYears, conditionOf, disposalChecks, disposalHandoff, disposalProgress,
  disposalRequestsOf, eolState, eventsOf, lifecycleOf, lifecycleVersion, lifeUsed, netBookValue, plannedReplacement, recordTransition, stageColor, stageName,
  stageOf, transitionErrors, allowedNextStages, lifecycleStage, lifecycleStages, RETIREMENT_REASONS, effectiveLife, extensionYears, replacementVariance,
  pendingApprovalOf, submitTransitionApproval,
} from './lifecycle.data';

type Tab = 'overview' | 'timeline' | 'maintenance' | 'refurb' | 'financial' | 'warranty' | 'replacement' | 'disposal' | 'documents' | 'activity';

const TABS: { key: Tab; label: string }[] = [
  { key: 'overview', label: 'Overview' },
  { key: 'timeline', label: 'Lifecycle Timeline' },
  { key: 'maintenance', label: 'Maintenance Summary' },
  { key: 'refurb', label: 'Refurbishment & Life Extensions' },
  { key: 'financial', label: 'Financial Summary' },
  { key: 'warranty', label: 'Warranty & Contracts' },
  { key: 'replacement', label: 'Replacement Planning' },
  { key: 'disposal', label: 'Disposal' },
  { key: 'documents', label: 'Documents' },
  { key: 'activity', label: 'Activity History' },
];

/** One asset's lifecycle (Assets → Asset Lifecycle → View Lifecycle, ?tag=…). */
@Component({
  selector: 'app-lifecycle-detail',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterModule, LucideAngularModule],
  templateUrl: './lifecycle-detail.html',
  styleUrls: ['../asset-location-history/location-history-overview.css', './lifecycle-overview.css', './lifecycle-ext.css'],
})
export class LifecycleDetail {
  @Input({ required: true }) tag = '';

  readonly icons = { Activity, AlertTriangle, ArrowLeft, ArrowRightLeft, CalendarClock, CircleDollarSign, FileText, History, Recycle, RefreshCw, ShieldCheck, Wrench, X };
  readonly tabs = TABS;
  tab: Tab = 'overview';
  private readonly router = inject(Router);
  toast = '';

  get asset(): AssetRecord | undefined {
    return findAsset(this.tag);
  }

  get rec(): LifecycleRecord | undefined {
    lifecycleVersion();
    return lifecycleOf(this.tag);
  }

  get stage(): string {
    lifecycleVersion();
    return stageOf(this.tag);
  }

  get stages(): LifecycleStage[] {
    return lifecycleStages().filter((s) => s.status === 'Active');
  }

  get events(): LifecycleEvent[] {
    lifecycleVersion();
    return eventsOf(this.tag);
  }

  /** Timeline: recorded events plus the planned replacement as a future milestone. */
  get timeline(): (LifecycleEvent & { future?: boolean })[] {
    const r = this.rec;
    const list: (LifecycleEvent & { future?: boolean })[] = [...this.events];
    if (r && (this.stage === 'IN_SERVICE' || this.stage === 'COMMISSIONING')) {
      list.push({ id: -1, tag: this.tag, kind: 'milestone', from: null, to: null, title: 'Planned Replacement', date: plannedReplacement(r), reason: 'Future milestone, subject to assessment and approval', by: '', approvalRef: '', recordedAt: '', future: true });
    }
    return list;
  }

  get age(): number { return this.rec ? ageYears(this.rec) : 0; }
  get used(): number { return this.rec ? lifeUsed(this.rec) : 0; }
  get eol() { return this.rec ? eolState(this.rec, this.stage) : 'na'; }
  get replacement(): string { return this.rec ? plannedReplacement(this.rec) : ''; }
  get nbv(): number { return this.rec ? netBookValue(this.rec, this.stage) : 0; }
  get depreciation(): number { return this.rec ? accumulatedDepreciation(this.rec, this.stage) : 0; }
  get condition(): string { return this.asset ? conditionOf(this.asset) : ''; }
  get disposalStatus() { return disposalProgress(this.tag); }
  get disposals() { return disposalRequestsOf(this.tag); }
  get checks() { return this.asset ? disposalChecks(this.asset) : { blockers: [], warnings: [] }; }

  readonly retirementReasons = RETIREMENT_REASONS;
  readonly dataSources = [
    { code: 'FE', label: 'Frontend Input' },
    { code: 'LM', label: 'Linked Master' },
    { code: 'BE', label: 'Backend Processing' },
    { code: 'FD', label: 'Field Device' },
    { code: 'EXT', label: 'External Integration' },
  ];
  get life(): number { return this.rec ? effectiveLife(this.rec) : 0; }
  get extended(): number { return this.rec ? extensionYears(this.rec) : 0; }
  get variance(): number | null { return this.rec ? replacementVariance(this.rec) : null; }
  get pendingApproval() { lifecycleVersion(); return pendingApprovalOf(this.tag); }
  get refurbCost(): number { return (this.rec?.refurbishments ?? []).reduce((n, r) => n + r.cost, 0); }

  extensionClass(s: string): string {
    return s === 'Approved' ? 'st-green' : s === 'Rejected' ? 'st-red' : 'st-amber';
  }

  seqOf(code: string): number {
    return lifecycleStage(code)?.sequence ?? 0;
  }

  /** Net book value at the end of each year of the useful life (straight line), for the depreciation bars. */
  get depreciationYears(): { year: number; nbv: number; w: number; now: boolean }[] {
    const r = this.rec;
    if (!r) return [];
    const start = new Date(`${r.commissioningDate ?? r.acquisitionDate}T00:00:00`).getFullYear();
    const perYear = (r.cost - r.salvage) / r.usefulLifeYears;
    return Array.from({ length: r.usefulLifeYears + 1 }, (_, i) => {
      const nbv = Math.round(r.cost - perYear * i);
      return { year: start + i, nbv, w: (nbv / r.cost) * 100, now: start + i === TODAY.getFullYear() };
    });
  }

  get maintenanceTotals() {
    const m = this.rec?.maintenance ?? [];
    return { count: m.length, downtime: m.reduce((s, e) => s + e.downtime, 0), cost: m.reduce((s, e) => s + e.cost, 0), major: m.filter((e) => e.type === 'Major Overhaul').length };
  }

  warrantyActive(): boolean {
    return !!this.rec && this.rec.warrantyEnd >= toIsoDate(TODAY);
  }

  stageName = stageName;
  stageColor = stageColor;

  fmtDate(iso: string | null | undefined): string {
    if (!iso) return '—';
    return new Date(`${iso.slice(0, 10)}T00:00:00`).toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' });
  }

  fmtAed(n: number): string {
    return 'INR ' + Math.round(n).toLocaleString('en-US');
  }

  back(): void {
    this.router.navigate(['/assets/lifecycle']);
  }

  // ----- Update Stage -----

  stageOpen = false;
  form: TransitionInput = { to: '', date: '', reason: '', approvalRef: '', fields: {} };
  errors: string[] = [];

  openStage(): void {
    this.form = { to: '', date: toIsoDate(TODAY), reason: '', approvalRef: '', fields: {} };
    this.errors = [];
    this.stageOpen = true;
  }

  get nextStages(): LifecycleStage[] {
    return this.asset ? allowedNextStages(this.stage, this.asset.category) : [];
  }

  isDisposalStage(code: string): boolean {
    return code === 'DISPOSAL_PENDING' || code === 'DISPOSED';
  }

  get target(): LifecycleStage | undefined {
    return this.form.to ? lifecycleStage(this.form.to) : undefined;
  }

  get extraFields(): string[] {
    return (this.target?.mandatoryFields ?? []).filter((f) => !['Effective Date', 'Reason', 'Approval Reference', 'Disposal Reference'].includes(f));
  }

  saveStage(): void {
    const a = this.asset;
    if (!a) return;
    this.errors = transitionErrors(a, this.form);
    if (this.errors.length) return;
    const e = recordTransition(a, this.form);
    this.stageOpen = false;
    this.toast = `${stageName(e.from)} → ${stageName(e.to)} recorded`;
    setTimeout(() => (this.toast = ''), 4000);
  }

  /** Sends a transition that needs approval to the approvals queue (Lifecycle Transition Rules). */
  submitForApproval(): void {
    const a = this.asset;
    if (!a) return;
    this.errors = transitionErrors(a, this.form, true);
    if (this.errors.length) return;
    const req = submitTransitionApproval(a, this.form);
    this.stageOpen = false;
    this.toast = `${req.id} sent for approval (${req.approverRole})`;
    setTimeout(() => (this.toast = ''), 4000);
  }

  // ----- Request Disposal -----

  requestDisposal(): void {
    const a = this.asset;
    if (!a || this.checks.blockers.length) return;
    this.router.navigate(['/assets/disposal/new-disposal'], { queryParams: disposalHandoff(a) });
  }

  disposalClass(s: string): string {
    return s === 'Completed' ? 'st-green' : s === 'Approved' ? 'st-blue' : s === 'Pending' || s === 'Draft' ? 'st-amber' : s === 'Not Started' ? 'st-gray' : 'st-red';
  }
}
