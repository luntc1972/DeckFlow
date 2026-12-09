using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.FileProviders;

namespace DeckFlow.CLI.AgentTools;

internal sealed class CliWebHostEnvironment : IWebHostEnvironment, IDisposable
{
    public CliWebHostEnvironment(string contentRootPath)
    {
        ContentRootPath = Path.GetFullPath(contentRootPath);
        ContentRootFileProvider = new PhysicalFileProvider(ContentRootPath);
        WebRootPath = Path.Combine(ContentRootPath, "wwwroot");
        WebRootFileProvider = Directory.Exists(WebRootPath)
            ? new PhysicalFileProvider(WebRootPath)
            : new NullFileProvider();
    }

    public string EnvironmentName { get; set; } = "Production";
    public string ApplicationName { get; set; } = "DeckFlow.CLI";
    public string ContentRootPath { get; set; }
    public IFileProvider ContentRootFileProvider { get; set; }
    public string WebRootPath { get; set; }
    public IFileProvider WebRootFileProvider { get; set; }

    public void Dispose()
    {
        (ContentRootFileProvider as IDisposable)?.Dispose();
        (WebRootFileProvider as IDisposable)?.Dispose();
    }
}
