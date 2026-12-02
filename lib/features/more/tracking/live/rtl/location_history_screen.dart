import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:intl/intl.dart';

import 'package:asset360_mobile/app/theme/app_colors.dart';
import 'package:asset360_mobile/app/theme/app_text.dart';
import 'package:asset360_mobile/core/widgets/widgets.dart';
import 'package:asset360_mobile/data/repositories/rtl_repository.dart';
import 'package:asset360_mobile/data/repositories/sub_assets_repository.dart';
import 'package:asset360_mobile/features/more/tracking/live/rtl/rtl_events.dart' show LivePageFrame;

/// LOCATION HISTORY of one asset (docs/api/MOBILE-API-CHANGES.md section 6): the zone visits of its tag(s) over the last
/// 24 h (default, the server's own UTC clock) / 7 d / 31 d. Each visit = a "Zone In" at its start and a "Zone Out" at its
/// end (the last visit has no Zone Out: it is where the asset is now, "x min so far"); time spent = the visit's minutes;
/// "from → to" = the zone it came from → the zone. A zone without a name shows its id, else `Gateway <id>`, else
/// "Unknown location". Zone names are what the server sent just now (MDM, never cached by the app).
/// Opened from the asset screen and from the map's asset card.
class LocationHistoryScreen extends ConsumerStatefulWidget {
  const LocationHistoryScreen({super.key, required this.assetId, this.assetName});

  /// assetRegistrationId (or asset code: the server accepts both).
  final String assetId;
  final String? assetName;

  @override
  ConsumerState<LocationHistoryScreen> createState() => _LocationHistoryScreenState();
}

class _LocationHistoryScreenState extends ConsumerState<LocationHistoryScreen> {
  HistoryRange _range = HistoryRange.h24;

  HistoryQuery get _q => (assetId: widget.assetId, range: _range);

  @override
  Widget build(BuildContext context) {
    final async = ref.watch(locationHistoryProvider(_q));
    final history = async.value;
    final name = [
      widget.assetName ?? history?.assetName,
      history?.assetCode,
    ].nonNulls.where((s) => s.isNotEmpty).toSet().join(' · ');
    return LivePageFrame(
      onRefresh: () async => ref.invalidate(locationHistoryProvider(_q)),
      children: [
        PageTitle(
          title: 'Location History',
          subtitle: [name.isEmpty ? widget.assetId : name, if (history?.tagId != null) 'Tag ${history!.tagId}'].join(' · '),
        ),
        const SizedBox(height: 12),
        if (history?.noTag != true)
          Wrap(
            spacing: 8,
            children: [
              for (final r in HistoryRange.values)
                ChoiceChip(
                  key: ValueKey('history-range-${r.name}'),
                  label: Text(r.label),
                  selected: r == _range,
                  onSelected: (_) => setState(() => _range = r),
                ),
            ],
          ),
        const SizedBox(height: 12),
        async.when(
          skipLoadingOnReload: false,
          loading: () => const ListSkeleton(rows: 4),
          error: (e, _) => LoadErrorState(error: e, onRetry: () => ref.invalidate(locationHistoryProvider(_q))),
          data: (h) => h.noTag
              ? const EmptyState(
                  icon: Icons.sell_outlined,
                  title: 'No tag linked',
                  message: 'No tag in Tag Management is mapped to this asset, so there is no location history.',
                )
              : _Visits(visits: h.visits, range: _range, tagLinked: h.tagLinked),
        ),
      ],
    );
  }
}

class _Visits extends ConsumerWidget {
  const _Visits({required this.visits, required this.range, this.tagLinked = false});

  /// zone-visits said `tagLinked: true` (a tag exists, it just has no visit in the period).
  final bool tagLinked;

  final List<LocationVisit> visits;
  final HistoryRange range;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    if (visits.isEmpty) {
      return EmptyState(
        icon: Icons.history_rounded,
        title: tagLinked ? 'No zone visits in this period' : 'No location history',
        message: tagLinked
            ? 'This asset\'s tag has no zone visit in the last ${range.label}. Choose a longer range.'
            : 'No zone readings in the last ${range.label}.',
      );
    }
    final events = historyEvents(visits);
    // Newest first (the zone-visits order); zone ids are mapped to the CURRENT names by the zones list.
    return AppCard(
      padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 4),
      child: Column(
        children: [
          for (final (i, e) in events.indexed) ...[
            if (i > 0) Divider(height: 1, color: AppColors.divider),
            HistoryEventRow(event: e, zones: ref.watch(zoneDirectoryProvider)),
          ],
        ],
      ),
    );
  }
}

/// One Zone In / Zone Out row.
class HistoryEventRow extends StatelessWidget {
  const HistoryEventRow({super.key, required this.event, this.zones = const ZoneDirectory()});

  final HistoryEvent event;

  /// The zones list: zoneId / fromZoneId → current name.
  final ZoneDirectory zones;

  @override
  Widget build(BuildContext context) {
    final e = event;
    final v = e.visit;
    final when = e.at == null ? '' : DateFormat('d MMM, HH:mm').format(e.at!.toLocal());
    final color = e.isIn ? AppColors.green : AppColors.orange;
    final detail = [
      if (e.isIn) v.movementWith(zones) else v.placeWith(zones),
      if (v.floorName != null && v.floorName!.isNotEmpty) v.floorName!,
    ].join(' · ');
    final spent = e.minutes == null ? null : (e.soFar ? 'Current · ${minutesText(e.minutes!)} so far' : 'Time spent ${minutesText(e.minutes!)}');
    return Padding(
      key: ValueKey('history-${e.type.replaceAll(' ', '').toLowerCase()}-${e.at?.toIso8601String()}'),
      padding: const EdgeInsets.symmetric(vertical: 10),
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Container(
            width: 34,
            height: 34,
            decoration: BoxDecoration(color: color.withValues(alpha: .14), shape: BoxShape.circle),
            child: Icon(e.isIn ? Icons.login_rounded : Icons.logout_rounded, size: 18, color: color),
          ),
          const SizedBox(width: 10),
          Expanded(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Row(
                  children: [
                    Expanded(child: Text(e.type, style: AppText.bodyStrong)),
                    Text(when, style: AppText.caption),
                  ],
                ),
                Text(detail, style: AppText.secondary),
                if (spent != null) Text(spent, style: AppText.caption),
              ],
            ),
          ),
        ],
      ),
    );
  }
}
