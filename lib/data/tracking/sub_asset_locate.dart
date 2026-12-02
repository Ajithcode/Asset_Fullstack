import 'package:asset360_mobile/data/api/assets/asset_hierarchy.dart';
import 'package:asset360_mobile/data/api/tracking/rtl_models.dart' show RtlAsset;

/// Sub assets in Locate / asset search. A sub asset has no tag of its own: it moves with its PARENT, so a search hit on a sub
/// asset shows the parent, Locate locates the parent and LED / buzzer goes to the parent's tag.

/// A sub asset matches a search text by its name, its code (asset tag) or its type. Case-insensitive; empty text matches nothing
/// here (an empty search lists every asset anyway).
bool subAssetMatches(HierarchyItem sub, String query) {
  final q = query.trim().toLowerCase();
  if (q.isEmpty) return false;
  return [sub.name, sub.assetTag, sub.assetTypeName].any((v) => v != null && v.toLowerCase().contains(q));
}

/// One row of the Locate list: the asset, its sub assets (from Asset Hierarchy, matched by `assetRegistrationId`) and the ones
/// the search text hit (shown highlighted under the parent).
class LocateEntry {
  const LocateEntry({required this.asset, this.subs = const [], this.matchedSubs = const [], this.ownMatch = true});

  final RtlAsset asset;

  /// Every sub asset of [asset]: the row shows "N sub assets" when this is not empty.
  final List<HierarchyItem> subs;

  /// The sub assets that match the search text (empty without a search).
  final List<HierarchyItem> matchedSubs;

  /// The asset itself matches the search text (or there is none); false = listed only because a sub asset matches.
  final bool ownMatch;
}

/// "1 sub asset" / "N sub assets".
String subAssetCountText(int n) => '$n sub asset${n == 1 ? '' : 's'}';

/// The note shown after Locate on a sub asset: "MLB is on Trolley_01".
String subAssetLocateNote(HierarchyItem sub, RtlAsset parent) =>
    '${sub.name.isEmpty ? 'This sub asset' : sub.name} is on ${parent.name.isEmpty ? parent.tagLabel : parent.name}';

/// The rows for [query]: an asset whose own fields match, or that has a matching sub asset (the PARENT is listed, the sub asset
/// is in [LocateEntry.matchedSubs]). [index] = the hierarchy index loaded once for the screen (null / empty = no sub assets).
List<LocateEntry> locateEntries(List<RtlAsset> assets, SubAssetIndex? index, String query) {
  final out = <LocateEntry>[];
  for (final a in assets) {
    final subs = index == null ? const <HierarchyItem>[] : index.forAsset(assetRegistrationId: a.assetId);
    final own = a.matches(query);
    final matched = [for (final s in subs) if (subAssetMatches(s, query)) s];
    if (own || matched.isNotEmpty) {
      out.add(LocateEntry(asset: a, subs: subs, matchedSubs: matched, ownMatch: own));
    }
  }
  return out;
}
