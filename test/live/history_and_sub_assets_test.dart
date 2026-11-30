import 'dart:convert';
import 'dart:typed_data';

import 'package:asset360_mobile/app/app.dart';
import 'package:asset360_mobile/app/router/app_router.dart';
import 'package:asset360_mobile/app/router/routes.dart';
import 'package:asset360_mobile/data/api/api_config.dart';
import 'package:asset360_mobile/data/api/auth_models.dart';
import 'package:asset360_mobile/data/api/token_store.dart';
import 'package:asset360_mobile/data/repositories/auth_repository.dart';
import 'package:asset360_mobile/data/repositories/tracking_live_repository.dart' show PlanImage, planImageProvider;
import 'package:asset360_mobile/data/repositories/network_repository.dart';
import 'package:asset360_mobile/data/repositories/session_repository.dart';
import 'package:asset360_mobile/features/auth/splash_screen.dart';
import 'package:asset360_mobile/features/more/tracking/live/rtl/rtl_view.dart' show RealTimeLocationView;
import 'package:dio/dio.dart' show RequestOptions;
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';

import 'fake_asset_backend.dart';
import 'rtl_samples.dart';
import 'tracking_samples.dart';

class _AuthIn extends AuthNotifier {
  @override
  AuthState build() => AuthSignedIn(
    user: const CurrentUser(fullName: 'Demo User', clientId: 'CLT-1001', tenantId: 'TENANT-DEFAULT'),
    tokens: TokenPair(accessToken: 'tok-1', refreshToken: 'r-1', expiresAt: DateTime.now().add(const Duration(hours: 1))),
    rememberMe: false,
  );
}

class _SignedIn extends SessionNotifier {
  @override
  SessionState build() => super.build().copyWith(loggedIn: true, rememberMe: true);
}

const _history = {
  'assetRegistrationId': 'AR000001',
  'assetCode': 'TAG-0001',
  'assetName': 'Diesel Generator 500 kVA',
  'tagIds': ['C30000A3F570'],
  'gatewayCount': 2,
  'zoneCount': 3,
  'movementCount': 2,
  'readingCount': 420,
  'history': [
    {'fromPlace': null, 'zoneId': 'ZONE_1', 'zoneName': 'Hall A', 'zoneCode': 'A', 'floorName': 'Groundfloor', 'gatewayIds': ['ac233fc29bfc'], 'from': '2026-11-29T10:05:00Z', 'to': '2026-11-29T14:20:00Z', 'minutes': 255.0, 'readings': 300},
    {'fromPlace': 'Hall A', 'zoneId': 'ZONE_2', 'zoneName': 'Hall B', 'floorName': 'Groundfloor', 'gatewayIds': ['ac233fc0ffee2'], 'from': '2026-11-29T14:20:00Z', 'to': '2026-11-30T09:58:00Z', 'minutes': 120.0, 'readings': 120},
    {'fromPlace': 'Hall B', 'zoneId': null, 'zoneName': null, 'floorName': null, 'gatewayIds': ['ac233fc0aaaa'], 'from': '2026-11-30T09:58:00Z', 'to': '2026-11-30T10:14:00Z', 'minutes': 16.0, 'readings': 14},
  ],
};

const _hierarchy = [
  {'id': 'h-1', 'itemKind': 'Asset', 'parentId': null, 'parentName': null, 'name': 'Diesel Generator 500 kVA', 'assetTag': 'TAG-0001', 'assetTypeName': 'Generator', 'status': 'Active', 'childCount': 2},
  {'id': 'h-3', 'itemKind': 'Part', 'parentId': 'h-1', 'parentName': 'Diesel Generator 500 kVA', 'name': 'Fuel filter', 'assetTag': null, 'assetTypeName': 'Filter', 'status': 'Active', 'childCount': 0},
  {'id': 'h-2', 'itemKind': 'Part', 'parentId': 'h-1', 'parentName': 'Diesel Generator 500 kVA', 'name': 'Air filter', 'assetTag': null, 'assetTypeName': 'Filter', 'status': 'Active', 'childCount': 1},
  {'id': 'h-4', 'itemKind': 'Asset', 'parentId': 'h-1', 'parentName': 'Diesel Generator 500 kVA', 'name': 'Chiller Unit 2', 'assetTag': 'tag-0002 ', 'assetTypeName': 'Chiller', 'status': 'Active', 'childCount': 0},
];

Map<String, Object?> _tagRow(String tag, String? asset, {String status = 'Assigned', String? code, String? name}) => {
  'tagId': tag,
  'technology': 'BLE',
  'tagType': 'Beacon',
  'status': status,
  'assetRegistrationId': asset,
  'assetCode': code,
  'assetName': name,
};

void main() {
  late FakeAssetBackend backend;

  setUp(() {
    backend = FakeAssetBackend()
      ..seedTracking(DateTime.now)
      ..seedRtl();
    backend.on('GET', '/api/tag-ids/asset-movement/AR000001', (_) => const FakeReply(200, _history));
    backend.on('GET', '/api/asset-hierarchy', (_) => const FakeReply(200, _hierarchy));
    debugApiMode = true;
    NetworkNotifier.listenToDevice = false;
  });

  tearDown(() {
    debugApiMode = false;
    NetworkNotifier.listenToDevice = true;
  });

  Future<ProviderContainer> open(WidgetTester tester, String route) async {
    tester.view.physicalSize = const Size(1170, 2532);
    tester.view.devicePixelRatio = 3;
    addTearDown(tester.view.reset);
    await tester.pumpWidget(
      ProviderScope(
        overrides: [
          ...backend.overrides,
          sessionProvider.overrideWith(_SignedIn.new),
          authProvider.overrideWith(_AuthIn.new),
          tokenStoreProvider.overrideWithValue(MemoryTokenStore()),
          planImageProvider.overrideWith((ref, url) async => PlanImage(Uint8List.fromList(base64Decode(rtlPng1x1)), 600, 400)),
        ],
        child: const Asset360App(),
      ),
    );
    await tester.pump(SplashScreen.duration);
    await tester.pumpAndSettle();
    final c = ProviderScope.containerOf(tester.element(find.byType(Scaffold).first));
    c.read(routerProvider).go(route);
    await tester.pumpAndSettle();
    return c;
  }

  Map<String, String> q(RequestOptions o) => {...o.uri.queryParameters}..remove('clientId')..remove('tenantId');

  /// What the Real-Time Location screen was opened with (null = it is not on screen).
  RealTimeLocationView? rtl(WidgetTester t) => t.widgetList<RealTimeLocationView>(find.byType(RealTimeLocationView)).firstOrNull;

  Finder page() => find.byWidgetPredicate((w) => w is Scrollable && w.axisDirection == AxisDirection.down).first;

  Future<void> see(WidgetTester tester, Finder f) async {
    for (var i = 0; i < 60 && f.evaluate().isEmpty; i++) {
      await tester.drag(page(), const Offset(0, -250));
      await tester.pump();
    }
    await tester.ensureVisible(f.first);
    await tester.pumpAndSettle();
    // ensureVisible leaves it under the header: bring it down to the middle of the screen.
    await tester.drag(page(), const Offset(0, 400));
    await tester.pumpAndSettle();
  }

  // ------------------------------------------------------------------ 6. history

  group('Location History screen', () {
    testWidgets('24 h by default (no from / to: the server\'s UTC clock); Zone In / Zone Out per visit, the last visit "so far"', (tester) async {
      await open(tester, Routes.locationHistory('AR000001', name: 'Diesel Generator 500 kVA'));
      final calls = backend.calls('GET', '/api/tag-ids/asset-movement/AR000001');
      expect(calls, hasLength(1));
      expect(q(calls.single), isEmpty, reason: 'the server default: last 24 h');
      expect(find.text('Location History'), findsOneWidget);
      expect(find.text('24 h'), findsOneWidget);
      expect(find.text('7 d'), findsOneWidget);
      expect(find.text('31 d'), findsOneWidget);
      // 3 visits = Zone In ×3 + Zone Out ×2 (the last visit has none).
      await see(tester, find.textContaining('Hall A → Hall B'));
      expect(find.text('Zone In'), findsNWidgets(3));
      expect(find.text('Zone Out'), findsNWidgets(2));
      expect(find.textContaining('Hall A → Hall B'), findsOneWidget, reason: 'fromPlace → zoneName');
      expect(find.textContaining('Time spent 4 h 15 min'), findsOneWidget, reason: 'the Zone Out of the first visit');
      // The last visit: no zone name, no zone id → Gateway <id>; "x min so far", from → to.
      expect(find.textContaining('Hall B → Gateway ac233fc0aaaa'), findsOneWidget);
      expect(find.text('16 min so far'), findsOneWidget);
      // Newest first (the web reference is not available; the visit logic is the doc's): the current visit is on top.
      final newest = tester.getTopLeft(find.textContaining('Hall B → Gateway ac233fc0aaaa')).dy;
      final oldest = tester.getTopLeft(find.text('Hall A · Groundfloor').last).dy;
      expect(newest, lessThan(oldest), reason: 'newest first');
    });

    testWidgets('range chips 7 d and 31 d send an explicit UTC period (31 days at most)', (tester) async {
      await open(tester, Routes.locationHistory('AR000001'));
      await tester.tap(find.byKey(const ValueKey('history-range-d7')));
      await tester.pumpAndSettle();
      var p = q(backend.calls('GET', '/api/tag-ids/asset-movement/AR000001').last);
      var span = DateTime.parse(p['to']!).difference(DateTime.parse(p['from']!));
      expect(span, const Duration(days: 7));
      expect(p['to']!.endsWith('Z'), isTrue, reason: 'ISO UTC');
      await tester.tap(find.byKey(const ValueKey('history-range-d31')));
      await tester.pumpAndSettle();
      p = q(backend.calls('GET', '/api/tag-ids/asset-movement/AR000001').last);
      span = DateTime.parse(p['to']!).difference(DateTime.parse(p['from']!));
      expect(span, const Duration(days: 31));
      await tester.tap(find.byKey(const ValueKey('history-range-h24')));
      await tester.pumpAndSettle();
      expect(q(backend.calls('GET', '/api/tag-ids/asset-movement/AR000001').last), isEmpty);
    });

    testWidgets('no tag mapped to the asset (404) → "No tag linked"; no visits → an empty state', (tester) async {
      backend.on('GET', '/api/tag-ids/asset-movement/AR000009', (_) => const FakeReply(404, {'message': "No tags in Tag Management are mapped to asset 'AR000009'."}));
      await open(tester, Routes.locationHistory('AR000009'));
      expect(find.text('No tag linked'), findsOneWidget);
      backend.on('GET', '/api/tag-ids/asset-movement/AR000008', (_) => const FakeReply(200, {'assetRegistrationId': 'AR000008', 'tagIds': ['c3'], 'history': <Object>[]}));
      await open(tester, Routes.locationHistory('AR000008'));
      expect(find.text('No location history'), findsOneWidget);
    });

    testWidgets('the asset screen has a Location History action; the map\'s asset card has one too', (tester) async {
      await open(tester, '/assets/detail/AR000001');
      expect(find.byKey(const ValueKey('action-location-history')), findsOneWidget);
      await tester.tap(find.byKey(const ValueKey('action-location-history')));
      await tester.pumpAndSettle();
      expect(find.text('Location History'), findsWidgets);
      expect(backend.calls('GET', '/api/tag-ids/asset-movement/AR000001'), isNotEmpty);
    });
  });

  // ------------------------------------------------------------------ 7. sub assets

  group('Sub assets on the asset screen', () {
    testWidgets('listed under the parent (matched by asset tag, sorted by name) with kind, type, status and child count', (tester) async {
      await open(tester, '/assets/detail/AR000001');
      expect(backend.calls('GET', '/api/asset-hierarchy'), hasLength(1));
      await see(tester, find.byKey(const ValueKey('sub-assets-card')));
      expect(find.text('Sub assets (3)'), findsOneWidget);
      final names = ['Air filter', 'Chiller Unit 2', 'Fuel filter'];
      final dy = [for (final n in names) tester.getTopLeft(find.text(n)).dy];
      expect(dy, [...dy]..sort(), reason: 'sorted by name');
      expect(find.text('Part · Filter · 1 sub item'), findsOneWidget);
      expect(find.text('Asset · Chiller'), findsOneWidget);
    });

    testWidgets('a failed hierarchy call shows the screen without sub assets', (tester) async {
      backend.on('GET', '/api/asset-hierarchy', (_) => const FakeReply(500, {'message': 'boom'}));
      await open(tester, '/assets/detail/AR000001');
      expect(find.byKey(const ValueKey('sub-assets-card')), findsNothing);
      expect(find.byKey(const ValueKey('liveAssetDetail')), findsOneWidget);
    });

    testWidgets('Locate / LED / Live Tracking act on the PARENT: the tag is looked up in Tag Management (all pages); the deep link carries asset, tag and action', (tester) async {
      backend.on('GET', '/api/tag-ids', (o) {
        final page = int.tryParse(o.uri.queryParameters['page'] ?? '1') ?? 1;
        return FakeReply(200, {
          'items': page == 1
              ? [_tagRow('c30000a3f580', null, status: 'Available'), _tagRow('c30000a3f570', 'AR000001', status: 'Inactive', code: 'TAG-0001')]
              : [_tagRow('c30000a3f571', 'AR000001', code: 'TAG-0001', name: 'Diesel Generator 500 kVA')],
          'total': 3,
          'page': page,
          'pageSize': 200,
          'totalPages': 2,
        });
      });
      await open(tester, '/assets/detail/AR000001');
      await see(tester, find.byKey(const ValueKey('sub-led-h-2')));
      await tester.tap(find.byKey(const ValueKey('sub-led-h-2')));
      await tester.pumpAndSettle();
      final tagCalls = [for (final r in backend.calls('GET', '/api/tag-ids')) if (r.uri.queryParameters.containsKey('page')) r];
      expect([for (final r in tagCalls) r.uri.queryParameters['page']], ['1', '2'], reason: 'all pages');
      expect(tagCalls.first.uri.queryParameters['pageSize'], '200');
      final v = rtl(tester)!;
      expect((v.focusAsset, v.focusTag, v.action), ('AR000001', 'c30000a3f571', 'signal'), reason: 'the Inactive tag is skipped; LED = signal');
    });

    testWidgets('Live Tracking = action=live; Locate = no action', (tester) async {
      backend.on('GET', '/api/tag-ids', (_) => FakeReply(200, {'items': [_tagRow('c30000a3f571', 'AR000001')], 'totalPages': 1}));
      final c = await open(tester, '/assets/detail/AR000001');
      await see(tester, find.byKey(const ValueKey('sub-live-h-2')));
      await tester.tap(find.byKey(const ValueKey('sub-live-h-2')));
      await tester.pumpAndSettle();
      expect(rtl(tester)!.action, 'live');
      c.read(routerProvider).go('/assets/detail/AR000001');
      await tester.pumpAndSettle();
      await see(tester, find.byKey(const ValueKey('sub-locate-h-2')));
      await tester.tap(find.byKey(const ValueKey('sub-locate-h-2')));
      await tester.pumpAndSettle();
      expect(rtl(tester)!.action, isNull);
      expect(rtl(tester)!.focusTag, 'c30000a3f571');
    });

    testWidgets('no tag linked → "No tag linked" and the map is NOT opened', (tester) async {
      backend.on('GET', '/api/tag-ids', (_) => FakeReply(200, {'items': [_tagRow('c30000a3f580', null, status: 'Available'), _tagRow('c30000a3f570', 'AR000001', status: 'Inactive')], 'totalPages': 1}));
      await open(tester, '/assets/detail/AR000001');
      await see(tester, find.byKey(const ValueKey('sub-live-h-2')));
      await tester.tap(find.byKey(const ValueKey('sub-live-h-2')));
      await tester.pumpAndSettle();
      expect(find.text('No tag linked'), findsWidgets);
      expect(rtl(tester), isNull, reason: 'the map is not opened');
      expect(find.byKey(const ValueKey('liveAssetDetail')), findsOneWidget, reason: 'still on the asset screen');
    });
  });

  group('Sub assets in the Assets list', () {
    testWidgets('an asset with sub assets has an expandable strip; an item that is itself an Asset gets "Sub asset of <parent>"', (tester) async {
      await open(tester, Routes.assets);
      expect(find.byKey(const ValueKey('sub-toggle-AR000001')), findsOneWidget);
      expect(find.text('3 sub assets'), findsOneWidget);
      expect(find.byKey(const ValueKey('sub-asset-h-2')), findsNothing, reason: 'collapsed');
      expect(find.byKey(const ValueKey('sub-note-AR000002')), findsOneWidget);
      expect(tester.widget<Text>(find.byKey(const ValueKey('sub-note-AR000002'))).data, 'Sub asset of Diesel Generator 500 kVA');
      await tester.tap(find.byKey(const ValueKey('sub-toggle-AR000001')));
      await tester.pumpAndSettle();
      expect(find.byKey(const ValueKey('sub-asset-h-2')), findsOneWidget);
      expect(find.byKey(const ValueKey('sub-led-h-2')), findsOneWidget);
      expect(find.byKey(const ValueKey('sub-live-h-2')), findsOneWidget);
      expect(find.byKey(const ValueKey('sub-locate-h-2')), findsOneWidget);
    });

    testWidgets('hierarchy failure → the list without sub assets', (tester) async {
      backend.on('GET', '/api/asset-hierarchy', (_) => const FakeReply(500, {'message': 'boom'}));
      await open(tester, Routes.assets);
      expect(find.text('Diesel Generator 500 kVA'), findsWidgets);
      expect(find.byKey(const ValueKey('sub-toggle-AR000001')), findsNothing);
    });
  });
}
