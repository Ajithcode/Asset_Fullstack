import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import 'package:asset360_mobile/app/theme/app_colors.dart';
import 'package:asset360_mobile/app/theme/app_text.dart';
import 'package:asset360_mobile/core/widgets/widgets.dart';
import 'package:asset360_mobile/data/api/api_config.dart' show wipApiMode;
import 'package:asset360_mobile/data/api/api_exception.dart';
import 'package:asset360_mobile/features/wip/data/wip_state.dart';
import 'package:asset360_mobile/features/wip/models/wip_models.dart';
import 'package:asset360_mobile/features/wip/widgets/wip_scan.dart';
import 'package:asset360_mobile/features/wip/widgets/wip_widgets.dart';

/// 11. Traceability: genealogy of an asset's job.
class WipTraceScreen extends ConsumerStatefulWidget {
  const WipTraceScreen({super.key, this.jobId, this.query});

  final String? jobId;
  final String? query;

  @override
  ConsumerState<WipTraceScreen> createState() => _WipTraceScreenState();
}

class _WipTraceScreenState extends ConsumerState<WipTraceScreen> {
  late final _q = TextEditingController(text: widget.query ?? '');
  String? _jobId;
  String? _miss;

  /// The item identifier typed / scanned (API mode: GET /api/traceability/items/{identifier}).
  String? _identifier;

  @override
  void initState() {
    super.initState();
    _jobId = widget.jobId;
    if (_jobId == null && (widget.query ?? '').isNotEmpty) {
      WidgetsBinding.instance.addPostFrameCallback((_) => _search(widget.query!));
    }
  }

  @override
  void dispose() {
    _q.dispose();
    super.dispose();
  }

  Future<void> _search(String text) async {
    final j = await ref.read(wipProvider.notifier).resolve(text, fuzzy: true);
    if (!mounted) return;
    setState(() {
      _miss = j == null && text.trim().isNotEmpty ? text.trim() : null;
      if (j != null) {
        _jobId = j.id;
        _identifier = text.trim();
      }
    });
  }

  @override
  Widget build(BuildContext context) {
    final data = ref.watch(wipProvider);
    final operator = ref.watch(wipOperatorProvider);
    final job = (_jobId == null ? null : data.job(_jobId!)) ?? data.currentAssignment;
    return WipPage(
      title: 'Traceability',
      subtitle: 'Genealogy of the asset',
      children: [
        TextField(
          key: const ValueKey('wip-trace-search'),
          controller: _q,
          textInputAction: TextInputAction.search,
          onSubmitted: _search,
          decoration: InputDecoration(
            hintText: 'Scan or search serial / asset',
            prefixIcon: IconButton(
              tooltip: 'Search',
              icon: const Icon(Icons.search_rounded),
              onPressed: () => _search(_q.text),
            ),
            suffixIcon: ScanSuffix(
              tooltip: 'Scan',
              onTap: () async {
                final code = await wipScan(
                  context,
                  title: 'Scan serial or asset',
                  suggestions: const ['MLB-00842', 'AR000001'],
                );
                if (code != null) {
                  _q.text = code;
                  _search(code);
                }
              },
            ),
          ),
        ),
        if (_miss != null) ...[
          const SizedBox(height: 10),
          WipBanner('Nothing found for "$_miss".', icon: Icons.search_off_rounded, tone: ChipTone.amber),
        ],
        const SizedBox(height: 12),
        if (job == null)
          const EmptyState(
            icon: Icons.account_tree_outlined,
            title: 'No asset selected',
            message: 'Search a serial or asset above.',
          )
        else ...[
          AppCard(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                WipJobHeader(job),
                const SizedBox(height: 6),
                Text('Tag ${job.tag}', style: AppText.caption),
                WipCarrierRow(job),
              ],
            ),
          ),
          const SizedBox(height: 12),
          if (wipApiMode)
            _ApiTrace(key: ValueKey('wip-trace-${job.id}-$_identifier'), jobId: job.id, identifier: _identifier)
          else ...[
            SectionCard(
              title: 'Genealogy (key links)',
              child: Column(
                children: [
                  for (final s in job.subAssets)
                    _Link(
                      icon: Icons.memory_rounded,
                      title: s.installed ? '${s.name}: ${s.serial}' : '${s.name}: not installed',
                      subtitle: '${s.code} • ${s.revision}',
                      onTap: () => showWipSheet(
                        context,
                        title: s.name,
                        subtitle: '${s.code} • ${s.revision}',
                        children: [
                          Text(
                            s.installed
                                ? 'Serial ${s.serial} × ${s.quantity}\nInstalled ${(s.installedAt == null ? '' : hhmm(s.installedAt!))} on ${job.assetName}'
                                : 'Expected${s.required ? '' : ' (optional)'} – not installed yet.',
                            style: AppText.body,
                          ),
                        ],
                      ),
                    ),
                  _Link(
                    icon: Icons.person_outline_rounded,
                    title: 'Operator: $operator',
                    subtitle: 'Qualified • ${data.line}',
                    onTap: () => showWipSheet(
                      context,
                      title: operator,
                      subtitle: 'Operator',
                      children: [
                        Text('Shift ${data.shiftStart} – ${data.shiftEnd}, ${data.line}.', style: AppText.body),
                      ],
                    ),
                  ),
                  _Link(
                    icon: Icons.handyman_outlined,
                    title: 'Tool: ${job.toolId}',
                    subtitle: '${job.toolName} • Cal. ${job.toolCalibration}',
                    onTap: () => showWipSheet(
                      context,
                      title: job.toolId,
                      subtitle: job.toolName,
                      children: [
                        Text(
                          'Calibrated ${job.toolCalibration}. ${job.toolOnline ? 'Online' : 'Offline'}.',
                          style: AppText.body,
                        ),
                      ],
                    ),
                  ),
                  _Link(
                    icon: Icons.fact_check_outlined,
                    title: 'Inspection: ${job.inspectionId}',
                    subtitle: job.operation,
                    trailing: StatusChip(
                      job.qcSubmitted ? 'Submitted' : 'Pending',
                      tone: job.qcSubmitted ? ChipTone.green : ChipTone.amber,
                    ),
                    onTap: () => showWipSheet(
                      context,
                      title: job.inspectionId,
                      subtitle: job.operation,
                      children: [
                        Text(
                          job.qcSubmitted
                              ? 'Quality check submitted for review.${job.qcFailed ? ' Some answers need attention.' : ''}'
                              : 'Waiting for the quality check.',
                          style: AppText.body,
                        ),
                      ],
                    ),
                  ),
                  _Link(
                    icon: Icons.place_outlined,
                    title: 'Zone visits (${job.zoneVisits.length})',
                    subtitle: job.zoneVisits.isEmpty ? 'None yet' : job.zoneVisits.map((v) => v.zone).join(' → '),
                    onTap: () => showWipSheet(
                      context,
                      title: 'Zone visits',
                      subtitle: job.assetName,
                      children: [for (final v in job.zoneVisits) WipTimelineRow(time: hhmm(v.at), text: v.zone)],
                    ),
                  ),
                ],
              ),
            ),
            const SizedBox(height: 12),
            Row(
              children: [
                Expanded(
                  child: OutlinedButton(
                    onPressed: () {
                      final parts = job.subAssets.where((s) => s.installed);
                      showWipSheet(
                        context,
                        title: 'Component history',
                        subtitle: job.assetName,
                        children: [
                          if (parts.isEmpty) Text('No components installed yet.', style: AppText.secondary),
                          for (final s in parts)
                            WipTimelineRow(
                              time: (s.installedAt == null ? '' : hhmm(s.installedAt!)),
                              text: '${s.name} ${s.serial} installed',
                            ),
                        ],
                      );
                    },
                    child: const FittedBox(fit: BoxFit.scaleDown, child: Text('Component history')),
                  ),
                ),
                const SizedBox(width: 10),
                Expanded(
                  child: OutlinedButton(
                    onPressed: () => showWipSheet(
                      context,
                      title: 'Process history',
                      subtitle: job.assetName,
                      children: wipActivityRows(job),
                    ),
                    child: const FittedBox(fit: BoxFit.scaleDown, child: Text('Process history')),
                  ),
                ),
              ],
            ),
          ],
        ],
      ],
    );
  }
}

class _Link extends StatelessWidget {
  const _Link({required this.icon, required this.title, required this.subtitle, required this.onTap, this.trailing});

  final IconData icon;
  final String title;
  final String subtitle;
  final VoidCallback onTap;
  final Widget? trailing;

  @override
  Widget build(BuildContext context) => InkWell(
    onTap: onTap,
    child: Padding(
      padding: const EdgeInsets.symmetric(vertical: 8),
      child: Row(
        children: [
          Icon(icon, color: AppColors.primary, size: 22),
          const SizedBox(width: 10),
          Expanded(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Text(title, maxLines: 1, overflow: TextOverflow.ellipsis, style: AppText.bodyStrong),
                Text(subtitle, maxLines: 1, overflow: TextOverflow.ellipsis, style: AppText.caption),
              ],
            ),
          ),
          if (trailing != null) ...[const SizedBox(width: 6), trailing!],
          Icon(Icons.chevron_right_rounded, color: AppColors.textMuted),
        ],
      ),
    ),
  );
}

/// API mode: the genealogy of the job / item as the service has it (GET /api/traceability/jobs/{id} and
/// /items/{identifier}): inputs, stages, output, serials, location / process / material / quality events, carriers.
class _ApiTrace extends ConsumerStatefulWidget {
  const _ApiTrace({super.key, required this.jobId, this.identifier});

  final String jobId;
  final String? identifier;

  @override
  ConsumerState<_ApiTrace> createState() => _ApiTraceState();
}

class _ApiTraceState extends ConsumerState<_ApiTrace> {
  List<WipTraceSection>? _sections;
  String? _error;

  @override
  void initState() {
    super.initState();
    _load();
  }

  Future<void> _load() async {
    setState(() {
      _sections = null;
      _error = null;
    });
    try {
      final s = await ref.read(wipProvider.notifier).trace(widget.jobId, identifier: widget.identifier);
      if (mounted) setState(() => _sections = s);
    } catch (e) {
      if (mounted) setState(() => _error = ApiException.from(e).message);
    }
  }

  @override
  Widget build(BuildContext context) {
    if (_error != null) {
      return Column(
        children: [
          WipBanner(_error!, icon: Icons.error_outline_rounded, tone: ChipTone.amber),
          TextButton(key: const ValueKey('wip-trace-retry'), onPressed: _load, child: const Text('Retry')),
        ],
      );
    }
    final sections = _sections;
    if (sections == null) {
      return const Padding(
        padding: EdgeInsets.all(24),
        child: Center(child: CircularProgressIndicator(key: ValueKey('wip-trace-loading'))),
      );
    }
    if (sections.isEmpty) {
      return const EmptyState(
        icon: Icons.account_tree_outlined,
        title: 'No traceability yet',
        message: 'The service has no history for this job.',
      );
    }
    return Column(
      children: [
        for (final sec in sections) ...[
          SectionCard(
            title: sec.title,
            child: Column(
              children: [
                for (final r in sec.rows)
                  Padding(
                    padding: const EdgeInsets.symmetric(vertical: 5),
                    child: Row(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Expanded(
                          child: Column(
                            crossAxisAlignment: CrossAxisAlignment.start,
                            children: [
                              Text(r.title, maxLines: 2, overflow: TextOverflow.ellipsis, style: AppText.bodyStrong),
                              if (r.subtitle.isNotEmpty) Text(r.subtitle, style: AppText.caption),
                            ],
                          ),
                        ),
                        if (r.at != null) Text(hhmm(r.at!), style: AppText.caption),
                      ],
                    ),
                  ),
              ],
            ),
          ),
          const SizedBox(height: 12),
        ],
      ],
    );
  }
}
