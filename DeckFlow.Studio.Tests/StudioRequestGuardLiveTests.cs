using System.Net;
using System.Net.WebSockets;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.Studio.Tests;

/// <summary>Verifies request filtering through a live Kestrel and Blazor pipeline.</summary>
public sealed class StudioRequestGuardLiveTests
{
    /// <summary>Checks that page and hub requests receive the Studio refusal.</summary>
    [Theory]
    [InlineData("GET", "/")]
    [InlineData("POST", "/_blazor/negotiate?negotiateVersion=1")]
    public async Task UseStudioRequestGuard_ForeignHostOnLiveServer_ReturnsBadRequest(string method, string path)
    {
        await AssertHostRefusedAsync(new HttpMethod(method), path, allowedHosts: null);
    }

    /// <summary>Checks that host-filter configuration cannot widen the Studio allowlist.</summary>
    [Fact]
    public async Task UseStudioRequestGuard_ForeignHostInAllowedHostsConfiguration_ReturnsBadRequest()
    {
        await AssertHostRefusedAsync(HttpMethod.Get, "/", allowedHosts: "evil.example");
    }

    private const string NegotiatePath = "/_blazor/negotiate?negotiateVersion=1";
    private const string ForeignOrigin = "http://evil.example";
    private const string OriginRefusal = "Request refused: origin not allowed. Open Studio directly and reload the page.";

    /// <summary>Opens a Blazor WebSocket when Origin matches the listener.</summary>
    [Fact]
    public async Task UseStudioRequestGuard_WebSocketWithMatchingOrigin_Opens()
    {
        await using var app = BuildApp();
        await app.StartAsync();
        using var client = CreateClient(app);
        var pollPath = await NegotiateAsync(client);
        using var socket = new ClientWebSocket();
        socket.Options.SetRequestHeader("Origin", client.BaseAddress!.GetLeftPart(UriPartial.Authority));
        await socket.ConnectAsync(WebSocketAddress(client.BaseAddress!, pollPath), CancellationToken.None);

        Assert.Equal(WebSocketState.Open, socket.State);
    }

    /// <summary>Refuses a WebSocket when Origin is foreign or absent.</summary>
    [Theory]
    [InlineData(ForeignOrigin)]
    [InlineData(null)]
    public async Task UseStudioRequestGuard_WebSocketWithoutMatchingOrigin_ReturnsForbidden(string? origin)
    {
        await using var app = BuildApp();
        await app.StartAsync();
        using var client = CreateClient(app);
        var pollPath = await NegotiateAsync(client);
        using var socket = new ClientWebSocket();
        socket.Options.CollectHttpResponseDetails = true;
        if (origin is not null)
        {
            socket.Options.SetRequestHeader("Origin", origin);
        }

        await Assert.ThrowsAsync<WebSocketException>(
            () => socket.ConnectAsync(WebSocketAddress(client.BaseAddress!, pollPath), CancellationToken.None));

        Assert.Equal(HttpStatusCode.Forbidden, socket.HttpStatusCode);
    }

    /// <summary>Refuses negotiate and polling POSTs when Origin is foreign or absent.</summary>
    [Theory]
    [InlineData(NegotiatePath, ForeignOrigin)]
    [InlineData(NegotiatePath, null)]
    [InlineData("/_blazor", ForeignOrigin)]
    [InlineData("/_blazor", null)]
    public async Task UseStudioRequestGuard_HubPostWithoutMatchingOrigin_ReturnsForbidden(string path, string? origin)
    {
        await using var app = BuildApp();
        await app.StartAsync();
        using var client = CreateClient(app);
        if (path == "/_blazor")
        {
            path = await NegotiateAsync(client);
            using var poll = await client.GetAsync(path);
            Assert.Equal(HttpStatusCode.OK, poll.StatusCode);
        }

        using var response = await PostAsync(client, path, origin);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(OriginRefusal, await response.Content.ReadAsStringAsync());
    }

    /// <summary>Negotiates, opens long polling, and sends a SignalR handshake.</summary>
    [Fact]
    public async Task UseStudioRequestGuard_LongPollingWithMatchingOrigin_ReturnsOk()
    {
        await using var app = BuildApp();
        await app.StartAsync();
        using var client = CreateClient(app);
        var path = await NegotiateAsync(client);
        using var poll = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, poll.StatusCode);

        using var handshake = new StringContent("{\"protocol\":\"json\",\"version\":1}\u001e");
        using var send = await PostAsync(client, path, client.BaseAddress!.GetLeftPart(UriPartial.Authority), handshake);
        Assert.Equal(HttpStatusCode.OK, send.StatusCode);
    }

    /// <summary>Checks that the Blazor disconnect endpoint handles a same-origin request.</summary>
    [Fact]
    public async Task UseStudioRequestGuard_DisconnectWithMatchingOrigin_ReachesEndpoint()
    {
        await using var app = BuildApp();
        await app.StartAsync();
        using var client = CreateClient(app);
        using var form = new FormUrlEncodedContent(new Dictionary<string, string> { ["circuitId"] = "invalid" });
        using var response = await PostAsync(client, "/_blazor/disconnect",
            client.BaseAddress!.GetLeftPart(UriPartial.Authority), form);

        Assert.True(response.Headers.Contains("X-Test-Disconnect-Endpoint"));
        Assert.NotEqual(OriginRefusal, await response.Content.ReadAsStringAsync());
    }

    /// <summary>Checks that parallel and repeated requests receive independent decisions.</summary>
    [Fact]
    public async Task UseStudioRequestGuard_ParallelAndRepeatedRequests_ReturnsExpectedStatuses()
    {
        await using var app = BuildApp();
        await app.StartAsync();
        using var client = CreateClient(app);
        var matchingOrigin = client.BaseAddress!.GetLeftPart(UriPartial.Authority);

        await Task.WhenAll(Enumerable.Range(0, 20).Select(index => index % 2 == 0
            ? AssertNegotiateStatusAsync(matchingOrigin, HttpStatusCode.OK)
            : AssertNegotiateStatusAsync(ForeignOrigin, HttpStatusCode.Forbidden)));

        await AssertNegotiateStatusAsync(ForeignOrigin, HttpStatusCode.Forbidden);
        await AssertNegotiateStatusAsync(ForeignOrigin, HttpStatusCode.Forbidden);

        async Task AssertNegotiateStatusAsync(string origin, HttpStatusCode expected)
        {
            using var response = await PostAsync(client, NegotiatePath, origin);
            Assert.Equal(expected, response.StatusCode);
        }
    }

    private static async Task AssertHostRefusedAsync(HttpMethod method, string path, string? allowedHosts)
    {
        await using var app = BuildApp(allowedHosts);
        await app.StartAsync();
        using var client = CreateClient(app);
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Host = "evil.example";
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("text/plain; charset=utf-8", response.Content.Headers.ContentType?.ToString());
        Assert.Equal(
            "Request refused: host not allowed. Open Studio at http://localhost or http://127.0.0.1.",
            await response.Content.ReadAsStringAsync());
    }

    private static WebApplication BuildApp(string? allowedHosts = null)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Configuration["Kestrel:Endpoints:Http:Url"] = "http://127.0.0.1:0";
        if (allowedHosts is not null)
        {
            builder.Configuration["AllowedHosts"] = allowedHosts;
        }

        builder.Services.AddServerSideBlazor();
        var app = builder.Build();
        app.UseStudioRequestGuard();
        app.UseRouting();
        app.Use(next => context =>
        {
            if (context.Request.Path == "/_blazor/disconnect" && context.GetEndpoint() is not null)
            {
                context.Response.Headers["X-Test-Disconnect-Endpoint"] = "selected";
            }

            return next(context);
        });
        app.MapGet("/", () => "Studio");
        app.MapBlazorHub();
        return app;
    }

    private static HttpClient CreateClient(WebApplication app)
    {
        var addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>();
        Assert.NotNull(addresses);
        return new HttpClient(new HttpClientHandler { UseProxy = false })
        {
            BaseAddress = new Uri(Assert.Single(addresses.Addresses))
        };
    }

    private static async Task<string> NegotiateAsync(HttpClient client)
    {
        using var response = await PostAsync(client, NegotiatePath,
            client.BaseAddress!.GetLeftPart(UriPartial.Authority));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var payload = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var token = payload.RootElement.GetProperty("connectionToken").GetString();
        Assert.False(string.IsNullOrEmpty(token));
        return $"/_blazor?id={Uri.EscapeDataString(token!)}";
    }

    private static async Task<HttpResponseMessage> PostAsync(
        HttpClient client, string path, string? origin, HttpContent? content = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = content };
        if (origin is not null)
        {
            Assert.True(request.Headers.TryAddWithoutValidation("Origin", origin));
        }

        return await client.SendAsync(request);
    }

    private static Uri WebSocketAddress(Uri baseAddress, string path) =>
        new UriBuilder(new Uri(baseAddress, path)) { Scheme = "ws" }.Uri;
}
