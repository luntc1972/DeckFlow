using DeckFlow.Core.Content;
using DeckFlow.Studio.Services;
using DeckFlow.Web.Tests.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DeckFlow.Studio.Tests.Services;

[Collection("AdminEnvSerial")]
public sealed class PrivateKbRootRegistrationTests : IDisposable
{
    private readonly string _dataDirectory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task ConfigureServices_EnvironmentRootUnset_UsesConfiguredRoot()
    {
        using var env = EnvScope.Clear(PrivateKbRoot.EnvironmentVariableName);
        var configuredRoot = CreateDirectory("configured");
        await using var app = CreateBuilder(configuredRoot).Build();

        Assert.Equal(Path.GetFullPath(configuredRoot), app.Services.GetRequiredService<IPrivateKbRootProvider>().GetRoot().Root);
    }

    [Fact]
    public async Task ConfigureServices_EnvironmentAndConfiguredRoots_UsesEnvironmentRoot()
    {
        var configuredRoot = CreateDirectory("configured");
        var environmentRoot = CreateDirectory("environment");
        using var env = EnvScope.Set(PrivateKbRoot.EnvironmentVariableName, environmentRoot);
        await using var app = CreateBuilder(configuredRoot).Build();

        Assert.Equal(Path.GetFullPath(environmentRoot), app.Services.GetRequiredService<IPrivateKbRootProvider>().GetRoot().Root);
    }

    public void Dispose() => Directory.Delete(_dataDirectory, recursive: true);

    private string CreateDirectory(string name)
    {
        var path = Path.Combine(_dataDirectory, name);
        Directory.CreateDirectory(path);
        return path;
    }

    private WebApplicationBuilder CreateBuilder(string configuredRoot)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ContentRootPath = CreateDirectory("DeckFlow.Studio"),
            ApplicationName = typeof(Program).Assembly.GetName().Name
        });
        builder.Configuration["ContentKb:PrivateRoot"] = configuredRoot;
        Program.ConfigureServices(builder, _dataDirectory);
        return builder;
    }
}
