import 'package:asset360_mobile/app/app.dart';
import 'package:asset360_mobile/app/licence/licence.dart';
import 'package:asset360_mobile/app/router/app_router.dart';
import 'package:asset360_mobile/app/router/main_shell.dart';
import 'package:asset360_mobile/app/router/routes.dart';
import 'package:asset360_mobile/app/theme/app_colors.dart';
import 'package:asset360_mobile/core/demo_clock.dart';
import 'package:asset360_mobile/data/repositories/session_repository.dart';
import 'package:asset360_mobile/features/auth/splash_screen.dart';
import 'package:asset360_mobile/features/wip/data/wip_state.dart';
import 'package:asset360_mobile/features/wip/models/wip_models.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';

import 'flutter_test_config.dart' show testNetworkLeaks;

class _SignedIn extends SessionNotifier {
  @override
  SessionState build() => super.build().copyWith(loggedIn: true, rememberMe: true);
}

const _job = 'JOB-00438';

/// 360 dp wide phone. Any request to a real host fails the test through the net guard (flutter_test_config.dart).
Future<ProviderContainer> _open(WidgetTester tester, String route) async {
  tester.view.physicalSize = const Size(1080, 2400);
  tester.view.devicePixelRatio = 3;
  addTearDown(tester.view.reset);
  final c = ProviderContainer(overrides: [sessionProvider.overrideWith(_SignedIn.new)]);
  _container = c;
  await tester.pumpWidget(UncontrolledProviderScope(container: c, child: const Asset360App()));
  await tester.pump(SplashScreen.duration);
  await tester.pumpAndSettle();
  c.read(routerProvider).go(route);
  await tester.pumpAndSettle();
  return c;
}

Future<void> _tap(WidgetTester tester, Finder f) async {
  await tester.ensureVisible(f.first);
  await tester.pumpAndSettle();
  await tester.tap(f.first);
  await tester.pumpAndSettle();
}

WipJob _j(ProviderContainer c, [String id = _job]) => c.read(wipProvider).job(id)!;

String _loc(ProviderContainer c) => c.read(routerProvider).state.uri.path;

/// A widget test that unmounts the app at the end (the shell's pending timers stop).
void wt(String description, Future<void> Function(WidgetTester tester) body) => testWidgets(description, (t) async {
  await body(t);
  await t.pumpWidget(const SizedBox());
  _container?.dispose(); // stops the demo-clock tick timer
  _container = null;
});

ProviderContainer? _container;

void main() {
  setUp(() => DemoClock.frozen = true);
  tearDown(() {
    AppColors.dark = false;
    DemoClock.frozen = false;
  });

  group('screens render with demo data (360 dp, light + dark, no overflow)', () {
    final screens = <String, String>{
      Routes.wipOps: 'My Workplace',
      Routes.wipOpsJobs(): 'My Jobs',
      Routes.wipOpsScan: 'Scan Asset',
      Routes.wipOpsJob(_job): 'Asset Job',
      Routes.wipOpsReadiness(_job): 'Stage Readiness',
      Routes.wipOpsExecute(_job): 'Stage not started', // needs a started stage
      Routes.wipOpsMaterial(_job): 'Stage not started',
      Routes.wipOpsQuality(_job): 'Stage not started',
      Routes.wipOpsIssue(_job): 'Report Issue / Delay',
      Routes.wipOpsProgress(_job): 'Progress & Output',
      Routes.wipOpsTrace(job: _job): 'Traceability',
      Routes.wipOpsHandover(_job): 'Handover & Sync',
      Routes.wipOpsJob('NOPE'): 'Job not found',
    };
    for (final dark in [false, true]) {
      for (final e in screens.entries) {
        wt('${e.key} ${dark ? 'dark' : 'light'}', (tester) async {
          AppColors.dark = dark;
          await _open(tester, e.key);
          expect(find.text(e.value), findsWidgets);
          expect(tester.takeException(), isNull);
        });
      }
    }

    wt('started stage: Execute, Material and Quality render', (tester) async {
      final c = await _open(tester, Routes.wipOps);
      c.read(wipProvider.notifier).startStage(_job);
      for (final (route, text) in [
        (Routes.wipOpsExecute(_job), 'Step 3 of 4'),
        (Routes.wipOpsMaterial(_job), 'Expected component'),
        (Routes.wipOpsQuality(_job), 'Inspector notes'),
      ]) {
        c.read(routerProvider).go(route);
        await tester.pumpAndSettle();
        expect(find.text(text), findsOneWidget, reason: route);
        expect(tester.takeException(), isNull, reason: route);
      }
    });
  });

  wt('Workplace: counts come from the demo data, asset name first', (tester) async {
    final c = await _open(tester, Routes.wipOps);
    final d = c.read(wipProvider);
    expect(find.textContaining('Shift: 08:00 – 17:00'), findsOneWidget);
    expect(find.text('Line 01'), findsOneWidget);
    expect(find.text('${d.assigned.length + d.active.length}'), findsWidgets);
    expect(find.text('Trolley_01'), findsOneWidget);
    expect(find.textContaining('PCB Loading'), findsOneWidget);
    expect(find.text('Online'), findsOneWidget);
  });

  wt('My Jobs: tabs, counts and search', (tester) async {
    await _open(tester, Routes.wipOpsJobs());
    expect(find.text('Assigned (2)'), findsOneWidget);
    expect(find.text('Active (1)'), findsOneWidget);
    expect(find.text('Done (2)'), findsOneWidget);
    expect(find.text('Trolley_02'), findsOneWidget);
    await tester.enterText(find.byKey(const ValueKey('wip-jobs-search')), 'JOB-00440');
    await tester.pumpAndSettle();
    expect(find.text('Trolley_03'), findsOneWidget);
    expect(find.text('Trolley_02'), findsNothing);
    await _tap(tester, find.text('Active (1)'));
    expect(find.text('No match'), findsOneWidget);
  });

  wt('Scan: demo asset opens its job, unknown code shows a friendly message', (tester) async {
    final c = await _open(tester, Routes.wipOpsScan);
    await _tap(tester, find.text('Enter ID manually'));
    await tester.enterText(find.byKey(const ValueKey('wip-manual-field')), 'zzz-unknown');
    await _tap(tester, find.byKey(const ValueKey('wip-manual-ok')));
    expect(find.text('No job for this asset'), findsOneWidget);
    await _tap(tester, find.text('Enter ID manually'));
    await tester.enterText(find.byKey(const ValueKey('wip-manual-field')), 'c30000a3f570'); // the tag
    await _tap(tester, find.byKey(const ValueKey('wip-manual-ok')));
    expect(find.text('Asset identified'), findsOneWidget);
    await _tap(tester, find.text('Open Job'));
    expect(_loc(c), Routes.wipOpsJob(_job));
  });

  wt('Readiness: Start Stage is disabled until the required checks pass', (tester) async {
    final c = await _open(tester, Routes.wipOpsReadiness('JOB-00439'));
    FilledButton start() => tester.widget<FilledButton>(find.byKey(const ValueKey('wip-start-stage')));
    expect(start().onPressed, isNull, reason: 'Trolley_02 is in the wrong zone');
    await _tap(tester, find.byKey(const ValueKey('wip-check-zone')));
    expect(start().onPressed, isNotNull);
    await _tap(tester, find.byKey(const ValueKey('wip-check-tools')));
    expect(start().onPressed, isNull);
    await _tap(tester, find.byKey(const ValueKey('wip-check-tools')));
    await _tap(tester, find.byKey(const ValueKey('wip-start-stage')));
    expect(_j(c, 'JOB-00439').status, WipJobStatus.inProgress);
    expect(_j(c, 'JOB-00439').stageStarted, isTrue);
  });

  wt('happy path: Scan → Job → Readiness → Start → Execute → Material → QC → Progress → Handover', (tester) async {
    final c = await _open(tester, Routes.wipOpsScan);
    // Scan (typed) → Job
    await _tap(tester, find.text('Enter ID manually'));
    await tester.enterText(find.byKey(const ValueKey('wip-manual-field')), 'AR000001');
    await _tap(tester, find.byKey(const ValueKey('wip-manual-ok')));
    await _tap(tester, find.text('Open Job'));
    expect(find.text('Asset Job'), findsOneWidget);
    expect(find.text('Complete'), findsNWidgets(2));
    expect(find.text('Current'), findsOneWidget);
    // → Readiness → Start Stage → Execute
    await _tap(tester, find.text('Open Current Stage'));
    expect(find.text('Stage Readiness'), findsOneWidget);
    await _tap(tester, find.byKey(const ValueKey('wip-start-stage')));
    expect(_j(c).stageStarted, isTrue);
    expect(_loc(c), Routes.wipOpsExecute(_job));
    // Execute: a wrong value fails, right values pass
    await tester.enterText(find.byKey(const ValueKey('wip-point-field-1')), '70');
    await tester.pumpAndSettle();
    expect(find.text('Failed'), findsOneWidget);
    expect(find.text('Waiting for tool results'), findsOneWidget);
    for (var n = 1; n <= 4; n++) {
      await tester.enterText(find.byKey(ValueKey('wip-point-field-$n')), '${48 + n}');
      await tester.pumpAndSettle();
    }
    expect(find.text('Passed'), findsNWidgets(4));
    await _tap(tester, find.text('Complete Task'));
    expect(_j(c).taskOf(WipTaskKind.execute)!.done, isTrue);
    // Material: a wrong serial is a mismatch, the right one installs the MLB
    expect(_loc(c), Routes.wipOpsMaterial(_job));
    await tester.enterText(find.byKey(const ValueKey('wip-serial-field')), 'PSU-00317');
    await tester.pumpAndSettle();
    expect(find.text('Mismatch'), findsOneWidget);
    expect(tester.widget<FilledButton>(find.byKey(const ValueKey('wip-confirm-install'))).onPressed, isNull);
    await tester.enterText(find.byKey(const ValueKey('wip-serial-field')), 'MLB-00842');
    await tester.pumpAndSettle();
    expect(find.text('Part matched'), findsOneWidget);
    expect(find.text('Available for use'), findsOneWidget);
    await _tap(tester, find.byKey(const ValueKey('wip-confirm-install')));
    expect(_j(c).subAssets.first.serial, 'MLB-00842');
    expect(_j(c).taskOf(WipTaskKind.material)!.done, isTrue);
    // QC
    expect(_loc(c), Routes.wipOpsQuality(_job));
    await _tap(tester, find.byKey(const ValueKey('wip-submit-qc')));
    expect(_j(c).qcSubmitted, isFalse, reason: 'checklist not answered');
    await _tap(tester, find.byKey(const ValueKey('wip-qc-seated-yes')));
    await _tap(tester, find.byKey(const ValueKey('wip-qc-connectors-yes')));
    await _tap(tester, find.byKey(const ValueKey('wip-qc-damage-no')));
    await tester.enterText(find.byType(TextField).last, 'All good');
    await tester.pumpAndSettle();
    expect(find.text('8 / 200'), findsOneWidget);
    await _tap(tester, find.byKey(const ValueKey('wip-submit-qc')));
    expect(_j(c).qcSubmitted, isTrue);
    expect(_j(c).stageComplete, isTrue);
    // Progress
    expect(_loc(c), Routes.wipOpsProgress(_job));
    expect(find.text('4 / 4 complete'), findsOneWidget);
    await tester.scrollUntilVisible(find.text('Submitted for review'), 200, scrollable: find.byType(Scrollable).first);
    expect(find.text('Submitted for review'), findsOneWidget);
    await _tap(tester, find.byKey(const ValueKey('wip-submit-update')));
    // Handover: wrong zone refused, ZONE_4 accepted
    expect(_loc(c), Routes.wipOpsHandover(_job));
    await _tap(tester, find.byKey(const ValueKey('wip-zone-ZONE_2')));
    await _tap(tester, find.byKey(const ValueKey('wip-confirm-handover')));
    expect(_j(c).status, WipJobStatus.inProgress);
    await _tap(tester, find.byKey(const ValueKey('wip-zone-ZONE_4')));
    await _tap(tester, find.byKey(const ValueKey('wip-confirm-handover')));
    expect(_j(c).status, WipJobStatus.done);
    expect(_j(c).receiptReceived, isTrue);
    expect(find.text('Received'), findsOneWidget);
    expect(find.textContaining('Online · last synced 10:15 · 0 queued'), findsOneWidget);
    expect(c.read(wipProvider).done.length, 3);
    expect(testNetworkLeaks, isEmpty);
  });

  wt('Report issue: validates, then puts the job On hold; Resume clears it', (tester) async {
    final c = await _open(tester, Routes.wipOpsIssue(_job));
    await _tap(tester, find.byKey(const ValueKey('wip-submit-issue')));
    expect(find.text('Describe the issue'), findsOneWidget);
    expect(_j(c).status, WipJobStatus.inProgress);
    await _tap(tester, find.byKey(const ValueKey('wip-sev-critical')));
    await tester.enterText(find.byType(TextField).first, 'Torque tool showing inconsistent readings');
    await tester.pumpAndSettle();
    await _tap(tester, find.byKey(const ValueKey('wip-submit-issue')));
    expect(_j(c).status, WipJobStatus.onHold);
    expect(c.read(wipProvider).issues.single.severity, IssueSeverity.critical);
    expect(c.read(wipProvider).alerts, 2, reason: 'the awaiting job + the new issue');
    c.read(routerProvider).go(Routes.wipOpsJob(_job));
    await tester.pumpAndSettle();
    expect(find.text('On hold'), findsWidgets);
    await _tap(tester, find.text('Resume job'));
    expect(_j(c).status, WipJobStatus.inProgress);
    expect(c.read(wipProvider).openIssues, 0);
  });

  wt('Traceability finds an installed serial and opens the genealogy sheets', (tester) async {
    final c = await _open(tester, Routes.wipOpsTrace());
    c.read(wipProvider.notifier)
      ..startStage(_job)
      ..confirmInstall(_job, 'PCB-001', 'MLB-00842', 1);
    await tester.pumpAndSettle();
    await tester.enterText(find.byKey(const ValueKey('wip-trace-search')), 'MLB-00842');
    await tester.testTextInput.receiveAction(TextInputAction.search);
    await tester.pumpAndSettle();
    expect(find.text('Trolley_01'), findsOneWidget);
    expect(find.text('MLB: MLB-00842'), findsOneWidget);
    expect(find.text('Inspection: INS-00312'), findsOneWidget);
    await _tap(tester, find.text('Component history'));
    expect(find.textContaining('MLB MLB-00842 installed'), findsOneWidget);
    await tester.binding.handlePopRoute(); // closes the sheet
    await tester.pumpAndSettle();
    await tester.scrollUntilVisible(
      find.byKey(const ValueKey('wip-trace-search')),
      -300,
      scrollable: find.byType(Scrollable).first,
    );
    await tester.enterText(find.byKey(const ValueKey('wip-trace-search')), 'nothing-here');
    await tester.testTextInput.receiveAction(TextInputAction.search);
    await tester.pumpAndSettle();
    expect(find.textContaining('Nothing found'), findsOneWidget);
    expect(c.read(wipProvider).job(_job), isNotNull);
  });

  wt('one WIP only: the Work hub tile and old /work/wip links open the new module', (tester) async {
    final c = await _open(tester, Routes.work);
    await _tap(tester, find.text('WIP / Operations'));
    expect(_loc(c), Routes.wipOps);
    expect(find.text('My Workplace'), findsOneWidget);
    for (final old in [Routes.wip, Routes.wipUnit('PCB-A-4587'), Routes.productionOrder('MO-2026-0018')]) {
      c.read(routerProvider).go(old);
      await tester.pumpAndSettle();
      expect(_loc(c), Routes.wipOps, reason: old);
    }
  });

  group('licence', () {
    // As the demo / dev env files: the default list plus WIP.
    setUp(() => debugLicensedModules = {...defaultLicensedModules, AppModule.wip});
    tearDown(() => debugLicensedModules = AppModule.values.toSet());

    wt('WIP tile is unlocked and opens My Workplace; the other locked modules stay locked', (tester) async {
      final c = await _open(tester, Routes.home);
      final licence = c.read(licenceProvider);
      expect(licence.isLicensed(AppModule.wip), isTrue);
      expect(licence.allowsLocation(Routes.wipOpsJob(_job)), isTrue);
      for (final m in [
        AppModule.maintenance,
        AppModule.inspection,
        AppModule.audit,
        AppModule.inventory,
        AppModule.contracts,
        AppModule.financial,
      ]) {
        expect(licence.isLicensed(m), isFalse, reason: m.key);
      }
      await tester.tap(find.descendant(of: find.byType(AppBottomBar), matching: find.text('More')));
      await tester.pumpAndSettle();
      expect(find.byKey(const ValueKey('licence-lock-badge')), findsNWidgets(6));
      await tester.tap(find.text('WIP / Operations'));
      await tester.pumpAndSettle();
      expect(_loc(c), Routes.wipOps);
      expect(find.text('My Workplace'), findsOneWidget);
      expect(find.byType(AppBottomBar), findsOneWidget, reason: 'the bottom bar stays');
    });
  });
}
