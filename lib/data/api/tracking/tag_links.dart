import 'package:asset360_mobile/data/api/assets/json_read.dart';
import 'package:asset360_mobile/data/api/tracking/rtl_api.dart' show normalizeTagId;

/// Tag Management rows (GET /api/tag-ids, `TagListItemResponse`) and the rule that finds the tag linked to an asset
/// (docs/api/MOBILE-API-CHANGES.md 7.2). A sub asset has no tag of its own: Locate / LED / Live Tracking act on the
/// PARENT asset, so its tag is looked up here.
class TagIdRow {
  const TagIdRow({required this.tagId, this.status, this.assetRegistrationId, this.assetCode, this.assetName});

  final String tagId;
  final String? status, assetRegistrationId, assetCode, assetName;

  static TagIdRow? tryParse(Object? v) {
    if (v is! Map) return null;
    final j = jMap(v);
    final id = jStr(j['tagId'])?.trim() ?? '';
    if (id.isEmpty) return null;
    return TagIdRow(
      tagId: id,
      status: jStr(j['status'])?.trim(),
      assetRegistrationId: jStr(j['assetRegistrationId'])?.trim(),
      assetCode: jStr(j['assetCode'])?.trim(),
      assetName: jStr(j['assetName'])?.trim(),
    );
  }
}

/// The tag linked to an asset, or null ("No tag linked"). Rows are kept when they have an `assetRegistrationId` and
/// their `status` is not `Inactive`; the match is the registration id, else `assetCode` = the asset tag (upper case,
/// trimmed), else the asset name (trimmed, case-insensitive). The first row of the best match wins.
TagIdRow? findTagForAsset(List<TagIdRow> rows, {required String assetId, String? assetTag, String? name}) {
  final usable = [
    for (final r in rows)
      if ((r.assetRegistrationId?.isNotEmpty ?? false) && (r.status ?? '').trim().toLowerCase() != 'inactive') r,
  ];
  String up(String? s) => (s ?? '').trim().toUpperCase();
  final id = up(assetId);
  if (id.isNotEmpty) {
    final byId = usable.where((r) => up(r.assetRegistrationId) == id).firstOrNull;
    if (byId != null) return byId;
  }
  final tag = up(assetTag);
  if (tag.isNotEmpty) {
    final byCode = usable.where((r) => up(r.assetCode) == tag).firstOrNull;
    if (byCode != null) return byCode;
  }
  final n = up(name);
  if (n.isNotEmpty) return usable.where((r) => up(r.assetName) == n).firstOrNull;
  return null;
}

/// The tag id as the deep link carries it (lower case, no separators).
String linkTagId(TagIdRow r) => normalizeTagId(r.tagId);
