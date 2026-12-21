import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import 'package:asset360_mobile/app/router/routes.dart';
import 'package:asset360_mobile/app/theme/app_colors.dart';
import 'package:asset360_mobile/app/theme/app_text.dart';
import 'package:asset360_mobile/core/widgets/widgets.dart';
import 'package:asset360_mobile/features/wip/data/wip_state.dart';
import 'package:asset360_mobile/features/wip/screens/wip_execute_screen.dart';
import 'package:asset360_mobile/features/wip/widgets/wip_widgets.dart';

/// Checklist question: [good] is the answer that passes.
typedef QcQuestion = ({String key, String text, bool good});

const wipQcQuestions = <QcQuestion>[
  (key: 'seated', text: 'Sub assets seated?', good: true),
  (key: 'connectors', text: 'Connectors locked?', good: true),
  (key: 'damage', text: 'Visual damage?', good: false),
];

/// 8. Quality Check.
class WipQualityScreen extends ConsumerStatefulWidget {
  const WipQualityScreen({super.key, required this.jobId});

  final String jobId;

  @override
  ConsumerState<WipQualityScreen> createState() => _WipQualityScreenState();
}

class _WipQualityScreenState extends ConsumerState<WipQualityScreen> {
  Map<String, bool>? _answers;
  List<String>? _photos;
  TextEditingController? _notes;

  @override
  void dispose() {
    _notes?.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    return WipJobScope(
      jobId: widget.jobId,
      builder: (context, ref, job) {
        if (!job.stageStarted) return WipNotStarted(job: job);
        final answers = _answers ??= {...job.qcAnswers};
        final photos = _photos ??= [...job.qcPhotos];
        final notes = _notes ??= TextEditingController(text: job.qcNotes);
        return AppScaffold(
          bottomActions: FilledButton.icon(
            key: const ValueKey('wip-submit-qc'),
            onPressed: () {
              if (answers.length < wipQcQuestions.length) {
                context.showSnack('Answer every checklist item first');
                return;
              }
              ref
                  .read(wipProvider.notifier)
                  .submitQuality(job.id, answers: answers, notes: notes.text.trim(), photos: photos);
              context.demoSnack('Submitted for review (${job.inspectionId})');
              final after = ref.read(wipJobProvider(job.id))!;
              context.push(after.nextTask == null ? Routes.wipOpsProgress(job.id) : wipResumeRoute(after));
            },
            icon: const Icon(Icons.description_outlined),
            label: Text(job.qcSubmitted ? 'Resubmit for Review' : 'Submit for Review'),
          ),
          body: ListView(
            padding: context.pagePadding,
            children: [
              PageTitle(title: 'Quality Check', subtitle: '${job.assetName} • ${job.id}'),
              const SizedBox(height: 14),
              if (job.qcSubmitted) ...[
                const WipBanner(
                  'Already submitted for review.',
                  icon: Icons.check_circle_outline_rounded,
                  tone: ChipTone.green,
                ),
                const SizedBox(height: 12),
              ],
              SectionCard(
                title: 'Checklist',
                child: Column(
                  children: [
                    for (final q in wipQcQuestions)
                      Padding(
                        padding: const EdgeInsets.symmetric(vertical: 6),
                        child: Row(
                          children: [
                            Icon(
                              answers[q.key] == null
                                  ? Icons.radio_button_unchecked_rounded
                                  : answers[q.key] == q.good
                                  ? Icons.check_circle_rounded
                                  : Icons.cancel_rounded,
                              color: answers[q.key] == null
                                  ? AppColors.textMuted
                                  : (answers[q.key] == q.good ? AppColors.green : AppColors.red),
                              size: 20,
                            ),
                            const SizedBox(width: 8),
                            Expanded(
                              child: Text(q.text, maxLines: 2, overflow: TextOverflow.ellipsis, style: AppText.body),
                            ),
                            const SizedBox(width: 6),
                            _YesNo(
                              keyPrefix: 'wip-qc-${q.key}',
                              value: answers[q.key],
                              onChanged: (v) => setState(() => answers[q.key] = v),
                            ),
                          ],
                        ),
                      ),
                  ],
                ),
              ),
              const SizedBox(height: 12),
              const WipLabel('Attach photo', optional: true),
              PhotoStrip(
                photos: photos,
                onAdd: (p) => setState(() => photos.add(p)),
                onRemove: (i) => setState(() => photos.removeAt(i)),
              ),
              const SizedBox(height: 12),
              const WipLabel('Inspector notes'),
              WipTextArea(controller: notes, max: 200, hint: 'Notes for the reviewer'),
            ],
          ),
        );
      },
    );
  }
}

class _YesNo extends StatelessWidget {
  const _YesNo({required this.keyPrefix, required this.value, required this.onChanged});

  final String keyPrefix;
  final bool? value;
  final ValueChanged<bool> onChanged;

  @override
  Widget build(BuildContext context) {
    Widget b(String label, bool v) {
      final sel = value == v;
      return InkWell(
        key: ValueKey('$keyPrefix-${label.toLowerCase()}'),
        onTap: () => onChanged(v),
        child: Container(
          width: 48,
          height: 34,
          alignment: Alignment.center,
          decoration: BoxDecoration(
            color: sel ? AppColors.primary : Colors.transparent,
            border: Border.all(color: sel ? AppColors.primary : AppColors.border),
            borderRadius: BorderRadius.circular(8),
          ),
          child: Text(
            label,
            style: AppText.bodyStrong.copyWith(fontSize: 13, color: sel ? Colors.white : AppColors.text),
          ),
        ),
      );
    }

    return Row(mainAxisSize: MainAxisSize.min, children: [b('Yes', true), const SizedBox(width: 6), b('No', false)]);
  }
}
