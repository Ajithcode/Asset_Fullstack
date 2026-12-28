import { Component, EventEmitter, Input, OnChanges, Output, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  Ban, Check, ClipboardList, FileText, Hourglass, Layers, LucideAngularModule, Paperclip, RefreshCw, RotateCcw, Send, Trash2, Undo2, Wallet, Workflow, X
} from 'lucide-angular';
import { Kpi, MkCard, MkKpis, inr, num, toneOf } from '../../kit';
import { InventoryApi } from '../../api/inventory-api';
import {
  AvailabilityDto, DocDto, DocOverviewDto, DocPath, DocSummaryDto, actOn, attachFile, availability, deleteDoc, docSummary, getDoc, stockOverview
} from '../../api/stock-docs';

/** Workflow buttons this panel offers; each is a Stock Management endpoint (POST …/{id}/{action}, DELETE …/{id}). */
type DocAction = 'submit' | 'approve' | 'reject' | 'withdraw' | 'cancel' | 'reverse' | 'release' | 'delete';

const LABELS: Record<DocAction, string> = {
  submit: 'Submit for Approval', approve: 'Approve', reject: 'Reject', withdraw: 'Withdraw', cancel: 'Cancel Document', reverse: 'Reverse',
  release: 'Release Stock', delete: 'Delete'
};
/** Actions that send a comment (StockDocumentActionRequest); a reversal must give its reason. */
const WITH_COMMENT: DocAction[] = ['approve', 'reject', 'cancel', 'reverse', 'release'];
const ORDER: DocAction[] = ['submit', 'approve', 'reject', 'withdraw', 'release', 'reverse', 'cancel', 'delete'];
/** Statuses in which the stock still has to be there (Submit, Approve, Issue). */
const OPEN = ['Draft', 'Rejected', 'Pending Approval', 'Reserved'];

const when = (iso: string) => {
  const d = new Date(iso);
  return Number.isNaN(d.getTime()) ? iso : d.toLocaleString('en-GB', { day: '2-digit', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit' });
};

/**
 * A stored Stock Management document as the service has it now (GET …/{id}): the workflow buttons its state allows
 * (allowedActions), its files (POST …/{id}/attachments), a stock availability check of its lines and its history.
 */
@Component({
  selector: 'sd-doc-panel',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkCard],
  styleUrls: ['../../shared/mnt-base.css', '../../kit/kit.css', './stock-receipt/stock-doc.css'],
  styles: [`
    .dp-row { display: flex; flex-wrap: wrap; gap: 8px; }
    .dp-sub { margin: 16px 0 8px; font-size: 13px; font-weight: 700; color: var(--mp-ink); }
    .dp-confirm { margin-top: 12px; padding: 12px; border: 1px solid var(--mp-border); border-radius: 10px; display: grid; gap: 10px; }
    .dp-list { list-style: none; margin: 0; padding: 0; display: grid; gap: 6px; font-size: 13px; }
    .dp-list li { display: flex; justify-content: space-between; gap: 10px; }
    .dp-list small { color: var(--mp-muted); }
    .dp-file { display: inline-flex; align-items: center; gap: 6px; cursor: pointer; }
    .dp-file input { display: none; }
  `],
  template: `
    @if (doc(); as d) {
      <mk-card title="Document Actions" [icon]="icons.Workflow" [note]="d.documentNumber">
        <span card-actions class="inline">
          <span class="status" [class]="'status status--' + toneOf(d.displayStatus)">{{ d.displayStatus }}</span>
          <button type="button" class="icon-btn" title="Refresh from the service" aria-label="Refresh document" (click)="load()"><lucide-icon [img]="icons.RefreshCw" [size]="16" /></button>
        </span>

        @if (actions().length) {
          <div class="dp-row">
            @for (a of actions(); track a) {
              <button type="button" class="btn btn-sm" [class.btn-primary]="a === 'submit' || a === 'approve'" [class.btn-outline]="a !== 'submit' && a !== 'approve' && a !== 'delete'"
                [class.btn-danger]="a === 'delete'" (click)="start(a)">
                <lucide-icon [img]="iconOf(a)" [size]="15" />{{ labels[a] }}
              </button>
            }
          </div>
        } @else {
          <p class="cell-sub" style="margin:0">No workflow step is open for this document.</p>
        }

        @if (pending(); as a) {
          <div class="dp-confirm">
            @if (withComment(a)) {
              <label class="field">
                <span class="field-label">@if (a === 'reverse') { <span class="req">*</span> Reason for the reversal } @else { Comment (optional) }</span>
                <textarea class="control" rows="2" [ngModel]="comment()" (ngModelChange)="comment.set($event)" [attr.aria-label]="labels[a] + ' comment'"></textarea>
              </label>
            } @else {
              <span>{{ labels[a] }} {{ d.documentNumber }}?</span>
            }
            <div class="inline">
              <button type="button" class="btn btn-primary btn-sm" [disabled]="a === 'reverse' && !comment().trim()" (click)="confirm(a)">Confirm {{ labels[a] }}</button>
              <button type="button" class="btn btn-outline btn-sm" (click)="pending.set(null)">Back</button>
            </div>
          </div>
        }

        <h3 class="dp-sub">Attachments ({{ d.attachments.length }})</h3>
        <ul class="dp-list">
          @for (f of d.attachments; track f.id) {
            <li>
              @if (f.url) { <a [href]="f.url" target="_blank" rel="noopener">{{ f.fileName }}</a> } @else { <span>{{ f.fileName }}</span> }
              <small>{{ sizeOf(f.sizeBytes) }}</small>
            </li>
          } @empty { <li><small>No files attached.</small></li> }
        </ul>
        @if (allows('attach')) {
          <label class="btn btn-accent-outline btn-sm dp-file" style="margin-top:8px">
            <input type="file" (change)="attach($event)" /><lucide-icon [img]="icons.Paperclip" [size]="15" />Attach File
          </label>
        }

        @if (checkable()) {
          <h3 class="dp-sub">Stock Availability</h3>
          <button type="button" class="btn btn-accent-outline btn-sm" (click)="check()"><lucide-icon [img]="icons.Layers" [size]="15" />Check Availability</button>
          @if (avail().length) {
            <table class="tbl tbl-compact" style="margin-top:8px">
              <thead><tr><th>Item</th><th class="num">Available</th><th class="num">Needed</th><th class="num">Balance</th><th>Status</th></tr></thead>
              <tbody>
                @for (a of avail(); track a.itemId) {
                  <tr>
                    <td><span class="code">{{ a.itemCode }}</span><span class="cell-sub">{{ a.itemName }}</span></td>
                    <td class="num">{{ num(a.available) }}</td>
                    <td class="num">{{ num(a.requestedQty) }}</td>
                    <td class="num">{{ num(a.balanceQty) }} {{ a.uom }}</td>
                    <td><span class="status" [class]="a.status === 'Sufficient' ? 'status status--green' : 'status status--red'">{{ a.status }}</span></td>
                  </tr>
                }
              </tbody>
            </table>
          }
        }

        <h3 class="dp-sub">History</h3>
        <ul class="dp-list">
          @for (h of history(); track $index) {
            <li><span><strong>{{ h.action }}</strong>@if (h.comment) { · {{ h.comment }} }</span><small>{{ h.by || '–' }} · {{ when(h.at) }}</small></li>
          } @empty { <li><small>No history yet.</small></li> }
        </ul>
      </mk-card>
    }
  `
})
export class DocPanel implements OnChanges {
  private readonly api = inject(InventoryApi);

  /** Which Stock Management screen the document belongs to */
  @Input({ required: true }) path!: DocPath;
  /** The stored document's id; nothing is shown without one */
  @Input() docId: string | undefined;
  /** Buttons the page already has next to the panel */
  @Input() skip: string[] = [];
  /** Anything that changes when the page moved the document on itself (its status, its row): the panel reads it again */
  @Input() version: unknown;
  /** After every workflow step, upload or delete, so the page reloads its lists */
  @Output() readonly changed = new EventEmitter<DocDto | null>();

  protected readonly icons = { Ban, Check, Layers, Paperclip, RefreshCw, RotateCcw, Send, Trash2, Undo2, Workflow, X };
  protected readonly labels = LABELS;
  protected readonly toneOf = toneOf;
  protected readonly num = num;
  protected readonly when = when;

  protected readonly doc = signal<DocDto | null>(null);
  protected readonly pending = signal<DocAction | null>(null);
  protected readonly comment = signal('');
  protected readonly avail = signal<AvailabilityDto[]>([]);

  protected readonly actions = computed(() => {
    const d = this.doc();
    if (!d) return [];
    const allowed = new Set(d.allowedActions ?? []);
    // The service lets a document awaiting approval go back to its author (Withdraw) though it is not in allowedActions
    if (d.status === 'Pending Approval') allowed.add('withdraw');
    // A posted receipt's Approve is Inventory's sign-off, which the page's Verify / Approve step covers
    if (d.status === 'Posted') allowed.delete('approve');
    return ORDER.filter((a) => allowed.has(a) && !this.skip.includes(a));
  });
  protected readonly history = computed(() => [...(this.doc()?.history ?? [])].reverse());
  /** A receipt adds stock, so there is nothing to check */
  protected readonly checkable = computed(() => {
    const d = this.doc();
    return !!d && this.path !== 'stock-receipts' && OPEN.includes(d.status) && !!d.warehouse?.warehouseId && d.items.length > 0;
  });

  ngOnChanges(): void {
    this.pending.set(null);
    this.avail.set([]);
    if (this.docId) this.load();
    else this.doc.set(null);
  }

  protected load(): void {
    const id = this.docId;
    if (!id) return;
    void this.api.read(async () => {
      const d = await getDoc(this.api, this.path, id);
      if (this.docId === id) this.doc.set(d);
    });
  }

  protected allows(action: string): boolean {
    return !!this.doc()?.allowedActions?.includes(action);
  }

  protected withComment(a: DocAction): boolean {
    return WITH_COMMENT.includes(a);
  }

  protected iconOf(a: DocAction) {
    return { submit: Send, approve: Check, reject: X, withdraw: Undo2, cancel: Ban, reverse: RotateCcw, release: Undo2, delete: Trash2 }[a];
  }

  protected sizeOf(bytes: number | null): string {
    return bytes ? `${Math.max(1, Math.round(bytes / 1024))} KB` : '';
  }

  protected start(a: DocAction): void {
    this.comment.set('');
    this.pending.set(a);
  }

  protected confirm(a: DocAction): void {
    const d = this.doc();
    if (!d) return;
    void this.api.run(async () => {
      if (a === 'delete') {
        await deleteDoc(this.api, this.path, d.id);
        this.doc.set(null);
        this.pending.set(null);
        this.changed.emit(null);
        return `${d.documentNumber} deleted`;
      }
      const done = await actOn(this.api, this.path, d.id, a, this.withComment(a) ? this.comment() : undefined);
      this.doc.set(done);
      this.pending.set(null);
      this.avail.set([]);
      this.changed.emit(done);
      return `${done.documentNumber}: ${LABELS[a].toLowerCase()} done – now ${done.displayStatus}`;
    });
  }

  protected attach(event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    input.value = '';
    const d = this.doc();
    if (!file || !d) return;
    void this.api.run(async () => {
      const done = await attachFile(this.api, this.path, d.id, file);
      this.doc.set(done);
      this.changed.emit(done);
      return `${file.name} attached to ${done.documentNumber}`;
    });
  }

  /** GET stock-management/availability for each line at the document's (source) place */
  protected check(): void {
    const d = this.doc();
    if (!d?.warehouse) return;
    const place = { warehouseId: d.warehouse.warehouseId, storeId: d.warehouse.storeId ?? undefined, binId: d.warehouse.binId ?? undefined };
    const needed = new Map<string, number>();
    for (const l of d.items) if (l.itemId) needed.set(l.itemId, (needed.get(l.itemId) ?? 0) + Math.abs(l.quantity));
    void this.api.read(async () => {
      this.avail.set(await Promise.all([...needed].map(([itemId, qty]) => availability(this.api, itemId, place, qty))));
    });
  }
}

/**
 * Key figures of a Stock Management screen (GET stock-management/{path}/summary) and, under them, what is waiting on
 * the other screens (GET stock-management/summary). Bump `refresh` after a change to read them again.
 */
@Component({
  selector: 'sd-doc-kpis',
  standalone: true,
  imports: [MkKpis],
  styleUrls: ['../../shared/mnt-base.css', '../../kit/kit.css'],
  styles: [`
    :host { display: block; margin-bottom: 14px; }
    .dk-other { display: flex; flex-wrap: wrap; gap: 6px; align-items: center; margin-top: 8px; font-size: 12.5px; color: var(--mp-muted); }
  `],
  template: `
    @if (kpis().length) { <mk-kpis [items]="kpis()" /> }
    @if (others().length) {
      <div class="dk-other">
        <span>Across Stock Management:</span>
        @for (o of others(); track o.screen) {
          <span class="status status--grey">{{ o.screen }}: {{ o.draft }} draft · {{ o.pendingApproval }} awaiting approval</span>
        }
      </div>
    }
  `
})
export class DocKpis implements OnChanges {
  private readonly api = inject(InventoryApi);

  @Input({ required: true }) path!: DocPath;
  /** Screen name as the overview returns it (e.g. "Stock Receipt"), left out of the "other screens" line */
  @Input() screen = '';
  /** Change it to read the figures again */
  @Input() refresh = 0;
  /** Label for the value of posted documents */
  @Input() valueLabel = 'Posted Value';

  private readonly summary = signal<DocSummaryDto | null>(null);
  private readonly overview = signal<DocOverviewDto[]>([]);

  protected readonly kpis = computed((): Kpi[] => {
    const s = this.summary();
    if (!s) return [];
    const by = (k: string) => String(s.byStatus?.[k] ?? 0);
    const awaiting = Object.entries(s.byStatus ?? {}).filter(([k]) => k === 'Pending Approval').reduce((n, [, v]) => n + v, 0);
    return [
      { label: 'Total Documents', value: num(s.total), icon: ClipboardList, tone: 'purple' },
      { label: 'This Month', value: num(s.thisMonth), icon: FileText, tone: 'blue' },
      { label: 'Drafts', value: by('Draft'), icon: FileText, tone: 'amber' },
      { label: 'Awaiting Approval', value: num(awaiting), icon: Hourglass, tone: 'red' },
      { label: this.valueLabel, value: inr(s.postedValue), icon: Wallet, tone: 'green' }
    ];
  });
  protected readonly others = computed(() => this.overview().filter((o) => o.screen !== this.screen && (o.draft || o.pendingApproval)));

  ngOnChanges(): void {
    void this.api.read(async () => {
      const [s, o] = await Promise.all([docSummary(this.api, this.path), stockOverview(this.api)]);
      this.summary.set(s);
      this.overview.set(o);
    });
  }
}
