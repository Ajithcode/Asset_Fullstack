/**
 * Static demo: components, spare parts and asset documents linked to a service request.
 * Kept in memory per request id, so links and unlinks hold while the app stays open.
 */

export interface SrLinkedPart {
  partNo: string;
  qty: number;
  /** yyyy-mm-dd */
  date: string;
  wo: string;
}

export interface SrLinks {
  /** Component tags linked to the request. */
  components: string[];
  /** Spare parts linked by hand (on top of the parts issued against the linked work order). */
  parts: SrLinkedPart[];
  /** Parts of the linked work order that were unlinked from the request. */
  hiddenParts: string[];
  /** Asset document ids linked to the request. */
  documents: number[];
}

const LINKS = new Map<string, SrLinks>();

/** Links of a request (created empty on first use). */
export function srLinks(requestId: string): SrLinks {
  let links = LINKS.get(requestId);
  if (!links) {
    links = { components: [], parts: [], hiddenParts: [], documents: [] };
    LINKS.set(requestId, links);
  }
  return links;
}
