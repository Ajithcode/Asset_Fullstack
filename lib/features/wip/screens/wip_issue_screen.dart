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

const wipIssueTypes = [
  'Equipment issue',
  'Material shortage',
  'Quality defect',
  'Safety concern',
  'Tool failure',
  'Other',
];

/// 9. Report Issue / Delay.
class WipIssueScreen extends ConsumerStatefulWidget {
  const WipIssueScreen({super.key, required this.jobId});

  final String jobId;

  @override
  ConsumerState<WipIssueScreen> createState() => _WipIssueScreenState();
}

class _WipIssueScreenState extends ConsumerState<WipIssueScreen> {
  String _type = wipIssueTypes.first;
  IssueSeverity _severity = IssueSeverity.medium;
  bool _blocks = true;
  final _desc = TextEditingController();
  final _photos = <String>[];
  String? _error;

  @override
  void dispose() {
    _desc.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    return WipJobScope(
      jobId: widget.jobId,
      builder: (context, ref, job) => AppScaffold(
        bottomActions: FilledButton.icon(
          key: const ValueKey('wip-submit-issue'),
          onPressed: () {
            if (_desc.text.trim().isEmpty) {
              setState(() => _error = 'Describe the issue');
              return;
            }
            final id = ref
                .read(wipProvider.notifier)
                .reportIssue(
                  job.id,
                  type: _type,
                  severity: _severity,
                  description: _desc.text.trim(),
                  blocksTask: _blocks,
                  photos: List.of(_photos),
                );
            context.demoSnack(_blocks ? 'Issue $id submitted – job on hold' : 'Issue $id submitted');
            if (context.canPop()) {
              context.pop();
            } else {
              context.go(Routes.wipOpsJob(job.id));
            }
          },
          icon: const Icon(Icons.warning_amber_rounded),
          label: const Text('Submit Issue'),
        ),
        body: ListView(
          padding: context.pagePadding,
          children: [
            PageTitle(title: 'Report Issue / Delay', subtitle: '${job.assetName} • ${job.id}'),
            const SizedBox(height: 14),
            const WipLabel('Issue type'),
            DropdownButtonFormField<String>(
              key: const ValueKey('wip-issue-type'),
              initialValue: _type,
              isExpanded: true,
              items: [
                for (final t in wipIssueTypes)
                  DropdownMenuItem(
                    value: t,
                    child: Text(t, overflow: TextOverflow.ellipsis),
                  ),
              ],
              onChanged: (v) => setState(() => _type = v ?? _type),
            ),
            const SizedBox(height: 14),
            const WipLabel('Severity'),
            Wrap(
              spacing: 8,
              runSpacing: 8,
              children: [
                for (final s in IssueSeverity.values)
                  ChoiceChip(
                    key: ValueKey('wip-sev-${s.name}'),
                    label: Text(s.label),
                    selected: _severity == s,
                    selectedColor: s.tone.background,
                    side: BorderSide(color: _severity == s ? s.tone.foreground : AppColors.border),
                    labelStyle: TextStyle(
                      color: _severity == s ? s.tone.foreground : AppColors.text,
                      fontWeight: FontWeight.w600,
                    ),
                    avatar: Icon(Icons.circle, size: 10, color: s.tone.foreground),
                    showCheckmark: false,
                    onSelected: (_) => setState(() => _severity = s),
                  ),
              ],
            ),
            const SizedBox(height: 14),
            const WipLabel('Description'),
            WipTextArea(
              controller: _desc,
              max: 300,
              hint: 'What happened?',
              errorText: _error,
              onChanged: (_) {
                if (_error != null) setState(() => _error = null);
              },
            ),
            const SizedBox(height: 14),
            const WipLabel('Attach photo', optional: true),
            PhotoStrip(
              photos: _photos,
              onAdd: (p) => setState(() => _photos.add(p)),
              onRemove: (i) => setState(() => _photos.removeAt(i)),
            ),
            const SizedBox(height: 10),
            SwitchListTile(
              key: const ValueKey('wip-blocks-switch'),
              contentPadding: EdgeInsets.zero,
              title: Text('Impact: blocks task', style: AppText.bodyStrong),
              value: _blocks,
              onChanged: (v) => setState(() => _blocks = v),
            ),
            if (_blocks)
              const WipBanner('SLA pause requires approval.', icon: Icons.info_outline_rounded, tone: ChipTone.blue),
          ],
        ),
      ),
    );
  }
}
