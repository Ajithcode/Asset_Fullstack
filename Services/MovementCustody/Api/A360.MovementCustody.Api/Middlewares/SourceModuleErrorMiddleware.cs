using A360.MovementCustody.Integration;
using A360.MovementCustody.Integration.Availability;

namespace A360.MovementCustody.Api.Middlewares;

/// <summary>
/// Turns integration failures into clear responses: a source module that cannot be read gives 503 naming the module,
/// an availability block raised outside an endpoint's own handling gives 409 listing the reasons. Either way the save
/// transaction was aborted, so nothing was written.
/// </summary>
public sealed class SourceModuleErrorMiddleware(RequestDelegate next, ILogger<SourceModuleErrorMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (SourceModuleUnavailableException exception) when (!context.Response.HasStarted)
        {
            logger.LogWarning(exception.InnerException, "{Module} unavailable during {Operation}.", exception.Module, exception.Operation);
            context.Response.Headers.RetryAfter = "30";
            await Results.Problem(
                title: $"{exception.Module} is unavailable",
                detail: exception.Message,
                statusCode: StatusCodes.Status503ServiceUnavailable,
                extensions: new Dictionary<string, object?> { ["module"] = exception.Module, ["operation"] = exception.Operation })
                .ExecuteAsync(context);
        }
        catch (AvailabilityBlockedException exception) when (!context.Response.HasStarted)
        {
            await Results.Problem(
                title: "Not available",
                detail: exception.Message,
                statusCode: StatusCodes.Status409Conflict,
                extensions: new Dictionary<string, object?> { ["blocks"] = exception.Blocks })
                .ExecuteAsync(context);
        }
    }
}
