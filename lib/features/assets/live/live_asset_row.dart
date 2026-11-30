import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import 'package:asset360_mobile/app/router/routes.dart';
import 'package:asset360_mobile/app/theme/app_colors.dart';
import 'package:asset360_mobile/app/theme/app_text.dart';
import 'package:asset360_mobile/core/widgets/widgets.dart';
import 'package:asset360_mobile/data/repositories/live_assets_repository.dart';
import 'package:asset360_mobile/data/repositories/sub_assets_repository.dart';
import 'package:asset360_mobile/features/assets/live/live_list_logic.dart';
import 'package:asset360_mobile/features/assets/live/live_sub_assets.dart';

/// One server asset in the live list: photo, tag, name, location, category / type, criticality,
/// status and a favorite star (device only). An asset with sub assets (Asset Hierarchy, matched by asset tag like the
/// web's `loadSubAssets`) gets an expandable "N sub assets" strip; each sub asset has Locate / LED / Live Tracking
/// that act on THIS asset (the parent).
class LiveAssetRow extends ConsumerStatefulWidget {
  const LiveAssetRow({super.key, required this.item});

  final AssetListItem item;

  @override
  ConsumerState<LiveAssetRow> createState() => _LiveAssetRowState();
}

class _LiveAssetRowState extends ConsumerState<LiveAssetRow> {
  bool _open = false;

  @override
  Widget build(BuildContext context) {
    final item = widget.item;
    final index = ref.watch(subAssetIndexProvider).value;
    final subs = index?.forAsset(assetRegistrationId: item.assetRegistrationId, assetTag: item.assetTag) ?? const [];
    // An item that is itself an Asset with a tag gets "Sub asset of <parent name>" (the web's list note).
    final note = index?.parentNote(assetRegistrationId: item.assetRegistrationId, assetTag: item.assetTag);
    final tile = note == null
        ? _tile(context, ref)
        : Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              _tile(context, ref),
              Padding(
                padding: const EdgeInsets.fromLTRB(16, 2, 8, 2),
                child: Text(note, key: ValueKey('sub-note-${item.assetRegistrationId}'), style: AppText.caption),
              ),
            ],
          );
    if (subs.isEmpty) return tile;
    final parent = (assetId: item.assetRegistrationId, assetTag: item.assetTag, name: item.assetName);
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        tile,
        InkWell(
          key: ValueKey('sub-toggle-${item.assetRegistrationId}'),
          onTap: () => setState(() => _open = !_open),
          child: Padding(
            padding: const EdgeInsets.fromLTRB(16, 2, 8, 2),
            child: Row(
              children: [
                Icon(Icons.subdirectory_arrow_right_rounded, size: 16, color: AppColors.textSecondary),
                const SizedBox(width: 4),
                Expanded(
                  child: Text(
                    '${subs.length} sub asset${subs.length == 1 ? '' : 's'}',
                    style: AppText.caption.copyWith(color: AppColors.primary, fontWeight: FontWeight.w600),
                  ),
                ),
                Icon(_open ? Icons.expand_less_rounded : Icons.expand_more_rounded, color: AppColors.textSecondary),
              ],
            ),
          ),
        ),
        if (_open)
          Padding(
            padding: const EdgeInsets.fromLTRB(16, 0, 0, 6),
            child: Column(
              children: [
                for (final s in subs) SubAssetTile(item: s, parent: parent),
              ],
            ),
          ),
      ],
    );
  }

  Widget _tile(BuildContext context, WidgetRef ref) {
    final item = widget.item;
    final id = item.assetRegistrationId;
    final favorite = ref.watch(liveFavoritesProvider.select((s) => s.contains(id)));
    final kind = [item.category, item.assetType].nonNulls.where((s) => s.isNotEmpty).join(' / ');
    final criticality = item.criticality;
    return AssetListTile(
      title: item.assetTag ?? id,
      subtitle: item.assetName ?? (item.assetTag == null ? null : id),
      location: locationLine(item),
      imagePath: item.imageUrl,
      details: [
        if (kind.isNotEmpty || criticality != null)
          Row(
            children: [
              if (kind.isNotEmpty) Flexible(flex: 3, child: TagLabel(kind, icon: Icons.category_outlined)),
              if (criticality != null) ...[
                const SizedBox(width: 6),
                Flexible(flex: 2, child: _CriticalityLabel(criticality)),
              ],
            ],
          ),
      ],
      trailingTop: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.end,
        children: [
          if (item.status != null) AssetStatusChip(item.status!),
          const SizedBox(height: 6),
          Tooltip(
            message: favorite ? 'Remove from favorites' : 'Add to favorites',
            child: InkResponse(
              radius: 20,
              onTap: () {
                ref.read(liveFavoritesProvider.notifier).toggle(id);
                context.showSnack(favorite ? 'Removed from Favorites' : 'Added to Favorites');
              },
              child: Padding(
                padding: const EdgeInsets.all(4),
                child: Icon(
                  favorite ? Icons.star_rounded : Icons.star_border_rounded,
                  size: 24,
                  color: favorite ? AppColors.amber : AppColors.textMuted,
                ),
              ),
            ),
          ),
        ],
      ),
      onTap: () => context.push(Routes.assetDetail(id)),
    );
  }
}

/// Small coloured "⚠ High" label (criticality colours of asset_options).
class _CriticalityLabel extends StatelessWidget {
  const _CriticalityLabel(this.value);

  final String value;

  @override
  Widget build(BuildContext context) {
    final t = ChipTone.forAsset(value);
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 6, vertical: 2.5),
      decoration: BoxDecoration(color: t.background, borderRadius: BorderRadius.circular(5)),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          Icon(Icons.warning_amber_rounded, size: 11, color: t.foreground),
          const SizedBox(width: 3),
          Flexible(
            child: Text(
              value,
              maxLines: 1,
              overflow: TextOverflow.ellipsis,
              style: AppText.caption.copyWith(fontSize: 10.5, color: t.foreground, fontWeight: FontWeight.w600),
            ),
          ),
        ],
      ),
    );
  }
}
