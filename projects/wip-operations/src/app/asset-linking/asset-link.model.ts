export type LinkStatus = 'Active' | 'Inactive';

export type RelationshipType =
  | 'System → Component'
  | 'Parent → Child'
  | 'Has Component'
  | 'Part of (Assembly)'
  | 'Drives / Depends On';

export interface RegisterAsset {
  code: string;
  name: string;
  type: string;
  location: string;
  status: LinkStatus;
}

export interface LinkedAsset {
  code: string;
  name: string;
  type: string;
  relationship: string;
  status: LinkStatus;
}

export interface LinkHistoryEntry {
  at: string;
  by: string;
  action: string;
}

export interface AssetLinkRecord {
  /** API record id (`id` is the link no., e.g. LNK-00001) */
  uid?: string;
  id: string;
  primary: RegisterAsset;
  linked: LinkedAsset[];
  relationship: RelationshipType;
  level: string;
  status: LinkStatus;
  effectiveFrom: string;
  effectiveTo: string;
  description: string;
  createdOn: string;
  usedIn: string[];
  dependency: string;
  history: LinkHistoryEntry[];
}
