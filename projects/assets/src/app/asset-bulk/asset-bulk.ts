import { Component, HostListener, OnDestroy, OnInit, effect, inject, untracked } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterModule } from '@angular/router';
import * as XLSX from 'xlsx';
import { Observable, Subject, debounceTime, forkJoin, map, of, switchMap, throwError } from 'rxjs';
import {
  LucideAngularModule,
  ArrowLeft,
  ArrowRight,
  Calendar,
  Check,
  ChevronDown,
  CircleAlert,
  CircleCheck,
  CircleX,
  CloudUpload,
  Copy,
  Download,
  EllipsisVertical,
  FileDown,
  FileSpreadsheet,
  FileUp,
  History,
  Info,
  ListChecks,
  Plus,
  RotateCcw,
  Save,
  Table2,
  Trash2,
  Wand2,
  X,
} from 'lucide-angular';
import { ASSET_RECORDS, AssetStatus, Criticality, DateScopeService, SAMPLE_ASSETS, SAMPLE_SITES } from 'shared-ui';
import { AssetBulkImport, AssetExportFilters, ImportExportHistoryDto, ImportRecordDto, ImportValidateResult } from '../services/asset-bulk-import/asset-bulk-import';
import { apiErrorMessage } from '../services/asset-api';

/** create = New Registration, update = Bulk Update (modify existing), upsert = create or update on a stable key, clone = Bulk Clone. */
type ImportType = 'create' | 'update' | 'upsert' | 'clone';
/** Upsert match key: only stable identifiers are allowed (review 4.18). */
type UpsertKey = 'assetId' | 'erpRef' | 'name';
/** Data source codes (review "Common rules"). */
type DataSource = 'FE' | 'LM' | 'BE' | 'FD' | 'EXT';
type ValidationKey = 'mandatory' | 'duplicateTag' | 'serial' | 'master' | 'hierarchy' | 'location' | 'custom' | 'authorization' | 'lifecycle';
type RowState = 'Valid' | 'Invalid' | 'Duplicate' | 'Warning';
type ExportType = 'master' | 'related' | 'custom';
/** ExportType values the export API accepts. */
const EXPORT_TYPE_API: Record<ExportType, string> = { master: 'AssetMasterData', related: 'AssetWithRelatedData', custom: 'CustomExport' };
type FieldSet = 'standard' | 'all' | 'custom';
type DataType = 'Text' | 'Lookup' | 'Date';
type FieldKey =
  | 'tag' | 'name' | 'category' | 'type' | 'manufacturer' | 'model' | 'serialNumber' | 'purchaseDate'
  | 'site' | 'area' | 'custodian' | 'department' | 'status' | 'criticality' | 'nextMaintenance';

interface FieldDef {
  key: FieldKey;
  label: string;
  type: DataType;
  mandatory: boolean;
  /** Other column headings that map to this field automatically. */
  aliases: string[];
}

interface TemplateDef {
  name: string;
  fields: FieldKey[];
}

/** One column of the uploaded file and the Asset360 field it fills. */
/** A field of the "Mapped To (Asset360 Field)" dropdown, from GET asset-import-export/fields. */
interface MapField {
  key: string;
  label: string;
  type: string;
  mandatory: boolean;
  allowed: string[];
  /** The page field it matches (Asset ID, Status, ...), used by the in-page checks and auto map. */
  local?: FieldKey;
}

interface ColumnMap {
  header: string;
  /** MapField key, or '' for "Do not import". */
  field: string;
  sample: string;
}

/** A field given one value for every row ("Add More Fields"). */
interface FixedValue {
  field: string;
  value: string;
}

interface RowIssue {
  row: number;
  tag: string;
  kind: 'Invalid' | 'Duplicate';
  message: string;
}

/** A rule check that does not block the row (lifecycle / serial warnings). */
interface RowWarning {
  row: number;
  tag: string;
  message: string;
}

/** Row-level status shown in the Validate step. */
interface RowStatus {
  row: number;
  tag: string;
  state: RowState;
  category: string;
  message: string;
}

/** A saved column → field mapping, reused for files from the same source. */
interface SavedMapping {
  name: string;
  /** squashed file heading → server field key */
  columns: Record<string, string>;
  by: string;
  at: string;
}

/** Template asset for Bulk Clone (sample assets, per review §11). */
interface CloneTemplate {
  tag: string;
  name: string;
  category: string;
  type: string;
  manufacturer: string;
  model: string;
  site: string;
  area: string;
  serialPrefix: string;
}

const CLONE_TEMPLATES: CloneTemplate[] = ['Generator', 'UPS', 'Air Conditioner']
  .map((type) => SAMPLE_ASSETS.find((a) => a.type === type))
  .filter((a): a is (typeof SAMPLE_ASSETS)[number] => !!a)
  .map((a) => ({ tag: a.tag, name: a.name, category: a.category, type: a.type, manufacturer: a.manufacturer, model: a.model, site: a.siteName, area: a.area, serialPrefix: a.serial.replace(/[0-9]+$/, '') }));

const VALIDATION_CATEGORIES: { key: ValidationKey; label: string; hint: string }[] = [
  { key: 'mandatory', label: 'Mandatory Fields & Formats', hint: 'Required columns filled; dates and Asset ID format valid.' },
  { key: 'duplicateTag', label: 'Duplicate Asset Tags', hint: 'Asset ID unique in the file and (for New Registration / Clone) not already registered.' },
  { key: 'serial', label: 'Serial Numbers', hint: 'Same manufacturer + serial number not used twice.' },
  { key: 'master', label: 'Master References', hint: 'Category, Asset Type, Status, Criticality exist in their masters.' },
  { key: 'hierarchy', label: 'Hierarchy', hint: 'Parent Asset exists and does not create a loop.' },
  { key: 'location', label: 'Location', hint: 'Site / Area exist in the Location master.' },
  { key: 'custom', label: 'Custom Fields', hint: 'Custom field values match their type and options.' },
  { key: 'authorization', label: 'Authorization', hint: 'You may create / update assets at the sites in the file.' },
  { key: 'lifecycle', label: 'Lifecycle Rules', hint: 'Disposed is a lifecycle stage, not an operational status; no updates to disposed assets.' },
];

/** First matching category of a validation message. */
function categoryOf(message: string): ValidationKey {
  if (/is missing/i.test(message)) return 'mandatory';
  if (/serial/i.test(message)) return 'serial';
  if (/lifecycle|disposed/i.test(message)) return 'lifecycle';
  if (/parent|hierarchy/i.test(message)) return 'hierarchy';
  if (/custom field/i.test(message)) return 'custom';
  if (/permission|authori[sz]/i.test(message)) return 'authorization';
  if (/^(site|area|location)\b|location|site "/i.test(message)) return 'location';
  if (/appears earlier|already exists|duplicate/i.test(message)) return 'duplicateTag';
  if (/not one of|does not exist|not found/i.test(message)) return 'master';
  return 'mandatory';
}

const SAVED_MAPPINGS: SavedMapping[] = [
  {
    name: 'Legacy CMMS export (Asset Master)', by: 'Demo Admin', at: '2026-11-18',
    columns: { assettag: 'assetTag', assetname: 'assetName', category: 'category', assettype: 'assetType', make: 'manufacturer', model: 'model', serialno: 'serialNumber', purchased: 'purchaseDate', site: 'site', status: 'status' },
  },
  {
    name: 'ERP fixed-asset register (Bulk Update)', by: 'Isha Verma', at: '2026-10-02',
    columns: { assetcode: 'assetTag', description: 'assetName', location: 'site', department: 'department', owner: 'custodian' },
  },
];

interface CleanRow {
  row: number;
  values: Partial<Record<FieldKey, string>>;
  /** True when the Asset ID is already in the register. */
  exists: boolean;
}

const MAX_FILE_BYTES = 10 * 1024 * 1024;
const STATUSES: AssetStatus[] = ['Active', 'Under Maintenance', 'In Repair', 'Disposed', 'In Storage', 'Checked Out'];
const CRITICALITIES: Criticality[] = ['Critical', 'High', 'Medium', 'Low'];

const FIELDS: FieldDef[] = [
  { key: 'tag', label: 'Asset ID', type: 'Text', mandatory: true, aliases: ['asset tag', 'tag', 'asset code', 'id'] },
  { key: 'name', label: 'Asset Name', type: 'Text', mandatory: true, aliases: ['name', 'description'] },
  { key: 'category', label: 'Category', type: 'Lookup', mandatory: true, aliases: ['asset category'] },
  { key: 'type', label: 'Asset Type', type: 'Lookup', mandatory: true, aliases: ['type'] },
  { key: 'manufacturer', label: 'Manufacturer', type: 'Text', mandatory: false, aliases: ['make', 'brand'] },
  { key: 'model', label: 'Model', type: 'Text', mandatory: false, aliases: ['model number'] },
  { key: 'serialNumber', label: 'Serial Number', type: 'Text', mandatory: false, aliases: ['serial', 'serial no', 's/n'] },
  { key: 'purchaseDate', label: 'Purchase Date', type: 'Date', mandatory: false, aliases: ['purchased', 'date of purchase'] },
  { key: 'site', label: 'Site', type: 'Lookup', mandatory: false, aliases: ['location', 'site name'] },
  { key: 'area', label: 'Area', type: 'Text', mandatory: false, aliases: ['sub location', 'building', 'room'] },
  { key: 'custodian', label: 'Custodian', type: 'Text', mandatory: false, aliases: ['owner', 'assigned to'] },
  { key: 'department', label: 'Department', type: 'Text', mandatory: false, aliases: ['dept'] },
  { key: 'status', label: 'Status', type: 'Lookup', mandatory: false, aliases: ['asset status'] },
  { key: 'criticality', label: 'Criticality', type: 'Lookup', mandatory: false, aliases: ['priority'] },
  { key: 'nextMaintenance', label: 'Next Maintenance', type: 'Date', mandatory: false, aliases: ['next service', 'maintenance due'] },
];

const TEMPLATES: TemplateDef[] = [
  { name: 'Asset Master Template (Basic)', fields: ['tag', 'name', 'category', 'type', 'manufacturer', 'model', 'serialNumber', 'purchaseDate', 'site', 'area', 'status'] },
  { name: 'Asset Master Template (Full)', fields: FIELDS.map((f) => f.key) },
  { name: 'Asset Assignment Template', fields: ['tag', 'name', 'category', 'type', 'custodian', 'department', 'site', 'area'] },
];



const norm = (s: string) => s.toLowerCase().replace(/[^a-z0-9/]+/g, ' ').trim();
/** norm() without spaces, so "assetTag", "Asset Tag" and "asset_tag" compare equal. */
const squash = (s: string) => norm(s.replace(/([a-z])([A-Z])/g, '$1 $2')).replace(/ /g, '');

/** The page field a server field stands for, matched on key, label or alias. */
function localFieldOf(key: string, label: string): FieldKey | undefined {
  const names = [squash(key), squash(label)];
  return FIELDS.find((x) => [x.key, x.label, ...x.aliases].some((n) => names.includes(squash(n))))?.key;
}
const pad = (n: number) => String(n).padStart(2, '0');

/** yyyy-mm-dd, dd/mm/yyyy or dd-mm-yyyy → yyyy-mm-dd; null when it is not a real date. */
function parseDate(text: string): string | null {
  let y: number, m: number, d: number;
  let match = /^(\d{4})-(\d{1,2})-(\d{1,2})$/.exec(text);
  if (match) [y, m, d] = [Number(match[1]), Number(match[2]), Number(match[3])];
  else if ((match = /^(\d{1,2})[/.-](\d{1,2})[/.-](\d{4})$/.exec(text))) [d, m, y] = [Number(match[1]), Number(match[2]), Number(match[3])];
  else return null;
  const date = new Date(y, m - 1, d);
  if (date.getFullYear() !== y || date.getMonth() !== m - 1 || date.getDate() !== d) return null;
  return `${y}-${pad(m)}-${pad(d)}`;
}

/** Cell value as text; Excel dates come through as Date objects. */
function cellText(v: unknown): string {
  if (v instanceof Date) return `${v.getFullYear()}-${pad(v.getMonth() + 1)}-${pad(v.getDate())}`;
  return v === null || v === undefined ? '' : String(v).trim();
}

type AlertKind = 'success' | 'error' | 'warning' | 'info';

interface PageAlert {
  id: number;
  kind: AlertKind;
  title: string;
  message: string;
  /** Time on screen before it closes itself. */
  ms: number;
  paused?: boolean;
  timer?: ReturnType<typeof setTimeout>;
}

const ALERT_TITLES: Record<AlertKind, string> = { success: 'Success', error: 'Error', warning: 'Warning', info: 'Info' };
const MAX_ALERTS = 4;

@Component({
  selector: 'app-asset-bulk',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterModule, LucideAngularModule, ExportMenu],
  templateUrl: './asset-bulk.html',
  // Split to keep each stylesheet under the anyComponentStyle budget
  styleUrls: ['./asset-bulk.css', './asset-bulk-panels.css', './asset-bulk-alerts.css', './asset-bulk-ext.css'],
})
export class AssetBulk implements OnInit, OnDestroy {
  readonly icons = {
    ArrowLeft, ArrowRight, Calendar, Check, ChevronDown, CircleAlert, CircleCheck, CircleX, CloudUpload, Download, EllipsisVertical,
    FileDown, FileSpreadsheet, FileUp, History, Info, ListChecks, Plus, Table2, Trash2, Wand2, X, Copy, RotateCcw, Save,
  };
  readonly dataSources: { code: DataSource; label: string }[] = [
    { code: 'FE', label: 'Frontend Input' },
    { code: 'LM', label: 'Linked Master' },
    { code: 'BE', label: 'Backend Processing' },
    { code: 'FD', label: 'Field Device' },
    { code: 'EXT', label: 'External Integration' },
  ];
  readonly cloneTemplates = CLONE_TEMPLATES;
  readonly validationCategories = VALIDATION_CATEGORIES;
  readonly fields = FIELDS;
  readonly templates = TEMPLATES;
  readonly steps = ['Download Template', 'Upload File', 'Map Fields', 'Validate', 'Import'];
  /** Master data lists; empty until a master data API serves them. */
  /** Export filter dropdowns, loaded from the master data APIs when the page opens. */
  categories: string[] = [];
  /** Location filter: master-data locations; value is the location id (sent as filters.locationId). */
  sites: { label: string; value: string }[] = [];
  departments: string[] = [];
  readonly statuses = STATUSES;
  criticalities: string[] = [];

  // ===== Import =====
  step = 1;
  importType: ImportType = 'create';
  templateName = '';
  isDragging = false;
  file: File | null = null;
  fileError = '';
  /** Upload in progress (POST asset-import-export/imports). */
  uploading = false;
  /** Import session id returned by the upload; empty until the file is uploaded. */
  importId = '';
  /** Data rows of the uploaded sheet (without the heading row). */
  rows: string[][] = [];
  columns: ColumnMap[] = [];
  fixed: FixedValue[] = [];
  mappingError = '';
  mapMenuOpen = false;
  /** Options of the "Mapped To (Asset360 Field)" dropdown, loaded when the Map Fields tab opens. */
  mapFields: MapField[] = [];
  mapFieldsLoading = false;
  mapFieldsError = '';

  validated = false;
  clean: CleanRow[] = [];
  issues: RowIssue[] = [];
  /** Non-blocking rule checks (serial reuse, lifecycle). */
  warnings: RowWarning[] = [];
  /** Row-level status filter in the Validate step. */
  rowFilter: RowState | '' = '';

  // ===== Upsert key (stable identifiers only) =====
  upsertKey: UpsertKey = 'assetId';

  get upsertKeyError(): string {
    return (this.importType === 'upsert' || this.importType === 'update') && this.upsertKey === 'name'
      ? 'Asset Name is not a stable identifier (names repeat and change). Match on Asset ID or ERP Reference.'
      : '';
  }

  // ===== Bulk Clone =====
  cloneSource = CLONE_TEMPLATES[0].tag;
  cloneQty = 5;
  cloneSerialPrefix = CLONE_TEMPLATES[0].serialPrefix;

  get cloneTemplate(): CloneTemplate {
    return CLONE_TEMPLATES.find((t) => t.tag === this.cloneSource) ?? CLONE_TEMPLATES[0];
  }

  onCloneSourceChange(): void {
    this.cloneSerialPrefix = this.cloneTemplate.serialPrefix;
  }

  /** Next free Asset IDs with the template's prefix (unique against the register). */
  get cloneIds(): string[] {
    const prefix = this.cloneTemplate.tag.replace(/\d+$/, '');
    const width = this.cloneTemplate.tag.length - prefix.length;
    const used = ASSET_RECORDS.filter((a) => a.tag.startsWith(prefix)).map((a) => Number(a.tag.slice(prefix.length)) || 0);
    const start = Math.max(0, ...used) + 1;
    const n = Math.min(Math.max(Math.floor(Number(this.cloneQty)) || 0, 0), 200);
    return Array.from({ length: n }, (_, i) => `${prefix}${String(start + i).padStart(width, '0')}`);
  }

  cloneSerial(i: number): string {
    return `${this.cloneSerialPrefix}${new Date().getFullYear()}-${String(i + 1).padStart(4, '0')}`;
  }

  /** Builds the clone rows as an import file (unique Asset IDs and serials) and moves on to Upload File. */
  generateClones(): void {
    const ids = this.cloneIds;
    if (!ids.length) return this.showToast('Enter how many assets to create (1-200).', true);
    const t = this.cloneTemplate;
    const head = ['Asset Tag *', 'Asset Name *', 'Category *', 'Asset Type *', 'Manufacturer', 'Model', 'Serial Number', 'Site', 'Area', 'Status'];
    const rows = ids.map((id, i) => [id, t.name, t.category, t.type, t.manufacturer, t.model, this.cloneSerial(i), t.site, t.area, 'Active']);
    const book = XLSX.utils.book_new();
    XLSX.utils.book_append_sheet(book, XLSX.utils.aoa_to_sheet([head, ...rows]), 'Assets');
    const out = XLSX.write(book, { type: 'array', bookType: 'xlsx' }) as ArrayBuffer;
    if (!this.templateName) this.templateName = TEMPLATES[0].name;
    this.parse(new File([out], `Clone_${t.tag}_x${ids.length}.xlsx`), out);
    this.step = 2;
  }

  // ===== Saved mapping templates =====
  savedMappings: SavedMapping[] = SAVED_MAPPINGS;
  savedMappingName = '';
  newMappingName = '';
  saveMappingOpen = false;

  applySavedMapping(): void {
    const m = this.savedMappings.find((x) => x.name === this.savedMappingName);
    if (!m) return;
    let n = 0;
    for (const c of this.columns) {
      const key = m.columns[squash(c.header.replace('*', ''))];
      if (key && this.mapFields.some((f) => f.key === key)) {
        c.field = key;
        n++;
      }
    }
    this.resetValidation();
    this.showToast(`${m.name}: ${n} of ${this.columns.length} columns mapped.`);
  }

  saveMappingTemplate(): void {
    const name = this.newMappingName.trim();
    if (!name) return this.showToast('Enter a name for the mapping template.', true);
    if (!this.mappedCount) return this.showToast('Map at least one column first.', true);
    const columns: Record<string, string> = {};
    for (const c of this.columns) if (c.field) columns[squash(c.header.replace('*', ''))] = c.field;
    const d = new Date();
    const entry: SavedMapping = { name, columns, by: 'Demo Admin', at: `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}` };
    this.savedMappings = [entry, ...this.savedMappings.filter((x) => x.name !== name)];
    this.savedMappingName = name;
    this.newMappingName = '';
    this.saveMappingOpen = false;
    this.showToast(`Mapping template "${name}" saved.`);
  }

  // ===== Validation categories + row-level status =====

  /** Row-level status of every data row (worst problem first). */
  get rowStatuses(): RowStatus[] {
    const list: RowStatus[] = [];
    for (let i = 0; i < this.rows.length; i++) {
      const rowNo = i + 2;
      const issue = this.issues.find((x) => x.row === rowNo);
      const warn = this.warnings.find((x) => x.row === rowNo);
      const tag = issue?.tag ?? warn?.tag ?? (this.clean.find((c) => c.row === rowNo)?.values.tag || '-');
      if (issue) list.push({ row: rowNo, tag, state: issue.kind, category: this.categoryLabel(categoryOf(issue.message)), message: issue.message });
      else if (warn) list.push({ row: rowNo, tag, state: 'Warning', category: this.categoryLabel(categoryOf(warn.message)), message: warn.message });
      else list.push({ row: rowNo, tag, state: 'Valid', category: '-', message: 'Ready to import.' });
    }
    return list;
  }

  get filteredRowStatuses(): RowStatus[] {
    const f = this.rowFilter;
    return f ? this.rowStatuses.filter((r) => r.state === f) : this.rowStatuses;
  }

  rowStateClass(state: RowState): string {
    return state === 'Valid' ? 'map--mapped' : state === 'Invalid' ? 'map--failed' : 'map--duplicate';
  }

  categoryLabel(key: ValidationKey): string {
    return VALIDATION_CATEGORIES.find((c) => c.key === key)?.label ?? key;
  }

  /** Whether the file carries data the check needs. */
  private categoryApplies(key: ValidationKey): boolean {
    const mapped = new Set([...this.columns.map((c) => this.localKey(c.field) || c.field), ...this.fixed.map((f) => this.localKey(f.field) || f.field)]);
    switch (key) {
      case 'serial': return mapped.has('serialNumber');
      case 'location': return mapped.has('site') || mapped.has('area');
      case 'hierarchy': return [...mapped].some((k) => /parent/i.test(k));
      case 'custom': return [...mapped].some((k) => /^custom/i.test(k));
      case 'lifecycle': return mapped.has('status');
      default: return true;
    }
  }

  /** One line per validation category: rows failed / warned, or passed / not in file. */
  get categoryResults(): { key: ValidationKey; label: string; hint: string; failed: number; warned: number; state: 'Passed' | 'Failed' | 'Warning' | 'Not in file' }[] {
    return VALIDATION_CATEGORIES.map((c) => {
      const failed = new Set(this.issues.filter((x) => categoryOf(x.message) === c.key).map((x) => x.row)).size;
      const warned = new Set(this.warnings.filter((x) => categoryOf(x.message) === c.key).map((x) => x.row)).size;
      const state = failed ? 'Failed' : warned ? 'Warning' : this.categoryApplies(c.key) ? 'Passed' : 'Not in file';
      return { ...c, failed, warned, state };
    });
  }

  /** Validate → Download Error Report: the server's report when it has one, else built here from the row checks. */
  downloadErrorReport(): void {
    if (this.serverIssues && this.importId) return this.downloadErrors();
    const head = ['Row', 'Asset ID', 'Row Status', 'Validation Category', 'Message'];
    const lines = this.rowStatuses.filter((r) => r.state !== 'Valid').map((r) => [r.row, r.tag, r.state, r.category, r.message]);
    if (!lines.length) return this.showToast('No errors to report: every row passed.');
    const book = XLSX.utils.book_new();
    XLSX.utils.book_append_sheet(book, XLSX.utils.aoa_to_sheet([head, ...lines]), 'Errors');
    const out = XLSX.write(book, { type: 'array', bookType: 'xlsx' }) as ArrayBuffer;
    const link = document.createElement('a');
    link.href = URL.createObjectURL(new Blob([out], { type: 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet' }));
    link.download = `${(this.file?.name ?? 'import').replace(/\.[^.]+$/, '')}_errors.xlsx`;
    link.click();
    setTimeout(() => URL.revokeObjectURL(link.href), 1000);
  }

  // ===== Dry run + background processing =====
  /** Import step: validate and simulate only, nothing is written. */
  dryRun = false;
  /** Progress of the running import (0-100), shown with "you can leave this page". */
  progress = 0;
  private progressTimer?: ReturnType<typeof setInterval>;

  private startProgress(): void {
    this.progress = 3;
    clearInterval(this.progressTimer);
    this.progressTimer = setInterval(() => (this.progress = Math.min(92, this.progress + Math.max(1, Math.round((92 - this.progress) / 6)))), 250);
  }

  private stopProgress(): void {
    clearInterval(this.progressTimer);
    this.progress = 100;
  }

  get importTypeLabel(): string {
    return { create: 'New Registration', update: 'Bulk Update', upsert: 'Upsert', clone: 'Bulk Clone' }[this.importType];
  }

  // ===== Controlled rollback (import history) =====
  /** Jobs rolled back on this page (job id → status). */
  rollbackState: Record<string, string> = {};
  rollbackJob: ImportExportHistoryDto | null = null;
  rollbackReason = '';

  historyStatus(h: ImportExportHistoryDto): string {
    return this.rollbackState[h.id] || h.status;
  }

  canRollback(h: ImportExportHistoryDto): boolean {
    return /import/i.test(h.type) && /^(completed|success|succeeded|done)$/i.test(h.status) && !this.rollbackState[h.id];
  }

  /** Records that already have downstream transactions (work orders, movements…) and are kept on rollback (sample). */
  rollbackBlocked(h: ImportExportHistoryDto): number {
    const n = h.records ?? 0;
    return Math.min(n, Math.round(n * 0.06) + (h.fileName.length % 3));
  }

  openRollback(h: ImportExportHistoryDto): void {
    this.rollbackJob = h;
    this.rollbackReason = '';
  }

  confirmRollback(): void {
    const h = this.rollbackJob;
    if (!h) return;
    if (!this.rollbackReason.trim()) return this.showToast('Enter the reason for the rollback.', true);
    const reverted = (h.records ?? 0) - this.rollbackBlocked(h);
    this.rollbackState = { ...this.rollbackState, [h.id]: 'Rolled Back' };
    this.rollbackJob = null;
    this.notify('success', `${h.jobNumber || h.fileName}: ${reverted} records reverted to their pre-import values; ${this.rollbackBlocked(h)} kept (have downstream transactions). Logged in audit history.`, 'Rollback complete');
  }

  // ===== Export =====
  exportType: ExportType = 'master';
  fieldSet: FieldSet | '' = 'standard';
  /** Server field keys picked under "Choose Fields…" (custom field set). */
  exportFields = new Set<string>();
  /** Checkboxes of "Choose Fields…": server fields from GET asset-import-export/fields. */
  exportFieldOptions: { key: string; label: string }[] = [];
  /** Assets matching the filters (GET exports/count); null while unknown. */
  exportCount: number | null = null;
  exporting = false;
  private readonly exportCount$ = new Subject<void>();
  private exportCountSub?: { unsubscribe(): void };
  filterCategory = '';
  filterSite = '';
  filterStatus = '';
  dateFrom = '';
  dateTo = '';
  advancedOpen = false;
  filterCriticality = '';
  filterDepartment = '';

  // ===== Dialogs =====
  historyOpen = false;
  issuesOpen = false;
  private readonly bulkApi = inject(AssetBulkImport);
  /** Export filter dropdowns are loading. */
  filtersLoading = false;

  /** Template download in progress (GET asset-import-export/template). */
  templateLoading = false;
  templateError = '';

  // ===== History (GET asset-import-export/history) =====
  /** Latest jobs for the card on the page. */
  history: ImportExportHistoryDto[] = [];
  /** Current page of the history dialog. */
  historyPageItems: ImportExportHistoryDto[] = [];
  historyPage = 1;
  readonly historyPageSize = 10;
  historyTotal = 0;
  historyLoading = false;

  get historyPages(): number {
    return Math.max(1, Math.ceil(this.historyTotal / this.historyPageSize));
  }

  /** Date range chosen in the header (applied by the service to the history): reload it when the range changes. */
  private readonly dateScope = inject(DateScopeService);
  private historyRangeSeen = false;
  private readonly historyRangeSync = effect(() => {
    this.dateScope.value();
    // the first run is the initial load in ngOnInit
    if (!this.historyRangeSeen) return void (this.historyRangeSeen = true);
    untracked(() => {
      this.loadHistory();
      if (this.historyOpen) this.loadHistoryPage(1);
    });
  });

  /** Reloads the 5 latest jobs shown on the page. */
  loadHistory(): void {
    this.bulkApi.history(1, 5).subscribe({
      next: (res) => (this.history = res.items),
      error: (err) => console.warn('[asset-bulk] history failed', err),
    });
  }

  /** Opens the history dialog on page 1. */
  openHistory(): void {
    this.historyOpen = true;
    this.loadHistoryPage(1);
  }

  loadHistoryPage(page: number): void {
    if (page < 1 || (page > this.historyPages && page !== 1)) return;
    this.historyPage = page;
    this.historyLoading = true;
    this.bulkApi.history(page, this.historyPageSize).subscribe({
      next: (res) => {
        this.historyLoading = false;
        this.historyPageItems = res.items;
        this.historyTotal = res.total;
      },
      error: (err) => {
        this.historyLoading = false;
        this.historyPageItems = [];
        this.showToast(apiErrorMessage(err, 'The import / export history could not be loaded.'), true);
      },
    });
  }

  /** Colour of a history status: green when done, red when failed, amber otherwise. */
  historyStatusClass(status: string): string {
    if (/^(completed|success|succeeded|done)$/i.test(status)) return 'map--mapped';
    if (/fail|error|cancel/i.test(status)) return 'map--failed';
    return 'map--duplicate';
  }

  /** Top-right alert stack, newest first. */
  alerts: PageAlert[] = [];
  private alertSeq = 0;

  ngOnInit(): void {
    this.loadFilterOptions();
    this.loadHistory();
    // Count refreshes 400 ms after the last filter change
    this.exportCountSub = this.exportCount$
      .pipe(
        debounceTime(400),
        switchMap(() => this.bulkApi.exportCount(this.exportFilters())),
      )
      .subscribe((n) => (this.exportCount = n));
    this.refreshExportCount();
  }

  /**
   * Export filters, all in parallel: category (Asset service asset-categories, top level only) and
   * location / department / criticality (Master Data service: master-data/locations, departments, criticalities).
   * Each call falls back to an empty list on error, so one failing API does not empty the others.
   */
  private loadFilterOptions(): void {
    this.filtersLoading = true;
    const sorted = (list: string[]) => [...new Set(list)].sort((a, b) => a.localeCompare(b));
    forkJoin({
      categories: this.bulkApi.categories(),
      locations: this.bulkApi.masterOptions('locations', 'locationName'),
      departments: this.bulkApi.masterNames('departments', 'departmentName'),
      criticalities: this.bulkApi.masterNames('criticalities', 'criticalityName'),
    }).subscribe({
      next: (r) => {
        this.filtersLoading = false;
        this.categories = sorted(r.categories);
        this.sites = [...r.locations].sort((a, b) => a.label.localeCompare(b.label));
        this.departments = sorted(r.departments);
        this.criticalities = [...new Set(r.criticalities)];
      },
      error: () => (this.filtersLoading = false),
    });
  }

  ngOnDestroy(): void {
    // leaving the page abandons the upload in progress
    this.discardImport();
    this.alerts.forEach((a) => clearTimeout(a.timer));
    this.exportCountSub?.unsubscribe();
    clearInterval(this.progressTimer);
  }

  // ===== Lookups =====

  field(key: FieldKey | ''): FieldDef | undefined {
    return FIELDS.find((f) => f.key === key);
  }

  readonly fieldLabel = (f: FieldDef): string => f.label;
  readonly mapFieldLabel = (f: MapField): string => f.label;

  mapField(key: string): MapField | undefined {
    return key ? this.mapFields.find((f) => f.key === key) : undefined;
  }

  /** Page field key of a dropdown field ('status', 'tag', ...), or '' when it has none. */
  localKey(key: string): FieldKey | '' {
    return this.mapField(key)?.local ?? '';
  }

  get template(): TemplateDef {
    return TEMPLATES.find((t) => t.name === this.templateName) ?? TEMPLATES[0];
  }

  // ===== Step 1: template =====

  /** Downloads the server's template (GET asset-import-export/template?includeSampleData=true) on click only. */
  downloadTemplate(): void {
    if (!this.importType) return this.showToast('Choose the import type first.', true);
    if (!this.templateName) return this.showToast('Choose the template first.', true);
    if (this.templateLoading) return;
    this.templateLoading = true;
    this.templateError = '';
    this.bulkApi.template(true).subscribe({
      next: ({ blob, fileName }) => {
        this.templateLoading = false;
        const link = document.createElement('a');
        link.href = URL.createObjectURL(blob);
        link.download = fileName;
        link.click();
        setTimeout(() => URL.revokeObjectURL(link.href), 1000);
        if (this.step < 2) this.step = 2;
        this.showToast('Template downloaded. Fill it in and upload it here.');
      },
      error: (err) => {
        this.templateLoading = false;
        this.templateError = apiErrorMessage(err, 'The template could not be downloaded.');
        this.showToast(this.templateError, true);
      },
    });
  }

  // ===== Step 2: upload =====

  onFileInput(event: Event): void {
    const input = event.target as HTMLInputElement;
    this.readFile(input.files?.[0]);
    input.value = '';
  }

  onDrop(event: DragEvent): void {
    event.preventDefault();
    this.isDragging = false;
    this.readFile(event.dataTransfer?.files?.[0]);
  }

  private readFile(file: File | undefined): void {
    if (!file) return;
    if (!/\.(xlsx|xls|csv)$/i.test(file.name)) {
      this.fileError = 'Choose an Excel (.xlsx) or CSV (.csv) file.';
      return;
    }
    if (file.size > MAX_FILE_BYTES) {
      this.fileError = 'Files can be up to 10 MB.';
      return;
    }
    this.fileError = '';
    file.arrayBuffer().then(
      (buffer) => this.parse(file, buffer),
      () => (this.fileError = 'The file could not be read.'),
    );
  }

  private parse(file: File, buffer: ArrayBuffer): void {
    try {
      const book = XLSX.read(buffer, { type: 'array', cellDates: true });
      // Use the first sheet that has data rows (skips an Instructions sheet placed first), else the first with headings
      const grids = book.SheetNames.map((name) => {
        const grid = XLSX.utils.sheet_to_json<unknown[]>(book.Sheets[name], { header: 1, raw: true, defval: '' }).map((r) => r.map(cellText));
        const headAt = grid.findIndex((r) => r.some((c) => c)); // skip blank rows above the headings
        const head = headAt >= 0 ? grid[headAt] : [];
        return { head, rows: grid.slice(headAt + 1).filter((r) => r.some((c) => c)) };
      });
      const picked = grids.find((g) => g.head.length && g.rows.length) ?? grids.find((g) => g.head.length);
      if (!picked) {
        this.fileError = 'The file has no heading row. Use the downloaded template.';
        return;
      }
      const { head, rows } = picked;
      if (!rows.length) {
        // The API rejects it too ("The file has no data rows"), so stop here
        this.fileError = `${file.name} has only the heading row. Add at least one asset row under the headings, save, and upload again.`;
        return;
      }
      this.file = file;
      this.rows = rows;
      this.columns = head.map((h, i) => ({ header: h || `Column ${i + 1}`, field: '', sample: rows.find((r) => r[i])?.[i] ?? '' }));
      this.fixed = [];
      if (this.mapFields.length) this.autoMap(false);
      this.resetValidation();
      this.importResult = '';
      this.discardImport();
      this.showToast(`${rows.length} rows read from ${file.name}. Click Next to upload it.`);
    } catch {
      this.fileError = 'The file could not be read as a spreadsheet.';
    }
  }

  /** Demo: builds a small sample file (with a few deliberate errors) for trying the import. */
  useSample(): void {
    const head = ['Asset Tag *', 'Asset Name *', 'Category *', 'Asset Type *', 'Manufacturer', 'Model', 'Serial Number', 'Purchase Date', 'Site', 'Status'];
    const [plant, warehouse, office] = SAMPLE_SITES.map((x) => x.name);
    const first = SAMPLE_ASSETS[0];
    const rows = [
      ['AST-0061', 'Diesel Generator 150 kVA', 'Power Generation', 'Generator', 'Meridian Power', 'MP-150D', 'MER-150D-7781', '2026-02-10', plant, 'Active'],
      ['AST-0062', 'UPS 250 kVA', 'Electrical', 'UPS', 'Altair Controls', 'AC-U250', 'ALT-U250-0090', '2026-03-04', office, 'Active'],
      ['AST-0068', 'UPS 250 kVA', 'Electrical', 'UPS', 'Altair Controls', 'AC-U250', 'ALT-U250-0090', '2026-03-04', office, 'Active'],
      ['AST-0063', 'Air Handling Unit 2', 'HVAC', 'AHU', 'Vertex Climate', 'VC-AHU 12', 'VCL-AHU-1250', '2026-03-18', plant, 'Active'],
      ['AST-0064', 'Jockey Pump', 'Safety & Security', 'Fire Pump', 'Flameguard', 'FG-CR5', 'FLG-CR5-0070', '15/04/2026', plant, 'Disposed'],
      ['AST-0065', 'Business Laptop 14"', 'IT Equipment', 'Laptop', 'Quanta Devices', 'QD-L5440', 'QDV-L5440-230', '2026-05-02', office, 'In Storage'],
      ['AST-0065', 'Business Laptop 14"', 'IT Equipment', 'Laptop', 'Quanta Devices', 'QD-L5440', 'QDV-L5440-230', '2026-05-02', office, 'In Storage'],
      ['AST-0066', 'CCTV Camera - PTZ', 'Security', 'CCTV Camera', 'Sentinel Systems', 'SS-P6075', 'SSY-P6075-250', '2026-13-40', warehouse, 'Active'],
      ['', 'Solar Inverter 20 kW', 'Renewable Energy', 'Inverter', 'Helios Solar', 'HS-INV20', 'HSO-INV20-0011', '2026-06-01', plant, 'Active'],
      ['AST-0067', 'Transformer 250 kVA', 'Power Equipment', 'Transformer', 'Meridian Power', 'MP-T250', 'MPW-T250-80', '2026-06-20', plant, 'Operational'],
      [first.tag, first.name, first.category, first.type, first.manufacturer, first.model, first.serial, first.purchaseDate, first.siteName, 'Active'],
    ];
    const book = XLSX.utils.book_new();
    XLSX.utils.book_append_sheet(book, XLSX.utils.aoa_to_sheet([head, ...rows]), 'Assets');
    const out = XLSX.write(book, { type: 'array', bookType: 'xlsx' }) as ArrayBuffer;
    if (!this.templateName) this.templateName = TEMPLATES[0].name;
    this.parse(new File([out], 'Assets_Sample.xlsx'), out);
  }

  removeFile(): void {
    this.file = null;
    this.discardImport();
    this.rows = [];
    this.columns = [];
    this.fixed = [];
    this.mappingError = '';
    this.resetValidation();
    this.step = 2;
  }

  /** Deletes the uploaded import session that will not be confirmed (file removed or replaced, page left). */
  private discardImport(): void {
    const id = this.importId;
    this.importId = '';
    if (id) this.bulkApi.deleteImport(id).subscribe({ error: (err) => console.warn('[asset-bulk] could not discard import', id, err) });
  }

  /** Validate → View Details: the server's error report of this import as an Excel file. */
  downloadErrors(): void {
    if (!this.importId || this.errorsDownloading) return;
    this.errorsDownloading = true;
    this.bulkApi.exportErrors(this.importId).subscribe({
      next: ({ blob, fileName }) => {
        this.errorsDownloading = false;
        const link = document.createElement('a');
        link.href = URL.createObjectURL(blob);
        link.download = fileName;
        link.click();
        setTimeout(() => URL.revokeObjectURL(link.href), 1000);
      },
      error: (err) => {
        this.errorsDownloading = false;
        this.showToast(apiErrorMessage(err, 'The error report could not be downloaded.'), true);
      },
    });
  }

  formatSize(bytes: number): string {
    return bytes >= 1024 * 1024 ? `${(bytes / 1024 / 1024).toFixed(1)} MB` : `${Math.max(1, Math.round(bytes / 1024))} KB`;
  }

  /** Upload tab: Next uploads the file (POST asset-import-export/imports), then goes to Map Fields. */
  importNext(): void {
    if (!this.file) {
      this.fileError = 'Upload a file first.';
      return;
    }
    if (this.upsertKeyError) {
      this.fileError = this.upsertKeyError;
      return;
    }
    if (this.importId) return this.goStep(3);
    if (this.uploading) return;
    if (!this.templateName) {
      this.fileError = 'Choose the template in step 1 first.';
      return;
    }
    this.uploading = true;
    this.fileError = '';
    const file = this.file;
    this.bulkApi.upload(file, this.importType, this.templateName).subscribe({
      next: (res) => {
        this.uploading = false;
        if (this.file !== file) return; // file changed while uploading
        if (!res.id) {
          console.warn('[asset-bulk] upload response has no import id', res.raw);
          this.fileError = 'The server accepted the file but sent no import id, so mapping / validate / import cannot run.';
          this.notify('error', this.fileError, 'Upload failed');
          return;
        }
        this.importId = res.id;
        this.showToast(`${file.name} uploaded.`);
        this.goStep(3);
      },
      error: (err) => {
        this.uploading = false;
        this.fileError = apiErrorMessage(err, 'The file could not be uploaded.');
        this.notify('error', this.fileError, 'Upload failed');
      },
    });
  }

  /** Opens an import tab. Later tabs show what they still need when opened early. */
  goStep(n: number): void {
    if (n !== 5 || !this.importResult) this.importResult = '';
    this.step = n;
    if (n === 3) this.loadMapFields();
  }

  /** GET asset-import-export/fields?importableOnly=false when Map Fields opens; fills the "Mapped To" dropdown. */
  loadMapFields(): void {
    if (this.mapFieldsLoading || this.mapFields.length) return;
    this.mapFieldsLoading = true;
    this.mapFieldsError = '';
    this.bulkApi.fields(false).subscribe({
      next: (list) => {
        this.mapFieldsLoading = false;
        this.mapFields = list
          .filter((f) => f.importable)
          .map((f) => ({ key: f.key, label: f.label, type: f.dataType, mandatory: f.required, allowed: f.allowedValues, local: localFieldOf(f.key, f.label) }));
        if (!this.mapFields.length) this.mapFieldsError = 'The server returned no import fields.';
        // Map the file columns once the dropdown has its options
        else if (this.columns.length && !this.mappedCount) this.autoMap(false);
      },
      error: (err) => {
        this.mapFieldsLoading = false;
        this.mapFieldsError = apiErrorMessage(err, 'The import fields could not be loaded.');
        this.notify('error', this.mapFieldsError);
      },
    });
  }

  /** True when the work of that step is finished. */
  stepDone(n: number): boolean {
    switch (n) {
      case 1: return !!this.templateName || !!this.file;
      case 2: return !!this.file;
      case 3: return this.validated;
      case 4: return this.validated && !!this.serverCheck && this.validCount > 0;
      default: return !!this.importResult;
    }
  }

  // ===== Step 3: mapping =====

  /** Matches each column heading to a field by its label, key or a known alias. */
  autoMap(announce = true): void {
    this.mapMenuOpen = false;
    const taken = new Set<string>();
    for (const col of this.columns) {
      const h = squash(col.header.replace('*', ''));
      const aliasOf = (f: MapField) => (f.local ? FIELDS.find((x) => x.key === f.local)!.aliases.map(squash) : []);
      const f = this.mapFields.find((x) => !taken.has(x.key) && (squash(x.label) === h || squash(x.key) === h || aliasOf(x).includes(h)));
      col.field = f?.key ?? '';
      if (f) taken.add(f.key);
    }
    this.resetValidation();
    if (announce) this.showToast(`${taken.size} of ${this.columns.length} columns mapped automatically.`);
  }

  clearMapping(): void {
    this.mapMenuOpen = false;
    this.columns.forEach((c) => (c.field = ''));
    this.fixed = [];
    this.resetValidation();
  }

  /** Fields chosen more than once. */
  get duplicateFields(): Set<string> {
    const seen = new Set<string>();
    const dup = new Set<string>();
    for (const key of [...this.columns.map((c) => c.field), ...this.fixed.map((f) => f.field)]) {
      if (!key) continue;
      if (seen.has(key)) dup.add(key);
      seen.add(key);
    }
    return dup;
  }

  mapStatus(field: string): 'Mapped' | 'Not Mapped' | 'Duplicate' {
    if (!field) return 'Not Mapped';
    return this.duplicateFields.has(field) ? 'Duplicate' : 'Mapped';
  }

  get mappedCount(): number {
    return this.columns.filter((c) => c.field).length;
  }

  get missingMandatory(): MapField[] {
    const mapped = new Set([...this.columns.map((c) => c.field), ...this.fixed.filter((f) => f.value.trim()).map((f) => f.field)]);
    // Updating existing assets only needs the Asset ID; the rest keep their values
    return this.mapFields.filter((f) => f.mandatory && !mapped.has(f.key) && (this.importType !== 'update' || f.local === 'tag'));
  }

  addFixed(): void {
    this.fixed = [...this.fixed, { field: '', value: '' }];
  }

  removeFixed(i: number): void {
    this.fixed = this.fixed.filter((_, n) => n !== i);
    this.resetValidation();
  }

  onMappingChange(): void {
    this.resetValidation();
  }

  // ===== Step 4: validate =====

  private resetValidation(): void {
    this.validated = false;
    this.serverCheck = null;
    this.serverCheckError = '';
    this.serverIssues = null;
    this.clean = [];
    this.issues = [];
    this.warnings = [];
    this.rowFilter = '';
    this.mappingError = '';
    if (this.step > 3) this.step = 3;
  }

  validate(): void {
    if (!this.file) return;
    // Mapping problems do not block the move: the Validate tab shows them
    if (this.duplicateFields.size) {
      this.mappingError = `Each field can be mapped once: ${[...this.duplicateFields].map((k) => this.mapField(k)?.label ?? k).join(', ')}.`;
      this.step = 4;
      return;
    }
    const missing = this.missingMandatory;
    if (missing.length) {
      this.mappingError = `Map the mandatory field${missing.length > 1 ? 's' : ''}: ${missing.map((f) => f.label).join(', ')}.`;
      this.step = 4;
      return;
    }
    this.mappingError = '';
    const clean: CleanRow[] = [];
    const issues: RowIssue[] = [];
    const seenTags = new Set<string>();
    this.rows.forEach((cells, i) => {
      const rowNo = i + 2; // heading is row 1
      // Values keyed by page field ('tag', 'status', ...) when the server field matches one, else by the server key
      const values: Record<string, string> = {};
      const keyOf = (k: string) => this.localKey(k) || k;
      this.columns.forEach((c, n) => c.field && (values[keyOf(c.field)] = cells[n] ?? ''));
      this.fixed.forEach((f) => f.field && f.value.trim() && !values[keyOf(f.field)] && (values[keyOf(f.field)] = f.value.trim()));
      const tag = (values['tag'] ?? '').trim().toUpperCase();
      const problem = this.rowProblem(values, tag);
      if (problem) {
        issues.push({ row: rowNo, tag: tag || '-', kind: 'Invalid', message: problem });
        return;
      }
      if (seenTags.has(tag)) {
        issues.push({ row: rowNo, tag, kind: 'Duplicate', message: 'Asset ID appears earlier in the file.' });
        return;
      }
      seenTags.add(tag);
      values['tag'] = tag;
      for (const key of ['purchaseDate', 'nextMaintenance'] as const) if (values[key]) values[key] = parseDate(values[key]!) ?? '';
      clean.push({ row: rowNo, values, exists: ASSET_RECORDS.some((a) => a.tag === tag) });
    });
    // Non-blocking rule checks: serial number reuse (same manufacturer) and lifecycle rules
    const warnings: RowWarning[] = [];
    const serials = new Map<string, number>();
    for (const r of clean) {
      const serial = (r.values.serialNumber ?? '').trim().toUpperCase();
      if (serial) {
        const key = `${(r.values.manufacturer ?? '').trim().toUpperCase()}|${serial}`;
        const first = serials.get(key);
        if (first) warnings.push({ row: r.row, tag: r.values.tag ?? '-', message: `Serial Number ${serial} is also used in row ${first}.` });
        else serials.set(key, r.row);
      }
      if ((r.values.status ?? '').toLowerCase() === 'disposed')
        warnings.push({ row: r.row, tag: r.values.tag ?? '-', message: 'Status "Disposed" is a lifecycle stage, not an operational status: set it through Asset Disposal.' });
    }
    this.warnings = warnings;
    this.clean = clean;
    this.issues = issues;
    this.validated = true;
    this.step = 4;
    this.runServerCheck();
  }

  // ===== Server mapping + validation =====

  /** Server result of PUT mapping + POST validate for the current mapping; null until it ran. */
  serverCheck: ImportValidateResult | null = null;
  serverChecking = false;
  serverCheckError = '';

  /** Column heading in the file -> server field key (null = do not import). */
  private mappingBody(): Record<string, string | null> {
    const mapping: Record<string, string | null> = {};
    // The server reads headings without the "required" star ("Asset Name *" is column "Asset Name")
    for (const c of this.columns) mapping[c.header.replace(/\s*\*+\s*$/, '').trim()] = c.field || null;
    return mapping;
  }

  /** "Add More Fields" values: field key -> the value every row gets. */
  private fixedBody(): Record<string, string> {
    const fixed: Record<string, string> = {};
    for (const f of this.fixed) if (f.field && f.value.trim()) fixed[f.field] = f.value.trim();
    return fixed;
  }

  /** Saves the mapping, then validates the rows. */
  private serverCheck$(): Observable<ImportValidateResult> {
    const importId = this.importId;
    if (!importId) return throwError(() => new Error('The file was not uploaded to the server (no import id). Go back to Upload File, remove the file and upload it again.'));
    return this.bulkApi.saveMapping(importId, this.importType, this.mappingBody(), this.fixedBody()).pipe(
      switchMap(() => this.bulkApi.validate(importId)),
      map((check) => {
        this.serverCheck = check;
        return check;
      }),
    );
  }

  /** Server row errors (GET imports/{id}/records); they replace the in-page issues in View Details. */
  serverIssues: RowIssue[] | null = null;
  errorsDownloading = false;

  /** One View Details line per server issue (row, Asset Tag, "Column: message"). */
  private setServerIssues(rows: ImportRecordDto[]): void {
    this.serverIssues = rows.flatMap((r) =>
      (r.issues.length ? r.issues : [r.message || r.status || 'Invalid row.']).map((message) => ({
        row: r.row,
        tag: r.tag || '-',
        kind: /duplicate/i.test(r.status) ? ('Duplicate' as const) : ('Invalid' as const),
        message,
      })),
    );
    this.issues = this.serverIssues;
  }

  /** Rows the server rejected (distinct row numbers). */
  get serverBadRows(): number {
    return new Set((this.serverIssues ?? []).map((i) => i.row)).size;
  }

  private loadServerIssues(importId: string): void {
    this.bulkApi.records(importId).subscribe({
      next: (records) => {
        if (importId !== this.importId || !records.length) return;
        const bad = records.filter((r) => !r.valid);
        this.setServerIssues(bad);
        // Fill in counts the validate response did not send
        const check = this.serverCheck;
        if (check && check.valid === null) check.valid = records.length - bad.length;
        if (check && check.invalid === null) check.invalid = bad.length;
      },
      error: (err) => console.warn('[asset-bulk] could not load server row errors', err),
    });
  }

  /** Next: Validate also saves the mapping and validates on the server. */
  runServerCheck(): void {
    if (this.serverChecking) return;
    this.serverChecking = true;
    this.serverCheckError = '';
    this.serverCheck = null;
    const importId = this.importId;
    this.serverCheck$().subscribe({
      next: (check) => {
        this.serverChecking = false;
        // Row errors come in the validate response ("problems"); else ask GET imports/{id}/records
        if (check.problems.length || check.valid !== null) this.setServerIssues(check.problems);
        else this.loadServerIssues(importId);
        const bad = this.invalidTotal;
        if (bad) this.notify('warning', `${this.validCount} valid, ${bad} invalid record${bad > 1 ? 's' : ''}. See View Details.`, 'Validation finished');
        else this.notify('success', `${this.validCount} records are ready to import.`, 'Validation passed');
      },
      error: (err) => {
        this.serverChecking = false;
        this.serverCheckError = err instanceof Error && !('status' in err) ? err.message : apiErrorMessage(err, 'The server could not validate the file.');
        this.notify('error', this.serverCheckError, 'Validation failed');
      },
    });
  }

  /** First problem with a row, or '' when it is fine. */
  private rowProblem(v: Record<string, string>, tag: string): string {
    const exists = ASSET_RECORDS.some((a) => a.tag === tag);
    for (const f of this.mapFields) {
      const value = (v[f.local ?? f.key] ?? '').trim();
      const isTag = f.local === 'tag';
      const needed = f.mandatory && (this.importType !== 'update' || isTag) && !(this.importType === 'upsert' && exists && !isTag);
      if (needed && !value) return `${f.label} is missing.`;
      if (!value) continue;
      if (/date/i.test(f.type) && !parseDate(value)) return `${f.label} "${value}" is not a valid date.`;
      if (f.allowed.length && !f.allowed.some((a) => a.toLowerCase() === value.toLowerCase())) return `${f.label} "${value}" is not one of: ${f.allowed.join(', ')}.`;
      if (f.allowed.length) continue;
      if (f.local === 'status' && !STATUSES.includes(value as AssetStatus)) return `Status "${value}" is not one of: ${STATUSES.join(', ')}.`;
      if (f.local === 'criticality' && !CRITICALITIES.includes(value as Criticality)) return `Criticality "${value}" is not one of: ${CRITICALITIES.join(', ')}.`;
      if (f.local === 'category' && this.categories.length && !this.categories.includes(value)) return `Category "${value}" does not exist.`;
    }
    if (!/^[A-Z0-9][A-Z0-9-]*$/.test(tag)) return `Asset ID "${tag}" may only use letters, digits and dashes.`;
    if ((this.importType === 'create' || this.importType === 'clone') && exists) return `Asset ID ${tag} already exists.`;
    if (this.importType === 'update' && !exists) return `Asset ID ${tag} was not found.`;
    return '';
  }

  /** Valid rows: the server count when it sent one, else rows minus the server's invalid count, else the in-page count. */
  get validCount(): number {
    const c = this.serverCheck;
    if (c?.valid !== null && c?.valid !== undefined) return c.valid;
    if (c?.invalid !== null && c?.invalid !== undefined) return Math.max(0, this.rows.length - c.invalid);
    return this.clean.length;
  }

  /** Invalid rows: the server count when it sent one, else the in-page count. */
  get invalidTotal(): number {
    const c = this.serverCheck;
    if (c?.invalid !== null && c?.invalid !== undefined) return c.invalid;
    if (c?.valid !== null && c?.valid !== undefined) return Math.max(0, this.rows.length - c.valid);
    return this.invalidCount;
  }

  /** Duplicate rows: the server count when it sent one, else the in-page count. */
  get duplicateTotal(): number {
    return this.serverCheck?.duplicate ?? this.duplicateCount;
  }

  get invalidCount(): number {
    return this.issues.filter((i) => i.kind === 'Invalid').length;
  }

  get duplicateCount(): number {
    return this.issues.filter((i) => i.kind === 'Duplicate').length;
  }

  // ===== Step 5: import =====

  /** Why the import cannot run yet; '' when it can. */
  get importBlocker(): string {
    if (!this.file) return 'Upload a file first.';
    if (this.mappingError) return this.mappingError;
    if (!this.validated) return 'Validate the file first (Map Fields, then Next: Validate).';
    // The server decides what is valid; the in-page row checks are only a preview
    if (this.serverChecking) return 'The server is still validating the file.';
    if (this.serverCheckError) return this.serverCheckError;
    return '';
  }

  /** Final Import button: POST asset-import-export/imports/{importId}/confirm. */
  runImport(): void {
    const blocker = this.importBlocker;
    if (blocker || !this.file) return this.showToast(blocker, true);
    if (!this.importId) return this.showToast('The file was not uploaded to the server. Go back to Upload File and click Next.', true);
    if (this.importing) return;
    if (this.dryRun) {
      // Dry run: the validation result only; nothing is written
      const creates = this.clean.filter((r) => !r.exists).length;
      const updates = this.clean.length - creates;
      this.importResult = `Dry run (${this.importTypeLabel}): ${this.validCount} rows would be imported (${creates} create, ${updates} update), ${this.invalidTotal} rejected, ${this.warnings.length} warnings. Nothing was written.`;
      this.notify('info', this.importResult, 'Dry run complete');
      return;
    }
    this.importing = true;
    this.startProgress();
    const file = this.file;
    const importId = this.importId;
    // Mapping + validate already ran on Next: Validate; run them again only if they did not
    this.importStage = this.serverCheck ? 'Importing…' : 'Validating…';
    (this.serverCheck ? of(this.serverCheck) : this.serverCheck$())
      .pipe(
        // Always call confirm; the server answers with its own error when no row is valid
        switchMap(() => {
          this.importStage = 'Importing…';
          return this.bulkApi.confirm(importId);
        }),
      )
      .subscribe({
      next: (res) => {
        this.importing = false;
        this.stopProgress();
        this.importStage = '';
        this.loadHistory();
        const parts = [
          res.created !== null ? `${res.created} created` : '',
          res.updated !== null ? `${res.updated} updated` : '',
          res.failed ? `${res.failed} failed` : '',
        ].filter(Boolean);
        this.step = 5;
        this.importResult = parts.length ? `Import complete: ${parts.join(', ')}. See the Asset List.` : res.message || 'Import complete. See the Asset List.';
        this.notify(res.failed ? 'warning' : 'success', this.importResult, res.failed ? 'Import finished with errors' : 'Import complete');
        // Start again for the next file
        this.file = null;
        this.importId = '';
        this.rows = [];
        this.columns = [];
        this.fixed = [];
        this.validated = false;
        this.clean = [];
        this.issues = [];
        this.lastImport = file.name;
      },
      error: (err) => {
        this.importing = false;
        clearInterval(this.progressTimer);
        this.progress = 0;
        const stage = this.importStage;
        this.importStage = '';
        const fallback = stage === 'Validating…' ? 'The server could not validate the file.' : 'The import could not be completed.';
        this.notify('error', err instanceof Error && !('status' in err) ? err.message : apiErrorMessage(err, fallback), 'Import failed');
      },
    });
  }

  /** Mapping -> validate -> confirm calls in progress. */
  importing = false;
  /** Label of the running call, shown on the Import button. */
  importStage = '';
  /** File name of the last completed import, shown on the import card. */
  lastImport = '';
  /** Summary of the last import, shown on the Import tab until another tab is opened. */
  importResult = '';

  /** First valid rows, as they will be imported. */
  get previewRows(): CleanRow[] {
    return this.clean.slice(0, 5);
  }

  // ===== Export =====

  setFieldSet(set: FieldSet): void {
    this.fieldSet = set;
    if (set === 'custom') this.loadExportFieldOptions();
  }

  setExportType(type: ExportType): void {
    this.exportType = type;
    if (type === 'custom') this.setFieldSet('custom');
    else if (this.fieldSet === 'custom') this.setFieldSet('standard');
  }

  /** Fills "Choose Fields…" from GET asset-import-export/fields (once). */
  private loadExportFieldOptions(): void {
    if (this.exportFieldOptions.length) return;
    this.bulkApi.fields(false).subscribe({
      next: (list) => (this.exportFieldOptions = list.map((f) => ({ key: f.key, label: f.label }))),
      error: (err) => this.showToast(apiErrorMessage(err, 'The export fields could not be loaded.'), true),
    });
  }

  toggleExportField(key: string, on: boolean): void {
    const next = new Set(this.exportFields);
    if (on) next.add(key);
    else next.delete(key);
    this.exportFields = next;
  }

  /** Called on every filter change; the count call is debounced. */
  refreshExportCount(): void {
    this.exportCount$.next();
  }

  /** Filters as the export API takes them (empty ones left out). */
  private exportFilters(): AssetExportFilters {
    const iso = (d: string, end = false) => (d ? new Date(`${d}T${end ? '23:59:59' : '00:00:00'}`).toISOString() : undefined);
    const f: AssetExportFilters = {
      category: this.filterCategory || undefined,
      locationId: this.filterSite || undefined,
      status: this.filterStatus || undefined,
      criticality: this.filterCriticality || undefined,
      department: this.filterDepartment || undefined,
      nextMaintenanceFrom: iso(this.dateFrom),
      nextMaintenanceTo: iso(this.dateTo, true),
    };
    return Object.fromEntries(Object.entries(f).filter(([, v]) => v)) as AssetExportFilters;
  }

  get hasExportFilters(): boolean {
    return !!(this.filterCategory || this.filterSite || this.filterStatus || this.filterCriticality || this.filterDepartment || this.dateFrom || this.dateTo);
  }

  clearExportFilters(): void {
    this.filterCategory = this.filterSite = this.filterStatus = this.filterCriticality = this.filterDepartment = this.dateFrom = this.dateTo = '';
    this.refreshExportCount();
  }

  /** Export button: POST asset-import-export/exports, then downloads the file the server returns. */
  runExport(): void {
    if (!this.fieldSet) return this.showToast('Choose the fields to export.', true);
    if (this.fieldSet === 'custom' && !this.exportFields.size) return this.showToast('Choose at least one field to export.', true);
    if (this.dateFrom && this.dateTo && this.dateTo < this.dateFrom) return this.showToast('The end date is before the start date.', true);
    if (this.exporting) return;
    this.exporting = true;
    this.bulkApi
      .export({
        exportType: EXPORT_TYPE_API[this.exportType],
        fieldSet: this.fieldSet,
        fields: this.fieldSet === 'custom' ? [...this.exportFields] : null,
        filters: this.exportFilters(),
        fileFormat: this.exportFormat,
      })
      .subscribe({
        next: (res) => {
          this.exporting = false;
          if (res.blob) {
            const link = document.createElement('a');
            link.href = URL.createObjectURL(res.blob);
            link.download = res.fileName;
            link.click();
            setTimeout(() => URL.revokeObjectURL(link.href), 1000);
          } else if (res.downloadUrl) {
            window.open(res.downloadUrl, '_blank');
          } else {
            console.info('[asset-bulk] export response', res.json);
          }
          this.loadHistory();
          this.showToast(res.blob || res.downloadUrl ? `Exported to ${res.fileName}.` : 'Export started. It will appear in Import / Export History.');
        },
        error: (err) => {
          this.exporting = false;
          this.notify('error', apiErrorMessage(err, 'The export failed.'), 'Export failed');
        },
      });
  }

  // ===== Misc =====

  @HostListener('document:click')
  closeMenus(): void {
    this.mapMenuOpen = false;
  }

  @HostListener('document:keydown.escape')
  onEscape(): void {
    this.closeMenus();
    this.historyOpen = this.issuesOpen = false;
    this.rollbackJob = null;
  }

  toggleMapMenu(event: Event): void {
    event.stopPropagation();
    this.mapMenuOpen = !this.mapMenuOpen;
  }

  /** Short success / error alert (kept for the existing call sites). */
  private showToast(message: string, error = false): void {
    this.notify(error ? 'error' : 'success', message);
  }

  // ===== Alerts (top-right) =====

  /** Shows an alert in the top-right stack. Errors stay longer; the same text is not stacked twice. */
  notify(kind: AlertKind, message: string, title = ALERT_TITLES[kind]): void {
    if (!message) return;
    const same = this.alerts.find((a) => a.kind === kind && a.message === message);
    if (same) this.dismissAlert(same.id);
    const alert: PageAlert = { id: ++this.alertSeq, kind, title, message, ms: kind === 'error' || kind === 'warning' ? 8000 : 5000 };
    this.alerts = [alert, ...this.alerts];
    // Keep the stack short
    this.alerts.slice(MAX_ALERTS).forEach((a) => this.dismissAlert(a.id));
    this.startAlertTimer(alert);
  }

  dismissAlert(id: number): void {
    const alert = this.alerts.find((a) => a.id === id);
    if (!alert) return;
    clearTimeout(alert.timer);
    this.alerts = this.alerts.filter((a) => a.id !== id);
  }

  /** Hovering an alert keeps it open; leaving restarts its timer. */
  holdAlert(alert: PageAlert, hold: boolean): void {
    clearTimeout(alert.timer);
    alert.paused = hold;
    if (!hold) this.startAlertTimer(alert);
  }

  alertIcon(kind: AlertKind) {
    return kind === 'success' ? CircleCheck : kind === 'error' ? CircleX : kind === 'warning' ? CircleAlert : Info;
  }

  readonly trackAlert = (_: number, a: PageAlert): number => a.id;

  private startAlertTimer(alert: PageAlert): void {
    alert.timer = setTimeout(() => this.dismissAlert(alert.id), alert.ms);
  }
}

/** Parses CSV text (quoted fields, doubled quotes, line breaks inside quotes; a leading BOM is ignored). */
function parseCsv(text: string): string[][] {
  const rows: string[][] = [];
  let row: string[] = [];
  let cell = '';
  let quoted = false;
  const src = text.replace(/^\uFEFF/, '');
  for (let i = 0; i < src.length; i++) {
    const ch = src[i];
    if (quoted) {
      if (ch === '"' && src[i + 1] === '"') { cell += '"'; i++; }
      else if (ch === '"') quoted = false;
      else cell += ch;
    } else if (ch === '"') quoted = true;
    else if (ch === ',') { row.push(cell); cell = ''; }
    else if (ch === '\n' || ch === '\r') {
      if (ch === '\r' && src[i + 1] === '\n') i++;
      row.push(cell); cell = '';
      if (row.some((c) => c !== '')) rows.push(row);
      row = [];
    } else cell += ch;
  }
  row.push(cell);
  if (row.some((c) => c !== '')) rows.push(row);
  return rows;
}
