import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import 'package:asset360_mobile/app/router/routes.dart';
import 'package:asset360_mobile/app/theme/app_colors.dart';
import 'package:asset360_mobile/app/theme/app_text.dart';
import 'package:asset360_mobile/core/asset_labels.dart';
import 'package:asset360_mobile/core/widgets/widgets.dart';
import 'package:asset360_mobile/data/repositories/live_assets_repository.dart' show AssetListItem;
import 'package:asset360_mobile/data/api/assets/assets_api.dart' show HierarchyItem;
import 'package:asset360_mobile/data/api/tracking/tag_links.dart' show TagIdRow, linkTagId;
import 'package:asset360_mobile/data/repositories/sub_assets_repository.dart';

/// What a sub-asset button does on its PARENT (the row the sub asset is listed under): the web's two buttons are the
/// bulb (`signal` = Locate asset panel with the LED / buzzer form) and the pin (`live` = Live Tracking); Locate = show it
/// on the map.
enum ParentAction {
  locate(null, 'Locate', Icons.my_location_rounded),
  led('signal', 'LED / buzzer', Icons.wb_twilight_rounded),
  live('live', 'Live Tracking', Icons.track_changes_rounded);

  const ParentAction(this.param, this.label, this.icon);

  /// The deep link's `action` (null = none: just locate it).
  final String? param;
  final String label;
  final IconData icon;
}

/// A sub asset has no tag of its own: it moves with its parent. Finds the tag linked to the PARENT in Tag Management
/// (all pages of GET /api/tag-ids; status not Inactive; match `assetRegistrationId`, else `assetCode` = the asset tag,
/// else the name). No tag → "No tag linked" and the map is NOT opened. A tag → Real-Time Location opens with
/// `?asset=<parent>&tag=<tag>&action=live|signal`.
/// [note] = shown on the map with the located parent ("MLB is on Trolley_01").
Future<void> openParentTracking(
  BuildContext context,
  WidgetRef ref,
  ParentAsset parent,
  ParentAction action, {
  String? note,
}) async {
  final container = ProviderScope.containerOf(context, listen: false);
  TagIdRow? tag;
  try {
    tag = await container.read(parentTagProvider(parent).future);
  } catch (_) {
    if (context.mounted) context.showSnack('Could not check the tag of ${parent.name ?? parent.assetId}. Try again.');
    return;
  }
  if (!context.mounted) return;
  if (tag == null) {
    context.showSnack('No tag linked');
    return;
  }
  context.push(Routes.trackingMap(view: 'rtl', asset: parent.assetId, tag: linkTagId(tag), action: action.param, note: note));
}

/// "Sub assets" of an asset: items of Asset Hierarchy under it (sorted by name), each with kind, type, status, child
/// count and Locate / LED / Live Tracking buttons that act on THIS (the parent) asset. Shows nothing while loading, when
/// the call failed, or when there are none.
class SubAssetsCard extends ConsumerWidget {
  const SubAssetsCard({super.key, required this.parent});

  final ParentAsset parent;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final subs = ref.watch(subAssetIndexProvider).value?.forAsset(assetRegistrationId: parent.assetId, assetTag: parent.assetTag) ?? const [];
    if (subs.isEmpty) return const SizedBox.shrink();
    return Padding(
      padding: const EdgeInsets.only(top: 12),
      child: AppCard(
        key: const ValueKey('sub-assets-card'),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Text('Sub assets (${subs.length})', style: AppText.cardTitle),
            const SizedBox(height: 4),
            for (final (i, s) in subs.indexed) ...[
              if (i > 0) Divider(height: 1, color: AppColors.divider),
              SubAssetTile(item: s, parent: parent),
            ],
          ],
        ),
      ),
    );
  }
}

/// One sub asset: name, "kind · type", status, children, and the three parent actions.
class SubAssetTile extends ConsumerWidget {
  const SubAssetTile({super.key, required this.item, required this.parent});

  final HierarchyItem item;
  final ParentAsset parent;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final kind = [item.itemKind, item.assetTypeName].nonNulls.where((s) => s.isNotEmpty).join(' · ');
    final status = item.status;
    return Padding(
      key: ValueKey('sub-asset-${item.id}'),
      padding: const EdgeInsets.symmetric(vertical: 8),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Row(
            children: [
              Expanded(child: Text(item.name, style: AppText.bodyStrong, maxLines: 1, overflow: TextOverflow.ellipsis)),
              if (status != null && status.isNotEmpty) AssetStatusChip(status),
            ],
          ),
          Text(
            [
              if (kind.isNotEmpty) kind,
              if (item.childCount > 0) '${item.childCount} sub item${item.childCount == 1 ? '' : 's'}',
            ].join(' · '),
            style: AppText.caption,
          ),
          const SizedBox(height: 2),
          Text('Sub asset of ${parent.name ?? parent.assetTag ?? parent.assetId}', style: AppText.caption),
          Wrap(
            children: [
              for (final a in ParentAction.values)
                Tooltip(
                  message: '${a.label} (on ${parent.name ?? parent.assetId})',
                  child: TextButton.icon(
                    key: ValueKey('sub-${a.name}-${item.id}'),
                    style: TextButton.styleFrom(visualDensity: VisualDensity.compact, padding: const EdgeInsets.symmetric(horizontal: 6)),
                    onPressed: LicenceGuard.tap(
                      context,
                      AppModule.tracking,
                      () => openParentTracking(context, ref, parent, a),
                    ),
                    icon: Icon(a.icon, size: 16),
                    label: Text(a.label, style: const TextStyle(fontSize: 11.5)),
                  ),
                ),
            ],
          ),
        ],
      ),
    );
  }
}


/// Wraps ONE asset-list row (any list whose rows are [AssetListItem]s, i.e. carry `assetRegistrationId`) with the shared
/// sub-asset UI: [builder] gets the "N sub assets ▾" chip (null when the asset has none) to put in its card; the "Sub asset
/// of PARENT" note and the open [ParentSubPanel] are drawn under it. The hierarchy is the session-wide
/// [subAssetIndexProvider]; the chip's tap is its own (it never opens the row).
class SubAssetRowShell extends ConsumerStatefulWidget {
  const SubAssetRowShell({super.key, required this.item, required this.builder});

  final AssetListItem item;
  final Widget Function(BuildContext context, Widget? chip) builder;

  @override
  ConsumerState<SubAssetRowShell> createState() => _SubAssetRowShellState();
}

class _SubAssetRowShellState extends ConsumerState<SubAssetRowShell> {
  bool _open = false;

  @override
  Widget build(BuildContext context) {
    final item = widget.item;
    final index = ref.watch(subAssetIndexProvider).value;
    final subs = index?.forAsset(assetRegistrationId: item.assetRegistrationId, assetTag: item.assetTag) ?? const <HierarchyItem>[];
    // An item that is itself an Asset with a tag gets "Sub asset of <parent name>" (the web's list note).
    final note = index?.parentNote(assetRegistrationId: item.assetRegistrationId, assetTag: item.assetTag);
    final parent = (assetId: item.assetRegistrationId, assetTag: item.assetTag, name: item.assetName);
    final parentName = assetTitle(name: item.assetName, code: item.assetTag, id: item.assetRegistrationId);
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        widget.builder(
          context,
          subs.isEmpty
              ? null
              : Align(
                  alignment: Alignment.centerLeft,
                  child: SubAssetChip(
                    key: ValueKey('sub-toggle-${item.assetRegistrationId}'),
                    count: subs.length,
                    open: _open,
                    onTap: () => setState(() => _open = !_open),
                  ),
                ),
        ),
        if (note != null)
          Padding(
            padding: const EdgeInsets.fromLTRB(16, 2, 8, 2),
            child: Text(note, key: ValueKey('sub-note-${item.assetRegistrationId}'), style: AppText.caption),
          ),
        if (subs.isNotEmpty && _open)
          Padding(
            padding: const EdgeInsets.fromLTRB(14, 0, 14, 8),
            child: ParentSubPanel(subs: subs, parent: parent, parentName: parentName),
          ),
      ],
    );
  }
}

/// The shared sub-asset panel under a list card. The PARENT's tag is checked (Tag Management) when the panel opens:
/// none = "No tag linked" and LED / Locate off.
class ParentSubPanel extends ConsumerWidget {
  const ParentSubPanel({super.key, required this.subs, required this.parent, required this.parentName});

  final List<HierarchyItem> subs;
  final ParentAsset parent;
  final String parentName;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final tag = ref.watch(parentTagProvider(parent));
    final state = switch (tag) {
      AsyncData(value: null) => SubAssetTagState.none,
      AsyncData() => SubAssetTagState.linked,
      // A failed check keeps the buttons on: the tap checks again and says what went wrong.
      AsyncError() => SubAssetTagState.linked,
      _ => SubAssetTagState.checking,
    };
    void act(ParentAction a, HierarchyItem sub) => LicenceGuard.tap(
      context,
      AppModule.tracking,
      () => openParentTracking(context, ref, parent, a, note: '${sub.name.isEmpty ? 'This sub asset' : sub.name} is on $parentName'),
    )?.call();
    return SubAssetPanel(
      key: ValueKey('sub-panel-${parent.assetId}'),
      subs: subs,
      parentName: parentName,
      showHeader: true,
      tagState: state,
      onLed: (s) => act(ParentAction.led, s),
      onLocate: (s) => act(ParentAction.locate, s),
    );
  }
}
