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

    /// <summary>Gets or sets the creator slug supplied on first navigation.</summary>
    [Parameter]
    [SupplyParameterFromQuery(Name = "slug")]
    public string? Slug { get; set; }

    private IReadOnlyList<CreatorPickerOption> _creators = [];
    private IReadOnlyList<CreatorProfileAccount> _accounts = [];
    private string? _accountError;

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
            _model = await Coordinator.RunAsync(_model, cancellationToken);
            _accounts = await ProfileLinks.GetAccountsAsync(_model.Slug, cancellationToken);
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
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (CreatorProfileCoordinator.AccountRemovalMeasurementException exception)
            {
                Logger.LogWarning(exception, "Could not re-measure the creator profile after removing an account for {Slug}", slug);
                _accountError = "The account was removed, but the profile could not be re-measured. Run the builder again to refresh it.";
                // Why: The previous measurement still includes the removed account.
                _model = CreatorProfileCoordinator.BuildViewModel(
                    _model, errorMessage: _model.ErrorMessage, validationErrors: _model.ValidationErrors);
            }
            catch (Exception exception)
            {
                Logger.LogWarning(exception, "Could not complete a creator profile account change for {Slug}", slug);
                _accountError = "Could not complete the account change.";
            }

            _accounts = await ProfileLinks.GetAccountsAsync(slug, cancellationToken);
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
}
