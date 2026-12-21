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

/// "Stage not started" card shared by the task screens.
class WipNotStarted extends StatelessWidget {
  const WipNotStarted({super.key, required this.job});

  final WipJob job;

  @override
  Widget build(BuildContext context) => AppScaffold(
    body: EmptyState(
      icon: Icons.lock_clock_outlined,
      title: 'Stage not started',
      message: 'Start ${job.assetName}\'s stage before working on its tasks.',
      actionLabel: 'Open Stage Readiness',
      onAction: () => context.pushReplacement(Routes.wipOpsReadiness(job.id)),
    ),
  );
}

/// 6. Execute Task: measurement points with manually entered tool values.
class WipExecuteScreen extends ConsumerWidget {
  const WipExecuteScreen({super.key, required this.jobId});

  final String jobId;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    return WipJobScope(
      jobId: jobId,
      builder: (context, ref, job) {
        if (!job.stageStarted) return WipNotStarted(job: job);
        final task = job.taskOf(WipTaskKind.execute);
        final step = task == null ? 1 : job.tasks.indexOf(task) + 1;
        final ready = job.allPointsPassed;
        final done = task?.done ?? false;
        return AppScaffold(
          bottomActions: Row(
            children: [
              Expanded(
                flex: 4,
                child: OutlinedButton.icon(
                  onPressed: () => context.push(Routes.wipOpsIssue(job.id)),
                  icon: const Icon(Icons.report_gmailerrorred_rounded, size: 18),
                  label: const FittedBox(fit: BoxFit.scaleDown, child: Text('Report issue')),
                ),
              ),
              const SizedBox(width: 10),
              Expanded(
                flex: 6,
                child: ready || done
                    ? FilledButton.icon(
                        onPressed: () {
                          ref.read(wipProvider.notifier).completeExecute(job.id);
                          context.demoSnack('Task complete');
                          final next = ref.read(wipJobProvider(job.id))!;
                          context.push(next.nextTask == null ? Routes.wipOpsProgress(job.id) : wipResumeRoute(next));
                        },
                        icon: const Icon(Icons.check_rounded),
                        label: FittedBox(fit: BoxFit.scaleDown, child: Text(done ? 'Next task' : 'Complete Task')),
                      )
                    : FilledButton.tonalIcon(
                        onPressed: null,
                        icon: const Icon(Icons.hourglass_top_rounded, size: 18),
                        label: const FittedBox(fit: BoxFit.scaleDown, child: Text('Waiting for tool results')),
                      ),
              ),
            ],
          ),
          body: ListView(
            padding: context.pagePadding,
            children: [
              Row(
                children: [
                  Icon(Icons.build_rounded, color: AppColors.primary),
                  const SizedBox(width: 10),
                  Expanded(
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Text(
                          task?.title ?? 'Execute task',
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                          style: AppText.pageTitle.copyWith(fontSize: 18),
                        ),
                        Text(
                          '${job.assetName} • ${job.id}',
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                          style: AppText.secondary,
                        ),
                      ],
                    ),
                  ),
                  const SizedBox(width: 8),
                  StatusChip('Step $step of ${job.tasks.length}', tone: ChipTone.purple),
                ],
              ),
              const SizedBox(height: 12),
              const WipBanner('Follow the approved tightening sequence 1 → 4.'),
              const SizedBox(height: 12),
              AppCard(
                child: SizedBox(
                  height: 150,
                  child: CustomPaint(
                    painter: _MountDiagram(
                      [for (final p in job.points) p.resultFor(job.pointMin, job.pointMax)],
                      surface: AppColors.surface,
                      outline: AppColors.textMuted,
                      text: AppColors.text,
                    ),
                    child: const SizedBox.expand(),
                  ),
                ),
              ),
              const SizedBox(height: 12),
              AppCard(
                padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 8),
                child: Row(
                  children: [
                    Icon(Icons.handyman_outlined, color: AppColors.textSecondary, size: 20),
                    const SizedBox(width: 10),
                    Expanded(
                      child: Text(
                        'Tool: ${job.toolId}',
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                        style: AppText.bodyStrong,
                      ),
                    ),
                    StatusChip(
                      job.toolOnline ? 'Online' : 'Offline',
                      tone: job.toolOnline ? ChipTone.green : ChipTone.red,
                      icon: Icons.circle,
                      onTap: () {
                        ref.read(wipProvider.notifier).setToolOnline(job.id, !job.toolOnline);
                        context.demoSnack('${job.toolId} ${job.toolOnline ? 'offline' : 'online'}');
                      },
                    ),
                  ],
                ),
              ),
              const SizedBox(height: 12),
              AppCard(
                child: Column(
                  children: [
                    Row(
                      children: [
                        Expanded(flex: 3, child: Text('Point', style: AppText.caption)),
                        Expanded(flex: 4, child: Text('Value (N·m)', style: AppText.caption)),
                        Expanded(
                          flex: 4,
                          child: Align(
                            alignment: Alignment.centerRight,
                            child: Text('Result', style: AppText.caption),
                          ),
                        ),
                      ],
                    ),
                    const Divider(),
                    for (final p in job.points) _PointRow(key: ValueKey('wip-point-${p.n}'), job: job, point: p),
                    const SizedBox(height: 4),
                    Text(
                      'Target ${job.pointMin.toStringAsFixed(0)}–${job.pointMax.toStringAsFixed(0)} N·m. Type the value shown on the tool.',
                      style: AppText.caption,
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

class _PointRow extends ConsumerStatefulWidget {
  const _PointRow({super.key, required this.job, required this.point});

  final WipJob job;
  final MeasurePoint point;

  @override
  ConsumerState<_PointRow> createState() => _PointRowState();
}

class _PointRowState extends ConsumerState<_PointRow> {
  late final _c = TextEditingController(text: widget.point.value?.toString() ?? '');

  @override
  void dispose() {
    _c.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final p = widget.point;
    final r = p.resultFor(widget.job.pointMin, widget.job.pointMax);
    final (label, tone) = switch (r) {
      PointResult.passed => ('Passed', ChipTone.green),
      PointResult.failed => ('Failed', ChipTone.red),
      PointResult.awaiting => ('Awaiting', ChipTone.amber),
    };
    return Padding(
      padding: const EdgeInsets.symmetric(vertical: 4),
      child: Row(
        children: [
          Expanded(
            flex: 3,
            child: Text('Joint ${p.n}', maxLines: 1, overflow: TextOverflow.ellipsis, style: AppText.body),
          ),
          Expanded(
            flex: 4,
            child: SizedBox(
              height: 40,
              child: TextField(
                key: ValueKey('wip-point-field-${p.n}'),
                controller: _c,
                keyboardType: const TextInputType.numberWithOptions(decimal: true),
                decoration: const InputDecoration(
                  hintText: '–',
                  isDense: true,
                  contentPadding: EdgeInsets.symmetric(horizontal: 10, vertical: 8),
                ),
                onChanged: (v) => ref
                    .read(wipProvider.notifier)
                    .recordPoint(widget.job.id, p.n, double.tryParse(v.replaceAll(',', '.'))),
              ),
            ),
          ),
          Expanded(
            flex: 4,
            child: Align(
              alignment: Alignment.centerRight,
              child: StatusChip(label, tone: tone),
            ),
          ),
        ],
      ),
    );
  }
}

class _MountDiagram extends CustomPainter {
  _MountDiagram(this.results, {required this.surface, required this.outline, required this.text});

  final List<PointResult> results;
  final Color surface;
  final Color outline;
  final Color text;

  @override
  void paint(Canvas canvas, Size size) {
    final body = RRect.fromRectAndRadius(
      Rect.fromCenter(center: size.center(Offset.zero), width: size.width * .62, height: size.height * .62),
      const Radius.circular(14),
    );
    canvas.drawRRect(body, Paint()..color = outline.withValues(alpha: .15));
    canvas.drawRRect(
      body,
      Paint()
        ..color = outline
        ..style = PaintingStyle.stroke
        ..strokeWidth = 2,
    );
    final inner = body.deflate(14);
    canvas.drawRRect(
      inner,
      Paint()
        ..color = outline.withValues(alpha: .6)
        ..style = PaintingStyle.stroke
        ..strokeWidth = 1,
    );
    final corners = [
      body.outerRect.topLeft,
      body.outerRect.topRight,
      body.outerRect.bottomLeft,
      body.outerRect.bottomRight,
    ];
    // Visit order 1..4 = top-left, top-right, bottom-right, bottom-left on the drawing.
    final spots = [corners[0], corners[1], corners[3], corners[2]];
    for (var i = 0; i < 4; i++) {
      final r = i < results.length ? results[i] : PointResult.awaiting;
      final color = switch (r) {
        PointResult.passed => AppColors.green,
        PointResult.failed => AppColors.red,
        PointResult.awaiting => AppColors.primary,
      };
      final c = spots[i] + Offset(i == 0 || i == 3 ? -12 : 12, i < 2 ? -8 : 8);
      canvas.drawCircle(c, 13, Paint()..color = color);
      final tp = TextPainter(
        text: TextSpan(
          text: '${i + 1}',
          style: const TextStyle(color: Colors.white, fontWeight: FontWeight.w700, fontSize: 13),
        ),
        textDirection: TextDirection.ltr,
      )..layout();
      tp.paint(canvas, c - Offset(tp.width / 2, tp.height / 2));
    }
    final hub = TextPainter(
      text: TextSpan(
        text: 'Mount plate',
        style: TextStyle(color: text, fontSize: 12, fontWeight: FontWeight.w600),
      ),
      textDirection: TextDirection.ltr,
    )..layout();
    hub.paint(canvas, body.outerRect.center - Offset(hub.width / 2, hub.height / 2));
  }

  @override
  bool shouldRepaint(covariant _MountDiagram old) => old.results.join() != results.join() || old.text != text;
}
