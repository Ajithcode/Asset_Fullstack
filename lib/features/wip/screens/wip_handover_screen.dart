import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import 'package:asset360_mobile/app/theme/app_colors.dart';
import 'package:asset360_mobile/app/theme/app_text.dart';
import 'package:asset360_mobile/core/widgets/widgets.dart';
import 'package:asset360_mobile/features/wip/data/wip_repository.dart';
import 'package:asset360_mobile/features/wip/data/wip_state.dart';
import 'package:asset360_mobile/features/wip/widgets/wip_scan.dart';
import 'package:asset360_mobile/features/wip/widgets/wip_widgets.dart';

/// 12. Handover & Sync.
class WipHandoverScreen extends ConsumerStatefulWidget {
  const WipHandoverScreen({super.key, required this.jobId});

  final String jobId;

  @override
  ConsumerState<WipHandoverScreen> createState() => _WipHandoverScreenState();
}

class _WipHandoverScreenState extends ConsumerState<WipHandoverScreen> {
  final _dest = TextEditingController();
  String? _error;

  @override
  void dispose() {
    _dest.dispose();
    super.dispose();
  }

  Future<void> _scan() async {
    final code = await wipScan(context, title: 'Scan destination', suggestions: DemoWipRepository.zones);
    if (code == null) return;
    setState(() {
      _dest.text = code;
      _error = null;
    });
  }

  @override
  Widget build(BuildContext context) {
    return WipJobScope(
      jobId: widget.jobId,
      builder: (context, ref, job) {
        final data = ref.watch(wipProvider);
        final received = job.receiptReceived;
        return AppScaffold(
          bottomActions: FilledButton.icon(
            key: const ValueKey('wip-confirm-handover'),
            onPressed: received
                ? null
                : () {
                    final err = ref.read(wipProvider.notifier).confirmHandover(job.id, _dest.text);
                    if (err != null) {
                      setState(() => _error = err);
                      context.showSnack(err);
                      return;
                    }
                    context.demoSnack('Handover confirmed');
                  },
            icon: const Icon(Icons.check_rounded),
            label: Text(received ? 'Handed over' : 'Confirm Handover'),
          ),
          body: ListView(
            padding: context.pagePadding,
            children: [
              PageTitle(title: 'Handover & Sync', subtitle: '${job.assetName} • ${job.id}'),
              const SizedBox(height: 14),
              AppCard(child: WipJobHeader(job, showStage: true)),
              const SizedBox(height: 12),
              SectionCard(
                title: 'Handover details',
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Row(
                      children: [
                        Icon(Icons.place_outlined, color: AppColors.primary),
                        const SizedBox(width: 10),
                        Expanded(
                          child: Column(
                            crossAxisAlignment: CrossAxisAlignment.start,
                            children: [
                              Text('Destination', style: AppText.caption),
                              Text(
                                job.destination,
                                maxLines: 2,
                                overflow: TextOverflow.ellipsis,
                                style: AppText.bodyStrong,
                              ),
                            ],
                          ),
                        ),
                      ],
                    ),
                    const SizedBox(height: 12),
                    const WipLabel('Scan destination'),
                    TextField(
                      key: const ValueKey('wip-dest-field'),
                      controller: _dest,
                      enabled: !received,
                      onChanged: (_) => setState(() => _error = null),
                      decoration: InputDecoration(
                        hintText: 'Scan location / bay (e.g. ${job.destinationZone})',
                        errorText: _error,
                        errorMaxLines: 2,
                        suffixIcon: ScanSuffix(onTap: _scan, tooltip: 'Scan destination'),
                      ),
                    ),
                    const SizedBox(height: 8),
                    Wrap(
                      spacing: 8,
                      children: [
                        for (final z in DemoWipRepository.zones)
                          ActionChip(
                            key: ValueKey('wip-zone-$z'),
                            label: Text(z),
                            onPressed: received
                                ? null
                                : () => setState(() {
                                    _dest.text = z;
                                    _error = null;
                                  }),
                          ),
                      ],
                    ),
                    const SizedBox(height: 12),
                    Row(
                      children: [
                        Icon(Icons.receipt_long_outlined, color: AppColors.textSecondary, size: 20),
                        const SizedBox(width: 10),
                        Expanded(child: Text('Receipt', style: AppText.body)),
                        StatusChip(received ? 'Received' : 'Pending', tone: received ? ChipTone.green : ChipTone.amber),
                      ],
                    ),
                  ],
                ),
              ),
              const SizedBox(height: 12),
              SectionCard(
                title: 'Sync status',
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Row(
                      children: [
                        const Icon(Icons.cloud_done_outlined, color: AppColors.green),
                        const SizedBox(width: 10),
                        Expanded(
                          child: Text(
                            'Online · last synced ${data.lastSynced == null ? '–' : hhmm(data.lastSynced!)} · 0 queued',
                            style: AppText.bodyStrong,
                          ),
                        ),
                      ],
                    ),
                    Align(
                      alignment: Alignment.centerLeft,
                      child: TextButton(
                        key: const ValueKey('wip-sync-now'),
                        onPressed: () {
                          ref.read(wipProvider.notifier).syncNow();
                          context.demoSnack('Synced');
                        },
                        child: Text('Sync now', style: AppText.link),
                      ),
                    ),
                  ],
                ),
              ),
              if (received) ...[
                const SizedBox(height: 12),
                const WipBanner(
                  'Stock receipt confirmed by inventory system (demo).',
                  icon: Icons.check_circle_outline_rounded,
                  tone: ChipTone.green,
                ),
              ],
            ],
          ),
        );
      },
    );
  }
}
