/**
 * Production jobs shared by the WIP Operations overview. The static demo list was removed: it stays empty until the
 * WIP production order API feeds the overview, so the board shows its empty state.
 */
import type { ProductionOrder } from './module-widgets';

export const PRODUCTION_ORDERS: ProductionOrder[] = [];
