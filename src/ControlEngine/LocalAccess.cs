using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace CornerOffice.Cockpit.Engine;

/// <summary>Fail-closed local operator authentication. No credential is put in
/// query strings, cookies, the database, or server logs.</summary>
public sealed class LocalAccess
{
    private readonly byte[] _tokenHash;
    public LocalAccess(string? token)
    {
        if (string.IsNullOrWhiteSpace(token) || Encoding.UTF8.GetByteCount(token) < 32)
            throw new InvalidOperationException("Set CORNER_OFFICE_ACCESS_TOKEN to a random secret of at least 32 bytes before startup.");
        _tokenHash = SHA256.HashData(Encoding.UTF8.GetBytes(token));
    }

    public async Task InvokeAsync(HttpContext context, RequestDelegate next)
    {
        var request = context.Request;
        var host = request.Host.Host;
        if (context.Connection.RemoteIpAddress is not IPAddress ip || !IPAddress.IsLoopback(ip)
            || request.Host.Port != 5173
            || !(host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host == "127.0.0.1"))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        // A browser must not make cross-origin requests. CLI clients need not
        // fabricate an Origin because bearer authentication is not ambient.
        var origin = request.Headers.Origin;
        var expectedOrigin = $"http://{request.Host.Value}";
        if (origin.Count > 0 && (origin.Count != 1 ||
            !string.Equals(origin[0], expectedOrigin, StringComparison.OrdinalIgnoreCase)))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        var authorization = request.Headers.Authorization;
        const string prefix = "Bearer ";
        if (authorization.Count != 1 || authorization[0] is not string value ||
            !value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
            !CryptographicOperations.FixedTimeEquals(_tokenHash,
                SHA256.HashData(Encoding.UTF8.GetBytes(value[prefix.Length..]))))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }
        context.Response.Headers.CacheControl = "no-store";
        await next(context);
    }
}
