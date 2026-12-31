import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { LucideAngularModule, Send, X } from 'lucide-angular';
import { Observable } from 'rxjs';
import { Toast } from '../../../kit';
import { IntegrationApi, when } from '../integration-api';

/** GET erp/postings: a document sent (or to be sent) to the ERP */
interface ApiPosting {
  id: string; number: string; connectorCode: string; documentType: string; sourceModule: string | null; sourceReference: string | null; sourceRecordId: string | null;
  status: string; attempts: number; maxAttempts: number; lastError: string | null; lastStatusCode: number | null; erpDocumentNumber: string | null;
  postedAt: string | null; createdAt: string | null; history: { at: string; status: string; by: string | null; message: string | null }[];
}

interface ApiPostingDetail { posting: ApiPosting; payload: unknown; request: unknown }

const TONE: Record<string, string> = { Posted: 'green', Failed: 'red', Pending: 'amber', Posting: 'blue', Cancelled: 'n/a' };

/**
 * ERP Integration › Postings (api mode): documents modules hand to the ERP, how each went, and send now / retry / cancel.
 */
@Component({
  selector: 'ie-erp-postings',
  standalone: true,
  imports: [FormsModule, LucideAngularModule],
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../integration-common.css'],
  styles: [`
    .ep-head { display: flex; align-items: center; gap: 10px; flex-wrap: wrap; margin-bottom: 12px; }
    .ep-counts { display: flex; gap: 8px; flex-wrap: wrap; }
    .ep-count { padding: 4px 10px; border: 1px solid var(--mp-border); border-radius: 999px; font-size: 12.5px; background: #fff; cursor: pointer; }
    .ep-count.on { border-color: var(--mp-accent); color: var(--mp-accent); }
    .ep-detail { margin-top: 12px; padding: 12px; border: 1px solid var(--mp-border); border-radius: 10px; }
    .ep-detail pre { max-height: 220px; overflow: auto; font-size: 12px; background: var(--mp-bg-soft, #f7f7fb); padding: 8px; border-radius: 6px; }
    .ep-err { color: var(--mp-bad); font-size: 12.5px; }
  `],
  template: `
    <section class="card">
      <div class="ep-head">
        <h2 class="card-title grow"><lucide-icon [img]="I.Send" [size]="20" />ERP Postings</h2>
        <div class="ep-counts">
          <button type="button" class="ep-count" [class.on]="!status()" (click)="filter('')">All</button>
          @for (s of statuses(); track s) {
            <button type="button" class="ep-count" [class.on]="status() === s" (click)="filter(s)">{{ s }} ({{ counts()[s] ?? 0 }})</button>
          }
        </div>
        <input class="select-sm" type="search" placeholder="Search number or reference..." [ngModel]="search()" (ngModelChange)="search.set($event)" (keydown.enter)="load()" aria-label="Search postings" />
      </div>
      <div class="table-scroll">
        <table class="tbl tbl-compact">
          <thead><tr><th>Number</th><th>Document</th><th>Source</th><th>ERP</th><th>Status</th><th>Tries</th><th>ERP No.</th><th>Created</th><th class="center">Actions</th></tr></thead>
          <tbody>
            @for (p of rows(); track p.id) {
              <tr class="clickable" [class.selected]="open()?.posting?.id === p.id" (click)="view(p)">
                <td>{{ p.number }}</td><td>{{ p.documentType }}</td><td>{{ p.sourceModule || '–' }} {{ p.sourceReference || p.sourceRecordId || '' }}</td>
                <td>{{ p.connectorCode }}</td>
                <td><span class="status" [class]="'status status--' + (tone[p.status] ?? 'n/a')">{{ p.status }}</span></td>
                <td>{{ p.attempts }}/{{ p.maxAttempts }}</td><td>{{ p.erpDocumentNumber || '–' }}</td><td class="nowrap">{{ when(p.createdAt) }}</td>
                <td class="center nowrap" (click)="$event.stopPropagation()">
                  @if (p.status === 'Pending') { <button type="button" class="link" [disabled]="live.saving()" (click)="act(p, 'post-now')">Send now</button> }
                  @if (p.status === 'Failed') { <button type="button" class="link" [disabled]="live.saving()" (click)="act(p, 'retry')">Retry</button> }
                  @if (p.status === 'Pending' || p.status === 'Failed') { <button type="button" class="link c-bad" [disabled]="live.saving()" (click)="act(p, 'cancel')">Cancel</button> }
                </td>
              </tr>
            } @empty { <tr><td colspan="9" class="empty">{{ live.emptyText('erp-postings', 'No documents have been posted to an ERP yet.') }}</td></tr> }
          </tbody>
        </table>
      </div>
      @if (open(); as d) {
        <div class="ep-detail">
          <div class="ep-head">
            <strong class="grow">{{ d.posting.number }} · {{ d.posting.documentType }} → {{ d.posting.connectorCode }}</strong>
            <button type="button" class="icon-btn" (click)="open.set(null)" aria-label="Close"><lucide-icon [img]="I.X" [size]="16" /></button>
          </div>
          @if (d.posting.lastError) { <p class="ep-err">Last error{{ d.posting.lastStatusCode ? ' (' + d.posting.lastStatusCode + ')' : '' }}: {{ d.posting.lastError }}</p> }
          <table class="tbl tbl-compact">
            <thead><tr><th>When</th><th>Status</th><th>By</th><th>Message</th></tr></thead>
            <tbody>
              @for (h of d.posting.history; track $index) { <tr><td class="nowrap">{{ when(h.at) }}</td><td>{{ h.status }}</td><td>{{ h.by || '–' }}</td><td>{{ h.message || '' }}</td></tr> }
            </tbody>
          </table>
          @if (d.request) { <h4>Request sent</h4><pre>{{ json(d.request) }}</pre> }
          <h4>Document</h4><pre>{{ json(d.payload) }}</pre>
        </div>
      }
    </section>
  `
})
export class ErpPostings {
  protected readonly live = inject(IntegrationApi);
  private readonly toast = inject(Toast);

  protected readonly I = { Send, X };
  protected readonly tone: Partial<Record<string, string>> = TONE;
  protected readonly when = (iso: string | null): string => (iso ? when(iso) : '–');
  protected readonly rows = signal<ApiPosting[]>([]);
  protected readonly counts = signal<Partial<Record<string, number>>>({});
  protected readonly statuses = signal<string[]>(['Pending', 'Posting', 'Posted', 'Failed', 'Cancelled']);
  protected readonly status = signal('');
  protected readonly search = signal('');
  protected readonly open = signal<ApiPostingDetail | null>(null);

  constructor() {
    this.live.read<{ statuses: string[] }>('erp-posting-options', 'erp/postings/options', (o) => this.statuses.set(o.statuses));
    this.load();
  }

  load(): void {
    const params: Record<string, string | number> = { limit: 100 };
    if (this.status()) params['status'] = this.status();
    if (this.search().trim()) params['search'] = this.search().trim();
    this.live.read<ApiPosting[]>('erp-postings', 'erp/postings', (rows) => this.rows.set(rows), params);
    this.live.read<Record<string, number>>('erp-posting-summary', 'erp/postings/summary', (c) => this.counts.set(c));
  }

  protected filter(s: string): void {
    this.status.set(s);
    this.load();
  }

  protected view(p: ApiPosting): void {
    this.live.read<ApiPostingDetail>('erp-posting', `erp/postings/${p.id}`, (d) => this.open.set(d));
  }

  protected act(p: ApiPosting, action: 'post-now' | 'retry' | 'cancel'): void {
    const call: Observable<ApiPosting> = this.live.post<ApiPosting>(`erp/postings/${p.id}/${action}`, action === 'cancel' ? { reason: 'Cancelled from ERP Integration' } : {});
    this.live.save(call, (r) => {
      this.toast.show(action === 'cancel' ? `${p.number} cancelled` : action === 'retry' ? `${p.number} will be sent again` : `${p.number}: ${r.status}`);
      if (this.open()?.posting.id === p.id) this.view(p);
    }, () => this.load());
  }

  protected json(v: unknown): string {
    return JSON.stringify(v, null, 2);
  }
}
