import 'package:flutter_riverpod/flutter_riverpod.dart';

import 'package:asset360_mobile/data/api/api_client.dart';
import 'package:asset360_mobile/data/api/api_exception.dart';
import 'package:asset360_mobile/data/api/assets/asset_api_models.dart';
import 'package:asset360_mobile/data/api/assets/asset_categories.dart';
import 'package:asset360_mobile/data/api/assets/asset_hierarchy.dart';
import 'package:asset360_mobile/data/api/assets/json_read.dart';

export 'package:asset360_mobile/data/api/assets/asset_api_models.dart';
export 'package:asset360_mobile/data/api/assets/asset_categories.dart';
export 'package:asset360_mobile/data/api/assets/asset_hierarchy.dart';

/// Every Asset service call (API_BASE_URL, docs/backend_ref/Services/Asset/Api/…/Endpoints).
/// Errors come out as [ApiException]: 400 → `fieldErrors` keyed by the server's path
/// ("AssetName", "Purchase.PurchaseCost", on submit "BasicInformation.AssetName"), 404 / 409 →
/// the server's `{"message"}`.
class AssetsApi {
  const AssetsApi(this.client);

  final ApiClient client;

  static const registrations = '/api/asset-registrations';
  static const drafts = '$registrations/drafts';

  /// Draft step endpoints, by the app's step index (0 = Basic Information … 4 = Additional).
  static const stepPaths = [
    'basic-information',
    'classification',
    'location-assignment',
    'purchase-warranty',
    'additional-information',
  ];

  /// GET /api/asset-hierarchy: every Asset Hierarchy item as a flat array (no paging). Sub assets are items whose
  /// parent is an Asset with an asset tag ([SubAssetIndex]).
  Future<List<HierarchyItem>> hierarchy() async =>
      HierarchyItem.parseList((await client.get<Object?>('/api/asset-hierarchy')).data);

  // ---------------------------------------------------------------- registered assets

  /// GET /api/asset-registrations (page from 1; pageSize ≤ 200).
  Future<AssetListPage> list(AssetListQuery query, {int page = 1, int pageSize = AssetListQuery.pageSize}) async {
    final res = await client.get<Object?>(
      registrations,
      query: query.toQuery(page: page, pageSize: pageSize),
    );
    return AssetListPage.fromJson(res.data);
  }

  /// GET /api/asset-registrations/filters.
  Future<AssetListFilters> filters() async =>
      AssetListFilters.fromJson((await client.get<Object?>('$registrations/filters')).data);

  /// GET /api/asset-registrations/{assetRegistrationId} (404 when unknown).
  Future<AssetRegistration> get(String assetRegistrationId) async => AssetRegistration.fromJson(
    jMap((await client.get<Object?>('$registrations/${Uri.encodeComponent(assetRegistrationId)}')).data),
  );

  /// PUT /api/asset-registrations/{assetRegistrationId} (UpdateAssetRegistrationAsync). Each section
  /// sent REPLACES the stored one; sections left out are kept. The whole asset is then checked like a
  /// submit: 400 keyed "Step.Field" (e.g. "LocationAssignment.Location.FloorId"), 409 when the
  /// asset tag is used by another asset or draft, 404 when the asset is gone.
  Future<AssetRegistration> update(String assetRegistrationId, UpdateAssetRegistrationRequest request) async =>
      AssetRegistration.fromJson(
        jMap(
          (await client.put<Object?>(
            '$registrations/${Uri.encodeComponent(assetRegistrationId)}',
            data: request.toJson(),
          )).data,
        ),
      );

  /// DELETE /api/asset-registrations/{assetRegistrationId}: soft delete (204). The asset drops out
  /// of every list and lookup; 404 when it is already gone.
  Future<void> delete(String assetRegistrationId) =>
      client.delete<Object?>('$registrations/${Uri.encodeComponent(assetRegistrationId)}');

  /// GET /api/asset-registrations/lookup?code=&type= — exact, case-insensitive match on asset tag,
  /// barcode (also QR), RFID tag ID, NFC UID or registration ID. Null when nothing matches (404).
  /// A code matching several assets is a 409 (thrown, with the server's message).
  Future<AssetLookupResult?> lookup(String code, {String? type}) async {
    try {
      final res = await client.get<Object?>('$registrations/lookup', query: {'code': code.trim(), 'type': ?type});
      return AssetLookupResult.fromJson(res.data);
    } on ApiException catch (e) {
      if (e.kind == ApiErrorKind.notFound) return null;
      rethrow;
    }
  }

  /// GET /api/asset-registrations/options (fixed dropdowns of the five steps).
  Future<RegistrationOptions> options() async =>
      RegistrationOptions.fromJson((await client.get<Object?>('$registrations/options')).data);

  // ---------------------------------------------------------------- drafts

  /// POST /api/asset-registrations/drafts (step 1). Returns the draft with its new
  /// assetRegistrationId ("AR000123"). 409 when the asset tag is taken.
  Future<AssetRegistration> createDraft(AssetBasicInformation basic, {bool saveAsDraft = false}) async {
    final res = await client.post<Object?>(
      drafts,
      data: {'basicInformation': basic.toJson()},
      query: {if (saveAsDraft) 'saveAsDraft': true},
    );
    return AssetRegistration.fromJson(jMap(res.data));
  }

  /// PUT `/api/asset-registrations/drafts/{id}/<step>` for the app's [step] (0 … 4) with that
  /// section's DTO. [saveAsDraft] skips the required-field checks on the server.
  Future<AssetRegistration> saveStep(String id, int step, AssetRegistration r, {bool saveAsDraft = false}) async {
    final body = switch (step) {
      0 => r.basicInformation.toJson(),
      1 => r.classification.toJson(),
      2 => r.locationAssignment.toJson(),
      3 => r.purchaseWarranty.toJson(),
      _ => r.additionalInformation.toJson(),
    };
    final res = await client.put<Object?>(
      '$drafts/${Uri.encodeComponent(id)}/${stepPaths[step.clamp(0, 4)]}',
      data: body,
      query: {if (saveAsDraft) 'saveAsDraft': true},
    );
    return AssetRegistration.fromJson(jMap(res.data));
  }

  /// GET /api/asset-registrations/drafts (the signed-in user's, newest first).
  Future<List<AssetRegistration>> listDrafts() async => [
    for (final d in jItems((await client.get<Object?>(drafts)).data)) AssetRegistration.fromJson(jMap(d)),
  ];

  Future<AssetRegistration> getDraft(String id) async =>
      AssetRegistration.fromJson(jMap((await client.get<Object?>('$drafts/${Uri.encodeComponent(id)}')).data));

  Future<void> deleteDraft(String id) => client.delete<Object?>('$drafts/${Uri.encodeComponent(id)}');

  /// POST …/drafts/{id}/submit → the registered asset (same id). 400 errors are keyed
  /// `<Step>.<Field>` (e.g. "Classification.Department").
  Future<AssetRegistration> submitDraft(String id) async =>
      AssetRegistration.fromJson(jMap((await client.post<Object?>('$drafts/${Uri.encodeComponent(id)}/submit')).data));

  // ---------------------------------------------------------------- images & documents

  /// GET /api/asset-images?assetRegistrationId= (pageSize ≤ 200).
  Future<PagedResult<AssetImageRecord>> images(String assetRegistrationId, {int pageSize = 200}) async =>
      PagedResult.fromJson(
        (await client.get<Object?>(
          '/api/asset-images',
          query: {'assetRegistrationId': assetRegistrationId, 'pageSize': pageSize},
        )).data,
        AssetImageRecord.fromJson,
      );

  /// POST /api/asset-images (one record per image per asset). Returns the created images.
  Future<List<AssetImageRecord>> createImages(CreateAssetImagesRequest request) async => [
    for (final i in jItems((await client.post<Object?>('/api/asset-images', data: request.toJson())).data))
      AssetImageRecord.fromJson(i),
  ];

  /// GET /api/asset-documents?assetRegistrationId= (also search, documentType, lifecycleStage, status).
  Future<PagedResult<AssetDocumentRecord>> documents(String assetRegistrationId, {int pageSize = 200}) async =>
      PagedResult.fromJson(
        (await client.get<Object?>(
          '/api/asset-documents',
          query: {'assetRegistrationId': assetRegistrationId, 'pageSize': pageSize},
        )).data,
        AssetDocumentRecord.fromJson,
      );

  /// POST /api/asset-documents.
  Future<List<AssetDocumentRecord>> createDocument(CreateAssetDocumentRequest request) async => [
    for (final d in jItems((await client.post<Object?>('/api/asset-documents', data: request.toJson())).data))
      AssetDocumentRecord.fromJson(d),
  ];

  // ---------------------------------------------------------------- components, condition, criticality

  /// GET /api/asset-registrations/{id}/components/tree (top-level components with children).
  Future<List<AssetComponentNode>> componentTree(String assetRegistrationId) async => [
    for (final n in jItems(
      (await client.get<Object?>('$registrations/${Uri.encodeComponent(assetRegistrationId)}/components/tree')).data,
    ))
      AssetComponentNode.fromJson(n),
  ];

  /// GET /api/asset-condition-assessments/current?assetRegistrationId= (null when none yet: 404).
  Future<AssetConditionAssessment?> currentCondition(String assetRegistrationId) => _orNull(
    () async => AssetConditionAssessment.fromJson(
      (await client.get<Object?>(
        '/api/asset-condition-assessments/current',
        query: {'assetRegistrationId': assetRegistrationId},
      )).data,
    ),
  );

  /// GET /api/asset-condition-assessments/ratings (Excellent … Critical).
  Future<List<String>> conditionRatings() async =>
      jStrings((await client.get<Object?>('/api/asset-condition-assessments/ratings')).data);

  /// POST /api/asset-condition-assessments.
  Future<AssetConditionAssessment> createConditionAssessment(CreateConditionAssessmentRequest request) async =>
      AssetConditionAssessment.fromJson(
        (await client.post<Object?>('/api/asset-condition-assessments', data: request.toJson())).data,
      );

  /// POST /api/asset-assignments (confirm, not a draft): Assign Custodian and Check Out.
  Future<AssetAssignmentRecord> createAssignment(CreateAssetAssignmentRequest request) async =>
      AssetAssignmentRecord.fromJson(
        (await client.post<Object?>('/api/asset-assignments', data: request.toJson())).data,
      );

  /// GET /api/asset-assignments?assetRegistrationId=&status=: the assignments holding an asset
  /// (every status unless [status] is given).
  Future<AssetAssignmentPage> assignments({
    String? assetRegistrationId,
    String? status,
    int page = 1,
    int pageSize = 50,
  }) async => AssetAssignmentPage.fromJson(
    (await client.get<Object?>(
      '/api/asset-assignments',
      query: {'assetRegistrationId': ?assetRegistrationId, 'status': ?status, 'page': page, 'pageSize': pageSize},
    )).data,
  );

  /// The asset's Active assignment (the one to end on Check In / Return), or null when it has none.
  Future<AssetAssignmentRecord?> activeAssignment(String assetRegistrationId) async {
    final page = await assignments(
      assetRegistrationId: assetRegistrationId,
      status: AssetAssignmentRecord.active,
      pageSize: 10,
    );
    return page.items
        .where((a) => a.isActive && (a.assetIds.isEmpty || a.assetIds.contains(assetRegistrationId)))
        .firstOrNull;
  }

  /// POST /api/asset-assignments/{id}/return (End Assignment): the returned assignment ("Returned").
  /// The asset gets back the status it had before (or "Available").
  Future<AssetAssignmentRecord> returnAssignment(String id, ReturnAssetAssignmentRequest request) async =>
      AssetAssignmentRecord.fromJson(
        (await client.post<Object?>(
          '/api/asset-assignments/${Uri.encodeComponent(id)}/return',
          data: request.toJson(),
        )).data,
      );

  /// GET /api/asset-assignments/options: AssignTo targets, other entity types, selection modes.
  Future<AssignmentOptions> assignmentOptions() async =>
      AssignmentOptions.fromJson((await client.get<Object?>('/api/asset-assignments/options')).data);

  /// GET /api/asset-criticality/current?assetRegistrationId= (null when none yet: 404).
  Future<AssetCriticalityAssessment?> currentCriticality(String assetRegistrationId) => _orNull(
    () async => AssetCriticalityAssessment.fromJson(
      (await client.get<Object?>(
        '/api/asset-criticality/current',
        query: {'assetRegistrationId': assetRegistrationId},
      )).data,
    ),
  );

  // ---------------------------------------------------------------- categories (same source as the web form)

  static const categoriesPath = '/api/asset-categories';
  static const categoryTypesPath = '/api/asset-category-types';

  /// GET /api/asset-categories (every level), or with [parentCategoryId] the sub categories of one category.
  /// Only the categories offered on mobile ([AssetCategory.visibleOnMobile]).
  Future<List<AssetCategory>> categories({String? parentCategoryId}) async => parseAssetCategories(
    (await client.get<Object?>(
      categoriesPath,
      query: parentCategoryId == null ? null : {'parentCategoryId': parentCategoryId},
    )).data,
  );

  /// GET /api/asset-category-types?categoryId= — the asset types of a category or sub category (every
  /// type when [categoryId] is null).
  Future<List<AssetCategoryType>> categoryTypes(String? categoryId) async => parseAssetCategoryTypes(
    (await client.get<Object?>(categoryTypesPath, query: categoryId == null ? null : {'categoryId': categoryId})).data,
  );

  static Future<T?> _orNull<T>(Future<T> Function() call) async {
    try {
      return await call();
    } on ApiException catch (e) {
      if (e.kind == ApiErrorKind.notFound) return null;
      rethrow;
    }
  }
}

final assetsApiProvider = Provider<AssetsApi>((ref) => AssetsApi(ref.watch(apiClientProvider)));
