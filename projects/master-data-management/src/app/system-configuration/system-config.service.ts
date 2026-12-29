import { toTimeZoneId } from 'shared-ui';
import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, catchError, map, of, switchMap, tap, throwError } from 'rxjs';
import { environment } from 'shared-ui';
import { CURRENCIES } from '../organization/organization/organization.data';
import { ApiCodeStore } from '../shared/code-store';
import { MDM_API, MdmApi, MdmAudit } from '../shared/mdm-api';
import { DATE_FORMATS, LANGUAGE_CODES, TIME_FORMATS, defaultSettings } from './system-config.data';
import { ChartPreview, ChartTypeRecord, ConfigStatus, SyncStatusRecord, SystemSettings, UpdateSourceRecord } from './system-config.model';

/* System configuration masters and settings, backed by /api/master-data. */

/** `yyyy-mm-ddThh:mm` from an API timestamp, as the pages show it. */
function stampOf(value: string | null | undefined): string {
  return (value ?? '').slice(0, 16);
}

function statusOf(value: string | null): ConfigStatus {
  return value === 'Inactive' ? 'Inactive' : 'Active';
}

/** Code-keyed master with a status PATCH, plus GET /next-code and GET /options. */
abstract class ConfigStore<T extends { code: string; name: string }, TDto extends MdmAudit> extends ApiCodeStore<T, TDto> {
  protected readonly http = inject(HttpClient);

  /** GET /next-code: the next free code in the series (e.g. SYNC-004), for a new record. */
  nextCode(): Observable<string> {
    const params = new HttpParams().set('clientId', environment.clientId);
    return this.http.get<{ code: string }>(`${MDM_API}${this.resource}/next-code`, { params }).pipe(map((r) => r.code));
  }

  /** GET /options: the form's choice lists. */
  protected fetchOptions<O>(): Observable<O> {
    const params = new HttpParams().set('clientId', environment.clientId);
    return this.http.get<O>(`${MDM_API}${this.resource}/options`, { params });
  }

  setStatus(record: T, status: ConfigStatus): Observable<T> {
    const id = this.idOf(record.code);
    if (!id) return throwError(() => new Error('Record not found.'));
    return this.api.setStatus<TDto>(this.resource, id, status).pipe(
      map((dto) => {
        const saved = this.toRecord(dto);
        this.save(saved, record.code);
        return saved;
      })
    );
  }
}

interface SyncStatusDto extends MdmAudit {
  statusName: string;
  code: string;
  description: string | null;
  color: string | null;
  isSuccess: boolean;
}

@Injectable({ providedIn: 'root' })
export class SyncStatusService extends ConfigStore<SyncStatusRecord, SyncStatusDto> {
  protected readonly resource = 'api-sync-statuses';

  constructor() {
    super();
  }

  /** Colour swatches (lower case, as the records are shown) and statuses. */
  options(): Observable<{ colors: string[]; statuses: string[] }> {
    return this.fetchOptions<{ colors: string[]; statuses: string[] }>().pipe(
      map((o) => ({ colors: (o.colors ?? []).map((c) => c.toLowerCase()), statuses: o.statuses ?? [] }))
    );
  }

  protected toRecord(dto: SyncStatusDto): SyncStatusRecord {
    return {
      code: dto.code,
      name: dto.statusName,
      description: dto.description ?? '',
      // The API stores colours in upper case; the swatches are lower case
      color: (dto.color ?? '').toLowerCase(),
      isSuccess: dto.isSuccess,
      status: statusOf(dto.status),
      createdOn: stampOf(dto.createdAt),
      updatedOn: stampOf(dto.updatedAt)
    };
  }

  protected toRequest(r: SyncStatusRecord): object {
    return { statusName: r.name, code: r.code, description: r.description, color: r.color, isSuccess: r.isSuccess, status: r.status };
  }
}

interface ChartTypeDto extends MdmAudit {
  chartTypeName: string;
  code: string;
  category: string;
  description: string | null;
  iconUrl: string | null;
  previewType: string | null;
}

@Injectable({ providedIn: 'root' })
export class ChartTypeService extends ConfigStore<ChartTypeRecord, ChartTypeDto> {
  protected readonly resource = 'chart-types';

  constructor() {
    super();
  }

  /** Categories (standard plus ones already in use), built-in previews and statuses. */
  options(): Observable<{ categories: string[]; previewIcons: string[]; statuses: string[] }> {
    return this.fetchOptions<{ categories: string[]; previewIcons: string[]; statuses: string[] }>();
  }

  protected toRecord(dto: ChartTypeDto): ChartTypeRecord {
    return {
      code: dto.code,
      name: dto.chartTypeName,
      category: dto.category,
      description: dto.description ?? '',
      preview: (dto.previewType as ChartPreview) || 'column',
      image: dto.iconUrl,
      status: statusOf(dto.status),
      createdOn: stampOf(dto.createdAt),
      updatedOn: stampOf(dto.updatedAt)
    };
  }

  protected toRequest(r: ChartTypeRecord): object {
    return { chartTypeName: r.name, code: r.code, category: r.category, description: r.description, iconUrl: r.image, previewType: r.preview, status: r.status };
  }
}

interface UpdateSourceDto extends MdmAudit {
  sourceName: string;
  code: string;
  type: string;
  description: string | null;
}

@Injectable({ providedIn: 'root' })
export class UpdateSourceService extends ConfigStore<UpdateSourceRecord, UpdateSourceDto> {
  protected readonly resource = 'update-sources';

  constructor() {
    super();
  }

  /** Source types (standard plus ones already in use) and statuses. */
  options(): Observable<{ types: string[]; statuses: string[] }> {
    return this.fetchOptions<{ types: string[]; statuses: string[] }>();
  }

  protected toRecord(dto: UpdateSourceDto): UpdateSourceRecord {
    return {
      code: dto.code,
      name: dto.sourceName,
      type: dto.type,
      description: dto.description ?? '',
      status: statusOf(dto.status),
      createdOn: stampOf(dto.createdAt),
      updatedOn: stampOf(dto.updatedAt)
    };
  }

  protected toRequest(r: UpdateSourceRecord): object {
    return { sourceName: r.name, code: r.code, type: r.type, description: r.description, status: r.status };
  }
}

/** General section as the API stores it: codes instead of the labels the page shows. */
interface GeneralDto {
  systemName: string;
  systemUrl: string | null;
  defaultTimeZone: string;
  dateFormat: string;
  timeFormat: string;
  defaultLanguage: string;
  defaultCurrency: string;
  recordsPerPage: number;
  enableAuditLog: boolean;
  allowOfflineMode: boolean;
  systemMaintenanceMode: boolean;
}

type SettingsDto = { general: GeneralDto; updatedAt: string | null } & { [K in Exclude<keyof SystemSettings, 'general'>]?: Partial<SystemSettings[K]> | null };

/** Label whose value starts with `code`, e.g. 'AED' -> 'AED - UAE Dirham'; falls back to the code. */
function labelFor(labels: string[], code: string, keyOf: (label: string) => string): string {
  return labels.find((l) => keyOf(l) === code) ?? code;
}

/** GET /system-settings/options: General tab choices as stored value + shown label. */
export interface SettingOption {
  value: string;
  label: string;
}

export interface SettingsOptions {
  timeZones: SettingOption[];
  dateFormats: SettingOption[];
  timeFormats: SettingOption[];
  languages: SettingOption[];
  currencies: SettingOption[];
  recordsPerPage: number[];
}

type ChoiceKind = 'dateFormats' | 'timeFormats' | 'languages' | 'currencies';

const firstWord = (label: string) => label.split(' ')[0];
const timeKey = (label: string) => label.replace(/ \(.*$/, '').replace(' ', '');

/** One settings document per client, read and saved whole. */
@Injectable({ providedIn: 'root' })
export class SystemSettingsService {
  private readonly http = inject(HttpClient);
  private readonly api = inject(MdmApi);
  private settings: SystemSettings = defaultSettings();
  private savedOn = '';
  private choiceLists: SettingsOptions | null = null;

  /** The General tab choices from the API, once loaded (null until then or if the call failed). */
  choices(): SettingsOptions | null {
    return this.choiceLists;
  }

  /** GET /system-settings/options; a failure leaves the page's own lists in place. */
  loadOptions(): Observable<SettingsOptions | null> {
    return this.http.get<SettingsOptions>(`${MDM_API}system-settings/options`).pipe(
      tap((o) => (this.choiceLists = o)),
      catchError(() => of(null))
    );
  }

  private valueOf(kind: ChoiceKind, label: string): string | undefined {
    return this.choiceLists?.[kind]?.find((o) => o.label === label)?.value;
  }

  private labelOf(kind: ChoiceKind, value: string): string | undefined {
    return this.choiceLists?.[kind]?.find((o) => o.value === value)?.label;
  }

  /** A copy to edit; nothing changes until `save`. */
  draft(): SystemSettings {
    return structuredClone(this.settings);
  }

  current(): SystemSettings {
    return this.settings;
  }

  lastSaved(): string {
    return this.savedOn;
  }

  /** GET the choice lists (once), then the client's settings; sections never saved come back with the API defaults. */
  load(): Observable<SystemSettings> {
    const params = new HttpParams().set('clientId', environment.clientId);
    const choices = this.choiceLists ? of(this.choiceLists) : this.loadOptions();
    return choices.pipe(
      switchMap(() => this.http.get<SettingsDto>(`${MDM_API}system-settings`, { params })),
      map((dto) => this.adopt(dto))
    );
  }

  save(settings: SystemSettings): Observable<SystemSettings> {
    const { general, ...sections } = settings;
    const body = {
      clientId: environment.clientId,
      tenantId: environment.tenantId,
      updatedBy: this.api.actor(),
      general: {
        systemName: general.systemName,
        systemUrl: general.systemUrl,
        defaultTimeZone: toTimeZoneId(general.timeZone),
        dateFormat: this.valueOf('dateFormats', general.dateFormat) ?? firstWord(general.dateFormat),
        timeFormat: this.valueOf('timeFormats', general.timeFormat) ?? timeKey(general.timeFormat),
        defaultLanguage: this.valueOf('languages', general.language) ?? LANGUAGE_CODES[general.language] ?? general.language,
        defaultCurrency: this.valueOf('currencies', general.currency) ?? firstWord(general.currency),
        recordsPerPage: general.recordsPerPage,
        enableAuditLog: general.auditLog,
        allowOfflineMode: general.offlineMode,
        systemMaintenanceMode: general.maintenanceMode
      } satisfies GeneralDto,
      ...sections
    };
    return this.http.put<SettingsDto>(`${MDM_API}system-settings`, body).pipe(map((dto) => this.adopt(dto)));
  }

  /** Default code references, so the referenced master can't be deleted. */
  isDefault(kind: 'updateSource' | 'chartType', code: string): boolean {
    return this.settings.defaults[kind] === code;
  }

  usesSyncStatus(code: string): boolean {
    return this.settings.integration.failedSyncStatus === code;
  }

  usesSource(code: string): boolean {
    return this.settings.defaults.updateSource === code || this.settings.integration.sources.includes(code);
  }

  private adopt(dto: SettingsDto): SystemSettings {
    const defaults = defaultSettings();
    const g = dto.general;
    const timeZone = g.defaultTimeZone;
    const language =
      this.labelOf('languages', g.defaultLanguage) ??
      Object.keys(LANGUAGE_CODES).find((name) => LANGUAGE_CODES[name] === g.defaultLanguage) ??
      g.defaultLanguage;
    const settings: SystemSettings = {
      ...defaults,
      general: {
        systemName: g.systemName,
        systemUrl: g.systemUrl ?? '',
        timeZone,
        dateFormat: this.labelOf('dateFormats', g.dateFormat) ?? labelFor(DATE_FORMATS, g.dateFormat, firstWord),
        timeFormat: this.labelOf('timeFormats', g.timeFormat) ?? labelFor(TIME_FORMATS, g.timeFormat, timeKey),
        language,
        currency: this.labelOf('currencies', g.defaultCurrency) ?? labelFor(CURRENCIES, g.defaultCurrency, firstWord),
        recordsPerPage: g.recordsPerPage,
        auditLog: g.enableAuditLog,
        offlineMode: g.allowOfflineMode,
        maintenanceMode: g.systemMaintenanceMode
      }
    };
    // Other sections are stored as the page sends them; missing or null values keep the page defaults
    for (const key of Object.keys(defaults) as (keyof SystemSettings)[]) {
      const section = dto[key as Exclude<keyof SystemSettings, 'general'>];
      if (key === 'general' || !section) continue;
      const kept = Object.fromEntries(Object.entries(section).filter(([, v]) => v !== null && v !== undefined));
      (settings as unknown as Record<string, object>)[key] = { ...defaults[key], ...kept };
    }
    this.settings = settings;
    this.savedOn = stampOf(dto.updatedAt);
    return settings;
  }
}
