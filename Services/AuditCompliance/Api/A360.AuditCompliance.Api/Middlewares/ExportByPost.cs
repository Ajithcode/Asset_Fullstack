using System.Text.Json;

namespace A360.AuditCompliance.Api.Middlewares;

/// <param name="Codes">The rows to export; an empty list gives a file without rows.</param>
public sealed record ExportRequest(List<string>? Codes);

/// <summary>
/// POST …/export with <c>{"codes": [...]}</c> is the same as GET …/export?codes=…, for more rows than fit in an address.
/// The access guard treats such a POST as reading, like the GET.
/// </summary>
public static class ExportByPost
{
    private const int MaxBytes = 2_000_000;
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    /// <summary>Has to come before routing, which goes by the method.</summary>
    public static IApplicationBuilder UseExportByPost(this IApplicationBuilder app) => app.Use(async (context, next) =>
    {
        var request = context.Request;
        if (!HttpMethods.IsPost(request.Method) || request.Path.Value?.EndsWith("/export", StringComparison.OrdinalIgnoreCase) != true)
        {
            await next(context);
            return;
        }

        List<string>? codes = null;
        try
        {
            if (request.HasJsonContentType() && request.ContentLength is null or <= MaxBytes)
            {
                using var body = new MemoryStream();
                var buffer = new byte[8192];
                for (int read; body.Length <= MaxBytes && (read = await request.Body.ReadAsync(buffer, context.RequestAborted)) > 0;) body.Write(buffer, 0, read);
                if (body.Length <= MaxBytes) codes = JsonSerializer.Deserialize<ExportRequest>(body.ToArray(), Options)?.Codes;
            }
        }
        catch (JsonException)
        {
            // Answered below.
        }

        if (codes is null)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsJsonAsync(new { message = "Send the rows to export as {\"codes\": [...]}" });
            return;
        }

        request.Method = HttpMethods.Get;

        // A code no row has, so that an empty list isn't taken for "everything".
        request.QueryString = request.QueryString.Add("codes", codes.Count == 0 ? "-" : string.Join(',', codes));
        await next(context);
    });
}
