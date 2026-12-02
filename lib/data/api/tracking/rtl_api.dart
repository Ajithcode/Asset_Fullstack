import 'package:asset360_mobile/data/tracking/device_id.dart';
import 'package:asset360_mobile/data/api/api_client.dart';
import 'package:asset360_mobile/data/api/assets/json_read.dart';
import 'package:asset360_mobile/data/api/tracking/location_history.dart';
import 'package:asset360_mobile/data/api/tracking/rtl_models.dart';
import 'package:asset360_mobile/data/api/tracking/tag_links.dart';
import 'package:asset360_mobile/data/api/tracking/tag_live.dart';

export 'package:asset360_mobile/data/api/tracking/location_history.dart';
export 'package:asset360_mobile/data/api/tracking/rtl_models.dart';
export 'package:asset360_mobile/data/api/tracking/tag_links.dart';
export 'package:asset360_mobile/data/api/tracking/tag_live.dart';

/// Real-Time Location + Locate REST calls of the Tracking service (docs/api/MOBILE-API-HANDOFF.md
/// sections 1 and 2.1; routes in RealTimeLocationEndpoints.cs / LocatingExtensions.cs). The Tracking
/// [ApiClient] adds `clientId` / `tenantId`. LED / buzzer commands go over the /ws/locate WebSocket
/// only (`LocateSocket`), never REST.
class RtlApi {
  const RtlApi(this.client);

  final ApiClient client;

  static const overviewPath = '/api/real-time-location/overview';
  static const tagsPath = '/api/real-time-location/tags';
  static const eventsPath = '/api/real-time-location/events';
  static String trailPath(String assetId) => '/api/real-time-location/assets/${Uri.encodeComponent(assetId)}/trail';
  static String tagGatewayPath(String tagId) => '/api/locating/tags/${Uri.encodeComponent(tagId)}/gateway';
  static String tagCommandsPath(String tagId) => '/api/locating/tags/${Uri.encodeComponent(tagId)}/commands';

  /// Trail ranges (server default 30m) and event ranges (server default 24h).
  static const trailRanges = ['30m', '1h', '24h', '7d'];
  static const eventRanges = ['1h', '24h', '7d'];

  Future<Object?> _get(String path, [Map<String, Object?> query = const {}]) async {
    final q = <String, dynamic>{
      for (final e in query.entries)
        if (e.value != null && !(e.value is String && (e.value as String).trim().isEmpty)) e.key: e.value,
    };
    return (await client.get<Object?>(path, query: q.isEmpty ? null : q)).data;
  }

  /// [floorPlanId] = the plan shown on the map ("assets in view" = located on it); empty = all floors.
  Future<RtlOverview> getOverview({String? siteId, String? floorPlanId}) async =>
      RtlOverview.fromJson(await _get(overviewPath, {'siteId': siteId, 'floorPlanId': floorPlanId}));

  /// GET /tags: the newest location of every tag heard in the last [minutes] (the socket's rows; the
  /// fallback poll while the socket is down). Same filters as `tagsLiveUri`.
  Future<List<TagLocation>> getTags({
    int minutes = 1440,
    String? siteId,
    String? floorPlanId,
    String? zoneId,
    bool zonedOnly = false,
  }) async => TagLocation.parseList(
    await _get(tagsPath, {
      'minutes': minutes,
      'siteId': siteId,
      'floorPlanId': floorPlanId,
      'zoneId': zoneId,
      'zonedOnly': zonedOnly ? true : null,
    }),
  );

  /// [pageSize] 1–100.
  Future<RtlEventPage> getEvents({
    String range = '24h',
    String? siteId,
    int page = 1,
    int pageSize = 10,
    String? assetId,
    String? eventType,
  }) async => RtlEventPage.fromJson(
    await _get(eventsPath, {
      'range': range,
      'siteId': siteId,
      'page': page,
      'pageSize': pageSize.clamp(1, 100),
      'assetId': assetId,
      'eventType': eventType,
    }),
  );

  /// 404 (no tracked tag linked) comes out as an `ApiException` with `isNotFound`.
  Future<RtlTrail> getTrail(String assetId, {String range = '30m'}) async =>
      RtlTrail.fromJson(await _get(trailPath(assetId), {'range': range}));

  static const zonesPath = '/api/real-time-location/zones';
  static const tagIdsPath = '/api/tag-ids';
  static String assetMovementPath(String assetId) => '$tagIdsPath/asset-movement/${Uri.encodeComponent(assetId)}';

  /// GET /api/tag-ids/asset-movement/{assetId}?from=&to=: the zone visits of one asset, oldest first. [from] / [to]
  /// are sent as ISO UTC only when given (without them the server uses the last 24 h on its own UTC clock); the
  /// longest period is 31 days (else 400). The single-asset route answers with the ASSET itself (code: `result.Items[0]`,
  /// not a page); a page-shaped reply is accepted too. 404 = no tag in Tag Management is mapped to the asset
  /// (`ApiException.isNotFound`); null = the reply had no asset.
  Future<AssetMovement?> getAssetMovement(String assetId, {DateTime? from, DateTime? to}) async => AssetMovement.fromBody(
    await _get(assetMovementPath(assetId), {
      'from': from?.toUtc().toIso8601String(),
      'to': to?.toUtc().toIso8601String(),
    }),
    assetId: assetId,
  );

  static const zoneVisitsPath = '$tagIdsPath/zone-visits';

  /// GET /api/tag-ids/zone-visits?assetId=&from=&to=&page=&pageSize=: the zone visits of one asset (`ZoneVisit` documents of the
  /// fast resolver), NEWEST FIRST by `enteredAt`; every page is read (pageSize 200). [from] / [to] ISO UTC only when given
  /// (default last 24 h; at most 31 days). An older server answers 404 (`ApiException.isNotFound`): the caller falls back to
  /// [getAssetMovement].
  ///
  /// Also returns the top-level `tagLinked` / `tagId` of the first page (null when an older server does not send them).
  Future<({List<LocationVisit> visits, bool? tagLinked, String? tagId})> getZoneVisits(String assetId,
      {DateTime? from, DateTime? to, int pageSize = 200}) async {
    final out = <LocationVisit>[];
    bool? tagLinked;
    String? tagId;
    for (var page = 1; page <= 50; page++) {
      final body = await _get(zoneVisitsPath, {
        'assetId': assetId,
        'from': from?.toUtc().toIso8601String(),
        'to': to?.toUtc().toIso8601String(),
        'page': page,
        'pageSize': pageSize,
      });
      final j = body is Map ? jMap(body) : const <String, dynamic>{};
      if (page == 1) {
        final tl = j['tagLinked'];
        tagLinked = tl is bool ? tl : null;
        final t = j['tagId'];
        tagId = t is String && t.trim().isNotEmpty ? t.trim() : null;
      }
      final rows = [for (final e in jItems(body)) if (e is Map) LocationVisit.fromZoneVisit(jMap(e))];
      out.addAll(rows);
      final totalPages = jInt(j['totalPages']);
      if (rows.isEmpty || (totalPages != null ? page >= totalPages : rows.length < pageSize)) break;
    }
    return (visits: out, tagLinked: tagLinked, tagId: tagId);
  }

  /// GET /api/real-time-location/zones (`clientId` / `tenantId` added by the client): every drawn zone with its current MDM name.
  Future<List<RtlZone>> getZones() async => RtlZone.parseList(await _get(zonesPath));

  /// GET /api/tag-ids with page=1.. pageSize=200 until the last page (Tag Management: every tag with its linked
  /// asset). Used to find the tag of a (parent) asset.
  ///
  /// [assetRegistrationId] (new, 30 Nov) returns only that asset's tag(s); an older server ignores it and answers every
  /// tag, so the paging below stays and the caller still matches the asset ([findTagForAsset]).
  Future<List<TagIdRow>> getTagIds({int pageSize = 200, String? assetRegistrationId}) async {
    final out = <TagIdRow>[];
    for (var page = 1; page <= 50; page++) {
      final body = await _get(tagIdsPath, {'page': page, 'pageSize': pageSize, 'assetRegistrationId': assetRegistrationId});
      final rows = [for (final e in jItems(body)) ?TagIdRow.tryParse(e)];
      out.addAll(rows);
      final j = body is Map ? jMap(body) : const <String, dynamic>{};
      final totalPages = jInt(j['totalPages']);
      if (rows.isEmpty || (totalPages != null ? page >= totalPages : rows.length < pageSize)) break;
    }
    return out;
  }

  Future<LocateTagGateway> getTagGateway(String tagId) async =>
      LocateTagGateway.fromJson(await _get(tagGatewayPath(normalizeTagId(tagId))));

  /// [limit] 1–100 (server default 20).
  Future<List<LocateCommandRecord>> getTagCommands(String tagId, {int limit = 20}) async =>
      LocateCommandRecord.parseList(await _get(tagCommandsPath(normalizeTagId(tagId)), {'limit': limit.clamp(1, 100)}));
}

/// Tag ids are case-insensitive with ':' and '-' stripped (`C3:00:00:AA:BB:01` → `c30000aabb01`),
/// like TagGatewayLookup.NormalizeId on the server.
String normalizeTagId(String id) => normaliseDeviceId(id);
