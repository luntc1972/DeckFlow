using DeckFlow.Studio.ViewModels;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace DeckFlow.Studio.Pages;

/// <summary>Operator surface for downloading YouTube upload lists.</summary>
public partial class YoutubeExport
{
    [Inject]
    private YoutubeExportCoordinator Coordinator { get; set; } = default!;

    [Inject]
    private ILogger<YoutubeExport> Logger { get; set; } = default!;

    [Inject]
    private IJSRuntime JS { get; set; } = default!;

    private string? _channel;
    private int _limit = 100;
    private string _format = "txt";
    private string? _message;
    private bool _inFlight;

    private async Task ExportAsync()
    {
        if (_inFlight)
        {
            return;
        }

        _inFlight = true;
        _message = null;
        try
        {
            var cancellationToken = Cts.Token;
            var result = await Coordinator.ExportAsync(_channel, _limit, _format, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            _message = result.Message;
            if (result.Content is not null)
            {
                try
                {
                    using var stream = new DotNetStreamReference(new MemoryStream(result.Content));
                    await JS.InvokeVoidAsync("studioDownload.fromStream", cancellationToken, result.FileName, result.ContentType, stream);
                }
                catch (JSDisconnectedException exception)
                {
                    Logger.LogWarning(exception, "YouTube export download disconnected.");
                }
                catch (OperationCanceledException)
                {
                    Logger.LogWarning("YouTube export canceled.");
                }
                catch (Exception exception)
                {
                    Logger.LogWarning(exception, "YouTube export download failed.");
                    _message = "The export was built but the download failed. Try again.";
                }
            }
        }
        catch (OperationCanceledException)
        {
            Logger.LogWarning("YouTube export canceled.");
        }
        catch (Exception exception)
        {
            Logger.LogError(exception, "YouTube export failed for channel input.");
            _message = "YouTube lookup failed: " + exception.Message;
        }
        finally
        {
            _inFlight = false;
        }
    }
}
