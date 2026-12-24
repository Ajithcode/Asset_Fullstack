import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import 'package:asset360_mobile/app/router/routes.dart';
import 'package:asset360_mobile/app/theme/app_colors.dart';
import 'package:asset360_mobile/app/theme/app_text.dart';
import 'package:asset360_mobile/core/widgets/widgets.dart';
import 'package:asset360_mobile/features/wip/data/wip_state.dart';
import 'package:asset360_mobile/features/wip/models/wip_models.dart';
import 'package:asset360_mobile/features/wip/widgets/wip_widgets.dart';

/// 4. Asset Job: Overview / History / Trace.
class WipJobScreen extends ConsumerStatefulWidget {
  const WipJobScreen({super.key, required this.jobId, this.initialTab});

  final String jobId;
  final String? initialTab;

  @override
  ConsumerState<WipJobScreen> createState() => _WipJobScreenState();
}

class _WipJobScreenState extends ConsumerState<WipJobScreen> {
  late int _tab = switch (widget.initialTab) {
    'history' => 1,
    'trace' => 2,
    _ => 0,
  };

  @override
  Widget build(BuildContext context) {
    return WipJobScope(
      jobId: widget.jobId,
      builder: (context, ref, job) => WipPage(
        title: 'Asset Job',
        children: [
          AppCard(child: WipJobHeader(job, showStage: true)),
          const SizedBox(height: 12),
          SegmentTabs(
            tabs: const [SegmentTab('Overview'), SegmentTab('History'), SegmentTab('Trace')],
            selected: _tab,
            onChanged: (i) => setState(() => _tab = i),
          ),
          const SizedBox(height: 12),
          if (_tab == 0) ..._overview(context, job),
          if (_tab == 1) ..._history(job),
          if (_tab == 2) ..._trace(context, job),
        ],
      ),
    );
  }

  List<Widget> _overview(BuildContext context, WipJob job) {
    final isDone = job.status == WipJobStatus.done;
    return [
      if (job.status == WipJobStatus.onHold) ...[
        const WipBanner(
          'This job is on hold because of an open issue.',
          icon: Icons.pause_circle_outline_rounded,
          tone: ChipTone.red,
        ),
        const SizedBox(height: 8),
        OutlinedButton.icon(
          onPressed: () {
            ref.read(wipProvider.notifier).resumeJob(job.id);
            context.demoSnack('${job.assetName} resumed');
          },
          icon: const Icon(Icons.play_arrow_rounded, size: 18),
          label: const Text('Resume job'),
        ),
        const SizedBox(height: 12),
      ],
      SectionCard(
        title: 'Route',
        child: Column(
          children: [for (final (i, s) in job.stages.indexed) _StageRow(stage: s, last: i == job.stages.length - 1)],
        ),
      ),
      const SizedBox(height: 12),
      Row(
        children: [
          Expanded(
            child: WipStat(
              icon: Icons.checklist_rounded,
              label: 'Tasks complete',
              value: '${job.tasksDoneTotal} / ${job.tasksTotal}',
            ),
          ),
          const SizedBox(width: 10),
          Expanded(
            child: WipStat(icon: Icons.place_outlined, label: 'Current zone', value: job.zone),
          ),
        ],
      ),
      WipCarrierRow(job),
      const SizedBox(height: 14),
      FilledButton.icon(
        onPressed: isDone
            ? () => context.push(Routes.wipOpsHandover(job.id))
            : () => context.push(Routes.wipOpsReadiness(job.id)),
        icon: Icon(isDone ? Icons.sync_alt_rounded : Icons.play_arrow_rounded),
        label: Text(isDone ? 'View handover' : 'Open Current Stage'),
      ),
      const SizedBox(height: 12),
      Row(
        children: [
          Expanded(
            child: _Quick(
              Icons.report_gmailerrorred_rounded,
              'Report Issue',
              () => context.push(Routes.wipOpsIssue(job.id)),
            ),
          ),
          const SizedBox(width: 10),
          Expanded(
            child: _Quick(Icons.timeline_rounded, 'Progress', () => context.push(Routes.wipOpsProgress(job.id))),
          ),
        ],
      ),
      const SizedBox(height: 10),
      Row(
        children: [
          Expanded(
            child: _Quick(Icons.sync_alt_rounded, 'Handover', () => context.push(Routes.wipOpsHandover(job.id))),
          ),
          const SizedBox(width: 10),
          Expanded(
            child: _Quick(
              Icons.account_tree_outlined,
              'Traceability',
              () => context.push(Routes.wipOpsTrace(job: job.id)),
            ),
          ),
        ],
      ),
    ];
  }

  List<Widget> _history(WipJob job) => [
    AppCard(
      child: job.activity.isEmpty
          ? Text('No activity yet.', style: AppText.secondary)
          : Column(children: wipActivityRows(job)),
    ),
  ];

  List<Widget> _trace(BuildContext context, WipJob job) {
    final installed = job.subAssets.where((s) => s.installed).length;
    return [
      AppCard(
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Text('Tag ${job.tag}', style: AppText.bodyStrong),
            const SizedBox(height: 4),
            Text('Sub assets installed: $installed / ${job.subAssets.length}', style: AppText.secondary),
            Text('Zone visits: ${job.zoneVisits.length}', style: AppText.secondary),
            Text(
              'Inspection ${job.inspectionId}: ${job.qcSubmitted ? 'Submitted' : 'Pending'}',
              style: AppText.secondary,
            ),
          ],
        ),
      ),
      const SizedBox(height: 12),
      OutlinedButton.icon(
        onPressed: () => context.push(Routes.wipOpsTrace(job: job.id)),
        icon: const Icon(Icons.account_tree_outlined, size: 18),
        label: const Text('Open full traceability'),
      ),
    ];
  }
}

class _Quick extends StatelessWidget {
  const _Quick(this.icon, this.label, this.onTap);

  final IconData icon;
  final String label;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) => OutlinedButton.icon(
    onPressed: onTap,
    icon: Icon(icon, size: 18),
    label: FittedBox(fit: BoxFit.scaleDown, child: Text(label)),
  );
}

class _StageRow extends StatelessWidget {
  const _StageRow({required this.stage, required this.last});

  final WipStage stage;
  final bool last;

  @override
  Widget build(BuildContext context) {
    final (icon, color, chip, tone) = switch (stage.status) {
      StageStatus.complete => (Icons.check_circle_rounded, AppColors.green, 'Complete', ChipTone.green),
      StageStatus.current => (Icons.radio_button_checked_rounded, AppColors.primary, 'Current', ChipTone.purple),
      StageStatus.pending => (Icons.radio_button_unchecked_rounded, AppColors.textMuted, 'Pending', ChipTone.grey),
    };
    return Padding(
      padding: EdgeInsets.only(bottom: last ? 0 : 12),
      child: Row(
        children: [
          Icon(icon, color: color, size: 22),
          const SizedBox(width: 10),
          Expanded(
            child: Text(
              stage.name,
              maxLines: 1,
              overflow: TextOverflow.ellipsis,
              style: AppText.body.copyWith(
                fontWeight: stage.status == StageStatus.current ? FontWeight.w700 : FontWeight.w500,
              ),
            ),
          ),
          StatusChip(chip, tone: tone),
        ],
      ),
    );
  }
}
