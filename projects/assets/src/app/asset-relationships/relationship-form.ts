import { Component, EventEmitter, HostListener, Input, OnChanges, Output } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { LucideAngularModule, ArrowLeftRight, ArrowRight, CircleAlert, Paperclip, X } from 'lucide-angular';
import { TODAY, findAsset, toIsoDate } from 'shared-ui';
import {
  CRITICALITIES, CURRENT_USER, DEPARTMENTS, DEPENDENCY_TYPES, OWNERS, REGISTER, RELATIONSHIP_TYPES, Relationship, RelationshipInput, STATUSES,
  nextCode, relType, saveRelationship, siteOf,
} from './relationships.data';

/** Add / Edit Relationship: basic, operational and supporting information, saved only when the business rules pass. */
@Component({
  selector: 'app-relationship-form',
  standalone: true,
  imports: [CommonModule, FormsModule, LucideAngularModule],
  template: `
    <div *ngIf="open" class="rf-overlay" (click)="close()">
      <form class="rf-modal" role="dialog" aria-modal="true" aria-labelledby="rf-title" (click)="$event.stopPropagation()" (ngSubmit)="save()">
        <div class="rf-head">
          <h2 id="rf-title">{{ record ? 'Edit Relationship · ' + record.code : 'Add Relationship' }}</h2>
          <button type="button" class="rf-x" (click)="close()" aria-label="Close"><lucide-icon [img]="icons.X" [size]="18"></lucide-icon></button>
        </div>
        <div class="rf-body">
          <!-- A. Basic -->
          <fieldset class="rf-group">
            <legend>Basic relationship information</legend>
            <div class="rf-grid">
              <label class="rf-field"><span>Relationship ID</span><input class="rf-control" [value]="record?.code ?? newCode" disabled /></label>
              <label class="rf-field"><span>Status <em>*</em></span><select class="rf-control" [(ngModel)]="f.status" name="status"><option *ngFor="let s of statuses" [value]="s">{{ s }}</option></select></label>
              <label class="rf-field"><span>Source asset <em>*</em></span>
                <input class="rf-control" list="rf-assets" [(ngModel)]="sourceText" name="src" (ngModelChange)="pick('source', $event)" placeholder="Search asset ID or name" autocomplete="off" /></label>
              <label class="rf-field"><span>Relationship type <em>*</em></span>
                <select class="rf-control" [(ngModel)]="f.type" name="type" (ngModelChange)="onType()"><option *ngFor="let t of types" [value]="t.code">{{ t.name }}</option></select></label>
              <label class="rf-field"><span>Target asset <em>*</em></span>
                <input class="rf-control" list="rf-assets" [(ngModel)]="targetText" name="tgt" (ngModelChange)="pick('target', $event)" placeholder="Search asset ID or name" autocomplete="off" /></label>
              <div class="rf-read" aria-live="polite">
                <lucide-icon [img]="type.directional ? icons.ArrowRight : icons.ArrowLeftRight" [size]="16"></lucide-icon>
                <span *ngIf="f.source && f.target; else hint"><b>{{ f.source }}</b> {{ type.name }} <b>{{ f.target }}</b><br /><small><b>{{ f.target }}</b> {{ type.inverse }} <b>{{ f.source }}</b></small></span>
                <ng-template #hint><span>{{ type.directional ? 'Directional' : 'Bidirectional' }} · e.g. {{ type.example }}<span *ngIf="type.sourceTypes.length"> · source: {{ type.sourceTypes.join(', ') }}</span></span></ng-template>
              </div>
            </div>
            <datalist id="rf-assets"><option *ngFor="let a of assets" [value]="a.tag + ' · ' + a.name"></option></datalist>
            <label class="rf-field"><span>Description</span><textarea class="rf-control" rows="2" [(ngModel)]="f.description" name="desc"></textarea></label>
          </fieldset>

          <!-- B. Operational -->
          <fieldset class="rf-group">
            <legend>Operational information</legend>
            <div class="rf-grid">
              <label class="rf-field"><span>Relationship criticality <em *ngIf="type.impact">*</em></span>
                <select class="rf-control" [(ngModel)]="f.criticality" name="crit"><option value="">—</option><option *ngFor="let c of criticalities" [value]="c">{{ c }}</option></select></label>
              <label class="rf-field" *ngIf="type.dependency"><span>Dependency type <em>*</em></span>
                <select class="rf-control" [(ngModel)]="f.dependency" name="dep"><option value="">Select</option><option *ngFor="let d of dependencies" [value]="d">{{ d }}</option></select></label>
              <label class="rf-field"><span>Effective from</span><input class="rf-control" type="date" [(ngModel)]="f.effectiveFrom" name="from" /></label>
              <label class="rf-field"><span>Effective to</span><input class="rf-control" type="date" [(ngModel)]="f.effectiveTo" name="to" /></label>
              <label class="rf-field"><span>Site / facility</span><input class="rf-control" [value]="site || 'Derived from the selected assets'" disabled /></label>
              <label class="rf-field"><span>Responsible department</span>
                <select class="rf-control" [(ngModel)]="f.department" name="dept"><option value="">—</option><option *ngFor="let d of departments" [value]="d">{{ d }}</option></select></label>
              <label class="rf-field"><span>Relationship owner</span>
                <select class="rf-control" [(ngModel)]="f.owner" name="owner"><option value="">—</option><option *ngFor="let o of owners" [value]="o">{{ o }}</option></select></label>
            </div>
            <label class="rf-field"><span>Operational impact</span><textarea class="rf-control" rows="2" [(ngModel)]="f.impactNote" name="impact" placeholder="What happens to the target if the source fails"></textarea></label>
          </fieldset>

          <!-- C. Supporting -->
          <fieldset class="rf-group">
            <legend>Supporting information</legend>
            <div class="rf-grid">
              <label class="rf-field"><span>Reference documents</span>
                <span class="rf-file"><lucide-icon [img]="icons.Paperclip" [size]="15"></lucide-icon><input type="file" multiple (change)="addFiles($event)" /></span></label>
              <label class="rf-field"><span>Diagram / drawing (file or link)</span><input class="rf-control" [(ngModel)]="f.drawing" name="drawing" placeholder="e.g. SLD-HO-01 rev C or a link" /></label>
            </div>
            <ul *ngIf="f.documents.length" class="rf-docs">
              <li *ngFor="let d of f.documents; let i = index">{{ d }} <button type="button" (click)="f.documents.splice(i, 1)" [attr.aria-label]="'Remove ' + d"><lucide-icon [img]="icons.X" [size]="13"></lucide-icon></button></li>
            </ul>
            <label class="rf-field"><span>Remarks</span><textarea class="rf-control" rows="2" [(ngModel)]="f.remarks" name="remarks"></textarea></label>
            <p class="rf-audit">{{ record ? 'Created by ' + record.createdBy + ' · ' + stamp(record.createdAt) + ' · last modified by ' + record.modifiedBy + ' · ' + stamp(record.modifiedAt) : 'Created by ' + user + ' when saved' }}</p>
          </fieldset>
          <p *ngIf="error" class="rf-error" role="alert"><lucide-icon [img]="icons.CircleAlert" [size]="15"></lucide-icon>{{ error }}</p>
        </div>
        <div class="rf-foot"><button type="button" class="rf-btn" (click)="close()">Cancel</button><button type="submit" class="rf-btn rf-btn--primary">{{ record ? 'Save Changes' : 'Add Relationship' }}</button></div>
      </form>
    </div>
  `,
  styles: [`
    .rf-overlay { position: fixed; inset: 0; z-index: 10001; display: flex; align-items: center; justify-content: center; padding: 16px; background: rgba(15, 23, 42, 0.45); font-family: var(--piq-font, 'Red Hat Display', sans-serif); }
    .rf-modal { display: flex; flex-direction: column; width: 100%; max-width: 780px; max-height: calc(100vh - 32px); border-radius: 12px; background: #fff; color: #111827; box-shadow: 0 20px 50px rgba(15, 23, 42, 0.25); }
    .rf-head { display: flex; align-items: center; justify-content: space-between; padding: 14px 18px; border-bottom: 1px solid #e5e7eb; }
    .rf-head h2 { margin: 0; font-size: 17px; font-weight: 800; color: #1e1b4b; }
    .rf-x { display: grid; place-items: center; width: 32px; height: 32px; border: 0; border-radius: 6px; background: none; color: #374151; cursor: pointer; }
    .rf-x:hover { background: #f3f4f6; }
    .rf-body { display: flex; flex-direction: column; gap: 14px; min-height: 0; padding: 14px 18px; overflow-y: auto; font-size: 13.5px; }
    .rf-group { display: flex; flex-direction: column; gap: 10px; margin: 0; padding: 12px 14px 14px; border: 1px solid #ece9f5; border-radius: 10px; }
    .rf-group legend { padding: 0 6px; font-size: 13px; font-weight: 800; color: #4f2bd8; }
    .rf-grid { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 10px 14px; }
    .rf-field { display: flex; flex-direction: column; gap: 5px; min-width: 0; }
    .rf-field > span { font-size: 12.5px; font-weight: 600; color: #374151; }
    .rf-field em { color: #dc2626; font-style: normal; }
    .rf-control { min-height: 38px; padding: 8px 10px; border: 1px solid #d1d5db; border-radius: 7px; background: #fff; font: inherit; font-size: 13.5px; color: #111827; }
    .rf-control:focus { outline: 2px solid #c9bdf7; border-color: #4f2bd8; }
    .rf-control:disabled { background: #f9fafb; color: #6b7280; }
    textarea.rf-control { resize: vertical; }
    .rf-read { display: flex; align-items: flex-start; gap: 8px; padding: 9px 10px; border-radius: 8px; background: #f6f3ff; color: #3b2a8a; font-size: 13px; align-self: end; }
    .rf-read small { color: #6b5bb5; }
    .rf-file { display: flex; align-items: center; gap: 8px; min-height: 38px; padding: 0 10px; border: 1px dashed #c9bdf7; border-radius: 7px; color: #4f2bd8; }
    .rf-file input { min-width: 0; font: inherit; font-size: 12.5px; }
    .rf-docs { display: flex; flex-wrap: wrap; gap: 6px; margin: 0; padding: 0; list-style: none; }
    .rf-docs li { display: inline-flex; align-items: center; gap: 4px; padding: 3px 8px; border-radius: 6px; background: #f3f4f6; font-size: 12.5px; }
    .rf-docs button { display: grid; place-items: center; border: 0; background: none; color: #6b7280; cursor: pointer; }
    .rf-audit { margin: 0; font-size: 12px; color: #6b7280; }
    .rf-error { display: flex; align-items: center; gap: 6px; margin: 0; padding: 8px 10px; border-radius: 7px; background: #fde4e4; color: #b91c1c; font-size: 13px; }
    .rf-foot { display: flex; justify-content: flex-end; gap: 10px; padding: 12px 18px; border-top: 1px solid #e5e7eb; }
    .rf-btn { height: 38px; padding: 0 16px; border: 1px solid #c9bdf7; border-radius: 7px; background: #fff; color: #4f2bd8; font: inherit; font-size: 14px; font-weight: 600; cursor: pointer; }
    .rf-btn:hover { background: #f3f0ff; }
    .rf-btn--primary { border-color: #4f2bd8; background: #4f2bd8; color: #fff; }
    .rf-btn--primary:hover { background: #4122b8; }
    @media (max-width: 640px) { .rf-grid { grid-template-columns: 1fr; } }
  `],
})
export class RelationshipForm implements OnChanges {
  readonly icons = { ArrowLeftRight, ArrowRight, CircleAlert, Paperclip, X };
  readonly assets = REGISTER;
  readonly types = RELATIONSHIP_TYPES;
  readonly statuses = STATUSES;
  readonly criticalities = CRITICALITIES;
  readonly dependencies = DEPENDENCY_TYPES;
  readonly departments = DEPARTMENTS;
  readonly owners = OWNERS;
  readonly user = CURRENT_USER;

  @Input() open = false;
  /** Relationship to edit; null adds a new one. */
  @Input() record: Relationship | null = null;
  /** New relationship from an asset (its source preselected). */
  @Input() sourceTag = '';
  @Output() closed = new EventEmitter<void>();
  @Output() saved = new EventEmitter<string>();

  f: RelationshipInput = this.blank();
  sourceText = '';
  targetText = '';
  newCode = '';
  error = '';

  ngOnChanges(): void {
    if (!this.open) return;
    this.error = '';
    this.newCode = nextCode();
    const r = this.record;
    this.f = r
      ? {
          source: r.source, type: r.type, target: r.target, description: r.description, status: r.status, criticality: r.criticality, dependency: r.dependency,
          impactNote: r.impactNote, effectiveFrom: r.effectiveFrom, effectiveTo: r.effectiveTo, department: r.department, owner: r.owner,
          documents: [...r.documents], drawing: r.drawing, remarks: r.remarks,
        }
      : { ...this.blank(), source: this.sourceTag };
    this.sourceText = this.label(this.f.source);
    this.targetText = this.label(this.f.target);
  }

  private blank(): RelationshipInput {
    return {
      source: '', type: RELATIONSHIP_TYPES[0].code, target: '', description: '', status: 'Active', criticality: '', dependency: '', impactNote: '',
      effectiveFrom: toIsoDate(TODAY), effectiveTo: '', department: '', owner: CURRENT_USER, documents: [], drawing: '', remarks: '',
    };
  }

  get type() {
    return relType(this.f.type);
  }

  get site(): string {
    return this.f.source && this.f.target ? siteOf(this.f) : findAsset(this.f.source)?.site ?? '';
  }

  private label(tag: string): string {
    const a = findAsset(tag);
    return a ? `${a.tag} · ${a.name}` : '';
  }

  /** Searchable selector: the typed / picked text resolves to a registered asset tag. */
  pick(side: 'source' | 'target', text: string): void {
    const tag = text.split('·')[0].trim();
    this.f[side] = findAsset(tag)?.tag ?? '';
  }

  onType(): void {
    if (!this.type.dependency) this.f.dependency = '';
    if (this.type.code === 'BACKUP_FOR' && !this.f.dependency) this.f.dependency = 'Redundant / Backup Dependency';
  }

  addFiles(e: Event): void {
    const input = e.target as HTMLInputElement;
    for (const file of Array.from(input.files ?? [])) if (!this.f.documents.includes(file.name)) this.f.documents.push(file.name);
    input.value = '';
  }

  stamp(s: string): string {
    return s.replace('T', ' ');
  }

  save(): void {
    if (!this.f.source && this.sourceText) return void (this.error = 'Choose the source asset from the list of registered assets.');
    if (!this.f.target && this.targetText) return void (this.error = 'Choose the target asset from the list of registered assets.');
    const res = saveRelationship(this.f, this.record?.id ?? null);
    this.error = res.error;
    if (res.error || !res.record) return;
    this.saved.emit(this.record ? `${res.record.code} updated.` : `${res.record.code} added: ${res.record.source} ${relType(res.record.type).name} ${res.record.target}.`);
    this.close();
  }

  @HostListener('document:keydown.escape')
  close(): void {
    if (this.open) this.closed.emit();
  }
}
