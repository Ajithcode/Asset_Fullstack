import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import 'package:asset360_mobile/app/router/routes.dart';
import 'package:asset360_mobile/app/theme/app_colors.dart';
import 'package:asset360_mobile/app/theme/app_text.dart';
import 'package:asset360_mobile/core/scanning/scan_dispatch.dart';
import 'package:asset360_mobile/core/widgets/widgets.dart';
import 'package:asset360_mobile/data/api/api_config.dart';
import 'package:asset360_mobile/features/wip/data/wip_state.dart';
import 'package:asset360_mobile/features/wip/models/wip_models.dart';
import 'package:asset360_mobile/features/wip/widgets/wip_scan.dart';
import 'package:asset360_mobile/features/wip/widgets/wip_widgets.dart';

/// 3. Scan Asset. Camera / QR / barcode through the shared scanner, Zebra DataWedge / keyboard-wedge scans and
/// NFC through [ScanTargetScope], or type the ID.
class WipScanScreen extends ConsumerStatefulWidget {
  const WipScanScreen({super.key});

  @override
  ConsumerState<WipScanScreen> createState() => _WipScanScreenState();
}

class _WipScanScreenState extends ConsumerState<WipScanScreen> {
  String? _code;
  WipJob? _job;
  late final ScanTarget _target = ScanTarget(
    accepts: ScanTarget.all,
    debugLabel: 'wip-scan',
    onScan: (r) => _lookup(r.event.value),
  );

  Future<void> _lookup(String code) async {
    if (!mounted) return;
    // Demo: the loaded jobs. API mode: also GET /api/wip-items/resolve, then POST .../scan places the item.
    final notifier = ref.read(wipProvider.notifier);
    final job = await notifier.resolve(code);
    if (!mounted) return;
    setState(() {
      _code = code.trim();
      _job = job;
    });
    if (job != null && wipApiMode) {
      final warnings = await notifier.scanItem(job.id, code);
      if (mounted && warnings.isNotEmpty) context.showSnack(warnings.join('\n'));
    }
  }

  Future<void> _camera() async {
    final code = await wipScan(
      context,
      title: 'Scan Asset',
      suggestions: ['AR000001', 'c30000a3f570', 'JOB-00439', 'AR000003'],
    );
    if (code != null) _lookup(code);
  }

  Future<void> _nfc() async {
    final e = await readNfcWithSheet(context, ref);
    if (e != null) _lookup(e.value);
  }

  Future<void> _manual() async {
    final code = await wipEnterManually(context, title: 'Enter ID manually', hint: 'Asset code, tag or job ID');
    if (code != null && code.isNotEmpty) _lookup(code);
  }

  @override
  Widget build(BuildContext context) {
    final job = _job;
    return ScanTargetScope(
      target: _target,
      child: WipPage(
        title: 'Scan Asset',
        subtitle: 'Scan the asset tag to open its job',
        children: [
          GestureDetector(
            onTap: _camera,
            child: Semantics(
              button: true,
              label: 'Open camera scanner',
              child: Container(
                height: 190,
                decoration: BoxDecoration(color: const Color(0xFF16122E), borderRadius: BorderRadius.circular(16)),
                child: CustomPaint(
                  painter: _ViewfinderPainter(),
                  child: const Center(
                    child: Text(
                      'Scan barcode / QR',
                      style: TextStyle(color: Colors.white, fontWeight: FontWeight.w600),
                    ),
                  ),
                ),
              ),
            ),
          ),
          const SizedBox(height: 12),
          FilledButton.icon(
            onPressed: _camera,
            icon: const Icon(Icons.qr_code_scanner_rounded),
            label: const Text('Scan barcode / QR'),
          ),
          const SizedBox(height: 10),
          Row(
            children: [
              Expanded(
                child: OutlinedButton.icon(
                  onPressed: _nfc,
                  icon: const Icon(Icons.nfc_rounded, size: 18),
                  label: const Text('NFC tag'),
                ),
              ),
              const SizedBox(width: 10),
              Expanded(
                child: OutlinedButton.icon(
                  onPressed: _manual,
                  icon: const Icon(Icons.edit_outlined, size: 18),
                  label: const FittedBox(fit: BoxFit.scaleDown, child: Text('Enter ID manually')),
                ),
              ),
            ],
          ),
          const SizedBox(height: 16),
          if (_code != null && job != null)
            AppCard(
              key: const ValueKey('wip-scan-found'),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Row(
                    children: [
                      const Icon(Icons.check_circle_rounded, color: AppColors.green),
                      const SizedBox(width: 8),
                      Text('Asset identified', style: AppText.bodyStrong.copyWith(color: AppColors.green)),
                    ],
                  ),
                  const SizedBox(height: 10),
                  WipJobHeader(job),
                  const SizedBox(height: 6),
                  Text(
                    'Station: ${job.zone} • ${job.operation}',
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: AppText.secondary,
                  ),
                  const SizedBox(height: 12),
                  FilledButton.icon(
                    onPressed: () => context.push(Routes.wipOpsJob(job.id)),
                    icon: const Icon(Icons.arrow_forward_rounded, size: 18),
                    label: const Text('Open Job'),
                  ),
                ],
              ),
            )
          else if (_code != null)
            AppCard(
              key: const ValueKey('wip-scan-none'),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Row(
                    children: [
                      const Icon(Icons.info_outline_rounded, color: AppColors.amber),
                      const SizedBox(width: 8),
                      Expanded(child: Text('No job for this asset', style: AppText.bodyStrong)),
                    ],
                  ),
                  const SizedBox(height: 6),
                  Text(
                    '"$_code" is not on your job list. Check the tag, or ask your supervisor to assign a job.',
                    style: AppText.secondary,
                  ),
                  const SizedBox(height: 10),
                  OutlinedButton(onPressed: _camera, child: const Text('Scan again')),
                ],
              ),
            ),
        ],
      ),
    );
  }
}

class _ViewfinderPainter extends CustomPainter {
  @override
  void paint(Canvas canvas, Size size) {
    final p = Paint()
      ..color = Colors.white
      ..style = PaintingStyle.stroke
      ..strokeWidth = 3
      ..strokeCap = StrokeCap.round;
    final r = Rect.fromCenter(center: size.center(Offset.zero), width: size.width * .7, height: size.height * .62);
    const l = 22.0;
    for (final (c, dx, dy) in [
      (r.topLeft, 1.0, 1.0),
      (r.topRight, -1.0, 1.0),
      (r.bottomLeft, 1.0, -1.0),
      (r.bottomRight, -1.0, -1.0),
    ]) {
      canvas.drawLine(c, c + Offset(dx * l, 0), p);
      canvas.drawLine(c, c + Offset(0, dy * l), p);
    }
    canvas.drawLine(
      Offset(r.left + 8, r.center.dy),
      Offset(r.right - 8, r.center.dy),
      Paint()
        ..color = const Color(0xFF3DDC84)
        ..strokeWidth = 2,
    );
  }

  @override
  bool shouldRepaint(covariant CustomPainter old) => false;
}
