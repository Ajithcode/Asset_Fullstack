import 'dart:async';
import 'dart:ffi';
import 'dart:io';

import 'package:asset360_mobile/app/client_demo.dart';
import 'package:asset360_mobile/app/licence/licence.dart';
import 'package:asset360_mobile/data/api/api_config.dart';
import 'package:asset360_mobile/data/api/dashboard/network_status_live.dart';
import 'package:asset360_mobile/data/db/app_database.dart';
import 'package:asset360_mobile/data/repositories/dashboard_repository.dart';
import 'package:asset360_mobile/data/repositories/alert_feed_repository.dart' show AlertFeedNotifier;
import 'package:asset360_mobile/data/repositories/rtl_repository.dart' show RtlNotifier;
import 'package:asset360_mobile/data/api/net_guard.dart';
import 'package:dio/dio.dart' show DioException, Headers, HttpClientAdapter, RequestOptions, ResponseBody;
import 'package:drift/drift.dart';
import 'package:flutter_test/flutter_test.dart' show fail, tearDown;
import 'package:drift/native.dart';
import 'package:sqlite3/open.dart';

/// Runs before every test file: the module tests exercise the full app whatever
/// `kUseClientDemo` says. Client demo tests set `debugClientDemo = true` themselves.
/// The on-device database is replaced by a fresh in-memory SQLite database per container.
Future<void> testExecutable(FutureOr<void> Function() testMain) async {
  debugClientDemo = false;
  // The app defaults to API mode (demo cloud); module tests run on the mock data unless a test opts in
  // (and resets to false).
  debugApiMode = false;
  // Every module licensed, so the module tests see the full app (test/licence_test.dart sets its own list).
  debugLicensedModules = AppModule.values.toSet();
  // Linux hosts often have only the runtime library (libsqlite3.so.0), not the dev symlink.
  open.overrideFor(OperatingSystem.linux, () {
    try {
      return DynamicLibrary.open('libsqlite3.so');
    } on ArgumentError {
      return DynamicLibrary.open('libsqlite3.so.0');
    }
  });
  openAppDatabase = () => DatabaseConnection(NativeDatabase.memory(), closeStreamsSynchronously: true);
  driftRuntimeOptions.dontWarnAboutMultipleDatabases = true;
  // Home's Live Devices card never opens a real WebSocket in tests: an idle socket that connects
  // and stays quiet (test/live/dashboard_test.dart drives the reconnect logic with its own fake).
  LiveDevicesNotifier.debugConnector = (_, _) => IdleLiveSocket();
  // Same for the Live Map's tags/live socket (test/live/rtl_test.dart drives it with its own fake).
  RtlNotifier.debugConnector = (_, _) => IdleLiveSocket();
  // The in-app alert feed does not poll in tests unless a test turns it on (test/live/alerts_feed_test.dart).
  AlertFeedNotifier.autoStart = false;
  // No test may reach a real host: a Dio that was not given the fake backend fails with a clear error, and so does any
  // plain dart:io HttpClient to a non-loopback host.
  debugNetworkGuard = _strict;
  HttpOverrides.global = _NoRealHttp();
  // The app swallows request errors, so a leak must also fail the test that caused it.
  tearDown(() {
    if (testNetworkLeaks.isEmpty) return;
    final all = testNetworkLeaks.join('\n');
    testNetworkLeaks.clear();
    fail(all);
  });
  await testMain();
}

final HttpClientAdapter _strict = _NoRealNetwork();

/// For route sweeps that open API-only screens on purpose without caring about their data (shell / licence / full-app
/// tests): every request is answered with a local 503, never sent anywhere. Call [restoreStrictNetwork] afterwards.
void useOfflineNetwork() => debugNetworkGuard = _OfflineNetwork();

/// Back to the strict guard (any request = a failing test leak).
void restoreStrictNetwork() => debugNetworkGuard = _strict;

class _OfflineNetwork implements HttpClientAdapter {
  @override
  Future<ResponseBody> fetch(RequestOptions options, Stream<Uint8List>? requestStream, Future<void>? cancelFuture) async =>
      ResponseBody.fromString('{"message":"offline (test)"}', 503, headers: {Headers.contentTypeHeader: ['application/json']});

  @override
  void close({bool force = false}) {}
}

const _leak = 'TEST LEAK: this test tried to reach a real host';
/// Real-host attempts of the running test (the guard test reads and clears it).
final testNetworkLeaks = <String>[];

/// The Dio guard: every request fails the test (tests that mean to call the app's APIs use FakeAssetBackend).
class _NoRealNetwork implements HttpClientAdapter {
  @override
  Future<ResponseBody> fetch(RequestOptions options, Stream<Uint8List>? requestStream, Future<void>? cancelFuture) {
    final msg = '$_leak: ${options.method} ${options.uri.replace(query: '')}. Use FakeAssetBackend (test/live/) or a fake adapter.';
    testNetworkLeaks.add(msg);
    throw DioException(requestOptions: options, error: StateError(msg));
  }

  @override
  void close({bool force = false}) {}
}

/// dart:io guard: loopback only (local test servers); every other host throws.
class _NoRealHttp extends HttpOverrides {
  @override
  HttpClient createHttpClient(SecurityContext? context) => _GuardedClient(super.createHttpClient(context));
}

class _GuardedClient implements HttpClient {
  _GuardedClient(this._inner);

  final HttpClient _inner;

  static void _check(String host, Uri? url) {
    if (host == 'localhost' || host == '127.0.0.1' || host == '::1') return;
    final msg = '$_leak: ${url ?? host}';
    testNetworkLeaks.add(msg);
    throw StateError(msg);
  }

  @override
  Future<HttpClientRequest> openUrl(String method, Uri url) {
    _check(url.host, url);
    return _inner.openUrl(method, url);
  }

  @override
  Future<HttpClientRequest> open(String method, String host, int port, String path) {
    _check(host, null);
    return _inner.open(method, host, port, path);
  }

  @override
  Future<HttpClientRequest> getUrl(Uri url) => openUrl('GET', url);

  @override
  Future<HttpClientRequest> postUrl(Uri url) => openUrl('POST', url);

  @override
  dynamic noSuchMethod(Invocation invocation) => Function.apply(
    (_inner as dynamic).noSuchMethod,
    [invocation],
  );
}

/// Connects at once, sends nothing, closes when asked.
class IdleLiveSocket implements LiveSocket {
  final _messages = StreamController<Object?>();

  @override
  Future<void> get ready => Future.value();

  @override
  Stream<Object?> get messages => _messages.stream;

  @override
  Future<void> close() => _messages.close();
}
