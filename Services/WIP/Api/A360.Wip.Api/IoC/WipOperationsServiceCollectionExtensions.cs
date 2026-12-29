using A360.Domain.Entities;
using A360.Repository.Repositories;
using A360.Wip.Api.Operations;
using A360.Wip.Domain.Entities;
using A360.Wip.Repository.Repositories.Operations;
using MongoDB.Driver;

namespace A360.Wip.Api.IoC;

/// <summary>Stores, indexes and services of the WIP execution layer (process routing, execution, WIP tracking, performance).</summary>
public static class WipOperationsServiceCollectionExtensions
{
    public static IServiceCollection AddWipOperations(this IServiceCollection services, IConfiguration configuration)
    {
        static IndexKeysDefinitionBuilder<T> K<T>() => Builders<T>.IndexKeys;


        services.AddWipStore<ProcessVersion>("process_versions",
            Ix(K<ProcessVersion>().Ascending(x => x.ProcessId).Descending(x => x.Version), new CreateIndexOptions { Name = "ix_process_version" }));

        services.AddWipStore<JobStageInstance>("job_stage_instances",
            Ix(K<JobStageInstance>().Ascending(x => x.JobOrderId).Ascending(x => x.StageNo), new CreateIndexOptions { Name = "ix_stage_job_no", Unique = true }),
            Ix(K<JobStageInstance>().Ascending(x => x.StationId).Ascending(x => x.Status), new CreateIndexOptions { Name = "ix_stage_station_status" }),
            Ix(K<JobStageInstance>().Ascending(x => x.ClientId).Ascending(x => x.Status), new CreateIndexOptions { Name = "ix_stage_client_status" }));

        services.AddWipStore<JobTaskInstance>("job_task_instances",
            Ix(K<JobTaskInstance>().Ascending(x => x.JobOrderId).Ascending(x => x.StageNo), new CreateIndexOptions { Name = "ix_task_job_stage" }),
            Ix(K<JobTaskInstance>().Ascending(x => x.StageInstanceId), new CreateIndexOptions { Name = "ix_task_stage_instance" }));

        services.AddWipStore<JobExecutionEvent>("job_execution_events",
            Ix(K<JobExecutionEvent>().Ascending(x => x.JobOrderId).Descending(x => x.EventTime), new CreateIndexOptions { Name = "ix_exec_job_time" }),
            Ix(K<JobExecutionEvent>().Ascending(x => x.ClientId).Descending(x => x.EventTime), new CreateIndexOptions { Name = "ix_exec_client_time" }),
            Ix(K<JobExecutionEvent>().Ascending(x => x.DeviceEventId), new CreateIndexOptions { Name = "ix_exec_device_event", Sparse = true }));

        services.AddWipStore<WipItem>("wip_items",
            Ix(K<WipItem>().Ascending(x => x.ClientId).Ascending(x => x.WipItemNo), new CreateIndexOptions { Name = "ix_wip_client_no" }),
            Ix(K<WipItem>().Ascending(x => x.ClientId).Ascending(x => x.SerialNo), new CreateIndexOptions { Name = "ix_wip_serial" }),
            Ix(K<WipItem>().Ascending(x => x.Barcode), new CreateIndexOptions { Name = "ix_wip_barcode" }),
            Ix(K<WipItem>().Ascending(x => x.RfidEpc), new CreateIndexOptions { Name = "ix_wip_epc" }),
            Ix(K<WipItem>().Ascending(x => x.JobOrderId), new CreateIndexOptions { Name = "ix_wip_job" }),
            Ix(K<WipItem>().Ascending(x => x.CarrierId), new CreateIndexOptions { Name = "ix_wip_carrier" }),
            Ix(K<WipItem>().Ascending(x => x.CurrentStationId).Ascending(x => x.WipStatus), new CreateIndexOptions { Name = "ix_wip_station_status" }));

        services.AddWipStore<WipCarrierLink>("wip_carrier_links",
            Ix(K<WipCarrierLink>().Ascending(x => x.WipItemId).Ascending(x => x.IsActive), new CreateIndexOptions { Name = "ix_link_item_active" }),
            Ix(K<WipCarrierLink>().Ascending(x => x.CarrierId).Ascending(x => x.IsActive), new CreateIndexOptions { Name = "ix_link_carrier_active" }),
            Ix(K<WipCarrierLink>().Ascending(x => x.JobOrderId), new CreateIndexOptions { Name = "ix_link_job" }),
            // Database-level guarantee: one active carrier link per item.
            Ix(K<WipCarrierLink>().Ascending(x => x.WipItemId).Ascending(x => x.RelationshipType),
                new CreateIndexOptions<WipCarrierLink>
                {
                    Name = "ux_link_one_active_carrier",
                    Unique = true,
                    PartialFilterExpression = Builders<WipCarrierLink>.Filter.Eq(x => x.IsActive, true)
                        & Builders<WipCarrierLink>.Filter.Eq(x => x.RelationshipType, WipLinkTypes.ItemOnCarrier)
                        & Builders<WipCarrierLink>.Filter.Eq(x => x.IsDeleted, false)
                }));

        services.AddWipStore<TraceabilityEvent>("traceability_events",
            Ix(K<TraceabilityEvent>().Ascending(x => x.WipItemId).Ascending(x => x.EventTime), new CreateIndexOptions { Name = "ix_trace_item_time" }),
            Ix(K<TraceabilityEvent>().Ascending(x => x.SerialNo), new CreateIndexOptions { Name = "ix_trace_serial" }),
            Ix(K<TraceabilityEvent>().Ascending(x => x.BatchNo), new CreateIndexOptions { Name = "ix_trace_batch" }),
            Ix(K<TraceabilityEvent>().Ascending(x => x.InputBatches), new CreateIndexOptions { Name = "ix_trace_input_batches" }),
            Ix(K<TraceabilityEvent>().Ascending(x => x.JobOrderId).Ascending(x => x.EventTime), new CreateIndexOptions { Name = "ix_trace_job_time" }));

        services.AddWipStore<WipDeviceEvent>("wip_device_events",
            Ix(K<WipDeviceEvent>().Ascending(x => x.ClientId).Ascending(x => x.SourceSystem).Ascending(x => x.SourceEventId),
                new CreateIndexOptions { Name = "ux_device_event_source", Unique = true }),
            Ix(K<WipDeviceEvent>().Ascending(x => x.ClientId).Descending(x => x.EventTime), new CreateIndexOptions { Name = "ix_device_event_time" }));

        services.AddWipStore<WipCarrierState>("wip_carrier_states",
            Ix(K<WipCarrierState>().Ascending(x => x.ClientId).Ascending(x => x.CarrierId), new CreateIndexOptions { Name = "ux_carrier_state", Unique = true }),
            Ix(K<WipCarrierState>().Ascending(x => x.StationId), new CreateIndexOptions { Name = "ix_carrier_state_station" }));

        services.AddWipStore<WorkCenter>("work_centers",
            Ix(K<WorkCenter>().Ascending(x => x.ClientId).Ascending(x => x.WorkCenterCode), new CreateIndexOptions { Name = "ix_work_center_code" }),
            Ix(K<WorkCenter>().Ascending("stations.station_code"), new CreateIndexOptions { Name = "ix_work_center_station" }),
            Ix(K<WorkCenter>().Ascending("stations.zone_id"), new CreateIndexOptions { Name = "ix_work_center_zone" }));

        services.AddWipStore<ResourceAllocation>("resource_allocations",
            Ix(K<ResourceAllocation>().Ascending(x => x.ResourceMasterId).Ascending(x => x.PlannedStart), new CreateIndexOptions { Name = "ix_alloc_resource_start" }),
            Ix(K<ResourceAllocation>().Ascending(x => x.JobOrderId), new CreateIndexOptions { Name = "ix_alloc_job" }));

        services.AddWipStore<ProductionOutput>("production_outputs",
            Ix(K<ProductionOutput>().Ascending(x => x.JobOrderId), new CreateIndexOptions { Name = "ix_output_job" }),
            Ix(K<ProductionOutput>().Ascending(x => x.ClientId).Descending(x => x.CreatedAt), new CreateIndexOptions { Name = "ix_output_client_created" }),
            Ix(K<ProductionOutput>().Ascending(x => x.BatchNo), new CreateIndexOptions { Name = "ix_output_batch" }));

        services.AddWipStore<SlaInstance>("sla_instances",
            Ix(K<SlaInstance>().Ascending(x => x.JobOrderId).Ascending(x => x.SlaType).Ascending(x => x.StageNo), new CreateIndexOptions { Name = "ix_sla_job_type" }),
            Ix(K<SlaInstance>().Ascending(x => x.ClientId).Ascending(x => x.SlaState), new CreateIndexOptions { Name = "ix_sla_client_state" }));

        // Existing collections reused by the execution layer (no new indexes).
        services.AddWipStore<IssueMaster>("issue_masters");
        services.AddWipStore<MaterialConsumption>("material_consumptions");
        services.AddWipStore<ResourceMaster>("resource_masters");
        services.AddWipStore<AlertMaster>("alert_masters");
        services.AddWipStore<PermitMaster>("permit_masters");
        services.AddWipStore<SlaMaster>("sla_masters");
        services.AddWipStore<KpiMaster>("kpi_masters");
        services.AddWipStore<JobOrder>("job_masters");

        // Job Planning, Material Requirements, Quality Gate & Rework, Job Costing, Asset Linking screens.
        services.AddWipStore<ScheduleBar>("wip_schedule_bars",
            Ix(K<ScheduleBar>().Ascending(x => x.ClientId).Ascending(x => x.JobOrderId), new CreateIndexOptions { Name = "ix_bar_job" }),
            Ix(K<ScheduleBar>().Ascending(x => x.WorkCenterCode).Ascending(x => x.Start), new CreateIndexOptions { Name = "ix_bar_center_start" }));
        services.AddWipStore<ResourceBlock>("wip_resource_blocks",
            Ix(K<ResourceBlock>().Ascending(x => x.ResourceId).Ascending(x => x.From), new CreateIndexOptions { Name = "ix_block_resource" }));
        services.AddWipStore<JobBomLine>("wip_job_bom_lines",
            Ix(K<JobBomLine>().Ascending(x => x.JobOrderId).Ascending(x => x.Sequence), new CreateIndexOptions { Name = "ix_bom_job" }));
        services.AddWipStore<MaterialIssueRequest>("wip_material_issue_requests",
            Ix(K<MaterialIssueRequest>().Ascending(x => x.ClientId).Ascending(x => x.RequestNo), new CreateIndexOptions { Name = "ix_mir_no" }),
            Ix(K<MaterialIssueRequest>().Ascending(x => x.JobOrderId), new CreateIndexOptions { Name = "ix_mir_job" }));
        services.AddWipStore<QualityGate>("wip_quality_gates",
            Ix(K<QualityGate>().Ascending(x => x.ClientId).Ascending(x => x.GateCode), new CreateIndexOptions { Name = "ix_gate_code" }));
        services.AddWipStore<DefectCode>("wip_defect_codes",
            Ix(K<DefectCode>().Ascending(x => x.ClientId).Ascending(x => x.Code), new CreateIndexOptions { Name = "ix_defect_code" }));
        services.AddWipStore<GateInspection>("wip_gate_inspections",
            Ix(K<GateInspection>().Ascending(x => x.ClientId).Ascending(x => x.Result), new CreateIndexOptions { Name = "ix_inspection_result" }),
            Ix(K<GateInspection>().Ascending(x => x.GateCode).Ascending(x => x.ArrivedAt), new CreateIndexOptions { Name = "ix_inspection_gate" }));
        services.AddWipStore<NonConformance>("wip_ncrs",
            Ix(K<NonConformance>().Ascending(x => x.ClientId).Ascending(x => x.NcrNo), new CreateIndexOptions { Name = "ix_ncr_no" }));
        services.AddWipStore<ReworkOrder>("wip_rework_orders",
            Ix(K<ReworkOrder>().Ascending(x => x.ClientId).Ascending(x => x.ReworkStatus), new CreateIndexOptions { Name = "ix_rework_status" }));
        services.AddWipStore<JobCostSheet>("wip_job_costs",
            Ix(K<JobCostSheet>().Ascending(x => x.ClientId).Ascending(x => x.JobOrderId), new CreateIndexOptions { Name = "ix_cost_job" }));
        services.AddWipStore<AssetLink>("wip_asset_links",
            Ix(K<AssetLink>().Ascending(x => x.ClientId).Ascending(x => x.LinkNo), new CreateIndexOptions { Name = "ix_asset_link_no" }),
            Ix(K<AssetLink>().Ascending("primary.code"), new CreateIndexOptions { Name = "ix_asset_link_primary" }),
            Ix(K<AssetLink>().Ascending("linked.code"), new CreateIndexOptions { Name = "ix_asset_link_child" }));
        services.AddWipStore<AssetLinking>("asset_linkings");
        services.AddWipStore<WipDeviceCommand>("wip_device_commands",
            Ix(K<WipDeviceCommand>().Ascending(x => x.ClientId).Ascending(x => x.CommandNo), new CreateIndexOptions { Name = "ix_device_command_no" }));
        services.AddWipStore<ProgressAttachment>("progress_log_attachments",
            Ix(K<ProgressAttachment>().Ascending(x => x.ClientId).Ascending(x => x.JobId), new CreateIndexOptions { Name = "ix_progress_attachment_job" }));

        services.AddScoped<ProcessVersioning>();
        services.AddScoped<WipScreenSync>();
        services.AddScoped<PermitGuard>();
        services.AddScoped<SlaTracker>();
        services.AddScoped<JobExecutionService>();
        services.AddScoped<WipTrackingService>();
        services.AddScoped<MaterialService>();
        services.AddScoped<ProductionService>();
        services.AddScoped<IssueService>();
        services.AddScoped<DeviceEventService>();
        services.AddScoped<WipMonitorService>();
        services.AddScoped<A360.Wip.Api.Endpoints.WipKpiCalculator>();
        services.AddScoped<WipDashboardSites>();
        services.AddScoped<WipDashboardService>();
        services.AddHostedService<WipMonitorHostedService>();

        // Ports to modules that do not expose the needed API yet (see the implementations' notes).
        services.AddSingleton<IInventoryGateway, PendingInventoryGateway>();
        services.AddSingleton<IDeviceCommandGateway, UnsupportedDeviceCommandGateway>();

        return services;
    }

    private static CreateIndexModel<T> Ix<T>(IndexKeysDefinition<T> keys, CreateIndexOptions options) => new(keys, options);

    private static void AddWipStore<T>(this IServiceCollection services, string collection, params CreateIndexModel<T>[] indexes)
        where T : BaseEntity
    {
        services.AddScoped(sp => new WipStore<T>(sp.GetRequiredService<IMongoDatabase>(), collection, indexes));
        services.AddScoped<IWipStore<T>>(sp => sp.GetRequiredService<WipStore<T>>());

        if (indexes.Length > 0)
        {
            services.AddScoped<IMongoIndexConfigurator>(sp => sp.GetRequiredService<WipStore<T>>());
        }
    }
}
