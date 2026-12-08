import 'dart:convert';
import 'dart:typed_data';

import 'package:asset360_mobile/app/app.dart';
import 'package:asset360_mobile/app/router/app_router.dart';
import 'package:asset360_mobile/app/router/routes.dart';
import 'package:asset360_mobile/core/widgets/asset_list_tile.dart';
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

/// Zone ids are GUIDs (the demo zones are NAMED ZONE_1 ... ZONE_4); the zones list gives their CURRENT names.
const _zoneA = '2395c570-5a95-49b0-b2ce-8fb3ae20e7a2', _zoneB = 'ea8e3483-8d75-4b90-abbe-8d04a84bc158', _zoneC = '9b61f2c8-4525-4d8e-b3c7-4f5b4d3c75ad';

const _zones = [
  {'zoneId': _zoneA, 'mdmZoneId': '6b091709d56074949ee6857d', 'name': 'Hall A (renamed)', 'code': '22', 'floorPlanId': 'fp-001', 'floorName': 'Groundfloor', 'siteId': 's1', 'siteName': 'Head Office'},
  {'zoneId': _zoneB, 'mdmZoneId': null, 'name': 'Hall B', 'code': null, 'floorPlanId': 'fp-001', 'floorName': 'Groundfloor', 'siteId': 's1', 'siteName': 'Head Office'},
  {'zoneId': _zoneC, 'mdmZoneId': null, 'name': 'Hall C', 'code': null, 'floorPlanId': 'fp-001', 'floorName': 'Groundfloor', 'siteId': 's1', 'siteName': 'Head Office'},
];

/// GET /api/tag-ids/zone-visits, newest first, in two pages (pageSize 200 asked; the fake serves 2 rows per page).
Map<String, Object?> _zoneVisitsPage(int page) => {
  'from': '2026-11-29T10:00:00Z',
  'to': '2026-11-30T10:00:00Z',
  'total': 3,
  'page': page,
  'pageSize': 2,
  'totalPages': 2,
  'items': page == 1
      ? [
          {'visitId': 'c30000a3f570:3', 'assetRegistrationId': 'AR000001', 'assetCode': 'TAG-0001', 'assetName': 'Diesel Generator 500 kVA', 'tagId': 'c30000a3f570', 'zoneId': _zoneC, 'zoneName': 'Hall C (old)', 'fromZoneName': 'Hall B (old)', 'fromZoneId': _zoneB, 'enteredAt': '2026-11-30T09:12:00Z', 'exitedAt': null, 'isCurrent': true, 'durationSec': 3120.4},
          {'visitId': 'c30000a3f570:2', 'assetRegistrationId': 'AR000001', 'assetCode': 'TAG-0001', 'assetName': 'Diesel Generator 500 kVA', 'tagId': 'c30000a3f570', 'zoneId': _zoneB, 'zoneName': 'Hall B (old)', 'fromZoneName': 'Hall A (old)', 'fromZoneId': _zoneA, 'enteredAt': '2026-11-30T07:00:00Z', 'exitedAt': '2026-11-30T09:12:00Z', 'isCurrent': false, 'durationSec': 7920.0},
        ]
      : [
          {'visitId': 'c30000a3f570:1', 'assetRegistrationId': 'AR000001', 'assetCode': 'TAG-0001', 'assetName': 'Diesel Generator 500 kVA', 'tagId': 'c30000a3f570', 'zoneId': _zoneA, 'zoneName': 'Hall A (old)', 'fromZoneName': null, 'fromZoneId': null, 'enteredAt': '2026-11-29T10:05:00Z', 'exitedAt': '2026-11-30T07:00:00Z', 'isCurrent': false, 'durationSec': 74100.0},
        ],
};

/// The older asset-movement/{assetId} shape (the asset item itself), for the fallback.
const _history = {
  'assetRegistrationId': 'AR000001',
  'assetCode': 'TAG-0001',
  'assetName': 'Diesel Generator 500 kVA',
  'tagIds': ['C30000A3F570'],
  'history': [
    {'fromPlace': null, 'zoneId': _zoneA, 'zoneName': 'Hall A', 'floorName': 'Groundfloor', 'gatewayIds': ['ac233fc29bfc'], 'from': '2026-11-29T10:05:00Z', 'to': '2026-11-29T14:20:00Z', 'minutes': 255.0, 'readings': 300},
    {'fromPlace': 'Hall A', 'zoneId': _zoneB, 'zoneName': 'Hall B', 'floorName': 'Groundfloor', 'gatewayIds': ['ac233fc0ffee2'], 'from': '2026-11-29T14:20:00Z', 'to': '2026-11-30T09:58:00Z', 'minutes': 120.0, 'readings': 120},
    {'fromPlace': 'Hall B', 'zoneId': null, 'zoneName': null, 'floorName': null, 'gatewayIds': ['ac233fc0aaaa'], 'from': '2026-11-30T09:58:00Z', 'to': '2026-11-30T10:14:00Z', 'minutes': 16.0, 'readings': 14},
  ],
};

const _hierarchy = [
  {'id': 'h-1', 'itemKind': 'Asset', 'parentId': null, 'parentName': null, 'name': 'Diesel Generator 500 kVA', 'assetTag': 'TAG-0001', 'assetTypeName': 'Generator', 'status': 'Active', 'childCount': 2, 'assetRegistrationId': 'AR000001'},
  {'id': 'h-3', 'itemKind': 'Part', 'parentId': 'h-1', 'parentName': 'Diesel Generator 500 kVA', 'name': 'Fuel filter', 'assetTag': null, 'assetTypeName': 'Filter', 'status': 'Active', 'childCount': 0, 'assetRegistrationId': null},
  {'id': 'h-2', 'itemKind': 'Part', 'parentId': 'h-1', 'parentName': 'Diesel Generator 500 kVA', 'name': 'Air filter', 'assetTag': null, 'assetTypeName': 'Filter', 'status': 'Active', 'childCount': 1, 'assetRegistrationId': null},
  {'id': 'h-4', 'itemKind': 'Asset', 'parentId': 'h-1', 'parentName': 'Diesel Generator 500 kVA', 'name': 'Chiller Unit 2', 'assetTag': 'tag-0002 ', 'assetTypeName': 'Chiller', 'status': 'Active', 'childCount': 0, 'assetRegistrationId': 'AR000002'},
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
    backend.on('GET', '/api/tag-ids/zone-visits', (o) => FakeReply(200, _zoneVisitsPage(int.tryParse(o.uri.queryParameters['page'] ?? '1') ?? 1)));
    backend.on('GET', '/api/real-time-location/zones', (_) => const FakeReply(200, _zones));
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

  group('Location History screen (GET /api/tag-ids/zone-visits)', () {
    List<RequestOptions> visitCalls() => backend.calls('GET', '/api/tag-ids/zone-visits');

    testWidgets('24 h by default (no from / to), all pages (pageSize 200), newest first; Zone In = enteredAt, Zone Out = exitedAt, current = "so far"; names mapped by id from the zones list', (tester) async {
      await open(tester, Routes.locationHistory('AR000001', name: 'Diesel Generator 500 kVA'));
      final calls = visitCalls();
      expect([for (final c in calls) q(c)['page']], ['1', '2'], reason: 'every page is loaded');
      expect(q(calls.first)['assetId'], 'AR000001');
      expect(q(calls.first)['pageSize'], '200');
      expect(q(calls.first).containsKey('from'), isFalse, reason: 'the server default: last 24 h');
      expect(find.text('Location History'), findsOneWidget);
      expect(find.text('24 h'), findsOneWidget);
      expect(find.text('7 d'), findsOneWidget);
      expect(find.text('31 d'), findsOneWidget);
      // 3 visits = Zone In ×3 + Zone Out ×2 (the current visit has none).
      await see(tester, find.textContaining('Hall B → Hall C'));
      expect(find.text('Zone In'), findsNWidgets(3));
      expect(find.text('Zone Out'), findsNWidgets(2));
      // fromZoneName → zoneName, mapped by fromZoneId / zoneId to the CURRENT names (the rows carry old names).
      expect(find.textContaining('Hall B → Hall C'), findsOneWidget);
      expect(find.textContaining('Hall A (renamed) → Hall B'), findsOneWidget);
      expect(find.textContaining('(old)'), findsNothing);
      expect(find.text('Current · 52 min so far'), findsOneWidget, reason: 'isCurrent, durationSec 3120 s');
      expect(find.textContaining('Time spent 2 h 12 min'), findsOneWidget, reason: 'the Zone Out of the closed visit');
      // Newest first by enteredAt: the current visit is on top.
      final top = tester.getTopLeft(find.textContaining('Hall B → Hall C')).dy;
      final bottom = tester.getTopLeft(find.text('Hall A (renamed)').last).dy;
      expect(top, lessThan(bottom), reason: 'newest first');
    });

    testWidgets('range chips 7 d and 31 d send an explicit UTC period (31 days at most); 24 h sends none', (tester) async {
      await open(tester, Routes.locationHistory('AR000001'));
      await tester.tap(find.byKey(const ValueKey('history-range-d7')));
      await tester.pumpAndSettle();
      var p = q(visitCalls().last);
      var span = DateTime.parse(p['to']!).difference(DateTime.parse(p['from']!));
      expect(span, const Duration(days: 7));
      expect(p['to']!.endsWith('Z'), isTrue, reason: 'ISO UTC');
      await tester.tap(find.byKey(const ValueKey('history-range-d31')));
      await tester.pumpAndSettle();
      p = q(visitCalls().last);
      span = DateTime.parse(p['to']!).difference(DateTime.parse(p['from']!));
      expect(span, const Duration(days: 31));
      await tester.tap(find.byKey(const ValueKey('history-range-h24')));
      await tester.pumpAndSettle();
      expect(q(visitCalls().last).containsKey('from'), isFalse);
    });

    testWidgets('no visits → an empty state', (tester) async {
      backend.on('GET', '/api/tag-ids/zone-visits', (_) => const FakeReply(200, {'items': <Object>[], 'total': 0, 'page': 1, 'pageSize': 200, 'totalPages': 0}));
      await open(tester, Routes.locationHistory('AR000001'));
      expect(find.text('No location history'), findsOneWidget);
    });

    Map<String, Object?> emptyPage({bool? tagLinked, String? tagId}) => {
          'from': '2026-11-29T10:00:00Z',
          'to': '2026-11-30T10:00:00Z',
          'items': <Object>[],
          'total': 0,
          'page': 1,
          'pageSize': 200,
          'totalPages': 0,
          'tagLinked': ?tagLinked,
          if (tagLinked != null) 'tagId': tagId,
        };

    testWidgets('tagLinked false → "No tag linked", no range chips, no asset-movement call', (tester) async {
      backend.on('GET', '/api/tag-ids/zone-visits', (_) => FakeReply(200, emptyPage(tagLinked: false)));
      await open(tester, Routes.locationHistory('AR000009'));
      expect(find.text('No tag linked'), findsOneWidget);
      expect(find.byKey(const ValueKey('history-range-h24')), findsNothing);
      expect(find.text('No location history'), findsNothing);
      expect(find.text('No zone visits in this period'), findsNothing);
      expect(backend.calls('GET', '/api/tag-ids/asset-movement/AR000009'), isEmpty);
    });

    testWidgets('tagLinked true and total 0 → "No zone visits in this period" with a longer-range hint; the tag id in the header', (tester) async {
      backend.on('GET', '/api/tag-ids/zone-visits', (_) => FakeReply(200, emptyPage(tagLinked: true, tagId: 'c30000a3f570')));
      await open(tester, Routes.locationHistory('AR000001'));
      expect(find.text('No zone visits in this period'), findsOneWidget);
      expect(find.textContaining('Choose a longer range'), findsOneWidget);
      expect(find.text('No tag linked'), findsNothing);
      expect(find.byKey(const ValueKey('history-range-d7')), findsOneWidget);
      expect(find.textContaining('Tag c30000a3f570'), findsOneWidget);
    });

    testWidgets('tagLinked true with visits → the list, with the tag id in the header', (tester) async {
      backend.on('GET', '/api/tag-ids/zone-visits', (o) {
        final page = _zoneVisitsPage(int.tryParse(o.uri.queryParameters['page'] ?? '1') ?? 1);
        return FakeReply(200, {...page, 'tagLinked': true, 'tagId': 'c30000a3f570'});
      });
      await open(tester, Routes.locationHistory('AR000001'));
      expect(find.text('Zone In'), findsWidgets);
      expect(find.textContaining('Tag c30000a3f570'), findsOneWidget);
    });

    testWidgets('tagLinked missing (older server): an empty list stays "No location history"; no tag id shown', (tester) async {
      backend.on('GET', '/api/tag-ids/zone-visits', (_) => FakeReply(200, emptyPage()));
      await open(tester, Routes.locationHistory('AR000001'));
      expect(find.text('No location history'), findsOneWidget);
      expect(find.textContaining('Tag c3'), findsNothing);
      expect(find.byKey(const ValueKey('history-range-h24')), findsOneWidget);
    });

    testWidgets('an older server (zone-visits 404): falls back to asset-movement/{assetId}; its item shape, the last visit is current; a 404 there = "No tag linked"', (tester) async {
      backend.on('GET', '/api/tag-ids/zone-visits', (_) => const FakeReply(404, {'message': 'Not Found'}));
      await open(tester, Routes.locationHistory('AR000001'));
      expect(backend.calls('GET', '/api/tag-ids/asset-movement/AR000001'), hasLength(1));
      await see(tester, find.textContaining('Hall A → Hall B'));
      expect(find.text('Zone In'), findsNWidgets(3));
      expect(find.text('Zone Out'), findsNWidgets(2));
      expect(find.textContaining('Hall B → Gateway ac233fc0aaaa'), findsOneWidget, reason: 'no zone name / id: the gateway');
      expect(find.text('Current · 16 min so far'), findsOneWidget);
      backend.on('GET', '/api/tag-ids/asset-movement/AR000009', (_) => const FakeReply(404, {'message': "No tags in Tag Management are mapped to asset 'AR000009'."}));
      await open(tester, Routes.locationHistory('AR000009'));
      expect(find.text('No tag linked'), findsOneWidget);
    });

    testWidgets('the asset screen has a Location History action', (tester) async {
      await open(tester, '/assets/detail/AR000001');
      expect(find.byKey(const ValueKey('action-location-history')), findsOneWidget);
      await tester.tap(find.byKey(const ValueKey('action-location-history')));
      await tester.pumpAndSettle();
      expect(find.text('Location History'), findsWidgets);
      expect(visitCalls(), isNotEmpty);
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
      expect(tagCalls.first.uri.queryParameters['assetRegistrationId'], 'AR000001', reason: 'the filter: only that asset\'s tags (an older server ignores it and the paging finds the tag)');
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
    testWidgets('card: NAME is the title, code under it; "3 sub assets" chip opens the shared panel (header, search, LED + Locate); "Sub asset of <parent>" note', (tester) async {
      backend.on('GET', '/api/tag-ids', (_) => FakeReply(200, {'items': [_tagRow('c30000a3f571', 'AR000001')], 'totalPages': 1}));
      await open(tester, Routes.assets);
      expect(backend.calls('GET', '/api/asset-hierarchy'), hasLength(1), reason: 'loaded once for the whole list');
      final card = find.ancestor(of: find.byKey(const ValueKey('sub-toggle-AR000001')), matching: find.byType(AssetListTile));
      final texts = [for (final t in tester.widgetList<Text>(find.descendant(of: card, matching: find.byType(Text)))) t.data];
      expect(texts.take(2), ['Diesel Generator 500 kVA', 'TAG-0001'], reason: 'name first, code under it');
      expect(find.text('3 sub assets'), findsOneWidget);
      expect(find.byKey(const ValueKey('sub-asset-h-2')), findsNothing, reason: 'collapsed');
      expect(find.byKey(const ValueKey('sub-note-AR000002')), findsOneWidget);
      expect(tester.widget<Text>(find.byKey(const ValueKey('sub-note-AR000002'))).data, 'Sub asset of Diesel Generator 500 kVA');
      await tester.tap(find.byKey(const ValueKey('sub-toggle-AR000001')));
      await tester.pumpAndSettle();
      expect(find.byKey(const ValueKey('liveAssetDetail')), findsNothing, reason: 'the chip does NOT open the asset');
      expect(find.byKey(const ValueKey('sub-panel-AR000001')), findsOneWidget);
      expect(find.text('Sub assets'), findsOneWidget);
      expect(find.byKey(const ValueKey('sub-search')), findsOneWidget);
      expect(find.byKey(const ValueKey('sub-asset-h-2')), findsOneWidget);
      expect(find.byKey(const ValueKey('sub-led-h-2')), findsOneWidget);
      expect(find.byKey(const ValueKey('sub-locate-h-2')), findsOneWidget);
      await tester.enterText(find.byKey(const ValueKey('sub-search')), 'chill');
      await tester.pumpAndSettle();
      expect(find.byKey(const ValueKey('sub-asset-h-4')), findsOneWidget);
      expect(find.byKey(const ValueKey('sub-asset-h-2')), findsNothing, reason: 'filtered');
      await tester.tap(find.byKey(const ValueKey('sub-toggle-AR000001')));
      await tester.pumpAndSettle();
      expect(find.byKey(const ValueKey('sub-panel-AR000001')), findsNothing, reason: 'collapsed again');
      await tester.tap(find.text('Diesel Generator 500 kVA').first);
      await tester.pumpAndSettle();
      expect(find.byKey(const ValueKey('liveAssetDetail')), findsOneWidget, reason: 'the rest of the card still opens the asset');
    });

    testWidgets('list panel: LED / Locate go to the PARENT\'s tag (Locate carries the note "<sub> is on <parent>")', (tester) async {
      backend.on('GET', '/api/tag-ids', (_) => FakeReply(200, {'items': [_tagRow('c30000a3f571', 'AR000001')], 'totalPages': 1}));
      final c = await open(tester, Routes.assets);
      await tester.tap(find.byKey(const ValueKey('sub-toggle-AR000001')));
      await tester.pumpAndSettle();
      await tester.tap(find.byKey(const ValueKey('sub-led-h-2')));
      await tester.pumpAndSettle();
      expect((rtl(tester)!.focusAsset, rtl(tester)!.focusTag, rtl(tester)!.action), ('AR000001', 'c30000a3f571', 'signal'));
      c.read(routerProvider).go(Routes.assets);
      await tester.pumpAndSettle();
      if (find.byKey(const ValueKey('sub-locate-h-2')).evaluate().isEmpty) {
        await tester.tap(find.byKey(const ValueKey('sub-toggle-AR000001')));
        await tester.pumpAndSettle();
      }
      await tester.tap(find.byKey(const ValueKey('sub-locate-h-2')));
      await tester.pumpAndSettle();
      expect((rtl(tester)!.focusAsset, rtl(tester)!.focusTag, rtl(tester)!.action), ('AR000001', 'c30000a3f571', null));
      expect(rtl(tester)!.focusNote, 'Air filter is on Diesel Generator 500 kVA');
    });

    testWidgets('list panel: parent without a tag → "No tag linked", LED / Locate disabled, the map is not opened', (tester) async {
      backend.on('GET', '/api/tag-ids', (_) => FakeReply(200, {'items': [_tagRow('c30000a3f570', 'AR000001', status: 'Inactive')], 'totalPages': 1}));
      await open(tester, Routes.assets);
      await tester.tap(find.byKey(const ValueKey('sub-toggle-AR000001')));
      await tester.pumpAndSettle();
      expect(find.byKey(const ValueKey('sub-tag-note')), findsOneWidget);
      expect(find.textContaining('No tag linked'), findsOneWidget);
      for (final k in ['sub-led-h-2', 'sub-locate-h-2']) {
        expect(tester.widget<TextButton>(find.byKey(ValueKey(k))).onPressed, isNull, reason: k);
      }
      await tester.tap(find.byKey(const ValueKey('sub-led-h-2')), warnIfMissed: false);
      await tester.pumpAndSettle();
      expect(rtl(tester), isNull);
    });

    testWidgets('an older server (no assetRegistrationId on the nodes): the asset-tag text still matches', (tester) async {
      backend.on('GET', '/api/asset-hierarchy', (_) => FakeReply(200, [
        for (final i in _hierarchy) {...i}..remove('assetRegistrationId'),
      ]));
      await open(tester, Routes.assets);
      expect(find.byKey(const ValueKey('sub-toggle-AR000001')), findsOneWidget);
      expect(find.text('3 sub assets'), findsOneWidget);
    });

    testWidgets('a parent with a null assetRegistrationId is not an asset: no sub assets by tag text', (tester) async {
      backend.on('GET', '/api/asset-hierarchy', (_) => FakeReply(200, [
        for (final i in _hierarchy) {...i, if (i['id'] == 'h-1') 'assetRegistrationId': null},
      ]));
      await open(tester, Routes.assets);
      expect(find.byKey(const ValueKey('sub-toggle-AR000001')), findsNothing);
    });

    testWidgets('hierarchy failure → the list without sub assets', (tester) async {
      backend.on('GET', '/api/asset-hierarchy', (_) => const FakeReply(500, {'message': 'boom'}));
      await open(tester, Routes.assets);
      expect(find.text('Diesel Generator 500 kVA'), findsWidgets);
      expect(find.byKey(const ValueKey('sub-toggle-AR000001')), findsNothing);
    });
  });

  group('Sub assets in the IoT & Tracking → Asset List tab', () {
    testWidgets('chip shows for the asset with a sub asset (rows are asset-registrations items, id AR000001); tap expands inline and does not open the asset; no chip on a leaf', (tester) async {
      backend.on('GET', '/api/asset-hierarchy', (_) => const FakeReply(200, [
        {'id': 'h-1', 'itemKind': 'Asset', 'parentId': null, 'parentName': null, 'name': 'Diesel Generator 500 kVA', 'assetTag': 'TAG-0001', 'assetTypeName': 'Generator', 'status': 'Active', 'childCount': 1, 'assetRegistrationId': 'AR000001'},
        {'id': 'h-2', 'itemKind': 'Part', 'parentId': 'h-1', 'parentName': 'Diesel Generator 500 kVA', 'name': 'MLB', 'assetTag': null, 'assetTypeName': 'Board', 'status': 'Active', 'childCount': 0, 'assetRegistrationId': null},
      ]));
      backend.on('GET', '/api/tag-ids', (_) => FakeReply(200, {'items': [_tagRow('c30000a3f571', 'AR000001')], 'totalPages': 1}));
      await open(tester, Routes.trackingTab('list'));
      final chip = find.byKey(const ValueKey('sub-toggle-AR000001'));
      expect(chip, findsOneWidget);
      expect(find.text('1 sub asset'), findsOneWidget);
      expect(find.byKey(const ValueKey('sub-toggle-AR000002')), findsNothing, reason: 'an asset without children has no chip');
      expect(find.byKey(const ValueKey('sub-asset-h-2')), findsNothing, reason: 'collapsed');
      await tester.ensureVisible(chip);
      await tester.tap(chip);
      await tester.pumpAndSettle();
      expect(find.byKey(const ValueKey('sub-panel-AR000001')), findsOneWidget);
      expect(find.byKey(const ValueKey('sub-asset-h-2')), findsOneWidget);
      expect(find.byKey(const ValueKey('sub-led-h-2')), findsOneWidget);
      expect(find.byKey(const ValueKey('sub-locate-h-2')), findsOneWidget);
      expect(find.byKey(const ValueKey('liveAssetDetail')), findsNothing, reason: 'the chip does not open the asset');
    });
  });
}
