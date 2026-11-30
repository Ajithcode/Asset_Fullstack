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
  });

  final String id;

  /// `Asset`, `Part`, … (as the server sends it).
  final String itemKind;
  final String? parentId, parentName, assetTag, assetTypeName, status;
  final String name;
  final int childCount;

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
    );
  }

  static List<HierarchyItem> parseList(Object? body) => [for (final e in jItems(body)) ?tryParse(e)];
}

/// The asset-tag key of the web: upper case, trimmed; null for none.
String? tagKeyOf(String? assetTag) {
  final t = assetTag?.trim().toUpperCase();
  return t == null || t.isEmpty ? null : t;
}

/// The result of `loadSubAssets`: the sub assets of every asset tag, and the parent note of an asset that is itself a
/// sub asset.
class SubAssetIndex {
  const SubAssetIndex._(this._byTag, this._parentNote, this._children);

  static const empty = SubAssetIndex._({}, {}, {});

  final Map<String, List<HierarchyItem>> _byTag;
  final Map<String, String> _parentNote;
  final Map<String, List<HierarchyItem>> _children;

  /// Builds the index from the flat list like the web: a map by `id`; for each item with a `parentId`, take the
  /// parent; when the parent's kind is `Asset` and it has an asset tag, the item is a sub asset of the list row whose
  /// ASSET TAG equals that tag (upper case, trimmed). Sub assets are sorted by name. An item that is itself an Asset
  /// with a tag also gets the note "Sub asset of PARENT".
  factory SubAssetIndex.build(List<HierarchyItem> items) {
    final byId = {for (final i in items) i.id: i};
    final byTag = <String, List<HierarchyItem>>{};
    final note = <String, String>{};
    final children = <String, List<HierarchyItem>>{};
    for (final i in items) {
      final pid = i.parentId;
      if (pid == null || pid.isEmpty) continue;
      (children[pid] ??= []).add(i);
      final parent = byId[pid];
      if (parent == null) continue;
      final key = tagKeyOf(parent.assetTag);
      if (parent.isAsset && key != null) (byTag[key] ??= []).add(i);
      final own = tagKeyOf(i.assetTag);
      if (i.isAsset && own != null) note.putIfAbsent(own, () => parent.name.isNotEmpty ? parent.name : (i.parentName ?? ''));
    }
    int byName(HierarchyItem a, HierarchyItem b) => a.name.toLowerCase().compareTo(b.name.toLowerCase());
    for (final l in byTag.values) {
      l.sort(byName);
    }
    for (final l in children.values) {
      l.sort(byName);
    }
    return SubAssetIndex._(byTag, note, children);
  }

  /// The sub assets listed under the asset with [assetTag] (sorted by name); empty when none.
  List<HierarchyItem> forTag(String? assetTag) {
    final k = tagKeyOf(assetTag);
    return k == null ? const [] : (_byTag[k] ?? const []);
  }

  /// "Sub asset of Laptop 01" when the asset with [assetTag] is itself a sub asset, else null.
  String? parentNote(String? assetTag) {
    final k = tagKeyOf(assetTag);
    final p = k == null ? null : _parentNote[k];
    return p == null || p.isEmpty ? null : 'Sub asset of $p';
  }

  /// The next level down of [item] (walks the flat list by `parentId`; [HierarchyItem.childCount] says whether there
  /// is one).
  List<HierarchyItem> childrenOf(HierarchyItem item) => _children[item.id] ?? const [];

  bool get isEmpty => _byTag.isEmpty && _parentNote.isEmpty;
}
