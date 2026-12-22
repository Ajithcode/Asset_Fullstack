import { SAMPLE_ASSETS, mockOnly } from 'shared-ui';

/** Asset details the Maintenance pages show (asset panel, location block, pickers). */
export interface CatalogAsset {
  tag: string;
  name: string;
  type: string;
  site: string;
  building: string;
  area: string;
  department: string;
  manufacturer: string;
  model: string;
  serial: string;
  image?: string;
}

/** The sample asset register (same tags, names and locations as the Assets module). Empty in api mode. */
export const ASSET_CATALOG: CatalogAsset[] = mockOnly(
  () =>
    SAMPLE_ASSETS.map((r) => ({
      tag: r.tag,
      name: r.name,
      type: r.type,
      site: r.siteName,
      building: r.building,
      area: r.zone,
      department: r.department,
      manufacturer: r.manufacturer,
      model: r.model,
      serial: r.serial,
      image: r.image
    })),
  [] as CatalogAsset[]
);

export function findCatalogAsset(tag: string | null | undefined): CatalogAsset | undefined {
  const t = (tag ?? '').trim().toLowerCase();
  return t ? ASSET_CATALOG.find((a) => a.tag.toLowerCase() === t) : undefined;
}
