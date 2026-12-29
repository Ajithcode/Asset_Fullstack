import { Component, computed, inject, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { LucideAngularModule, Check, Ellipsis, ExternalLink, Image, Info, X } from 'lucide-angular';
import { Observable, of, switchMap } from 'rxjs';
import { AuthService } from 'shared-ui';
import { FindingScreenApi, InspectionApi, apiErrorMessage } from '../shared/inspection-api';
import { FindingEvidence, InspectionFinding } from '../shared/inspection.models';
import { fmtDate, fmtDateTime, initials, isoDay, pillClass } from '../shared/insp-utils';
import { findingHistory } from './finding-history';

type Tab = 'Overview' | 'Actions' | 'Activity';

export const WORKFLOW = ['Open', 'Action', 'Verify', 'Closed'];
const STATUS_FOR: Record<string, string> = { Open: 'Open', Action: 'In Progress', Verify: 'Pending Verification', Closed: 'Closed' };
const STEP_FOR: Record<string, string> = { Open: 'Open', Overdue: 'Action', 'In Progress': 'Action', 'Pending Verification': 'Verify', Closed: 'Closed' };
const ADVANCE_LABEL = ['Start Corrective Action', 'Submit for Verification', 'Verify & Close'];
const WO_STATUSES = ['Not Created', 'Open', 'In Progress', 'On Hold', 'Completed', 'Cancelled'];

/** Right-hand panel for the selected finding: overview, corrective action, activity and the closure workflow. */
@Component({
  selector: 'app-insp-finding-detail',
  imports: [FormsModule, RouterLink, LucideAngularModule],
  templateUrl: './finding-detail.html',
  styleUrls: ['../shared/insp-page.css', './finding-detail.css']
})
export class FindingDetail {
  private readonly api = inject(InspectionApi);
  private readonly screen = inject(FindingScreenApi);
  private readonly auth = inject(AuthService);

  readonly finding = input.required<InspectionFinding>();
  readonly people = input<string[]>([]);
  readonly edit = output<void>();
  readonly notify = output<string>();

  readonly icons = { Check, Ellipsis, ExternalLink, Image, Info, X };
  readonly steps = WORKFLOW;
  readonly woStatuses = WO_STATUSES;
  readonly fmtDate = fmtDate;
  readonly fmtDateTime = fmtDateTime;
  readonly initials = initials;
  readonly pillClass = pillClass;

  readonly tab = signal<Tab>('Overview');
  readonly menuOpen = signal(false);
  readonly reassigning = signal(false);
  readonly showAllEvidence = signal(false);
  readonly preview = signal<string | null>(null);
  readonly saving = signal(false);
  newOwner = '';
  comment = '';
  actionForm = { correctiveAction: '', assignedTo: '', dueDate: '', workOrder: '', workOrderStatus: '' };
  private formFor: string | null = null;

  readonly stepIndex = computed(() => {
    const f = this.finding();
    const i = WORKFLOW.indexOf(f.workflowStep);
    return i >= 0 ? i : Math.max(0, WORKFLOW.indexOf(STEP_FOR[f.status ?? ''] ?? 'Open'));
  });

  readonly advanceLabel = computed(() => ADVANCE_LABEL[this.stepIndex()] ?? '');
  readonly overdue = computed(() => {
    const f = this.finding();
    if (typeof f.isOverdue === 'boolean') return f.isOverdue;
    return f.status !== 'Closed' && !!f.dueDate && f.dueDate.slice(0, 10) < isoDay(new Date());
  });
  /** GET /{id}/history (activity, remarks, verifications). */
  readonly activity = findingHistory(() => this.finding(), (m) => this.notify.emit(m)).entries;
  readonly allEvidence = computed<FindingEvidence[]>(() => this.finding().evidenceItems ?? []);
  readonly evidence = computed(() => {
    const all = this.allEvidence();
    return this.showAllEvidence() ? all : all.slice(0, 2);
  });

  hasAction(f: InspectionFinding): boolean {
    return f.hasCorrectiveAction ?? !!f.correctiveAction?.trim();
  }

  isImage(e: FindingEvidence): boolean {
    return e.mediaType !== 'Video' && /^(https?:|data:image|\/)/i.test(e.url);
  }

  evidenceLabel(e: FindingEvidence): string {
    const n = e.caption || e.fileName;
    return n.length > 28 ? `${n.slice(0, 26)}…` : n;
  }

  setTab(t: Tab): void {
    this.tab.set(t);
    if (t === 'Actions') this.resetActionForm();
  }

  resetActionForm(): void {
    const f = this.finding();
    this.formFor = f.id;
    this.actionForm = {
      correctiveAction: f.correctiveAction ?? '',
      assignedTo: f.assignedTo ?? '',
      dueDate: f.dueDate ? f.dueDate.slice(0, 10) : '',
      workOrder: f.workOrder ?? '',
      workOrderStatus: f.workOrderStatus ?? ''
    };
  }

  /** Re-seed the Actions form when another finding is selected while the tab is open. */
  actionFormReady(): boolean {
    if (this.formFor !== this.finding().id) this.resetActionForm();
    return true;
  }

  /**
   * Next step through the workflow routes: corrective-action status (In Progress, Completed = Pending Verification)
   * and POST /verify for closing. Without an action, starting work is a plain status change.
   */
  advance(): void {
    const f = this.finding();
    const i = this.stepIndex();
    if (i >= WORKFLOW.length - 1) return;
    const next = WORKFLOW[i + 1]!;
    if (next === 'Verify' && !this.hasAction(f)) {
      this.notify.emit('Record the corrective action before submitting for verification.');
      this.setTab('Actions');
      return;
    }
    if (next === 'Closed') {
      const by = this.screen.currentUser();
      if (!by) return this.notify.emit('Sign in again to record a verifier.');
      return this.run(this.screen.verify(f.id, { result: 'Verified', verifiedBy: by, verifiedAt: new Date().toISOString() }), 'Finding verified and closed.');
    }
    if (this.hasAction(f)) {
      return this.run(this.screen.setActionStatus(f.id, next === 'Action' ? 'In Progress' : 'Completed'), `Finding moved to ${next}.`);
    }
    this.update({ workflowStep: next, status: STATUS_FOR[next]! }, 'Corrective action started', `Finding moved to ${next}.`);
  }

  stepBack(): void {
    const f = this.finding();
    const i = this.stepIndex();
    if (i <= 0) return;
    const prev = WORKFLOW[i - 1]!;
    const closed = WORKFLOW[i] === 'Closed';
    const step = closed ? 'Action' : prev;
    if (!closed && this.hasAction(f)) {
      return this.run(this.screen.setActionStatus(f.id, step === 'Action' ? 'In Progress' : 'Open', 'Sent back'), `Finding sent back to ${step}.`);
    }
    this.update(
      { workflowStep: step, status: STATUS_FOR[step]! },
      closed ? 'Finding reopened' : `Sent back to ${step}`,
      closed ? 'Finding reopened.' : `Finding sent back to ${step}.`
    );
  }

  startReassign(): void {
    this.newOwner = this.finding().owner ?? '';
    this.reassigning.set(true);
  }

  reassign(): void {
    const owner = this.newOwner.trim();
    const f = this.finding();
    if (!owner || owner === f.owner) return this.reassigning.set(false);
    this.update({ owner }, `Reassigned from ${f.owner || 'nobody'} to ${owner}`, `Finding reassigned to ${owner}.`, () =>
      this.reassigning.set(false)
    );
  }

  /**
   * Corrective action through POST/PUT /{id}/corrective-action; the finding's own due date and work-order status
   * are saved on the finding afterwards when they changed.
   */
  saveAction(): void {
    const f = this.finding();
    const a = this.actionForm;
    const description = a.correctiveAction.trim();
    if (!description) return this.notify.emit('Describe the corrective action.');
    const body = { description, assignedTo: a.assignedTo, workOrder: a.workOrder.trim() };
    const action$ = this.hasAction(f) ? this.screen.updateAction(f.id, body) : this.screen.addAction(f.id, body);
    const dueChanged = (a.dueDate || null) !== (f.dueDate ? f.dueDate.slice(0, 10) : null);
    const woChanged = a.workOrderStatus !== (f.workOrderStatus ?? '');
    this.run(
      action$.pipe(
        switchMap((saved) =>
          dueChanged || woChanged ? this.api.findings.save({ ...saved, dueDate: a.dueDate || null, workOrderStatus: a.workOrderStatus }) : of(saved)
        )
      ),
      'Corrective action saved.'
    );
  }

  /** POST /{id}/remarks */
  addComment(): void {
    const text = this.comment.trim();
    if (!text) return;
    this.run(this.screen.addRemark(this.finding().id, text), 'Comment added.', () => (this.comment = ''));
  }

  private run(call: Observable<unknown>, message: string, done?: () => void): void {
    this.saving.set(true);
    call.subscribe({
      next: () => {
        this.saving.set(false);
        this.notify.emit(message);
        done?.();
      },
      error: (e) => {
        this.saving.set(false);
        this.notify.emit(apiErrorMessage(e));
      }
    });
  }

  private update(changes: Partial<InspectionFinding>, activityText: string, message: string, done?: () => void): void {
    const f = this.finding();
    const by = this.auth.getUser()?.userName || this.auth.getUserEmail() || 'Unknown user';
    const record: InspectionFinding = {
      ...f,
      ...changes,
      activity: [...(f.activity ?? []), { at: new Date().toISOString(), by, text: activityText }]
    };
    this.saving.set(true);
    this.api.findings.save(record).subscribe({
      next: () => {
        this.saving.set(false);
        this.notify.emit(message);
        done?.();
      },
      error: (e) => {
        this.saving.set(false);
        this.notify.emit(apiErrorMessage(e));
      }
    });
  }
}
