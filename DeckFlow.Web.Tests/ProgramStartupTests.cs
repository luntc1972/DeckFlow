using DeckFlow.Core.Content;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Loading;
using DeckFlow.Core.Parsing;
using DeckFlow.Web.Configuration;
using DeckFlow.Web.Extensions;
using DeckFlow.Web.Services;
using DeckFlow.Web.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace DeckFlow.Web.Tests;

/// <summary>
/// Startup-specific tests for the web composition root.
/// </summary>
[Collection("AdminEnvSerial")]
public sealed class ProgramStartupTests
{
    /// <summary>Verifies the production host defaults to Legacy and binds a configured mode.</summary>
    [Theory]
    [InlineData(null, CutLabCategoryLookupMode.Legacy)]
    [InlineData("boardrole", CutLabCategoryLookupMode.BoardRole)]
    public async Task BuildApp_ResolvesCutLabCategoryLookupMode(string? mode, CutLabCategoryLookupMode expected)
    {
        using var dataDirectory = new RealHostDataDirectory();
        using var modeScope = EnvScope.Clear("CutLab__CategoryLookup__Mode");
        var args = mode is null ? Array.Empty<string>() : new[] { "--CutLab:CategoryLookup:Mode", mode };
        await using var app = Program.BuildApp(args);

        Assert.Equal(expected, app.Services.GetRequiredService<IOptions<CutLabCategoryOptions>>().Value.Mode);
    }

    /// <summary>Verifies an invalid lookup mode prevents the production host from starting.</summary>
    [Theory]
    [InlineData("board-role")]
    [InlineData("1")]
    [InlineData("2")]
    public async Task StartAsync_RejectsInvalidCutLabCategoryLookupMode(string mode)
    {
        using var dataDirectory = new RealHostDataDirectory();
        await using var app = Program.BuildApp(new[] { "--urls", "http://127.0.0.1:0", "--CutLab:CategoryLookup:Mode", mode });
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(30));

        var error = await Assert.ThrowsAsync<OptionsValidationException>(() => app.StartAsync(cancellation.Token));

        Assert.Contains("CutLab:CategoryLookup:Mode", error.Message);
        Assert.Contains("Legacy", error.Message);
        Assert.Contains("BoardRole", error.Message);
    }

    [Fact]
    public async Task BuildApp_ResolvesDeckImportersInRequestScope()
    {
        using var dataDirectory = new RealHostDataDirectory();
        await using var app = Program.BuildApp(Array.Empty<string>());
        using var scope = app.Services.CreateScope();

        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IDeckEntryLoader>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IMoxfieldDeckImporter>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IArchidektDeckImporter>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<MoxfieldParser>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<ArchidektParser>());
    }

    [Fact]
    public void CategoryKnowledgeRepository_ResolvesWithoutCreatorStyleRegistration()
    {
        var contentRoot = Path.Combine(Path.GetTempPath(), "program-startup-category-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(contentRoot);
        try
        {
            using var providerScope = EnvScope.Clear("DECKFLOW_DATABASE_PROVIDER", "DECKFLOW_DATABASE_CONNECTION_STRING");
            using var dataScope = EnvScope.Set("MTG_DATA_DIR", contentRoot);
            using var provider = new ServiceCollection()
                .AddDeckFlowCategoryKnowledge(new StubWebHostEnvironment(contentRoot))
                .BuildServiceProvider();

            Assert.NotNull(provider.GetRequiredService<CategoryKnowledgeRepository>());
        }
        finally
        {
            Directory.Delete(contentRoot, recursive: true);
        }
    }

    [Fact]
    public async Task ValidateDatabaseConnectionsAsync_InProduction_DoesNotCreateOrQueryDeckQueue()
    {
        var contentRoot = Path.Combine(Path.GetTempPath(), "program-startup-validation-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(contentRoot);
        var knowledgeConnectionString = $"Data Source={Path.Combine(contentRoot, "category-knowledge.db")}";
        try
        {
            // Why: the probe must stay a pure connectivity check; the previous COUNT on deck_queue
            // timed out on Render and aborted startup (deploy dep-daqo0eff3r2c73aeko2g).
            using var providerScope = EnvScope.Clear("DECKFLOW_DATABASE_PROVIDER", "DECKFLOW_DATABASE_CONNECTION_STRING");
            using var dataScope = EnvScope.Set("MTG_DATA_DIR", contentRoot);
            await Program.ValidateDatabaseConnectionsAsync(
                new StubWebHostEnvironment(contentRoot),
                NullLogger<Program>.Instance);

            await using var connection = new SqliteConnection(knowledgeConnectionString);
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'deck_queue'";
            Assert.Equal(0L, await command.ExecuteScalarAsync());
        }
        finally
        {
            SqliteConnection.ClearPool(new SqliteConnection(knowledgeConnectionString));
            SqliteConnection.ClearPool(new SqliteConnection($"Data Source={Path.Combine(contentRoot, "feedback.db")}"));
            Directory.Delete(contentRoot, recursive: true);
        }
    }

    [Fact]
    public async Task ValidateDatabaseConnectionsAsync_WhenDatabaseUnreachable_Throws()
    {
        var contentRoot = Path.Combine(Path.GetTempPath(), "program-startup-unreachable-" + Guid.NewGuid().ToString("N"));
        // Why: a directory where the feedback database file should be makes the SQLite open fail.
        Directory.CreateDirectory(Path.Combine(contentRoot, "feedback.db"));
        try
        {
            using var providerScope = EnvScope.Clear("DECKFLOW_DATABASE_PROVIDER", "DECKFLOW_DATABASE_CONNECTION_STRING");
            using var dataScope = EnvScope.Set("MTG_DATA_DIR", contentRoot);
            await Assert.ThrowsAnyAsync<Exception>(() => Program.ValidateDatabaseConnectionsAsync(
                new StubWebHostEnvironment(contentRoot),
                NullLogger<Program>.Instance));
        }
        finally
        {
            Directory.Delete(contentRoot, recursive: true);
        }
    }

    private sealed class StubWebHostEnvironment(string contentRootPath) : IWebHostEnvironment
    {
        public string WebRootPath { get; set; } = contentRootPath;

        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();

        public string ApplicationName { get; set; } = "DeckFlow.Web.Tests";

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();

        public string ContentRootPath { get; set; } = contentRootPath;

        public string EnvironmentName { get; set; } = Environments.Production;
    }

}
