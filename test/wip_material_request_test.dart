import 'dart:convert';
import 'dart:typed_data';

import 'package:asset360_mobile/app/app.dart';
import 'package:asset360_mobile/app/router/app_router.dart';
import 'package:asset360_mobile/app/router/routes.dart';
import 'package:asset360_mobile/data/api/api_client.dart' show inventoryDioProvider;
import 'package:asset360_mobile/data/api/api_config.dart';
import 'package:asset360_mobile/data/repositories/session_repository.dart';
import 'package:asset360_mobile/features/wip/data/wip_materials.dart';
import 'package:asset360_mobile/features/wip/data/wip_state.dart';
import 'package:asset360_mobile/features/wip/models/wip_models.dart';
import 'package:asset360_mobile/features/wip/widgets/wip_material_requests.dart';
import 'package:dio/dio.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:shared_preferences/shared_preferences.dart';

const _path = '/api/inventory/integration-wo-wip/wip-material-requests';

/// Answers the Inventory calls with C#-contract-shaped JSON; [fail] replaces every answer.
class _Fake implements HttpClientAdapter {
  final requests = <RequestOptions>[];
  (int, Object)? fail;
  final rows = <Map<String, Object?>>[];

  @override
  Future<ResponseBody> fetch(RequestOptions o, Stream<Uint8List>? requestStream, Future<void>? cancelFuture) async {
    requests.add(o);
    var (status, body) = fail ?? (200, <String, Object?>{'items': rows});
    if (fail == null && o.method == 'POST') {
      final sent = o.data as Map;
      (status, body) = (201, _row('MR-1', 'Pending', reference: sent['referenceNo'] as String));
    }
    return ResponseBody.fromString(
      jsonEncode(body),
      status,
      headers: {
        Headers.contentTypeHeader: ['application/json'],
      },
    );
  }

  @override
  void close({bool force = false}) {}
}

Map<String, Object?> _row(String no, String status, {String reference = 'JOB-00438', String? transactionId}) => {
  'requestNumber': no,
  'referenceNo': reference,
  'itemCode': 'PCB-001',
  'itemName': 'MLB',
  'quantity': 2,
  'status': status,
  'transactionId': transactionId,
  'requiredBy': '2026-09-28T00:00:00Z',
};

ProviderContainer _container(_Fake fake) {
  final dio = Dio(BaseOptions(baseUrl: 'http://inv.test'))..httpClientAdapter = fake;
  final c = ProviderContainer(overrides: [inventoryDioProvider.overrideWithValue(dio)]);
  addTearDown(c.dispose);
  return c;
}

WipJob _job(ProviderContainer c) {
  final was = debugWipApiMode;
  debugWipApiMode = false;
  final demo = ProviderContainer();
  final job = demo.read(wipProvider).job('JOB-00438')!;
  demo.dispose();
  debugWipApiMode = was;
  return job;
}

final _draft = MaterialRequestDraft(
  item: const MaterialItem(id: 'item-1', code: 'PCB-001', label: 'PCB-001 – MLB'),
  quantity: 2,
  requiredBy: DateTime(2026, 9, 28),
  remarks: ' urgent ',
);

class _SignedIn extends SessionNotifier {
  @override
  SessionState build() => super.build().copyWith(loggedIn: true, rememberMe: true);
}

void main() {
  setUp(() => SharedPreferences.setMockInitialValues({}));
  tearDown(() => debugWipApiMode = null);

  test('status mapping: approved with a stock transaction is Issued', () {
    expect(MaterialRequestStatus.of('Pending'), MaterialRequestStatus.pending);
    expect(MaterialRequestStatus.of('Approved'), MaterialRequestStatus.approved);
    expect(MaterialRequestStatus.of('Approved', transactionId: 't1'), MaterialRequestStatus.issued);
    expect(MaterialRequestStatus.of('rejected'), MaterialRequestStatus.rejected);
  });

  test('create sends the job, stage, item and user', () async {
    debugWipApiMode = true;
    final fake = _Fake();
    final c = _container(fake);
    final job = _job(c);
    final error = await c.read(materialRequestsProvider.notifier).create(job, _draft, requestedBy: 'Sam');
    expect(error, isNull);
    final sent = fake.requests.single;
    expect((sent.method, sent.uri.path), ('POST', _path));
    expect(sent.data, {
      'source': 'WIP',
      'referenceNo': 'JOB-00438',
      'assetJob': 'Trolley_01',
      'stage': job.currentStage!.name,
      'itemId': 'item-1',
      'itemCode': 'PCB-001',
      'quantity': 2.0,
      'requiredBy': '2026-09-28T00:00:00Z',
      'requestedBy': 'Sam',
      'remarks': 'urgent',
      'externalReference': startsWith('mobile-'),
    });
    expect(c.read(materialRequestsProvider)['JOB-00438']!.single.number, 'MR-1');
  });

  test('list keeps only this job and maps the statuses', () async {
    debugWipApiMode = true;
    final fake = _Fake()
      ..rows.addAll([
        _row('MR-1', 'Pending'),
        _row('MR-2', 'Approved', transactionId: 't1'),
        _row('MR-3', 'Rejected'),
        _row('MR-4', 'Pending', reference: 'JOB-004380'),
      ]);
    final c = _container(fake);
    expect(await c.read(materialRequestsProvider.notifier).load('JOB-00438'), isNull);
    expect(fake.requests.single.uri.queryParameters['search'], 'JOB-00438');
    final rows = c.read(materialRequestsProvider)['JOB-00438']!;
    expect(rows.map((r) => r.number), ['MR-1', 'MR-2', 'MR-3']);
    expect(rows.map((r) => r.status.label), ['Pending', 'Issued', 'Rejected']);
    expect(rows.first.requiredBy, DateTime(2026, 9, 28));
  });

  test('errors give the server message; a retry reuses the external reference', () async {
    debugWipApiMode = true;
    final fake = _Fake()..fail = (400, {'message': 'Item not found.'});
    final c = _container(fake);
    final n = c.read(materialRequestsProvider.notifier);
    final job = _job(c);
    expect(await n.create(job, _draft, requestedBy: 'Sam'), 'Item not found.');
    fake.fail = (
      400,
      {
        'title': 'One or more validation errors occurred.',
        'errors': {
          'Quantity': ['Quantity must be more than zero.'],
        },
      },
    );
    expect(await n.create(job, _draft, requestedBy: 'Sam'), 'Quantity must be more than zero.');
    expect(fake.requests[1].data['externalReference'], fake.requests[0].data['externalReference']);
    fake.fail = (404, {'message': 'No route'});
    expect(await n.load('JOB-00438'), 'No route');
    expect(c.read(materialRequestsProvider), isEmpty);
  });

  test('demo mode keeps the request in memory and calls nothing', () async {
    debugWipApiMode = false;
    final fake = _Fake();
    final c = _container(fake);
    final n = c.read(materialRequestsProvider.notifier);
    expect(await n.create(_job(c), _draft, requestedBy: 'Sam'), isNull);
    expect(await n.load('JOB-00438'), isNull);
    expect(c.read(materialRequestsProvider)['JOB-00438']!.single.status, MaterialRequestStatus.pending);
    expect(fake.requests, isEmpty);
  });

  testWidgets('a failed send keeps the form and its values; retry closes it', (tester) async {
    debugWipApiMode = true;
    tester.view.physicalSize = const Size(400, 1400);
    tester.view.devicePixelRatio = 1;
    addTearDown(tester.view.reset);
    final fake = _Fake();
    final c = _container(fake);
    final job = _job(c);
    await tester.pumpWidget(
      UncontrolledProviderScope(
        container: c,
        child: MaterialApp(
          home: Scaffold(
            body: Consumer(
              builder: (context, ref, _) => TextButton(
                onPressed: () => requestMaterial(context, ref, job, job.subAssets.first, 1),
                child: const Text('open'),
              ),
            ),
          ),
        ),
      ),
    );
    await tester.tap(find.text('open'));
    await tester.pumpAndSettle();
    final qty = find.byKey(const ValueKey('wip-request-qty'));
    final send = find.byKey(const ValueKey('wip-request-submit'));
    await tester.enterText(qty, '7');
    await tester.enterText(find.byType(TextField).last, 'line stopped');

    fake.fail = (409, {'message': 'Stock is locked.'});
    await tester.tap(send);
    await tester.pumpAndSettle();
    expect(find.text('Stock is locked.'), findsOneWidget);
    expect(find.text('7'), findsOneWidget);
    expect(find.text('line stopped'), findsOneWidget);
    expect(tester.widget<FilledButton>(send).onPressed, isNotNull);

    fake.fail = null;
    await tester.tap(send);
    await tester.pumpAndSettle();
    expect(send, findsNothing);
    final posts = fake.requests.where((r) => r.method == 'POST').toList();
    expect(posts, hasLength(2));
    expect(posts.last.data['quantity'], 7.0);
    expect(posts.last.data['remarks'], 'line stopped');
    expect(posts.last.data['externalReference'], posts.first.data['externalReference']);
    await tester.pumpWidget(const SizedBox());
    await tester.pump(const Duration(seconds: 10));
  });

  testWidgets('demo screen: a mismatch offers "Request material" and the request is listed', (tester) async {
    debugWipApiMode = false;
    tester.view.physicalSize = const Size(400, 1800);
    tester.view.devicePixelRatio = 1;
    addTearDown(tester.view.reset);
    final c = ProviderContainer(overrides: [sessionProvider.overrideWith(_SignedIn.new)]);
    c.read(wipProvider.notifier).startStage('JOB-00438');
    await tester.pumpWidget(UncontrolledProviderScope(container: c, child: const Asset360App()));
    await tester.pump(const Duration(seconds: 3));
    c.read(routerProvider).go(Routes.wipOpsMaterial('JOB-00438'));
    await tester.pumpAndSettle();
    final button = find.byKey(const ValueKey('wip-request-material'));
    expect(button, findsNothing);
    await tester.enterText(find.byKey(const ValueKey('wip-serial-field')), 'WRONG-1');
    await tester.pumpAndSettle();
    await tester.tap(button);
    await tester.pumpAndSettle();
    await tester.tap(find.byKey(const ValueKey('wip-request-submit')));
    await tester.pumpAndSettle();
    expect(find.text('Pending'), findsOneWidget);
    expect(c.read(materialRequestsProvider)['JOB-00438']!.single.itemCode, 'PCB-001');
    expect(tester.takeException(), isNull);
    await tester.pumpWidget(const SizedBox());
    c.dispose();
    await tester.pump(const Duration(seconds: 10));
  });
}
