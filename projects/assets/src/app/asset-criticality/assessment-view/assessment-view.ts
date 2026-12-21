import { Component, DestroyRef, OnDestroy, inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterModule } from '@angular/router';
import { LucideAngularModule, ArrowRight, Ban, CircleCheck, CircleX, Clock, Pencil, RefreshCw, ShieldAlert, TriangleAlert } from 'lucide-angular';
import { AuthService, CRITICALITY_LEVEL_COLORS, CriticalityLevelName, bandRange } from 'shared-ui';
import { CriticalityActor, CriticalityApiService, CriticalityAssessment, statusText } from '../criticality-api.service';
import { CriticalityReviewPanel } from '../criticality-review-panel/criticality-review-panel';

/**
 * Assets › Asset Criticality › Assessment (read-only record with its approval workflow).
 * Approvers approve or reject the pending step here; the last approval publishes the criticality to the asset.
 */
@Component({
  selector: 'app-criticality-assessment-view',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterModule, LucideAngularModule, CriticalityReviewPanel],
  templateUrl: './assessment-view.html',
  styleUrls: [
    '../../asset-status-condition/asset-status-condition.css',
    '../../asset-status-condition/asset-status-condition-panels.css',
    '../landing/criticality-landing.css',
    '../assessment-form/assessment-form.css',
    './assessment-view.css',
  ],
})
export class CriticalityAssessmentView implements OnDestroy {
  readonly icons = { ArrowRight, Ban, CircleCheck, CircleX, Clock, Pencil, RefreshCw, ShieldAlert, TriangleAlert };

  private readonly api = inject(CriticalityApiService);
  private readonly router = inject(Router);
  readonly actor: CriticalityActor;

  id = '';
  a: CriticalityAssessment | null = null;
  current: CriticalityAssessment | null = null;
  comments = '';
  errors: string[] = [];
  confirmCancel = false;
  toast = '';
  private toastTimer?: ReturnType<typeof setTimeout>;

  constructor() {
    const user = inject(AuthService).getUser();
    this.actor = { name: user?.userName || 'Demo Admin', role: user?.roleName || 'Administrator' };
    const nav = this.router.getCurrentNavigation()?.extras.state as { toast?: string } | undefined;
    if (nav?.toast) this.showToast(nav.toast);
    inject(ActivatedRoute)
      .paramMap.pipe(takeUntilDestroyed(inject(DestroyRef)))
      .subscribe((p) => {
        this.id = p.get('id') ?? '';
        this.load();
      });
  }

  ngOnDestroy(): void {
    clearTimeout(this.toastTimer);
  }

  load(): void {
    this.a = this.api.assessment(this.id);
    this.current = this.a ? this.api.currentFor(this.a.assetTag) : null;
    this.errors = [];
    this.comments = '';
  }

  get isCurrent(): boolean {
    return !!this.a && this.current?.id === this.a.id;
  }

  get blocker(): string | null {
    return this.a ? this.api.decisionBlocker(this.a, this.actor) : null;
  }

  get canDecide(): boolean {
    return !!this.a && (this.a.status === 'PendingApproval' || this.a.status === 'Submitted');
  }

  get pendingStep() {
    return this.a?.steps.find((s) => s.decision === 'Pending') ?? null;
  }

  get canEdit(): boolean {
    return this.a?.status === 'Draft';
  }

  get canCancel(): boolean {
    return !!this.a && ['Draft', 'Submitted', 'PendingApproval'].includes(this.a.status);
  }

  /** A newer approved assessment exists than the one this was based on. */
  get superseded(): boolean {
    return !!this.a && this.canDecide && (this.current?.id ?? null) !== this.a.baseAssessmentId;
  }

  approve(): void {
    if (!this.a) return;
    this.handle(this.api.approve(this.a.id, this.a.revision, this.actor, this.comments));
  }

  reject(): void {
    if (!this.a) return;
    this.handle(this.api.reject(this.a.id, this.a.revision, this.actor, this.comments));
  }

  cancelAssessment(): void {
    if (!this.a) return;
    this.confirmCancel = false;
    this.handle(this.api.cancel(this.a.id, this.actor));
  }

  edit(): void {
    if (this.a) this.router.navigate(['/assets/criticality/new'], { queryParams: { id: this.a.id } });
  }

  reassess(fromRejected: boolean): void {
    if (!this.a) return;
    this.router.navigate(['/assets/criticality/new'], { queryParams: fromRejected ? { id: this.a.id } : { asset: this.a.assetTag } });
  }

  private handle(res: { ok: boolean; errors: string[]; message?: string }): void {
    if (!res.ok) {
      this.errors = res.errors;
      return;
    }
    this.load();
    this.showToast(res.message ?? 'Saved.');
  }

  levelColor(level: string | null | undefined): string {
    return (level && CRITICALITY_LEVEL_COLORS[level as CriticalityLevelName]) || '#9ca3af';
  }

  bandText(a: CriticalityAssessment, level: CriticalityLevelName): string {
    const b = a.bands.find((x) => x.level === level);
    return b ? bandRange(b, a.bands) : '';
  }

  statusLabel(s: CriticalityAssessment['status']): string {
    return statusText(s);
  }

  statusTone(status: string): string {
    switch (status) {
      case 'Approved': return 'tone-ok';
      case 'Rejected': return 'tone-bad';
      case 'Submitted':
      case 'PendingApproval':
      case 'Pending': return 'tone-warn';
      case 'Draft': return 'tone-info';
      default: return 'tone-muted';
    }
  }

  stepIcon(decision: string) {
    return decision === 'Approved' ? this.icons.CircleCheck : decision === 'Rejected' ? this.icons.CircleX : decision === 'Skipped' ? this.icons.Ban : this.icons.Clock;
  }

  contribution(weight: number, rating: number | null): number | null {
    return rating ? Math.round((rating / 5) * weight * 10) / 10 : null;
  }

  private showToast(message: string): void {
    this.toast = message;
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => (this.toast = ''), 4000);
  }
}
