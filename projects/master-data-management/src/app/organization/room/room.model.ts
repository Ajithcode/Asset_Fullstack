export type RoomStatus = 'Active' | 'Inactive';

/** A room: the level under a floor (and optionally a zone) in the Site > Building > Floor > Zone > Room hierarchy. */
export interface RoomRecord {
  // Mongo id; empty until the room is saved. Room codes are only unique within a floor, so rows are keyed by id.
  id: string;
  name: string;
  code: string;
  siteName: string;
  buildingId: string;
  buildingName: string;
  floorId: string;
  floorName: string;
  // Optional; a zone on the same floor or one that covers the whole building
  zoneId: string;
  zoneName: string;
  roomType: string;
  description: string;
  capacity: number | null;
  // Square metres
  area: number | null;
  status: RoomStatus;
}

export interface RoomFilters {
  search: string;
  buildingId: string;
  status: '' | RoomStatus;
}

export function blankRoom(): RoomRecord {
  return {
    id: '',
    name: '',
    code: '',
    siteName: '',
    buildingId: '',
    buildingName: '',
    floorId: '',
    floorName: '',
    zoneId: '',
    zoneName: '',
    roomType: '',
    description: '',
    capacity: null,
    area: null,
    // Left empty so the drawer shows "Select …" until the user picks
    status: '' as RoomStatus
  };
}
