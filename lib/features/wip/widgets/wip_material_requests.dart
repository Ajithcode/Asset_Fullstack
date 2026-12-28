import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import 'package:asset360_mobile/app/theme/app_text.dart';
import 'package:asset360_mobile/core/demo_clock.dart';
import 'package:asset360_mobile/core/widgets/widgets.dart';
import 'package:asset360_mobile/data/api/api_config.dart';
import 'package:asset360_mobile/features/wip/data/wip_materials.dart';
import 'package:asset360_mobile/features/wip/data/wip_state.dart';
import 'package:asset360_mobile/features/wip/models/wip_models.dart';
import 'package:asset360_mobile/features/wip/widgets/wip_widgets.dart';

String _qty(double q) => q == q.roundToDouble() ? '${q.round()}' : '$q';

/// "Material requests" card of a job.
class WipMaterialRequests extends ConsumerWidget {
  const WipMaterialRequests(this.jobId, {super.key});

  final String jobId;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final rows = ref.watch(materialRequestsProvider.select((s) => s[jobId])) ?? const <WipMaterialRequest>[];
    return SectionCard(
      title: 'Material requests',
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          if (rows.isEmpty) Text('No material requests for this job.', style: AppText.secondary),
          for (final r in rows)
            ListTile(
              contentPadding: EdgeInsets.zero,
              dense: true,
              title: Text(r.itemName ?? r.itemCode, maxLines: 1, overflow: TextOverflow.ellipsis),
              subtitle: Text(
                [
                  r.number,
                  'Qty ${_qty(r.quantity)}${r.uom == null ? '' : ' ${r.uom}'}',
                  if (r.requiredBy != null) 'by ${DemoClock.formatDate(r.requiredBy!)}',
                ].join(' • '),
              ),
              trailing: StatusChip(r.status.label, tone: r.status.tone),
              onTap: () => context.showSnack('${r.number}: ${r.status.label}, quantity ${_qty(r.quantity)}'),
            ),
        ],
      ),
    );
  }
}

/// "Request material" for [part]: the small form, which sends the request (demo: kept in memory) and closes only
/// when that worked.
Future<void> requestMaterial(BuildContext context, WidgetRef ref, WipJob job, WipSubAsset part, int quantity) async {
  final expected = MaterialItem(code: part.code, label: '${part.code} – ${part.name}');
  var items = <MaterialItem>[];
  if (wipApiMode) {
    try {
      items = await ref.read(materialRequestApiProvider).items();
    } catch (e) {
      // The form still opens with the expected part.
      if (context.mounted) context.showSnack(materialError(e));
    }
  } else {
    items = [for (final s in job.subAssets) MaterialItem(code: s.code, label: '${s.code} – ${s.name}')];
  }
  if (!context.mounted) return;
  final match = items.where((i) => i.code.toUpperCase() == part.code.toUpperCase()).firstOrNull;
  final requests = ref.read(materialRequestsProvider.notifier);
  final requestedBy = ref.read(wipOperatorProvider);
  var open = true;
  Future<String?> send(MaterialRequestDraft draft) async {
    final error = await requests.create(job, draft, requestedBy: requestedBy);
    if (context.mounted) {
      if (error == null) {
        context.demoSnack('Material requested: ${draft.item.code} × ${_qty(draft.quantity)}');
      } else if (!open) {
        // The form was swiped away while sending: nowhere else to say it.
        context.showSnack(error);
      }
    }
    return error;
  }

  await showModalBottomSheet<void>(
    context: context,
    useRootNavigator: false,
    isScrollControlled: true,
    showDragHandle: true,
    builder: (_) => _RequestForm(
      items: [if (match == null) expected, ...items],
      initial: match ?? expected,
      quantity: quantity,
      send: send,
    ),
  );
  open = false;
}

class _RequestForm extends StatefulWidget {
  const _RequestForm({required this.items, required this.initial, required this.quantity, required this.send});

  final List<MaterialItem> items;
  final MaterialItem initial;
  final int quantity;

  /// The server's message when the request was refused, else null.
  final Future<String?> Function(MaterialRequestDraft draft) send;

  @override
  State<_RequestForm> createState() => _RequestFormState();
}

class _RequestFormState extends State<_RequestForm> {
  late MaterialItem _item = widget.initial;
  late final _quantity = TextEditingController(text: '${widget.quantity}');
  final _remarks = TextEditingController();
  DateTime? _requiredBy;
  String? _quantityError;
  String? _sendError;
  bool _sending = false;

  @override
  void dispose() {
    _quantity.dispose();
    _remarks.dispose();
    super.dispose();
  }

  Future<void> _submit() async {
    if (_sending) return;
    final q = double.tryParse(_quantity.text.trim().replaceAll(',', '.'));
    if (q == null || q <= 0 || !q.isFinite) {
      setState(() => _quantityError = 'Quantity must be more than zero.');
      return;
    }
    setState(() {
      _sending = true;
      _quantityError = null;
      _sendError = null;
    });
    final error = await widget.send(
      MaterialRequestDraft(item: _item, quantity: q, requiredBy: _requiredBy, remarks: _remarks.text),
    );
    if (!mounted) return;
    if (error == null) return Navigator.pop(context);
    setState(() {
      _sending = false;
      _sendError = error;
    });
  }

  @override
  Widget build(BuildContext context) => SafeArea(
    child: SingleChildScrollView(
      padding: EdgeInsets.fromLTRB(20, 0, 20, 16 + MediaQuery.viewInsetsOf(context).bottom),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        mainAxisSize: MainAxisSize.min,
        children: [
          const SheetTitle('Request material'),
          const WipLabel('Item'),
          DropdownButtonFormField<MaterialItem>(
            key: const ValueKey('wip-request-item'),
            initialValue: _item,
            isExpanded: true,
            items: [
              for (final i in widget.items)
                DropdownMenuItem(
                  value: i,
                  child: Text(i.label, overflow: TextOverflow.ellipsis),
                ),
            ],
            onChanged: (i) => _item = i ?? _item,
          ),
          const SizedBox(height: 10),
          const WipLabel('Quantity'),
          TextField(
            key: const ValueKey('wip-request-qty'),
            controller: _quantity,
            keyboardType: const TextInputType.numberWithOptions(decimal: true),
            decoration: InputDecoration(errorText: _quantityError),
          ),
          const SizedBox(height: 10),
          const WipLabel('Required by', optional: true),
          DateBox(
            value: _requiredBy,
            firstDate: wipApiMode ? DateUtils.dateOnly(DateTime.now()) : DemoClock.today,
            hint: 'Pick a date',
            onPicked: (d) => setState(() => _requiredBy = d),
          ),
          const SizedBox(height: 10),
          const WipLabel('Remarks', optional: true),
          WipTextArea(controller: _remarks, max: 500, minLines: 2),
          const SizedBox(height: 14),
          if (_sendError != null) ...[
            WipBanner(_sendError!, icon: Icons.error_outline_rounded, tone: ChipTone.red),
            const SizedBox(height: 10),
          ],
          FilledButton(
            key: const ValueKey('wip-request-submit'),
            onPressed: _sending ? null : _submit,
            child: Text(_sending ? 'Sending…' : 'Send request'),
          ),
        ],
      ),
    ),
  );
}
