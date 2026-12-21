import { Boxes, Crown, LucideIconData, Users } from 'lucide-angular';
import { RoleBoard } from '../../ov/board/board.model';
import { ASSET_OWNER } from './roles/asset-owner';
import { EXECUTIVE_ROLE } from './roles/executive';
import { INVENTORY_MANAGER } from './roles/inventory-manager';
import { MAINTENANCE_MANAGER } from './roles/maintenance-manager';
import { OPERATIONS_MANAGER } from './roles/operations-manager';
import { SITE_MANAGER } from './roles/site-manager';
import { TECHNICIAN } from './roles/technician';

/** The roles of the Role-based Dashboard, in tab order (the first is the default) */
export const ROLE_BOARDS: RoleBoard[] = [
  MAINTENANCE_MANAGER,
  OPERATIONS_MANAGER,
  INVENTORY_MANAGER,
  ASSET_OWNER,
  SITE_MANAGER,
  TECHNICIAN,
  EXECUTIVE_ROLE,
];

/** Page-header icon where it differs from the role's tab icon */
export const ROLE_HEAD_ICONS: Partial<Record<string, LucideIconData>> = {
  'maintenance-manager': Users,
  'inventory-manager': Boxes,
  executive: Crown,
};
