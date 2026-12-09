using DeckFlow.Core.Content;
using DeckFlow.Web.Tests.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Xunit;

namespace DeckFlow.Studio.Tests.Services;

[Collection("AdminEnvSerial")]
public sealed class SeedSurfaceRemovedRegistrationTests : IDisposable
{
    private readonly string _dataDirectory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));

    [Fact]
    public void ConfigureServices_RegistersBodyHashBackfillAndNoSeedServices()
    {
        using var env = EnvScope.Clear(PrivateKbRoot.EnvironmentVariableName);
        Directory.CreateDirectory(_dataDirectory);
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ContentRootPath = _dataDirectory,
            ApplicationName = typeof(Program).Assembly.GetName().Name
        });
        builder.Configuration["ContentKb:PrivateRoot"] = _dataDirectory;
        Program.ConfigureServices(builder, _dataDirectory);

        Assert.Contains(builder.Services, descriptor => descriptor.ServiceType == typeof(ContentBodyHashBackfill));
        string[] forbidden = ["SeedManagedBackfill", "ISeedKeyMembershipSource", "StudioSeedKeyMembershipSource"];
        Assert.DoesNotContain(builder.Services, descriptor => forbidden.Contains(descriptor.ServiceType.Name)
            || forbidden.Contains(descriptor.ImplementationType?.Name));
    }

    [Fact]
    public void CoreAndStudioAssemblies_DefineNoSeedReaderOrBackfillTypes()
    {
        string[] forbidden = ["SeedManagedBackfill", "ISeedKeyMembershipSource", "SeedIndexFileReader",
            "SeedIndexReadResult", "ContentNaturalKey", "StudioSeedKeyMembershipSource"];
        var types = typeof(ContentBodyHashBackfill).Assembly.GetTypes().Concat(typeof(Program).Assembly.GetTypes());
        Assert.DoesNotContain(types, type => forbidden.Contains(type.Name));
    }

    public void Dispose()
    {
        if (Directory.Exists(_dataDirectory))
        {
            Directory.Delete(_dataDirectory, recursive: true);
        }
    }
}
