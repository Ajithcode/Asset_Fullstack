import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { LucideAngularModule, Pencil, Plus, Trash2, Users } from 'lucide-angular';
import { Toast } from '../../../kit';
import { IntegrationApi, when } from '../integration-api';

/** GET catalogue-consumers: a system or partner allowed to call catalogue APIs */
interface ApiConsumer {
  id: string; code: string; name: string; type: string; organization: string | null; contactName: string | null; contactEmail: string | null;
  clientIdentifier: string | null; apiCodes: string[]; status: string; lastCallAt: string | null;
}

interface ConsumerForm {
  id: string | null; code: string; name: string; type: string; organization: string; contactName: string; contactEmail: string; clientIdentifier: string;
  apiCodes: string; status: string;
}

const BLANK: ConsumerForm = {
  id: null, code: '', name: '', type: '', organization: '', contactName: '', contactEmail: '', clientIdentifier: '', apiCodes: '', status: 'Active'
};

/** APIs › API Consumers (api mode): who may call the catalogue APIs, and which ones. */
@Component({
  selector: 'ie-api-consumers',
  standalone: true,
  imports: [FormsModule, LucideAngularModule],
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../integration-common.css'],
  styles: [`
    .ac-head { display: flex; align-items: center; gap: 10px; flex-wrap: wrap; margin-bottom: 12px; }
    .ac-form { display: grid; grid-template-columns: repeat(auto-fit, minmax(170px, 1fr)); gap: 10px; margin-bottom: 12px; padding: 12px; border: 1px solid var(--mp-border); border-radius: 10px; }
    .ac-form label { display: grid; gap: 4px; font-size: 12.5px; }
    .ac-acts { display: flex; align-items: end; gap: 8px; }
  `],
  template: `
    <section class="card">
      <div class="ac-head">
        <h2 class="card-title grow"><lucide-icon [img]="I.Users" [size]="20" />API Consumers ({{ rows().length }})</h2>
        <select class="select-sm" [ngModel]="status()" (ngModelChange)="status.set($event); load()" aria-label="Consumer status">
          <option value="">All statuses</option>
          @for (s of statuses(); track s) { <option [value]="s">{{ s }}</option> }
        </select>
        <button type="button" class="btn btn-outline btn-sm" (click)="edit(null)"><lucide-icon [img]="I.Plus" [size]="15" />Add Consumer</button>
      </div>

      @if (form(); as f) {
        <div class="ac-form">
          <label>Code <input class="control" type="text" maxlength="30" [disabled]="!!f.id" placeholder="Numbered when empty" [ngModel]="f.code" (ngModelChange)="patch({ code: $event })" /></label>
          <label>Name * <input class="control" type="text" maxlength="150" [ngModel]="f.name" (ngModelChange)="patch({ name: $event })" /></label>
          <label>Type *
            <select class="control" [ngModel]="f.type" (ngModelChange)="patch({ type: $event })">
              @for (t of types(); track t) { <option [value]="t">{{ t }}</option> }
            </select>
          </label>
          <label>Organization <input class="control" type="text" maxlength="150" [ngModel]="f.organization" (ngModelChange)="patch({ organization: $event })" /></label>
          <label>Contact name <input class="control" type="text" maxlength="150" [ngModel]="f.contactName" (ngModelChange)="patch({ contactName: $event })" /></label>
          <label>Contact email <input class="control" type="email" [ngModel]="f.contactEmail" (ngModelChange)="patch({ contactEmail: $event })" /></label>
          <label>Client ID <input class="control" type="text" maxlength="150" [ngModel]="f.clientIdentifier" (ngModelChange)="patch({ clientIdentifier: $event })" /></label>
          <label>APIs allowed (codes, comma separated) <input class="control" type="text" [ngModel]="f.apiCodes" (ngModelChange)="patch({ apiCodes: $event })" /></label>
          <label>Status
            <select class="control" [ngModel]="f.status" (ngModelChange)="patch({ status: $event })">
              @for (s of statuses(); track s) { <option [value]="s">{{ s }}</option> }
            </select>
          </label>
          <div class="ac-acts">
            <button type="button" class="btn btn-primary btn-sm" [disabled]="live.saving()" (click)="save()">Save</button>
            <button type="button" class="btn btn-outline btn-sm" (click)="form.set(null)">Cancel</button>
          </div>
        </div>
      }

      <div class="table-scroll">
        <table class="tbl tbl-compact">
          <thead><tr><th>Code</th><th>Name</th><th>Type</th><th>Organization</th><th>Contact</th><th>APIs</th><th>Last call</th><th>Status</th><th class="center">Actions</th></tr></thead>
          <tbody>
            @for (c of rows(); track c.id) {
              <tr>
                <td>{{ c.code }}</td><td>{{ c.name }}</td><td>{{ c.type }}</td><td>{{ c.organization || '–' }}</td>
                <td>{{ c.contactName || '–' }}@if (c.contactEmail) { <div class="muted">{{ c.contactEmail }}</div> }</td>
                <td>{{ c.apiCodes.length ? c.apiCodes.join(', ') : 'All' }}</td><td class="nowrap">{{ when(c.lastCallAt) }}</td>
                <td><span class="status" [class]="'status status--' + (c.status === 'Active' ? 'green' : 'n/a')">{{ c.status }}</span></td>
                <td class="center nowrap">
                  <button type="button" class="icon-btn" (click)="edit(c)" [attr.aria-label]="'Edit ' + c.name"><lucide-icon [img]="I.Pencil" [size]="16" /></button>
                  <button type="button" class="icon-btn" (click)="remove(c)" [attr.aria-label]="'Delete ' + c.name"><lucide-icon [img]="I.Trash2" [size]="16" /></button>
                </td>
              </tr>
            } @empty { <tr><td colspan="9" class="empty">{{ live.emptyText('api-consumers', 'No API consumers yet.') }}</td></tr> }
          </tbody>
        </table>
      </div>
    </section>
  `
})
export class ApiConsumers {
  protected readonly live = inject(IntegrationApi);
  private readonly toast = inject(Toast);

  protected readonly I = { Users, Plus, Pencil, Trash2 };
  protected readonly when = when;
  protected readonly rows = signal<ApiConsumer[]>([]);
  protected readonly types = signal<string[]>([]);
  protected readonly statuses = signal<string[]>(['Active', 'Inactive']);
  protected readonly status = signal('');
  protected readonly form = signal<ConsumerForm | null>(null);

  constructor() {
    this.live.read<{ types: string[]; statuses: string[] }>('api-consumer-options', 'catalogue-consumers/options', (o) => { this.types.set(o.types); this.statuses.set(o.statuses); });
    this.load();
  }

  load(): void {
    this.live.read<ApiConsumer[]>('api-consumers', 'catalogue-consumers', (rows) => this.rows.set(rows), this.status() ? { status: this.status() } : {});
  }

  protected edit(c: ApiConsumer | null): void {
    if (!c) { this.form.set({ ...BLANK, type: this.types()[0] ?? '' }); return; }
    // The latest copy, in case it changed since the list was read
    this.live.read<ApiConsumer>('api-consumer', `catalogue-consumers/${c.id}`, (x) => this.form.set({
      id: x.id, code: x.code, name: x.name, type: x.type, organization: x.organization ?? '', contactName: x.contactName ?? '', contactEmail: x.contactEmail ?? '',
      clientIdentifier: x.clientIdentifier ?? '', apiCodes: x.apiCodes.join(', '), status: x.status
    }));
  }

  protected patch(p: Partial<ConsumerForm>): void {
    this.form.update((f) => (f ? { ...f, ...p } : f));
  }

  protected save(): void {
    const f = this.form();
    if (!f) return;
    if (!f.name.trim()) { this.toast.show('Give the consumer a name'); return; }
    const clean = (v: string): string | null => v.trim() || null;
    const body = {
      code: f.id ? null : clean(f.code), name: f.name.trim(), type: f.type, organization: clean(f.organization), contactName: clean(f.contactName),
      contactEmail: clean(f.contactEmail), clientIdentifier: clean(f.clientIdentifier), apiCodes: f.apiCodes.split(',').map((c) => c.trim()).filter(Boolean), status: f.status
    };
    this.live.save(f.id ? this.live.put(`catalogue-consumers/${f.id}`, body) : this.live.post('catalogue-consumers', body), () => {
      this.form.set(null);
      this.toast.show(`${f.name.trim()} saved`);
    }, () => this.load());
  }

  protected remove(c: ApiConsumer): void {
    if (typeof confirm === 'function' && !confirm(`Delete the API consumer ${c.code} ${c.name}?`)) return;
    this.live.save(this.live.remove(`catalogue-consumers/${c.id}`), () => this.toast.show(`${c.name} deleted`), () => this.load());
  }
}
