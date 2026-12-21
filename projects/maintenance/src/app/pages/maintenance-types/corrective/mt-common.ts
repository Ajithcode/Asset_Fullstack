import { Component, EventEmitter, Input, Output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Check, CircleCheck, Clock, FileText, LucideAngularModule, LucideIconData, Paperclip, Trash2, Upload, X } from 'lucide-angular';

/**
 * Pieces shared by the Corrective, Breakdown and Emergency maintenance screens:
 * time helpers, the asset panel, attachments, approval chain and history list.
 */

export const TYPE_CRUMBS = [
  { label: 'Maintenance', link: '/maintenance' },
  { label: 'Maintenance Types', link: '/maintenance/maintenance-types' }
];

/** Minutes from a to b (negative when b is earlier) */
export function minsBetween(a: Date, b: Date): number {
  return Math.round((b.getTime() - a.getTime()) / 60_000);
}

export function addMins(d: Date, mins: number): Date {
  return new Date(d.getTime() + mins * 60_000);
}

/** 138 → "2 h 18 min", 18 → "18 min" */
export function durLabel(mins: number): string {
  const m = Math.max(0, Math.round(mins));
  const h = Math.floor(m / 60);
  return h ? `${h} h ${m % 60} min` : `${m} min`;
}

const pad = (n: number) => String(n).padStart(2, '0');

/** "10:24" */
export function hhmm(d: Date): string {
  return `${pad(d.getHours())}:${pad(d.getMinutes())}`;
}

/** "26 Nov, 10:24" */
export function dayTime(d: Date): string {
  return `${d.toLocaleDateString('en-GB', { day: '2-digit', month: 'short' })}, ${hhmm(d)}`;
}

/** "26 Nov 2026, 10:24" */
export function fullDateTime(d: Date): string {
  return `${d.toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' })}, ${hhmm(d)}`;
}

/** Value for <input type="datetime-local"> */
export function toLocalInput(d: Date): string {
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${hhmm(d)}`;
}

export function fromLocalInput(v: string): Date | null {
  const d = new Date(v);
  return Number.isNaN(d.getTime()) ? null : d;
}

export interface AssetInfo {
  code: string;
  name: string;
  location: string;
  type: string;
  criticality: 'Low' | 'Medium' | 'High' | 'Critical';
  icon: LucideIconData;
}

export interface HistoryEntry {
  at: string;
  by: string;
  text: string;
}

export interface Attachment {
  name: string;
  size: string;
  by: string;
  at: string;
}

export interface ApprovalStep {
  role: string;
  name: string;
  state: 'Approved' | 'Pending' | 'Rejected' | 'Waiting';
  at: string;
  comment: string;
}

/** Asset photo placeholder, code and key facts with the criticality pill */
@Component({
  selector: 'mt-asset-panel',
  standalone: true,
  imports: [LucideAngularModule],
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', './mt-common.css'],
  template: `
    <div class="mt-asset">
      <span class="thumb thumb--lg thumb--blue"><lucide-icon [img]="asset.icon" [size]="60" /></span>
      <div class="mt-asset-info">
        <span class="field-label">Asset</span>
        <span class="mt-asset-code">{{ asset.code }} – {{ asset.name }}</span>
        <dl class="kvs">
          <dt>Location</dt><dd>{{ asset.location }}</dd>
          <dt>Asset Type</dt><dd>{{ asset.type }}</dd>
          <dt>Criticality</dt>
          <dd><span class="pill" [class.pill--red]="asset.criticality === 'High' || asset.criticality === 'Critical'" [class.pill--amber]="asset.criticality === 'Medium'" [class.pill--green]="asset.criticality === 'Low'">{{ asset.criticality }}</span></dd>
        </dl>
      </div>
    </div>
  `
})
export class MtAssetPanel {
  @Input({ required: true }) asset!: AssetInfo;
}

/** Vertical list of history / audit entries, newest first */
@Component({
  selector: 'mt-history',
  standalone: true,
  imports: [LucideAngularModule],
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', './mt-common.css'],
  template: `
    <ol class="vtl">
      @for (h of items; track $index) {
        <li class="done">
          <span class="vtl-dot"><lucide-icon [img]="Check" [size]="13" [strokeWidth]="3" /></span>
          <div>
            <div class="strong">{{ h.text }}</div>
            <div class="muted"><lucide-icon [img]="Clock" [size]="12" /> {{ h.at }} · {{ h.by }}</div>
          </div>
        </li>
      } @empty {
        <li><span class="muted">No history yet.</span></li>
      }
    </ol>
  `
})
export class MtHistory {
  @Input({ required: true }) items: HistoryEntry[] = [];
  protected readonly Check = Check;
  protected readonly Clock = Clock;
}

/** Attachment list with upload (file names only) and remove */
@Component({
  selector: 'mt-attachments',
  standalone: true,
  imports: [LucideAngularModule],
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', './mt-common.css'],
  template: `
    <div class="between" style="margin-bottom:12px">
      <span class="muted">{{ files().length }} file(s) attached</span>
      <button type="button" class="btn btn-accent-outline btn-sm" (click)="picker.click()"><lucide-icon [img]="Upload" [size]="15" />Upload File</button>
      <input #picker type="file" multiple hidden (change)="add(picker)" />
    </div>
    <div class="table-scroll">
      <table class="tbl">
        <thead><tr><th>File</th><th>Size</th><th>Uploaded By</th><th>Uploaded At</th><th></th></tr></thead>
        <tbody>
          @for (f of files(); track f.name) {
            <tr>
              <td><span class="inline"><lucide-icon class="t-accent" [img]="f.name.endsWith('.pdf') ? FileText : Paperclip" [size]="16" />{{ f.name }}</span></td>
              <td>{{ f.size }}</td><td>{{ f.by }}</td><td>{{ f.at }}</td>
              <td class="right"><button type="button" class="icon-btn" aria-label="Remove file" (click)="remove(f)"><lucide-icon [img]="Trash2" [size]="15" /></button></td>
            </tr>
          } @empty {
            <tr><td colspan="5" class="empty">No attachments.</td></tr>
          }
        </tbody>
      </table>
    </div>
  `
})
export class MtAttachments {
  @Input() set seed(v: Attachment[]) { this.files.set([...v]); }
  /** Who / when to stamp on new uploads */
  @Input() user = 'Demo Admin';
  @Input() now = '';
  @Output() changed = new EventEmitter<string>();
  readonly files = signal<Attachment[]>([]);

  add(input: HTMLInputElement): void {
    const picked = Array.from(input.files ?? []).map((f) => ({ name: f.name, size: `${Math.max(1, Math.round(f.size / 1024))} KB`, by: this.user, at: this.now }));
    if (!picked.length) return;
    this.files.update((list) => [...picked, ...list.filter((f) => !picked.some((p) => p.name === f.name))]);
    this.changed.emit(`Attached ${picked.map((p) => p.name).join(', ')}`);
    input.value = '';
  }

  remove(f: Attachment): void {
    this.files.update((list) => list.filter((x) => x !== f));
    this.changed.emit(`Removed attachment ${f.name}`);
  }

  protected readonly Upload = Upload;
  protected readonly Trash2 = Trash2;
  protected readonly FileText = FileText;
  protected readonly Paperclip = Paperclip;
}

/** Approval chain: the first pending step can be approved or rejected with a comment */
@Component({
  selector: 'mt-approval',
  standalone: true,
  imports: [LucideAngularModule, FormsModule],
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', './mt-common.css'],
  template: `
    <ol class="vtl">
      @for (s of steps(); track s.role) {
        <li [class.done]="s.state === 'Approved'" [class.current]="s.state === 'Pending'">
          <span class="vtl-dot">@if (s.state === 'Approved') { <lucide-icon [img]="Check" [size]="13" [strokeWidth]="3" /> } @else if (s.state === 'Rejected') { <lucide-icon class="t-bad" [img]="X" [size]="13" [strokeWidth]="3" /> }</span>
          <div class="grow">
            <div class="between">
              <span><span class="strong">{{ s.role }}</span> <span class="muted">· {{ s.name }}</span></span>
              <span class="status" [class]="'status status--' + tone(s.state)">{{ s.state }}</span>
            </div>
            @if (s.at) { <div class="muted">{{ s.at }}@if (s.comment) { · “{{ s.comment }}” }</div> }
            @if (s.state === 'Pending') {
              <div class="mt-approve">
                <input class="control" placeholder="Comment (required to reject)" [(ngModel)]="comment" />
                <button type="button" class="btn btn-primary btn-sm" (click)="decide('Approved')"><lucide-icon [img]="CircleCheck" [size]="15" />Approve</button>
                <button type="button" class="btn btn-outline btn-sm" (click)="decide('Rejected')">Reject</button>
              </div>
              @if (error()) { <span class="field-error">Add a comment before rejecting.</span> }
            }
          </div>
        </li>
      }
    </ol>
  `
})
export class MtApproval {
  @Input() set seed(v: ApprovalStep[]) { this.steps.set(v.map((s) => ({ ...s }))); }
  @Input() now = '';
  @Output() decided = new EventEmitter<string>();
  readonly steps = signal<ApprovalStep[]>([]);
  readonly error = signal(false);
  comment = '';

  tone(state: ApprovalStep['state']): string {
    return { Approved: 'green', Pending: 'amber', Rejected: 'red', Waiting: 'grey' }[state];
  }

  decide(state: 'Approved' | 'Rejected'): void {
    if (state === 'Rejected' && !this.comment.trim()) { this.error.set(true); return; }
    this.error.set(false);
    const list = this.steps().map((s) => ({ ...s }));
    const i = list.findIndex((s) => s.state === 'Pending');
    if (i < 0) return;
    list[i] = { ...list[i], state, at: this.now, comment: this.comment.trim() };
    if (state === 'Approved' && list[i + 1]?.state === 'Waiting') list[i + 1].state = 'Pending';
    this.steps.set(list);
    this.decided.emit(`${list[i].role} ${state.toLowerCase()} the work order`);
    this.comment = '';
  }

  protected readonly Check = Check;
  protected readonly X = X;
  protected readonly CircleCheck = CircleCheck;
}
