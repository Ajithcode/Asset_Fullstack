import 'package:asset360_mobile/data/api/assets/json_read.dart';

/// Asset Hierarchy items (GET /api/asset-hierarchy: a flat array, no paging) and the web's `loadSubAssets` rule
/// (asset-list.ts; docs/api/MOBILE-API-CHANGES.md 7.1). Sub assets are items of the hierarchy, not a field of the
/// asset.
class HierarchyItem {
  const HierarchyItem({
    required this.id,
    this.itemKind = '',
    this.parentId,
    this.parentName,
    this.name = '',
    this.assetTag,
    this.assetTypeName,
    this.status,
    this.childCount = 0,
    this.assetRegistrationId,
    this.hasRegistrationKey = false,
    this.hierarchyType,
  });

  final String id;

  /// `Asset`, `Part`, … (as the server sends it).
  final String itemKind;
  final String? parentId, parentName, assetTag, assetTypeName, status;
  final String name;
  final int childCount;

  /// The registered asset this node is (new, 30 Nov): null = not an asset (part / system / floor). Older servers do not send
  /// the key at all ([hasRegistrationKey] false): then the asset-tag text is the only way to match.
  final String? assetRegistrationId;
  final bool hasRegistrationKey;

  /// `Physical` / `Functional` (backend branch 942b7c34). Absent on the current demo server = Physical.
  final String? hierarchyType;

  /// Only Physical items are sub assets; an item without the field counts as Physical (additive).
  bool get isPhysical => (hierarchyType ?? '').trim().toLowerCase() != 'functional';

  bool get isAsset => itemKind.trim().toLowerCase() == 'asset';

  static HierarchyItem? tryParse(Object? v) {
    if (v is! Map) return null;
    final j = jMap(v);
    final id = jStr(j['id'])?.trim() ?? '';
    if (id.isEmpty) return null;
    return HierarchyItem(
      id: id,
      itemKind: jStr(j['itemKind'])?.trim() ?? '',
      parentId: jStr(j['parentId'])?.trim(),
      parentName: jStr(j['parentName'])?.trim(),
      name: jStr(j['name'])?.trim() ?? '',
      assetTag: jStr(j['assetTag'])?.trim(),
      assetTypeName: jStr(j['assetTypeName'])?.trim(),
      status: jStr(j['status'])?.trim(),
      childCount: jInt(j['childCount']) ?? 0,
      assetRegistrationId: jStr(j['assetRegistrationId'])?.trim(),
      hasRegistrationKey: j.containsKey('assetRegistrationId'),
      hierarchyType: jStr(j['hierarchyType'])?.trim(),
    );
  }

  static List<HierarchyItem> parseList(Object? body) => [for (final e in jItems(body)) ?tryParse(e)];
}

/// The asset-tag key of the web: upper case, trimmed; null for none.
String? tagKeyOf(String? assetTag) {
  final t = assetTag?.trim().toUpperCase();
  return t == null || t.isEmpty ? null : t;
}

/// The registration-id key of an asset: upper case, trimmed; null for none.
String? regKeyOf(String? assetRegistrationId) {
  final t = assetRegistrationId?.trim().toUpperCase();
  return t == null || t.isEmpty ? null : t;
}

/// The result of `loadSubAssets`: the sub assets of every asset (by `assetRegistrationId`, else by asset tag on an older
/// server), and the parent note of an asset that is itself a sub asset.
class SubAssetIndex {
  const SubAssetIndex._(this._byTag, this._byReg, this._noteByTag, this._noteByReg, this._children);

  static const empty = SubAssetIndex._({}, {}, {}, {}, {});

  final Map<String, List<HierarchyItem>> _byTag, _byReg;
  final Map<String, String> _noteByTag, _noteByReg;
  final Map<String, List<HierarchyItem>> _children;

  /// Builds the index from the flat list like the web: a map by `id`; for each item with a `parentId`, take the parent.
  /// - Server with `assetRegistrationId` (30 Nov): when the parent has one it is the key (a parent with the key but a null
  ///   value is not an asset: no sub assets, whatever its tag says);
  /// - older server (no such key on the node): the parent must be an `Asset` with an asset tag and the item belongs to the list
  ///   row whose ASSET TAG equals it (upper case, trimmed).
  /// Sub assets are sorted by name. An item that is itself an Asset (registration id, or an Asset kind with a tag) also gets the
  /// note "Sub asset of PARENT".
  factory SubAssetIndex.build(List<HierarchyItem> allItems) {
    // Functional items are a second tree (parents / children of another kind): not sub assets.
    final items = [
      for (final i in allItems)
        if (i.isPhysical) i,
    ];
    final byId = {for (final i in items) i.id: i};
    final byTag = <String, List<HierarchyItem>>{};
    final byReg = <String, List<HierarchyItem>>{};
    final noteTag = <String, String>{};
    final noteReg = <String, String>{};
    final children = <String, List<HierarchyItem>>{};
    for (final i in items) {
      final pid = i.parentId;
      if (pid == null || pid.isEmpty) continue;
      (children[pid] ??= []).add(i);
      final parent = byId[pid];
      if (parent == null) continue;
      final parentReg = regKeyOf(parent.assetRegistrationId);
      final parentTag = tagKeyOf(parent.assetTag);
      if (parent.hasRegistrationKey) {
        if (parentReg != null) (byReg[parentReg] ??= []).add(i);
      } else if (parent.isAsset && parentTag != null) {
        (byTag[parentTag] ??= []).add(i);
      }
      final parentName = parent.name.isNotEmpty ? parent.name : (i.parentName ?? '');
      final ownReg = regKeyOf(i.assetRegistrationId);
      final ownTag = tagKeyOf(i.assetTag);
      if (ownReg != null) noteReg.putIfAbsent(ownReg, () => parentName);
      if (!i.hasRegistrationKey && i.isAsset && ownTag != null) noteTag.putIfAbsent(ownTag, () => parentName);
    }
    int byName(HierarchyItem a, HierarchyItem b) => a.name.toLowerCase().compareTo(b.name.toLowerCase());
    for (final l in [...byTag.values, ...byReg.values, ...children.values]) {
      l.sort(byName);
    }
    return SubAssetIndex._(byTag, byReg, noteTag, noteReg, children);
  }

  /// The sub assets listed under an asset: by [assetRegistrationId] when it is known to the index, else by [assetTag] (older
  /// server / an asset the hierarchy has no registration for).
  List<HierarchyItem> forAsset({String? assetRegistrationId, String? assetTag}) {
    final r = regKeyOf(assetRegistrationId);
    if (r != null && _byReg.containsKey(r)) return _byReg[r]!;
    return forTag(assetTag);
  }

  /// The sub assets listed under the asset with [assetTag] (older servers; sorted by name); empty when none.
  List<HierarchyItem> forTag(String? assetTag) {
    final k = tagKeyOf(assetTag);
    return k == null ? const [] : (_byTag[k] ?? const []);
  }

  /// "Sub asset of Laptop 01" when the asset is itself a sub asset (registration id, else tag), else null.
  String? parentNote({String? assetRegistrationId, String? assetTag}) {
    final r = regKeyOf(assetRegistrationId), k = tagKeyOf(assetTag);
    final p = (r == null ? null : _noteByReg[r]) ?? (k == null ? null : _noteByTag[k]);
    return p == null || p.isEmpty ? null : 'Sub asset of $p';
  }

  /// The next level down of [item] (walks the flat list by `parentId`; [HierarchyItem.childCount] says whether there
  /// is one).
  List<HierarchyItem> childrenOf(HierarchyItem item) => _children[item.id] ?? const [];

  bool get isEmpty => _byTag.isEmpty && _byReg.isEmpty && _noteByTag.isEmpty && _noteByReg.isEmpty;
}
