using A360.MovementCustody.Api.Reports;
using A360.MovementCustody.Api.Exceptions;
using A360.MovementCustody.Api.Compliance;
using A360.MovementCustody.Integration.Compliance;
using A360.MovementCustody.Api.Planning;
using A360.MovementCustody.Integration.Planning;
using A360.MovementCustody.Api.Transfers;
using A360.MovementCustody.Integration.Transfers;
using A360.MovementCustody.Api.Verification;
using A360.MovementCustody.Integration.Verification;
using A360.MovementCustody.Integration.Inspection;
using A360.MovementCustody.Integration.Audit;
using A360.MovementCustody.Integration.Contracts;
using A360.MovementCustody.Integration.Maintenance;
using A360.MovementCustody.Integration.Wip;
using MongoDB.Driver;
using A360.MovementCustody.Api.Board;
using A360.MovementCustody.Api.Integration;
using A360.MovementCustody.Integration.Administration;
using A360.MovementCustody.Integration.Assets;
using A360.MovementCustody.Integration.Tracking;
using A360.MovementCustody.Integration.Availability;
using A360.MovementCustody.Api.Location;
using A360.MovementCustody.Api.Reservations;
using A360.MovementCustody.Api.Workflow;
using A360.MovementCustody.Repository.Repositories;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using A360.Repository.Sequences;
using A360.Repository.Settings;
using A360.Repository.Outbox;
using A360.Security;

namespace A360.MovementCustody.Api.IoC;

public static class MovementCustodyServiceCollectionExtensions
{
    /// <summary>Permission-matrix module this service's writes are checked against (seeded by Master Data Management).</summary>
    public const string Module = "Movement & Custody";

    /// <summary>Name in audit events and on this service's own token.</summary>
    public const string ServiceName = "MovementCustody";

    public static IServiceCollection AddMovementCustodyApiServices(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var mongoDbSettings = new MongoDbSettings
        {
            ConnectionString = configuration[$"{MongoDbSettings.SectionName}:ConnectionString"] ?? string.Empty,
            DatabaseName = configuration[$"{MongoDbSettings.SectionName}:DatabaseName"] ?? string.Empty
        };

        mongoDbSettings.Validate();

        services.AddSingleton(mongoDbSettings);
        services.AddSingleton<IMongoClient>(_ => new MongoClient(mongoDbSettings.ConnectionString));
        services.AddSingleton(serviceProvider =>
            serviceProvider.GetRequiredService<IMongoClient>().GetDatabase(mongoDbSettings.DatabaseName));
        services.AddSingleton<ISequenceGenerator, MongoSequenceGenerator>();
        services.AddSingleton<INumberingService, NumberingService>();

        // Event log

        services.AddScoped<EventLogRepository>();
        services.AddScoped<IEventLogRepository>(serviceProvider => serviceProvider.GetRequiredService<EventLogRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<EventLogRepository>());
        services.AddA360JwtAuthentication(configuration);
        // Sign-in + role permissions also when the frontend calls this service directly on its own port
        services.AddA360AccessGuard(configuration, Module);
        services.AddScoped<IEventLogger>(serviceProvider => new EventLogger(
            serviceProvider.GetRequiredService<IEventLogRepository>(),
            ServiceName,
            serviceProvider.GetRequiredService<ICurrentUserAccessor>(),
            serviceProvider.GetService<IHttpContextAccessor>()));

        // Integration with the other modules: one adapter per source module, and the availability guard that runs
        // every module's rules again inside the transaction that saves a booking, check-out or movement.

        services.AddSingleton(configuration.GetSection(AvailabilityGuardSettings.SectionName).Get<AvailabilityGuardSettings>()
            ?? new AvailabilityGuardSettings());
        services.AddScoped<AvailabilityGuard>();

        // Assets: master data, lifecycle, parent / child / kit; bookings of retired, disposed or lost assets are cancelled
        services.AddScoped<IAssetCatalog, MongoAssetCatalog>();
        services.AddScoped<IAvailabilityRule, AssetLifecycleRule>();
        // Administration: policies (company → site → category → asset) and the Movement & Custody pick lists.
        services.AddSingleton<IPolicyProvider, MongoPolicyProvider>();
        services.AddSingleton<IMasterListProvider, MongoMasterListProvider>();
        services.AddScoped<IAvailabilityRule, PolicyRule>();
        services.AddScoped<IAvailabilityRule, OpenMovementRule>();
        // Maintenance: under maintenance / planned maintenance blocks; damaged returns and meters go to Maintenance.
        services.AddSingleton(configuration.GetSection(MaintenanceIntegrationSettings.SectionName).Get<MaintenanceIntegrationSettings>()
                              ?? new MaintenanceIntegrationSettings());
        services.AddScoped<IAvailabilityRule, MaintenanceRule>();
        // Inspection: failed inspection, critical findings, overdue statutory inspection, calibration validity.
        services.AddSingleton(configuration.GetSection(InspectionIntegrationSettings.SectionName).Get<InspectionIntegrationSettings>()
                              ?? new InspectionIntegrationSettings());
        services.AddScoped<IInspectionStatusReader, MongoInspectionStatusReader>();
        services.AddScoped<IAvailabilityRule, InspectionRule>();
        // WIP / Operations: active allocations to jobs / projects and running jobs make the asset unavailable.
        services.AddSingleton(configuration.GetSection(WipIntegrationSettings.SectionName).Get<WipIntegrationSettings>() ?? new WipIntegrationSettings());
        services.AddScoped<IWipUsageReader, MongoWipUsageReader>();
        services.AddScoped<IAvailabilityRule, WipRule>();
        // Contracts & ERP: return dates of leased / rented / loaned-in assets, allowed sites; ownership changes go to the ERP.
        services.AddSingleton(configuration.GetSection(ContractIntegrationSettings.SectionName).Get<ContractIntegrationSettings>()
                              ?? new ContractIntegrationSettings());
        services.AddScoped<IContractTermsReader, MongoContractTermsReader>();
        services.AddScoped<IAvailabilityRule, ContractRule>();
        services.AddScoped<ErpHandoff>();
        // Audit & Compliance: audit results set verified locations / open Missing Asset exceptions; compliance holds block.
        var audit = configuration.GetSection(AuditIntegrationSettings.SectionName).Get<AuditIntegrationSettings>() ?? new AuditIntegrationSettings();
        services.AddSingleton(audit);
        services.AddScoped<IAuditResultFeed, MongoAuditResultFeed>();
        services.AddScoped<IComplianceHoldReader>(serviceProvider => new MongoComplianceHoldReader(serviceProvider.GetRequiredService<IMongoDatabase>()));
        services.AddScoped<IAvailabilityRule, ComplianceRule>();
        services.AddScoped<AuditMonitor>();
        services.AddHostedService<AuditMonitorWorker>();
        services.AddScoped<MaintenanceHandoff>();
        services.AddScoped<MovementCustodyIntegration>();

        // Shared services: site / category scope on every write, approver roles, the outbox for sends to other
        // modules (retried, never duplicated) and the service token those sends use.
        services.AddA360ServiceTokens(ServiceName);
        services.AddScoped<AssetAccessScope>();
        services.AddSingleton(configuration.GetSection(ApprovalTaskSyncSettings.SectionName).Get<ApprovalTaskSyncSettings>()
            ?? new ApprovalTaskSyncSettings());
        services.AddSingleton(configuration.GetSection(OutboxSettings.SectionName).Get<OutboxSettings>() ?? new OutboxSettings());
        services.AddSingleton<IOutbox>(serviceProvider => new MongoOutbox(serviceProvider.GetRequiredService<IMongoDatabase>(), ServiceName));
        services.AddScoped<IMongoIndexConfigurator, OutboxIndexConfigurator>();
        services.AddSingleton<IOutboxHandler, ApprovalSyncHandler>();
        services.AddSingleton<IOutboxHandler>(serviceProvider => new MaintenanceOutboxHandler(
            serviceProvider.GetRequiredService<IHttpClientFactory>(), MaintenanceHandoff.WorkOrderMessage));
        services.AddSingleton<IOutboxHandler>(serviceProvider => new MaintenanceOutboxHandler(
            serviceProvider.GetRequiredService<IHttpClientFactory>(), MaintenanceHandoff.MeterReadingMessage));
        services.AddSingleton<IOutboxHandler, ContractsErpHandler>();
        // Notifications: exceptions, ownership decisions and overdue check-outs are published through the outbox.
        var notificationSettings = configuration.GetSection(MovementCustodyNotificationSettings.SectionName).Get<MovementCustodyNotificationSettings>()
                                   ?? new MovementCustodyNotificationSettings();
        services.AddSingleton(notificationSettings);
        services.AddSingleton<NotificationPublisher>();
        services.AddScoped<OverdueCheckOutNotifier>();
        services.AddHostedService<OverdueCheckOutWorker>();
        services.AddSingleton<IOutboxHandler, NotificationsOutboxHandler>();
        services.AddHttpClient(NotificationsOutboxHandler.ClientName, client =>
            {
                client.BaseAddress = new Uri(configuration["Services:NotificationsUrl"] ?? "http://localhost:5530/");
                client.Timeout = TimeSpan.FromSeconds(10);
            })
            .AddA360ServiceAuthorization();
        services.AddHttpClient(ContractsErpHandler.ClientName, client =>
            {
                client.BaseAddress = new Uri(configuration["Services:ContractsUrl"] ?? "http://localhost:5520/");
                client.Timeout = TimeSpan.FromSeconds(10);
            })
            .AddA360ServiceAuthorization();
        services.AddHttpClient(MaintenanceOutboxHandler.ClientName, client =>
            {
                client.BaseAddress = new Uri(configuration["Services:MaintenanceUrl"] ?? "http://localhost:5430/");
                client.Timeout = TimeSpan.FromSeconds(10);
            })
            .AddA360ServiceAuthorization();
        services.AddSingleton<OutboxDispatcher>();
        services.AddHostedService<OutboxWorker>();
        services.AddHttpClient(ApprovalSyncHandler.ClientName, client =>
            {
                client.BaseAddress = new Uri(configuration["Services:WorkflowsUrl"] ?? "http://localhost:5450/");
                client.Timeout = TimeSpan.FromSeconds(10);
            })
            .AddA360ServiceAuthorization();
        services.AddScoped<ApprovalTaskSync>();
        services.AddHostedService<ApprovalTaskSyncWorker>();

        // Tracking & IoT: observed location only (never custody, assignment or expected location), device health,
        // GPS / ETA, exit gates and geofence alerts → Movement & Custody exceptions.
        services.AddSingleton(configuration.GetSection(TrackingSettings.SectionName).Get<TrackingSettings>() ?? new TrackingSettings());
        services.AddScoped<IGeofenceAlertFeed, MongoGeofenceAlertFeed>();
        services.AddScoped<ISiteCoordinates, MongoSiteCoordinates>();
        services.AddSingleton(configuration.GetSection(TemporaryTransferSettings.SectionName).Get<TemporaryTransferSettings>()
            ?? new TemporaryTransferSettings());
        services.AddScoped<TemporaryTransferRepository>();
        services.AddScoped<ITemporaryTransferRepository>(serviceProvider => serviceProvider.GetRequiredService<TemporaryTransferRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<TemporaryTransferRepository>());
        services.AddScoped<ITransferSourceReader, MongoTransferSourceReader>();
        services.AddScoped<AssetHoldings>();
        services.AddScoped<IAvailabilityRule, TemporaryTransferRule>();
        services.AddScoped(serviceProvider => new TemporaryTransferService(
            serviceProvider.GetRequiredService<ITemporaryTransferRepository>(),
            serviceProvider.GetRequiredService<IAssetMovementRepository>(),
            serviceProvider.GetRequiredService<AssetHoldings>(),
            serviceProvider.GetRequiredService<IAssetCurrentLocationRepository>(),
            serviceProvider.GetRequiredService<MovementCustodyIntegration>(),
            serviceProvider.GetRequiredService<IMongoClient>(),
            serviceProvider.GetRequiredService<MovementApprovalSettings>(),
            serviceProvider.GetRequiredService<IVerificationSourceReader>(),
            serviceProvider.GetRequiredService<ITransferSourceReader>(),
            serviceProvider.GetRequiredService<TemporaryTransferSettings>(),
            serviceProvider.GetRequiredService<ICurrentUserAccessor>(),
            serviceProvider.GetRequiredService<IEventLogger>(),
            serviceProvider.GetRequiredService<AssetAccessScope>()));
        services.AddSingleton(configuration.GetSection(MovementPlanningSettings.SectionName).Get<MovementPlanningSettings>()
            ?? new MovementPlanningSettings());
        services.AddScoped<MovementPlanRepository>();
        services.AddScoped<IMovementPlanRepository>(serviceProvider => serviceProvider.GetRequiredService<MovementPlanRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<MovementPlanRepository>());
        services.AddScoped<IPlanningSourceReader, MongoPlanningSourceReader>();
        services.AddScoped(serviceProvider => new MovementPlanService(
            serviceProvider.GetRequiredService<IMovementPlanRepository>(),
            serviceProvider.GetRequiredService<IAssetMovementRepository>(),
            serviceProvider.GetRequiredService<AssetHoldings>(),
            serviceProvider.GetRequiredService<MovementCustodyIntegration>(),
            serviceProvider.GetRequiredService<MovementApprovalSettings>(),
            serviceProvider.GetRequiredService<IVerificationSourceReader>(),
            serviceProvider.GetRequiredService<IPlanningSourceReader>(),
            serviceProvider.GetRequiredService<MovementPlanningSettings>(),
            serviceProvider.GetRequiredService<ICurrentUserAccessor>(),
            serviceProvider.GetRequiredService<IEventLogger>(),
            serviceProvider.GetRequiredService<AssetAccessScope>()));
        services.AddSingleton(configuration.GetSection(CustodyComplianceSettings.SectionName).Get<CustodyComplianceSettings>()
            ?? new CustodyComplianceSettings());
        services.AddScoped<CustodyComplianceRepository>();
        services.AddScoped<ICustodyComplianceRepository>(serviceProvider => serviceProvider.GetRequiredService<CustodyComplianceRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<CustodyComplianceRepository>());
        services.AddScoped<IComplianceSourceReader, MongoComplianceSourceReader>();
        services.AddScoped(serviceProvider => new CustodyComplianceService(
            serviceProvider.GetRequiredService<ICustodyComplianceRepository>(),
            serviceProvider.GetRequiredService<ICustodyRecordRepository>(),
            serviceProvider.GetRequiredService<ITemporaryTransferRepository>(),
            serviceProvider.GetRequiredService<IMovementCustodyExceptionRepository>(),
            serviceProvider.GetRequiredService<MovementCustodyIntegration>(),
            serviceProvider.GetRequiredService<IComplianceSourceReader>(),
            serviceProvider.GetRequiredService<IVerificationSourceReader>(),
            serviceProvider.GetRequiredService<ITransferSourceReader>(),
            serviceProvider.GetRequiredService<CustodyComplianceSettings>(),
            serviceProvider.GetRequiredService<ICurrentUserAccessor>(),
            serviceProvider.GetRequiredService<IEventLogger>()));
        services.AddHostedService<CustodyComplianceWorker>();
        services.AddSingleton(configuration.GetSection(MovementCustodyExceptionSettings.SectionName).Get<MovementCustodyExceptionSettings>()
            ?? new MovementCustodyExceptionSettings());
        services.AddScoped<ExceptionScanner>();
        services.AddScoped<MovementCustodyExceptionService>();
        services.AddHostedService<ExceptionScanWorker>();
        services.AddSingleton(configuration.GetSection(MovementCustodyReportSettings.SectionName).Get<MovementCustodyReportSettings>()
            ?? new MovementCustodyReportSettings());
        services.AddScoped<MovementCustodyReportRepository>();
        services.AddScoped<IMovementCustodyReportRepository>(serviceProvider => serviceProvider.GetRequiredService<MovementCustodyReportRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<MovementCustodyReportRepository>());
        services.AddScoped(serviceProvider => ActivatorUtilities.CreateInstance<ReportDataBuilder>(serviceProvider,
            serviceProvider.GetRequiredService<MovementCustodyExceptionSettings>().StaleLocationHours));
        services.AddScoped<MovementCustodyReportService>();
        services.AddHostedService<ReportSchedulerWorker>();
        services.AddScoped<VerificationCampaignRepository>();
        services.AddScoped<IVerificationCampaignRepository>(serviceProvider => serviceProvider.GetRequiredService<VerificationCampaignRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<VerificationCampaignRepository>());
        services.AddScoped<IVerificationSourceReader, MongoVerificationSourceReader>();
        services.AddScoped(serviceProvider => new VerificationCampaignService(
            serviceProvider.GetRequiredService<IVerificationCampaignRepository>(),
            serviceProvider.GetRequiredService<IVerificationSourceReader>(),
            serviceProvider.GetRequiredService<INumberingService>(),
            serviceProvider.GetRequiredService<ICurrentUserAccessor>(),
            serviceProvider.GetRequiredService<IEventLogger>(),
            serviceProvider.GetRequiredService<ICallerAccessProvider>(),
            serviceProvider.GetRequiredService<IHttpContextAccessor>()));
        services.AddScoped<MovementCustodyExceptionRepository>();
        services.AddScoped<IMovementCustodyExceptionRepository>(serviceProvider => serviceProvider.GetRequiredService<MovementCustodyExceptionRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<MovementCustodyExceptionRepository>());
        services.AddScoped<TrackingMonitor>();
        services.AddScoped<MovementTracking>();
        services.AddHostedService<TrackingMonitorWorker>();
        services.AddSingleton(configuration.GetSection(AssetLifecycleSettings.SectionName).Get<AssetLifecycleSettings>()
            ?? new AssetLifecycleSettings());
        services.AddScoped<AssetLifecycleEnforcer>();
        services.AddHostedService<AssetLifecycleWorker>();

        // Asset movements

        services.AddScoped<AssetMovementRepository>();
        services.AddScoped<IAssetMovementRepository>(serviceProvider => serviceProvider.GetRequiredService<AssetMovementRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<AssetMovementRepository>());

        // Custody records

        services.AddScoped<CustodyRecordRepository>();
        services.AddScoped<ICustodyRecordRepository>(serviceProvider => serviceProvider.GetRequiredService<CustodyRecordRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<CustodyRecordRepository>());

        // Check-Out / Check-In

        services.AddScoped<AssetCheckOutRepository>();
        services.AddScoped<IAssetCheckOutRepository>(serviceProvider => serviceProvider.GetRequiredService<AssetCheckOutRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<AssetCheckOutRepository>());
        services.AddScoped<CheckOutBoardBuilder>();

        // Location history (reads Tracking & IoT and Maps collections)

        services.AddScoped<ITrackedLocationReader, TrackedLocationReader>();
        services.AddScoped<LocationHistoryBuilder>();

        // Current location: asset_current_locations, kept up to date from tag readings by the worker

        services.AddSingleton(configuration.GetSection(CurrentLocationSettings.SectionName).Get<CurrentLocationSettings>()
            ?? new CurrentLocationSettings());
        services.AddScoped<AssetCurrentLocationRepository>();
        services.AddScoped<IAssetCurrentLocationRepository>(serviceProvider => serviceProvider.GetRequiredService<AssetCurrentLocationRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<AssetCurrentLocationRepository>());
        services.AddScoped<CurrentLocationUpdater>();
        services.AddScoped<CurrentLocationBuilder>();
        services.AddHostedService<CurrentLocationWorker>();

        // Reservation Management: asset_reservations; the worker makes automatic check-outs / check-ins

        services.AddSingleton(configuration.GetSection(ReservationSettings.SectionName).Get<ReservationSettings>()
            ?? new ReservationSettings());
        services.AddScoped<AssetReservationRepository>();
        services.AddScoped<IAssetReservationRepository>(serviceProvider => serviceProvider.GetRequiredService<AssetReservationRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<AssetReservationRepository>());
        services.AddScoped<IMaintenanceWindowReader, MaintenanceWindowReader>();
        services.AddScoped<ReservationAvailability>();
        services.AddScoped<ReservationOperations>();
        services.AddScoped<ReservationBoardBuilder>();
        services.AddScoped<ReservationServices>();
        services.AddHostedService<ReservationWorker>();

        // Assignment & ownership

        services.AddScoped<OwnershipAssignmentRepository>();
        services.AddScoped<IOwnershipAssignmentRepository>(serviceProvider => serviceProvider.GetRequiredService<OwnershipAssignmentRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<OwnershipAssignmentRepository>());

        // Ownership changes and the Assignment / Ownership board

        services.AddScoped<OwnershipChangeRequestRepository>();
        services.AddScoped<IOwnershipChangeRequestRepository>(serviceProvider => serviceProvider.GetRequiredService<OwnershipChangeRequestRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<OwnershipChangeRequestRepository>());
        services.AddScoped<IRegisteredAssetReader, RegisteredAssetReader>();
        services.AddScoped<OwnershipBoardBuilder>();
        services.AddScoped<CustodyBoardBuilder>();
        services.AddScoped<MovementBoardBuilder>();
        services.AddSingleton(configuration.GetSection(MovementApprovalSettings.SectionName).Get<MovementApprovalSettings>()
            ?? new MovementApprovalSettings());

        services.AddHostedService<MongoIndexHostedService>();

        services.AddEndpointsApiExplorer();
        services.AddSwaggerGen(options =>
        {
            options.SwaggerDoc("v1", new Microsoft.OpenApi.Models.OpenApiInfo
            {
                Title = "A360 Movement & Custody API",
                Version = "v1"
            });

            // Authorize button: paste the access token from the User Account login.
            var bearer = new Microsoft.OpenApi.Models.OpenApiSecurityScheme
            {
                Type = Microsoft.OpenApi.Models.SecuritySchemeType.Http,
                Scheme = "bearer",
                BearerFormat = "JWT",
                Description = "Access token returned by POST /api/auth/login (then verify-otp / verify-totp when two-factor is on).",
                Reference = new Microsoft.OpenApi.Models.OpenApiReference
                {
                    Type = Microsoft.OpenApi.Models.ReferenceType.SecurityScheme,
                    Id = "Bearer"
                }
            };
            options.AddSecurityDefinition("Bearer", bearer);
            options.AddSecurityRequirement(new Microsoft.OpenApi.Models.OpenApiSecurityRequirement { [bearer] = [] });
        });

        return services;
    }
}
