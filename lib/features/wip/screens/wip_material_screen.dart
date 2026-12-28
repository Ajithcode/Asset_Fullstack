import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import 'package:asset360_mobile/app/router/routes.dart';
import 'package:asset360_mobile/app/theme/app_colors.dart';
import 'package:asset360_mobile/app/theme/app_text.dart';
import 'package:asset360_mobile/core/widgets/widgets.dart';
import 'package:asset360_mobile/data/api/api_config.dart';
import 'package:asset360_mobile/features/wip/data/wip_materials.dart';
import 'package:asset360_mobile/features/wip/data/wip_state.dart';
import 'package:asset360_mobile/features/wip/models/wip_models.dart';
import 'package:asset360_mobile/features/wip/screens/wip_execute_screen.dart';
import 'package:asset360_mobile/features/wip/widgets/wip_material_requests.dart';
import 'package:asset360_mobile/features/wip/widgets/wip_scan.dart';
import 'package:asset360_mobile/features/wip/widgets/wip_widgets.dart';

/// 7. Material Verification: scan / type the component serial, confirm it as a sub asset of the job's asset.
class WipMaterialScreen extends ConsumerStatefulWidget {
  const WipMaterialScreen({super.key, required this.jobId});

  final String jobId;

  @override
  ConsumerState<WipMaterialScreen> createState() => _WipMaterialScreenState();
}

class _WipMaterialScreenState extends ConsumerState<WipMaterialScreen> {
  final _serial = TextEditingController();
  int _part = 0;
  int _qty = 1;

  @override
  void initState() {
    super.initState();
    WidgetsBinding.instance.addPostFrameCallback((_) => _loadRequests());
  }

  Future<void> _loadRequests() async {
    if (!mounted) return;
    final error = await ref.read(materialRequestsProvider.notifier).load(widget.jobId);
    if (error != null && mounted) context.showSnack(error);
  }

  @override
  void dispose() {
    _serial.dispose();
    super.dispose();
  }

  Future<void> _scan(WipData data, WipSubAsset part) async {
    final code = await wipScan(context, title: 'Scan Component', suggestions: data.stock[part.code] ?? const []);
    if (code != null) setState(() => _serial.text = code);
  }

  @override
  Widget build(BuildContext context) {
    return WipJobScope(
      jobId: widget.jobId,
      builder: (context, ref, job) {
        if (!job.stageStarted) return WipNotStarted(job: job);
        final data = ref.watch(wipProvider);
        if (job.subAssets.isEmpty) {
          return AppScaffold(
            body: RefreshIndicator(
              onRefresh: _loadRequests,
              child: ListView(
                physics: const AlwaysScrollableScrollPhysics(),
                padding: context.pagePadding,
                children: [
                  EmptyState(
                    icon: Icons.inventory_2_outlined,
                    title: 'No expected parts',
                    message: 'The server lists no material for job ${job.id}.',
                    actionLabel: 'Refresh',
                    onAction: () => ref.read(wipProvider.notifier).loadDetail(job.id, force: true),
                  ),
                  WipMaterialRequests(job.id),
                ],
              ),
            ),
          );
        }
        final part = job.subAssets[_part.clamp(0, job.subAssets.length - 1)];
        final match = matchSerial(data, part, _serial.text);
        final ok = match == SerialMatch.matched && !part.installed;
        final wrong = match == SerialMatch.mismatch || match == SerialMatch.alreadyInstalled;
        // Short / missing: demo = no unused serial in stock, API = not enough issued to the job.
        final short = wipApiMode ? part.short : (data.stock[part.code] ?? const []).every(data.usedSerials.contains);
        return AppScaffold(
          bottomActions: FilledButton.icon(
            key: const ValueKey('wip-confirm-install'),
            onPressed: ok ? () => _confirm(job, part) : null,
            icon: const Icon(Icons.check_rounded),
            label: const Text('Confirm Installation'),
          ),
          body: RefreshIndicator(
            onRefresh: _loadRequests,
            child: ListView(
              physics: const AlwaysScrollableScrollPhysics(),
              padding: context.pagePadding,
              children: [
                PageTitle(title: 'Material Verification', subtitle: '${job.assetName} • ${job.id}'),
                const SizedBox(height: 14),
                FilledButton.icon(
                  onPressed: () => _scan(data, part),
                  icon: const Icon(Icons.qr_code_scanner_rounded),
                  label: const Text('Scan Component'),
                ),
                const SizedBox(height: 12),
                Wrap(
                  spacing: 8,
                  runSpacing: 4,
                  children: [
                    for (final (i, s) in job.subAssets.indexed)
                      ChoiceChip(
                        key: ValueKey('wip-part-${s.code}'),
                        label: Text(s.installed ? '${s.name} ✓' : s.name),
                        selected: i == _part,
                        onSelected: (_) => setState(() {
                          _part = i;
                          _serial.clear();
                        }),
                      ),
                  ],
                ),
                const SizedBox(height: 10),
                SectionCard(
                  title: 'Expected component',
                  child: Row(
                    children: [
                      Icon(Icons.memory_rounded, color: AppColors.primary),
                      const SizedBox(width: 10),
                      Expanded(
                        child: Column(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: [
                            Text(part.name, maxLines: 1, overflow: TextOverflow.ellipsis, style: AppText.bodyStrong),
                            Text(
                              '${part.code} • ${part.revision}${part.required ? '' : ' • optional'}',
                              maxLines: 1,
                              overflow: TextOverflow.ellipsis,
                              style: AppText.secondary,
                            ),
                          ],
                        ),
                      ),
                      if (part.installed) const StatusChip('Installed', tone: ChipTone.green),
                    ],
                  ),
                ),
                const SizedBox(height: 12),
                const WipLabel('Scanned serial'),
                TextField(
                  key: const ValueKey('wip-serial-field'),
                  controller: _serial,
                  onChanged: (_) => setState(() {}),
                  decoration: InputDecoration(
                    hintText: 'Scan or type the serial',
                    prefixIcon: const Icon(Icons.pin_outlined),
                    suffixIcon: ScanSuffix(onTap: () => _scan(data, part), tooltip: 'Scan serial'),
                  ),
                ),
                const SizedBox(height: 8),
                Wrap(
                  spacing: 8,
                  runSpacing: 6,
                  children: [
                    if (match == SerialMatch.matched) ...[
                      const StatusChip('Part matched', tone: ChipTone.green, icon: Icons.check_circle_rounded),
                      const StatusChip('Available for use', tone: ChipTone.green, icon: Icons.check_circle_rounded),
                    ],
                    if (match == SerialMatch.mismatch)
                      const StatusChip('Mismatch', tone: ChipTone.red, icon: Icons.cancel_rounded),
                    if (match == SerialMatch.alreadyInstalled)
                      const StatusChip('Mismatch – already used', tone: ChipTone.red, icon: Icons.cancel_rounded),
                  ],
                ),
                if (match == SerialMatch.mismatch || match == SerialMatch.alreadyInstalled)
                  Padding(
                    padding: const EdgeInsets.only(top: 6),
                    child: Text(
                      'Expected ${part.name} (${part.code}). Scan the right part.',
                      style: AppText.caption.copyWith(color: AppColors.red),
                    ),
                  ),
                if (match == SerialMatch.empty && (data.stock[part.code] ?? const []).isNotEmpty)
                  Align(
                    alignment: Alignment.centerLeft,
                    child: TextButton(
                      key: const ValueKey('wip-use-demo-serial'),
                      onPressed: () => setState(
                        () => _serial.text = data.stock[part.code]!.firstWhere(
                          (s) => !data.usedSerials.contains(s),
                          orElse: () => data.stock[part.code]!.first,
                        ),
                      ),
                      child: Text('Use demo serial', style: AppText.link),
                    ),
                  ),
                if ((wrong || short) && !part.installed)
                  Padding(
                    padding: const EdgeInsets.only(top: 8),
                    child: OutlinedButton.icon(
                      key: const ValueKey('wip-request-material'),
                      onPressed: () => requestMaterial(context, ref, job, part, _qty),
                      icon: const Icon(Icons.add_shopping_cart_rounded),
                      label: const Text('Request material'),
                    ),
                  ),
                const SizedBox(height: 10),
                const WipLabel('Quantity'),
                Row(
                  children: [
                    IconButton.outlined(
                      onPressed: _qty > 1 ? () => setState(() => _qty--) : null,
                      icon: const Icon(Icons.remove_rounded),
                      tooltip: 'Less',
                    ),
                    Padding(
                      padding: const EdgeInsets.symmetric(horizontal: 16),
                      child: Text('$_qty', style: AppText.sectionTitle),
                    ),
                    IconButton.outlined(
                      onPressed: () => setState(() => _qty++),
                      icon: const Icon(Icons.add_rounded),
                      tooltip: 'More',
                    ),
                    const SizedBox(width: 10),
                    Text('Unit', style: AppText.secondary),
                  ],
                ),
                const SizedBox(height: 8),
                ListTile(
                  contentPadding: EdgeInsets.zero,
                  leading: Icon(Icons.history_rounded, color: AppColors.primary),
                  title: Text('Material history', style: AppText.link),
                  trailing: Icon(Icons.chevron_right_rounded, color: AppColors.textMuted),
                  onTap: () => _history(context, job),
                ),
                const SizedBox(height: 8),
                WipMaterialRequests(job.id),
              ],
            ),
          ),
        );
      },
    );
  }

  void _confirm(WipJob job, WipSubAsset part) {
    final serial = _serial.text.trim();
    ref.read(wipProvider.notifier).confirmInstall(job.id, part.code, serial, _qty);
    final after = ref.read(wipJobProvider(job.id))!;
    _serial.clear();
    setState(() => _qty = 1);
    context.demoSnack('${part.name} ($serial) installed on ${job.assetName}');
    if (job.taskOf(WipTaskKind.material)?.done == false && after.taskOf(WipTaskKind.material)!.done) {
      context.push(after.nextTask == null ? Routes.wipOpsProgress(job.id) : wipResumeRoute(after));
    }
  }

  void _history(BuildContext context, WipJob job) {
    final installed = job.subAssets.where((s) => s.installed).toList();
    showWipSheet(
      context,
      title: 'Material history',
      subtitle: job.assetName,
      children: [
        if (installed.isEmpty) Text('Nothing installed yet.', style: AppText.secondary),
        for (final s in installed)
          WipTimelineRow(
            time: s.installedAt == null ? '' : hhmm(s.installedAt!),
            text: '${s.name} ${s.serial} × ${s.quantity}',
          ),
      ],
    );
  }
}
