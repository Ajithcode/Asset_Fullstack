import 'package:asset360_mobile/data/api/assets/asset_hierarchy.dart';
import 'package:flutter_test/flutter_test.dart';

/// hierarchyType (Physical / Functional) on GET /api/asset-hierarchy (backend 942b7c34): only Physical children are
/// sub assets; a missing field (the current demo server) counts as Physical.
void main() {
  Map<String, Object?> node(
    String id,
    String name, {
    String? parent,
    String? type,
    String? reg,
    String kind = 'Asset',
    String? tag,
  }) => {
    'id': id,
    'name': name,
    'itemKind': kind,
    'parentId': ?parent,
    'hierarchyType': ?type,
    'assetRegistrationId': reg,
    'assetTag': ?tag,
  };

  test('parsed: Physical / Functional / absent', () {
    final items = HierarchyItem.parseList([
      node('1', 'A', type: 'Physical'),
      node('2', 'B', type: 'functional'),
      node('3', 'C'),
    ]);
    expect(items.map((i) => i.hierarchyType), ['Physical', 'functional', null]);
    expect(items.map((i) => i.isPhysical), [true, false, true]);
  });

  test('only Physical children are sub assets (Functional left out of the list and the children)', () {
    final items = HierarchyItem.parseList([
      node('p', 'Trolley', reg: 'AR1', tag: 'TRL-1'),
      node('c1', 'Wheel', parent: 'p', type: 'Physical', kind: 'Part'),
      node('c2', 'Cooling function', parent: 'p', type: 'Functional', kind: 'Part'),
      node('c3', 'Handle', parent: 'p', kind: 'Part'),
    ]);
    final index = SubAssetIndex.build(items);
    expect(index.forAsset(assetRegistrationId: 'AR1').map((e) => e.name), ['Handle', 'Wheel']);
    expect(index.childrenOf(items.first).map((e) => e.name), ['Handle', 'Wheel']);
  });

  test('a Functional parent has no sub assets and its asset gets no "Sub asset of" note', () {
    final index = SubAssetIndex.build(
      HierarchyItem.parseList([
        node('f', 'Line function', reg: 'AR9', type: 'Functional'),
        node('x', 'Pump', parent: 'f', reg: 'AR10', type: 'Physical'),
      ]),
    );
    expect(index.forAsset(assetRegistrationId: 'AR9'), isEmpty);
    expect(index.parentNote(assetRegistrationId: 'AR10'), isNull);
  });

  test('the current demo server (no hierarchyType anywhere) behaves exactly as before', () {
    final index = SubAssetIndex.build(
      HierarchyItem.parseList([node('p', 'Laptop 01', reg: 'AR1'), node('c', 'Mouse', parent: 'p', kind: 'Part')]),
    );
    expect(index.forAsset(assetRegistrationId: 'AR1').map((e) => e.name), ['Mouse']);
  });
}
