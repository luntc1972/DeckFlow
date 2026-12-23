using Microsoft.Extensions.Configuration;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace DeckFlow.Studio.Tests;

/// <summary>Tests the source thresholds used by the Studio logger.</summary>
public sealed class StudioLoggingTests
{
    /// <summary>Suppresses request-start information while preserving warnings and other sources.</summary>
    [Fact]
    public void ConfigureSourceThresholds_AspNetCoreConfiguredAtInformation_KeepsOnlyExpectedEvents()
    {
        var settings = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Serilog:MinimumLevel:Override:Microsoft.AspNetCore"] = "Information",
            })
            .Build();
        var sink = new CollectingSink();
        using var logger = StudioLogging.ConfigureSourceThresholds(new LoggerConfiguration(), settings)
            .WriteTo.Sink(sink)
            .CreateLogger();

        var diagnostics = logger.ForContext("SourceContext", "Microsoft.AspNetCore.Hosting.Diagnostics");
        diagnostics.Information("Request starting");
        diagnostics.Warning("Hosting warning");
        logger.ForContext("SourceContext", "Microsoft.Hosting.Lifetime").Information("Studio listening");
        logger.ForContext("SourceContext", "DeckFlow.Studio.StudioRequestGuard").Information("Guard information");

        Assert.Collection(sink.Events,
            entry =>
            {
                Assert.Equal(LogEventLevel.Warning, entry.Level);
                Assert.Equal("Hosting warning", entry.MessageTemplate.Text);
            },
            entry =>
            {
                Assert.Equal(LogEventLevel.Information, entry.Level);
                Assert.Equal("Studio listening", entry.MessageTemplate.Text);
            },
            entry =>
            {
                Assert.Equal(LogEventLevel.Information, entry.Level);
                Assert.Equal("Guard information", entry.MessageTemplate.Text);
            });
    }

    /// <summary>Checks that Studio startup uses the shared source threshold configuration.</summary>
    [Fact]
    public void ConfigureSourceThresholds_StudioHostStartup_IsCalled()
    {
        var programSource = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../DeckFlow.Studio/Program.cs"));
        Assert.Contains(File.ReadLines(programSource), line =>
            line.Trim() == "StudioLogging.ConfigureSourceThresholds(configuration, context.Configuration)");
    }

    private sealed class CollectingSink : ILogEventSink
    {
        public List<LogEvent> Events { get; } = [];

        public void Emit(LogEvent logEvent) => Events.Add(logEvent);
    }
}
