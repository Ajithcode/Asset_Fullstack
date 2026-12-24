import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import 'package:asset360_mobile/app/router/routes.dart';
import 'package:asset360_mobile/app/theme/app_colors.dart';
import 'package:asset360_mobile/app/theme/app_text.dart';
import 'package:asset360_mobile/core/widgets/widgets.dart';
import 'package:asset360_mobile/features/wip/data/wip_state.dart';
import 'package:asset360_mobile/features/wip/models/wip_models.dart';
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

  /// Measured value per numeric line of a quality gate (API mode).
  final _measured = <String, TextEditingController>{};

  @override
  void dispose() {
    _notes?.dispose();
    for (final c in _measured.values) {
      c.dispose();
    }
    super.dispose();
  }

  TextEditingController _valueOf(String key) => _measured.putIfAbsent(key, TextEditingController.new);

  /// Submit: every line answered (visual) / measured (numeric); numeric answers come from the spec limits.
  void _submit(
    BuildContext context,
    WidgetRef ref,
    WipJob job,
    Map<String, bool> answers,
    TextEditingController notes,
  ) {
    final gate = job.qcChecks;
    final all = <String, bool>{...answers};
    final measured = <String, String>{};
    if (gate.isEmpty) {
      if (answers.length < wipQcQuestions.length) {
        context.showSnack('Answer every checklist item first');
        return;
      }
    } else {
      for (final c in gate) {
        if (c.numeric) {
          final text = _valueOf(c.key).text.trim();
          final v = double.tryParse(text.replaceAll(',', '.'));
          if (v == null) {
            context.showSnack('Enter a number for "${c.text}"');
            return;
          }
          measured[c.key] = text;
          all[c.key] = c.inSpec(v);
        } else if (answers[c.key] == null) {
          context.showSnack('Answer every checklist item first');
          return;
        }
      }
    }
    final photos = _photos ?? const <String>[];
    ref
        .read(wipProvider.notifier)
        .submitQuality(job.id, answers: all, notes: notes.text.trim(), photos: List.of(photos), measured: measured);
    context.demoSnack('Submitted for review (${job.qcGateCode ?? job.inspectionId})');
    final after = ref.read(wipJobProvider(job.id))!;
    context.push(after.nextTask == null ? Routes.wipOpsProgress(job.id) : wipResumeRoute(after));
  }

  /// A visual line of a quality gate: Pass / Fail.
  Widget _visualRow(WipQcCheck c, Map<String, bool> answers) => Padding(
    padding: const EdgeInsets.symmetric(vertical: 6),
    child: Row(
      children: [
        Icon(
          answers[c.key] == null
              ? Icons.radio_button_unchecked_rounded
              : answers[c.key]!
              ? Icons.check_circle_rounded
              : Icons.cancel_rounded,
          color: answers[c.key] == null ? AppColors.textMuted : (answers[c.key]! ? AppColors.green : AppColors.red),
          size: 20,
        ),
        const SizedBox(width: 8),
        Expanded(
          child: Text(c.label, maxLines: 2, overflow: TextOverflow.ellipsis, style: AppText.body),
        ),
        const SizedBox(width: 6),
        _YesNo(
          keyPrefix: 'wip-qc-${c.key}',
          value: answers[c.key],
          yes: 'Pass',
          no: 'Fail',
          onChanged: (v) => setState(() => answers[c.key] = v),
        ),
      ],
    ),
  );

  /// A numeric line of a quality gate: the measured value, checked against the spec limits.
  Widget _numericRow(WipQcCheck c) {
    final ctrl = _valueOf(c.key);
    final v = double.tryParse(ctrl.text.trim().replaceAll(',', '.'));
    return Padding(
      padding: const EdgeInsets.symmetric(vertical: 6),
      child: Row(
        children: [
          Icon(
            v == null
                ? Icons.radio_button_unchecked_rounded
                : c.inSpec(v)
                ? Icons.check_circle_rounded
                : Icons.cancel_rounded,
            color: v == null ? AppColors.textMuted : (c.inSpec(v) ? AppColors.green : AppColors.red),
            size: 20,
          ),
          const SizedBox(width: 8),
          Expanded(
            child: Text(c.label, maxLines: 2, overflow: TextOverflow.ellipsis, style: AppText.body),
          ),
          const SizedBox(width: 6),
          SizedBox(
            width: 84,
            child: TextField(
              key: ValueKey('wip-qc-${c.key}-value'),
              controller: ctrl,
              keyboardType: const TextInputType.numberWithOptions(decimal: true, signed: true),
              onChanged: (_) => setState(() {}),
              decoration: const InputDecoration(isDense: true, hintText: 'Value'),
            ),
          ),
        ],
      ),
    );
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
            onPressed: () => _submit(context, ref, job, answers, notes),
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
                    for (final c in job.qcChecks) c.numeric ? _numericRow(c) : _visualRow(c, answers),
                    if (job.qcChecks.isEmpty)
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
  const _YesNo({
    required this.keyPrefix,
    required this.value,
    required this.onChanged,
    this.yes = 'Yes',
    this.no = 'No',
  });

  final String keyPrefix;
  final bool? value;
  final ValueChanged<bool> onChanged;
  final String yes, no;

  @override
  Widget build(BuildContext context) {
    Widget b(String label, bool v) {
      final sel = value == v;
      return InkWell(
        key: ValueKey('$keyPrefix-${(v ? 'yes' : 'no')}'),
        onTap: () => onChanged(v),
        child: Container(
          width: 52,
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

    return Row(mainAxisSize: MainAxisSize.min, children: [b(yes, true), const SizedBox(width: 6), b(no, false)]);
  }
}
