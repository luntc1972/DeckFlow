using DeckFlow.Core.Content;
using DeckFlow.Studio.Models;
using DeckFlow.Studio.Services;
using DeckFlow.Studio.ViewModels;
using Microsoft.AspNetCore.Components;

namespace DeckFlow.Studio.Pages;

/// <summary>Local operator page for creator profile generation.</summary>
public sealed partial class CreatorProfile
{
    [Inject]
    private CreatorProfileCoordinator Coordinator { get; set; } = default!;

    [Inject]
    private CreatorManagementCoordinator CreatorsCoordinator { get; set; } = default!;

    [Inject]
    private CreatorProfileLinkService ProfileLinks { get; set; } = default!;

    [Inject]
    private ILogger<CreatorProfile> Logger { get; set; } = default!;

    [Inject]
    private ICreatorDeckCacheStore DeckCache { get; set; } = default!;

    [Inject]
    private ICreatorDeckCurationStore DeckCuration { get; set; } = default!;

    /// <summary>Gets or sets the creator slug supplied on first navigation.</summary>
    [Parameter]
    [SupplyParameterFromQuery(Name = "slug")]
    public string? Slug { get; set; }

    private IReadOnlyList<CreatorPickerOption> _creators = [];
    private IReadOnlyList<CreatorProfileAccount> _accounts = [];
    private string? _accountError;
    private string? _deckError;
    private string? _curationSlug;
    private string? _pendingDeckChangesSlug;

    // Why: Editing the slug must never send a deck action against the wrong builder.
    private bool CanCurateDecks => _curationSlug is not null
        && string.Equals(_curationSlug, CreatorProfileLinkService.NormalizeSlug(_model.Slug), StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        try
        {
            var creators = await CreatorsCoordinator.ListCreatorsAsync(Cts.Token);
            var slugs = await CreatorsCoordinator.ResolveCanonicalSlugsAsync(creators, Cts.Token);
            _creators = creators.Select(creator => new CreatorPickerOption(creator.DisplayName,
                    slugs.TryGetValue(creator.Id, out var slug) ? CreatorProfileLinkService.NormalizeSlug(slug) : string.Empty))
                .Where(creator => creator.Slug.Length > 0)
                .OrderBy(creator => creator.DisplayName, StringComparer.OrdinalIgnoreCase)
                .DistinctBy(creator => creator.Slug, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            Logger.LogWarning(exception, "Could not load saved creators for profile picker");
        }

        await PickCreatorAsync(Slug);
    }

    private async Task PickCreatorAsync(string? slug)
    {
        if (_inFlight || string.IsNullOrWhiteSpace(slug))
        {
            return;
        }

        string normalizedSlug = CreatorProfileLinkService.NormalizeSlug(slug);
        CancellationToken cancellationToken = Cts.Token;
        _inFlight = true;
        try
        {
            _model.Slug = normalizedSlug;
            _accountError = null;
            var source = await ProfileLinks.GetSourceAsync(normalizedSlug, cancellationToken);
            _model.DisplayName = source?.DisplayName;
            if (source is not null)
            {
                _model.Username = source.ProfileUsername;
                _model.Platform = source.Platform;
            }

            _accounts = source is null ? [] : await ProfileLinks.GetAccountsAsync(normalizedSlug, cancellationToken);
            _deckError = null;
            await ReloadDecksAsync(normalizedSlug, cancellationToken);
        }
        finally
        {
            _inFlight = false;
        }
    }

    private CreatorProfileViewModel _model = new();
    private bool _inFlight;

    private async Task RunAsync()
    {
        if (_inFlight)
        {
            return;
        }

        CancellationToken cancellationToken = Cts.Token;
        _inFlight = true;
        try
        {
            _accountError = null;
            _deckError = null;
            _model = await Coordinator.RunAsync(_model, cancellationToken);
            if (_model.Profile is not null)
            {
                _pendingDeckChangesSlug = null;
            }

            _accounts = await ProfileLinks.GetAccountsAsync(_model.Slug, cancellationToken);
            await ReloadDecksAsync(CreatorProfileLinkService.NormalizeSlug(_model.Slug), cancellationToken);
        }
        finally
        {
            _inFlight = false;
        }
    }

    private Task AddAccountAsync((string Platform, string Username) account)
        => ChangeAccountsAsync(
            async (slug, cancellationToken) => new AccountChangeResult(
                await Coordinator.AddAccountAsync(slug, account.Platform, account.Username, cancellationToken)),
            reloadPrimary: false);

    private Task RemoveAccountAsync(CreatorProfileAccount account)
    {
        // Why: An event from a previous builder must not remove an account from the slug now in the form.
        if (!string.Equals(account.Slug, CreatorProfileLinkService.NormalizeSlug(_model.Slug), StringComparison.OrdinalIgnoreCase))
        {
            return Task.CompletedTask;
        }

        return ChangeAccountsAsync(
            (slug, cancellationToken) => Coordinator.RemoveAccountAsync(slug, account.Platform, account.Username, cancellationToken),
            reloadPrimary: true);
    }

    private async Task ChangeAccountsAsync(
        Func<string, CancellationToken, Task<AccountChangeResult>> changeAsync, bool reloadPrimary)
    {
        CancellationToken cancellationToken = Cts.Token;
        if (_inFlight)
        {
            return;
        }

        _inFlight = true;
        try
        {
            string slug = CreatorProfileLinkService.NormalizeSlug(_model.Slug);
            _accountError = null;
            bool shouldReloadPrimary = reloadPrimary;
            try
            {
                AccountChangeResult result = await changeAsync(slug, cancellationToken);
                _accountError = result.Error;
                shouldReloadPrimary = reloadPrimary && _accountError is null;
                if (result.Profile is not null)
                {
                    _model = CreatorProfileCoordinator.BuildViewModel(
                        _model, result.Profile, result.Report, _model.ErrorMessage, _model.ValidationErrors);
                    // Why: Re-measuring from the cache applies the saved deck curation.
                    _pendingDeckChangesSlug = null;
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (CreatorProfileCoordinator.AccountRemovalMeasurementException exception)
            {
                Logger.LogWarning(exception, "Could not re-measure the creator profile after removing an account for {Slug}", StudioRequestGuard.SanitizeForLog(slug));
                _accountError = "The account was removed, but the profile could not be re-measured. Run the builder again to refresh it.";
                // Why: The previous measurement still includes the removed account.
                _model = CreatorProfileCoordinator.BuildViewModel(
                    _model, errorMessage: _model.ErrorMessage, validationErrors: _model.ValidationErrors);
            }
            catch (Exception exception)
            {
                Logger.LogWarning(exception, "Could not complete a creator profile account change for {Slug}", StudioRequestGuard.SanitizeForLog(slug));
                _accountError = "Could not complete the account change.";
            }

            _accounts = await ProfileLinks.GetAccountsAsync(slug, cancellationToken);
            await ReloadDecksAsync(slug, cancellationToken);
            if (shouldReloadPrimary)
            {
                // Why: Removal may promote a new primary before re-measurement, so Run must use the saved identity.
                var primary = _accounts.FirstOrDefault(account => account.IsPrimary);
                if (primary is null)
                {
                    _model.Username = string.Empty;
                    _accountError ??= "Could not reload the primary account.";
                }
                else
                {
                    _model.Username = primary.Username;
                    _model.Platform = primary.Platform;
                }
            }
        }
        finally
        {
            _inFlight = false;
        }
    }

    private Task SetDeckIncludedAsync((string DeckId, bool? Included) change)
        => ChangeDecksAsync((slug, cancellationToken) =>
            Coordinator.SetDeckIncludedAsync(slug, change.DeckId, change.Included, cancellationToken));

    private Task AddManualDeckAsync(string url)
        => ChangeDecksAsync((slug, cancellationToken) => Coordinator.AddManualDeckAsync(slug, url, cancellationToken));

    private Task RemoveManualDeckAsync(string deckId)
        => ChangeDecksAsync((slug, cancellationToken) => Coordinator.RemoveManualDeckAsync(slug, deckId, cancellationToken));

    private async Task ChangeDecksAsync(Func<string, CancellationToken, Task<AccountChangeResult>> changeAsync)
    {
        if (_inFlight || !CanCurateDecks)
        {
            return;
        }

        CancellationToken cancellationToken = Cts.Token;
        string slug = _curationSlug!;
        _inFlight = true;
        try
        {
            _deckError = null;
            AccountChangeResult result = await changeAsync(slug, cancellationToken);
            _deckError = result.Error;
            if (result.Error is null)
            {
                // Why: The saved curation applies to measured metrics on the next successful run.
                _pendingDeckChangesSlug = slug;
            }

            await ReloadDecksAsync(slug, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            Logger.LogWarning(exception, "Could not complete a creator profile deck change for {Slug}", StudioRequestGuard.SanitizeForLog(slug));
            _deckError = "Could not complete the deck change.";
            await ReloadDecksAsync(slug, cancellationToken);
        }
        finally
        {
            _inFlight = false;
        }
    }

    private async Task ReloadDecksAsync(string slug, CancellationToken cancellationToken)
    {
        // Why: A pending notice belongs to the builder whose curation was saved.
        if (!string.IsNullOrWhiteSpace(slug) &&
            !string.Equals(_pendingDeckChangesSlug, slug, StringComparison.OrdinalIgnoreCase))
        {
            _pendingDeckChangesSlug = null;
        }

        _curationSlug = null;
        if (string.IsNullOrWhiteSpace(slug))
        {
            _model = _model.WithDeckCuration([]);
            return;
        }

        try
        {
            // Why: Skipped-only rows can exist even when the cache filters a suppressed builder out.
            if (await CreatorsCoordinator.IsSuppressedAsync(slug, cancellationToken))
            {
                _model = _model.WithDeckCuration([]);
                return;
            }

            var curation = await CreatorDeckCuration.LoadAsync(DeckCache, DeckCuration, slug, cancellationToken);
            _model = _model.WithDeckCuration(await curation.LoadRowsAsync(DeckCuration, slug, cancellationToken));
            _curationSlug = slug;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            Logger.LogWarning(exception, "Could not load creator deck curation for {Slug}", StudioRequestGuard.SanitizeForLog(slug));
            _deckError ??= "Could not load decks.";
            _model = _model.WithDeckCuration([]);
        }
    }
}
