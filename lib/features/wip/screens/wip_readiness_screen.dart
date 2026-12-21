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

/// 5. Stage Readiness.
class WipReadinessScreen extends ConsumerWidget {
  const WipReadinessScreen({super.key, required this.jobId});

  final String jobId;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    return WipJobScope(
      jobId: jobId,
      builder: (context, ref, job) {
        final stage = job.currentStage;
        final finished = stage == null || job.tasks.isEmpty;
        final canStart = job.requiredChecksPass && !finished;
        final started = job.stageStarted;
        return AppScaffold(
          bottomActions: FilledButton.icon(
            key: const ValueKey('wip-start-stage'),
            onPressed: finished
                ? null
                : started
                ? () => context.push(wipResumeRoute(job))
                : canStart
                ? () {
                    ref.read(wipProvider.notifier).startStage(job.id);
                    context.demoSnack('Stage started');
                    context.push(Routes.wipOpsExecute(job.id));
                  }
                : null,
            icon: Icon(started ? Icons.play_arrow_rounded : Icons.play_circle_outline_rounded),
            label: Text(started ? 'Resume Task' : 'Start Stage'),
          ),
          body: ListView(
            padding: context.pagePadding,
            children: [
              PageTitle(
                title: 'Stage Readiness',
                subtitle: finished ? job.id : '${job.operation} • ${job.assetName} • ${job.id}',
              ),
              const SizedBox(height: 14),
              if (!started && !canStart && !finished) ...[
                const WipBanner(
                  'Resolve the red checks to start this stage.',
                  icon: Icons.block_rounded,
                  tone: ChipTone.red,
                ),
                const SizedBox(height: 12),
              ],
              SectionCard(
                title: 'Readiness checks',
                child: Column(
                  children: [
                    for (final c in job.checks)
                      InkWell(
                        key: ValueKey('wip-check-${c.key}'),
                        onTap: c.required
                            ? () {
                                ref.read(wipProvider.notifier).toggleCheck(job.id, c.key);
                                context.demoSnack('${c.label} toggled');
                              }
                            : null,
                        child: Padding(
                          padding: const EdgeInsets.symmetric(vertical: 8),
                          child: Row(
                            children: [
                              Icon(
                                c.passes ? Icons.check_circle_rounded : Icons.cancel_rounded,
                                color: !c.required ? AppColors.textMuted : (c.passes ? AppColors.green : AppColors.red),
                                size: 20,
                              ),
                              const SizedBox(width: 10),
                              Expanded(
                                child: Text(c.label, maxLines: 1, overflow: TextOverflow.ellipsis, style: AppText.body),
                              ),
                              StatusChip(
                                c.chipLabel,
                                tone: !c.required ? ChipTone.grey : (c.passes ? ChipTone.green : ChipTone.red),
                              ),
                            ],
                          ),
                        ),
                      ),
                    const SizedBox(height: 4),
                    Text('Demo: tap a check to toggle it.', style: AppText.caption),
                  ],
                ),
              ),
              const SizedBox(height: 12),
              SectionCard(
                title: 'Stage task list',
                child: finished
                    ? Text('All stages for this job are finished.', style: AppText.secondary)
                    : Column(
                        children: [
                          for (final (i, t) in job.tasks.indexed)
                            InkWell(
                              key: ValueKey('wip-task-${t.id}'),
                              onTap: () => !started
                                  ? context.showSnack('Start the stage first')
                                  : context.push(switch (t.kind) {
                                      WipTaskKind.execute => Routes.wipOpsExecute(job.id),
                                      WipTaskKind.material => Routes.wipOpsMaterial(job.id),
                                      WipTaskKind.quality => Routes.wipOpsQuality(job.id),
                                      WipTaskKind.verify => Routes.wipOpsProgress(job.id),
                                    }),
                              child: Padding(
                                padding: const EdgeInsets.symmetric(vertical: 8),
                                child: Row(
                                  children: [
                                    Icon(
                                      t.done ? Icons.check_box_rounded : Icons.check_box_outline_blank_rounded,
                                      color: t.done ? AppColors.green : AppColors.textMuted,
                                    ),
                                    const SizedBox(width: 10),
                                    Expanded(
                                      child: Text(
                                        t.title,
                                        maxLines: 1,
                                        overflow: TextOverflow.ellipsis,
                                        style: AppText.body,
                                      ),
                                    ),
                                    Text('(${i + 1}/${job.tasks.length})', style: AppText.caption),
                                  ],
                                ),
                              ),
                            ),
                        ],
                      ),
              ),
            ],
          ),
        );
      },
    );
  }
}
