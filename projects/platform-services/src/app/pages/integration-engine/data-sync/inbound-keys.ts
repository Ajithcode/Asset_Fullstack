import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { KeyRound, LucideAngularModule, Plus, X } from 'lucide-angular';
import { Toast } from '../../../kit';
import { ApiJobRow, ApiPage, IntegrationApi, when } from '../integration-api';

/** GET api-keys: a key outside systems use to push records to inbound sync jobs (never the key itself) */
interface ApiKeyView {
  id: string; name: string; systemId: string | null; systemCode: string | null; keyPrefix: string; issuedAt: string; expiresAt: string | null; jobCodes: string[];
  allowedIps: string[]; lastUsedAt: string | null; lastUsedIp: string | null; uses: number; status: string | null; revokedAt: string | null; revokeReason: string | null;
}

/** A new or rotated key: the only time the key is shown */
interface ApiKeyIssued { apiKey: ApiKeyView; key: string; header: string; inboundPath: string }

interface KeyForm { name: string; jobCodes: string[]; allowedIps: string; expiresAt: string }

const BLANK: KeyForm = { name: '', jobCodes: [], allowedIps: '', expiresAt: '' };

/** Data Sync › Inbound keys (api mode): keys that let outside systems push records to inbound jobs; issue, rotate, revoke. */
@Component({
  selector: 'ie-inbound-keys',
  standalone: true,
  imports: [FormsModule, LucideAngularModule],
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../integration-common.css'],
  styles: [`
    .ik-head { display: flex; align-items: center; gap: 10px; margin-bottom: 12px; }
    .ik-form { display: grid; grid-template-columns: repeat(auto-fit, minmax(190px, 1fr)); gap: 10px; margin-bottom: 12px; padding: 12px; border: 1px solid var(--mp-border); border-radius: 10px; }
    .ik-form label { display: grid; gap: 4px; font-size: 12.5px; }
    .ik-form select[multiple] { height: 90px; }
    .ik-acts { display: flex; align-items: end; gap: 8px; }
    .ik-issued { margin-bottom: 12px; padding: 12px; border: 1px solid var(--mp-accent); border-radius: 10px; background: #faf8ff; font-size: 13px; }
    .ik-issued code { display: block; margin: 6px 0; padding: 6px 8px; background: #fff; border-radius: 6px; overflow-wrap: anywhere; }
  `],
  template: `
    <section class="card">
      <div class="ik-head">
        <h2 class="card-title grow"><lucide-icon [img]="I.KeyRound" [size]="20" />Inbound Keys ({{ rows().length }})</h2>
        <button type="button" class="btn btn-outline btn-sm" (click)="startIssue()"><lucide-icon [img]="I.Plus" [size]="15" />Issue Key</button>
      </div>
      <p class="muted">Outside systems send records to inbound sync jobs with one of these keys. A key is shown once, when it is issued or rotated.</p>

      @if (issued(); as k) {
        <div class="ik-issued">
          <div class="ik-head"><strong class="grow">Copy the key for {{ k.apiKey.name }} now – it won't be shown again</strong>
            <button type="button" class="icon-btn" (click)="issued.set(null)" aria-label="Close"><lucide-icon [img]="I.X" [size]="16" /></button></div>
          Header <code>{{ k.header }}: {{ k.key }}</code>
          Send records to <code>{{ k.inboundPath }}</code>
        </div>
      }

      @if (form(); as f) {
        <div class="ik-form">
          <label>Name * <input class="control" type="text" maxlength="150" [ngModel]="f.name" (ngModelChange)="patch({ name: $event })" /></label>
          <label>Inbound sync jobs *
            <select class="control" multiple [ngModel]="f.jobCodes" (ngModelChange)="patch({ jobCodes: $event })">
              @for (j of inboundJobs(); track j.code) { <option [value]="j.code">{{ j.code }} – {{ j.name }}</option> }
            </select>
          </label>
          <label>Allowed IPs (comma separated, empty: any) <input class="control" type="text" placeholder="10.0.0.0/24" [ngModel]="f.allowedIps" (ngModelChange)="patch({ allowedIps: $event })" /></label>
          <label>Expires on <input class="control" type="date" [ngModel]="f.expiresAt" (ngModelChange)="patch({ expiresAt: $event })" /></label>
          <div class="ik-acts">
            <button type="button" class="btn btn-primary btn-sm" [disabled]="live.saving()" (click)="issue()">Issue</button>
            <button type="button" class="btn btn-outline btn-sm" (click)="form.set(null)">Cancel</button>
          </div>
        </div>
      }

      @if (revoking(); as r) {
        <div class="inline ik-form">
          <span>Revoke {{ r.key.name }}:</span>
          <input class="select-sm grow" type="text" maxlength="300" placeholder="Reason (optional)" [ngModel]="r.reason" (ngModelChange)="revoking.set({ key: r.key, reason: $event })" />
          <button type="button" class="btn btn-danger btn-sm" [disabled]="live.saving()" (click)="revoke()">Revoke</button>
          <button type="button" class="btn btn-outline btn-sm" (click)="revoking.set(null)">Cancel</button>
        </div>
      }

      <div class="table-scroll">
        <table class="tbl tbl-compact">
          <thead><tr><th>Name</th><th>Key</th><th>Jobs</th><th>Allowed IPs</th><th>Expires</th><th>Last used</th><th>Uses</th><th>Status</th><th class="center">Actions</th></tr></thead>
          <tbody>
            @for (k of rows(); track k.id) {
              <tr>
                <td>{{ k.name }}</td><td><code>{{ k.keyPrefix }}…</code></td><td>{{ k.jobCodes.join(', ') }}</td><td>{{ k.allowedIps.length ? k.allowedIps.join(', ') : 'Any' }}</td>
                <td class="nowrap">{{ when(k.expiresAt) }}</td><td class="nowrap">{{ when(k.lastUsedAt) }}@if (k.lastUsedIp) { <div class="muted">{{ k.lastUsedIp }}</div> }</td>
                <td>{{ k.uses }}</td>
                <td><span class="status" [class]="'status status--' + (k.status === 'Active' ? 'green' : 'n/a')" [title]="k.revokeReason ?? ''">{{ k.status ?? '–' }}</span></td>
                <td class="center nowrap">
                  @if (k.status === 'Active') {
                    <button type="button" class="link" [disabled]="live.saving()" (click)="rotate(k)">Rotate</button>
                    <button type="button" class="link c-bad" (click)="revoking.set({ key: k, reason: '' })">Revoke</button>
                  }
                </td>
              </tr>
            } @empty { <tr><td colspan="9" class="empty">{{ live.emptyText('inbound-keys', 'No inbound keys issued yet.') }}</td></tr> }
          </tbody>
        </table>
      </div>
    </section>
  `
})
export class InboundKeys {
  protected readonly live = inject(IntegrationApi);
  private readonly toast = inject(Toast);

  protected readonly I = { KeyRound, Plus, X };
  protected readonly when = when;
  protected readonly rows = signal<ApiKeyView[]>([]);
  private readonly jobs = signal<ApiJobRow[]>([]);
  /** Keys push only to inbound jobs */
  protected readonly inboundJobs = computed(() => this.jobs().filter((j) => j.syncType === 'Inbound'));
  protected readonly form = signal<KeyForm | null>(null);
  protected readonly issued = signal<ApiKeyIssued | null>(null);
  protected readonly revoking = signal<{ key: ApiKeyView; reason: string } | null>(null);

  constructor() {
    this.live.read<ApiPage<ApiJobRow>>('inbound-key-jobs', 'sync/board', (p) => this.jobs.set(p.items), { pageSize: 200 });
    this.load();
  }

  load(): void {
    this.live.read<ApiKeyView[]>('inbound-keys', 'api-keys', (rows) => this.rows.set(rows));
  }

  protected startIssue(): void {
    this.form.set({ ...BLANK, jobCodes: [] });
  }

  protected patch(p: Partial<KeyForm>): void {
    this.form.update((f) => (f ? { ...f, ...p } : f));
  }

  protected issue(): void {
    const f = this.form();
    if (!f) return;
    if (!f.name.trim() || !f.jobCodes.length) { this.toast.show('Give the key a name and choose its inbound sync job(s)'); return; }
    const body = {
      name: f.name.trim(), jobCodes: f.jobCodes, allowedIps: f.allowedIps.split(',').map((ip) => ip.trim()).filter(Boolean),
      expiresAt: f.expiresAt ? new Date(`${f.expiresAt}T23:59:59`).toISOString() : null
    };
    this.live.save(this.live.post<ApiKeyIssued>('api-keys', body), (k) => { this.form.set(null); this.issued.set(k); }, () => this.load());
  }

  /** A new key replaces the old one at once (the old one stops working) */
  protected rotate(k: ApiKeyView): void {
    if (typeof confirm === 'function' && !confirm(`Rotate ${k.name}? The current key stops working at once.`)) return;
    this.live.save(this.live.post<ApiKeyIssued>(`api-keys/${k.id}/rotate`), (r) => this.issued.set(r), () => this.load());
  }

  protected revoke(): void {
    const r = this.revoking();
    if (!r) return;
    this.live.save(this.live.post(`api-keys/${r.key.id}/revoke`, { reason: r.reason.trim() || null }), () => {
      this.revoking.set(null);
      this.toast.show(`${r.key.name} revoked`);
    }, () => this.load());
  }
}
