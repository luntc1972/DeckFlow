using DeckFlow.CLI.AgentTools;
using DeckFlow.CLI.CategoryKnowledgeApi;
using DeckFlow.Core.Agent;
using DeckFlow.Core.CutLab;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Manabase;
using DeckFlow.Web.Configuration;
using DeckFlow.Web.Services.CutLab;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DeckFlow.CLI.Agent;

internal sealed class AgentCatalogRoleAssigner(
    Func<string, string?>? apiEnvironment,
    Func<CategoryKnowledgeApiClientOptions, ServiceProvider>? apiRoleServices,
    IReadOnlyDictionary<string, bool> sealedFlags,
    TimeProvider clock)
{
    internal async Task<(IReadOnlyDictionary<Guid, IReadOnlyList<string>>? Roles, bool CategoryDataAvailable)> AssignAsync(
        IServiceProvider services,
        AgentRunCardCatalog catalog,
        IReadOnlyDictionary<Guid, AgentCardFacts> verifiedCards,
        AgentCommandRunSpec input,
        string dataDir,
        CancellationToken cancellationToken,
        Action<string>? warn = null)
    {
        ServiceProvider? apiHost = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var commanderIds = input.Commanders.Select(slot => slot.CardId).ToHashSet();
            var quantities = input.InitialDeck.GroupBy(entry => entry.CardId)
                .ToDictionary(entries => entries.Key, entries => entries.Sum(entry => entry.Quantity));
            var pool = catalog.Cards.ToDictionary(entry => entry.Key, entry => new CutLabPoolCard
            {
                Name = entry.Value.Name,
                Quantity = quantities.GetValueOrDefault(entry.Key, 1),
                IsCommander = commanderIds.Contains(entry.Key)
            });
            var cards = pool.Values.ToArray();
            var commanders = cards.Where(card => card.IsCommander).Select(card => card.Name).ToArray();
            var resolved = verifiedCards.Values.Select(MapCard).ToArray();
            var missing = pool.Where(entry => !verifiedCards.ContainsKey(entry.Key))
                .Select(entry => entry.Value.Name).ToArray();
            var cache = new CutLabResolvedCardCache();
            var poolKey = CutLabResolvedCardCache.ComputePoolKey(cards);
            cache.Set(poolKey, resolved, missing);

            // Why: A pool that exceeds cache capacity must never trigger another Scryfall lookup.
            if (!cache.TryGet(poolKey, out _))
            {
                throw new InvalidOperationException("The verified cards could not be cached for role assignment.");
            }

            var local = File.Exists(Path.Combine(dataDir, "category-knowledge.db"))
                ? services.GetService<ICategoryKnowledgeReader>()
                : null;
            var deckNames = catalog.Cards.Where(entry => quantities.ContainsKey(entry.Key) || commanderIds.Contains(entry.Key))
                .Select(entry => entry.Value.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var categoryReader = new AgentRoleCategoryReader(local, GetRemoteReader, deckNames, clock);
            var builder = new CutLabAnalysisContextBuilder(
                services.GetRequiredService<IScryfallCardResolver>(), cache,
                services.GetRequiredService<ScryfallReferenceResolver>(), spellbook: null,
                logger: services.GetService<ILogger<CutLabAnalysisContextBuilder>>(),
                categoryKnowledge: categoryReader, commanderStapleProvider: null,
                oracleTagRoles: services.GetService<IOracleTagRoleIndexProvider>(),
                featureFlags: services.GetService<IFeatureFlagCache>(),
                categoryOptions: Options.Create(new CutLabCategoryOptions { Mode = CutLabCategoryLookupMode.Legacy }));
            var context = await builder.BuildAsync(cards, string.Empty, commanders, poolKey: poolKey,
                cancellationToken: cancellationToken);
            var roles = pool.ToDictionary(entry => entry.Key, entry => (IReadOnlyList<string>)(
                verifiedCards.ContainsKey(entry.Key)
                    ? CutLabRoleKeys.Display.Where(context.RolesByCardName[entry.Value.Name].Contains).ToArray()
                    : Array.Empty<string>()));
            var categoryDataAvailable = context.Classification.CategoryDataAvailable;
            if ((local is not null || apiHost is not null) && !categoryDataAvailable)
            {
                warn?.Invoke($"Initial catalog category lookup failed. Check {CategoryKnowledgeApiClientOptions.UrlEnvVar} if using the Category Knowledge API. Using card text.");
            }

            return (roles, categoryDataAvailable);
        }
        catch (Exception)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // Why: Roles are display data and must never cost the owner a run (D-23).
            warn?.Invoke($"Initial catalog role assignment failed. Check {CategoryKnowledgeApiClientOptions.UrlEnvVar} if using the Category Knowledge API.");
            return (null, false);
        }
        finally
        {
            apiHost?.Dispose();
        }

        async Task<ICategoryKnowledgeReader?> GetRemoteReader(CancellationToken token)
        {
            if (apiEnvironment is null)
            {
                return null;
            }

            var (options, refusedUrl) = await Task.Run<(CategoryKnowledgeApiClientOptions? Options, bool RefusedUrl)>(() =>
            {
                string? key;
                try
                {
                    key = new CategoryKnowledgeApiEnvironment(apiEnvironment).GetVariable(CategoryKnowledgeApiClientOptions.KeyEnvVar);
                }
                catch (InvalidOperationException)
                {
                    return (null, false);
                }

                if (string.IsNullOrEmpty(key))
                {
                    return (null, false);
                }

                try
                {
                    return (CategoryKnowledgeApiClientOptions.FromResolvedKey(apiEnvironment, key), false);
                }
                catch (InvalidOperationException)
                {
                    return (null, true);
                }
            }, token).WaitAsync(token).ConfigureAwait(false);
            if (refusedUrl)
            {
                warn?.Invoke($"Category Knowledge API was not used because the URL configured by {CategoryKnowledgeApiClientOptions.UrlEnvVar} is not allowed. Using card text.");
            }

            if (options is null)
            {
                return null;
            }

            token.ThrowIfCancellationRequested();
            apiHost ??= apiRoleServices?.Invoke(options)
                ?? AgentToolHost.Build(new AgentToolHostOptions(AgentKnowledgeSource.Prod, dataDir, AppContext.BaseDirectory, options),
                    requestBudget: null, sealedFlags: sealedFlags, needsLocalKnowledge: false);
            return apiHost.GetRequiredService<ICategoryKnowledgeReader>();
        }
    }

    private static ScryfallCardData MapCard(AgentCardFacts card) => new()
    {
        Name = card.Name,
        TypeLine = card.TypeLine,
        OracleText = card.OracleText,
        Layout = card.Layout,
        ManaCost = card.ManaCost,
        Keywords = card.Keywords,
        ProducedMana = card.ProducedMana,
        ColorIdentity = card.ColorIdentity,
        OracleId = card.OracleId,
        CardFaces = card.Faces?.Select(face => new ScryfallFaceData
        {
            Name = face.Name,
            TypeLine = face.TypeLine,
            OracleText = face.OracleText,
            ManaCost = face.ManaCost
        }).ToArray()
    };
}
