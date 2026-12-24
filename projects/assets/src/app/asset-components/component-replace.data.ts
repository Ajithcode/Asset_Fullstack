/**
 * Entity classification and the Replace Component workflow. Reference content only: no records.
 * Spare parts and consumables are owned by Inventory and work orders by Maintenance.
 */

/** Entity types the Asset API accepts for a component (SaveAssetComponentRequest.Entities). */
export type EntityKind = 'Asset' | 'Sub-asset' | 'Installed Component' | 'Spare Part' | 'Consumable';

export const ENTITY_TYPES: { kind: EntityKind; example: string; ownedBy: string; tracked: string }[] = [
  { kind: 'Asset', example: 'The parent equipment itself', ownedBy: 'Assets › Asset Register', tracked: 'Own asset record, tag, lifecycle, location and custodian' },
  { kind: 'Sub-asset', example: 'An independently managed assembly of the asset', ownedBy: 'Assets (child asset via Asset Hierarchy)', tracked: 'Own asset record with a parent asset; own maintenance plan' },
  { kind: 'Installed Component', example: 'A serialised part fitted to the asset', ownedBy: 'Assets › Asset Components', tracked: 'Serial, install / removal dates, life, warranty, history under its parent' },
  { kind: 'Spare Part', example: 'A replacement part held in stock', ownedBy: 'Inventory', tracked: 'Stock quantity by store; issued against a work order when installed' },
  { kind: 'Consumable', example: 'Oil, coolant, filters used up in service', ownedBy: 'Inventory', tracked: 'Quantity consumed, not serialised or tracked as a component' },
];

export const REPLACEMENT_REASONS = ['End of rated life', 'Failure / breakdown', 'Preventive replacement', 'Upgrade / modification', 'Damaged'];
