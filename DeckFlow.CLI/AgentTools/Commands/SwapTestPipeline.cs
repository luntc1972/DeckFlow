using DeckFlow.CLI.AgentTools.Dto;
using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Goldfish.Swaps;
using DeckFlow.Core.Normalization;
using DeckFlow.Web.Services.Goldfish;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.CLI.AgentTools.Commands;

internal static class SwapTestPipeline
{
    internal static async Task<(SwapTestData Data, IReadOnlyList<string> Warnings, string? ReadingsHash)> RunAsync(
        SwapRequest request, int bracket, int seed, SwapTestFile file, bool useSavedReadings, IServiceProvider services,
        Action<PreparedSwapTest>? check, CancellationToken cancellationToken, GoldfishCardRules? cardRules = null,
        TextWriter? diagnostics = null)
    {
        cardRules ??= GoldfishCardRules.Default;
        var service = services.GetRequiredService<IGoldfishSwapService>();
        PreparedSwapTest prepared;
        try
        {
            prepared = await service.PrepareAsync(request, cancellationToken, cardRules)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is InvalidOperationException or InvalidDataException)
        {
            throw new AgentToolInputException(ex.Message);
        }

        check?.Invoke(prepared);
        var details = CardRulesOptions.Describe(cardRules,
            prepared.Variants.Select(variant => variant.Deck).Prepend(prepared.Current.Deck), diagnostics);

        var names = prepared.Current.Entries.Concat(prepared.Variants.SelectMany(variant => variant.Entries))
            .Select(entry => entry.Card.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var corrections = ResolveCorrections(names, file);
        var tutorTargets = ResolveTutorTargets(names, file);
        var warnings = prepared.Warnings.ToList();
        string? readingsHash = null;
        if (useSavedReadings)
        {
            (prepared, readingsHash) = await ApplyReadingsAsync(prepared, services, warnings, cancellationToken).ConfigureAwait(false);
        }

        var report = services.GetRequiredService<ISwapTestRunner>()
            .Run(prepared, bracket, seed, corrections, tutorTargets, cancellationToken);
        var data = new SwapTestData(prepared, report, bracket, seed)
        {
            CardRulesDetails = details,
            ReadingsHash = readingsHash,
        };
        return (data, warnings, readingsHash);
    }

    private static Dictionary<string, (InteractionJob Jobs, InteractionTarget Hits)> ResolveCorrections(
        IReadOnlyList<string> names, SwapTestFile file)
    {
        var resolved = new Dictionary<string, (InteractionJob, InteractionTarget)>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, correction) in file.Interaction)
        {
            string match = ResolveName(names, name, "Interaction card");

            if (!resolved.TryAdd(match, correction))
            {
                throw new AgentToolInputException($"More than one interaction correction resolves to '{match}'.");
            }
        }

        return resolved;
    }

    private static Dictionary<string, IReadOnlyList<string>> ResolveTutorTargets(IReadOnlyList<string> names, SwapTestFile file)
    {
        var resolved = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, targets) in file.Tutors)
        {
            string match = ResolveName(names, name, "Tutor card");
            if (!resolved.TryAdd(match, targets.Select(target => ResolveName(names, target, "Tutor target")).ToArray()))
            {
                throw new AgentToolInputException($"More than one tutor resolves to '{match}'.");
            }
        }

        return resolved;
    }

    private static string ResolveName(IReadOnlyList<string> names, string name, string label)
    {
        return names.FirstOrDefault(card => CardNormalizer.EqualsIgnoringAccents(name, card))
            ?? throw new AgentToolInputException($"{label} '{name}' is in neither the current deck nor any variant.");
    }

    private static async Task<(PreparedSwapTest Prepared, string? ReadingsHash)> ApplyReadingsAsync(PreparedSwapTest prepared, IServiceProvider services,
        List<string> warnings, CancellationToken cancellationToken)
    {
        var decks = prepared.Variants.Select(variant => variant.Deck).Prepend(prepared.Current.Deck).ToArray();
        var files = new GoldfishReadingFiles(services.GetRequiredService<AgentToolHostOptions>().DataDir);
        var selection = await files.SelectAsync(decks, null, warnings, cancellationToken).ConfigureAwait(false);
        var (updated, applicationWarnings) = prepared.ApplyReadings(selection.Readings);
        warnings.AddRange(applicationWarnings);
        return (updated, selection.ReadingsHash);
    }
}
