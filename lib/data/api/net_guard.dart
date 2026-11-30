import 'package:dio/dio.dart';

/// Test hook: when set (test/flutter_test_config.dart), every service Dio built by the app's providers starts with
/// this adapter instead of a real one, so a test that forgets to use the fake backend fails with a clear error
/// instead of calling a real server. Tests that use a fake adapter replace it afterwards. Never set in the app.
HttpClientAdapter? debugNetworkGuard;

/// [dio] with the guard adapter when one is set.
Dio guardedDio(Dio dio) {
  final g = debugNetworkGuard;
  if (g != null) dio.httpClientAdapter = g;
  return dio;
}
