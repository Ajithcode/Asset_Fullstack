namespace A360.Wip.Api.Operations;

/// <summary>Outcome of an execution command: success, a validation problem (400), a conflict (409) or not found (404).</summary>
public sealed record OperationResult<T>(T? Value, int StatusCode, string? Message, Dictionary<string, string[]>? Errors = null)
{
    public bool Ok => StatusCode is >= 200 and < 300;

    public static OperationResult<T> Success(T value) => new(value, 200, null);
    public static OperationResult<T> Conflict(string message) => new(default, 409, message);
    public static OperationResult<T> NotFound(string message) => new(default, 404, message);
    public static OperationResult<T> Invalid(string key, string message) => new(default, 400, message, new() { [key] = [message] });
    public static OperationResult<T> Invalid(Dictionary<string, string[]> errors) => new(default, 400, "Validation failed.", errors);

    public OperationResult<TOther> As<TOther>() => new(default, StatusCode, Message, Errors);

    public IResult ToResult(Func<T, object>? map = null)
    {
        if (Ok) return Results.Ok(map is null ? Value : map(Value!));
        return StatusCode switch
        {
            400 => Results.ValidationProblem(Errors ?? new() { ["Request"] = [Message ?? "Invalid request."] }),
            404 => Results.NotFound(new { message = Message }),
            _ => Results.Conflict(new { message = Message })
        };
    }
}

/// <summary>Who did something, from where, and when (the device / user clock vs the server clock).</summary>
public sealed record OpContext(
    string? UserName,
    string Source,
    string? DeviceId = null,
    string? DeviceEventId = null,
    DateTime? EventTime = null,
    string? StationId = null)
{
    public DateTime When(DateTime now) => EventTime ?? now;

    public static OpContext User(string? userName) => new(userName, Domain.Entities.EventSources.Frontend);
}

public static class OperationText
{
    public static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    public static List<string> CleanList(IEnumerable<string>? values) =>
        (values ?? []).Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}
