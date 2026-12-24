/** Pieces the Document Engine pages share in api mode: the preview of a stored file, and the inputs of the client's metadata fields. */
import { HttpClient } from '@angular/common/http';
import { Component, DestroyRef, computed, effect, inject, input, model, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DomSanitizer, SafeResourceUrl } from '@angular/platform-browser';
import { ApiMetadataValue, fieldApplies, previewType } from './document-engine-api';
import { DOC_API, DocEngineStore, MetaField, fileExt } from './document-engine-common';

/** The largest file shown in the page; larger ones are downloaded */
const MAX_PREVIEW = 30 * 1024 * 1024;

@Component({
  selector: 'sps-doc-preview',
  standalone: true,
  template: `
    @if (picture(); as src) { <img class="doc-preview" [src]="src" [alt]="name()" /> }
    @else if (page(); as src) { <iframe class="doc-preview" [src]="src" [title]="name()"></iframe> }
    @else { <p class="muted doc-preview-none">{{ text() }}</p> }
  `,
  styles: [`
    .doc-preview { display: block; width: 100%; border: 1px solid var(--mp-border); border-radius: 6px; background: #fff; }
    iframe.doc-preview { height: 420px; }
    .doc-preview-none { margin: 0; padding: 26px 16px; border: 1px dashed var(--mp-border); border-radius: 6px; text-align: center; }
  `]
})
export class DocPreview {
  private readonly http = inject(HttpClient);
  private readonly safe = inject(DomSanitizer);
  readonly doc = input.required<string>();
  readonly version = input<number | undefined>();
  readonly name = input.required<string>();
  readonly bytes = input(0);
  /** Where the file is read from, when it isn't the document itself (a signed or stamped copy, a file somebody is asked to sign) */
  readonly from = input('');

  protected readonly picture = signal<string | null>(null);
  protected readonly page = signal<SafeResourceUrl | null>(null);
  protected readonly text = signal('Loading…');
  private url: string | null = null;

  constructor() {
    effect((stop) => {
      const [doc, version, name, type, from] = [this.doc(), this.version(), this.name(), previewType(this.name()), this.from()];
      this.clear();
      if (!type) { this.text.set(`${fileExt(name)} files have no preview. Download the file to open it.`); return; }
      if (this.bytes() > MAX_PREVIEW) { this.text.set('This file is too large to preview. Download it to open it.'); return; }
      this.text.set('Loading…');
      const call = this.http.get(from || `${DOC_API}/documents/${doc}/download`, { params: { inline: true, ...(version ? { version } : {}) }, responseType: 'blob' }).subscribe({
        next: (blob) => {
          // The type comes from the name, so nothing but these types is ever shown
          this.url = URL.createObjectURL(new Blob([blob], { type }));
          if (type.startsWith('image/')) this.picture.set(this.url);
          else this.page.set(this.safe.bypassSecurityTrustResourceUrl(this.url));
        },
        error: () => this.text.set('The file could not be opened.')
      });
      stop(() => call.unsubscribe());
    });
    inject(DestroyRef).onDestroy(() => this.clear());
  }

  private clear(): void {
    if (this.url) URL.revokeObjectURL(this.url);
    this.url = null;
    this.picture.set(null);
    this.page.set(null);
  }
}

/** Values by field name */
export type MetaValues = Record<string, string>;
export const metaValues = (rows: ApiMetadataValue[]): MetaValues => Object.fromEntries(rows.map((r) => [r.name, r.value]));

/** The fields for a document of this folder and type */
export const fieldsFor = (all: MetaField[], folderPath: string, docType: string): MetaField[] => all.filter((f) => fieldApplies(f, folderPath, docType));

/** The first field that is required and empty */
export const missingField = (fields: MetaField[], values: MetaValues): MetaField | undefined => fields.find((f) => f.required && !values[f.name]?.trim());

@Component({
  selector: 'sps-doc-meta',
  standalone: true,
  imports: [FormsModule],
  styleUrls: ['../../shared/mnt-base.css', '../../kit/kit.css'],
  template: `
    @for (f of fields(); track f.id) {
      <label class="field">
        <span class="field-label">{{ f.name }} @if (f.required) { <span class="req">*</span> }</span>
        @if (f.type === 'Boolean') {
          <select class="control" [class.invalid]="missing(f)" [ngModel]="values()[f.name]" (ngModelChange)="set(f, $event)">
            <option value="">–</option><option value="Yes">Yes</option><option value="No">No</option>
          </select>
        } @else {
          <input class="control" [type]="f.type === 'Number' ? 'text' : f.type === 'Date' ? 'date' : 'text'" [attr.inputmode]="f.type === 'Number' ? 'decimal' : null" maxlength="200"
            [class.invalid]="missing(f)" [ngModel]="values()[f.name]" (ngModelChange)="set(f, $event)" />
        }
        @if (missing(f)) { <span class="field-error">{{ f.name }} is required</span> }
      </label>
    }
  `
})
export class DocMetaInputs {
  private readonly store = inject(DocEngineStore);
  readonly folderPath = input('');
  readonly docType = input('');
  readonly tried = input(false);
  readonly values = model<MetaValues>({});
  protected readonly fields = computed(() => fieldsFor(this.store.metaFields(), this.folderPath(), this.docType()));

  protected missing(f: MetaField): boolean {
    return this.tried() && f.required && !this.values()[f.name]?.trim();
  }

  protected set(f: MetaField, value: string): void {
    this.values.update((v) => ({ ...v, [f.name]: value ?? '' }));
  }
}
