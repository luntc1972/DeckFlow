using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Primitives;

namespace DeckFlow.Studio.Tests;

/// <summary>Verifies Studio's Host and Origin policies and refusal middleware.</summary>
public sealed class StudioRequestGuardTests
{
    /// <summary>Accepts each loopback host with and without a port.</summary>
    [Theory]
    [InlineData("localhost")]
    [InlineData("localhost:5271")]
    [InlineData("LOCALHOST")]
    [InlineData("LOCALHOST:5271")]
    [InlineData("127.0.0.1")]
    [InlineData("127.0.0.1:5271")]
    [InlineData("[::1]")]
    [InlineData("[::1]:5271")]
    public async Task UseStudioRequestGuard_LoopbackHost_CallsNext(string host)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = HttpMethods.Get;
        context.Request.Headers.Host = host;
        using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        var app = new ApplicationBuilder(services);
        app.UseStudioRequestGuard();
        app.Run(nextContext =>
        {
            nextContext.Response.StatusCode = StatusCodes.Status204NoContent;
            return Task.CompletedTask;
        });

        await app.Build()(context);

        Assert.Equal(StatusCodes.Status204NoContent, context.Response.StatusCode);
    }

    /// <summary>Refuses foreign hosts and headers that do not identify exactly one allowed host.</summary>
    [Theory]
    [InlineData("evil.example", null)]
    [InlineData("localhost.evil.example", null)]
    [InlineData("localhost.", null)]
    [InlineData("127.0.0.2", null)]
    [InlineData("0.0.0.0", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    [InlineData("localhost", "127.0.0.1")]
    [InlineData("localhost:80,evil.example", null)]
    [InlineData("::1", null)]
    public async Task UseStudioRequestGuard_DisallowedHost_ReturnsBadRequestWithoutCallingNext(
        string? host, string? secondHost)
    {
        var context = new DefaultHttpContext();
        if (host is not null)
        {
            context.Request.Headers.Host = secondHost is null
                ? new StringValues(host)
                : new StringValues(new[] { host, secondHost });
        }

        context.Request.Headers.Origin = "http://evil.example";
        using var body = new MemoryStream();
        context.Response.Body = body;
        using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        var app = new ApplicationBuilder(services);
        app.UseStudioRequestGuard();
        app.Run(_ => throw new InvalidOperationException("A refused request reached the next middleware."));

        await app.Build()(context);

        Assert.Equal(StatusCodes.Status400BadRequest, context.Response.StatusCode);
        Assert.Equal("text/plain; charset=utf-8", context.Response.ContentType);
        body.Position = 0;
        using var reader = new StreamReader(body);
        Assert.Equal(
            "Request refused: host not allowed. Open Studio at http://localhost or http://127.0.0.1.",
            await reader.ReadToEndAsync());
    }

    /// <summary>Checks matching origins, including implicit default ports.</summary>
    [Theory]
    [InlineData("GET", "http", "localhost", "http://localhost")]
    [InlineData("POST", "http", "LOCALHOST", "HTTP://LocalHost")]
    [InlineData("GET", "http", "localhost:80", "http://localhost")]
    [InlineData("POST", "http", "localhost", "http://localhost:80")]
    [InlineData("POST", "https", "localhost:443", "https://localhost")]
    [InlineData("GET", "https", "localhost", "https://localhost:443")]
    [InlineData("POST", "http", "[::1]:5281", "http://[::1]:5281")]
    public void Evaluate_MatchingOrigin_AcceptsRequest(string method, string scheme, string host, string origin)
    {
        var request = new DefaultHttpContext().Request;
        request.Method = method;
        request.Scheme = scheme;
        request.Headers.Host = host;
        request.Headers.Origin = origin;

        Assert.Equal(StudioRequestRefusal.None, StudioRequestGuard.Evaluate(request));
    }

    /// <summary>Checks that a supplied Origin is validated even for safe methods.</summary>
    [Theory]
    [InlineData("http://localhost:81", null)]
    [InlineData("https://localhost", null)]
    [InlineData("http://127.0.0.1", null)]
    [InlineData("null", null)]
    [InlineData("", null)]
    [InlineData("http://localhost", "http://localhost")]
    [InlineData("http://localhost,http://localhost", null)]
    [InlineData("http://localhost/", null)]
    [InlineData("http://localhost/path", null)]
    [InlineData("http://localhost?query", null)]
    [InlineData("http://localhost#fragment", null)]
    [InlineData("http://user@localhost", null)]
    [InlineData("http://localhost ", null)]
    [InlineData("http://localhost:", null)]
    [InlineData("http://localhost:65536", null)]
    public async Task UseStudioRequestGuard_InvalidOrigin_ReturnsForbiddenWithoutCallingNext(
        string origin, string? secondOrigin)
    {
        using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        var app = new ApplicationBuilder(services);
        app.UseStudioRequestGuard();
        app.Run(_ => throw new InvalidOperationException("A refused request reached the next middleware."));
        var pipeline = app.Build();

        foreach (var method in new[] { "GET", "POST" })
        {
            var context = new DefaultHttpContext();
            context.Request.Method = method;
            context.Request.Scheme = "http";
            context.Request.Headers.Host = "localhost";
            context.Request.Headers.Origin = secondOrigin is null
                ? new StringValues(origin)
                : new StringValues(new[] { origin, secondOrigin });
            using var body = new MemoryStream();
            context.Response.Body = body;

            await pipeline(context);

            Assert.Equal(StatusCodes.Status403Forbidden, context.Response.StatusCode);
            Assert.Equal("text/plain; charset=utf-8", context.Response.ContentType);
            body.Position = 0;
            using var reader = new StreamReader(body);
            Assert.Equal("Request refused: origin not allowed. Open Studio directly and reload the page.",
                await reader.ReadToEndAsync());
        }
    }

    /// <summary>Checks the method and Upgrade rules when Origin is absent.</summary>
    [Theory]
    [InlineData("GET", null, null, true)]
    [InlineData("HEAD", null, null, true)]
    [InlineData("OPTIONS", null, null, true)]
    [InlineData("POST", null, null, false)]
    [InlineData("PUT", null, null, false)]
    [InlineData("PATCH", null, null, false)]
    [InlineData("DELETE", null, null, false)]
    [InlineData("CONNECT", null, null, false)]
    [InlineData("GET", "WebSocket", null, false)]
    [InlineData("GET", "other, wEbSoCkEt", null, false)]
    [InlineData("GET", "other", "WEBSOCKET", false)]
    public void Evaluate_MissingOrigin_AllowsOnlySafeRequestsWithoutWebSocketUpgrade(
        string method, string? upgrade, string? secondUpgrade, bool allowed)
    {
        var request = new DefaultHttpContext().Request;
        request.Method = method;
        request.Headers.Host = "localhost";
        if (upgrade is not null)
        {
            request.Headers.Upgrade = secondUpgrade is null
                ? new StringValues(upgrade)
                : new StringValues(new[] { upgrade, secondUpgrade });
        }

        Assert.Equal(allowed ? StudioRequestRefusal.None : StudioRequestRefusal.Origin,
            StudioRequestGuard.Evaluate(request));
    }

    /// <summary>Logs a single warning with each request value sanitized and capped.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UseStudioRequestGuard_RefusedRequest_LogsOneSanitizedWarning(bool validHost)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = "M\r\n\u2028" + new string('m', 205);
        context.Request.Path = new PathString("/\r\n\u2029" + new string('p', 205));
        context.Request.Headers.Host = validHost ? "localhost" : "H\r\n\u2028" + new string('h', 205);
        context.Request.Headers.Origin = "O\r\n\u2029" + new string('o', 5000);

        var logger = new FakeLogger<StudioRequestGuardTests>();
        using var services = new ServiceCollection()
            .AddLogging(logging => logging.AddProvider(new TestLoggerProvider(logger)))
            .BuildServiceProvider();
        var app = new ApplicationBuilder(services);
        app.UseStudioRequestGuard();

        await app.Build()(context);

        Assert.Equal(validHost ? StatusCodes.Status403Forbidden : StatusCodes.Status400BadRequest,
            context.Response.StatusCode);
        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        var loggedHost = validHost ? "localhost" : $"H{new string('h', 199)}";
        Assert.Equal(
            $"Studio refused request M{new string('m', 199)} /{new string('p', 199)} "
            + $"with Host {loggedHost} and Origin O{new string('o', 199)}",
            entry.Message);
    }

    /// <summary>Checks that the guard runs before the rest of the Studio pipeline.</summary>
    [Fact]
    public void UseStudioRequestGuard_StudioPipeline_IsRegisteredFirst()
    {
        var program = File.ReadAllLines(Path.Combine(GetRepoRoot(), "DeckFlow.Studio", "Program.cs"));
        var staticFiles = Assert.Single(program, line => line.TrimStart() == "app.UseStaticFiles();");
        var indentation = staticFiles[..(staticFiles.Length - staticFiles.TrimStart().Length)];
        var guard = Array.IndexOf(program, indentation + "app.UseStudioRequestGuard();");
        Assert.True(guard >= 0);
        Assert.Equal(guard, Array.FindIndex(program, line => line.Contains("app.Use", StringComparison.Ordinal)));

        // Reject an unbraced conditional even if its body has the same indentation.
        var precedingCode = program.Take(guard)
            .Select(line => line.Trim())
            .Last(line => line.Length > 0 && !line.StartsWith("//", StringComparison.Ordinal));
        Assert.True(precedingCode.EndsWith(';') || precedingCode.EndsWith('}'));
        Assert.True(guard < Array.IndexOf(program, staticFiles));
    }

    private static string GetRepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "DeckFlow.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Could not locate the repository root from the current test base directory.");
    }

    private sealed class TestLoggerProvider(FakeLogger<StudioRequestGuardTests> logger) : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => logger;

        public void Dispose()
        {
        }
    }
}
