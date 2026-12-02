import 'package:flutter_riverpod/flutter_riverpod.dart';

import 'package:asset360_mobile/data/api/api_exception.dart';
import 'package:asset360_mobile/data/api/assets/assets_api.dart';
import 'package:asset360_mobile/data/repositories/rtl_repository.dart';

/// Sub assets (Asset Hierarchy) and the Tag Management lookup that Locate / LED / Live Tracking of a sub asset use
/// (docs/api/MOBILE-API-CHANGES.md section 7). Tests: test/live/sub_assets_test.dart.

/// GET /api/asset-hierarchy once, as the web's `loadSubAssets` index. A failed call = the list WITHOUT sub assets
/// (never an error screen).
final subAssetIndexProvider = FutureProvider<SubAssetIndex>((ref) async {
  try {
    return SubAssetIndex.build(await ref.watch(assetsApiProvider).hierarchy());
  } catch (_) {
    return SubAssetIndex.empty;
  }
}, retry: (_, _) => null);

/// An asset a sub asset hangs under (the row it is listed under): what the tag lookup needs.
typedef ParentAsset = ({String assetId, String? assetTag, String? name});

/// The tag linked to [parent] in Tag Management, or null = "No tag linked": `GET /api/tag-ids?assetRegistrationId=<id>` (only
/// that asset's tags; paging as before), Inactive rows ignored ([findTagForAsset]). An older server ignores the filter and
/// answers every tag: the same matching (registration id, else asset code = asset tag, else name) finds it.
final parentTagProvider = FutureProvider.autoDispose.family<TagIdRow?, ParentAsset>((ref, p) async {
  final rows = await ref.watch(rtlApiProvider).getTagIds(assetRegistrationId: p.assetId);
  return findTagForAsset(rows, assetId: p.assetId, assetTag: p.assetTag, name: p.name);
}, retry: (_, _) => null);

typedef HistoryQuery = ({String assetId, HistoryRange range});

/// The zone visits of one asset for one chip, newest first. 24 h = the server's default period (sends no from / to).
/// Reads `GET /api/tag-ids/zone-visits`; an older server (404) falls back to `GET /api/tag-ids/asset-movement/{assetId}`
/// (the asset item itself, or 404 = no tag mapped → [LocationHistory.noTag]).
final locationHistoryProvider = FutureProvider.autoDispose.family<LocationHistory, HistoryQuery>((ref, q) async {
  final now = rtlServerClock.now(DateTime.now());
  final from = q.range.serverDefault ? null : now.subtract(q.range.span);
  final to = q.range.serverDefault ? null : now;
  final api = ref.watch(rtlApiProvider);
  try {
    final r = await api.getZoneVisits(q.assetId, from: from, to: to);
    // tagLinked false = no tracker in Tag Management; missing (older server) = just the list.
    return LocationHistory(visits: r.visits, noTag: r.tagLinked == false, tagLinked: r.tagLinked == true, tagId: r.tagId);
  } on ApiException catch (e) {
    if (e.kind != ApiErrorKind.notFound) rethrow;
  }
  try {
    final m = await api.getAssetMovement(q.assetId, from: from, to: to);
    if (m == null) return const LocationHistory();
    // The older visits are oldest first and the last one is where the asset is now: no Zone Out, "so far".
    final v = m.visits;
    final converted = [
      for (final (i, x) in v.indexed)
        if (i == v.length - 1) x.asCurrent() else x,
    ];
    return LocationHistory(assetName: m.assetName, assetCode: m.assetCode, visits: converted);
  } on ApiException catch (e) {
    if (e.kind == ApiErrorKind.notFound) return const LocationHistory(noTag: true);
    rethrow;
  }
}, retry: (_, _) => null);
