using System.Net;
using System.Net.Security;
using System.Net.Sockets;

namespace A360.ReportAnalytics.Api.DataExport;

/// <summary>Result: Connected, Warning or Disconnected.</summary>
public sealed record ConnectionTestResult(string Result, string Message, DateTime? CertificateExpiresAt);

/// <summary>
/// Checks that a registered API answers over HTTPS with a valid certificate. No credentials are sent. The address comes from a user, so
/// the server only ever connects to public addresses (checked on the address actually dialled) and never follows redirects.
/// </summary>
public static class ConnectionTester
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    /// <summary>What is wrong with a base URL, or null.</summary>
    public static string? UrlProblem(string? url) =>
        !Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ? "Base URL must start with https://"
        : uri.UserInfo.Length > 0 || uri.Query.Length > 0 || uri.Fragment.Length > 0 ? "Base URL must not contain credentials or a query"
        : IPAddress.TryParse(uri.Host.Trim('[', ']'), out var address) && !IsPublic(address) ? "Base URL must be a public address"
        : null;

    public static async Task<ConnectionTestResult> TestAsync(string url, CancellationToken ct)
    {
        DateTime? expires = null;
        using var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            UseCookies = false,
            ConnectTimeout = Timeout,
            ConnectCallback = async (context, token) =>
            {
                var address = (await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, token)).FirstOrDefault(IsPublic) ?? throw new PrivateAddressException();
                var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                try
                {
                    await socket.ConnectAsync(address, context.DnsEndPoint.Port, token);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            },
            SslOptions = new SslClientAuthenticationOptions
            {
                RemoteCertificateValidationCallback = (_, certificate, _, problems) =>
                {
                    expires = certificate is null ? null : DateTime.Parse(certificate.GetExpirationDateString()).ToUniversalTime();
                    return problems == SslPolicyErrors.None;
                }
            }
        };
        using var client = new HttpClient(handler) { Timeout = Timeout };
        try
        {
            using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            var status = (int)response.StatusCode;
            return status >= 500 ? new ConnectionTestResult("Warning", $"The server answered with an error (HTTP {status})", expires)
                : status == 404 ? new ConnectionTestResult("Warning", "The server answers, but nothing is at this address (HTTP 404)", expires)
                : new ConnectionTestResult("Connected", $"The server answers (HTTP {status}). Sign-in was not tested.", expires);
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            var reason = exception is OperationCanceledException ? "The server did not answer in time"
                : HasInner<PrivateAddressException>(exception) || HasInner<SocketException>(exception) ? "The server could not be reached at a public address"
                : "A secure connection could not be made; check the server's certificate";
            return new ConnectionTestResult("Disconnected", reason, expires);
        }
    }

    internal static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        var bytes = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            return !(bytes[0] is 0 or 10 or 127 or >= 224 || bytes[0] == 100 && bytes[1] is >= 64 and <= 127 || bytes[0] == 169 && bytes[1] == 254
                || bytes[0] == 172 && bytes[1] is >= 16 and <= 31 || bytes[0] == 192 && (bytes[1] == 168 || bytes[1] == 0 && bytes[2] is 0 or 2) || bytes[0] == 198 && bytes[1] is 18 or 19);
        }

        // Global unicast (2000::/3) only, without the ranges that tunnel to an IPv4 address (6to4, Teredo).
        return (bytes[0] & 0xE0) == 0x20 && !(bytes[0] == 0x20 && bytes[1] == 0x02) && !(bytes[0] == 0x20 && bytes[1] == 0x01 && bytes[2] == 0 && bytes[3] == 0);
    }

    private static bool HasInner<T>(Exception? exception) => exception is not null && (exception is T || HasInner<T>(exception.InnerException));

    private sealed class PrivateAddressException : Exception;
}
