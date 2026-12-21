import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import 'package:asset360_mobile/app/router/routes.dart';
import 'package:asset360_mobile/app/theme/app_colors.dart';
import 'package:asset360_mobile/app/theme/app_text.dart';
import 'package:asset360_mobile/core/demo_clock.dart';
import 'package:asset360_mobile/core/widgets/widgets.dart';
import 'package:asset360_mobile/features/wip/data/wip_state.dart';
import 'package:asset360_mobile/features/wip/widgets/wip_widgets.dart';

/// 10. Progress & Output.
class WipProgressScreen extends ConsumerStatefulWidget {
  const WipProgressScreen({super.key, required this.jobId});

  final String jobId;

  @override
  ConsumerState<WipProgressScreen> createState() => _WipProgressScreenState();
}

class _WipProgressScreenState extends ConsumerState<WipProgressScreen> {
  TextEditingController? _note;
  List<String>? _evidence;
  Timer? _tick;

  @override
  void initState() {
    super.initState();
    // Refresh the elapsed time while the demo clock runs (it stands still in tests).
    if (!DemoClock.frozen) _tick = Timer.periodic(const Duration(seconds: 30), (_) => mounted ? setState(() {}) : null);
  }

  @override
  void dispose() {
    _tick?.cancel();
    _note?.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    return WipJobScope(
      jobId: widget.jobId,
      builder: (context, ref, job) {
        final note = _note ??= TextEditingController(text: job.progressNote);
        final evidence = _evidence ??= [...job.evidence];
        return AppScaffold(
          bottomActions: FilledButton.icon(
            key: const ValueKey('wip-submit-update'),
            onPressed: () {
              ref.read(wipProvider.notifier).submitUpdate(job.id, note: note.text, evidence: List.of(evidence));
              context.demoSnack('Progress update submitted');
              if (ref.read(wipJobProvider(job.id))!.stageComplete) context.push(Routes.wipOpsHandover(job.id));
            },
            icon: const Icon(Icons.upload_rounded),
            label: const Text('Submit Update'),
          ),
          body: ListView(
            padding: context.pagePadding,
            children: [
              PageTitle(title: 'Progress & Output', subtitle: '${job.assetName} • ${job.id}'),
              const SizedBox(height: 14),
              Row(
                children: [
                  Expanded(
                    child: WipStat(
                      icon: Icons.checklist_rounded,
                      label: 'Tasks',
                      value: '${job.stageDone} / ${job.tasks.length} complete',
                    ),
                  ),
                  const SizedBox(width: 10),
                  Expanded(
                    child: WipStat(
                      icon: Icons.timer_outlined,
                      label: 'Elapsed',
                      value: _fmt(job.elapsed(DemoClock.now)),
                    ),
                  ),
                ],
              ),
              const SizedBox(height: 12),
              SectionCard(
                title: 'Activity (this stage)',
                child: job.activity.isEmpty
                    ? Text('No activity yet.', style: AppText.secondary)
                    : Column(children: wipActivityRows(job, limit: 6)),
              ),
              const SizedBox(height: 12),
              const WipLabel('Add progress note', optional: true),
              WipTextArea(controller: note, max: 200, hint: 'What was done?'),
              const SizedBox(height: 12),
              const WipLabel('Attach evidence', optional: true),
              PhotoStrip(
                photos: evidence,
                addLabel: 'Add Evidence',
                onAdd: (p) => setState(() => evidence.add(p)),
                onRemove: (i) => setState(() => evidence.removeAt(i)),
              ),
              const SizedBox(height: 14),
              Row(
                children: [
                  Flexible(
                    child: Text(
                      'Output disposition',
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: AppText.bodyStrong,
                    ),
                  ),
                  IconButton(
                    tooltip: 'About output disposition',
                    visualDensity: VisualDensity.compact,
                    icon: Icon(Icons.info_outline_rounded, size: 18, color: AppColors.textMuted),
                    onPressed: () => showWipSheet(
                      context,
                      title: 'Output disposition',
                      children: [
                        Text(
                          'Where the finished output goes next. It stays "Awaiting QC" until the quality check is submitted for review.',
                          style: AppText.body,
                        ),
                      ],
                    ),
                  ),
                  const SizedBox(width: 4),
                  Expanded(
                    child: Align(
                      alignment: Alignment.centerRight,
                      child: job.qcSubmitted
                          ? const StatusChip('Submitted for review', tone: ChipTone.green)
                          : const StatusChip('Awaiting QC', tone: ChipTone.amber),
                    ),
                  ),
                ],
              ),
            ],
          ),
        );
      },
    );
  }

  static String _fmt(Duration d) {
    if (d.inHours >= 1) return '${d.inHours}h ${(d.inMinutes % 60).toString().padLeft(2, '0')}m';
    return '${d.inMinutes} min';
  }
}
