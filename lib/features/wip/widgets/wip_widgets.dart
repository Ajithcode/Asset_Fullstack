import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:intl/intl.dart';

import 'package:asset360_mobile/app/router/routes.dart';
import 'package:asset360_mobile/app/theme/app_colors.dart';
import 'package:asset360_mobile/app/theme/app_text.dart';
import 'package:asset360_mobile/app/theme/app_theme.dart';
import 'package:asset360_mobile/core/widgets/widgets.dart';
import 'package:asset360_mobile/data/api/api_config.dart';
import 'package:asset360_mobile/features/wip/data/wip_state.dart';
import 'package:asset360_mobile/features/wip/models/wip_models.dart';

String hhmm(DateTime t) => DateFormat('HH:mm').format(t);

const demoNote = 'Demo – not saved to server';

extension WipSnack on BuildContext {
  /// Snackbar for an action that only changed the in-memory demo state.
  void demoSnack(String message) => showSnack(wipApiMode ? message : '$message · $demoNote');
}

/// Tone colours used for issue severity.
extension SeverityX on IssueSeverity {
  String get label => switch (this) {
    IssueSeverity.low => 'Low',
    IssueSeverity.medium => 'Medium',
    IssueSeverity.high => 'High',
    IssueSeverity.critical => 'Critical',
  };
  ChipTone get tone => switch (this) {
    IssueSeverity.low => ChipTone.blue,
    IssueSeverity.medium => ChipTone.amber,
    IssueSeverity.high => ChipTone.orange,
    IssueSeverity.critical => ChipTone.red,
  };
}

/// The route of the screen that continues [job]: readiness before the stage started, else the next open task.
String wipResumeRoute(WipJob job) {
  if (!job.stageStarted) return Routes.wipOpsReadiness(job.id);
  return switch (job.nextTask?.kind) {
    WipTaskKind.execute => Routes.wipOpsExecute(job.id),
    WipTaskKind.material => Routes.wipOpsMaterial(job.id),
    WipTaskKind.quality => Routes.wipOpsQuality(job.id),
    WipTaskKind.verify => Routes.wipOpsReadiness(job.id),
    null => Routes.wipOpsProgress(job.id),
  };
}

/// Page frame of every WIP screen: shell header (back arrow), title, children, optional sticky button area.
class WipPage extends ConsumerWidget {
  const WipPage({super.key, required this.title, this.subtitle, required this.children, this.bottom, this.trailing});

  final String title;
  final String? subtitle;
  final List<Widget> children;
  final Widget? bottom;
  final Widget? trailing;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    _watchActionError(context, ref);
    final data = ref.watch(wipProvider);
    if (data.status != WipLoadStatus.ready) return AppScaffold(body: WipStatusView(data));
    return AppScaffold(
      bottomActions: bottom,
      body: ListView(
        padding: context.pagePadding,
        children: [
          PageTitle(title: title, subtitle: subtitle, trailing: trailing),
          const SizedBox(height: 14),
          ...children,
          const SizedBox(height: 14),
          if (!wipApiMode) Text(demoNote, textAlign: TextAlign.center, style: AppText.caption),
        ],
      ),
    );
  }
}

/// A refused API action (409 permit missing, 400 validation …) is shown once as a SnackBar.
void _watchActionError(BuildContext context, WidgetRef ref) {
  ref.listen(wipProvider.select((d) => d.actionError), (_, e) {
    if (e == null) return;
    context.showSnack(e);
    ref.read(wipProvider.notifier).clearActionError();
  });
}

/// What every WIP screen shows instead of its content while the service answers nothing useful (API mode only):
/// loading, "WIP service not available" (404 / 403) or a retryable error. Never demo data.
class WipStatusView extends ConsumerWidget {
  const WipStatusView(this.data, {super.key});

  final WipData data;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    if (data.status == WipLoadStatus.loading) {
      return const Center(child: CircularProgressIndicator(key: ValueKey('wip-loading')));
    }
    final unavailable = data.status == WipLoadStatus.unavailable;
    return EmptyState(
      key: ValueKey(unavailable ? 'wip-unavailable' : 'wip-error'),
      icon: unavailable ? Icons.cloud_off_rounded : Icons.error_outline_rounded,
      title: unavailable ? 'WIP service not available' : 'Could not load WIP data',
      message:
          data.message ??
          (unavailable ? 'The WIP service is not available on this server yet.' : 'Check the connection and retry.'),
      actionLabel: 'Retry',
      onAction: () => ref.read(wipProvider.notifier).refresh(),
    );
  }
}

/// Builds [builder] with the job [jobId]; "Job not found" when it does not exist.
class WipJobScope extends ConsumerWidget {
  const WipJobScope({super.key, required this.jobId, required this.builder});

  final String jobId;
  final Widget Function(BuildContext context, WidgetRef ref, WipJob job) builder;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    _watchActionError(context, ref);
    final job = ref.watch(wipJobProvider(jobId));
    final data = ref.watch(wipProvider);
    if (data.status != WipLoadStatus.ready) return AppScaffold(body: WipStatusView(data));
    if (job == null) {
      return AppScaffold(
        body: EmptyState(
          icon: Icons.search_off_rounded,
          title: 'Job not found',
          message: 'No job "$jobId" in your list.',
          actionLabel: 'My Jobs',
          onAction: () => context.go(Routes.wipOpsJobs()),
        ),
      );
    }
    return builder(context, ref, job);
  }
}

/// Asset name first, "JOB-… • code" below, status chip on the right.
class WipJobHeader extends StatelessWidget {
  const WipJobHeader(this.job, {super.key, this.showStage = false});

  final WipJob job;
  final bool showStage;

  @override
  Widget build(BuildContext context) {
    return Row(
      children: [
        Container(
          width: 40,
          height: 40,
          decoration: BoxDecoration(color: AppColors.tileLavender, borderRadius: BorderRadius.circular(AppRadius.tile)),
          child: Icon(Icons.inventory_2_rounded, color: AppColors.primary, size: 22),
        ),
        const SizedBox(width: 10),
        Expanded(
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Text(job.assetName, maxLines: 1, overflow: TextOverflow.ellipsis, style: AppText.cardTitle),
              Text(
                showStage ? '${job.id} • ${job.operation}' : '${job.id} • ${job.assetCode}',
                maxLines: 1,
                overflow: TextOverflow.ellipsis,
                style: AppText.secondary,
              ),
            ],
          ),
        ),
        const SizedBox(width: 8),
        StatusChip(job.status.label, tone: job.status.tone),
      ],
    );
  }
}

/// Small coloured note, e.g. the instruction banner.
class WipBanner extends StatelessWidget {
  const WipBanner(this.text, {super.key, this.icon = Icons.info_outline_rounded, this.tone = ChipTone.blue});

  final String text;
  final IconData icon;
  final ChipTone tone;

  @override
  Widget build(BuildContext context) {
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 10),
      decoration: BoxDecoration(color: tone.background, borderRadius: BorderRadius.circular(AppRadius.tile)),
      child: Row(
        children: [
          Icon(icon, size: 18, color: tone.foreground),
          const SizedBox(width: 8),
          Expanded(
            child: Text(text, style: AppText.body.copyWith(fontSize: 13, color: tone.foreground)),
          ),
        ],
      ),
    );
  }
}

/// Two-line stat box ("Tasks Complete  8 / 15").
class WipStat extends StatelessWidget {
  const WipStat({super.key, required this.icon, required this.label, required this.value});

  final IconData icon;
  final String label;
  final String value;

  @override
  Widget build(BuildContext context) {
    return AppCard(
      padding: const EdgeInsets.all(12),
      child: Row(
        children: [
          Icon(icon, color: AppColors.primary, size: 24),
          const SizedBox(width: 10),
          Expanded(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Text(label, maxLines: 1, overflow: TextOverflow.ellipsis, style: AppText.caption),
                Text(
                  value,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: AppText.bodyStrong.copyWith(fontSize: 16),
                ),
              ],
            ),
          ),
        ],
      ),
    );
  }
}

/// Multi-line text box with a "n / max" counter.
class WipTextArea extends StatelessWidget {
  const WipTextArea({
    super.key,
    required this.controller,
    required this.max,
    this.hint,
    this.onChanged,
    this.errorText,
    this.minLines = 3,
  });

  final TextEditingController controller;
  final int max;
  final String? hint;
  final ValueChanged<String>? onChanged;
  final String? errorText;
  final int minLines;

  @override
  Widget build(BuildContext context) {
    return TextField(
      controller: controller,
      maxLength: max,
      minLines: minLines,
      maxLines: 6,
      onChanged: onChanged,
      decoration: InputDecoration(
        hintText: hint,
        errorText: errorText,
        counterText: '',
        counter: ValueListenableBuilder<TextEditingValue>(
          valueListenable: controller,
          builder: (_, v, _) => Text('${v.text.length} / $max', style: AppText.caption),
        ),
      ),
    );
  }
}

/// Section label above a field or group.
class WipLabel extends StatelessWidget {
  const WipLabel(this.text, {super.key, this.optional = false});

  final String text;
  final bool optional;

  @override
  Widget build(BuildContext context) => Padding(
    padding: const EdgeInsets.only(bottom: 6),
    child: Text.rich(
      TextSpan(
        text: text,
        style: AppText.bodyStrong,
        children: [if (optional) TextSpan(text: ' (optional)', style: AppText.secondary)],
      ),
    ),
  );
}

/// Bottom sheet with a title and a list of lines (history, genealogy details …).
Future<void> showWipSheet(
  BuildContext context, {
  required String title,
  String? subtitle,
  required List<Widget> children,
}) => showModalBottomSheet<void>(
  context: context,
  useRootNavigator: false,
  isScrollControlled: true,
  showDragHandle: true,
  builder: (sheet) => ConstrainedBox(
    constraints: BoxConstraints(maxHeight: MediaQuery.sizeOf(sheet).height * .7),
    child: SafeArea(
      child: SingleChildScrollView(
        padding: const EdgeInsets.fromLTRB(20, 0, 20, 16),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          mainAxisSize: MainAxisSize.min,
          children: [
            SheetTitle(title, subtitle: subtitle),
            ...children,
          ],
        ),
      ),
    ),
  ),
);

/// One timeline line: time, text.
class WipTimelineRow extends StatelessWidget {
  const WipTimelineRow({super.key, required this.time, required this.text, this.done = true});

  final String time;
  final String text;
  final bool done;

  @override
  Widget build(BuildContext context) => Padding(
    padding: const EdgeInsets.symmetric(vertical: 5),
    child: Row(
      children: [
        Icon(
          done ? Icons.check_circle_rounded : Icons.radio_button_unchecked,
          size: 18,
          color: done ? AppColors.green : AppColors.textMuted,
        ),
        const SizedBox(width: 8),
        Expanded(
          child: Text(text, maxLines: 2, overflow: TextOverflow.ellipsis, style: AppText.body.copyWith(fontSize: 13.5)),
        ),
        const SizedBox(width: 8),
        Text(time, style: AppText.caption),
      ],
    ),
  );
}

/// Activity entries of a job as timeline rows (newest first).
List<Widget> wipActivityRows(WipJob job, {int? limit}) {
  final entries = job.activity.reversed.take(limit ?? job.activity.length);
  return [for (final a in entries) WipTimelineRow(time: hhmm(a.at), text: a.text, done: a.done)];
}

/// "Carrier CAR-1" + a "Blink trolley" button in the style of the LED buttons of the sub asset panel (LED icon,
/// compact text button). Shown only in API mode for a job whose item sits on a carrier; the tap sends
/// POST /api/live-wip/carriers/{carrierId}/blink and tells the result in a SnackBar.
class WipCarrierRow extends ConsumerStatefulWidget {
  const WipCarrierRow(this.job, {super.key});

  final WipJob job;

  @override
  ConsumerState<WipCarrierRow> createState() => _WipCarrierRowState();
}

class _WipCarrierRowState extends ConsumerState<WipCarrierRow> {
  bool _busy = false;

  Future<void> _blink(String carrierId) async {
    setState(() => _busy = true);
    final text = await ref.read(wipProvider.notifier).blinkCarrier(carrierId);
    if (!mounted) return;
    setState(() => _busy = false);
    context.showSnack(text);
  }

  @override
  Widget build(BuildContext context) {
    final carrier = widget.job.carrierId;
    if (!wipApiMode || carrier == null || carrier.isEmpty) return const SizedBox.shrink();
    return Padding(
      padding: const EdgeInsets.only(top: 8),
      child: Row(
        children: [
          Icon(Icons.shopping_cart_outlined, size: 20, color: AppColors.primary),
          const SizedBox(width: 8),
          Expanded(
            child: Text('Carrier $carrier', maxLines: 1, overflow: TextOverflow.ellipsis, style: AppText.bodyStrong),
          ),
          Tooltip(
            message: "Blink the trolley's tracker LED",
            child: TextButton.icon(
              key: const ValueKey('wip-blink-trolley'),
              style: TextButton.styleFrom(
                visualDensity: VisualDensity.compact,
                padding: const EdgeInsets.symmetric(horizontal: 6),
                minimumSize: const Size(0, 34),
                tapTargetSize: MaterialTapTargetSize.shrinkWrap,
              ),
              onPressed: _busy ? null : () => _blink(carrier),
              icon: const Icon(Icons.wb_twilight_rounded, size: 15),
              label: const Text('Blink trolley', style: TextStyle(fontSize: 12)),
            ),
          ),
        ],
      ),
    );
  }
}
