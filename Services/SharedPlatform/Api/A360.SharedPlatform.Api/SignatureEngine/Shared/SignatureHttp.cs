namespace A360.SharedPlatform.Api.SignatureEngine.Shared;

/// <summary>Request details kept with signatures, and safe SVG / PNG answers.</summary>
public static class SignatureHttp
{
    /// <summary>The caller's address (the gateway's X-Forwarded-For first hop when present) and browser.</summary>
    public static SigningContext Where(HttpContext context)
    {
        var forwarded = context.Request.Headers["X-Forwarded-For"].ToString()
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        return new SigningContext(forwarded ?? context.Connection.RemoteIpAddress?.ToString(), context.Request.Headers.UserAgent.ToString());
    }

    public static IResult Svg(HttpContext context, string svg)
    {
        context.Response.Headers["X-Content-Type-Options"] = "nosniff";
        context.Response.Headers["Content-Security-Policy"] = "default-src 'none'; style-src 'unsafe-inline'";
        return Results.Text(svg, "image/svg+xml");
    }

    public static IResult Png(HttpContext context, byte[]? image)
    {
        if (image is null)
        {
            return Results.NotFound();
        }

        context.Response.Headers["X-Content-Type-Options"] = "nosniff";
        context.Response.Headers["Cache-Control"] = "private, no-store";
        return Results.File(image, "image/png");
    }

    public static SubjectInput Subject(string? documentId, string? module, string? recordType, string? recordId) =>
        new(documentId, module, recordType, recordId);
}
