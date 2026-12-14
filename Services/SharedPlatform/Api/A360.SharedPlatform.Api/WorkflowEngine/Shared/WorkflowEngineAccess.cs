namespace A360.SharedPlatform.Api.WorkflowEngine.Shared;

/// <summary>A workflow run's data values as they arrive in requests.</summary>
public static class WorkflowEngineAccess
{
    /// <summary>A run's data from JSON: text as is, numbers / true / false as written, null kept, objects and arrays as JSON.</summary>
    public static Dictionary<string, string?>? ToData(Dictionary<string, System.Text.Json.JsonElement>? values) =>
        values?.Where(pair => !string.IsNullOrWhiteSpace(pair.Key)).ToDictionary(
            pair => pair.Key.Trim(),
            pair => pair.Value.ValueKind switch
            {
                System.Text.Json.JsonValueKind.String => pair.Value.GetString(),
                System.Text.Json.JsonValueKind.Null or System.Text.Json.JsonValueKind.Undefined => null,
                _ => pair.Value.GetRawText()
            },
            StringComparer.OrdinalIgnoreCase);

    /// <summary>Problems with a run's data (count, key and value length).</summary>
    public static Dictionary<string, string[]> CheckData(IReadOnlyDictionary<string, string?>? data)
    {
        var errors = new Dictionary<string, string[]>();
        if (data is null)
        {
            return errors;
        }

        if (data.Count > WorkflowRunner.MaxDataEntries) errors["Data"] = [$"At most {WorkflowRunner.MaxDataEntries} values"];
        if (data.Keys.Any(k => k.Length > 100 || k.Contains('.') || k.StartsWith('$'))) errors["Data"] = ["Keys are at most 100 characters and can't contain '.' or start with '$'"];
        if (data.Values.Any(v => v?.Length > 4000)) errors["Data"] = ["Values are at most 4000 characters"];
        return errors;
    }
}
