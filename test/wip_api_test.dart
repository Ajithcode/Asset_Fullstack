import 'dart:convert';
import 'dart:io';
import 'dart:typed_data';

import 'package:asset360_mobile/app/app.dart';
import 'package:asset360_mobile/app/router/app_router.dart';
import 'package:asset360_mobile/app/router/routes.dart';
import 'package:asset360_mobile/app/theme/app_colors.dart';
import 'package:asset360_mobile/core/demo_clock.dart';
import 'package:asset360_mobile/data/api/api_client.dart' show inventoryDioProvider, wipDioProvider;
import 'package:asset360_mobile/data/api/api_client.dart' show ApiClient;
import 'package:asset360_mobile/data/api/api_config.dart';
import 'package:asset360_mobile/data/api/media_api.dart' show MediaApi, mediaApiProvider;
import 'package:asset360_mobile/data/repositories/session_repository.dart';
import 'package:asset360_mobile/features/auth/splash_screen.dart';
import 'package:asset360_mobile/features/wip/data/api_wip_repository.dart';
import 'package:asset360_mobile/features/wip/data/wip_state.dart';
import 'package:asset360_mobile/features/wip/models/wip_models.dart';
import 'package:dio/dio.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_riverpod/misc.dart' show Override;
import 'package:flutter_test/flutter_test.dart';
import 'package:shared_preferences/shared_preferences.dart';

const _id1 = '665f1c2a8b3e4d0012a1b001';
const _id2 = '665f1c2a8b3e4d0012a1b002';
const _id3 = '665f1c2a8b3e4d0012a1b003';

class _Reply {
  const _Reply(this.status, [this.body]);
  final int status;
  final Object? body;
}

/// A fake WIP service: answers by "METHOD path" with C#-contract-shaped JSON (docs/api/wip_api_map.md); every other
/// route is a 404 `{message}` like a gateway without the WIP cluster. Every request is kept.
class _WipFake implements HttpClientAdapter {
  _WipFake({bool seeded = true}) {
    if (seeded) _seed();
  }

  final requests = <RequestOptions>[];
  final bodies = <String, Object?>{};
  final _routes = <String, _Reply Function(RequestOptions)>{};

  void on(String method, String path, _Reply Function(RequestOptions) reply) => _routes['$method $path'] = reply;

  List<RequestOptions> calls(String method, String path) =>
      requests.where((o) => o.method == method && o.uri.path == path).toList();

  bool taskDone = false;
  String lifecycle = 'In Progress';
  String stageStatus = 'Pending';
  bool permitsOk = true;

  @override
  Future<ResponseBody> fetch(RequestOptions o, Stream<Uint8List>? requestStream, Future<void>? cancelFuture) async {
    requests.add(o);
    final key = '${o.method} ${o.uri.path}';
    bodies[key] = o.data;
    final r = _routes[key]?.call(o) ?? const _Reply(404, {'message': 'No route'});
    return ResponseBody.fromString(
      r.body == null ? '' : jsonEncode(r.body),
      r.status,
      headers: {
        Headers.contentTypeHeader: ['application/json'],
      },
    );
  }

  @override
  void close({bool force = false}) {}

  void _seed() {
    on(
      'GET',
      '/api/work-centers/stations',
      (_) => const _Reply(200, [
        {
          'workCenterId': 'wc1',
          'workCenterCode': 'WC1',
          'workCenterName': 'Assembly',
          'productionLine': 'Line 01',
          'stationCode': 'ST-01',
          'stationName': 'Assembly 1',
          'zoneId': 'ZONE_1',
          'isActive': true,
        },
        {'workCenterName': 'Assembly', 'stationCode': 'ST-02', 'stationName': 'Test bench', 'isActive': true},
        {'workCenterName': 'Assembly', 'stationCode': 'ST-99', 'stationName': 'Retired', 'isActive': false},
      ]),
    );
    on(
      'GET',
      '/api/operator-console/stations/ST-01/jobs',
      (_) => _Reply(200, {
        'stationId': 'ST-01',
        'jobs': [
          {
            'jobOrderId': _id1,
            'jobOrderNo': 'JOB-00438',
            'jobName': 'Trolley_01 assembly',
            'priority': 'High',
            'lifecycle': lifecycle,
            'stageNo': 2,
            'stageName': 'PCB Loading',
            'stageStatus': stageStatus,
            'arrivedAt': '2026-09-25T06:00:00Z',
            'itemsAtStation': 1,
          },
          {
            'jobOrderId': _id2,
            'jobOrderNo': 'JOB-00439',
            'jobName': 'Trolley_02 assembly',
            'lifecycle': 'Released',
            'stageNo': 1,
            'stageName': 'Receive',
            'stageStatus': 'Pending',
            'arrivedAt': null,
            'itemsAtStation': 0,
          },
        ],
      }),
    );
    on(
      'GET',
      '/api/job-orders',
      (_) => const _Reply(200, {
        'items': [
          {
            'id': _id1,
            'jobOrderNo': 'JOB-00438',
            'jobName': 'Trolley_01 assembly',
            'status': 'In Progress',
            'lifecycleStatus': 'In Progress',
            'currentStage': 'PCB Loading',
            'linkedAssets': ['AR000001'],
            'location': 'ZONE_1',
          },
          {
            'id': _id3,
            'jobOrderNo': 'JOB-00436',
            'jobName': 'Trolley_00 assembly',
            'status': 'Completed',
            'lifecycleStatus': 'Completed',
            'linkedAssets': <String>[],
          },
        ],
        'totalCount': 2,
        'page': 1,
        'pageSize': 100,
      }),
    );
    on('GET', '/api/operator-console/jobs/$_id1', (_) => _Reply(200, _detail()));
    on(
      'GET',
      '/api/wip-permits/jobs/$_id1/check',
      (_) => _Reply(200, {
        'jobOrderNo': 'JOB-00438',
        'canStart': permitsOk,
        'summary': '',
        'lines': [
          {
            'requirement': 'Hot work permit',
            'satisfied': permitsOk,
            'permitId': null,
            'detail': permitsOk ? 'Valid' : 'No valid permit',
          },
        ],
        'stages': <Object?>[],
        'permits': <Object?>[],
      }),
    );
    on(
      'GET',
      '/api/job-orders/$_id1/events',
      (_) => const _Reply(200, [
        {'eventType': 'ItemScanned', 'eventTime': '2026-09-25T06:05:00Z', 'remarks': 'c30000a3f570'},
        {'eventType': 'StageArrived', 'eventTime': '2026-09-25T06:00:00', 'remarks': null},
      ]),
    );
    on(
      'GET',
      '/api/wip-alerts/feed',
      (_) => const _Reply(200, {
        'total': 1,
        'items': [
          {'kind': 'Issue', 'title': 'Torque out of range', 'severity': 'High', 'reference': 'ISS-1', 'time': null},
        ],
      }),
    );
    on(
      'GET',
      '/api/wip-items/resolve',
      (o) => o.uri.queryParameters['identifier'] == 'c30000a3f570'
          ? const _Reply(200, {
              'item': {'jobOrderId': _id1, 'jobOrderNo': 'JOB-00438'},
              'activeLink': null,
            })
          : const _Reply(404, {'message': "No WIP item matches 'zzz'."}),
    );
    on(
      'POST',
      '/api/operator-console/jobs/$_id1/scan',
      (_) => const _Reply(200, {'registered': false, 'warnings': <String>[]}),
    );
    on('POST', '/api/operator-console/jobs/$_id1/stages/2/start', (_) {
      stageStatus = 'In Progress';
      return const _Reply(200, {'ok': true});
    });
    on('POST', '/api/operator-console/jobs/$_id1/stages/2/complete', (_) => const _Reply(200, {'ok': true}));
    on('POST', '/api/operator-console/jobs/$_id1/consume', (_) => const _Reply(200, {'ok': true}));
    on('POST', '/api/operator-console/jobs/$_id1/tasks/t-3/complete', (_) => const _Reply(200, {'ok': true}));
    on('POST', '/api/operator-console/jobs/$_id1/resume', (_) {
      lifecycle = 'In Progress';
      return const _Reply(200, {'ok': true});
    });
    on('POST', '/api/operator-console/jobs/$_id1/issues', (o) {
      if ((o.data as Map)['stopsWork'] == true) lifecycle = 'On Hold';
      return const _Reply(200, {'issueId': 'ISS-9'});
    });
  }

  Map<String, Object?> _detail() => {
    'jobOrderId': _id1,
    'jobOrderNo': 'JOB-00438',
    'jobName': 'Trolley_01 assembly',
    'productCode': 'TRL',
    'productName': 'Trolley',
    'lifecycle': lifecycle,
    'currentStage': {
      'id': 'st-2',
      'stageNo': 2,
      'stageName': 'PCB Loading',
      'status': stageStatus,
      'stationId': 'ST-01',
      'arrivedAt': '2026-09-25T06:00:00Z',
      'tasks': [
        {
          'id': 't-1',
          'taskName': 'Verify carrier & tag',
          'completedAt': stageStatus == 'In Progress' ? '2026-09-25T06:10:00Z' : null,
        },
        {'id': 't-2', 'taskName': 'Install sub assets', 'completedAt': null},
        {'id': 't-3', 'taskName': 'Tighten mounts', 'completedAt': taskDone ? '2026-09-25T06:20:00Z' : null},
        {'id': 't-4', 'taskName': 'Quality check', 'completedAt': null},
      ],
    },
    'stages': [
      {'stageNo': 1, 'stageName': 'Receive', 'status': 'Completed', 'stationId': 'ST-00'},
      {'stageNo': 2, 'stageName': 'PCB Loading', 'status': stageStatus, 'stationId': 'ST-01'},
      {'stageNo': 3, 'stageName': 'Test', 'status': 'Pending', 'stationId': 'ST-02'},
    ],
    'items': [
      {
        'wipItemNo': 'WIP-0001',
        'itemDescription': 'Trolley_01',
        'barcode': 'c30000a3f570',
        'carrierId': 'CAR-1',
        'lastLocationName': 'ZONE_1',
      },
    ],
  };
}

class _SignedIn extends SessionNotifier {
  @override
  SessionState build() => super.build().copyWith(loggedIn: true, rememberMe: true);
}

ProviderContainer _container(_WipFake fake, {List<Override> more = const []}) {
  final dio = Dio(BaseOptions(baseUrl: 'http://wip.test'))..httpClientAdapter = fake;
  final c = ProviderContainer(overrides: [wipDioProvider.overrideWithValue(dio), ...more]);
  addTearDown(c.dispose);
  return c;
}

/// Reads the notifier and waits until the first load finished.
Future<WipNotifier> _loaded(ProviderContainer c) async {
  c.read(wipProvider);
  for (var i = 0; i < 200 && c.read(wipProvider).status == WipLoadStatus.loading; i++) {
    await Future<void>.delayed(Duration.zero);
  }
  return c.read(wipProvider.notifier);
}

Future<void> _settle(ProviderContainer c, bool Function() done) async {
  for (var i = 0; i < 200 && !done(); i++) {
    await Future<void>.delayed(Duration.zero);
  }
}

void main() {
  setUp(() {
    debugWipApiMode = true;
    DemoClock.frozen = true;
    SharedPreferences.setMockInitialValues({});
  });
  tearDown(() {
    debugWipApiMode = null;
    DemoClock.frozen = false;
  });

  group('WIP_DATA_MODE', () {
    test('every env file defaults to demo', () {
      // The 4 env files are read as text by test/licence_test.dart too; here only the new keys.
      for (final f in ['api_demo', 'api_dev', 'api_live', 'api_old_26']) {
        final j = jsonDecode(_read('env/$f.json')) as Map<String, dynamic>;
        expect(j['WIP_DATA_MODE'], 'demo', reason: f);
        expect(j['WIP_BASE_URL'], isNotEmpty, reason: f);
      }
    });

    test('demo is the default; api only when switched on', () {
      debugWipApiMode = null;
      expect(wipApiMode, isFalse);
      debugWipApiMode = true;
      expect(wipApiMode, isTrue);
    });
  });

  group('mapping of every response', () {
    test('stations: active ones only, name + work center + line', () async {
      final c = _container(_WipFake());
      final s = await c.read(apiWipRepositoryProvider).stations();
      expect(s.map((x) => x.code), ['ST-01', 'ST-02']);
      expect(s.first.label, 'Assembly 1');
      expect(s.first.workCenter, 'Assembly');
      expect(s.first.line, 'Line 01');
    });

    test('station jobs: job order no. is the id, badge from lifecycle + arrival', () async {
      final c = _container(_WipFake());
      final jobs = await c.read(apiWipRepositoryProvider).stationJobs('ST-01');
      expect(jobs.map((j) => j.id), ['JOB-00438', 'JOB-00439']);
      expect(jobs[0].serverId, _id1);
      expect(jobs[0].serverStageNo, 2);
      expect(jobs[0].operation, 'PCB Loading');
      expect(jobs[0].status, WipJobStatus.inProgress);
      expect(jobs[1].status, WipJobStatus.awaiting); // Released, not arrived at the station
      expect(jobs[0].detailLoaded, isFalse);
    });

    test('job-orders list: asset from linkedAssets, completed = done', () async {
      final c = _container(_WipFake());
      final jobs = await c.read(apiWipRepositoryProvider).jobOrders(search: 'JOB', status: 'In Progress');
      expect(jobs.length, 2);
      expect(jobs[0].assetCode, 'AR000001');
      expect(jobs[1].status, WipJobStatus.done);
      final q = (c.read(apiWipRepositoryProvider).client.dio.httpClientAdapter as _WipFake).requests.last.uri.query;
      expect(q, contains('search=JOB'));
      expect(q, contains('status=In'));
    });

    test('job detail: stages, tasks by kind, item, permits as checks, activity', () async {
      final fake = _WipFake()..permitsOk = false;
      final c = _container(fake);
      final repo = c.read(apiWipRepositoryProvider);
      final base = (await repo.stationJobs('ST-01')).first;
      final j = await repo.jobDetail(base, stationCode: 'ST-01');
      expect(j.detailLoaded, isTrue);
      expect(j.assetName, 'Trolley_01');
      expect(j.tag, 'c30000a3f570');
      expect(j.carrierId, 'CAR-1');
      expect(j.stages.map((s) => s.status), [StageStatus.complete, StageStatus.current, StageStatus.pending]);
      expect(j.tasks.map((t) => t.kind), [
        WipTaskKind.verify,
        WipTaskKind.material,
        WipTaskKind.execute,
        WipTaskKind.quality,
      ]);
      expect(j.stages[1].taskCount, 4);
      expect(j.nextStation, 'ST-02');
      expect(j.stageStarted, isFalse);
      // permit line not satisfied = the stage cannot start
      expect(j.requiredChecksPass, isFalse);
      expect(j.checks.any((x) => x.label == 'Hot work permit' && !x.passes), isTrue);
      expect(j.activity.length, 2);
      expect(j.activity.first.text, 'StageArrived'); // oldest first
    });

    test('alert feed', () async {
      final c = _container(_WipFake());
      final f = await c.read(apiWipRepositoryProvider).alertFeed();
      expect(f.single.title, 'Torque out of range');
      expect(f.single.severity, 'High');
    });

    test('status rules', () {
      expect(ApiWipRepository.statusOf('On Hold', 'In Progress', arrived: true), WipJobStatus.onHold);
      expect(ApiWipRepository.statusOf('Blocked', null, arrived: true), WipJobStatus.onHold);
      expect(ApiWipRepository.statusOf('Released', 'Queued', arrived: true), WipJobStatus.ready);
      expect(ApiWipRepository.statusOf('Released', 'Pending', arrived: false), WipJobStatus.awaiting);
      expect(ApiWipRepository.statusOf('Closed', null, arrived: true), WipJobStatus.done);
    });
  });

  group('the notifier in API mode', () {
    test('first load: stations, station jobs + job orders merged, feed; nothing from the demo repository', () async {
      final c = _container(_WipFake());
      await _loaded(c);
      final d = c.read(wipProvider);
      expect(d.status, WipLoadStatus.ready);
      expect(d.stations.length, 2);
      expect(d.stationCode, isNull); // nothing chosen yet: job orders only
      expect(d.jobs.map((j) => j.id), ['JOB-00438', 'JOB-00436']);
      expect(d.alerts, 1);
      expect(d.job('JOB-00440'), isNull); // a demo job id never appears
    });

    test('station picker: remembered locally and its jobs listed', () async {
      final fake = _WipFake();
      final c = _container(fake);
      final n = await _loaded(c);
      await n.selectStation('ST-01');
      expect(c.read(wipProvider).stationCode, 'ST-01');
      expect(c.read(wipProvider).jobs.map((j) => j.id), containsAll(['JOB-00438', 'JOB-00439', 'JOB-00436']));
      expect((await SharedPreferences.getInstance()).getString('wip.station'), 'ST-01');
      // A new session picks it up again.
      final c2 = _container(fake);
      await _loaded(c2);
      expect(c2.read(wipProvider).stationCode, 'ST-01');
      expect(fake.calls('GET', '/api/operator-console/stations/ST-01/jobs').length, greaterThanOrEqualTo(2));
    });

    test('scan: resolve → job, POST scan with station + stage', () async {
      final fake = _WipFake();
      final c = _container(fake);
      final n = await _loaded(c);
      await n.selectStation('ST-01');
      final job = await n.resolve('c30000a3f570');
      expect(job?.id, 'JOB-00438');
      expect(await n.resolve('zzz'), isNull); // 404 {message "No WIP item…"} = unknown item, NOT "service missing"
      expect(c.read(wipProvider).status, WipLoadStatus.ready);
      await n.scanItem('JOB-00438', 'c30000a3f570');
      final body = fake.bodies['POST /api/operator-console/jobs/$_id1/scan'] as Map;
      expect(body['identifier'], 'c30000a3f570');
      expect(body['stationId'], 'ST-01');
      expect(body['stageNo'], 2);
    });

    test('start stage → POST .../stages/2/start, server truth read back; complete → POST .../complete', () async {
      final fake = _WipFake();
      final c = _container(fake);
      final n = await _loaded(c);
      await n.selectStation('ST-01');
      n.loadDetail('JOB-00438');
      await _settle(c, () => c.read(wipProvider).job('JOB-00438')!.detailLoaded);
      expect(c.read(wipProvider).job('JOB-00438')!.stageStarted, isFalse);
      expect(n.startStage('JOB-00438'), isTrue);
      await _settle(c, () => fake.calls('POST', '/api/operator-console/jobs/$_id1/stages/2/start').isNotEmpty);
      expect(fake.calls('POST', '/api/operator-console/jobs/$_id1/stages/2/start').length, 1);
      await _settle(c, () => fake.calls('GET', '/api/operator-console/jobs/$_id1').length >= 2);
      final j = c.read(wipProvider).job('JOB-00438')!;
      expect(j.stageStarted, isTrue);
      expect(j.tasks.first.done, isTrue); // "Verify" completed by the server when the stage started
    });

    test('hand over → POST .../stages/2/complete', () async {
      final fake = _WipFake()..stageStatus = 'In Progress';
      final c = _container(fake);
      final n = await _loaded(c);
      n.loadDetail('JOB-00438');
      await _settle(c, () => c.read(wipProvider).job('JOB-00438')!.detailLoaded);
      // not all tasks done: refused locally before anything is sent
      expect(n.confirmHandover('JOB-00438', 'ST-02'), isNotNull);
      expect(fake.calls('POST', '/api/operator-console/jobs/$_id1/stages/2/complete'), isEmpty);
    });

    test('issue that blocks → POST .../issues stopsWork, job On Hold (server too); Resume → POST resume', () async {
      final fake = _WipFake();
      final c = _container(fake);
      final n = await _loaded(c);
      n.loadDetail('JOB-00438');
      await _settle(c, () => c.read(wipProvider).job('JOB-00438')!.detailLoaded);
      n.reportIssue(
        'JOB-00438',
        type: 'Material shortage',
        severity: IssueSeverity.high,
        description: 'No screws',
        blocksTask: true,
      );
      expect(c.read(wipProvider).job('JOB-00438')!.status, WipJobStatus.onHold); // at once
      await _settle(c, () => fake.calls('POST', '/api/operator-console/jobs/$_id1/issues').isNotEmpty);
      final body = fake.bodies['POST /api/operator-console/jobs/$_id1/issues'] as Map;
      expect(body['title'], 'Material shortage');
      expect(body['severity'], 'High');
      expect(body['stopsWork'], isTrue);
      expect(body['description'], 'No screws');
      // the read-back keeps it On Hold because the server says so
      await _settle(c, () => fake.calls('GET', '/api/operator-console/jobs/$_id1').length >= 2);
      expect(fake.lifecycle, 'On Hold');
      expect(c.read(wipProvider).job('JOB-00438')!.status, WipJobStatus.onHold);
      n.resumeJob('JOB-00438');
      await _settle(c, () => fake.calls('POST', '/api/operator-console/jobs/$_id1/resume').isNotEmpty);
      await _settle(c, () => fake.calls('GET', '/api/operator-console/jobs/$_id1').length >= 3);
      await _settle(c, () => c.read(wipProvider).job('JOB-00438')!.status == WipJobStatus.inProgress);
      expect(c.read(wipProvider).job('JOB-00438')!.status, WipJobStatus.inProgress);
    });

    test('a refused action (409) shows its message and the job is read again', () async {
      final fake = _WipFake();
      fake.on(
        'POST',
        '/api/operator-console/jobs/$_id1/stages/2/start',
        (_) => const _Reply(409, {'message': 'Permit missing'}),
      );
      final c = _container(fake);
      final n = await _loaded(c);
      n.loadDetail('JOB-00438');
      await _settle(c, () => c.read(wipProvider).job('JOB-00438')!.detailLoaded);
      n.startStage('JOB-00438');
      await _settle(c, () => c.read(wipProvider).actionError != null);
      expect(c.read(wipProvider).actionError, 'Permit missing');
      expect(c.read(wipProvider).status, WipLoadStatus.ready);
    });
  });

  group('WIP service not available (404 / 403): no crash, no demo data', () {
    for (final status in [404, 403]) {
      test('$status on stations → unavailable, empty lists', () async {
        final fake = _WipFake(seeded: false)
          ..on('GET', '/api/work-centers/stations', (_) => _Reply(status, {'message': 'x'}));
        final c = _container(fake);
        await _loaded(c);
        final d = c.read(wipProvider);
        expect(d.status, WipLoadStatus.unavailable);
        expect(d.jobs, isEmpty);
        expect(d.job('JOB-00438'), isNull);
      });
    }

    test('500 → retryable error, still no demo data', () async {
      final fake = _WipFake(seeded: false)
        ..on('GET', '/api/work-centers/stations', (_) => const _Reply(500, {'message': 'boom'}));
      final c = _container(fake);
      await _loaded(c);
      expect(c.read(wipProvider).status, WipLoadStatus.error);
      expect(c.read(wipProvider).jobs, isEmpty);
    });

    testWidgets('screens show "WIP service not available" + Retry', (tester) async {
      tester.view.physicalSize = const Size(1080, 2400);
      tester.view.devicePixelRatio = 3;
      addTearDown(tester.view.reset);
      final fake = _WipFake(seeded: false); // every route 404
      final dio = Dio(BaseOptions(baseUrl: 'http://wip.test'))..httpClientAdapter = fake;
      final c = ProviderContainer(
        overrides: [sessionProvider.overrideWith(_SignedIn.new), wipDioProvider.overrideWithValue(dio)],
      );
      await tester.pumpWidget(UncontrolledProviderScope(container: c, child: const Asset360App()));
      await tester.pump(SplashScreen.duration);
      await tester.pumpAndSettle();
      for (final route in [Routes.wipOps, Routes.wipOpsJobs(), Routes.wipOpsJob('JOB-00438'), Routes.wipOpsScan]) {
        c.read(routerProvider).go(route);
        await tester.pumpAndSettle();
        expect(find.text('WIP service not available'), findsOneWidget, reason: route);
        expect(find.text('Retry'), findsOneWidget, reason: route);
        expect(find.textContaining('Trolley'), findsNothing, reason: route);
        expect(tester.takeException(), isNull);
      }
      final before = fake.requests.length;
      await tester.tap(find.text('Retry'));
      await tester.pumpAndSettle();
      expect(fake.requests.length, greaterThan(before));
      await tester.pumpWidget(const SizedBox());
      c.dispose();
    });

    testWidgets('all 12 screens render API data without overflow (light + dark)', (tester) async {
      tester.view.physicalSize = const Size(1080, 2400);
      tester.view.devicePixelRatio = 3;
      addTearDown(tester.view.reset);
      final fake = _WipFake();
      final dio = Dio(BaseOptions(baseUrl: 'http://wip.test'))..httpClientAdapter = fake;
      final c = ProviderContainer(
        overrides: [
          sessionProvider.overrideWith(_SignedIn.new),
          wipDioProvider.overrideWithValue(dio),
          inventoryDioProvider.overrideWithValue(dio),
        ],
      );
      await tester.pumpWidget(UncontrolledProviderScope(container: c, child: const Asset360App()));
      await tester.pump(SplashScreen.duration);
      await tester.pumpAndSettle();
      c.read(routerProvider).go(Routes.wipOps);
      await tester.pumpAndSettle();
      await tester.tap(find.byKey(const ValueKey('wip-station-picker')));
      await tester.pumpAndSettle();
      await tester.tap(find.byKey(const ValueKey('wip-station-ST-01')));
      await tester.pumpAndSettle();
      const id = 'JOB-00438';
      final routes = [
        Routes.wipOps,
        Routes.wipOpsJobs(),
        Routes.wipOpsScan,
        Routes.wipOpsJob(id),
        Routes.wipOpsReadiness(id),
        Routes.wipOpsExecute(id),
        Routes.wipOpsMaterial(id),
        Routes.wipOpsQuality(id),
        Routes.wipOpsIssue(id),
        Routes.wipOpsProgress(id),
        Routes.wipOpsTrace(job: id),
        Routes.wipOpsHandover(id),
      ];
      for (final dark in [false, true]) {
        AppColors.dark = dark;
        for (final r in routes) {
          c.read(routerProvider).go(r);
          await tester.pumpAndSettle();
          expect(find.text('WIP service not available'), findsNothing, reason: r);
          expect(tester.takeException(), isNull, reason: '$r dark=$dark');
        }
      }
      AppColors.dark = false;
      await tester.pumpWidget(const SizedBox());
      c.dispose();
    });

    testWidgets('works: Workplace shows the station picker; picking a station lists its jobs', (tester) async {
      tester.view.physicalSize = const Size(1080, 2400);
      tester.view.devicePixelRatio = 3;
      addTearDown(tester.view.reset);
      final fake = _WipFake();
      final dio = Dio(BaseOptions(baseUrl: 'http://wip.test'))..httpClientAdapter = fake;
      final c = ProviderContainer(
        overrides: [sessionProvider.overrideWith(_SignedIn.new), wipDioProvider.overrideWithValue(dio)],
      );
      await tester.pumpWidget(UncontrolledProviderScope(container: c, child: const Asset360App()));
      await tester.pump(SplashScreen.duration);
      await tester.pumpAndSettle();
      c.read(routerProvider).go(Routes.wipOps);
      await tester.pumpAndSettle();
      expect(find.text('Choose a station'), findsOneWidget);
      expect(find.text('Demo – not saved to server'), findsNothing);
      await tester.tap(find.byKey(const ValueKey('wip-station-picker')));
      await tester.pumpAndSettle();
      expect(find.text('Test bench'), findsOneWidget);
      expect(find.text('Retired'), findsNothing);
      await tester.tap(find.byKey(const ValueKey('wip-station-ST-01')));
      await tester.pumpAndSettle();
      expect(find.text('Assembly 1'), findsOneWidget);
      expect(c.read(wipProvider).stationCode, 'ST-01');
      expect(tester.takeException(), isNull);
      await tester.pumpWidget(const SizedBox());
      c.dispose();
    });
  });

  group(
    'WIP WIP-update calls (operator-console extras, quality gates, issue / progress attachments, trace, blink)',
    () {
      const gate = {
        'gateCode': 'QG-01',
        'gateName': 'PCB gate',
        'stage': 'PCB Loading',
        'station': 'ST-01',
        'checks': [
          {'parameter': 'Visual damage', 'kind': 'Visual', 'defectCode': 'D-VIS'},
          {'parameter': 'Torque', 'kind': 'Numeric', 'min': 45, 'max': 55, 'unit': 'Nm'},
        ],
      };

      void extras(_WipFake f) {
        f.on(
          'GET',
          '/api/operator-console/options',
          (_) => const _Reply(200, {
            'rejectReasons': ['Solder bridge'],
            'issueTypes': [
              {'value': 'Material shortage', 'label': 'Material shortage', 'wipIssueType': 'Material Issue'},
              {'value': 'Tooling issue', 'label': 'Tooling issue'},
            ],
            'holdReasons': ['Machine fault'],
            'severities': ['Low', 'Medium', 'High', 'Critical'],
          }),
        );
        f.on(
          'GET',
          '/api/operator-console/stations/ST-01/events',
          (_) => const _Reply(200, [
            {
              'time': '2026-09-25T06:30:00Z',
              'text': 'Stage started · PCB Loading · JOB-00438',
              'jobOrderNo': 'JOB-00438',
            },
            {'time': '2026-09-25T06:31:00Z', 'text': 'Other job event', 'jobOrderNo': 'JOB-00439'},
          ]),
        );
        f.on(
          'GET',
          '/api/progress-logs/jobs/$_id1/detail',
          (_) => const _Reply(200, {
            'entries': [
              {'timestamp': '2026-09-25T06:40:00Z', 'progressPercentage': 40, 'remarks': 'Boards loaded'},
            ],
            'attachments': <Object?>[],
          }),
        );
        f.on(
          'GET',
          '/api/operator-console/jobs/$_id1/materials',
          (_) => const _Reply(200, [
            {'code': 'CPU-1', 'name': 'CPU board', 'batch': 'B-77', 'uom': 'pcs', 'issued': 2, 'consumed': 0},
            {'code': 'PSU-1', 'name': 'Power supply', 'batch': null, 'uom': 'pcs', 'issued': 1, 'consumed': 1},
          ]),
        );
        f.on('GET', '/api/quality-gates/gates', (_) => const _Reply(200, [gate]));
      }

      Future<(ProviderContainer, _WipFake, _WipFake, WipNotifier)> loaded({bool withExtras = true}) async {
        final fake = _WipFake();
        if (withExtras) extras(fake);
        fake.on('GET', '/api/quality-gates/inspections', (_) => const _Reply(200, {'items': <Object?>[]}));
        fake.on(
          'POST',
          '/api/quality-gates/inspections',
          (_) => const _Reply(201, {'id': 'insp1', 'inspectionNo': 'QI-1'}),
        );
        fake.on('PUT', '/api/quality-gates/inspections/insp1/progress', (_) => const _Reply(200, {'id': 'insp1'}));
        fake.on(
          'POST',
          '/api/quality-gates/inspections/insp1/decision',
          (_) => const _Reply(200, {'id': 'insp1', 'inspectionNo': 'QI-1', 'result': 'Pass'}),
        );
        fake.on(
          'GET',
          '/api/quality-gates/defect-codes',
          (_) => const _Reply(200, [
            {'code': 'D-ANY', 'name': 'Any'},
          ]),
        );
        fake.on('POST', '/api/operator-console/jobs/$_id1/tasks/t-4/complete', (_) => const _Reply(200, {'ok': true}));
        fake.on(
          'POST',
          '/api/operator-console/jobs/$_id1/issues',
          (_) => const _Reply(200, {'id': 'iss-mongo-1', 'issueId': 'ISS-0042'}),
        );
        fake.on('POST', '/api/wip-issues/iss-mongo-1/attachments', (_) => const _Reply(200, {'ok': true}));
        fake.on('POST', '/api/progress-logs/jobs/$_id1/attachments', (_) => const _Reply(201, {'id': 'att1'}));
        final media = _WipFake(seeded: false)
          ..on(
            'POST',
            '/api/media/upload',
            (_) => const _Reply(200, {'url': 'http://media.test/uploads/wip-evidence/a.jpg'}),
          );
        final mediaDio = Dio(BaseOptions(baseUrl: 'http://media.test'))..httpClientAdapter = media;
        final c = _container(
          fake,
          more: [mediaApiProvider.overrideWithValue(MediaApi(ApiClient(mediaDio, checkConfig: false)))],
        );
        final n = await _loaded(c);
        return (c, fake, media, n);
      }

      Future<WipNotifier> withDetail(ProviderContainer c, WipNotifier n) async {
        await n.selectStation('ST-01');
        n.loadDetail('JOB-00438');
        await _settle(c, () => c.read(wipProvider).job('JOB-00438')!.detailLoaded);
        return n;
      }

      File photo() {
        final f = File('${Directory.systemTemp.path}/wip_test_photo_${DateTime.now().microsecondsSinceEpoch}.jpg')
          ..writeAsBytesSync([1, 2, 3]);
        addTearDown(() => f.existsSync() ? f.deleteSync() : null);
        return f;
      }

      test('operator-console/options → drop-down lists, kept in the state after a refresh', () async {
        final (c, fake, _, _) = await loaded();
        final o = c.read(wipProvider).options!;
        expect(o.issueTypes, ['Material shortage', 'Tooling issue']);
        expect(o.severities, ['Low', 'Medium', 'High', 'Critical']);
        expect(o.holdReasons, ['Machine fault']);
        expect(o.rejectReasons, ['Solder bridge']);
        expect(fake.calls('GET', '/api/operator-console/options'), hasLength(1));
      });

      test('no options route (older server) = no options, service still available', () async {
        final (c, _, _, _) = await loaded(withExtras: false);
        expect(c.read(wipProvider).options, isNull);
        expect(c.read(wipProvider).status, WipLoadStatus.ready);
      });

      test(
        'job detail: station events (this job only) + progress entries make the activity; materials and gate loaded',
        () async {
          final (c, fake, _, n) = await loaded();
          await withDetail(c, n);
          final j = c.read(wipProvider).job('JOB-00438')!;
          expect(j.activity.map((a) => a.text), [
            'Stage started · PCB Loading · JOB-00438',
            'Progress 40% · Boards loaded',
          ]);
          expect(
            fake.calls('GET', '/api/operator-console/stations/ST-01/events').first.uri.queryParameters['limit'],
            '50',
          );
          expect(j.qcGateCode, 'QG-01');
          expect(j.qcChecks.map((q) => (q.text, q.numeric)), [('Visual damage', false), ('Torque', true)]);
          expect(j.qcChecks.last.inSpec(50), isTrue);
          expect(j.qcChecks.last.inSpec(60), isFalse);
          expect(j.subAssets.map((p) => (p.code, p.installed)), [('CPU-1', false), ('PSU-1', true)]);
        },
      );

      test(
        'every extra missing (404 from a gateway without the routes) → plain detail, service still available',
        () async {
          final (c, _, _, n) = await loaded(withExtras: false);
          await withDetail(c, n);
          final j = c.read(wipProvider).job('JOB-00438')!;
          expect(c.read(wipProvider).status, WipLoadStatus.ready);
          expect(j.detailLoaded, isTrue);
          expect(j.subAssets, isEmpty);
          expect(j.qcChecks, isEmpty);
          expect(j.activity.map((a) => a.text), ['StageArrived', 'c30000a3f570']);
        },
      );

      test('materials: jobs/{id}/materials first, else material-requirements/jobs/{jobId}, else empty', () async {
        final fake = _WipFake(seeded: false);
        final dio = Dio(BaseOptions(baseUrl: 'http://wip.test'))..httpClientAdapter = fake;
        final repo = ApiWipRepository(ApiClient(dio, checkConfig: false));
        expect(await repo.jobMaterials(_id1), isEmpty); // both 404
        fake.on(
          'GET',
          '/api/material-requirements/jobs/$_id1',
          (_) => const _Reply(200, {
            'job': {'id': _id1},
            'lines': [
              {
                'materialCode': 'SCR-1',
                'description': 'Screw',
                'uom': 'pcs',
                'required': 8,
                'issued': 8,
                'consumed': 3,
              },
            ],
          }),
        );
        final bom = await repo.jobMaterials(_id1);
        expect(bom.single.code, 'SCR-1');
        expect(bom.single.quantity, 8);
        expect(bom.single.installed, isFalse); // 3 of 8 consumed
        fake.on(
          'GET',
          '/api/operator-console/jobs/$_id1/materials',
          (_) => const _Reply(200, [
            {'code': 'CPU-1', 'name': 'CPU board', 'batch': 'B-77', 'issued': 2, 'consumed': 0},
          ]),
        );
        expect((await repo.jobMaterials(_id1)).single.code, 'CPU-1'); // console list wins
        // an empty console list falls back to the requirements
        fake.on('GET', '/api/operator-console/jobs/$_id1/materials', (_) => const _Reply(200, <Object?>[]));
        expect((await repo.jobMaterials(_id1)).single.code, 'SCR-1');
      });

      test(
        'Confirm install keeps working: consume with itemCode / serial; installed part survives the re-read',
        () async {
          final (c, fake, _, n) = await loaded();
          await withDetail(c, n);
          n.confirmInstall('JOB-00438', 'CPU-1', 'SN-1', 1);
          await _settle(c, () => fake.calls('POST', '/api/operator-console/jobs/$_id1/consume').isNotEmpty);
          expect((fake.bodies['POST /api/operator-console/jobs/$_id1/consume'] as Map)['itemCode'], 'CPU-1');
          await _settle(c, () => fake.calls('GET', '/api/operator-console/jobs/$_id1').length >= 3);
          final cpu = c.read(wipProvider).job('JOB-00438')!.subAssets.firstWhere((p) => p.code == 'CPU-1');
          expect(cpu.installed, isTrue);
          expect(cpu.serial, 'SN-1');
        },
      );

      test(
        'quality: Pass → create inspection, PUT progress (visual + numeric + evidence), POST decision, complete task',
        () async {
          final (c, fake, media, n) = await loaded();
          await withDetail(c, n);
          final job = c.read(wipProvider).job('JOB-00438')!;
          n.submitQuality(
            job.id,
            answers: {'gate0': true, 'gate1': true},
            measured: {'gate1': '50'},
            notes: 'All good',
            photos: [photo().path],
          );
          await _settle(c, () => fake.calls('POST', '/api/operator-console/jobs/$_id1/tasks/t-4/complete').isNotEmpty);
          final q = fake.calls('GET', '/api/quality-gates/inspections').single.uri.queryParameters;
          expect(q, containsPair('jobOrderNo', 'JOB-00438'));
          expect(q, containsPair('gate', 'QG-01'));
          expect(q, containsPair('result', 'Pending'));
          expect((fake.bodies['POST /api/quality-gates/inspections'] as Map)['gateCode'], 'QG-01');
          expect((fake.bodies['POST /api/quality-gates/inspections'] as Map)['jobOrderId'], _id1);
          final prog = fake.bodies['PUT /api/quality-gates/inspections/insp1/progress'] as Map;
          expect(prog['checks'], [
            {'index': 0, 'visual': 'Pass'},
            {'index': 1, 'measured': '50'},
          ]);
          expect(prog['evidence'], ['http://media.test/uploads/wip-evidence/a.jpg']);
          final dec = fake.bodies['POST /api/quality-gates/inspections/insp1/decision'] as Map;
          expect(dec['decision'], 'Pass');
          expect(dec['remarks'], 'All good');
          expect(dec.containsKey('ncr'), isFalse);
          expect((fake.bodies['POST /api/operator-console/jobs/$_id1/tasks/t-4/complete'] as Map)['result'], 'Pass');
          expect(media.calls('POST', '/api/media/upload'), hasLength(1));
        },
      );

      test('quality: out of spec → Fail decision with an NCR (defect code of the failed line, quantity 1)', () async {
        final (c, fake, _, n) = await loaded();
        await withDetail(c, n);
        n.submitQuality(
          'JOB-00438',
          answers: {'gate0': false, 'gate1': false},
          measured: {'gate1': '70'},
          notes: '',
          photos: const [],
        );
        await _settle(c, () => fake.calls('POST', '/api/operator-console/jobs/$_id1/tasks/t-4/complete').isNotEmpty);
        final dec = fake.bodies['POST /api/quality-gates/inspections/insp1/decision'] as Map;
        expect(dec['decision'], 'Fail');
        expect((dec['ncr'] as Map)['defectCode'], 'D-VIS');
        expect((dec['ncr'] as Map)['quantity'], 1);
        expect((fake.bodies['POST /api/operator-console/jobs/$_id1/tasks/t-4/complete'] as Map)['result'], 'Fail');
      });

      test(
        'quality: an existing Pending inspection is reused; no gate for the stage → only the task is completed',
        () async {
          final (c, fake, _, n) = await loaded();
          fake.on(
            'GET',
            '/api/quality-gates/inspections',
            (_) => const _Reply(200, {
              'items': [
                {'id': 'insp1'},
              ],
            }),
          );
          await withDetail(c, n);
          n.submitQuality(
            'JOB-00438',
            answers: {'gate0': true},
            measured: {'gate1': '50'},
            notes: '',
            photos: const [],
          );
          await _settle(c, () => fake.calls('POST', '/api/operator-console/jobs/$_id1/tasks/t-4/complete').isNotEmpty);
          expect(fake.calls('POST', '/api/quality-gates/inspections'), isEmpty);

          final (c2, fake2, _, n2) = await loaded(withExtras: false); // no gates route
          await withDetail(c2, n2);
          n2.submitQuality('JOB-00438', answers: {'seated': true}, notes: '', photos: const []);
          await _settle(
            c2,
            () => fake2.calls('POST', '/api/operator-console/jobs/$_id1/tasks/t-4/complete').isNotEmpty,
          );
          expect(fake2.calls('GET', '/api/quality-gates/inspections'), isEmpty);
          expect(fake2.calls('PUT', '/api/quality-gates/inspections/insp1/progress'), isEmpty);
        },
      );

      test('issue: created, server number read back, photo → Media upload → wip-issues/{id}/attachments', () async {
        final (c, fake, media, n) = await loaded();
        await withDetail(c, n);
        n.reportIssue(
          'JOB-00438',
          type: 'Tooling issue',
          severity: IssueSeverity.high,
          description: 'Bit snapped',
          blocksTask: false,
          photos: [photo().path],
        );
        await _settle(c, () => fake.calls('POST', '/api/wip-issues/iss-mongo-1/attachments').isNotEmpty);
        expect(
          (fake.bodies['POST /api/wip-issues/iss-mongo-1/attachments'] as Map)['fileName'],
          'http://media.test/uploads/wip-evidence/a.jpg',
        );
        expect(media.calls('POST', '/api/media/upload'), hasLength(1));
        expect(c.read(wipProvider).issues.single.id, 'ISS-0042');
        expect(c.read(wipProvider).job('JOB-00438')!.issueIds, contains('ISS-0042'));
      });

      test('issue without a photo makes no upload and no attachment call; a failed upload is reported', () async {
        final (c, fake, media, n) = await loaded();
        await withDetail(c, n);
        n.reportIssue(
          'JOB-00438',
          type: 'Tooling issue',
          severity: IssueSeverity.low,
          description: 'x',
          blocksTask: false,
        );
        await _settle(c, () => fake.calls('POST', '/api/operator-console/jobs/$_id1/issues').isNotEmpty);
        await _settle(c, () => fake.calls('GET', '/api/operator-console/jobs/$_id1').length >= 3);
        expect(media.requests, isEmpty);
        expect(fake.calls('POST', '/api/wip-issues/iss-mongo-1/attachments'), isEmpty);
        media.on('POST', '/api/media/upload', (_) => const _Reply(500, {'message': 'disk full'}));
        n.reportIssue(
          'JOB-00438',
          type: 'Tooling issue',
          severity: IssueSeverity.low,
          description: 'y',
          blocksTask: false,
          photos: [photo().path],
        );
        await _settle(c, () => c.read(wipProvider).actionError != null);
        expect(c.read(wipProvider).actionError, '1 photo could not be uploaded.');
      });

      test(
        'progress evidence → Media upload → POST progress-logs/jobs/{id}/attachments (kept for each photo)',
        () async {
          final (c, fake, _, n) = await loaded();
          await withDetail(c, n);
          n.submitUpdate('JOB-00438', note: 'Boards loaded', evidence: [photo().path, photo().path]);
          await _settle(c, () => fake.calls('POST', '/api/progress-logs/jobs/$_id1/attachments').length == 2);
          final b = fake.bodies['POST /api/progress-logs/jobs/$_id1/attachments'] as Map;
          expect(b['url'], 'http://media.test/uploads/wip-evidence/a.jpg');
          expect(b['fileName'], 'a.jpg');
          expect(b['label'], 'Evidence JOB-00438');
          // note only: nothing is uploaded
          final before = fake.calls('POST', '/api/progress-logs/jobs/$_id1/attachments').length;
          n.submitUpdate('JOB-00438', note: 'again', evidence: const []);
          await Future<void>.delayed(Duration.zero);
          expect(fake.calls('POST', '/api/progress-logs/jobs/$_id1/attachments').length, before);
        },
      );

      test('traceability: item + job endpoints mapped into sections; a missing item still shows the job', () async {
        final (c, fake, _, n) = await loaded();
        fake.on(
          'GET',
          '/api/traceability/items/c30000a3f570',
          (_) => const _Reply(200, {
            'item': {'id': 'w1'},
            'location': [
              {'eventTime': '2026-09-25T06:00:00Z', 'eventType': 'Arrived', 'stationId': 'ST-01'},
            ],
            'process': [
              {'eventTime': '2026-09-25T06:05:00Z', 'eventType': 'StageStarted', 'stageName': 'PCB Loading'},
            ],
            'material': {
              'inputBatches': ['B-77'],
              'events': <Object?>[],
            },
            'quality': <Object?>[],
            'carrierHistory': [
              {'carrierId': 'CAR-1', 'linkedFrom': '2026-09-25T05:00:00Z', 'isActive': true},
            ],
          }),
        );
        fake.on(
          'GET',
          '/api/traceability/jobs/$_id1',
          (_) => const _Reply(200, {
            'jobOrderNo': 'JOB-00438',
            'inputs': [
              {'itemCode': 'CPU-1', 'batchNo': 'B-77', 'quantity': 2.0, 'unit': 'pcs'},
            ],
            'stages': [
              {'stage': 'PCB Loading', 'events': 3, 'last': '2026-09-25T06:30:00Z'},
            ],
            'outputBatch': 'OB-1',
            'output': {'good': 4, 'reject': 1, 'scrap': 0},
            'serials': [
              {'serialNo': 'MLB-1', 'wipStatus': 'Active', 'qualityStatus': 'Passed'},
            ],
          }),
        );
        final s = await n.trace('JOB-00438', identifier: 'c30000a3f570');
        expect(s.map((x) => x.title), [
          'Location',
          'Process',
          'Material',
          'Carrier history',
          'Inputs',
          'Stages',
          'Output',
          'Serials',
        ]);
        expect(s.firstWhere((x) => x.title == 'Inputs').rows.single.title, 'CPU-1 · batch B-77');
        expect(s.firstWhere((x) => x.title == 'Inputs').rows.single.subtitle, '2 pcs');
        expect(s.firstWhere((x) => x.title == 'Output').rows.single.title, 'Good 4 · Reject 1 · Scrap 0');
        expect(s.firstWhere((x) => x.title == 'Material').rows.first.title, 'Input batch B-77');
        expect(s.firstWhere((x) => x.title == 'Carrier history').rows.single.subtitle, 'Linked now');
        // unknown item identifier (404 {message}) → the job part alone
        final only = await n.trace('JOB-00438', identifier: 'nope');
        expect(only.map((x) => x.title), ['Inputs', 'Stages', 'Output', 'Serials']);
        expect(fake.calls('GET', '/api/traceability/items/nope'), hasLength(1));
      });

      test('traceability: nothing found anywhere → the error is thrown for the screen', () async {
        final (_, _, _, n) = await loaded();
        expect(() => n.trace('JOB-00438', identifier: 'zzz'), throwsA(isA<Exception>()));
      });

      test('blink: 202 → sent (with command no.); 501 → no device gateway; commandState reads the command', () async {
        final (c, fake, _, n) = await loaded();
        fake.on(
          'POST',
          '/api/live-wip/carriers/CAR-1/blink',
          (_) => const _Reply(202, {'accepted': true, 'commandId': 'cmd1', 'commandNo': 'CMD-7', 'state': 'Sent'}),
        );
        expect(await n.blinkCarrier('CAR-1'), 'Trolley LED blinking for 10 s (command CMD-7)');
        expect(fake.calls('POST', '/api/live-wip/carriers/CAR-1/blink').single.uri.queryParameters['seconds'], '10');
        fake.on(
          'POST',
          '/api/live-wip/carriers/CAR-2/blink',
          (_) => const _Reply(501, {'accepted': false, 'message': 'no gateway'}),
        );
        expect(await n.blinkCarrier('CAR-2'), 'No tracker device gateway is configured on this server.');
        fake.on(
          'GET',
          '/api/live-wip/commands/cmd1',
          (_) => const _Reply(200, {'state': 'Acknowledged', 'commandNo': 'CMD-7'}),
        );
        final repo = c.read(apiWipRepositoryProvider);
        expect((await repo.commandState('cmd1'))['state'], 'Acknowledged');
      });

      testWidgets('Blink trolley button shows on the job screen in API mode and sends the blink', (tester) async {
        tester.view.physicalSize = const Size(1080, 2400);
        tester.view.devicePixelRatio = 3;
        addTearDown(tester.view.reset);
        final fake = _WipFake();
        extras(fake);
        fake.on('POST', '/api/live-wip/carriers/CAR-1/blink', (_) => const _Reply(202, {'commandNo': 'CMD-7'}));
        final dio = Dio(BaseOptions(baseUrl: 'http://wip.test'))..httpClientAdapter = fake;
        final c = ProviderContainer(
          overrides: [sessionProvider.overrideWith(_SignedIn.new), wipDioProvider.overrideWithValue(dio)],
        );
        await tester.pumpWidget(UncontrolledProviderScope(container: c, child: const Asset360App()));
        await tester.pump(SplashScreen.duration);
        await tester.pumpAndSettle();
        c.read(routerProvider).go(Routes.wipOpsJob('JOB-00438'));
        await tester.pumpAndSettle();
        expect(find.text('Carrier CAR-1'), findsOneWidget);
        await tester.tap(find.byKey(const ValueKey('wip-blink-trolley')));
        await tester.pumpAndSettle();
        expect(fake.calls('POST', '/api/live-wip/carriers/CAR-1/blink'), hasLength(1));
        expect(find.textContaining('Trolley LED blinking'), findsOneWidget);
        expect(tester.takeException(), isNull);
        await tester.pumpWidget(const SizedBox());
        c.dispose();
      });
    },
  );
}

String _read(String path) => File(path).readAsStringSync();
