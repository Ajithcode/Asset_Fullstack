import 'package:asset360_mobile/data/api/assets/json_read.dart';
import 'package:asset360_mobile/data/api/tracking/rtl_models.dart' show ZoneDirectory, zoneDisplayName;
import 'package:asset360_mobile/data/api/tracking/tracking_models.dart' show jUtc;

/// Location History = zone VISITS (docs/api/MOBILE-API-CHANGES.md section 6):
/// GET /api/tag-ids/asset-movement/{assetId}?from=&to= (one asset, always with history) or
/// GET /api/tag-ids/asset-movement?history=true&assetId=…&page=&pageSize=200 (pages of assets).
/// Parsing never throws.

/// The ranges of the chips: 24 h (the server default), 7 d, 31 d (the server maximum).
enum HistoryRange {
  h24('24 h', Duration(hours: 24)),
  d7('7 d', Duration(days: 7)),
  d31('31 d', Duration(days: 31));

  const HistoryRange(this.label, this.span);

  final String label;
  final Duration span;

  /// The server's own default period: no `from` / `to` are sent (the server's UTC clock decides).
  bool get serverDefault => this == h24;
}

/// One stay in a zone: the worker-resolved zone readings grouped into a visit, oldest first.
class LocationVisit {
  const LocationVisit({
    this.fromPlace,
    this.zoneId,
    this.zoneName,
    this.zoneCode,
    this.floorName,
    this.gatewayIds = const [],
    this.from,
    this.to,
    this.minutes = 0,
    this.readings = 0,
    this.fromZoneId,
    this.isCurrent = false,
  });

  /// The zone id of the previous visit (zone-visits only; null for the first visit).
  final String? fromZoneId;

  /// Still there (zone-visits `isCurrent` / no `exitedAt`): [minutes] is the time so far.
  final bool isCurrent;

  /// The zone the asset came from (a name as the server sent it); null for the first visit of the period.
  final String? fromPlace;
  final String? zoneId, zoneName, zoneCode, floorName;
  final List<String> gatewayIds;
  final DateTime? from, to;
  final double minutes;
  final int readings;

  /// Where the asset was: the zone name; null name → the zone id; no zone → `Gateway <gatewayIds[0]>`; nothing →
  /// "Unknown location". Zone names come from MDM at read time (never cached), the zone is keyed by id.
  String get place {
    final z = zoneDisplayName(zoneId, zoneName);
    if (z != null) return z;
    final g = gatewayIds.where((g) => g.trim().isNotEmpty).firstOrNull;
    return g != null ? 'Gateway ${g.trim()}' : 'Unknown location';
  }

  /// The same visit as the CURRENT location: no end, [minutes] = the time so far.
  LocationVisit asCurrent() => LocationVisit(
    fromPlace: fromPlace,
    zoneId: zoneId,
    zoneName: zoneName,
    zoneCode: zoneCode,
    floorName: floorName,
    gatewayIds: gatewayIds,
    from: from,
    to: null,
    minutes: minutes,
    readings: readings,
    fromZoneId: fromZoneId,
    isCurrent: true,
  );

  /// [place] with the zone named by the CURRENT zones list (zoneId, else the message's name, else the gateway / unknown).
  String placeWith(ZoneDirectory dir) {
    final n = dir.nameOf(zoneId, fallback: zoneName);
    return n ?? place;
  }

  /// "Hall A → Hall B" with both zones mapped by id through [dir] (`fromZoneId` / `zoneId`); a missing id falls back to the
  /// server's `fromPlace` text.
  String movementWith(ZoneDirectory dir) {
    final from = dir.nameOf(fromZoneId, fallback: fromPlace)?.trim();
    return from == null || from.isEmpty ? placeWith(dir) : '$from → ${placeWith(dir)}';
  }

  /// "Hall A → Hall B"; the first visit of the period has no origin and shows just the place.
  String get movement => fromPlace == null || fromPlace!.trim().isEmpty ? place : '${fromPlace!.trim()} → $place';

  /// One row of GET /api/tag-ids/zone-visits: `enteredAt` / `exitedAt` (null = current) / `durationSec` (so far when current).
  factory LocationVisit.fromZoneVisit(Map<String, dynamic> j) {
    final exited = jUtc(j['exitedAt']);
    final current = j['isCurrent'] == true || exited == null;
    return LocationVisit(
      fromPlace: jStr(j['fromZoneName'])?.trim(),
      fromZoneId: jStr(j['fromZoneId'])?.trim(),
      zoneId: jStr(j['zoneId'])?.trim(),
      zoneName: jStr(j['zoneName'])?.trim(),
      gatewayIds: const [],
      from: jUtc(j['enteredAt']),
      to: current ? null : exited,
      minutes: (jNum(j['durationSec']) ?? 0) / 60,
      isCurrent: current,
    );
  }

  factory LocationVisit.fromJson(Map<String, dynamic> j) => LocationVisit(
    fromPlace: jStr(j['fromPlace'])?.trim(),
    zoneId: jStr(j['zoneId'])?.trim(),
    zoneName: jStr(j['zoneName'])?.trim(),
    zoneCode: jStr(j['zoneCode'])?.trim(),
    floorName: jStr(j['floorName'])?.trim(),
    gatewayIds: [for (final g in jStrings(j['gatewayIds'])) g.trim()],
    from: jUtc(j['from']),
    to: jUtc(j['to']),
    minutes: jNum(j['minutes']) ?? 0,
    readings: jInt(j['readings']) ?? 0,
  );
}

/// One asset of the movement answer, with its visits.
class AssetMovement {
  const AssetMovement({
    required this.assetId,
    this.assetCode,
    this.assetName,
    this.tagIds = const [],
    this.visits = const [],
    this.from,
    this.to,
  });

  final String assetId;
  final String? assetCode, assetName;
  final List<String> tagIds;
  final List<LocationVisit> visits;

  /// The period the server used (its UTC clock when the app sent none).
  final DateTime? from, to;

  /// The asset item inside a page / the single-asset body; null when [body] has no asset.
  static AssetMovement? tryParse(Map<String, dynamic> item, {DateTime? from, DateTime? to}) {
    final id = jStr(item['assetRegistrationId'])?.trim() ?? '';
    if (id.isEmpty) return null;
    return AssetMovement(
      assetId: id,
      assetCode: jStr(item['assetCode'])?.trim(),
      assetName: jStr(item['assetName'])?.trim(),
      tagIds: jStrings(item['tagIds']),
      visits: [
        for (final v in jList(item['history']))
          if (v is Map) LocationVisit.fromJson(jMap(v)),
      ],
      from: from,
      to: to,
    );
  }

  /// A reply of either route: the single asset itself, or a page `{ from, to, items: [asset] }` (the item whose
  /// id / code is [assetId], else the first). Null = no asset in it.
  static AssetMovement? fromBody(Object? body, {String? assetId}) {
    final j = jMap(body);
    final from = jUtc(j['from']), to = jUtc(j['to']);
    if (j.containsKey('items')) {
      final items = [for (final e in jList(j['items'])) if (e is Map) jMap(e)];
      final want = assetId?.trim().toLowerCase();
      final hit =
          items.where((i) => want != null && ((jStr(i['assetRegistrationId'])?.toLowerCase() == want) || (jStr(i['assetCode'])?.toLowerCase() == want))).firstOrNull ??
          items.firstOrNull;
      return hit == null ? null : tryParse(hit, from: from, to: to);
    }
    return tryParse(j, from: from, to: to);
  }
}

/// One row of the history list: a Zone In or a Zone Out (the web turns each visit into these).
class HistoryEvent {
  const HistoryEvent({
    required this.type,
    required this.at,
    required this.visit,
    this.minutes,
    this.soFar = false,
  });

  /// `Zone In` | `Zone Out`.
  final String type;
  final DateTime? at;
  final LocationVisit visit;

  /// Time spent in the zone, in minutes (on the Zone Out row, and on the Zone In row of the current visit).
  final double? minutes;

  /// The current location: "Current", [minutes] = time so far, no Zone Out.
  final bool soFar;

  bool get isIn => type == 'Zone In';
}

/// Each visit = Zone In at its start (`enteredAt` / `from`) and Zone Out at its end (`exitedAt` / `to`); a CURRENT visit
/// (`isCurrent`, no end) has no Zone Out: "Current", time so far. [visits] may come in either order; the events are returned
/// NEWEST FIRST (the zone-visits order, by `enteredAt`; a Zone Out is shown above the Zone In of its own visit).
List<HistoryEvent> historyEvents(List<LocationVisit> visits) {
  final sorted = [...visits]..sort((a, b) => (b.from ?? DateTime.utc(0)).compareTo(a.from ?? DateTime.utc(0)));
  final out = <HistoryEvent>[];
  for (final v in sorted) {
    final current = v.isCurrent || v.to == null;
    if (!current) out.add(HistoryEvent(type: 'Zone Out', at: v.to, visit: v, minutes: v.minutes));
    out.add(HistoryEvent(type: 'Zone In', at: v.from, visit: v, minutes: current ? v.minutes : null, soFar: current));
  }
  return out;
}

/// A visit list of one asset (either endpoint), newest first.
class LocationHistory {
  const LocationHistory({this.assetName, this.assetCode, this.visits = const [], this.noTag = false, this.tagId, this.tagLinked = false});

  /// zone-visits said `tagLinked: true` (a tag exists; an empty list then means no visit in the period).
  final bool tagLinked;

  /// The linked tag (`tagId` of zone-visits, only when exactly one matched).
  final String? tagId;

  final String? assetName, assetCode;
  final List<LocationVisit> visits;

  /// zone-visits `tagLinked == false`, or the older `asset-movement/{assetId}` answered 404: no tag in Tag Management is mapped to the asset.
  final bool noTag;
}

/// "255 min", "4 h 15 min", "1 d 2 h" for a time spent; "x min so far" is built by the caller.
String minutesText(double minutes) {
  final m = minutes.round();
  if (m < 60) return '$m min';
  if (m < 24 * 60) return m % 60 == 0 ? '${m ~/ 60} h' : '${m ~/ 60} h ${m % 60} min';
  final d = m ~/ (24 * 60), h = (m % (24 * 60)) ~/ 60;
  return h == 0 ? '$d d' : '$d d $h h';
}
