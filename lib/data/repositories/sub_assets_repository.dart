import 'package:flutter_riverpod/flutter_riverpod.dart';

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

/// Every Tag Management row (all pages of GET /api/tag-ids).
final tagIdRowsProvider = FutureProvider.autoDispose<List<TagIdRow>>(
  (ref) => ref.watch(rtlApiProvider).getTagIds(),
  retry: (_, _) => null,
);

/// The tag linked to [parent] ([findTagForAsset]), or null = "No tag linked".
final parentTagProvider = FutureProvider.autoDispose.family<TagIdRow?, ParentAsset>((ref, p) async {
  final rows = await ref.watch(tagIdRowsProvider.future);
  return findTagForAsset(rows, assetId: p.assetId, assetTag: p.assetTag, name: p.name);
}, retry: (_, _) => null);

typedef HistoryQuery = ({String assetId, HistoryRange range});

/// The zone visits of one asset for one chip. 24 h = the server's default period (sends no from / to).
final locationHistoryProvider = FutureProvider.autoDispose.family<AssetMovement?, HistoryQuery>((ref, q) {
  final now = rtlServerClock.now(DateTime.now());
  return ref
      .watch(rtlApiProvider)
      .getAssetMovement(
        q.assetId,
        from: q.range.serverDefault ? null : now.subtract(q.range.span),
        to: q.range.serverDefault ? null : now,
      );
}, retry: (_, _) => null);
