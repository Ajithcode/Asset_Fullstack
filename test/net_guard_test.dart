import 'dart:io';

import 'package:asset360_mobile/data/api/api_client.dart';
import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';

import 'flutter_test_config.dart' show testNetworkLeaks;

/// No test may reach a real host (test/flutter_test_config.dart): a Dio that was not given the fake backend fails with
/// a clear error, and the leak also fails the test that caused it (the app swallows request errors).
void main() {
  tearDown(testNetworkLeaks.clear); // this file triggers leaks on purpose

  test('a provider Dio without the fake backend fails with a clear "TEST LEAK" error and records the leak', () async {
    final c = ProviderContainer();
    addTearDown(c.dispose);
    final dio = c.read(trackingDioProvider);
    await expectLater(
      dio.get<Object?>('/api/guard-test'),
      throwsA(isA<DioException>().having((e) => '${e.error}', 'error', allOf(contains('TEST LEAK'), contains('/api/guard-test')))),
    );
    expect(testNetworkLeaks.single, contains('a360demo.purpleiq.ai'), reason: 'the default (demo cloud) base URL is named');
  });

  test('dart:io HttpClient to a real host throws; loopback (local test servers) is allowed', () async {
    final client = HttpClient();
    expect(() => client.getUrl(Uri.parse('https://a360demo.purpleiq.ai/api/x')), throwsA(isA<StateError>()));
    expect(testNetworkLeaks.single, contains('TEST LEAK'));
    testNetworkLeaks.clear();
    final server = await HttpServer.bind('127.0.0.1', 0);
    addTearDown(() => server.close(force: true));
    server.listen((r) => r.response.close());
    final req = await client.getUrl(Uri.parse('http://127.0.0.1:${server.port}/'));
    expect((await req.close()).statusCode, 200);
    expect(testNetworkLeaks, isEmpty);
  });
}
