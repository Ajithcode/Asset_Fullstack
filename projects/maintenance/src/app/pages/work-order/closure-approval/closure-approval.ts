import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import {
  CalendarDays, CircleCheck, CircleX, CirclePause, ClipboardCheck, ClipboardList, Clock, CloudUpload, Coins, Cog, Download,
  EllipsisVertical, FileText, Image, LucideAngularModule, MessageSquare, Network, Package, Paperclip, Printer, RotateCcw, User, Users, X,
  Archive, BadgeCheck
} from 'lucide-angular';
import { MkCard, MkToast, MkWoHeader, Toast, WO_BASE, WorkOrderStore, inr, dateTimeLabel, downloadCsv, initials, pct } from '../../../kit';
import { ApprovalReviewView } from './approval-review';
import { ClosureQueue } from './closure-queue';
import { isMockMode } from 'shared-ui';
import {
  CLOSED_AT, CLOSURE_DOCS, CLOSURE_FORM, CLOSURE_HISTORY, ClosureForm, DocFile, FINAL_REMARKS, HistoryEvent, WORKFLOW_PEOPLE, WORKFLOW_SEED_TIMES,
  WORK_OUTCOMES, fileSize
} from './closure-approval.data';

/** Where the closure of WO-0004 stands on this page */
type ClosureState = 'pending' | 'closed' | 'reopened';

@Component({
  selector: 'mnt-closure-approval',
  standalone: true,
  imports: [FormsModule, RouterLink, LucideAngularModule, MkWoHeader, MkCard, MkToast, ApprovalReviewView, ClosureQueue],
  templateUrl: './closure-approval.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', './closure-approval.css']
})
export class ClosureApprovalPage {
  /** Api mode: the closure queue of completed work orders from the Maintenance service replaces the sample WO-0004 / WO-0012 views. */
  protected readonly apiMode = !isMockMode();
  readonly wo = inject(WorkOrderStore);
  private readonly toast = inject(Toast);

  /** Which work order is shown: the closure of WO-0004 or the approval review of WO-0012 */
  readonly view = signal<'closure' | 'review'>('closure');
  /** Selected work order tab; the local ones (Overview, History, Attachments) are rendered on this page */
  readonly tab = signal('Closure / Approval');
  readonly menuOpen = signal(false);

  readonly state = signal<ClosureState>(this.wo.status() === 'Closed' ? 'closed' : 'pending');
  readonly statusText = computed(() => ({ pending: 'Completed', closed: 'Closed', reopened: 'In Progress' })[this.state()]);

  readonly outcomes = WORK_OUTCOMES;
  form: ClosureForm = { ...CLOSURE_FORM };
  submitted = false;

  readonly docs = signal<DocFile[]>([...CLOSURE_DOCS]);
  readonly history = signal<HistoryEvent[]>([...CLOSURE_HISTORY]);

  /** Sign-off time per workflow step; the manager step is empty until Close & Archive */
  readonly signTimes = signal<string[]>([...WORKFLOW_SEED_TIMES, this.state() === 'closed' ? CLOSED_AT : '']);
  readonly workflow = computed(() =>
    WORKFLOW_PEOPLE.map((p, i) => {
      const at = this.signTimes()[i];
      const firstOpen = this.signTimes().findIndex((t) => !t);
      return { ...p, at, state: at ? 'done' : i === firstOpen ? 'current' : 'todo' };
    })
  );

  readonly closedAt = signal(this.state() === 'closed' ? CLOSED_AT : '');
  readonly finalRemarks = signal(this.state() === 'closed' ? FINAL_REMARKS : '');

  // Reopen needs a reason
  readonly reopenOpen = signal(false);
  reopenReason = '';
  reopenSubmitted = false;

  readonly tasks = computed(() => {
    const c = this.wo.taskCounts();
    return { ...c, completion: c.total ? (c.completed / c.total) * 100 : 0 };
  });

  protected readonly inr = inr;
  protected readonly pct = pct;
  protected readonly initials = initials;
  protected readonly fileSize = fileSize;
  protected readonly checklistLink = `${WO_BASE}/tasks-checklist`;
  protected readonly icons = {
    CalendarDays, Clock, CircleCheck, CircleX, CirclePause, ClipboardList, ClipboardCheck, Coins, Users, Package, Cog, Paperclip, FileText,
    Image, CloudUpload, Network, User, MessageSquare, RotateCcw, Archive, Printer, Download, EllipsisVertical, X, BadgeCheck
  };

  isImage(name: string): boolean {
    return /\.(jpe?g|png|gif|webp)$/i.test(name);
  }

  // ----- Header -----

  print(): void {
    this.menuOpen.set(false);
    window.print();
  }

  exportCsv(): void {
    const h = this.wo.header;
    const t = this.tasks();
    downloadCsv(`${h.no}-closure`, ['Field', 'Value'], [
      ['Work Order', h.no], ['Title', h.title], ['Asset', `${h.asset} (${h.assetName})`], ['Status', this.statusText()],
      ['Completion Date & Time', this.form.completedAt.replace('T', ' ')], ['Total Downtime', this.form.downtime], ['Work Outcome', this.form.outcome],
      ['Work Performed', this.form.performed], ['Completion Remarks', this.form.remarks],
      ['Tasks Completed', `${t.completed} / ${t.total}`], ['Labor Cost (INR)', this.wo.laborTotal()], ['Spare Parts / Materials (INR)', this.wo.materialsCost()],
      ['Other Cost (INR)', this.wo.otherTotal()], ['Total Actual Cost (INR)', this.wo.actualCost()], ['Closure Documents', this.docs().map((d) => d.name).join('; ')]
    ]);
  }

  copyNumber(): void {
    this.menuOpen.set(false);
    navigator.clipboard?.writeText(this.wo.header.no).catch(() => undefined);
    this.toast.show(`${this.wo.header.no} copied to the clipboard.`);
  }

  // ----- Documents -----

  addDocs(event: Event): void {
    const input = event.target as HTMLInputElement;
    const files = Array.from(input.files ?? []);
    if (!files.length) return;
    this.docs.update((list) => [...list, ...files.map((f, i) => ({ id: `D-${Date.now()}-${i}`, name: f.name, size: f.size }))]);
    this.toast.show(files.length === 1 ? `${files[0].name} attached.` : `${files.length} files attached.`);
    input.value = '';
  }

  removeDoc(doc: DocFile): void {
    this.docs.update((list) => list.filter((d) => d.id !== doc.id));
    this.toast.show(`${doc.name} removed.`);
  }

  // ----- Close / Reopen -----

  get formValid(): boolean {
    return !!this.form.completedAt && !!this.form.outcome && !!this.form.performed.trim();
  }

  closeAndArchive(): void {
    this.submitted = true;
    if (!this.formValid) {
      this.toast.show('Fill in the required closure fields first.');
      return;
    }
    const open = this.tasks().requiredOpen;
    if (open) {
      this.toast.show(`${open} required checklist item${open === 1 ? ' is' : 's are'} still open. Complete them on Tasks / Checklist first.`);
      return;
    }
    const now = dateTimeLabel();
    // A reopened order needs the technician and supervisor to sign again; this approval signs every open step
    this.signTimes.update((times) => times.map((t) => t || now));
    this.closedAt.set(now);
    this.finalRemarks.set(this.form.remarks.trim() || FINAL_REMARKS);
    this.state.set('closed');
    this.wo.status.set('Closed');
    this.log('Closed & archived', 'Aarav Mehta (Maintenance Manager)', this.form.outcome);
    this.toast.show(`${this.wo.header.no} closed and archived.`);
  }

  openReopen(): void {
    this.reopenReason = '';
    this.reopenSubmitted = false;
    this.reopenOpen.set(true);
  }

  confirmReopen(): void {
    this.reopenSubmitted = true;
    if (!this.reopenReason.trim()) return;
    this.signTimes.set(['', '', '']);
    this.closedAt.set('');
    this.finalRemarks.set('');
    this.state.set('reopened');
    this.wo.status.set('In Progress');
    this.reopenOpen.set(false);
    this.submitted = false;
    this.log('Work order reopened', 'Aarav Mehta (Maintenance Manager)', this.reopenReason.trim());
    this.toast.show(`${this.wo.header.no} reopened and sent back to the technician.`);
  }

  /** Technician re-submits a reopened order (restores the first two workflow steps) */
  markCompleted(): void {
    this.submitted = true;
    if (!this.formValid) return;
    const now = dateTimeLabel();
    this.signTimes.set([now, now, '']);
    this.state.set('pending');
    this.log('Work completed and verified', 'Rohan Desai (Technician)', this.form.performed.trim());
    this.toast.show('Completion submitted for manager approval.');
  }

  resetForm(): void {
    this.form = { ...CLOSURE_FORM };
    this.submitted = false;
  }

  private log(title: string, by: string, note?: string): void {
    this.history.update((list) => [{ at: dateTimeLabel(), title, by, note }, ...list]);
  }
}
