import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { AuthService } from 'shared-ui';
import { ResourceStore } from '../../../shared/maintenance-api';
import { MaintenanceAudit } from '../../../shared/maintenance.models';
import { CatalogItem, ItemCategory } from './spare-parts-tools.data';

/**
 * Maintenance service spare part (GET / POST / PUT / DELETE /api/spare-parts): the parts catalog with stock, minimum level,
 * unit cost and supplier. The work order's own lines (planned / issued qty, reservation, return) are not stored by the API.
 */
export interface SparePartDto extends MaintenanceAudit {
  partId: string;
  assetId?: string | null;
  assetName?: string | null;
  partName: string;
  category?: string | null;
  quantityInStock: number;
  minimumStockLevel: number;
  unitCost: number;
  supplier?: string | null;
}

const categoryOf = (c: string | null | undefined): ItemCategory => (/tool/i.test(c ?? '') ? 'Tool' : 'Spare Part');

export function catalogFromApi(d: SparePartDto): CatalogItem {
  return {
    code: d.partId,
    description: d.partName,
    category: categoryOf(d.category),
    stock: d.quantityInStock ?? 0,
    min: d.minimumStockLevel ?? 0,
    unit: 'pcs',
    unitCost: d.unitCost ?? 0,
    warehouse: '',
    apiId: d.id,
    supplier: d.supplier ?? '',
    assetId: d.assetId ?? undefined,
    assetName: d.assetName ?? undefined
  };
}

/** Body for POST / PUT: every field, since PUT replaces the record. */
export function catalogToApi(c: CatalogItem): Partial<SparePartDto> {
  return {
    id: c.apiId,
    partId: c.code,
    partName: c.description,
    category: c.category,
    quantityInStock: Math.max(0, Math.round(c.stock)),
    minimumStockLevel: Math.max(0, Math.round(c.min)),
    unitCost: c.unitCost,
    supplier: c.supplier || null,
    assetId: c.assetId ?? null,
    assetName: c.assetName ?? null
  };
}

@Injectable({ providedIn: 'root' })
export class SparePartApi {
  readonly store = new ResourceStore<SparePartDto>(inject(HttpClient), inject(AuthService), 'spare-parts');
}
