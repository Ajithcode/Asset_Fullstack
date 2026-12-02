import 'package:asset360_mobile/data/tracking/device_id.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import 'package:asset360_mobile/app/theme/app_text.dart';
import 'package:asset360_mobile/core/widgets/widgets.dart';
import 'package:asset360_mobile/data/repositories/dashboard_repository.dart' show dashGatewaysProvider;
import 'package:asset360_mobile/data/repositories/rtl_repository.dart';
import 'package:asset360_mobile/features/more/tracking/live/rtl/rtl_ui.dart';

/// Tap on a gateway of the map: its status by the ONE device rule (Online <= 2 min, Idle <= 10 min, Offline; the same for
/// gateways and repeaters) and the assets in range. Status is computed from `lastSeenAt` with the SERVER's time; the
/// numbers come from GET /api/dashboards/network-status/gateways when it answers, else the overview's `gateways[]`.
Future<void> showRtlGatewaySheet(BuildContext context, {required String label, required RtlGateway? gateway, required String gatewayId}) {
  return showModalBottomSheet<void>(
    context: context,
    useRootNavigator: false,
    isScrollControlled: true,
    showDragHandle: true,
    builder: (_) => RtlGatewayCard(label: label, gateway: gateway, gatewayId: gatewayId),
  );
}

class RtlGatewayCard extends ConsumerWidget {
  const RtlGatewayCard({super.key, required this.label, required this.gateway, required this.gatewayId});

  final String label, gatewayId;
  final RtlGateway? gateway;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final now = rtlNow();
    final fromDashboard = ref
        .watch(dashGatewaysProvider)
        .value
        ?.where((g) => sameDeviceId(g.gatewayId, gatewayId))
        .firstOrNull;
    final lastSeen = fromDashboard?.lastSeenAt ?? gateway?.lastSeenAt;
    // Online <= 2 min / Idle <= 10 min / Offline, from `lastSeenAt` with server time; without it the server's own label
    // (`status` of /network-status/gateways, else the overview's `connectivity`).
    final state = lastSeen != null
        ? gatewayStateOf(RtlGateway(deviceId: gatewayId, lastSeenAt: lastSeen), now: now)
        : gatewayStateOf(RtlGateway(deviceId: gatewayId, connectivity: fromDashboard?.status ?? gateway?.connectivity ?? 'Offline'));
    final inRange = fromDashboard?.inRange ?? gateway?.tagsHeard;
    final repeater = (fromDashboard?.isRepeater ?? false) || isRepeaterType(gateway?.type);
    final name = (fromDashboard?.name?.isNotEmpty ?? false) ? fromDashboard!.name! : label;
    return sheetFrame(context, [
      SheetTitle(name, subtitle: [repeater ? 'Repeater' : 'Gateway', gatewayId].where((s) => s.isNotEmpty).join(' · ')),
      InfoRow(
        label: 'Status',
        value: gatewayStateLabel(state),
        valueWidget: Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            Icon(Icons.circle, size: 10, color: gatewayColor(state)),
            const SizedBox(width: 6),
            Text(gatewayStateLabel(state), key: const ValueKey('rtl-gw-status'), style: AppText.body),
          ],
        ),
      ),
      InfoRow(label: 'Last seen', value: lastSeen == null ? 'Never' : rtlAgo(lastSeen, now)),
      InfoRow(label: 'Assets in range', value: inRange == null ? '—' : '$inRange'),
      if (gateway?.zoneName != null) InfoRow(label: 'Zone', value: gateway!.zoneName!),
      if (gateway?.floorName != null) InfoRow(label: 'Floor', value: gateway!.floorName!),
      if (gateway != null && !gateway!.plotted) Text('Not plotted on a floor plan', style: AppText.caption),
    ]);
  }
}
