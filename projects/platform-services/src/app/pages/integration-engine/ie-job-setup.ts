import { Component, OnInit, computed, inject, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { LucideAngularModule, Plus, TriangleAlert, X } from 'lucide-angular';
import { Toast } from '../../kit';
import { ApiMapping, IntegrationApi, TRANSFORMS, transformHint } from './integration-api';

interface Row { asset360Field: string; externalField: string; transform: string; value: string; required: boolean }

/** Drawer: a sync job's field mapping, the field that identifies a record, and the system's calls it uses. */
@Component({
  selector: 'ie-job-setup',
  standalone: true,
  imports: [FormsModule, LucideAngularModule],
  styleUrls: ['../../shared/mnt-base.css', '../../kit/kit.css', './integration-common.css'],
  styles: ['.setup { width: min(860px, 100vw); } .setup .tbl td { padding: 6px 5px; vertical-align: top; } .setup .form-grid { margin-top: 18px; }'],
  template: `
    <div class="backdrop" (click)="closed.emit()"></div>
    <aside class="drawer setup" role="dialog" aria-modal="true" aria-label="Mapping and API setup">
      <div class="drawer-head">
        <h2 class="grow">Mapping &amp; API Setup{{ view() ? ' – ' + view()!.name : '' }}</h2>
        <button type="button" class="icon-btn" (click)="closed.emit()" aria-label="Close"><lucide-icon [img]="X" [size]="18" /></button>
      </div>
      <div class="drawer-body">
        @if (view(); as v) {
          @if (v.missing.length) {
            <p class="note note--warn"><lucide-icon [img]="TriangleAlert" [size]="16" /><span>Before it can run, this job needs {{ v.missing.join(', ') }}.</span></p>
          }
          <div class="table-scroll" style="margin-top: 12px">
            <table class="tbl tbl-compact">
              <thead><tr><th>Asset360 Field</th><th>External Field</th><th>Transformation</th><th>Value</th><th>Required</th><th></th></tr></thead>
              <tbody>
                @for (r of rows; track r; let k = $index) {
                  <tr>
                    <td><input class="control control-sm" list="ie-setup-fields" [class.invalid]="bad().has(k) && !r.asset360Field.trim()" [(ngModel)]="r.asset360Field" placeholder="assetCode" aria-label="Asset360 field" /></td>
                    <td><input class="control control-sm" [class.invalid]="bad().has(k) && !r.externalField.trim() && needsSource(r)" [(ngModel)]="r.externalField" placeholder="EQUIPMENT_ID" aria-label="External field" /></td>
                    <td><select class="control control-sm" [(ngModel)]="r.transform" aria-label="Transformation">@for (t of transforms; track t.key) { <option [value]="t.key">{{ t.label }}</option> }</select></td>
                    <td><input class="control control-sm" [(ngModel)]="r.value" [disabled]="!hint(r.transform)" [placeholder]="hint(r.transform)" [title]="hint(r.transform)" aria-label="Value" /></td>
                    <td class="center"><input type="checkbox" [(ngModel)]="r.required" aria-label="Required" /></td>
                    <td><button type="button" class="icon-btn" (click)="removeRow(k)" aria-label="Remove field"><lucide-icon [img]="X" [size]="16" /></button></td>
                  </tr>
                } @empty { <tr><td colspan="6" class="empty">No fields are mapped yet.</td></tr> }
              </tbody>
            </table>
          </div>
          <datalist id="ie-setup-fields">@for (f of v.asset360Fields; track f.key) { <option [value]="f.key">{{ f.label }}</option> }</datalist>
          <div class="inline" style="margin-top: 10px">
            <button type="button" class="btn btn-outline btn-sm" (click)="addRow()"><lucide-icon [img]="Plus" [size]="14" />Add Field</button>
            @if (unmapped().length) { <button type="button" class="link" (click)="addAll()">Add all {{ v.dataObject }} fields</button> }
          </div>
          @if (bad().size) { <p class="field-error">Every row needs an Asset360 field, and an external field unless its value is fixed.</p> }

          <div class="form-grid">
            <label class="field"><span class="field-label">Key Field</span>
              <input class="control" list="ie-setup-fields" [(ngModel)]="form.key" placeholder="The Asset360 field that identifies a record" />
            </label>
            @if (usesChangeTime()) {
              <label class="field"><span class="field-label">Change Time Field</span>
                <input class="control" list="ie-setup-fields" [(ngModel)]="form.changeField" placeholder="Holds when a record last changed" />
              </label>
              <label class="field"><span class="field-label">Change Time Parameter</span>
                <input class="control" [(ngModel)]="form.changeParam" placeholder="e.g. changedSince" />
                <span class="field-hint">Query parameter the last change time is sent in</span>
              </label>
            }
            @if (v.direction !== 'Outbound') {
              <div class="form-section">Read records from</div>
              <label class="field"><span class="field-label">Method</span><select class="control" [(ngModel)]="form.readMethod"><option>GET</option><option>POST</option></select></label>
              <label class="field"><span class="field-label">Path</span><input class="control" [(ngModel)]="form.readPath" placeholder="/employees" />
                <span class="field-hint">On the system's address. Leave empty when the system pushes its records in.</span></label>
              <label class="field"><span class="field-label">List Is At</span><input class="control" [(ngModel)]="form.listAt" placeholder="e.g. data.items (empty: the whole answer)" /></label>
            }
            @if (v.direction !== 'Inbound') {
              <div class="form-section">Send records to</div>
              <label class="field"><span class="field-label">Method</span><select class="control" [(ngModel)]="form.sendMethod"><option>POST</option><option>PUT</option><option>PATCH</option></select></label>
              <label class="field"><span class="field-label">Path</span><input class="control" [(ngModel)]="form.sendPath" placeholder="/employees/{{ '{' }}EMPID{{ '}' }}" />
                <span class="field-hint">Names in braces are filled from the external fields</span></label>
            }
          </div>
        } @else { <p class="empty">{{ api.emptyText('setup', 'This job could not be opened.') }}</p> }
      </div>
      <div class="drawer-foot">
        <button type="button" class="btn btn-outline" (click)="closed.emit()">Cancel</button>
        <button type="button" class="btn btn-primary" [disabled]="!view() || api.saving()" (click)="save()">Save Setup</button>
      </div>
    </aside>
  `
})
export class IeJobSetup implements OnInit {
  readonly jobId = input.required<string>();
  readonly closed = output<void>();
  readonly saved = output<void>();

  protected readonly api = inject(IntegrationApi);
  private readonly toast = inject(Toast);
  protected readonly X = X;
  protected readonly Plus = Plus;
  protected readonly TriangleAlert = TriangleAlert;
  protected readonly transforms = TRANSFORMS;
  protected readonly hint = transformHint;

  protected readonly view = signal<ApiMapping | null>(null);
  protected readonly bad = signal<Set<number>>(new Set());
  protected readonly usesChangeTime = computed(() => this.view()?.dataScope === 'Changed Records Only' || this.view()?.conflictRule === 'LatestUpdate');
  protected rows: Row[] = [];
  protected form = { key: '', changeField: '', changeParam: '', readMethod: 'GET', readPath: '', listAt: '', sendMethod: 'POST', sendPath: '' };

  ngOnInit(): void {
    this.api.read<ApiMapping>('setup', `sync/jobs/${this.jobId()}/mapping`, (v) => this.show(v));
  }

  private show(v: ApiMapping): void {
    this.view.set(v);
    this.rows = v.rows.map((r) => ({ asset360Field: r.asset360Field ?? '', externalField: r.externalField ?? '', transform: r.transform ?? 'None', value: r.value ?? '', required: r.required }));
    this.form = {
      key: v.keyField ?? v.asset360Fields.find((f) => f.key360)?.key ?? '', changeField: v.watermarkField ?? '', changeParam: v.watermarkParam ?? '', readMethod: v.read?.method ?? 'GET',
      readPath: v.read?.path ?? '', listAt: v.read?.listAt ?? '', sendMethod: v.send?.method ?? 'POST', sendPath: v.send?.path ?? ''
    };
  }

  /** Fields of the data object that no row maps yet */
  protected unmapped(): string[] {
    const used = new Set(this.rows.map((r) => r.asset360Field.trim()));
    return (this.view()?.asset360Fields ?? []).map((f) => f.key).filter((k) => !used.has(k));
  }

  protected addRow(field = ''): void {
    this.rows = [...this.rows, { asset360Field: field, externalField: '', transform: 'None', value: '', required: false }];
  }

  protected addAll(): void {
    this.unmapped().forEach((k) => this.addRow(k));
  }

  protected removeRow(index: number): void {
    this.rows = this.rows.filter((_, k) => k !== index);
    this.bad.set(new Set());
  }

  protected needsSource(r: Row): boolean {
    return !['Constant', 'Formula'].includes(r.transform);
  }

  protected save(): void {
    const rows = this.rows.filter((r) => r.asset360Field.trim() || r.externalField.trim() || r.value.trim());
    this.rows = rows;
    // An outbound row's target is the external field, so that one can't be left out
    const outbound = this.view()?.direction === 'Outbound';
    const incomplete = (r: Row) => (outbound ? !r.externalField.trim() || (!r.asset360Field.trim() && this.needsSource(r)) : !r.asset360Field.trim() || (!r.externalField.trim() && this.needsSource(r)));
    this.bad.set(new Set(rows.map((r, k) => (incomplete(r) ? k : -1)).filter((k) => k >= 0)));
    if (this.bad().size) return;
    const f = this.form;
    const body = {
      rows: rows.map((r) => ({
        asset360Field: r.asset360Field.trim() || null, externalField: r.externalField.trim() || null, transform: r.transform, value: transformHint(r.transform) ? r.value.trim() || null : null,
        required: r.required
      })),
      keyField: f.key.trim() || null, calls: { readMethod: f.readMethod, readPath: f.readPath, listAt: f.listAt, sendMethod: f.sendMethod, sendPath: f.sendPath },
      watermarkField: this.usesChangeTime() ? f.changeField.trim() : null, watermarkParam: this.usesChangeTime() ? f.changeParam.trim() : null
    };
    this.api.save(this.api.put<ApiMapping>(`sync/jobs/${this.jobId()}/mapping`, body), (v) => {
      this.toast.show(v.ready ? `${v.name} is set up` : `${v.name} saved – it still needs ${v.missing.join(', ')}`);
      this.saved.emit();
      this.closed.emit();
    });
  }
}
