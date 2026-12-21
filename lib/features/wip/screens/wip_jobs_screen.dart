import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import 'package:asset360_mobile/app/router/routes.dart';
import 'package:asset360_mobile/app/theme/app_text.dart';
import 'package:asset360_mobile/core/widgets/widgets.dart';
import 'package:asset360_mobile/features/wip/data/wip_state.dart';
import 'package:asset360_mobile/features/wip/models/wip_models.dart';
import 'package:asset360_mobile/features/wip/widgets/wip_widgets.dart';

/// 2. My Jobs: Assigned / Active / Done tabs with search.
class WipJobsScreen extends ConsumerStatefulWidget {
  const WipJobsScreen({super.key, this.initialTab});

  final String? initialTab;

  @override
  ConsumerState<WipJobsScreen> createState() => _WipJobsScreenState();
}

class _WipJobsScreenState extends ConsumerState<WipJobsScreen> {
  late int _tab = switch (widget.initialTab) {
    'active' => 1,
    'done' => 2,
    _ => 0,
  };
  String _query = '';

  @override
  Widget build(BuildContext context) {
    final data = ref.watch(wipProvider);
    final lists = [data.assigned.toList(), data.active.toList(), data.done.toList()];
    final q = _query.trim().toLowerCase();
    final jobs = [
      for (final j in lists[_tab])
        if (q.isEmpty || [j.id, j.assetName, j.assetCode, j.tag].any((v) => v.toLowerCase().contains(q))) j,
    ];
    return WipPage(
      title: 'My Jobs',
      subtitle: 'Jobs assigned to you on ${data.line}',
      children: [
        SegmentTabs(
          tabs: [
            SegmentTab('Assigned', count: lists[0].length),
            SegmentTab('Active', count: lists[1].length),
            SegmentTab('Done', count: lists[2].length),
          ],
          selected: _tab,
          onChanged: (i) => setState(() => _tab = i),
        ),
        const SizedBox(height: 12),
        TextField(
          key: const ValueKey('wip-jobs-search'),
          onChanged: (v) => setState(() => _query = v),
          decoration: const InputDecoration(hintText: 'Search job ID or asset', prefixIcon: Icon(Icons.search_rounded)),
        ),
        const SizedBox(height: 12),
        if (jobs.isEmpty)
          EmptyState(
            icon: Icons.assignment_late_outlined,
            title: q.isEmpty ? 'No jobs here' : 'No match',
            message: q.isEmpty ? 'Nothing in this tab yet.' : 'No job or asset matches "$_query".',
          )
        else
          for (final j in jobs) ...[_JobCard(job: j), const SizedBox(height: 10)],
      ],
    );
  }
}

class _JobCard extends ConsumerWidget {
  const _JobCard({required this.job});

  final WipJob job;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final isDone = job.status == WipJobStatus.done;
    final label = job.status == WipJobStatus.inProgress && !job.stageStarted
        ? 'Start'
        : switch (job.status) {
            WipJobStatus.inProgress || WipJobStatus.onHold => 'Resume',
            _ => 'Start',
          };
    void go() {
      if (job.status == WipJobStatus.onHold) {
        ref.read(wipProvider.notifier).resumeJob(job.id);
        context.demoSnack('${job.assetName} resumed');
        context.push(wipResumeRoute(ref.read(wipJobProvider(job.id))!));
        return;
      }
      context.push(wipResumeRoute(job));
    }

    return AppCard(
      onTap: () => context.push(Routes.wipOpsJob(job.id)),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          WipJobHeader(job),
          const SizedBox(height: 4),
          Padding(
            padding: const EdgeInsets.only(left: 50),
            child: Text(
              '${job.operation} • ${job.zone}',
              maxLines: 1,
              overflow: TextOverflow.ellipsis,
              style: AppText.caption,
            ),
          ),
          const SizedBox(height: 10),
          Row(
            children: [
              Expanded(
                child: OutlinedButton(
                  onPressed: () => context.push(Routes.wipOpsJob(job.id)),
                  child: const Text('Open'),
                ),
              ),
              if (!isDone) ...[
                const SizedBox(width: 10),
                Expanded(
                  child: FilledButton.icon(
                    onPressed: go,
                    icon: const Icon(Icons.play_arrow_rounded, size: 18),
                    label: Text(label),
                  ),
                ),
              ],
            ],
          ),
        ],
      ),
    );
  }
}
