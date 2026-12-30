using DeckFlow.Core.Knowledge;
using DeckFlow.Studio.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace DeckFlow.Studio.Pages;

/// <summary>Displays and manages published and unpublished artifacts.</summary>
public sealed partial class Published : IDisposable
{
    private static readonly (string Key, string Label)[] Dimensions =
        [(ContentTagDimension.Archetype, "Archetype"), (ContentTagDimension.Bracket, "Bracket"), (ContentTagDimension.CardCategory, "Card category")];

    private PublishedArtifactCatalogResult _result = new(null, false, []);
    private readonly HashSet<(string Dimension, string Value)> _selectedTags = [];
    private string _query = "";
    private PublishedArtifactSummary? _selected;
    private ElementReference _detailPane;
    private int _detailSelectionVersion;
    private bool _scrollToDetail;
    private string? _body;
    private MarkupString _renderedBody;
    private PublishedArea _area;
    private PublishedArtifactCatalogResult _published = new(null, false, []);
    private PublishedArtifactCatalogResult _unpublished = new(null, false, []);
    private bool _moving;
    private bool _confirmUnpublish;
    private string? _moveMessage;
    private bool _moveSucceeded;
    private bool _loading;
    private bool _detailLoading;
    private bool _disposed;
    private readonly Dictionary<string, int> _openReads = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Task<string?>> _prompts = new(StringComparer.Ordinal);
    private bool _showPrompt;
    private string? _prompt;
    private string? _copyStatus;
    private int _copyVersion;

    private IReadOnlyList<PublishedArtifactSummary> _filtered = [];
    private readonly Dictionary<string, IReadOnlyList<(string Value, int Count)>> _facetCounts = [];

    private void RecomputeFilters()
    {
        _filtered = PublishedArtifactFilter.Apply(_result.Items, _selectedTags, _query);
        foreach (var dimension in Dimensions)
            _facetCounts[dimension.Key] = PublishedArtifactFacets.GetCounts(_result.Items, _filtered, dimension.Key);
    }

    /// <inheritdoc />
    protected override Task OnInitializedAsync() => RefreshAsync();

    /// <inheritdoc />
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!_scrollToDetail) return;

        try
        {
            var scroll = JS.InvokeVoidAsync("studioScroll.intoViewIfHidden", _detailPane);
            _scrollToDetail = false;
            await scroll;
        }
        catch (JSDisconnectedException)
        {
        }
        catch (TaskCanceledException)
        {
        }
    }

    private async Task RefreshAsync()
    {
        _loading = true;
        _selected = null;
        _scrollToDetail = false;
        ShowNotes();
        _prompts.Clear();
        _body = null;
        _confirmUnpublish = false;
        var results = await Task.WhenAll(
            Catalog.ListAsync(PublishedArea.Published, CancellationToken.None),
            Catalog.ListAsync(PublishedArea.Unpublished, CancellationToken.None));
        _published = results[0];
        _unpublished = results[1];
        _result = _area == PublishedArea.Published ? _published : _unpublished;
        _selectedTags.Clear();
        RecomputeFilters();
        _loading = false;
    }

    private async Task SwitchAreaAsync(PublishedArea area)
    {
        if (_moving || _loading) return;
        _area = area;
        _query = "";
        await RefreshAsync();
    }

    // Why: The prompt panel displays loading while its cached request is pending.
    private bool PromptLoading => _selected is { } item
        && _prompts.TryGetValue(item.RelativePath, out var pending)
        && pending.IsCompleted is false;

    // Why: An earlier selection or refresh can leave a read open on the selected path.
    private bool MoveBlocked => _moving || (_selected is { } item && _openReads.ContainsKey(item.RelativePath));

    private async Task MoveAsync()
    {
        // Why: A queued click can arrive after a detail read has started.
        if (MoveBlocked || _selected is null)
        {
            return;
        }
        var item = _selected;
        _moving = true;
        _moveMessage = null;
        try
        {
            var result = _area == PublishedArea.Published
                ? await Mover.UnpublishAsync(item.RelativePath, CancellationToken.None)
                : await Mover.RestoreAsync(item.RelativePath, CancellationToken.None);
            _moveSucceeded = result.Success;
            _moveMessage = result.Success
                ? $"{item.Title} was {(_area == PublishedArea.Published ? "unpublished" : "restored")}."
                : result.Message;
            if (result.Success) await RefreshAsync();
        }
        finally
        {
            _moving = false;
            _confirmUnpublish = false;
        }
    }

    private bool HasFilters => _selectedTags.Count > 0 || !string.IsNullOrWhiteSpace(_query);

    private string FilterSummary => string.Join("; ",
        Dimensions.SelectMany(dimension => _selectedTags
            .Where(tag => tag.Dimension == dimension.Key)
            .OrderBy(tag => tag.Value, StringComparer.OrdinalIgnoreCase)
            .Select(tag => $"{dimension.Label}: {tag.Value}"))
            .Concat(string.IsNullOrWhiteSpace(_query) ? [] : new[] { $"Search: {_query}" }));

    private void ClearFilters()
    {
        _selectedTags.Clear();
        _query = "";
        RecomputeFilters();
    }

    private void Toggle(string dimension, string value)
    {
        var tag = (dimension, value);
        if (!_selectedTags.Remove(tag)) _selectedTags.Add(tag);
        RecomputeFilters();
    }

    private async Task SelectAsync(PublishedArtifactSummary item)
    {
        if (_moving) return;
        _confirmUnpublish = false;
        _selected = item;
        _detailSelectionVersion++;
        _scrollToDetail = true;
        ShowNotes();
        _body = null;
        _detailLoading = true;
        var body = await ReadArtifactAsync(item.RelativePath,
            () => Catalog.GetBodyAsync(item.RelativePath, CancellationToken.None));
        if (ReferenceEquals(_selected, item))
        {
            _body = body;
            _renderedBody = body is null ? default : ArtifactMarkdownRenderer.RenderBody(body);
            _detailLoading = false;
        }
    }

    private void ShowNotes()
    {
        _showPrompt = false;
        _prompt = null;
        _copyStatus = null;
        _copyVersion++;
    }

    private async Task ShowPromptAsync()
    {
        if (_selected is not { } item)
        {
            return;
        }

        _showPrompt = true;
        if (!_prompts.TryGetValue(item.RelativePath, out var pending))
        {
            pending = ReadArtifactAsync(item.RelativePath,
                () => Catalog.GetPromptAsync(item, CancellationToken.None));
            _prompts.Add(item.RelativePath, pending);
        }

        var prompt = await pending;
        if (ReferenceEquals(_selected, item) && _showPrompt)
        {
            _prompt = prompt;
        }
    }

    private async Task<string?> ReadArtifactAsync(string path, Func<Task<string?>> read)
    {
        _openReads[path] = _openReads.GetValueOrDefault(path) + 1;
        try
        {
            return await read();
        }
        finally
        {
            // Why: Each completion releases only its own read, even if the catalog throws.
            if (_openReads[path] == 1)
            {
                _openReads.Remove(path);
            }
            else
            {
                _openReads[path]--;
            }

            // Why: A read can finish after refresh or after navigation disposes the page.
            if (_disposed is false)
            {
                StateHasChanged();
            }
        }
    }

    /// <inheritdoc />
    public void Dispose() => _disposed = true;

    private async Task CopyPromptAsync()
    {
        if (_prompt is not { } prompt)
        {
            return;
        }

        var version = ++_copyVersion;
        string status;
        try
        {
            await JS.InvokeVoidAsync("navigator.clipboard.writeText", prompt);
            status = "Copied";
        }
        catch (JSException)
        {
            status = "Copy failed";
        }

        if (version != _copyVersion)
        {
            return;
        }

        _copyStatus = status;
        StateHasChanged();
        await Task.Delay(TimeSpan.FromSeconds(2));
        if (version == _copyVersion)
        {
            _copyStatus = null;
            await InvokeAsync(StateHasChanged);
        }
    }

    private static bool SafeUrl(string? url) => Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
}
