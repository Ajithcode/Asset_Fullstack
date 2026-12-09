using Microsoft.AspNetCore.Http;

namespace A360.Security;

/// <summary>Which permission-matrix action an API request needs. Shared by the API gateway and every service's guard.</summary>
public static class A360Actions
{
    public const string View = "view";
    public const string Create = "create";
    public const string Edit = "edit";
    public const string Delete = "delete";
    public const string Approve = "approve";

    /// <summary>POSTs ending in one of these only read data (searches, previews, exports, checks): they need View.</summary>
    private static readonly string[] ReadOnlyPostSuffixes = ["search", "query", "filter", "preview", "export", "validate", "count", "lookup"];

    /// <summary>POSTs ending in one of these decide on a request: they need Approve.</summary>
    private static readonly string[] DecisionSuffixes = ["approve", "reject", "decide", "decision"];

    /// <summary>create / edit / delete / approve for a write, view for a read-only POST, null for reads.</summary>
    public static string? Of(HttpRequest request) => Of(request.Method, request.Path.Value);

    public static string? Of(string method, string? path)
    {
        if (HttpMethods.IsPost(method))
        {
            var last = (path ?? string.Empty).TrimEnd('/').Split('/').LastOrDefault() ?? string.Empty;
            if (Matches(last, DecisionSuffixes))
            {
                return Approve;
            }

            return Matches(last, ReadOnlyPostSuffixes) ? View : Create;
        }

        if (HttpMethods.IsPut(method) || HttpMethods.IsPatch(method))
        {
            return Edit;
        }

        return HttpMethods.IsDelete(method) ? Delete : null;
    }

    private static bool Matches(string segment, string[] suffixes) =>
        suffixes.Any(suffix => segment.Equals(suffix, StringComparison.OrdinalIgnoreCase)
                               || segment.EndsWith("-" + suffix, StringComparison.OrdinalIgnoreCase));
}
