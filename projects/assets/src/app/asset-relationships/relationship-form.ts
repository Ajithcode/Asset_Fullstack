import { Component, EventEmitter, HostListener, Input, OnChanges, Output, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { HttpErrorResponse } from '@angular/common/http';
import { Observable, switchMap } from 'rxjs';
import { LucideAngularModule, ArrowLeftRight, ArrowRight, CircleAlert, X } from 'lucide-angular';
import {
  AssetRelationshipService,
  RegisteredAsset,
  SubAssetRef,
  subAssetKey,
  toSubAssetRef,
} from '../asset-relationship-list/asset-relationship.service';
import { DIRECTIONS, RelationshipRow, STATUSES, relType } from './relationships.model';

interface FormValue {
  /** Asset IDs of the main (source) and sub (target) asset. */
  source: string;
  target: string;
  type: string;
  direction: string;
  status: string;
  effectiveFrom: string;
  effectiveTo: string;
  description: string;
  reference: string;
  remarks: string;
}

/**
 * Add / Edit Relationship. Add: POST /api/asset-relationships (the link is merged into the main asset's record).
 * Edit: GET /api/asset-relationships/{id} then PUT the full sub asset list with this link changed (read-before-PUT).
 */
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
              <label class="rf-field"><span>Relationship ID</span><input class="rf-control" [value]="record?.code ?? 'Assigned when saved'" disabled /></label>
              <label class="rf-field"><span>Status <em>*</em></span><select class="rf-control" [(ngModel)]="f.status" name="status"><option *ngFor="let s of statuses" [value]="s">{{ s }}</option></select></label>
              <label class="rf-field"><span>Source (main) asset <em>*</em></span>
                <input class="rf-control" list="rf-assets" [(ngModel)]="sourceText" name="src" (ngModelChange)="pick('source', $event)" [disabled]="!!record" placeholder="Search asset tag or name" autocomplete="off" /></label>
              <label class="rf-field"><span>Relationship type <em>*</em></span>
                <select class="rf-control" [(ngModel)]="f.type" name="type"><option *ngFor="let t of types" [value]="t">{{ t }}</option></select></label>
              <label class="rf-field"><span>Target (sub) asset <em>*</em></span>
                <input class="rf-control" list="rf-assets" [(ngModel)]="targetText" name="tgt" (ngModelChange)="pick('target', $event)" [disabled]="!!record" placeholder="Search asset tag or name" autocomplete="off" /></label>
              <div class="rf-read" aria-live="polite">
                <lucide-icon [img]="reading.directional ? icons.ArrowRight : icons.ArrowLeftRight" [size]="16"></lucide-icon>
                <span *ngIf="sourceTagLabel && targetTag; else hint"><b>{{ sourceTagLabel }}</b> {{ reading.name }} <b>{{ targetTag }}</b><br /><small><b>{{ targetTag }}</b> {{ reading.inverse }} <b>{{ sourceTagLabel }}</b></small></span>
                <ng-template #hint><span>{{ reading.directional ? 'Directional' : 'Bidirectional' }} · {{ f.type || 'choose a type' }}</span></ng-template>
              </div>
            </div>
            <datalist id="rf-assets"><option *ngFor="let a of assets" [value]="label(a)"></option></datalist>
            <p *ngIf="record" class="rf-audit">Source and target are fixed for a saved link: deactivate it and add a new one to link other assets.</p>
            <label class="rf-field"><span>Description</span><textarea class="rf-control" rows="2" [(ngModel)]="f.description" name="desc"></textarea></label>
          </fieldset>

          <!-- B. Operational -->
          <fieldset class="rf-group">
            <legend>Operational information</legend>
            <div class="rf-grid">
              <label class="rf-field"><span>Direction</span>
                <select class="rf-control" [(ngModel)]="f.direction" name="dir"><option *ngFor="let d of directions" [value]="d">{{ d }}</option></select></label>
              <label class="rf-field"><span>Site / facility</span><input class="rf-control" [value]="site || 'Derived from the selected assets'" disabled /></label>
              <label class="rf-field"><span>Effective from</span><input class="rf-control" type="date" [(ngModel)]="f.effectiveFrom" name="from" /></label>
              <label class="rf-field"><span>Effective to</span><input class="rf-control" type="date" [(ngModel)]="f.effectiveTo" name="to" /></label>
            </div>
          </fieldset>

          <!-- C. Supporting -->
          <fieldset class="rf-group">
            <legend>Supporting information</legend>
            <label class="rf-field"><span>Reference (document, drawing or link)</span><input class="rf-control" [(ngModel)]="f.reference" name="reference" placeholder="e.g. a drawing number or a link" /></label>
            <label class="rf-field"><span>Remarks</span><textarea class="rf-control" rows="2" [(ngModel)]="f.remarks" name="remarks"></textarea></label>
            <p class="rf-audit">{{ record ? 'Created by ' + (record.createdBy || '—') + ' · ' + stamp(record.createdAt) + ' · last modified by ' + (record.modifiedBy || '—') + ' · ' + stamp(record.modifiedAt) : 'Created by you when saved' }}</p>
          </fieldset>
          <p *ngIf="error" class="rf-error" role="alert"><lucide-icon [img]="icons.CircleAlert" [size]="15"></lucide-icon>{{ error }}</p>
        </div>
        <div class="rf-foot">
          <button type="button" class="rf-btn" (click)="close()">Cancel</button>
          <button type="submit" class="rf-btn rf-btn--primary" [disabled]="saving">{{ saving ? 'Saving…' : record ? 'Save Changes' : 'Add Relationship' }}</button>
        </div>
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
    .rf-audit { margin: 0; font-size: 12px; color: #6b7280; }
    .rf-error { display: flex; align-items: center; gap: 6px; margin: 0; padding: 8px 10px; border-radius: 7px; background: #fde4e4; color: #b91c1c; font-size: 13px; }
    .rf-foot { display: flex; justify-content: flex-end; gap: 10px; padding: 12px 18px; border-top: 1px solid #e5e7eb; }
    .rf-btn { height: 38px; padding: 0 16px; border: 1px solid #c9bdf7; border-radius: 7px; background: #fff; color: #4f2bd8; font: inherit; font-size: 14px; font-weight: 600; cursor: pointer; }
    .rf-btn:hover { background: #f3f0ff; }
    .rf-btn:disabled { opacity: 0.6; cursor: default; }
    .rf-btn--primary { border-color: #4f2bd8; background: #4f2bd8; color: #fff; }
    .rf-btn--primary:hover { background: #4122b8; }
    @media (max-width: 640px) { .rf-grid { grid-template-columns: 1fr; } }
  `],
})
export class RelationshipForm implements OnChanges {
  private readonly api = inject(AssetRelationshipService);
  readonly icons = { ArrowLeftRight, ArrowRight, CircleAlert, X };
  readonly statuses = STATUSES;
  readonly directions = DIRECTIONS;

  @Input() open = false;
  /** Link to edit; null adds a new one. */
  @Input() record: RelationshipRow | null = null;
  /** New relationship from an asset: its Asset ID or tag preselected as source. */
  @Input() sourceTag = '';
  /** Registered assets for the pickers (GET /api/asset-registrations). */
  @Input() assets: RegisteredAsset[] = [];
  /** Relationship types from GET /api/asset-relationships/types. */
  @Input() types: string[] = [];
  /** Saved links, to refuse a duplicate before calling the API. */
  @Input() existing: RelationshipRow[] = [];
  @Output() closed = new EventEmitter<void>();
  @Output() saved = new EventEmitter<string>();

  f: FormValue = this.blank();
  sourceText = '';
  targetText = '';
  error = '';
  saving = false;

  ngOnChanges(): void {
    if (!this.open) return;
    this.error = '';
    this.saving = false;
    const r = this.record;
    if (r) {
      this.f = {
        source: r.sourceId, target: r.targetId ?? '', type: r.type, direction: r.direction, status: r.status, effectiveFrom: r.effectiveFrom,
        effectiveTo: r.effectiveTo, description: r.description, reference: r.reference, remarks: r.remarks,
      };
      this.sourceText = `${r.source} · ${r.sourceName}`;
      this.targetText = `${r.target} · ${r.targetName}`;
      return;
    }
    const src = this.find(this.sourceTag);
    this.f = { ...this.blank(), source: src?.id ?? '' };
    this.sourceText = src ? this.label(src) : '';
    this.targetText = '';
  }

  private blank(): FormValue {
    return {
      source: '', target: '', type: this.types[0] ?? '', direction: 'Child', status: 'Active', effectiveFrom: new Date().toISOString().slice(0, 10),
      effectiveTo: '', description: '', reference: '', remarks: '',
    };
  }

  get reading() {
    return relType(this.f.type);
  }

  /** Tag shown for the chosen source / target. */
  get sourceTagLabel(): string {
    return this.sourceTagOf();
  }

  private sourceTagOf(): string {
    if (this.record) return this.record.source;
    const a = this.assets.find((x) => x.id === this.f.source);
    return a ? a.assetTag || a.id : '';
  }

  get targetTag(): string {
    if (this.record) return this.record.target;
    const a = this.assets.find((x) => x.id === this.f.target);
    return a ? a.assetTag || a.id : '';
  }

  get site(): string {
    if (this.record) return [...new Set([this.record.sourceLocation, this.record.targetLocation].filter(Boolean))].join(' / ');
    const locs = [this.f.source, this.f.target].map((id) => this.assets.find((a) => a.id === id)?.location ?? '').filter(Boolean);
    return [...new Set(locs)].join(' / ');
  }

  label(a: RegisteredAsset): string {
    return `${a.assetTag || a.id} · ${a.name}`;
  }

  private find(idOrTag: string): RegisteredAsset | undefined {
    const k = idOrTag.trim().toLowerCase();
    return k ? this.assets.find((a) => a.id.toLowerCase() === k || a.assetTag.toLowerCase() === k) : undefined;
  }

  /** Searchable selector: the typed / picked text resolves to a registered asset. */
  pick(side: 'source' | 'target', text: string): void {
    this.f[side] = this.find(text.split('·')[0])?.id ?? '';
  }

  stamp(s: string): string {
    return s ? s.slice(0, 16).replace('T', ' ') : '—';
  }

  private validate(): string {
    if (!this.record) {
      if (!this.f.source) return this.sourceText ? 'Choose the source asset from the list of registered assets.' : 'Choose the source asset.';
      if (!this.f.target) return this.targetText ? 'Choose the target asset from the list of registered assets.' : 'Choose the target asset.';
      if (this.f.source === this.f.target) return 'An asset cannot be related to itself.';
      if (this.existing.some((r) => r.sourceId === this.f.source && r.targetId === this.f.target))
        return 'These assets are already linked: edit the existing relationship instead.';
    }
    if (!this.f.type) return 'Choose the relationship type.';
    if (this.f.effectiveFrom && this.f.effectiveTo && this.f.effectiveTo < this.f.effectiveFrom) return 'Effective to must be on or after effective from.';
    return '';
  }

  private details(): Omit<SubAssetRef, 'assetRegistrationId' | 'componentId'> {
    return {
      relationshipType: this.f.type,
      direction: this.f.direction || null,
      since: this.f.effectiveFrom || null,
      to: this.f.effectiveTo || null,
      status: this.f.status || null,
      description: this.f.description.trim() || null,
      reference: this.f.reference.trim() || null,
      remarks: this.f.remarks.trim() || null,
    };
  }

  save(): void {
    this.error = this.validate();
    if (this.error || this.saving) return;
    this.saving = true;
    const r = this.record;
    const request: Observable<unknown> = r
      ? this.api.get(r.recordId).pipe(
          switchMap((fresh) => {
            const subs = fresh.subAssets ?? [];
            if (!subs.some((s) => subAssetKey(s) === r.subKey)) throw new Error('This link was removed by someone else. Refresh the list.');
            return this.api.update(
              fresh.id,
              subs.map((s) => (subAssetKey(s) === r.subKey ? { ...toSubAssetRef(s), ...this.details() } : toSubAssetRef(s))),
            );
          }),
        )
      : this.api.save([{ mainAssetRegistrationId: this.f.source, subAssets: [{ assetRegistrationId: this.f.target, ...this.details() }] }]);
    request.subscribe({
      next: () => {
        this.saving = false;
        this.saved.emit(r ? `${r.code} updated.` : `Relationship added: ${this.sourceTagOf()} ${this.reading.name} ${this.targetTag}.`);
        this.closed.emit();
      },
      error: (err: unknown) => {
        this.saving = false;
        this.error = errorText(err, 'The relationship could not be saved.');
      },
    });
  }

  @HostListener('document:keydown.escape')
  close(): void {
    if (this.open && !this.saving) this.closed.emit();
  }
}

/** The API's message (ProblemDetails detail / title, or a plain string) or the fallback. */
export function errorText(err: unknown, fallback: string): string {
  if (err instanceof HttpErrorResponse) {
    const e = err.error as { detail?: string; title?: string; message?: string } | string | null;
    if (typeof e === 'string' && e.trim()) return e;
    if (e && typeof e === 'object') return e.detail || e.message || e.title || fallback;
    return fallback;
  }
  return err instanceof Error && err.message ? err.message : fallback;
}
