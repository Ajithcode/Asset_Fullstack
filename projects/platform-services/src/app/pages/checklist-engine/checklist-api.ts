import { ChecklistTemplate, HistoryEntry, ItemType, TemplateIconKey, TemplateItem, TemplateStatus, VersionEntry } from './checklist-common.data';
import { localIso } from './checklist-common';
import { ChecklistItem, DataType, TYPE_DEFAULTS } from './checklist-items/checklist-items.data';

/** Shapes of the Checklist Engine API, and their conversion to and from what the pages use. */

export interface ApiDefinition {
  text: string; helpText?: string | null; responseType: string; options?: string[]; passOptions?: string[]; unit?: string | null; dataType?: string | null;
  maxLength?: number | null; fileTypes?: string[]; minValue?: number | null; maxValue?: number | null; required: boolean;
}

export interface ApiItem {
  id: string; code: string; category: string | null; tags: string[]; modules: string[]; definition: ApiDefinition; name: string; itemType: ItemType; mandatory: boolean;
  active: boolean; usedIn: number;
}

export interface ApiDraftItem { key: string; libraryItemId: string | null; definition: ApiDefinition | null; }
export interface ApiDraft { sections: { key: string; title: string; items: ApiDraftItem[] }[]; settings?: object; }

export interface ApiTemplate {
  id: string; code: string; name: string; description: string | null; category: string | null; modules: string[]; publishedVersion: number | null; hasUnpublishedChanges: boolean;
  itemCount: number; updatedAt: string | null; displayStatus: TemplateStatus; applicableTo: string | null; frequency: string | null; version: string; draftVersion: string;
  assignments: number; createdAt: string | null; createdBy: string | null;
}

export interface ApiVersion { templateId: string; version: number; label: string; publishedAt: string; publishedBy: string | null; notes: string | null; live: boolean; }
export interface ApiUsage { module: string; context: string; assetCategory: string | null; mandatory: boolean; nextDue: string | null; }
export interface ApiHistory { at: string | null; by: string | null; text: string; }
export interface ApiModuleUsage { templateId: string; module: string | null; year: number; month: number; count: number; }
export interface ApiTransfer { file: string; direction: 'Import' | 'Export'; rows: number; at: string | null; by: string | null; status: 'Completed' | 'Failed'; }

/** What the template forms send; a field left out stays as it is */
export interface TemplateBody {
  name: string; category: string; description?: string; applicableTo?: string; frequency?: string; version?: string; status?: TemplateStatus; numberOfItems?: number;
  modules?: string[]; draft?: ApiDraft;
}

/** All item types of the server, by the names it uses */
export const API_ITEM_TYPES: ItemType[] = ['Numeric', 'Single Select', 'Yes / No', 'Pass / Fail', 'Text', 'Date', 'Photo', 'Attachment', 'Signature'];
export const API_NUMBER_TYPES: DataType[] = ['Number', 'Decimal', 'Integer'];
/** Longest text answer when an item sets no limit of its own */
const MAX_TEXT = 4000;

const RESPONSE_TYPES: Record<string, ItemType> = {
  YesNo: 'Yes / No', PassFail: 'Pass / Fail', Choice: 'Single Select', Numeric: 'Numeric', Text: 'Text', Date: 'Date', Photo: 'Photo', Attachment: 'Attachment', Signature: 'Signature'
};

const CATEGORY_ICONS: Record<string, TemplateIconKey> = {
  Maintenance: 'gear', Compliance: 'shield', Safety: 'hardhat', Environment: 'leaf', Operations: 'file', Inventory: 'box', Calibration: 'briefcase', Facility: 'building',
  Security: 'shield', Fleet: 'zap', Project: 'building'
};

export function itemFromApi(i: ApiItem): ChecklistItem {
  const d = i.definition;
  return {
    id: i.id, code: i.code, name: i.name, category: i.category ?? '', type: i.itemType, mandatory: i.mandatory, active: i.active, usedIn: i.usedIn,
    variable: TYPE_DEFAULTS[i.itemType].variable, dataType: i.itemType === 'Numeric' ? (d.dataType as DataType | null) ?? 'Number' : TYPE_DEFAULTS[i.itemType].dataType,
    min: d.minValue ?? null, max: d.maxValue ?? null, unit: d.unit ?? '', options: d.options ?? [], maxLength: i.itemType === 'Text' ? d.maxLength ?? MAX_TEXT : null,
    fileTypes: (d.fileTypes ?? []).join(' / '), description: d.helpText ?? ''
  };
}

/** `source`: the item as the server has it, whose passing options are kept as far as they still exist */
export function itemToApi(f: ChecklistItem, source?: ApiItem): object {
  return {
    name: f.name, category: f.category, itemType: f.type, mandatory: f.mandatory, status: f.active ? 'Active' : 'Inactive', description: f.description,
    inputConfiguration: {
      dataType: f.type === 'Numeric' ? f.dataType : null, minValue: f.min, maxValue: f.max, unit: f.unit, options: f.options,
      passOptions: (source?.definition.passOptions ?? []).filter((p) => f.options.includes(p)), maxLength: f.maxLength, multiline: f.type === 'Text',
      fileTypes: f.fileTypes.split(/[/,]/).map((t) => t.trim()).filter(Boolean)
    }
  };
}

const local = (iso: string | null): string => (iso ? localIso(new Date(iso)) : '');

const versionFromApi = (v: ApiVersion): VersionEntry =>
  ({ version: v.label, date: local(v.publishedAt).slice(0, 10), by: v.publishedBy ?? '—', note: v.notes || (v.version === 1 ? 'Initial version' : 'New version') });

export function templateFromApi(t: ApiTemplate, versions: ApiVersion[] = []): ChecklistTemplate {
  return {
    id: t.id, code: t.code, name: t.name, category: t.category ?? '', applicableTo: t.applicableTo ?? '', items: t.itemCount, version: t.version, status: t.displayStatus,
    updated: local(t.updatedAt), icon: CATEGORY_ICONS[t.category ?? ''] ?? 'clipboard', createdBy: t.createdBy ?? '—', createdOn: local(t.createdAt).slice(0, 10),
    frequency: t.frequency ?? '', description: t.description ?? '', assignments: t.assignments, versions: versions.filter((v) => v.templateId === t.id).map(versionFromApi),
    history: [], modules: t.modules, draftVersion: t.draftVersion, published: t.publishedVersion !== null, unpublished: t.publishedVersion !== null && t.hasUnpublishedChanges
  };
}

export const historyFromApi = (h: ApiHistory): HistoryEntry => ({ at: local(h.at), by: h.by ?? '—', text: h.text });

/** The items of a draft, in order; `library` names those just picked, which have no definition of their own yet */
export function draftItems(draft: ApiDraft, library: ChecklistItem[] = []): (TemplateItem & { section: number; index: number })[] {
  return draft.sections.flatMap((s, section) => s.items.map((i, index) => {
    const picked = i.definition ? null : library.find((x) => x.id === i.libraryItemId);
    return {
      section, index, name: i.definition?.text ?? picked?.name ?? '—', type: i.definition ? RESPONSE_TYPES[i.definition.responseType] ?? 'Text' : picked?.type ?? 'Text',
      mandatory: i.definition?.required ?? picked?.mandatory ?? false
    };
  }));
}

/**
 * The label "Create version" publishes: the draft's own when nothing is published yet or somebody chose one, otherwise the
 * next major version. The server proposes the next minor one.
 */
export function newVersionLabel(t: ChecklistTemplate): string | undefined {
  const [major = 1, minor = 0] = t.version.replace('v', '').split('.').map(Number);
  return t.published && t.draftVersion === `v${major}.${minor + 1}` ? `v${major + 1}.0` : undefined;
}
