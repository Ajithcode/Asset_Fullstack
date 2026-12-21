import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import 'package:asset360_mobile/app/router/routes.dart';
import 'package:asset360_mobile/app/theme/app_colors.dart';
import 'package:asset360_mobile/app/theme/app_text.dart';
import 'package:asset360_mobile/core/demo_clock.dart';
import 'package:asset360_mobile/core/widgets/widgets.dart';
import 'package:asset360_mobile/data/api/api_config.dart';
import 'package:asset360_mobile/features/wip/data/wip_state.dart';
import 'package:asset360_mobile/features/wip/models/wip_models.dart';
import 'package:asset360_mobile/features/wip/widgets/wip_widgets.dart';

/// 1. My Workplace.
class WipWorkplaceScreen extends ConsumerWidget {
  const WipWorkplaceScreen({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final data = ref.watch(wipProvider);
    final name = ref.watch(wipOperatorProvider);
    final hour = DemoClock.now.hour;
    final greeting = hour < 12
        ? 'Good morning'
        : hour < 18
        ? 'Good afternoon'
        : 'Good evening';
    final first = name.split(' ').first;
    final current = data.currentAssignment;

    void alerts() => showWipSheet(
      context,
      title: 'Alerts',
      subtitle: '${data.alerts} open',
      children: [
        for (final f in data.feed ?? const <WipFeedAlert>[])
          ListTile(
            contentPadding: EdgeInsets.zero,
            leading: Icon(f.kind == 'SLA' ? Icons.timer_outlined : Icons.warning_amber_rounded, color: AppColors.amber),
            title: Text(f.title, maxLines: 2, overflow: TextOverflow.ellipsis),
            subtitle: Text(
              [f.kind, ?f.severity, ?f.reference].join(' • '),
              maxLines: 1,
              overflow: TextOverflow.ellipsis,
            ),
          ),
        for (final i in data.feed != null ? const <WipIssue>[] : data.issues.where((i) => i.open))
          ListTile(
            contentPadding: EdgeInsets.zero,
            leading: Icon(Icons.warning_amber_rounded, color: i.severity.tone.foreground),
            title: Text('${i.type} (${i.severity.label})', maxLines: 1, overflow: TextOverflow.ellipsis),
            subtitle: Text(
              '${data.job(i.jobId)?.assetName ?? i.jobId} • ${i.id}',
              maxLines: 1,
              overflow: TextOverflow.ellipsis,
            ),
          ),
        for (final j
            in data.feed != null ? const <WipJob>[] : data.jobs.where((j) => j.status == WipJobStatus.awaiting))
          ListTile(
            contentPadding: EdgeInsets.zero,
            leading: const Icon(Icons.schedule_rounded, color: AppColors.amber),
            title: Text('${j.assetName} not arrived yet', maxLines: 1, overflow: TextOverflow.ellipsis),
            subtitle: Text('${j.id} • currently in ${j.zone}', maxLines: 1, overflow: TextOverflow.ellipsis),
            onTap: () {
              Navigator.pop(context);
              context.push(Routes.wipOpsJob(j.id));
            },
          ),
        if (data.alerts == 0) Text('No open alerts.', style: AppText.secondary),
      ],
    );

    return WipPage(
      title: 'My Workplace',
      subtitle: 'WIP / Operations',
      children: [
        AppCard(
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Row(
                children: [
                  Expanded(
                    child: Text(
                      '$greeting, $first',
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: AppText.sectionTitle.copyWith(fontSize: 18),
                    ),
                  ),
                  const SizedBox(width: 8),
                  const StatusChip('Online', tone: ChipTone.green, icon: Icons.circle),
                ],
              ),
              const SizedBox(height: 8),
              Row(
                children: [
                  Icon(Icons.schedule_rounded, size: 16, color: AppColors.textSecondary),
                  const SizedBox(width: 4),
                  Flexible(
                    child: Text(
                      'Shift: ${data.shiftStart} – ${data.shiftEnd}',
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: AppText.secondary,
                    ),
                  ),
                  const SizedBox(width: 16),
                  Icon(Icons.linear_scale_rounded, size: 16, color: AppColors.textSecondary),
                  const SizedBox(width: 4),
                  Flexible(
                    child: Text(data.line, maxLines: 1, overflow: TextOverflow.ellipsis, style: AppText.secondary),
                  ),
                ],
              ),
            ],
          ),
        ),
        if (wipApiMode) ...[const SizedBox(height: 12), _StationCard(data)],
        const SizedBox(height: 12),
        Row(
          children: [
            Expanded(
              child: KpiTile(
                icon: Icons.assignment_rounded,
                value: '${data.assigned.length + data.active.length}',
                label: 'My Jobs',
                tone: TileTone(AppColors.tileLavender, AppColors.primary),
                onTap: () => context.push(Routes.wipOpsJobs()),
              ),
            ),
            const SizedBox(width: 10),
            Expanded(
              child: KpiTile(
                icon: Icons.task_alt_rounded,
                value: '${data.tasksDue}',
                label: 'Tasks Due',
                tone: TileTone(AppColors.tileMint, AppColors.green),
                onTap: () => context.push(Routes.wipOpsJobs(tab: 'active')),
              ),
            ),
            const SizedBox(width: 10),
            Expanded(
              child: KpiTile(
                icon: Icons.warning_amber_rounded,
                value: '${data.alerts}',
                label: 'Alerts',
                tone: TileTone(AppColors.tilePink, AppColors.red),
                onTap: alerts,
              ),
            ),
          ],
        ),
        const SizedBox(height: 16),
        Text('Current Assignment', style: AppText.sectionTitle),
        const SizedBox(height: 8),
        AppCard(
          onTap: current == null ? null : () => context.push(Routes.wipOpsJob(current.id)),
          child: current == null
              ? Text('No jobs assigned right now.', style: AppText.secondary)
              : Row(
                  children: [
                    Container(
                      width: 42,
                      height: 42,
                      decoration: BoxDecoration(color: AppColors.tileLavender, borderRadius: BorderRadius.circular(10)),
                      child: Icon(Icons.inventory_2_rounded, color: AppColors.primary),
                    ),
                    const SizedBox(width: 12),
                    Expanded(
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: [
                          Text(
                            current.assetName,
                            maxLines: 1,
                            overflow: TextOverflow.ellipsis,
                            style: AppText.cardTitle,
                          ),
                          Text(
                            '${current.operation} • ${current.id} • ${data.line}',
                            maxLines: 1,
                            overflow: TextOverflow.ellipsis,
                            style: AppText.secondary,
                          ),
                        ],
                      ),
                    ),
                    Icon(Icons.chevron_right_rounded, color: AppColors.textMuted),
                  ],
                ),
        ),
        const SizedBox(height: 16),
        FilledButton.icon(
          onPressed: () => context.push(Routes.wipOpsScan),
          icon: const Icon(Icons.qr_code_scanner_rounded),
          label: const Text('Scan Asset'),
        ),
        const SizedBox(height: 10),
        FilledButton.tonalIcon(
          onPressed: () {
            if (current == null) {
              context.showSnack('No task to resume – scan an asset to start');
              return;
            }
            context.push(wipResumeRoute(current));
          },
          icon: const Icon(Icons.play_arrow_rounded),
          label: const Text('Resume Task'),
        ),
        const SizedBox(height: 16),
        Row(
          children: [
            Expanded(
              child: OutlinedButton.icon(
                onPressed: () => context.push(Routes.wipOpsTrace(job: current?.id)),
                icon: const Icon(Icons.account_tree_outlined, size: 18),
                label: const FittedBox(fit: BoxFit.scaleDown, child: Text('Traceability')),
              ),
            ),
            const SizedBox(width: 10),
            Expanded(
              child: OutlinedButton.icon(
                onPressed: () {
                  if (current == null) {
                    context.showSnack('No job to hand over');
                    return;
                  }
                  context.push(Routes.wipOpsHandover(current.id));
                },
                icon: const Icon(Icons.sync_alt_rounded, size: 18),
                label: const FittedBox(fit: BoxFit.scaleDown, child: Text('Handover & Sync')),
              ),
            ),
          ],
        ),
      ],
    );
  }
}

/// API mode: the station whose jobs are listed (the backend has no "my jobs"). Picked from
/// GET /api/work-centers/stations and remembered on the device.
class _StationCard extends ConsumerWidget {
  const _StationCard(this.data);

  final WipData data;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final current = data.stations.where((s) => s.code == data.stationCode).firstOrNull;
    return AppCard(
      child: InkWell(
        key: const ValueKey('wip-station-picker'),
        onTap: () => showWipSheet(
          context,
          title: 'Select station',
          subtitle: data.stations.isEmpty ? 'No stations set up' : '${data.stations.length} stations',
          children: [
            if (data.stations.isEmpty) Text('Ask your administrator to set up work centers.', style: AppText.secondary),
            for (final s in data.stations)
              ListTile(
                key: ValueKey('wip-station-${s.code}'),
                contentPadding: EdgeInsets.zero,
                leading: Icon(Icons.precision_manufacturing_rounded, color: AppColors.primary),
                title: Text(s.label, maxLines: 1, overflow: TextOverflow.ellipsis),
                subtitle: Text([s.code, ?s.workCenter].join(' • '), maxLines: 1, overflow: TextOverflow.ellipsis),
                trailing: s.code == data.stationCode ? const Icon(Icons.check_rounded, color: AppColors.green) : null,
                onTap: () {
                  Navigator.pop(context);
                  ref.read(wipProvider.notifier).selectStation(s.code);
                },
              ),
          ],
        ),
        child: Row(
          children: [
            Icon(Icons.precision_manufacturing_rounded, color: AppColors.primary),
            const SizedBox(width: 10),
            Expanded(
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Text('Station', style: AppText.caption),
                  Text(
                    current?.label ?? (data.stationCode ?? 'Choose a station'),
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: AppText.sectionTitle.copyWith(fontSize: 15),
                  ),
                ],
              ),
            ),
            Icon(Icons.expand_more_rounded, color: AppColors.textSecondary),
          ],
        ),
      ),
    );
  }
}
