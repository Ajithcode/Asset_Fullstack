import { HttpClient } from '@angular/common/http';
import { Component, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Link2, LucideAngularModule, Pencil, Plus, Trash2 } from 'lucide-angular';
import { Observable } from 'rxjs';
import { Toast } from '../../../kit';
import { platformApi, platformError } from '../../../shared/platform-api';

/** GET /bindings: which template a module uses at a point of its process */
interface ApiBinding {
  id: string; module: string; context: string; assetCategory: string | null; templateId: string; templateCode: string; templateName: string | null;
  templateVersion: number | null; mandatory: boolean; mustPass: boolean; active: boolean; notes: string | null;
}

interface LinkForm {
  id: string | null; module: string; context: string; assetCategory: string; templateCode: string; mandatory: boolean; mustPass: boolean; active: boolean; notes: string;
}

const API = platformApi('checklist-engine');
const BLANK: LinkForm = { id: null, module: '', context: '', assetCategory: '', templateCode: '', mandatory: true, mustPass: false, active: true, notes: '' };

/**
 * Process links (api mode): the checklist template each module starts at a point of its process (e.g. Maintenance ›
 * Work order close), optionally per asset category, and whether it is mandatory and must pass.
 */
@Component({
  selector: 'chk-process-links',
  standalone: true,
  imports: [FormsModule, LucideAngularModule],
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../checklist-common.css'],
  styles: [`
    .pl-head { display: flex; align-items: center; gap: 10px; margin-bottom: 12px; }
    .pl-form { display: grid; grid-template-columns: repeat(auto-fit, minmax(170px, 1fr)); gap: 10px; margin-bottom: 12px; padding: 12px; border: 1px solid var(--mp-border); border-radius: 10px; }
    .pl-form label { display: grid; gap: 4px; font-size: 12.5px; }
    .pl-form .check { display: inline-flex; }
    .pl-acts { display: flex; align-items: end; gap: 8px; }
  `],
  template: `
    <section class="card">
      <div class="pl-head">
        <h2 class="card-title grow"><lucide-icon [img]="I.Link2" [size]="20" />Process Links ({{ rows().length }})</h2>
        <select class="select-sm" [ngModel]="module()" (ngModelChange)="module.set($event); load()" aria-label="Module">
          <option value="">All modules</option>
          @for (m of modules(); track m) { <option [value]="m">{{ m }}</option> }
        </select>
        <button type="button" class="btn btn-outline btn-sm" (click)="edit(null)"><lucide-icon [img]="I.Plus" [size]="15" />Link Template</button>
      </div>
      <p class="muted">The template a module starts at each point of its process. Modules read these links when they open a checklist.</p>

      @if (form(); as f) {
        <div class="pl-form">
          <label>Module *
            <select class="control" [ngModel]="f.module" (ngModelChange)="patch({ module: $event })">
              <option value="">Choose</option>
              @for (m of modules(); track m) { <option [value]="m">{{ m }}</option> }
            </select>
          </label>
          <label>Process point * <input class="control" type="text" maxlength="100" placeholder="e.g. Work order close" [ngModel]="f.context" (ngModelChange)="patch({ context: $event })" /></label>
          <label>Asset category <input class="control" type="text" maxlength="100" placeholder="All" [ngModel]="f.assetCategory" (ngModelChange)="patch({ assetCategory: $event })" /></label>
          <label>Template *
            <select class="control" [ngModel]="f.templateCode" (ngModelChange)="patch({ templateCode: $event })">
              <option value="">Choose</option>
              @for (t of templates(); track t.code) { <option [value]="t.code">{{ t.code }} – {{ t.name }}</option> }
            </select>
          </label>
          <label>Notes <input class="control" type="text" maxlength="500" [ngModel]="f.notes" (ngModelChange)="patch({ notes: $event })" /></label>
          <div class="pl-acts">
            <label class="check"><input type="checkbox" [ngModel]="f.mandatory" (ngModelChange)="patch({ mandatory: $event })" /> Mandatory</label>
            <label class="check"><input type="checkbox" [ngModel]="f.mustPass" (ngModelChange)="patch({ mustPass: $event })" /> Must pass</label>
            <label class="check"><input type="checkbox" [ngModel]="f.active" (ngModelChange)="patch({ active: $event })" /> Active</label>
          </div>
          <div class="pl-acts">
            <button type="button" class="btn btn-primary btn-sm" [disabled]="saving()" (click)="save()">Save</button>
            <button type="button" class="btn btn-outline btn-sm" (click)="form.set(null)">Cancel</button>
          </div>
        </div>
      }

      <table class="tbl tbl-compact">
        <thead><tr><th>Module</th><th>Process point</th><th>Asset category</th><th>Template</th><th>Mandatory</th><th>Must pass</th><th>Status</th><th class="center">Actions</th></tr></thead>
        <tbody>
          @for (r of rows(); track r.id) {
            <tr>
              <td>{{ r.module }}</td><td>{{ r.context }}</td><td>{{ r.assetCategory || 'All' }}</td>
              <td>{{ r.templateCode }} – {{ r.templateName || '—' }}@if (r.templateVersion) { (v{{ r.templateVersion }}) }</td>
              <td>{{ r.mandatory ? 'Yes' : 'No' }}</td><td>{{ r.mustPass ? 'Yes' : 'No' }}</td>
              <td><span class="pill" [class.pill--green]="r.active">{{ r.active ? 'Active' : 'Inactive' }}</span></td>
              <td class="center">
                <button type="button" class="icon-btn" (click)="edit(r)" [attr.aria-label]="'Edit ' + r.context"><lucide-icon [img]="I.Pencil" [size]="16" /></button>
                <button type="button" class="icon-btn" (click)="remove(r)" [attr.aria-label]="'Delete ' + r.context"><lucide-icon [img]="I.Trash2" [size]="16" /></button>
              </td>
            </tr>
          } @empty {
            <tr><td colspan="8" class="empty">{{ loading() ? 'Loading…' : error() || 'No process links yet' }}</td></tr>
          }
        </tbody>
      </table>
    </section>
  `
})
export class ProcessLinks {
  private readonly http = inject(HttpClient);
  private readonly toast = inject(Toast);
  readonly modules = input.required<string[]>();
  readonly templates = input.required<{ code: string; name: string }[]>();

  protected readonly I = { Link2, Plus, Pencil, Trash2 };
  protected readonly rows = signal<ApiBinding[]>([]);
  protected readonly module = signal('');
  protected readonly loading = signal(false);
  protected readonly error = signal('');
  protected readonly saving = signal(false);
  protected readonly form = signal<LinkForm | null>(null);

  constructor() {
    if (typeof window !== 'undefined') this.load();
  }

  load(): void {
    this.loading.set(true);
    this.error.set('');
    const params: Record<string, string> = this.module() ? { module: this.module() } : {};
    this.http.get<ApiBinding[]>(`${API}/bindings`, { params }).subscribe({
      next: (rows) => { this.loading.set(false); this.rows.set(rows); },
      error: (e) => { this.loading.set(false); this.error.set(platformError(e)); }
    });
  }

  protected edit(r: ApiBinding | null): void {
    this.form.set(r ? {
      id: r.id, module: r.module, context: r.context, assetCategory: r.assetCategory ?? '', templateCode: r.templateCode, mandatory: r.mandatory, mustPass: r.mustPass,
      active: r.active, notes: r.notes ?? ''
    } : { ...BLANK, module: this.module() });
  }

  protected patch(p: Partial<LinkForm>): void {
    this.form.update((f) => (f ? { ...f, ...p } : f));
  }

  protected save(): void {
    const f = this.form();
    if (!f) return;
    if (!f.module || !f.context.trim() || !f.templateCode) { this.toast.show('Choose the module, process point and template'); return; }
    const body = {
      module: f.module, context: f.context.trim(), assetCategory: f.assetCategory.trim() || null, templateCode: f.templateCode, mandatory: f.mandatory, mustPass: f.mustPass,
      active: f.active, notes: f.notes.trim() || null
    };
    this.run(f.id ? this.http.put(`${API}/bindings/${f.id}`, body) : this.http.post(`${API}/bindings`, body), () => {
      this.form.set(null);
      this.toast.show(`${f.module} › ${f.context.trim()} linked to ${f.templateCode}`);
    });
  }

  protected remove(r: ApiBinding): void {
    if (typeof confirm === 'function' && !confirm(`Remove the link ${r.module} › ${r.context}?`)) return;
    this.run(this.http.delete(`${API}/bindings/${r.id}`), () => this.toast.show(`${r.module} › ${r.context} link removed`));
  }

  private run(call: Observable<unknown>, ok: () => void): void {
    if (this.saving()) return;
    this.saving.set(true);
    call.subscribe({
      next: () => { this.saving.set(false); ok(); this.load(); },
      error: (e) => { this.saving.set(false); this.toast.show(platformError(e)); }
    });
  }
}
