import { Injectable } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable, map } from 'rxjs';
import { AuthService, environment } from 'shared-ui';
import { ASSET_API, MEDIA_API, TENANT, apiErrorMessage } from '../services/asset-api';

export type Status = 'Active' | 'Inactive';

/** Asset type (UI shape) from /api/asset-category-types. */
export interface AppAssetType {
  id: string;
  categoryId: string;
  categoryName: string;
  name: string;
  code: string;
  description: string;
  status: Status;
  imageUrl: string | null;
  modelCount: number;
  /** Registered assets of this type. */
  assetCount: number;
}

/** Asset model (UI shape) from /api/asset-models: the Model Master record. */
export interface AppAssetModel {
  id: string;
  assetTypeId: string;
  name: string;
  code: string;
  manufacturerId: string | null;
  manufacturer: string;
  status: Status;
  specs: { label: string; value: string }[];
  warrantyMonths: number | null;
  usefulLifeYears: number | null;
  /** yyyy-MM-dd, '' when not announced. */
  endOfSupport: string;
  componentTemplate: string;
  maintenanceTemplate: string;
  inspectionTemplate: string;
  meters: { name: string; unit: string }[];
  sensors: string[];
  /** Registered assets of this model. */
  assetCount: number;
}

/** Manufacturer Master record (Master Data: /api/master-data/manufacturers). */
export interface AppManufacturer {
  id: string;
  name: string;
  code: string;
  country: string;
  website: string;
  /** Support contact: the support e-mail, phone or portal, whichever is set first. */
  support: string;
  status: Status;
  modelCount: number;
  record: ManufacturerDto;
}

export interface AssetTypeFormValue {
  categoryId: string;
  name: string;
  code: string;
  description: string;
  status: Status;
  imageUrl?: string | null;
}

export interface AssetModelFormValue {
  assetTypeId: string;
  name: string;
  code: string;
  manufacturerId?: string | null;
  manufacturer: string;
  status: Status;
  warrantyMonths: number | null;
  usefulLifeYears: number | null;
  endOfSupport: string;
}

export interface ManufacturerFormValue {
  name: string;
  code: string;
  country: string;
  website: string;
  support: string;
  status: Status;
}

// ===== API contracts (System.Text.Json camelCase) =====

interface AssetCategoryTypeDto {
  id: string;
  categoryId: string;
  categoryName: string | null;
  typeName: string;
  typeCode: string;
  description: string | null;
  status: string | null;
  imageUrl: string | null;
  modelCount: number;
  assetCount?: number;
}

interface CreateAssetCategoryTypeRequest {
  categoryId: string;
  typeName: string;
  typeCode: string;
  description: string | null;
  status: string;
  createdBy: string;
  clientId: string;
  tenantId: string;
  imageUrl: string | null;
}

interface UpdateAssetCategoryTypeRequest {
  categoryId: string;
  typeName: string;
  typeCode: string;
  description: string | null;
  status: string;
  imageUrl: string | null;
}

interface AssetModelDto {
  id: string;
  assetTypeId: string;
  assetTypeName: string | null;
  modelName: string;
  modelCode: string;
  manufacturerId: string | null;
  manufacturerName: string;
  status: string | null;
  specs?: { label: string | null; value: string | null }[] | null;
  warrantyMonths?: number | null;
  usefulLifeYears?: number | null;
  endOfSupport?: string | null;
  componentTemplate?: string | null;
  maintenanceTemplate?: string | null;
  inspectionTemplate?: string | null;
  meters?: { name: string | null; unit: string | null }[] | null;
  sensors?: string[] | null;
  assetCount?: number;
}

/** Body for both POST and PUT /api/asset-models (every field is replaced, so send them all). */
interface SaveAssetModelRequest {
  assetTypeId: string;
  modelName: string;
  modelCode: string;
  manufacturerId: string | null;
  manufacturerName: string;
  status: string;
  createdBy: string | null;
  clientId: string | null;
  tenantId: string | null;
  specs: { label: string; value: string | null }[];
  warrantyMonths: number | null;
  usefulLifeYears: number | null;
  endOfSupport: string | null;
  componentTemplate: string | null;
  maintenanceTemplate: string | null;
  inspectionTemplate: string | null;
  meters: { name: string; unit: string | null }[];
  sensors: string[];
}

interface ManufacturerSupportDto {
  supportEmail: string | null;
  supportPhone: string | null;
  supportHours: string | null;
  supportPortalUrl: string | null;
  defaultWarrantyMonths: number | null;
  warrantyTerms: string | null;
  serviceResponseHours: number | null;
  authorizedServiceCenters: string | null;
}

/** GET /api/master-data/manufacturers row (ManufacturerResponse). */
export interface ManufacturerDto {
  id: string;
  manufacturerName: string;
  code: string;
  country: string | null;
  website: string | null;
  description: string | null;
  contactPerson: string | null;
  email: string | null;
  phoneNumber: string | null;
  models: unknown[] | null;
  modelCount: number;
  status: string | null;
  isDeleted?: boolean;
  support: ManufacturerSupportDto | null;
}

function toStatus(status: string | null | undefined): Status {
  return status?.toLowerCase() === 'inactive' ? 'Inactive' : 'Active';
}

function toAppType(dto: AssetCategoryTypeDto): AppAssetType {
  return {
    id: dto.id,
    categoryId: dto.categoryId,
    categoryName: dto.categoryName ?? '',
    name: dto.typeName,
    code: dto.typeCode,
    description: dto.description ?? '',
    status: toStatus(dto.status),
    imageUrl: dto.imageUrl ?? null,
    modelCount: dto.modelCount ?? 0,
    assetCount: dto.assetCount ?? 0,
  };
}

function toAppModel(dto: AssetModelDto): AppAssetModel {
  return {
    id: dto.id,
    assetTypeId: dto.assetTypeId,
    name: dto.modelName,
    code: dto.modelCode,
    manufacturerId: dto.manufacturerId ?? null,
    manufacturer: dto.manufacturerName ?? '',
    status: toStatus(dto.status),
    specs: (dto.specs ?? []).filter((s) => s.label).map((s) => ({ label: s.label ?? '', value: s.value ?? '' })),
    warrantyMonths: dto.warrantyMonths ?? null,
    usefulLifeYears: dto.usefulLifeYears ?? null,
    endOfSupport: dto.endOfSupport ? dto.endOfSupport.slice(0, 10) : '',
    componentTemplate: dto.componentTemplate ?? '',
    maintenanceTemplate: dto.maintenanceTemplate ?? '',
    inspectionTemplate: dto.inspectionTemplate ?? '',
    meters: (dto.meters ?? []).filter((m) => m.name).map((m) => ({ name: m.name ?? '', unit: m.unit ?? '' })),
    sensors: dto.sensors ?? [],
    assetCount: dto.assetCount ?? 0,
  };
}

function toAppManufacturer(dto: ManufacturerDto): AppManufacturer {
  const s = dto.support;
  return {
    id: dto.id,
    name: dto.manufacturerName,
    code: dto.code ?? '',
    country: dto.country ?? '',
    website: dto.website ?? '',
    support: s?.supportEmail || s?.supportPhone || s?.supportPortalUrl || dto.email || dto.phoneNumber || '',
    status: toStatus(dto.status),
    modelCount: dto.modelCount ?? 0,
    record: dto,
  };
}

@Injectable({ providedIn: 'root' })
export class AssetTypesModelsService {
  private readonly typesUrl = `${ASSET_API}asset-category-types`;
  private readonly modelsUrl = `${ASSET_API}asset-models`;
  private readonly manufacturersUrl = `${environment.assetMasterDataApiUrl}api/master-data/manufacturers`;

  constructor(private readonly http: HttpClient, private readonly auth: AuthService) {}

  private get user(): string {
    return this.auth.getUserEmail() || 'unknown';
  }

  errorMessage(err: unknown, fallback: string): string {
    return apiErrorMessage(err, fallback);
  }

  /** POST {media}upload: stores an image and returns its URL. */
  uploadImage(file: File): Observable<string> {
    const form = new FormData();
    form.append('file', file, file.name);
    form.append('category', 'asset-types');
    return this.http.post<{ url: string }>(`${MEDIA_API}upload`, form).pipe(map((r) => r.url));
  }

  // ===== Asset types =====

  /** GET /api/asset-category-types */
  getTypes(): Observable<AppAssetType[]> {
    return this.http.get<AssetCategoryTypeDto[]>(this.typesUrl).pipe(map((list) => (list ?? []).map(toAppType)));
  }

  /** POST /api/asset-category-types */
  createType(form: AssetTypeFormValue): Observable<AppAssetType> {
    const body: CreateAssetCategoryTypeRequest = {
      categoryId: form.categoryId,
      typeName: form.name,
      typeCode: form.code,
      description: form.description || null,
      status: form.status,
      createdBy: this.user,
      clientId: TENANT.clientId,
      tenantId: TENANT.tenantId,
      imageUrl: form.imageUrl ?? null,
    };
    return this.http.post<AssetCategoryTypeDto>(this.typesUrl, body).pipe(map(toAppType));
  }

  /** PUT /api/asset-category-types/{id} */
  updateType(id: string, form: AssetTypeFormValue): Observable<AppAssetType> {
    const body: UpdateAssetCategoryTypeRequest = {
      categoryId: form.categoryId,
      typeName: form.name,
      typeCode: form.code,
      description: form.description || null,
      status: form.status,
      imageUrl: form.imageUrl ?? null,
    };
    return this.http.put<AssetCategoryTypeDto>(`${this.typesUrl}/${encodeURIComponent(id)}`, body).pipe(map(toAppType));
  }

  /** PUT body values that keep a type as it is; spread over it to change one thing. */
  typeForm(t: AppAssetType): AssetTypeFormValue {
    return { categoryId: t.categoryId, name: t.name, code: t.code, description: t.description, status: t.status, imageUrl: t.imageUrl };
  }

  /** DELETE /api/asset-category-types/{id} (409 while it has models or field layouts). */
  deleteType(id: string): Observable<void> {
    return this.http.delete<void>(`${this.typesUrl}/${encodeURIComponent(id)}`);
  }

  // ===== Asset models =====

  /** GET /api/asset-category-types/{id} — one type as saved now. */
  getType(id: string): Observable<AppAssetType> {
    return this.http.get<AssetCategoryTypeDto>(`${this.typesUrl}/${encodeURIComponent(id)}`).pipe(map(toAppType));
  }

  /** GET /api/asset-models/{id} — one model as saved now. */
  getModel(id: string): Observable<AppAssetModel> {
    return this.http.get<AssetModelDto>(`${this.modelsUrl}/${encodeURIComponent(id)}`).pipe(map(toAppModel));
  }

  /** GET /api/asset-models */
  getModels(): Observable<AppAssetModel[]> {
    return this.http.get<AssetModelDto[]>(this.modelsUrl).pipe(map((list) => (list ?? []).map(toAppModel)));
  }

  /** POST /api/asset-models (specs, templates, meters and sensors start empty). */
  createModel(form: AssetModelFormValue): Observable<AppAssetModel> {
    return this.http.post<AssetModelDto>(this.modelsUrl, this.modelBody(form, null)).pipe(map(toAppModel));
  }

  /** PUT /api/asset-models/{id}; keeps the stored specs, templates, meters and sensors. */
  updateModel(current: AppAssetModel, form: AssetModelFormValue): Observable<AppAssetModel> {
    return this.http
      .put<AssetModelDto>(`${this.modelsUrl}/${encodeURIComponent(current.id)}`, this.modelBody(form, current))
      .pipe(map(toAppModel));
  }

  /** Form values that keep a model as it is; spread over it to change one thing (e.g. status). */
  modelForm(m: AppAssetModel): AssetModelFormValue {
    return {
      assetTypeId: m.assetTypeId,
      name: m.name,
      code: m.code,
      manufacturerId: m.manufacturerId,
      manufacturer: m.manufacturer,
      status: m.status,
      warrantyMonths: m.warrantyMonths,
      usefulLifeYears: m.usefulLifeYears,
      endOfSupport: m.endOfSupport,
    };
  }

  /** DELETE /api/asset-models/{id} */
  deleteModel(id: string): Observable<void> {
    return this.http.delete<void>(`${this.modelsUrl}/${encodeURIComponent(id)}`);
  }

  private modelBody(form: AssetModelFormValue, current: AppAssetModel | null): SaveAssetModelRequest {
    return {
      assetTypeId: form.assetTypeId,
      modelName: form.name,
      modelCode: form.code,
      manufacturerId: form.manufacturerId ?? null,
      manufacturerName: form.manufacturer,
      status: form.status,
      createdBy: current ? null : this.user,
      clientId: current ? null : TENANT.clientId,
      tenantId: current ? null : TENANT.tenantId,
      specs: (current?.specs ?? []).map((s) => ({ label: s.label, value: s.value || null })),
      warrantyMonths: form.warrantyMonths,
      usefulLifeYears: form.usefulLifeYears,
      endOfSupport: form.endOfSupport || null,
      componentTemplate: current?.componentTemplate || null,
      maintenanceTemplate: current?.maintenanceTemplate || null,
      inspectionTemplate: current?.inspectionTemplate || null,
      meters: (current?.meters ?? []).map((m) => ({ name: m.name, unit: m.unit || null })),
      sensors: current?.sensors ?? [],
    };
  }

  // ===== Manufacturer Master (Master Data service) =====

  /** GET /api/master-data/manufacturers (deleted records left out). */
  getManufacturers(): Observable<AppManufacturer[]> {
    return this.http.get<ManufacturerDto[] | { items?: ManufacturerDto[] }>(this.manufacturersUrl).pipe(
      map((res) => (Array.isArray(res) ? res : res?.items ?? [])),
      map((list) => list.filter((x) => x.id && x.isDeleted !== true).map(toAppManufacturer)),
    );
  }

  /** POST /api/master-data/manufacturers */
  createManufacturer(form: ManufacturerFormValue): Observable<AppManufacturer> {
    return this.http
      .post<ManufacturerDto>(this.manufacturersUrl, {
        ...this.manufacturerBody(form, null),
        createdBy: this.user,
        clientId: TENANT.clientId,
        tenantId: TENANT.tenantId,
      })
      .pipe(map(toAppManufacturer));
  }

  /** PUT /api/master-data/manufacturers/{id}: the other Master Data fields are sent back unchanged. */
  updateManufacturer(current: AppManufacturer, form: ManufacturerFormValue): Observable<AppManufacturer> {
    return this.http
      .put<ManufacturerDto>(`${this.manufacturersUrl}/${encodeURIComponent(current.id)}`, {
        ...this.manufacturerBody(form, current.record),
        updatedBy: this.user,
      })
      .pipe(map(toAppManufacturer));
  }

  manufacturerForm(x: AppManufacturer): ManufacturerFormValue {
    return { name: x.name, code: x.code, country: x.country, website: x.website, support: x.support, status: x.status };
  }

  /** DELETE /api/master-data/manufacturers/{id} (409 while models or assets use it). */
  deleteManufacturer(id: string): Observable<void> {
    return this.http.delete<void>(`${this.manufacturersUrl}/${encodeURIComponent(id)}`);
  }

  private manufacturerBody(form: ManufacturerFormValue, current: ManufacturerDto | null) {
    const support = form.support.trim();
    const s = current?.support ?? null;
    // The support contact goes where it fits: e-mail, web address or phone / free text.
    const isEmail = /@/.test(support);
    const isUrl = /^(https?:\/\/|www\.)/i.test(support);
    return {
      manufacturerName: form.name,
      code: form.code,
      country: form.country || null,
      website: form.website || null,
      description: current?.description ?? null,
      contactPerson: current?.contactPerson ?? null,
      email: current?.email ?? null,
      phoneNumber: current?.phoneNumber ?? null,
      models: current?.models ?? null,
      status: form.status,
      support: {
        supportEmail: isEmail ? support : support ? null : s?.supportEmail ?? null,
        supportPhone: !isEmail && !isUrl && support ? support : support ? null : s?.supportPhone ?? null,
        supportPortalUrl: isUrl ? support : support ? null : s?.supportPortalUrl ?? null,
        supportHours: s?.supportHours ?? null,
        defaultWarrantyMonths: s?.defaultWarrantyMonths ?? null,
        warrantyTerms: s?.warrantyTerms ?? null,
        serviceResponseHours: s?.serviceResponseHours ?? null,
        authorizedServiceCenters: s?.authorizedServiceCenters ?? null,
      },
    };
  }
}
