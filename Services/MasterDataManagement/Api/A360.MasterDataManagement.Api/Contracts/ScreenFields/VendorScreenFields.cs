using System.Text.Json.Serialization;
using A360.MasterDataManagement.Api.Validation;
using A360.MasterDataManagement.Domain.Entities;
using A360.MasterDataManagement.Domain.ValueObjects;
using ServiceProvider = A360.MasterDataManagement.Domain.Entities.ServiceProvider;

namespace A360.MasterDataManagement.Api.Contracts;

/// <summary>What the three vendor screens have in common.</summary>
public abstract record VendorScreenFields : ScreenFields
{
    public string? BrandColor { get => Get<string?>(); set => Set(value); }

    public string? AlternateContact { get => Get<string?>(); set => Set(value); }

    public string? AlternateEmail { get => Get<string?>(); set => Set(value); }

    public string? AlternatePhone { get => Get<string?>(); set => Set(value); }

    protected override void Check(Dictionary<string, string[]> errors)
    {
        AssetMasterSectionValidation.HexColor(errors, nameof(BrandColor), BrandColor, "Brand colour");
        AssetMasterSectionValidation.Email(errors, nameof(AlternateEmail), AlternateEmail, "Alternate email");
        Text(errors, nameof(AlternateContact), AlternateContact, "Alternate contact");
        Text(errors, nameof(AlternatePhone), AlternatePhone, "Alternate phone", 40);
    }

    protected static string Approval(bool? approved, string stored) =>
        approved == true ? "Approved" : stored == "Approved" ? "Pending" : stored;
}

/// <summary>Supplier screen. Products are sent and returned as names; ProductDetails has prices and lead times.</summary>
public abstract record SupplierScreenFields : VendorScreenFields
{
    public List<string>? AssetCategories { get => Get<List<string>?>(); set => Set(value); }

    public List<string>? Brands { get => Get<List<string>?>(); set => Set(value); }

    public string? Currency { get => Get<string?>(); set => Set(value); }

    public string? PaymentTerms { get => Get<string?>(); set => Set(value); }

    public decimal? CreditLimit { get => Get<decimal?>(); set => Set(value); }

    public string? Trn { get => Get<string?>(); set => Set(value); }

    public string? BankName { get => Get<string?>(); set => Set(value); }

    public string? Iban { get => Get<string?>(); set => Set(value); }

    public bool? Preferred { get => Get<bool?>(); set => Set(value); }

    public bool? Approved { get => Get<bool?>(); set => Set(value); }

    public bool? PortalAccess { get => Get<bool?>(); set => Set(value); }

    public bool? EmailPurchaseOrders { get => Get<bool?>(); set => Set(value); }

    protected override void Check(Dictionary<string, string[]> errors)
    {
        base.Check(errors);
        Texts(errors, nameof(AssetCategories), AssetCategories, "asset categories");
        Texts(errors, nameof(Brands), Brands, "brands");
        InventoryValidation.Currency(errors, nameof(Currency), Currency);
        NotNegative(errors, nameof(CreditLimit), (double?)CreditLimit, "Credit limit");
        Text(errors, nameof(PaymentTerms), PaymentTerms, "Payment terms", 100);
        Text(errors, nameof(Trn), Trn, "TRN", 50);
        Text(errors, nameof(BankName), BankName, "Bank name", 150);
        Text(errors, nameof(Iban), Iban, "IBAN", 50);
    }

    internal void Apply(Supplier e)
    {
        if (Has(nameof(BrandColor)))
        {
            e.BadgeColor = ScreenText.StoredColour(BrandColor);
        }

        if (Has(nameof(AlternateContact)))
        {
            e.AlternateContact = AssetMasterText.TrimOrNull(AlternateContact);
        }

        if (Has(nameof(AlternateEmail)))
        {
            e.AlternateEmail = AssetMasterText.TrimOrNull(AlternateEmail);
        }

        if (Has(nameof(AlternatePhone)))
        {
            (e.Address ??= new()).AlternatePhone = AssetMasterText.TrimOrNull(AlternatePhone);
        }

        if (Has(nameof(AssetCategories)))
        {
            e.AssetCategories = AssetMasterText.CleanOptions(AssetCategories);
        }

        if (Has(nameof(Brands)))
        {
            e.Brands = AssetMasterText.CleanOptions(Brands);
        }

        if (Has(nameof(Currency)))
        {
            (e.Financial ??= new()).Currency = AssetMasterText.TrimOrNull(Currency);
        }

        if (Has(nameof(PaymentTerms)))
        {
            (e.Financial ??= new()).PaymentTerms = AssetMasterText.TrimOrNull(PaymentTerms);
        }

        if (Has(nameof(CreditLimit)))
        {
            (e.Financial ??= new()).CreditLimit = CreditLimit;
        }

        if (Has(nameof(Trn)))
        {
            (e.Financial ??= new()).TaxNumber = AssetMasterText.TrimOrNull(Trn);
        }

        if (Has(nameof(BankName)))
        {
            (e.Financial ??= new()).BankName = AssetMasterText.TrimOrNull(BankName);
        }

        if (Has(nameof(Iban)))
        {
            (e.Financial ??= new()).Iban = AssetMasterText.TrimOrNull(Iban);
        }

        if (Has(nameof(Preferred)))
        {
            (e.Settings ??= new()).IsPreferred = Preferred ?? false;
        }

        if (Has(nameof(Approved)))
        {
            (e.Settings ??= new()).ApprovalStatus = Approval(Approved, e.Settings.ApprovalStatus);
        }

        if (Has(nameof(PortalAccess)))
        {
            e.PortalAccess = PortalAccess ?? false;
        }

        if (Has(nameof(EmailPurchaseOrders)))
        {
            e.EmailPurchaseOrders = EmailPurchaseOrders ?? false;
        }
    }

    internal void Fill(Supplier e)
    {
        var settings = e.Settings ?? new SupplierSettings();

        BrandColor = ScreenText.Colour(e.BadgeColor);
        AlternateContact = e.AlternateContact;
        AlternateEmail = e.AlternateEmail;
        AlternatePhone = e.Address?.AlternatePhone;
        AssetCategories = e.AssetCategories ?? [];
        Brands = e.Brands ?? [];
        Currency = e.Financial?.Currency;
        PaymentTerms = e.Financial?.PaymentTerms;
        CreditLimit = e.Financial?.CreditLimit;
        Trn = e.Financial?.TaxNumber;
        BankName = e.Financial?.BankName;
        Iban = e.Financial?.Iban;
        Preferred = settings.IsPreferred;
        Approved = settings.ApprovalStatus == "Approved";
        PortalAccess = e.PortalAccess;
        EmailPurchaseOrders = e.EmailPurchaseOrders;
    }
}

/// <summary>Service Provider screen.</summary>
public abstract record ServiceProviderScreenFields : VendorScreenFields
{
    public List<string>? Services { get => Get<List<string>?>(); set => Set(value); }

    public List<string>? Skills { get => Get<List<string>?>(); set => Set(value); }

    public List<string>? Coverage { get => Get<List<string>?>(); set => Set(value); }

    public int? Technicians { get => Get<int?>(); set => Set(value); }

    public double? ResponseHours { get => Get<double?>(); set => Set(value); }

    public string? LicenceNo { get => Get<string?>(); set => Set(value); }

    [JsonConverter(typeof(CalendarDateConverter))]
    public DateTime? LicenceExpiry { get => Get<DateTime?>(); set => Set(value); }

    public string? InsurancePolicy { get => Get<string?>(); set => Set(value); }

    [JsonConverter(typeof(CalendarDateConverter))]
    public DateTime? InsuranceExpiry { get => Get<DateTime?>(); set => Set(value); }

    public bool? IsoCertified { get => Get<bool?>(); set => Set(value); }

    public bool? HseApproved { get => Get<bool?>(); set => Set(value); }

    public bool? Preferred { get => Get<bool?>(); set => Set(value); }

    public bool? Approved { get => Get<bool?>(); set => Set(value); }

    public bool? PortalAccess { get => Get<bool?>(); set => Set(value); }

    public bool? EmergencyCallout { get => Get<bool?>(); set => Set(value); }

    protected override void Check(Dictionary<string, string[]> errors)
    {
        base.Check(errors);
        Texts(errors, nameof(Services), Services, "services");
        Texts(errors, nameof(Skills), Skills, "skills");
        Texts(errors, nameof(Coverage), Coverage, "areas");
        NotNegative(errors, nameof(Technicians), Technicians, "Technicians");
        NotNegative(errors, nameof(ResponseHours), ResponseHours, "Response time");
        Text(errors, nameof(LicenceNo), LicenceNo, "Licence number", 100);
        Text(errors, nameof(InsurancePolicy), InsurancePolicy, "Insurance policy", 100);
    }

    internal void Apply(ServiceProvider e)
    {
        if (Has(nameof(BrandColor)))
        {
            e.BadgeColor = ScreenText.StoredColour(BrandColor);
        }

        if (Has(nameof(AlternateContact)))
        {
            e.AlternateContact = AssetMasterText.TrimOrNull(AlternateContact);
        }

        if (Has(nameof(AlternateEmail)))
        {
            e.AlternateEmail = AssetMasterText.TrimOrNull(AlternateEmail);
        }

        if (Has(nameof(AlternatePhone)))
        {
            (e.Address ??= new()).AlternatePhone = AssetMasterText.TrimOrNull(AlternatePhone);
        }

        if (Has(nameof(Services)))
        {
            (e.Capabilities ??= new()).AdditionalServiceTypes = AssetMasterText.CleanOptions(Services);
        }

        if (Has(nameof(Skills)))
        {
            (e.Capabilities ??= new()).Skills = ScreenText.AllNamed(Skills, e.Capabilities.Skills);
        }

        if (Has(nameof(Coverage)))
        {
            (e.Capabilities ??= new()).ServiceAreas = AssetMasterText.CleanOptions(Coverage);
        }

        if (Has(nameof(Technicians)))
        {
            (e.Capabilities ??= new()).TechnicianCount = Technicians;
        }

        if (Has(nameof(ResponseHours)))
        {
            (e.Capabilities ??= new()).ResponseTimeHours = ResponseHours;
        }

        if (Has(nameof(EmergencyCallout)))
        {
            (e.Capabilities ??= new()).EmergencySupport = EmergencyCallout ?? false;
        }

        if (Has(nameof(LicenceNo)))
        {
            (e.Compliance ??= new()).RegistrationNumber = AssetMasterText.TrimOrNull(LicenceNo);
        }

        if (Has(nameof(LicenceExpiry)))
        {
            e.LicenceExpiry = LicenceExpiry;
        }

        if (Has(nameof(InsurancePolicy)))
        {
            (e.Compliance ??= new()).InsurancePolicyNumber = AssetMasterText.TrimOrNull(InsurancePolicy);
        }

        if (Has(nameof(InsuranceExpiry)))
        {
            (e.Compliance ??= new()).InsuranceExpiryDate = InsuranceExpiry;
        }

        if (Has(nameof(IsoCertified)))
        {
            e.IsoCertified = IsoCertified ?? false;
        }

        if (Has(nameof(HseApproved)))
        {
            (e.Compliance ??= new()).HseApproved = HseApproved ?? false;
        }

        if (Has(nameof(Preferred)))
        {
            (e.Settings ??= new()).IsPreferred = Preferred ?? false;
        }

        if (Has(nameof(Approved)))
        {
            (e.Settings ??= new()).ApprovalStatus = Approval(Approved, e.Settings.ApprovalStatus);
        }

        if (Has(nameof(PortalAccess)))
        {
            e.PortalAccess = PortalAccess ?? false;
        }
    }

    internal void Fill(ServiceProvider e)
    {
        var settings = e.Settings ?? new ServiceProviderSettings();

        BrandColor = ScreenText.Colour(e.BadgeColor);
        AlternateContact = e.AlternateContact;
        AlternateEmail = e.AlternateEmail;
        AlternatePhone = e.Address?.AlternatePhone;
        Services = e.Capabilities?.AdditionalServiceTypes ?? [];
        Skills = (e.Capabilities?.Skills ?? []).Select(skill => skill.Name).ToList();
        Coverage = e.Capabilities?.ServiceAreas ?? [];
        Technicians = e.Capabilities?.TechnicianCount;
        ResponseHours = e.Capabilities?.ResponseTimeHours;
        EmergencyCallout = e.Capabilities?.EmergencySupport ?? false;
        LicenceNo = e.Compliance?.RegistrationNumber;
        LicenceExpiry = e.LicenceExpiry;
        InsurancePolicy = e.Compliance?.InsurancePolicyNumber;
        InsuranceExpiry = e.Compliance?.InsuranceExpiryDate;
        IsoCertified = e.IsoCertified;
        HseApproved = e.Compliance?.HseApproved ?? false;
        Preferred = settings.IsPreferred;
        Approved = settings.ApprovalStatus == "Approved";
        PortalAccess = e.PortalAccess;
    }
}

/// <summary>AMC Vendor screen.</summary>
public abstract record AmcVendorScreenFields : VendorScreenFields
{
    public string? ContractNo { get => Get<string?>(); set => Set(value); }

    public decimal? ContractValue { get => Get<decimal?>(); set => Set(value); }

    public string? Currency { get => Get<string?>(); set => Set(value); }

    public string? BillingCycle { get => Get<string?>(); set => Set(value); }

    public int? RenewalNoticeDays { get => Get<int?>(); set => Set(value); }

    public bool? AutoRenew { get => Get<bool?>(); set => Set(value); }

    public List<string>? CoveredModels { get => Get<List<string>?>(); set => Set(value); }

    public int? VisitsPerYear { get => Get<int?>(); set => Set(value); }

    public double? ResponseHours { get => Get<double?>(); set => Set(value); }

    public double? ResolutionHours { get => Get<double?>(); set => Set(value); }

    public double? UptimePercent { get => Get<double?>(); set => Set(value); }

    public decimal? PenaltyPerHour { get => Get<decimal?>(); set => Set(value); }

    public bool? NotifyBeforeExpiry { get => Get<bool?>(); set => Set(value); }

    public bool? ServiceReportRequired { get => Get<bool?>(); set => Set(value); }

    protected override void Check(Dictionary<string, string[]> errors)
    {
        base.Check(errors);
        InventoryValidation.Choice(errors, nameof(BillingCycle), BillingCycle, AmcVendorChoices.BillingFrequencies, "Billing cycle");
        InventoryValidation.Currency(errors, nameof(Currency), Currency);
        Text(errors, nameof(ContractNo), ContractNo, "Contract number", 100);
        Texts(errors, nameof(CoveredModels), CoveredModels, "models");
        NotNegative(errors, nameof(ContractValue), (double?)ContractValue, "Contract value");
        NotNegative(errors, nameof(RenewalNoticeDays), RenewalNoticeDays, "Renewal notice");
        NotNegative(errors, nameof(VisitsPerYear), VisitsPerYear, "Visits per year");
        NotNegative(errors, nameof(ResponseHours), ResponseHours, "Response time");
        NotNegative(errors, nameof(ResolutionHours), ResolutionHours, "Resolution time");
        NotNegative(errors, nameof(PenaltyPerHour), (double?)PenaltyPerHour, "Penalty");
        Percent(errors, nameof(UptimePercent), UptimePercent, "Uptime");
    }

    internal void Apply(AmcVendor e)
    {
        if (Has(nameof(BrandColor)))
        {
            e.BadgeColor = ScreenText.StoredColour(BrandColor);
        }

        if (Has(nameof(AlternateContact)))
        {
            e.AlternateContact = AssetMasterText.TrimOrNull(AlternateContact);
        }

        if (Has(nameof(AlternateEmail)))
        {
            e.AlternateEmail = AssetMasterText.TrimOrNull(AlternateEmail);
        }

        if (Has(nameof(AlternatePhone)))
        {
            (e.Address ??= new()).AlternatePhone = AssetMasterText.TrimOrNull(AlternatePhone);
        }

        if (Has(nameof(ContractNo)))
        {
            (e.ContractDetails ??= new()).ContractNumber = AssetMasterText.TrimOrNull(ContractNo);
        }

        if (Has(nameof(ContractValue)))
        {
            (e.ContractDetails ??= new()).ContractValue = ContractValue;
        }

        if (Has(nameof(Currency)))
        {
            (e.ContractDetails ??= new()).Currency = AssetMasterText.TrimOrNull(Currency);
        }

        if (Has(nameof(BillingCycle)))
        {
            (e.ContractDetails ??= new()).BillingFrequency = PeopleOptions.Match(AmcVendorChoices.BillingFrequencies, BillingCycle);
        }

        if (Has(nameof(RenewalNoticeDays)))
        {
            (e.ContractDetails ??= new()).RenewalNoticeDays = RenewalNoticeDays;
        }

        if (Has(nameof(AutoRenew)))
        {
            (e.ContractDetails ??= new()).AutoRenew = AutoRenew ?? false;
        }

        if (Has(nameof(VisitsPerYear)))
        {
            (e.ContractDetails ??= new()).PreventiveVisitsPerYear = VisitsPerYear;
        }

        if (Has(nameof(CoveredModels)))
        {
            e.CoveredModels = AssetMasterText.CleanOptions(CoveredModels);
        }

        if (Has(nameof(ResponseHours)))
        {
            (e.ServiceLevel ??= new()).ResponseTimeHours = ResponseHours;
        }

        if (Has(nameof(ResolutionHours)))
        {
            (e.ServiceLevel ??= new()).ResolutionTimeHours = ResolutionHours;
        }

        if (Has(nameof(UptimePercent)))
        {
            (e.ServiceLevel ??= new()).UptimeCommitmentPercent = UptimePercent;
        }

        if (Has(nameof(PenaltyPerHour)))
        {
            e.PenaltyPerHour = PenaltyPerHour;
        }

        if (Has(nameof(NotifyBeforeExpiry)))
        {
            e.NotifyBeforeExpiry = NotifyBeforeExpiry ?? false;
        }

        if (Has(nameof(ServiceReportRequired)))
        {
            e.ServiceReportRequired = ServiceReportRequired ?? false;
        }
    }

    internal void Fill(AmcVendor e)
    {
        BrandColor = ScreenText.Colour(e.BadgeColor);
        AlternateContact = e.AlternateContact;
        AlternateEmail = e.AlternateEmail;
        AlternatePhone = e.Address?.AlternatePhone;
        ContractNo = e.ContractDetails?.ContractNumber;
        ContractValue = e.ContractDetails?.ContractValue;
        Currency = e.ContractDetails?.Currency;
        BillingCycle = PeopleOptions.Match(AmcVendorChoices.BillingFrequencies, e.ContractDetails?.BillingFrequency);
        RenewalNoticeDays = e.ContractDetails?.RenewalNoticeDays;
        AutoRenew = e.ContractDetails?.AutoRenew ?? false;
        VisitsPerYear = e.ContractDetails?.PreventiveVisitsPerYear;
        CoveredModels = e.CoveredModels ?? [];
        ResponseHours = e.ServiceLevel?.ResponseTimeHours;
        ResolutionHours = e.ServiceLevel?.ResolutionTimeHours;
        UptimePercent = e.ServiceLevel?.UptimeCommitmentPercent;
        PenaltyPerHour = e.PenaltyPerHour;
        NotifyBeforeExpiry = e.NotifyBeforeExpiry;
        ServiceReportRequired = e.ServiceReportRequired;
    }
}
