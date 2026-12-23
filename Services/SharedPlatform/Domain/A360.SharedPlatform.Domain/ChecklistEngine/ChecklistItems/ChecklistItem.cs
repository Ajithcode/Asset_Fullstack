using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.ChecklistEngine.ChecklistItems;

/// <summary>
/// A reusable question in the checklist item library (e.g. "Tyre tread depth (mm)"). Templates copy its definition,
/// so changing the library never changes a published template or a checklist already filled in. Status: Active or Inactive.
/// </summary>
public sealed class ChecklistItem : BaseEntity
{
    [BsonElement("code")]
    public string Code { get; set; } = null!;

    /// <summary>Grouping in the library, e.g. "Electrical", "Safety", "Vehicle".</summary>
    [BsonElement("category")]
    public string? Category { get; set; }

    [BsonElement("tags")]
    public List<string> Tags { get; set; } = [];

    /// <summary>Modules the item is meant for (informational; any module may use it).</summary>
    [BsonElement("modules")]
    public List<string> Modules { get; set; } = [];

    [BsonElement("definition")]
    public ChecklistItemDefinition Definition { get; set; } = new();

    /// <summary>Goes up with every change, so templates can tell their copy is older.</summary>
    [BsonElement("revision")]
    public int Revision { get; set; } = 1;
}

/// <summary>What is asked, how it is answered and when the answer counts as a failure.</summary>
public sealed class ChecklistItemDefinition
{
    [BsonElement("text")]
    public string Text { get; set; } = null!;

    [BsonElement("help_text")]
    public string? HelpText { get; set; }

    /// <summary>See <see cref="ChecklistResponseTypes"/>.</summary>
    [BsonElement("response_type")]
    public string ResponseType { get; set; } = ChecklistResponseTypes.PassFail;

    /// <summary>Choice: the options offered.</summary>
    [BsonElement("options")]
    public List<string> Options { get; set; } = [];

    /// <summary>Choice: the options that count as a pass (empty = any answer passes).</summary>
    [BsonElement("pass_options")]
    public List<string> PassOptions { get; set; } = [];

    /// <summary>Numeric: unit shown with the value, e.g. "mm", "bar".</summary>
    [BsonElement("unit")]
    public string? Unit { get; set; }

    /// <summary>Numeric: Number / Decimal (any) or Integer (whole numbers only); see <see cref="ChecklistDataTypes"/>.</summary>
    [BsonElement("data_type")]
    public string? DataType { get; set; }

    /// <summary>Text: longest answer allowed (default and at most 4000).</summary>
    [BsonElement("max_length")]
    public int? MaxLength { get; set; }

    /// <summary>Text: a multi-line box instead of one line.</summary>
    [BsonElement("multiline")]
    public bool Multiline { get; set; }

    /// <summary>Attachment: the kinds of file accepted (Image, PDF, Document); empty = any.</summary>
    [BsonElement("file_types")]
    public List<string> FileTypes { get; set; } = [];

    /// <summary>Numeric: lowest passing value.</summary>
    [BsonElement("min_value")]
    public decimal? MinValue { get; set; }

    /// <summary>Numeric: highest passing value.</summary>
    [BsonElement("max_value")]
    public decimal? MaxValue { get; set; }

    /// <summary>Yes/No: the passing answer (default Yes). Shown as guidance for the other types.</summary>
    [BsonElement("expected_value")]
    public string? ExpectedValue { get; set; }

    [BsonElement("required")]
    public bool Required { get; set; } = true;

    /// <summary>A failure of a critical item can fail the whole checklist, whatever the score.</summary>
    [BsonElement("critical")]
    public bool Critical { get; set; }

    /// <summary>Share of the score (weighted scoring).</summary>
    [BsonElement("weight")]
    public double Weight { get; set; } = 1;

    /// <summary>The person may answer "not applicable"; such items count neither way.</summary>
    [BsonElement("allow_not_applicable")]
    public bool AllowNotApplicable { get; set; }

    [BsonElement("require_photo_on_fail")]
    public bool RequirePhotoOnFail { get; set; }

    [BsonElement("require_remarks_on_fail")]
    public bool RequireRemarksOnFail { get; set; } = true;

    /// <summary>What a failure leads to; see <see cref="ChecklistFailureActions"/>.</summary>
    [BsonElement("failure_action")]
    public string FailureAction { get; set; } = ChecklistFailureActions.None;
}

public static class ChecklistResponseTypes
{
    public const string PassFail = "PassFail";
    public const string YesNo = "YesNo";
    public const string Numeric = "Numeric";
    public const string Choice = "Choice";
    public const string Text = "Text";
    public const string Date = "Date";
    public const string Photo = "Photo";
    public const string Signature = "Signature";

    /// <summary>A file (image, PDF …) attached as the answer.</summary>
    public const string Attachment = "Attachment";

    public static readonly string[] All = [PassFail, YesNo, Numeric, Choice, Text, Date, Photo, Signature, Attachment];

    /// <summary>Types answered by attaching files instead of a value.</summary>
    public static bool IsFile(string? type) => type is Photo or Attachment;

    /// <summary>Types whose answer can fail; the others only record information.</summary>
    public static bool CanFail(string? type) => type is PassFail or YesNo or Numeric or Choice;
}

public static class ChecklistFailureActions
{
    public const string None = "None";

    /// <summary>Tell the people concerned (the checklist's failure notification names the item).</summary>
    public const string Notify = "Notify";

    /// <summary>Open an issue / exception (picked up from the run's follow-ups).</summary>
    public const string RaiseIssue = "RaiseIssue";

    /// <summary>Ask Maintenance for a work order (picked up from the run's follow-ups).</summary>
    public const string CreateWorkOrder = "CreateWorkOrder";

    /// <summary>Hold the asset until someone clears it (picked up from the run's follow-ups).</summary>
    public const string BlockAsset = "BlockAsset";

    public static readonly string[] All = [None, Notify, RaiseIssue, CreateWorkOrder, BlockAsset];
}

public static class ChecklistItemStatus
{
    public const string Active = "Active";
    public const string Inactive = "Inactive";

    public static readonly string[] All = [Active, Inactive];
}

/// <summary>The item types as the Checklist Items screen names them, and the response type each one is.</summary>
public static class ChecklistItemTypes
{
    public static readonly IReadOnlyList<(string Name, string ResponseType)> All =
    [
        ("Yes / No", ChecklistResponseTypes.YesNo),
        ("Pass / Fail", ChecklistResponseTypes.PassFail),
        ("Numeric", ChecklistResponseTypes.Numeric),
        ("Single Select", ChecklistResponseTypes.Choice),
        ("Text", ChecklistResponseTypes.Text),
        ("Date", ChecklistResponseTypes.Date),
        ("Photo", ChecklistResponseTypes.Photo),
        ("Attachment", ChecklistResponseTypes.Attachment),
        ("Signature", ChecklistResponseTypes.Signature)
    ];

    /// <summary>The response type for a screen name ("Single Select") or a response type ("Choice"); null when unknown.</summary>
    public static string? ResponseTypeOf(string? itemType)
    {
        var value = itemType?.Trim();
        if (string.IsNullOrEmpty(value)) return null;
        return All.FirstOrDefault(t => t.Name.Equals(value, StringComparison.OrdinalIgnoreCase) || t.Name.Replace(" ", "").Equals(value.Replace(" ", ""), StringComparison.OrdinalIgnoreCase)).ResponseType
               ?? ChecklistResponseTypes.All.FirstOrDefault(t => t.Equals(value, StringComparison.OrdinalIgnoreCase));
    }

    public static string NameOf(string responseType) => All.FirstOrDefault(t => t.ResponseType == responseType).Name ?? responseType;

    /// <summary>Response types whose answer is a value someone enters (the "Variable Items" card).</summary>
    public static bool IsVariable(string? responseType) =>
        responseType is ChecklistResponseTypes.Numeric or ChecklistResponseTypes.Text or ChecklistResponseTypes.Date;
}

public static class ChecklistDataTypes
{
    public const string Number = "Number";
    public const string Integer = "Integer";

    /// <summary>Any number, like Number; tells the person that decimals are expected.</summary>
    public const string Decimal = "Decimal";

    public static readonly string[] All = [Number, Decimal, Integer];
}

public static class ChecklistFileTypes
{
    public const string Image = "Image";
    public const string Pdf = "PDF";
    public const string Document = "Document";

    public static readonly string[] All = [Image, Pdf, Document];
}
