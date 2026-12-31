using System.Net;
using CornerOffice.Cockpit.Engine;
using Microsoft.AspNetCore.Http;

namespace CornerOffice.Cockpit.Tests.Services;

public class LocalAccessTests
{
    // Synthetic test credential only.
    private const string Token = "synthetic-test-secret-do-not-use-in-production";
    [Fact]
    public void Missing_or_short_token_fails_startup()
    {
        Assert.Throws<InvalidOperationException>(() => new LocalAccess(null));
        Assert.Throws<InvalidOperationException>(() => new LocalAccess("short"));
    }

    [Theory]
    [InlineData("127.0.0.1:5173", "127.0.0.1", null, null, 401)]
    [InlineData("127.0.0.1:5173", "127.0.0.1", "wrong", null, 401)]
    [InlineData("127.0.0.1:5173", "127.0.0.1", Token, null, 204)]
    [InlineData("localhost:5173", "127.0.0.1", Token, "http://localhost:5173", 204)]
    [InlineData("localhost:5173", "127.0.0.1", Token, "http://localhost:9999", 403)]
    [InlineData("127.0.0.1:5173", "192.0.2.1", Token, null, 403)]
    [InlineData("example.invalid:5173", "127.0.0.1", Token, null, 403)]
    [InlineData("127.0.0.1:7777", "127.0.0.1", Token, null, 403)]
    public async Task Access_requires_exact_local_endpoint_and_secret(string host, string ip, string? token, string? origin, int expected)
    {
        var access = new LocalAccess(Token);
        var context = new DefaultHttpContext();
        context.Request.Host = HostString.FromUriComponent(host);
        context.Connection.RemoteIpAddress = IPAddress.Parse(ip);
        if (token is not null) context.Request.Headers.Authorization = "Bearer " + token;
        if (origin is not null) context.Request.Headers.Origin = origin;
        var invoked = false;
        await access.InvokeAsync(context, ctx => { invoked = true; ctx.Response.StatusCode = 204; return Task.CompletedTask; });
        Assert.Equal(expected, context.Response.StatusCode);
        Assert.Equal(expected == 204, invoked);
    }
}
