using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace DeckFlow.CLI;

/// <summary>Provides the CLI output directory as the root for bundled baseline data.</summary>
internal sealed class CliWebHostEnvironment : IWebHostEnvironment
{
    /// <summary>Creates an environment rooted at the supplied output directory.</summary>
    public CliWebHostEnvironment(string contentRootPath)
    {
        ArgumentNullException.ThrowIfNull(contentRootPath);
        ContentRootPath = WebRootPath = contentRootPath;
    }

    // Why: CLI consumers read only ContentRootPath; PhysicalFileProvider would create an undisposed watcher for this instance-registered singleton.
    /// <inheritdoc />
    public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    /// <inheritdoc />
    public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    /// <inheritdoc />
    public string ContentRootPath { get; set; }
    /// <inheritdoc />
    public string WebRootPath { get; set; }
    /// <inheritdoc />
    public string ApplicationName { get; set; } = "DeckFlow.CLI";
    /// <inheritdoc />
    public string EnvironmentName { get; set; } = Environments.Production;
}
