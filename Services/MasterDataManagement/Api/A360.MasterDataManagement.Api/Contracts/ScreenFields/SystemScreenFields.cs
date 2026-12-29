using System.Text.Json.Serialization;
using A360.MasterDataManagement.Api.Validation;
using A360.MasterDataManagement.Domain.Entities;

namespace A360.MasterDataManagement.Api.Contracts;

/// <summary>Chart Type screen.</summary>
public abstract record ChartTypeScreenFields : ScreenFields
{
    public string? PreviewType { get => Get<string?>(); set => Set(value); }

    protected override void Check(Dictionary<string, string[]> errors) =>
        InventoryValidation.Choice(errors, nameof(PreviewType), PreviewType, ChartTypeChoices.PreviewIcons, "Preview");

    internal void Apply(ChartType e)
    {
        if (Has(nameof(PreviewType)))
        {
            e.PreviewIcon = PeopleOptions.Match(ChartTypeChoices.PreviewIcons, PreviewType);
        }
    }

    internal void Fill(ChartType e) => PreviewType = e.PreviewIcon;
}

/// <summary>User Management screen.</summary>
public abstract record SystemUserScreenFields : ScreenFields
{
    public string? Code { get => Get<string?>(); set => Set(value); }

    public string? EmployeeId { get => Get<string?>(); set => Set(value); }

    public List<string>? Sites { get => Get<List<string>?>(); set => Set(value); }

    [JsonConverter(typeof(CalendarDateConverter))]
    public DateTime? AccountExpiry { get => Get<DateTime?>(); set => Set(value); }

    public bool? MfaRequired { get => Get<bool?>(); set => Set(value); }

    public bool? MustChangePassword { get => Get<bool?>(); set => Set(value); }

    public bool? SendInvite { get => Get<bool?>(); set => Set(value); }

    public string? Language { get => Get<string?>(); set => Set(value); }

    public string? TimeZone { get => Get<string?>(); set => Set(value); }

    public string? DateFormat { get => Get<string?>(); set => Set(value); }

    public bool? EmailNotifications { get => Get<bool?>(); set => Set(value); }

    public bool? SmsNotifications { get => Get<bool?>(); set => Set(value); }

    protected virtual MasterDataReferenceDto? PickedDepartment => null;

    protected virtual MasterDataReferenceDto? PickedPrimaryRole => null;

    protected virtual List<MasterDataReferenceDto>? PickedAdditionalRoles => null;

    protected override void Check(Dictionary<string, string[]> errors)
    {
        // The screen keeps a department or role whose record is gone by its name.
        if (!string.IsNullOrWhiteSpace(PickedDepartment?.Name))
        {
            errors.Remove("Department");
        }

        if (!string.IsNullOrWhiteSpace(PickedPrimaryRole?.Name))
        {
            errors.Remove("PrimaryRole");
        }

        if (PickedAdditionalRoles?.All(role => !string.IsNullOrWhiteSpace(role?.Name) || !string.IsNullOrWhiteSpace(role?.Id)) == true)
        {
            errors.Remove("AdditionalRoles");
        }

        Text(errors, nameof(Code), Code, "Code", AssetMasterSectionValidation.CodeMaxLength);
        Text(errors, nameof(EmployeeId), EmployeeId, "Employee", 50);
        Text(errors, nameof(Language), Language, "Language", 50);
        Text(errors, nameof(TimeZone), TimeZone, "Time zone", 100);
        Text(errors, nameof(DateFormat), DateFormat, "Date format", 50);
        Texts(errors, nameof(Sites), Sites, "sites");
    }

    internal void Apply(SystemUser e)
    {
        if (Has(nameof(Code)))
        {
            e.Code = AssetMasterText.TrimOrNull(Code);
        }

        if (Has(nameof(EmployeeId)))
        {
            e.EmployeeId = AssetMasterText.TrimOrNull(EmployeeId);
        }

        if (Has(nameof(Sites)))
        {
            e.Sites = AssetMasterText.CleanOptions(Sites);
        }

        if (Has(nameof(AccountExpiry)))
        {
            e.AccountExpiry = AccountExpiry;
        }

        if (Has(nameof(MfaRequired)))
        {
            e.MfaRequired = MfaRequired ?? false;
        }

        if (Has(nameof(MustChangePassword)))
        {
            e.MustChangePassword = MustChangePassword ?? false;
        }

        if (Has(nameof(SendInvite)))
        {
            e.SendInvite = SendInvite ?? false;
        }

        if (Has(nameof(Language)))
        {
            e.Language = AssetMasterText.TrimOrNull(Language);
        }

        if (Has(nameof(TimeZone)))
        {
            e.TimeZone = AssetMasterText.TrimOrNull(TimeZone);
        }

        if (Has(nameof(DateFormat)))
        {
            e.DateFormat = AssetMasterText.TrimOrNull(DateFormat);
        }

        if (Has(nameof(EmailNotifications)))
        {
            e.EmailNotifications = EmailNotifications ?? false;
        }

        if (Has(nameof(SmsNotifications)))
        {
            e.SmsNotifications = SmsNotifications ?? false;
        }
    }

    internal void Fill(SystemUser e)
    {
        Code = e.Code;
        EmployeeId = e.EmployeeId;
        Sites = e.Sites ?? [];
        AccountExpiry = e.AccountExpiry;
        MfaRequired = e.MfaRequired;
        MustChangePassword = e.MustChangePassword;
        SendInvite = e.SendInvite;
        Language = e.Language;
        TimeZone = e.TimeZone;
        DateFormat = e.DateFormat;
        EmailNotifications = e.EmailNotifications;
        SmsNotifications = e.SmsNotifications;
    }
}
