import 'package:flutter_riverpod/flutter_riverpod.dart';

import 'package:asset360_mobile/data/api/api_client.dart';
import 'package:asset360_mobile/data/api/api_config.dart' show wipApiMode;
import 'package:asset360_mobile/data/api/api_exception.dart';
import 'package:asset360_mobile/features/wip/models/wip_models.dart';

/// An entry of the item drop-down (GET …/form-options, `items[]`: `value` = item id, `label` = "CODE – Name").
class MaterialItem {
  const MaterialItem({this.id, required this.code, required this.label});

  final String? id;
  final String code;
  final String label;
}

/// What the "Request material" form collects.
class MaterialRequestDraft {
  const MaterialRequestDraft({required this.item, required this.quantity, this.requiredBy, this.remarks = ''});

  final MaterialItem item;
  final double quantity;
  final DateTime? requiredBy;
  final String remarks;
}

/// Inventory service, `/api/inventory/integration-wo-wip` (docs/api/wip_api_map.md §4). Errors are [ApiException]s.
class MaterialRequestApi {
  const MaterialRequestApi(this.client);

  final ApiClient client;

  static const root = '/api/inventory/integration-wo-wip';

  Future<List<MaterialItem>> items() async {
    final body = (await client.get<Object?>('$root/form-options')).data;
    final rows = body is Map ? body['items'] : null;
    return [
      if (rows is List)
        for (final r in rows)
          if (r is Map && r['value'] != null)
            MaterialItem(id: '${r['value']}', code: '${r['label']}'.split(' – ').first.trim(), label: '${r['label']}'),
    ];
  }

  /// The job's requests, newest first. `search` also matches parts of other numbers, so the job is checked again here.
  Future<List<WipMaterialRequest>> list(String jobNo) async {
    final body = (await client.get<Object?>(
      '$root/wip-material-requests',
      query: {'search': jobNo, 'pageSize': 200},
    )).data;
    final rows = body is Map ? body['items'] : null;
    return [
      if (rows is List)
        for (final r in rows)
          if (r is Map && '${r['referenceNo']}'.toUpperCase() == jobNo.toUpperCase()) fromJson(r),
    ];
  }

  Future<WipMaterialRequest> create(Map<String, Object?> body) async {
    final data = (await client.post<Object?>('$root/wip-material-requests', data: body)).data;
    return fromJson(data is Map ? data : const {});
  }

  static WipMaterialRequest fromJson(Map<dynamic, dynamic> r) => WipMaterialRequest(
    number: '${r['requestNumber'] ?? ''}',
    itemCode: '${r['itemCode'] ?? ''}',
    itemName: r['itemName'] as String?,
    uom: r['uom'] as String?,
    quantity: (r['quantity'] as num?)?.toDouble() ?? 0,
    // A date without a time (sent as UTC midnight): only its calendar day is read.
    requiredBy: DateTime.tryParse('${r['requiredBy']}'.split('T').first),
    status: MaterialRequestStatus.of(r['status'] as String?, transactionId: r['transactionId'] as String?),
  );
}

final materialRequestApiProvider = Provider((ref) => MaterialRequestApi(ref.watch(inventoryClientProvider)));

/// Material requests per job id (= job order number). Kept apart from [WipData] so an Inventory error never marks the
/// WIP service unavailable. Demo mode: in memory only. Every method returns the message to show, or null.
final materialRequestsProvider = NotifierProvider<MaterialRequestsNotifier, Map<String, List<WipMaterialRequest>>>(
  MaterialRequestsNotifier.new,
);

class MaterialRequestsNotifier extends Notifier<Map<String, List<WipMaterialRequest>>> {
  /// `externalReference` of requests that have not succeeded yet: sending the same one again cannot create a second.
  final _pending = <String, String>{};
  int _demoSeq = 0;

  @override
  Map<String, List<WipMaterialRequest>> build() => const {};

  Future<String?> load(String jobId) async {
    if (!wipApiMode) return null;
    try {
      final rows = await ref.read(materialRequestApiProvider).list(jobId);
      if (ref.mounted) state = {...state, jobId: rows};
      return null;
    } catch (e) {
      return materialError(e);
    }
  }

  Future<String?> create(WipJob job, MaterialRequestDraft draft, {required String requestedBy}) async {
    if (!wipApiMode) {
      final row = WipMaterialRequest(
        number: 'MR-DEMO-${++_demoSeq}',
        itemCode: draft.item.code,
        itemName: draft.item.label,
        quantity: draft.quantity,
        requiredBy: draft.requiredBy,
      );
      state = {
        ...state,
        job.id: [row, ...?state[job.id]],
      };
      return null;
    }
    final day = draft.requiredBy?.toIso8601String().split('T').first;
    final body = <String, Object?>{
      'source': 'WIP',
      'referenceNo': job.id,
      'assetJob': job.assetName,
      'stage': ?job.currentStage?.name,
      'itemId': ?draft.item.id,
      'itemCode': draft.item.code,
      'quantity': draft.quantity,
      'requiredBy': ?(day == null ? null : '${day}T00:00:00Z'),
      'requestedBy': requestedBy,
      if (draft.remarks.trim().isNotEmpty) 'remarks': draft.remarks.trim(),
    };
    final key = body.values.join('|');
    final reference = _pending.putIfAbsent(key, () => 'mobile-${DateTime.now().microsecondsSinceEpoch}');
    try {
      final row = await ref.read(materialRequestApiProvider).create({...body, 'externalReference': reference});
      _pending.remove(key);
      if (!ref.mounted) return null;
      state = {
        ...state,
        job.id: [row, ...?state[job.id]?.where((r) => r.number != row.number)],
      };
      return null;
    } catch (e) {
      return materialError(e);
    }
  }
}

/// The server's words: a 400's field messages, else its `message`.
String materialError(Object error) {
  final e = ApiException.from(error);
  return e.fieldErrors.isEmpty ? e.message : e.fieldErrors.values.join(' ');
}
