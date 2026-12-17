namespace A360.SharedPlatform.Api.SignatureEngine.Workflows;

/// <summary>
/// Puts the shared default stamps (APPROVED, REVIEWED, REJECTED, CONFIDENTIAL, DRAFT, FOR INFORMATION) and signing
/// workflows in place at start-up; ones already there (by seed key) are left alone, so changes made to them stay.
/// </summary>
public sealed class SignatureSeeder(IServiceScopeFactory scopes, ILogger<SignatureSeeder> logger) : BackgroundService
{
    private static readonly (string Code, string Text, string Category, string Color)[] Stamps =
    [
        ("APPROVED", "APPROVED", "Approval", "#1E7B34"),
        ("REVIEWED", "REVIEWED", "Review", "#1D4ED8"),
        ("REJECTED", "REJECTED", "Approval", "#B91C1C"),
        ("CONFIDENTIAL", "CONFIDENTIAL", "Security", "#6D28D9"),
        ("DRAFT", "DRAFT", "Document", "#4B5563"),
        ("FOR-INFORMATION", "FOR INFORMATION", "Workflow", "#1D4ED8")
    ];

    private static readonly (string Key, string Name, string Kind, string Description, (string Label, string Meaning)[] Steps, string? Stamp, int Days)[] Workflows =
    [
        ("contract-esign", "Contract Approval & e-Sign", SignatureRequestKinds.Signing, "The service provider signs, then the client approver.",
            [("Service Provider", SignatureMeanings.Approved), ("Client Approver", SignatureMeanings.Approved)], null, 7),
        ("document-signoff", "Document Sign-off", SignatureRequestKinds.Signing, "Signers sign in the order given.", [("Signer", SignatureMeanings.Approved)], null, 5),
        ("acknowledgement", "Read & Acknowledge", SignatureRequestKinds.Signing, "Each person acknowledges they have read the document.",
            [("Reader", SignatureMeanings.Acknowledged)], null, 7),
        ("standard-approval", "Standard Approval", SignatureRequestKinds.Approval, "One approver; APPROVED is stamped when approved.",
            [("Approver", SignatureMeanings.Approved)], "APPROVED", 3),
        ("review-approval", "Review & Approve", SignatureRequestKinds.Approval, "One approver reviews; REVIEWED is stamped when done.",
            [("Reviewer", SignatureMeanings.Reviewed)], "REVIEWED", 5)
    ];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            using var scope = scopes.CreateScope();
            var stamps = scope.ServiceProvider.GetRequiredService<StampDesignRepository>();
            var workflows = scope.ServiceProvider.GetRequiredService<SigningWorkflowRepository>();
            var numbers = scope.ServiceProvider.GetRequiredService<SignatureNumbers>();
            var now = DateTime.UtcNow;
            foreach (var (code, text, category, color) in Stamps)
            {
                var key = "stamp/" + code.ToLowerInvariant();
                if (await stamps.SeededAsync(key, stoppingToken) is not null || await stamps.GetByCodeAsync(code, null, stoppingToken) is { ClientId: null }) continue;
                await stamps.CreateAsync(new StampDesign
                {
                    Code = code, Name = text, Text = text, Category = category, Type = category == "Approval" ? StampTypes.Approval : StampTypes.Custom,
                    StampKind = StampKinds.Text, Shape = StampShapes.Rectangle, Color = color, BorderColor = color, BorderStyle = StampBorderStyles.Solid,
                    Font = "Segoe UI", FontSize = 28, IncludeSignerName = true, IncludeDateTime = true, SubText = StampService.AutoSubText(true, true),
                    Rotation = -8, SeedKey = key, Status = StampDesignStatus.Active, CreatedAt = now, CreatedBy = "built-in", UpdatedAt = now, UpdatedBy = "built-in"
                }, stoppingToken);
            }

            foreach (var (key, name, kind, description, steps, stamp, days) in Workflows)
            {
                if (await workflows.SeededAsync("workflow/" + key, stoppingToken) is not null) continue;
                await workflows.CreateAsync(new SigningWorkflow
                {
                    Code = await numbers.WorkflowAsync(null, stoppingToken), Name = name, Description = description, Kind = kind,
                    Steps = steps.Select((s, i) => new SigningWorkflowStep { Order = i + 1, Label = s.Label, Meaning = s.Meaning }).ToList(),
                    CompletionStampCode = stamp, DueDays = days, SeedKey = "workflow/" + key, Status = SigningWorkflowStatus.Active,
                    CreatedAt = now, CreatedBy = "built-in", UpdatedAt = now, UpdatedBy = "built-in"
                }, stoppingToken);
            }
        }
        catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "Default stamps and signing workflows could not be put in place.");
        }
    }
}
