import 'package:flutter_riverpod/flutter_riverpod.dart';

import 'package:asset360_mobile/core/demo_clock.dart';
import 'package:asset360_mobile/data/api/api_config.dart';
import 'package:asset360_mobile/features/wip/data/api_wip_repository.dart';
import 'package:asset360_mobile/features/wip/models/wip_models.dart';

/// Where the WIP / Operations module gets its data. The screens only know this interface and
/// [wipProvider]; a real API client later replaces [DemoWipRepository] in [wipRepositoryProvider].
abstract class WipRepository {
  /// The operator's data at the start of a session.
  WipData load();

  /// The job a scanned / typed code belongs to: job id, asset code, tag or asset name (any case).
  WipJob? jobForCode(WipData data, String code);

  /// The job that holds [serial] as an installed sub asset, or whose asset matches [query].
  WipJob? search(WipData data, String query);
}

/// In-memory demo data (asset flow). No network.
class DemoWipRepository implements WipRepository {
  const DemoWipRepository();

  static const zones = ['ZONE_1', 'ZONE_2', 'ZONE_3', 'ZONE_4'];
  static const stageNames = ['Receive', 'Prepare', 'Load Sub Assets', 'Test', 'Release'];

  static String norm(String s) {
    var v = s.trim().toLowerCase();
    if (v.startsWith('asset:')) v = v.substring(6);
    return v;
  }

  static List<WipStage> _stages(int current, {int doneInCurrent = 0}) {
    const counts = [3, 3, 4, 3, 2];
    return [
      for (var i = 0; i < stageNames.length; i++)
        WipStage(
          stageNames[i],
          i < current
              ? StageStatus.complete
              : i == current
              ? StageStatus.current
              : StageStatus.pending,
          taskCount: counts[i],
          tasksDone: i < current ? counts[i] : (i == current ? doneInCurrent : 0),
        ),
    ];
  }

  static List<WipTask> _tasks() => const [
    WipTask('t1', 'Verify carrier & tag', WipTaskKind.verify),
    WipTask('t2', 'Install sub assets', WipTaskKind.material),
    WipTask('t3', 'Tighten mounts', WipTaskKind.execute),
    WipTask('t4', 'Quality check', WipTaskKind.quality),
  ];

  static List<ReadinessCheck> _checks({CheckStatus zone = CheckStatus.ok}) => [
    ReadinessCheck('zone', 'Asset in correct zone', zone, okLabel: 'Valid', badLabel: 'Wrong zone'),
    const ReadinessCheck('tag', 'Tag online', CheckStatus.ok, okLabel: 'Online', badLabel: 'Offline'),
    const ReadinessCheck(
      'operator',
      'Operator assigned',
      CheckStatus.ok,
      okLabel: 'Assigned',
      badLabel: 'Not assigned',
    ),
    const ReadinessCheck('tools', 'Tools ready', CheckStatus.ok, okLabel: 'Ready', badLabel: 'Not ready'),
    const ReadinessCheck('materials', 'Materials ready', CheckStatus.ok, okLabel: 'Ready', badLabel: 'Not ready'),
    const ReadinessCheck('permit', 'Permit', CheckStatus.notRequired, okLabel: 'Valid', badLabel: 'Missing'),
  ];

  static List<WipSubAsset> _subAssets() => const [
    WipSubAsset(name: 'MLB', code: 'PCB-001', revision: 'Rev B'),
    WipSubAsset(name: 'Power Board', code: 'PSU-014', revision: 'Rev A', required: false),
    WipSubAsset(name: 'Display Panel', code: 'DSP-220', revision: 'Rev C', required: false),
  ];

  static List<MeasurePoint> _points() => [for (var i = 1; i <= 4; i++) MeasurePoint(i)];

  @override
  WipData load() {
    final now = DemoClock.now;
    DateTime at(int h, int m) => DateTime(now.year, now.month, now.day, h, m);
    WipJob job(
      String id,
      String name,
      String code,
      String tag,
      String op,
      WipJobStatus status,
      String zone, {
      int stage = 2,
      CheckStatus zoneCheck = CheckStatus.ok,
      String inspection = 'INS-00312',
      bool done = false,
    }) => WipJob(
      id: id,
      assetName: name,
      assetCode: code,
      tag: tag,
      operation: op,
      status: status,
      zone: zone,
      stages: done ? _stages(5) : _stages(stage),
      tasks: done ? const [] : _tasks(),
      checks: _checks(zone: zoneCheck),
      subAssets: _subAssets(),
      points: _points(),
      inspectionId: inspection,
      stageStarted: false,
      receiptReceived: done,
      qcSubmitted: done,
      activity: [ActivityEntry(at(8, 5), 'Job assigned to operator')],
      zoneVisits: [
        ZoneVisit('ZONE_1', at(8, 10)),
        if (zone != 'ZONE_1') ZoneVisit('ZONE_2', at(8, 55)),
        if (zone == 'ZONE_3') ZoneVisit('ZONE_3', at(9, 30)),
      ],
    );
    return WipData(
      jobs: [
        job('JOB-00438', 'Trolley_01', 'AR000001', 'c30000a3f570', 'PCB Loading', WipJobStatus.inProgress, 'ZONE_3'),
        job(
          'JOB-00439',
          'Trolley_02',
          'AR000002',
          'c30000a3f571',
          'Awaiting arrival',
          WipJobStatus.awaiting,
          'ZONE_1',
          zoneCheck: CheckStatus.notReady,
          inspection: 'INS-00313',
        ),
        job(
          'JOB-00440',
          'Trolley_03',
          'AR000003',
          'c30000a3f572',
          'Inspection',
          WipJobStatus.ready,
          'ZONE_3',
          inspection: 'INS-00314',
        ),
        job(
          'JOB-00436',
          'Cart_07',
          'AR000007',
          'c30000a3f577',
          'Release',
          WipJobStatus.done,
          'ZONE_4',
          done: true,
          inspection: 'INS-00310',
        ),
        job(
          'JOB-00437',
          'Cart_08',
          'AR000008',
          'c30000a3f578',
          'Release',
          WipJobStatus.done,
          'ZONE_4',
          done: true,
          inspection: 'INS-00311',
        ),
      ],
      stock: const {
        'PCB-001': ['MLB-00842', 'MLB-00843'],
        'PSU-014': ['PSU-00317', 'PSU-00318'],
        'DSP-220': ['DSP-01190', 'DSP-01191'],
      },
      lastSynced: at(10, 15),
    );
  }

  @override
  WipJob? jobForCode(WipData data, String code) {
    final c = norm(code);
    if (c.isEmpty) return null;
    for (final j in data.jobs) {
      if ([j.id, j.assetCode, j.tag, j.assetName].any((v) => norm(v) == c)) return j;
    }
    return null;
  }

  @override
  WipJob? search(WipData data, String query) {
    final q = norm(query);
    if (q.isEmpty) return null;
    final exact = jobForCode(data, q);
    if (exact != null) return exact;
    for (final j in data.jobs) {
      if (j.subAssets.any((s) => s.serial != null && norm(s.serial!) == q)) return j;
    }
    for (final j in data.jobs) {
      if ([j.id, j.assetCode, j.assetName].any((v) => norm(v).contains(q))) return j;
    }
    return null;
  }
}

/// Which repository the module uses: the WIP service when `WIP_DATA_MODE=api`, else the in-memory demo.
final wipRepositoryProvider = Provider<WipRepository>(
  (ref) => wipApiMode ? ref.watch(apiWipRepositoryProvider) : const DemoWipRepository(),
);
