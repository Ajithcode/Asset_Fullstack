using MongoDB.Driver;

namespace A360.MovementCustody.Integration;

/// <summary>Names of the modules Movement &amp; Custody reads from or sends to, as shown in errors and logs.</summary>
public static class SourceModules
{
    public const string Assets = "Assets";
    public const string Administration = "Administration";
    public const string SharedServices = "Shared services";
    public const string Tracking = "Tracking & IoT";
    public const string Maintenance = "Maintenance";
    public const string Inspection = "Inspection";
    public const string Wip = "WIP / Operations";
    public const string ContractsErp = "Contracts & ERP";
    public const string AuditCompliance = "Audit & Compliance";
    public const string MasterData = "Master Data";
}

/// <summary>
/// A source module could not be read (database or HTTP failure). Endpoints turn it into 503 with the module's name;
/// because it is thrown before or inside the save transaction, nothing is written.
/// </summary>
public sealed class SourceModuleUnavailableException(string module, string operation, Exception? inner = null)
    : Exception($"{module} is unavailable ({operation}); nothing was saved. Try again shortly.", inner)
{
    public string Module { get; } = module;

    public string Operation { get; } = operation;
}

/// <summary>Runs a read of another module's data and reports infrastructure failures as that module being unavailable.</summary>
internal static class SourceRead
{
    public static async Task<T> RunAsync<T>(string module, string operation, Func<Task<T>> read)
    {
        try
        {
            return await read();
        }
        catch (MongoException exception) when (!IsTransactionRetry(exception))
        {
            throw new SourceModuleUnavailableException(module, operation, exception);
        }
        catch (TimeoutException exception)
        {
            throw new SourceModuleUnavailableException(module, operation, exception);
        }
        catch (HttpRequestException exception)
        {
            throw new SourceModuleUnavailableException(module, operation, exception);
        }
    }

    /// <summary>Write conflicts inside a transaction must reach the driver's retry loop unchanged.</summary>
    private static bool IsTransactionRetry(MongoException exception) =>
        exception.HasErrorLabel("TransientTransactionError") || exception.HasErrorLabel("UnknownTransactionCommitResult");
}
