import { inject } from '@angular/core';
import { ResolveFn } from '@angular/router';
import { InventoryApi, LIVE } from './inventory-api';

/** Loads what a screen shows into its data file, before the screen opens. */
export type PageLoader = (api: InventoryApi) => Promise<void>;

/**
 * Route resolver of a screen: in api mode its data is read from the Inventory service first. The demo needs none. When
 * the service cannot be reached the screen still opens, with a message.
 */
export function preload(loader: () => Promise<PageLoader>): ResolveFn<boolean> {
  return async () => {
    if (!LIVE) return true;
    const api = inject(InventoryApi);
    await api.read(async () => (await loader())(api));
    return true;
  };
}
