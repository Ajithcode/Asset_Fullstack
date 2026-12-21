import 'package:flutter_riverpod/flutter_riverpod.dart';

import 'package:asset360_mobile/data/api/api_client.dart';
import 'package:asset360_mobile/data/api/api_exception.dart';
import 'package:asset360_mobile/features/wip/data/wip_repository.dart';
import 'package:asset360_mobile/features/wip/models/wip_models.dart';

/// The WIP service (gateway `wip-cluster`, WIP_BASE_URL) behind [WipRepository], used when `WIP_DATA_MODE=api`.
/// Paths, request and response fields: docs/api/wip_api_map.md (taken from docs/backend_wip, the code is the truth).
/// Responses are mapped into the SAME models the demo repository fills, so the screens never know the difference.
/// Errors stay [ApiException]s; the notifier turns a 404 / 403 into "WIP service not available" (no demo fallback).
class ApiWipRepository implements WipRepository {
  const ApiWipRepository(this.client);

  final ApiClient client;

  static const _console = '/api/operator-console';

  // ---- WipRepository (synchronous seam) ------------------------------------------------------

  /// Nothing is known before the first call: an empty "loading" state. The notifier then fills it.
  @override
  WipData load() => const WipData(jobs: [], stock: {}, status: WipLoadStatus.loading);

  @override
  WipJob? jobForCode(WipData data, String code) {
    final c = DemoWipRepository.norm(code);
    if (c.isEmpty) return null;
    for (final j in data.jobs) {
      if ([j.id, j.serverId ?? '', j.assetCode, j.tag, j.assetName].any((v) => DemoWipRepository.norm(v) == c)) {
        return j;
      }
    }
    return null;
  }

  @override
  WipJob? search(WipData data, String query) {
    final exact = jobForCode(data, query);
    if (exact != null) return exact;
    final q = DemoWipRepository.norm(query);
    if (q.isEmpty) return null;
    for (final j in data.jobs) {
      if ([j.id, j.assetCode, j.assetName].any((v) => DemoWipRepository.norm(v).contains(q))) return j;
    }
    return null;
  }

  // ---- reads ---------------------------------------------------------------------------------

  /// GET /api/work-centers/stations: every station of every work center (inactive ones left out).
  Future<List<WipStation>> stations() async {
    final rows = _list((await client.get<Object?>('/api/work-centers/stations')).data);
    return [
      for (final r in rows.map(_map))
        if (r['isActive'] != false && _s(r['stationCode']) != null)
          WipStation(
            code: _s(r['stationCode'])!,
            name: _s(r['stationName']) ?? '',
            workCenter: _s(r['workCenterName']),
            line: _s(r['productionLine']),
            zoneId: _s(r['zoneId']),
          ),
    ];
  }

  /// GET /api/operator-console/stations/{stationId}/jobs: open stages at the station (no tasks yet).
  Future<List<WipJob>> stationJobs(String stationCode) async {
    final body = _map((await client.get<Object?>('$_console/stations/${Uri.encodeComponent(stationCode)}/jobs')).data);
    return [for (final r in _list(body['jobs']).map(_map)) _fromStationRow(r, stationCode)];
  }

  /// GET /api/job-orders (search / status / page filters): the "My Jobs" list outside the station.
  Future<List<WipJob>> jobOrders({String? search, String? status, int pageSize = 100}) async {
    final body = _map(
      (await client.get<Object?>(
        '/api/job-orders',
        query: {
          'page': 1,
          'pageSize': pageSize,
          if (search != null && search.trim().isNotEmpty) 'search': search.trim(),
          if (status != null && status.isNotEmpty) 'status': status,
        },
      )).data,
    );
    return [for (final r in _list(body['items']).map(_map)) _fromListItem(r)];
  }

  /// GET /api/operator-console/jobs/{id} + permits check + events (the last two are optional extras: a failure
  /// other than "service not available" leaves them empty).
  Future<WipJob> jobDetail(WipJob base, {String? stationCode}) async {
    final id = base.serverId;
    if (id == null) return base;
    final j = _map(
      (await client.get<Object?>('$_console/jobs/${Uri.encodeComponent(id)}', query: {'stationId': ?stationCode})).data,
    );
    Map<String, dynamic>? permits;
    List<Map<String, dynamic>> events = const [];
    try {
      permits = _map((await client.get<Object?>('/api/wip-permits/jobs/${Uri.encodeComponent(id)}/check')).data);
    } on ApiException catch (e) {
      if (_unavailable(e)) rethrow;
    }
    try {
      events = _list(
        (await client.get<Object?>('/api/job-orders/${Uri.encodeComponent(id)}/events', query: {'limit': 50})).data,
      ).map(_map).toList();
    } on ApiException catch (e) {
      if (_unavailable(e)) rethrow;
    }
    return mapDetail(base, j, permits: permits, events: events);
  }

  /// GET /api/wip-alerts/feed: auto-raised issues, SLA warnings, routing exceptions of the last 24 h.
  Future<List<WipFeedAlert>> alertFeed() async {
    final body = _map((await client.get<Object?>('/api/wip-alerts/feed', query: {'hours': 24})).data);
    return [
      for (final r in _list(body['items']).map(_map))
        WipFeedAlert(
          kind: _s(r['kind']) ?? 'Issue',
          title: _s(r['title']) ?? _s(r['reference']) ?? 'Alert',
          severity: _s(r['severity']),
          reference: _s(r['reference']),
          at: _dt(r['time']),
        ),
    ];
  }

  /// GET /api/wip-items/resolve?identifier=: the job (order no. + id) a serial / barcode / EPC belongs to.
  Future<({String? jobOrderId, String? jobOrderNo})?> resolveItem(String identifier) async {
    try {
      final body = _map(
        (await client.get<Object?>('/api/wip-items/resolve', query: {'identifier': identifier.trim()})).data,
      );
      final item = _map(body['item']);
      return (jobOrderId: _s(item['jobOrderId']), jobOrderNo: _s(item['jobOrderNo']));
    } on ApiException catch (e) {
      // 404 {message} = "No WIP item matches" ONLY when the service answered with a message; a bare 404 = no service.
      if (e.kind == ApiErrorKind.notFound && _hasServerMessage(e)) return null;
      rethrow;
    }
  }

  /// GET /api/traceability/jobs/{id} (genealogy of a job): the raw body for the Traceability screen.
  Future<Map<String, dynamic>> traceJob(String serverId) async =>
      _map((await client.get<Object?>('/api/traceability/jobs/${Uri.encodeComponent(serverId)}')).data);

  /// GET /api/traceability/items/{identifier}.
  Future<Map<String, dynamic>> traceItem(String identifier) async =>
      _map((await client.get<Object?>('/api/traceability/items/${Uri.encodeComponent(identifier)}')).data);

  // ---- commands ------------------------------------------------------------------------------

  /// POST .../scan: validates the item belongs to the job and places it at the stage / station.
  Future<List<String>> scan(
    String serverId,
    String identifier, {
    String? stationCode,
    int? stageNo,
    String? carrierId,
  }) async {
    final body = _map(
      (await client.post<Object?>(
        '$_console/jobs/${Uri.encodeComponent(serverId)}/scan',
        data: {
          'identifier': identifier.trim(),
          'stationId': ?stationCode,
          'stageNo': ?stageNo,
          'carrierId': ?carrierId,
          'linkMethod': 'Barcode',
        },
      )).data,
    );
    return [for (final w in _list(body['warnings'])) '$w'];
  }

  Future<void> startStage(String serverId, int stageNo) async {
    await client.post<Object?>('$_console/jobs/${Uri.encodeComponent(serverId)}/stages/$stageNo/start');
  }

  Future<void> completeStage(String serverId, int stageNo, {bool passed = true, String? remarks}) async {
    await client.post<Object?>(
      '$_console/jobs/${Uri.encodeComponent(serverId)}/stages/$stageNo/complete',
      data: {'passed': passed, 'remarks': ?remarks},
    );
  }

  Future<void> completeTask(String serverId, String taskId, {String? result, String? remarks}) async {
    await client.post<Object?>(
      '$_console/jobs/${Uri.encodeComponent(serverId)}/tasks/${Uri.encodeComponent(taskId)}/complete',
      data: {'completed': true, 'result': ?result, 'remarks': ?remarks},
    );
  }

  /// POST .../consume (ConsumeMaterialCommand): a sub asset installed = material consumed with its serial.
  Future<void> consume(
    String serverId, {
    required String itemCode,
    required String itemName,
    required int quantity,
    String? serial,
    int? stageNo,
  }) async {
    await client.post<Object?>(
      '$_console/jobs/${Uri.encodeComponent(serverId)}/consume',
      data: {
        'itemCode': itemCode,
        'itemName': itemName,
        'quantity': quantity,
        'serialNo': ?serial,
        'stageNo': ?stageNo,
      },
    );
  }

  /// POST .../issues (ConsoleIssueRequest). `stopsWork` puts the job On Hold on the server.
  Future<void> reportIssue(
    String serverId, {
    required String type,
    required String severity,
    required String description,
    required bool stopsWork,
    int? stageNo,
  }) async {
    await client.post<Object?>(
      '$_console/jobs/${Uri.encodeComponent(serverId)}/issues',
      data: {
        'title': type,
        'issueType': type,
        'description': description,
        'severity': severity,
        'stopsWork': stopsWork,
        'stageNo': ?stageNo,
      },
    );
  }

  Future<void> resume(String serverId) async {
    await client.post<Object?>('$_console/jobs/${Uri.encodeComponent(serverId)}/resume');
  }

  /// POST /api/live-wip/carriers/{carrierId}/blink: 202 = accepted, 501 = no device gateway (shown as an error).
  Future<void> blink(String carrierId, {int seconds = 10}) async {
    await client.post<Object?>(
      '/api/live-wip/carriers/${Uri.encodeComponent(carrierId)}/blink',
      query: {'seconds': seconds},
    );
  }

  // ---- mapping (public for tests) ------------------------------------------------------------

  static WipJob _fromStationRow(Map<String, dynamic> r, String station) {
    final stageStatus = _s(r['stageStatus']);
    final arrived = _dt(r['arrivedAt']) != null;
    return WipJob(
      id: _s(r['jobOrderNo']) ?? _s(r['jobOrderId']) ?? '?',
      serverId: _s(r['jobOrderId']),
      serverStageNo: _i(r['stageNo']),
      assetName: _s(r['jobName']) ?? _s(r['jobOrderNo']) ?? 'Job',
      assetCode: _s(r['jobOrderNo']) ?? '',
      tag: '',
      operation: _s(r['stageName']) ?? '',
      status: statusOf(_s(r['lifecycle']), stageStatus, arrived: arrived),
      zone: station,
      stages: const [],
      tasks: const [],
      checks: const [],
      subAssets: const [],
      stageStarted: stageStatus == 'In Progress',
      detailLoaded: false,
    );
  }

  static WipJob _fromListItem(Map<String, dynamic> r) {
    final life = _s(r['lifecycleStatus']) ?? _s(r['status']);
    return WipJob(
      id: _s(r['jobOrderNo']) ?? _s(r['id']) ?? '?',
      serverId: _s(r['id']),
      assetName: _s(r['jobName']) ?? _s(r['jobOrderNo']) ?? 'Job',
      assetCode: (_list(r['linkedAssets']).isEmpty ? _s(r['jobOrderNo']) : '${_list(r['linkedAssets']).first}') ?? '',
      tag: '',
      operation: _s(r['currentStage']) ?? '',
      status: statusOf(life, null, arrived: true),
      zone: _s(r['location']) ?? '',
      stages: const [],
      tasks: const [],
      checks: const [],
      subAssets: const [],
      detailLoaded: false,
    );
  }

  /// Job lifecycle + stage status → the badge of the screens.
  static WipJobStatus statusOf(String? lifecycle, String? stageStatus, {required bool arrived}) {
    switch (lifecycle) {
      case 'On Hold' || 'Blocked':
        return WipJobStatus.onHold;
      case 'Completed' || 'Closed' || 'Cancelled':
        return WipJobStatus.done;
      case 'In Progress' || 'Rework' || 'Pending Verification':
        return WipJobStatus.inProgress;
    }
    return switch (stageStatus) {
      'On Hold' => WipJobStatus.onHold,
      'In Progress' || 'Rework' => WipJobStatus.inProgress,
      'Completed' || 'Skipped' => WipJobStatus.done,
      _ => arrived ? WipJobStatus.ready : WipJobStatus.awaiting,
    };
  }

  /// Task name → the screen the operator opens for it (the backend has no task kind, only a free name and an
  /// ExecutionMethod, so this is a keyword guess; unknown names become "execute").
  static WipTaskKind kindOf(String name, [String? method]) {
    final n = '$name ${method ?? ''}'.toLowerCase();
    if (RegExp(r'verif|scan|carrier|tag|identif').hasMatch(n)) return WipTaskKind.verify;
    if (RegExp(r'material|install|consum|load|sub.?asset|component|part').hasMatch(n)) return WipTaskKind.material;
    if (RegExp(r'quality|inspect|qc|check').hasMatch(n)) return WipTaskKind.quality;
    return WipTaskKind.execute;
  }

  /// GET /api/operator-console/jobs/{id} (+ permit check, events) into [base].
  static WipJob mapDetail(
    WipJob base,
    Map<String, dynamic> j, {
    Map<String, dynamic>? permits,
    List<Map<String, dynamic>> events = const [],
  }) {
    final life = _s(j['lifecycle']);
    final cur = _map(j['currentStage']);
    final curNo = _i(cur['stageNo']);
    final curStatus = _s(cur['status']);
    final taskRows = _list(cur['tasks']).map(_map).toList();
    final tasks = [
      for (final t in taskRows)
        WipTask(
          _s(t['id']) ?? '${t['sequence']}',
          _s(t['taskName']) ?? 'Task',
          kindOf(_s(t['taskName']) ?? '', _s(t['executionMethod'])),
          done: _dt(t['completedAt']) != null,
        ),
    ];
    final tasksDone = tasks.where((t) => t.done).length;
    final stageRows = _list(j['stages']).map(_map).toList();
    final stages = [
      for (final s in stageRows)
        WipStage(
          _s(s['stageName']) ?? 'Stage ${s['stageNo']}',
          switch (_s(s['status'])) {
            'Completed' || 'Skipped' => StageStatus.complete,
            _ when _i(s['stageNo']) == curNo => StageStatus.current,
            _ => StageStatus.pending,
          },
          taskCount: _i(s['stageNo']) == curNo ? tasks.length : 0,
          tasksDone: _i(s['stageNo']) == curNo ? tasksDone : 0,
        ),
    ];
    final items = _list(j['items']).map(_map).toList();
    final item = items.isEmpty ? const <String, dynamic>{} : items.first;
    final nextStation = _nextStation(stageRows, curNo);
    final lines = _list(permits?['lines']).map(_map).toList();
    final canStart = permits == null ? null : permits['canStart'] == true;
    final checks = <ReadinessCheck>[
      ReadinessCheck(
        'item',
        'Item scanned at the station',
        items.isNotEmpty ? CheckStatus.ok : CheckStatus.notReady,
        okLabel: 'Present',
        badLabel: 'Scan the item',
      ),
      if (permits != null && lines.isEmpty)
        const ReadinessCheck('permit', 'Permits', CheckStatus.notRequired, okLabel: 'Valid', badLabel: 'Missing'),
      for (final l in lines)
        ReadinessCheck(
          'permit-${_s(l['requirement']) ?? lines.indexOf(l)}',
          _s(l['requirement']) ?? 'Permit',
          l['satisfied'] == true ? CheckStatus.ok : CheckStatus.notReady,
          okLabel: 'Valid',
          badLabel: _s(l['detail']) ?? 'Not valid',
        ),
      if (permits != null && lines.isNotEmpty && canStart == false && lines.every((l) => l['satisfied'] == true))
        const ReadinessCheck('permit', 'Permits', CheckStatus.notReady, okLabel: 'Valid', badLabel: 'Not valid'),
    ];
    return WipJob(
      id: base.id,
      serverId: base.serverId ?? _s(j['jobOrderId']),
      serverStageNo: curNo ?? base.serverStageNo,
      assetName: _s(item['itemDescription']) ?? _s(j['productName']) ?? _s(j['jobName']) ?? base.assetName,
      assetCode: _s(item['wipItemNo']) ?? _s(item['itemCode']) ?? _s(j['productCode']) ?? base.assetCode,
      tag: _s(item['rfidEpc']) ?? _s(item['barcode']) ?? _s(item['serialNo']) ?? base.tag,
      operation: _s(cur['stageName']) ?? base.operation,
      status: statusOf(life, curStatus, arrived: items.isNotEmpty || _dt(cur['arrivedAt']) != null),
      zone: _s(item['lastLocationName']) ?? _s(item['currentStationId']) ?? base.zone,
      stages: stages,
      tasks: tasks,
      checks: checks,
      subAssets: const [],
      stageStarted: curStatus == 'In Progress',
      progressNote: base.progressNote,
      activity: [
        for (final e in events.reversed)
          if (_dt(e['eventTime']) ?? _dt(e['createdAt']) case final at?)
            ActivityEntry(at, _s(e['remarks']) ?? _s(e['eventType']) ?? 'Event'),
      ],
      destination: nextStation ?? 'Next stage',
      destinationZone: nextStation ?? '',
      nextStation: nextStation,
      carrierId: _s(item['carrierId']),
      issueIds: base.issueIds,
      startedAt: _dt(cur['actualStart']),
      receiptReceived: base.receiptReceived,
      hasStation: _s(cur['stationId']) != null || base.hasStation,
      // The backend has no measurement points, tool or QC questionnaire (docs/api/wip_api_map.md, gaps).
      points: base.points,
      detailLoaded: true,
    );
  }

  static String? _nextStation(List<Map<String, dynamic>> stages, int? curNo) {
    if (curNo == null) return null;
    final sorted = [...stages]..sort((a, b) => (_i(a['stageNo']) ?? 0).compareTo(_i(b['stageNo']) ?? 0));
    for (final s in sorted) {
      if ((_i(s['stageNo']) ?? 0) > curNo) return _s(s['stationId']) ?? _s(s['stageName']);
    }
    return null;
  }

  static bool _unavailable(ApiException e) => isServiceUnavailable(e);
}

/// 404 / 403 from any WIP endpoint = the service (or the licence for it) is not there: the module shows
/// "WIP service not available" and never falls back to demo data.
bool isServiceUnavailable(ApiException e) => e.kind == ApiErrorKind.notFound || e.kind == ApiErrorKind.forbidden;

bool _hasServerMessage(ApiException e) => e.statusCode == 404 && e.message.startsWith('No WIP item');

Map<String, dynamic> _map(Object? o) => o is Map ? Map<String, dynamic>.from(o) : <String, dynamic>{};
List<Object?> _list(Object? o) => o is List ? o : const [];
String? _s(Object? o) {
  final v = o?.toString().trim();
  return v == null || v.isEmpty ? null : v;
}

int? _i(Object? o) => o is num ? o.toInt() : int.tryParse('$o');

/// Server times are UTC; a value without an offset is read as UTC.
DateTime? _dt(Object? o) {
  final s = _s(o);
  if (s == null) return null;
  final hasZone = s.endsWith('Z') || RegExp(r'[+-]\d\d:?\d\d$').hasMatch(s);
  return DateTime.tryParse(hasZone ? s : '${s}Z')?.toLocal();
}

/// The WIP service client (same Dio, Bearer token, clientId / tenantId as the other services).
final apiWipRepositoryProvider = Provider<ApiWipRepository>((ref) => ApiWipRepository(ref.watch(wipClientProvider)));
