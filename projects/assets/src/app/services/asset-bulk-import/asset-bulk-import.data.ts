/**
 * Static demo data for Bulk Import / Export: the fields of the import file (what GET asset-import-export/fields
 * returned) and the import / export jobs already in the history (GET asset-import-export/history).
 */
import { SAMPLE_ASSETS, SAMPLE_PEOPLE, mockOnly, sampleDay } from 'shared-ui';
import type { ImportExportHistoryDto, ImportFieldDto } from './asset-bulk-import';

export const ASSET_STATUSES = ['Active', 'Under Maintenance', 'In Repair', 'Disposed', 'In Storage', 'Checked Out'];
export const ASSET_CRITICALITIES = ['Critical', 'High', 'Medium', 'Low'];

/** Columns of the import file, in template order. `record` is the AssetRecord property the column fills. */
export const IMPORT_FIELDS: (ImportFieldDto & { record: string; standard: boolean })[] = [
  { key: 'assetTag', label: 'Asset Tag', dataType: 'Text', required: true, importable: true, allowedValues: [], description: 'Unique, e.g. AST-0061', record: 'tag', standard: true },
  { key: 'assetName', label: 'Asset Name', dataType: 'Text', required: true, importable: true, allowedValues: [], description: '', record: 'name', standard: true },
  { key: 'category', label: 'Category', dataType: 'Lookup', required: true, importable: true, allowedValues: [], description: 'An existing asset category', record: 'category', standard: true },
  { key: 'assetType', label: 'Asset Type', dataType: 'Lookup', required: true, importable: true, allowedValues: [], description: '', record: 'type', standard: true },
  { key: 'manufacturer', label: 'Manufacturer', dataType: 'Text', required: false, importable: true, allowedValues: [], description: '', record: 'manufacturer', standard: true },
  { key: 'model', label: 'Model', dataType: 'Text', required: false, importable: true, allowedValues: [], description: '', record: 'model', standard: true },
  { key: 'serialNumber', label: 'Serial Number', dataType: 'Text', required: false, importable: true, allowedValues: [], description: '', record: 'serialNumber', standard: false },
  { key: 'purchaseDate', label: 'Purchase Date', dataType: 'Date', required: false, importable: true, allowedValues: [], description: 'yyyy-mm-dd or dd/mm/yyyy', record: 'purchaseDate', standard: false },
  { key: 'site', label: 'Site', dataType: 'Lookup', required: false, importable: true, allowedValues: [], description: '', record: 'site', standard: true },
  { key: 'area', label: 'Area', dataType: 'Text', required: false, importable: true, allowedValues: [], description: 'Building, floor or room', record: 'area', standard: true },
  { key: 'custodian', label: 'Custodian', dataType: 'Text', required: false, importable: true, allowedValues: [], description: '', record: 'custodian', standard: true },
  { key: 'department', label: 'Department', dataType: 'Text', required: false, importable: true, allowedValues: [], description: '', record: 'department', standard: false },
  { key: 'status', label: 'Status', dataType: 'Lookup', required: false, importable: true, allowedValues: ASSET_STATUSES, description: '', record: 'status', standard: true },
  { key: 'criticality', label: 'Criticality', dataType: 'Lookup', required: false, importable: true, allowedValues: ASSET_CRITICALITIES, description: '', record: 'criticality', standard: true },
  { key: 'nextMaintenanceDate', label: 'Next Maintenance', dataType: 'Date', required: false, importable: true, allowedValues: [], description: 'yyyy-mm-dd or dd/mm/yyyy', record: 'nextMaintenance', standard: false },
];

/** Jobs already run, newest first. New imports and exports of the session are added on top. */
export const HISTORY_SEED: ImportExportHistoryDto[] = mockOnly(
  () => {
    const by = SAMPLE_PEOPLE.map((p) => p.name);
    const total = SAMPLE_ASSETS.length;
    const job = (n: number, fileName: string, type: 'Import' | 'Export', records: number, status: 'Completed' | 'Failed', daysAgo: number, who: string): ImportExportHistoryDto => ({
      id: `IEJ-${String(n).padStart(4, '0')}`, jobNumber: `IEJ-${String(n).padStart(4, '0')}`, fileName, type, records, status, at: `${sampleDay(-daysAgo)}T${String(9 + (n % 8)).padStart(2, '0')}:${String((n * 17) % 60).padStart(2, '0')}:00`, by: who,
    });
    return [
      job(8, 'Assets_Update.xlsx', 'Import', 12, 'Completed', 6, by[0]),
      job(7, 'Assets.csv', 'Import', 9, 'Failed', 12, by[0]),
      job(6, 'Asset_Export.xlsx', 'Export', total, 'Completed', 20, by[2]),
      job(5, 'HVAC_Assets.xlsx', 'Import', 9, 'Completed', 34, by[3]),
      job(4, 'Asset_Export_Electrical.csv', 'Export', 12, 'Completed', 48, by[1]),
      job(3, 'IT_Laptops.xlsx', 'Import', 4, 'Completed', 62, by[6]),
      job(2, 'Warehouse_Assets.xlsx', 'Import', 18, 'Failed', 75, by[5]),
      job(1, 'Initial_Asset_Register.xlsx', 'Import', total, 'Completed', 120, by[0]),
    ];
  },
  [] as ImportExportHistoryDto[],
);
