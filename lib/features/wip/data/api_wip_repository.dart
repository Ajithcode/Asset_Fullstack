import 'package:flutter_riverpod/flutter_riverpod.dart';

import 'package:asset360_mobile/data/api/api_client.dart';
import 'package:asset360_mobile/data/api/api_exception.dart';
import 'package:asset360_mobile/data/api/media_api.dart';
import 'package:asset360_mobile/features/wip/data/wip_repository.dart';
import 'package:asset360_mobile/features/wip/models/wip_models.dart';

/// The WIP service (gateway `wip-cluster`, WIP_BASE_URL) behind [WipRepository], used when `WIP_DATA_MODE=api`.
/// Paths, request and response fields: docs/api/wip_api_map.md (taken from docs/backend_wip, the code is the truth).
/// Responses are mapped into the SAME models the demo repository fills, so the screens never know the difference.
/// Errors stay [ApiException]s; the notifier turns a 404 / 403 into "WIP service not available" (no demo fallback).
class ApiWipRepository implements WipRepository {
  const ApiWipRepository(this.client, {this.media});

  final ApiClient client;

  /// Media service for photos (upload → URL → attached to the issue / quality inspection / progress log).
  final MediaApi? media;

  /// Media folder of every WIP photo (POST /api/media/upload `category`).
  static const mediaCategory = 'wip-evidence';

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
  /// other than "service not available" leaves them empty). Further optional extras, each skipped quietly when its
  /// route is missing (a gateway without it answers 404 — that must NOT mean "WIP service not available"):
  /// station events, progress-log detail, expected materials (jobs/{id}/materials, else material-requirements) and the
  /// quality gate of the current stage.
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
    final no = _s(j['jobOrderNo']) ?? base.id;
    final station = stationCode ?? _s(_map(j['currentStage'])['stationId']);
    final stationEvents = station == null
        ? const <Map<String, dynamic>>[]
        : await _optional(() => this.stationEvents(station), const []);
    final progress = await _optional(() => progressDetail(id), const <String, dynamic>{});
    final hasKind = [
      for (final t in _list(_map(j['currentStage'])['tasks']))
        kindOf(_s(_map(t)['taskName']) ?? '', _s(_map(t)['executionMethod'])),
    ];
    final materials = hasKind.contains(WipTaskKind.material)
        ? await _optional(() => jobMaterials(id), const <WipSubAsset>[])
        : const <WipSubAsset>[];
    final stageName = _s(_map(j['currentStage'])['stageName']);
    final gate = hasKind.contains(WipTaskKind.quality) && stageName != null
        ? await _optional(() => qualityGate(stageName, station), null)
        : null;
    return mapDetail(
      base,
      j,
      permits: permits,
      events: events,
      stationEvents: [
        for (final e in stationEvents)
          if (_s(e['jobOrderNo']) == no) e,
      ],
      progressEntries: _list(progress['entries']).map(_map).toList(),
      materials: materials,
      gate: gate,
    );
  }

  /// Runs an optional extra call: any [ApiException] (404 from a gateway without the route, 403, 500) = [fallback].
  Future<T> _optional<T>(Future<T> Function() call, T fallback) async {
    try {
      return await call();
    } on ApiException {
      return fallback;
    }
  }

  /// GET /api/operator-console/options: issue types, severities, hold / reject reasons for the drop-downs.
  Future<WipOptions> options() async {
    final b = _map((await client.get<Object?>('$_console/options')).data);
    List<String> strings(Object? o) => [for (final v in _list(o)) ?_s(v)];
    return WipOptions(
      issueTypes: [for (final v in _list(b['issueTypes'])) ?_s(v is Map ? (v['value'] ?? v['label']) : v)],
      severities: strings(b['severities']),
      holdReasons: strings(b['holdReasons']),
      rejectReasons: strings(b['rejectReasons']),
    );
  }

  /// GET /api/operator-console/stations/{stationId}/events?limit=: the station's latest execution events, newest first
  /// (`time, text, eventType, source, stationId, jobOrderNo, stageNo`).
  Future<List<Map<String, dynamic>>> stationEvents(String stationCode, {int limit = 50}) async => _list(
    (await client.get<Object?>(
      '$_console/stations/${Uri.encodeComponent(stationCode)}/events',
      query: {'limit': limit},
    )).data,
  ).map(_map).toList();

  /// GET /api/progress-logs/jobs/{jobId}/detail: progress `entries` (newest first), `attachments`, stages, trend.
  Future<Map<String, dynamic>> progressDetail(String serverId) async =>
      _map((await client.get<Object?>('/api/progress-logs/jobs/${Uri.encodeComponent(serverId)}/detail')).data);

  /// The parts the job expects: GET /api/operator-console/jobs/{id}/materials (`code, name, batch, uom, issued,
  /// consumed`), and when that is empty / missing GET /api/material-requirements/jobs/{jobId} (`lines[]`: `materialCode,
  /// description, uom, required, issued, consumed`). Both missing = empty list (the screen then says so).
  Future<List<WipSubAsset>> jobMaterials(String serverId) async {
    final id = Uri.encodeComponent(serverId);
    try {
      final rows = _list((await client.get<Object?>('$_console/jobs/$id/materials')).data).map(_map).toList();
      if (rows.isNotEmpty) {
        return [
          for (final r in rows)
            if (_s(r['code']) != null)
              _part(
                code: _s(r['code'])!,
                name: _s(r['name']),
                note: _s(r['batch']) ?? _s(r['uom']),
                expected: _d(r['issued']),
                consumed: _d(r['consumed']),
                short: (_d(r['issued']) ?? 0) <= (_d(r['consumed']) ?? 0),
              ),
        ];
      }
    } on ApiException catch (e) {
      if (e.kind != ApiErrorKind.notFound && e.kind != ApiErrorKind.forbidden) rethrow;
    }
    final Map<String, dynamic> bom;
    try {
      bom = _map((await client.get<Object?>('/api/material-requirements/jobs/$id')).data);
    } on ApiException catch (e) {
      if (e.kind == ApiErrorKind.notFound || e.kind == ApiErrorKind.forbidden) return const [];
      rethrow;
    }
    return [
      for (final r in _list(bom['lines']).map(_map))
        if (_s(r['materialCode']) != null)
          _part(
            code: _s(r['materialCode'])!,
            name: _s(r['description']),
            note: _s(r['uom']),
            expected: _d(r['required']),
            consumed: _d(r['consumed']),
            short: (_d(r['issued']) ?? 0) < (_d(r['required']) ?? 0),
          ),
    ];
  }

  static WipSubAsset _part({
    required String code,
    String? name,
    String? note,
    double? expected,
    double? consumed,
    bool short = false,
  }) {
    final done = (consumed ?? 0) > 0 && (consumed ?? 0) >= (expected ?? 0);
    return WipSubAsset(
      name: name ?? code,
      code: code,
      revision: note ?? '',
      quantity: (expected ?? 1) < 1 ? 1 : expected!.round(),
      // Already consumed on the server (an earlier visit / another device): shown as installed, serial not known.
      serial: done ? 'Consumed' : null,
      short: short && !done,
    );
  }

  /// GET /api/quality-gates/gates: the gate whose `stage` is [stageName] (else whose `station` is [stationCode]) and its
  /// checklist (`checks[]`: `parameter, spec, kind Numeric|Visual, min, max, unit, defectCode`); null = no gate there.
  Future<({String code, List<WipQcCheck> checks})?> qualityGate(String stageName, String? stationCode) async {
    final gates = _list((await client.get<Object?>('$_gates/gates')).data).map(_map).toList();
    bool same(String? a, String? b) => a != null && b != null && a.toLowerCase() == b.toLowerCase();
    final gate =
        gates.where((g) => same(_s(g['stage']), stageName)).firstOrNull ??
        gates.where((g) => same(_s(g['station']), stationCode)).firstOrNull;
    if (gate == null || _s(gate['gateCode']) == null) return null;
    final checks = [
      for (final (i, c) in _list(gate['checks']).map(_map).indexed)
        WipQcCheck(
          index: i,
          text: _s(c['parameter']) ?? _s(c['spec']) ?? 'Check ${i + 1}',
          numeric: (_s(c['kind']) ?? 'Numeric').toLowerCase() != 'visual',
          min: _d(c['min']),
          max: _d(c['max']),
          unit: _s(c['unit']),
          defectCode: _s(c['defectCode']),
        ),
    ];
    return checks.isEmpty ? null : (code: _s(gate['gateCode'])!, checks: checks);
  }

  static const _gates = '/api/quality-gates';

  /// Submits the quality check: the Pending inspection of the job at the gate (found, else created: POST inspections),
  /// the checklist values + evidence saved (PUT .../progress) and the decision (POST .../decision, Pass or Fail;
  /// a Fail raises an NCR: it needs a defect code and a quantity). Returns the inspection number.
  Future<String?> submitInspection(
    String serverId, {
    required String jobOrderNo,
    required String gateCode,
    required List<WipQcCheck> checks,
    required Map<String, bool> answers,
    required Map<String, String> measured,
    required String inspector,
    required String remarks,
    List<String> evidence = const [],
    String? wipItemNo,
  }) async {
    final found = (await client.get<Object?>(
      '$_gates/inspections',
      query: {'jobOrderNo': jobOrderNo, 'gate': gateCode, 'result': 'Pending'},
    )).data;
    // A list, or a page `{items: [...]}`.
    final rows = found is List ? found : _list(_map(found)['items']);
    var id = rows.isEmpty ? null : _s(_map(rows.first)['id']);
    id ??= _s(
      _map(
        (await client.post<Object?>(
          '$_gates/inspections',
          data: {'gateCode': gateCode, 'jobOrderId': serverId, 'wipItemNo': ?wipItemNo, 'inspector': inspector},
        )).data,
      )['id'],
    );
    if (id == null) return null;
    final values = <Map<String, Object>>[];
    for (final c in checks) {
      final m = measured[c.key]?.trim() ?? '';
      if (c.numeric && m.isNotEmpty) values.add({'index': c.index, 'measured': m});
      if (!c.numeric && answers[c.key] != null) {
        values.add({'index': c.index, 'visual': answers[c.key]! ? 'Pass' : 'Fail'});
      }
    }
    final enc = Uri.encodeComponent(id);
    await client.put<Object?>(
      '$_gates/inspections/$enc/progress',
      data: {'checks': values, 'evidence': evidence, 'inspector': inspector},
    );
    final passed = [
      for (final c in checks) c.numeric ? _numericOk(c, measured[c.key]) : (answers[c.key] ?? false),
    ].every((v) => v);
    Map<String, dynamic>? ncr;
    if (!passed) {
      final failed = [
        for (final c in checks)
          if (!(c.numeric ? _numericOk(c, measured[c.key]) : (answers[c.key] ?? false))) c,
      ];
      final code = failed.map((c) => c.defectCode).whereType<String>().firstOrNull ?? await _firstDefectCode();
      ncr = {'defectCode': ?code, 'quantity': 1, 'disposition': 'Rework', 'severity': 'Major'};
    }
    final res = _map(
      (await client.post<Object?>(
        '$_gates/inspections/$enc/decision',
        data: {
          'decision': passed ? 'Pass' : 'Fail',
          'inspector': inspector,
          if (remarks.trim().isNotEmpty) 'remarks': remarks.trim(),
          'ncr': ?ncr,
        },
      )).data,
    );
    return _s(res['inspectionNo']) ?? _s(res['id']) ?? id;
  }

  static bool _numericOk(WipQcCheck c, String? raw) {
    final v = double.tryParse((raw ?? '').trim().replaceAll(',', '.'));
    return v != null && c.inSpec(v);
  }

  /// GET /api/quality-gates/defect-codes: the first code (an NCR needs one; the checklist line had none).
  Future<String?> _firstDefectCode() async {
    final rows = _list((await client.get<Object?>('$_gates/defect-codes')).data).map(_map);
    return rows.map((r) => _s(r['code'])).whereType<String>().firstOrNull;
  }

  /// POST /api/media/upload for every local photo; returns the stored URLs and how many failed (the caller says so).
  Future<({List<String> urls, int failed})> uploadPhotos(List<String> paths) async {
    final m = media;
    final urls = <String>[];
    var failed = 0;
    for (final p in paths) {
      if (m == null) {
        failed++;
        continue;
      }
      try {
        final up = await m.upload(fileName: p.split('/').last.split('\\').last, category: mediaCategory, filePath: p);
        if (up.storedUrl.isEmpty) {
          failed++;
        } else {
          urls.add(up.storedUrl);
        }
      } catch (_) {
        failed++;
      }
    }
    return (urls: urls, failed: failed);
  }

  /// POST /api/wip-issues/{id}/attachments (`{fileName}`: the file name or URL).
  Future<void> addIssueAttachment(String issueId, String url) async {
    await client.post<Object?>('/api/wip-issues/${Uri.encodeComponent(issueId)}/attachments', data: {'fileName': url});
  }

  /// POST /api/progress-logs/jobs/{jobId}/attachments (`ProgressAttachmentRequest`: fileName, url, label).
  Future<void> addProgressAttachment(String serverId, String url, {String? label}) async {
    await client.post<Object?>(
      '/api/progress-logs/jobs/${Uri.encodeComponent(serverId)}/attachments',
      data: {'fileName': url.split('/').last, 'url': url, 'label': ?label},
    );
  }

  /// GET /api/live-wip/commands/{id}: the state of a device command (e.g. the blink): `{state, commandNo …}`.
  Future<Map<String, dynamic>> commandState(String commandId) async =>
      _map((await client.get<Object?>('/api/live-wip/commands/${Uri.encodeComponent(commandId)}')).data);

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

  /// The Traceability screen's data: GET /api/traceability/items/{identifier} (when an identifier is known: location,
  /// process, material, quality, carrier history of the item) and GET /api/traceability/jobs/{id} (inputs, stages,
  /// output, serials of the job). Either may be missing; both failing rethrows the last error.
  Future<List<WipTraceSection>> trace({String? serverId, String? identifier}) async {
    final out = <WipTraceSection>[];
    ApiException? error;
    final key = identifier?.trim() ?? '';
    if (key.isNotEmpty) {
      try {
        out.addAll(mapTraceItem(await traceItem(key)));
      } on ApiException catch (e) {
        error = e;
      }
    }
    if (serverId != null) {
      try {
        out.addAll(mapTraceJob(await traceJob(serverId)));
        error = null;
      } on ApiException catch (e) {
        error ??= e;
      }
    }
    if (out.isEmpty && error != null) throw error;
    return out;
  }

  /// `/api/traceability/jobs/{id}` → Inputs / Stages / Output / Serials.
  static List<WipTraceSection> mapTraceJob(Map<String, dynamic> b) {
    final out = _map(b['output']);
    return [
      WipTraceSection('Inputs', [
        for (final r in _list(b['inputs']).map(_map))
          WipTraceRow(
            [_s(r['itemCode']) ?? 'Material', if (_s(r['batchNo']) != null) 'batch ${_s(r['batchNo'])}'].join(' · '),
            subtitle: '${_d(r['quantity'])?.toString().replaceAll(RegExp(r'\.0$'), '') ?? ''} ${_s(r['unit']) ?? ''}'
                .trim(),
          ),
      ]),
      WipTraceSection('Stages', [
        for (final r in _list(b['stages']).map(_map))
          WipTraceRow(_s(r['stage']) ?? 'Stage', subtitle: '${_i(r['events']) ?? 0} events', at: _dt(r['last'])),
      ]),
      WipTraceSection('Output', [
        if (out.isNotEmpty)
          WipTraceRow(
            'Good ${_d(out['good'])?.round() ?? 0} · Reject ${_d(out['reject'])?.round() ?? 0} · Scrap ${_d(out['scrap'])?.round() ?? 0}',
            subtitle: _s(b['outputBatch']) == null ? '' : 'Batch ${_s(b['outputBatch'])}',
          ),
      ]),
      WipTraceSection('Serials', [
        for (final r in _list(b['serials']).map(_map))
          WipTraceRow(
            _s(r['serialNo']) ?? _s(r['wipItemNo']) ?? 'Item',
            subtitle: [_s(r['wipStatus']), _s(r['qualityStatus'])].whereType<String>().join(' · '),
          ),
      ]),
    ].where((x) => x.rows.isNotEmpty).toList();
  }

  /// `/api/traceability/items/{identifier}` → Location / Process / Material / Quality / Carrier history.
  static List<WipTraceSection> mapTraceItem(Map<String, dynamic> b) {
    List<WipTraceRow> events(Object? list) => [
      for (final e in _list(list).map(_map))
        WipTraceRow(
          _s(e['eventType']) ?? _s(e['stageName']) ?? 'Event',
          subtitle: [
            _s(e['stageName']),
            _s(e['stationId']) ?? _s(e['locationId']),
            _s(e['result']),
          ].whereType<String>().join(' · '),
          at: _dt(e['eventTime']),
        ),
    ];
    final material = _map(b['material']);
    return [
      WipTraceSection('Location', events(b['location'])),
      WipTraceSection('Process', events(b['process'])),
      WipTraceSection('Material', [
        for (final batch in _list(material['inputBatches'])) WipTraceRow('Input batch $batch'),
        ...events(material['events']),
      ]),
      WipTraceSection('Quality', events(b['quality'])),
      WipTraceSection('Carrier history', [
        for (final c in _list(b['carrierHistory']).map(_map))
          WipTraceRow(
            _s(c['carrierId']) ?? 'Carrier',
            subtitle: c['isActive'] == true ? 'Linked now' : 'Until ${_s(c['linkedUntil']) ?? '—'}',
            at: _dt(c['linkedFrom']),
          ),
      ]),
    ].where((x) => x.rows.isNotEmpty).toList();
  }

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
  Future<({String? id, String? issueNo})> reportIssue(
    String serverId, {
    required String type,
    required String severity,
    required String description,
    required bool stopsWork,
    int? stageNo,
  }) async {
    final res = await client.post<Object?>(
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
    final b = _map(res.data);
    return (id: _s(b['id']), issueNo: _s(b['issueId']));
  }

  Future<void> resume(String serverId) async {
    await client.post<Object?>('$_console/jobs/${Uri.encodeComponent(serverId)}/resume');
  }

  /// POST /api/live-wip/carriers/{carrierId}/blink: 202 = accepted, 501 = no device gateway (shown as an error).
  /// Returns the body (`commandId`, `commandNo`, `state` …) for [commandState].
  Future<Map<String, dynamic>> blink(String carrierId, {int seconds = 10}) async => _map(
    (await client.post<Object?>(
      '/api/live-wip/carriers/${Uri.encodeComponent(carrierId)}/blink',
      query: {'seconds': seconds},
    )).data,
  );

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
    List<Map<String, dynamic>> stationEvents = const [],
    List<Map<String, dynamic>> progressEntries = const [],
    List<WipSubAsset> materials = const [],
    ({String code, List<WipQcCheck> checks})? gate,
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
      subAssets: materials.isNotEmpty ? materials : base.subAssets,
      stageStarted: curStatus == 'In Progress',
      progressNote: base.progressNote,
      activity: _activity(events, stationEvents, progressEntries),
      qcChecks: gate?.checks ?? base.qcChecks,
      qcGateCode: gate?.code ?? base.qcGateCode,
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

  /// Activity, oldest first: the station feed lines of this job (ready-made text) when the station answered, else the
  /// job's own events; then the progress-log entries (`timestamp, remarks, progressPercentage, stage`).
  static List<ActivityEntry> _activity(
    List<Map<String, dynamic>> events,
    List<Map<String, dynamic>> stationEvents,
    List<Map<String, dynamic>> progress,
  ) {
    final list = <ActivityEntry>[];
    if (stationEvents.isNotEmpty) {
      for (final e in stationEvents) {
        final at = _dt(e['time']);
        if (at != null) list.add(ActivityEntry(at, _s(e['text']) ?? _s(e['eventType']) ?? 'Event'));
      }
    } else {
      for (final e in events) {
        final at = _dt(e['eventTime']) ?? _dt(e['createdAt']);
        if (at != null) list.add(ActivityEntry(at, _s(e['remarks']) ?? _s(e['eventType']) ?? 'Event'));
      }
    }
    for (final p in progress) {
      final at = _dt(p['timestamp']);
      if (at == null) continue;
      final remarks = _s(p['remarks']);
      list.add(
        ActivityEntry(
          at,
          'Progress ${_d(p['progressPercentage'])?.round() ?? 0}%${remarks == null ? '' : ' · $remarks'}',
        ),
      );
    }
    list.sort((a, b) => a.at.compareTo(b.at));
    return list;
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

double? _d(Object? o) => o is num ? o.toDouble() : double.tryParse('$o');

int? _i(Object? o) => o is num ? o.toInt() : int.tryParse('$o');

/// Server times are UTC; a value without an offset is read as UTC.
DateTime? _dt(Object? o) {
  final s = _s(o);
  if (s == null) return null;
  final hasZone = s.endsWith('Z') || RegExp(r'[+-]\d\d:?\d\d$').hasMatch(s);
  return DateTime.tryParse(hasZone ? s : '${s}Z')?.toLocal();
}

/// The WIP service client (same Dio, Bearer token, clientId / tenantId as the other services).
final apiWipRepositoryProvider = Provider<ApiWipRepository>(
  (ref) => ApiWipRepository(ref.watch(wipClientProvider), media: ref.watch(mediaApiProvider)),
);
