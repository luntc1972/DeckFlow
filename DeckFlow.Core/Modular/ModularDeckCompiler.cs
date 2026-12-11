using DeckFlow.Core.Exporting;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Models;
using DeckFlow.Core.Normalization;

namespace DeckFlow.Core.Modular;

/// <summary>
/// Assembles selected deck entries once and compiles the prepared configuration.
/// </summary>
public sealed class ModularDeckCompiler
{
    private readonly IModularCardLegalityCatalog? _legalityCatalog;

    /// <summary>
    /// Initializes a compiler with optional caller-injected card legality facts.
    /// </summary>
    /// <param name="legalityCatalog">The local catalog supplying card facts.</param>
    public ModularDeckCompiler(IModularCardLegalityCatalog? legalityCatalog = null)
    {
        _legalityCatalog = legalityCatalog;
    }

    /// <summary>
    /// Compiles the selected strategy and its linked mana support in deterministic source-list order.
    /// </summary>
    /// <param name="project">The imported baseline and available modules.</param>
    /// <param name="selection">The selected strategy.</param>
    /// <returns>The assembled command zone and mainboard configuration.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="project"/> is <see langword="null"/>.</exception>
    public ModularDeckCompilation Compile(ModularDeckProject project, ModularDeckSelection? selection)
    {
        ArgumentNullException.ThrowIfNull(project);
        return Compile(Assemble(project, selection));
    }

    /// <summary>Prepares the selected configuration in deterministic source-list order.</summary>
    public static ModularDeckAssembly Assemble(ModularDeckProject project, ModularDeckSelection? selection)
    {
        ArgumentNullException.ThrowIfNull(project);
        var entries = SelectEntries(project, selection, out var strategy, out var manaSupport, out var mainboardEntries);
        return new ModularDeckAssembly(project, selection, strategy, manaSupport, mainboardEntries.AsReadOnly(), entries.AsReadOnly());
    }

    /// <summary>Compiles a previously assembled configuration without selecting entries again.</summary>
    public ModularDeckCompilation Compile(ModularDeckAssembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        var project = assembly.Project;
        var selection = assembly.Selection;
        var strategy = assembly.Strategy;
        var manaSupport = assembly.ManaSupport;
        var entries = assembly.Entries;
        var mainboardEntries = assembly.MainboardEntries;

        var strategyEntries = project.StrategyModules.SelectMany(module => module.MainboardEntries).ToArray();
        var manaSupportEntries = project.ManaSupportModules.SelectMany(module => module.MainboardEntries).ToArray();

        var diagnostics = new List<ModularDeckDiagnostic>();
        AddProjectDiagnostics(project, strategyEntries, manaSupportEntries, diagnostics);
        AddDiagnostic(diagnostics, ModularDeckDiagnosticRule.InvalidQuantity,
            project.BaselineMainboardEntries.Concat(project.CoreEntries)
                .Concat(strategyEntries)
                .Concat(manaSupportEntries)
                .Concat(project.CommandZone).Where(entry => entry.Quantity <= 0).Select(entry => entry.Name));

        if (selection is null)
        {
            AddDiagnostic(diagnostics, ModularDeckDiagnosticRule.MissingSelection, "selection");
        }

        if (selection is not null && strategy is null)
        {
            AddDiagnostic(diagnostics, ModularDeckDiagnosticRule.UnknownStrategy, selection.StrategyId);
        }

        var totalCardCount = entries.Sum(entry => entry.Quantity);
        if (totalCardCount != DeckLegality.CommanderDeckSize)
        {
            AddDiagnostic(
                diagnostics,
                ModularDeckDiagnosticRule.TotalCardCount,
                totalCardCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        AddLegalityDiagnostics(entries, project.CommandZone, diagnostics);
        var orderedDiagnostics = diagnostics
            .OrderBy(diagnostic => diagnostic.Rule)
            .ToArray()
            .AsReadOnly();

        return new ModularDeckCompilation
        {
            IsStructurallyValid = !orderedDiagnostics.Any(diagnostic => IsStructuralRule(diagnostic.Rule)),
            IsVerifiedLegal = orderedDiagnostics.Count == 0,
            Diagnostics = orderedDiagnostics,
            SwapPlan = CreateSwapPlan(project.BaselineMainboardEntries, mainboardEntries),
            SelectedStrategyId = strategy?.Id ?? selection?.StrategyId ?? string.Empty,
            SelectedStrategyName = strategy?.DisplayName ?? string.Empty,
            SelectedManaSupportModuleId = manaSupport?.Id ?? strategy?.ManaSupportModuleId ?? string.Empty,
            SelectedManaSupportModuleName = manaSupport?.DisplayName ?? string.Empty,
            CommandZoneEntries = Array.AsReadOnly(project.CommandZone.ToArray()),
            MainboardEntries = mainboardEntries,
            Entries = entries,
            TotalCardCount = totalCardCount,
        };
    }

    private static List<DeckEntry> SelectEntries(ModularDeckProject project, ModularDeckSelection? selection,
        out ModularStrategyModule? strategy, out ModularManaSupportModule? manaSupport, out List<DeckEntry> mainboardEntries)
    {
        ArgumentNullException.ThrowIfNull(project);
        strategy = selection is null
            ? null
            : project.StrategyModules.FirstOrDefault(module => module.Id == selection.StrategyId);
        var selectedStrategy = strategy;
        manaSupport = selectedStrategy is null
            ? null
            : project.ManaSupportModules.FirstOrDefault(module => module.Id == selectedStrategy.ManaSupportModuleId);
        mainboardEntries = new List<DeckEntry>(project.CoreEntries.Count + (strategy?.MainboardEntries.Count ?? 0) + (manaSupport?.MainboardEntries.Count ?? 0));
        mainboardEntries.AddRange(project.CoreEntries);
        if (strategy is not null)
        {
            mainboardEntries.AddRange(strategy.MainboardEntries);
        }

        if (manaSupport is not null)
        {
            mainboardEntries.AddRange(manaSupport.MainboardEntries);
        }

        var entries = new List<DeckEntry>(project.CommandZone.Count + mainboardEntries.Count);
        entries.AddRange(project.CommandZone);
        entries.AddRange(mainboardEntries);
        return entries;
    }

    internal void AddLegalityDiagnostics(
        IReadOnlyList<DeckEntry> entries,
        IReadOnlyList<DeckEntry> commandZone,
        List<ModularDeckDiagnostic> diagnostics)
    {
        var factsByName = entries
            .GroupBy(entry => entry.NormalizedName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => _legalityCatalog?.GetFacts(group.Key), StringComparer.OrdinalIgnoreCase);
        AddDiagnostic(
            diagnostics,
            ModularDeckDiagnosticRule.UnverifiableCardFacts,
            DistinctNames(entries.Where(entry => factsByName[entry.NormalizedName]?.ColorIdentity is null)));

        AddDiagnostic(
            diagnostics,
            ModularDeckDiagnosticRule.BannedCard,
            DistinctNames(entries.Where(entry => factsByName[entry.NormalizedName]?.IsBanned == true)));

        AddDiagnostic(
            diagnostics,
            ModularDeckDiagnosticRule.Singleton,
            entries
                .Where(entry => !string.Equals(entry.Board, "commander", StringComparison.OrdinalIgnoreCase))
                .GroupBy(DedupeKey, StringComparer.Ordinal)
                .Where(group => group.Select(member => factsByName[member.NormalizedName]).FirstOrDefault(facts => facts is not null)
                    ?.ExceedsCopyLimit(group.Sum(entry => entry.Quantity)) == true)
                .Select(group => group.First().Name));

        var unknownCommanders = DistinctNames(commandZone.Where(entry => factsByName[entry.NormalizedName]?.ColorIdentity is null)).ToArray();
        if (unknownCommanders.Length > 0)
        {
            AddDiagnostic(
                diagnostics,
                ModularDeckDiagnosticRule.ColorIdentityUnchecked,
                unknownCommanders);
            return;
        }

        if (commandZone.Count == 0)
        {
            AddDiagnostic(diagnostics, ModularDeckDiagnosticRule.EmptyCommandZone, "command zone");
            return;
        }

        var commanderIdentity = commandZone
            .SelectMany(entry => factsByName[entry.NormalizedName]!.ColorIdentity)
            .ToHashSet(StringComparer.Ordinal);
        AddDiagnostic(
            diagnostics,
            ModularDeckDiagnosticRule.ColorIdentity,
            DistinctNames(entries
                .Where(entry => factsByName[entry.NormalizedName]?.ColorIdentity is not null)
                .Where(entry => CommanderIdentityCheck.IsWithinCommanderIdentity(factsByName[entry.NormalizedName]!.ColorIdentity, commanderIdentity) == CommanderIdentityCheckResult.Illegal)));
    }

    private static IEnumerable<string> DistinctNames(IEnumerable<DeckEntry> entries) =>
        entries.GroupBy(DedupeKey, StringComparer.Ordinal).Select(group => group.First().Name);

    // Why: D-04/IN-05 and review H1 (plan 03-04 Dedupe scope) require folding accents before punctuation,
    // from Name because NormalizedName has already lost decomposed marks to spaces.
    private static string DedupeKey(DeckEntry entry) =>
        CardNormalizer.Normalize(CommanderSearchKey.Normalize(entry.Name) ?? entry.Name);

    private static ModularDeckSwapPlan CreateSwapPlan(IReadOnlyList<DeckEntry> baseline, IReadOnlyList<DeckEntry> compiled)
    {
        var baselineByName = AggregateEntries(baseline);
        var compiledByName = AggregateEntries(compiled);
        var add = new List<ModularDeckSwapEntry>();
        var remove = new List<ModularDeckSwapEntry>();
        foreach (var key in baselineByName.Keys.Concat(compiledByName.Keys).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            baselineByName.TryGetValue(key, out var baselineEntry);
            compiledByName.TryGetValue(key, out var compiledEntry);
            var delta = (compiledEntry?.Quantity ?? 0) - (baselineEntry?.Quantity ?? 0);
            if (delta > 0 && compiledEntry is not null)
            {
                add.Add(CreateSwapEntry(compiledEntry, delta, ModularDeckSwapAction.Add));
            }
            else if (delta < 0 && baselineEntry is not null)
            {
                remove.Add(CreateSwapEntry(baselineEntry, -delta, ModularDeckSwapAction.Remove));
            }
        }

        var orderedAdd = OrderSwapEntries(add);
        var orderedRemove = OrderSwapEntries(remove);
        return new ModularDeckSwapPlan
        {
            ToAdd = orderedAdd,
            ToRemove = orderedRemove,
            ToReset = OrderSwapEntries(orderedAdd.Select(entry => entry with { Action = ModularDeckSwapAction.Remove }).Concat(orderedRemove.Select(entry => entry with { Action = ModularDeckSwapAction.Add }))),
        };
    }

    private static Dictionary<string, DeckEntry> AggregateEntries(IReadOnlyList<DeckEntry> entries) => entries
        .GroupBy(entry => entry.NormalizedName, StringComparer.OrdinalIgnoreCase)
        .ToDictionary(
            group => group.Key,
            group => group.First() with { Quantity = group.Sum(entry => entry.Quantity) },
            StringComparer.OrdinalIgnoreCase);

    private static ModularDeckSwapEntry CreateSwapEntry(DeckEntry entry, int quantity, ModularDeckSwapAction action) => new()
    {
        Action = action,
        Name = entry.Name,
        NormalizedName = entry.NormalizedName,
        Quantity = quantity,
    };

    private static bool IsStructuralRule(ModularDeckDiagnosticRule rule) => rule is
        ModularDeckDiagnosticRule.MissingSelection or
        ModularDeckDiagnosticRule.UnknownStrategy or
        ModularDeckDiagnosticRule.MissingLinkedManaSupport or
        ModularDeckDiagnosticRule.StrategyCount or
        ModularDeckDiagnosticRule.UnequalStrategySize or
        ModularDeckDiagnosticRule.Overlap or
        ModularDeckDiagnosticRule.CommandZoneMutation or
        ModularDeckDiagnosticRule.TotalCardCount;

    private static IReadOnlyList<ModularDeckSwapEntry> OrderSwapEntries(IEnumerable<ModularDeckSwapEntry> entries) => entries
        .OrderBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
        .ThenBy(entry => entry.Name, StringComparer.Ordinal)
        .ToArray()
        .AsReadOnly();

    private static void AddProjectDiagnostics(
        ModularDeckProject project,
        IReadOnlyList<DeckEntry> strategyEntries,
        IReadOnlyList<DeckEntry> manaSupportEntries,
        List<ModularDeckDiagnostic> diagnostics)
    {
        if (project.StrategyModules.Count is < 2 or > 4)
        {
            AddDiagnostic(diagnostics, ModularDeckDiagnosticRule.StrategyCount, project.StrategyModules.Select(module => module.Id));
        }

        if (project.StrategyModules.Select(module => module.MainboardEntries.Sum(entry => entry.Quantity)).Distinct().Skip(1).Any())
        {
            AddDiagnostic(diagnostics, ModularDeckDiagnosticRule.UnequalStrategySize, project.StrategyModules.Select(module => module.Id));
        }

        var missingManaSupportIds = project.StrategyModules
            .Where(strategy => !project.ManaSupportModules.Any(manaSupport => manaSupport.Id == strategy.ManaSupportModuleId))
            .Select(strategy => strategy.ManaSupportModuleId);
        AddDiagnostic(diagnostics, ModularDeckDiagnosticRule.MissingLinkedManaSupport, missingManaSupportIds);

        var configurableEntries = project.CoreEntries
            .Concat(strategyEntries)
            .Concat(manaSupportEntries)
            .ToArray();
        var sourceEntries = new[]
        {
            project.CoreEntries,
            strategyEntries,
            manaSupportEntries,
        };
        foreach (var overlap in sourceEntries
            .SelectMany(source => source.GroupBy(entry => entry.NormalizedName, StringComparer.OrdinalIgnoreCase).Select(group => group.First()))
            .GroupBy(entry => entry.NormalizedName, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1))
        {
            AddDiagnostic(diagnostics, ModularDeckDiagnosticRule.Overlap, overlap.Select(entry => entry.Name));
        }

        AddDiagnostic(
            diagnostics,
            ModularDeckDiagnosticRule.CommandZoneMutation,
            configurableEntries.Where(entry => string.Equals(entry.Board, "commander", StringComparison.OrdinalIgnoreCase)).Select(entry => entry.Name));
    }

    private static void AddDiagnostic(
        List<ModularDeckDiagnostic> diagnostics,
        ModularDeckDiagnosticRule rule,
        IEnumerable<string> affectedIdentifiers)
    {
        var orderedIdentifiers = affectedIdentifiers
            .OrderBy(identifier => identifier, StringComparer.OrdinalIgnoreCase)
            .ThenBy(identifier => identifier, StringComparer.Ordinal)
            .ToArray();
        if (orderedIdentifiers.Length > 0)
        {
            diagnostics.Add(new ModularDeckDiagnostic
            {
                Rule = rule,
                AffectedIdentifiers = Array.AsReadOnly(orderedIdentifiers),
            });
        }
    }

    private static void AddDiagnostic(List<ModularDeckDiagnostic> diagnostics, ModularDeckDiagnosticRule rule, params string[] affectedIdentifiers)
    {
        AddDiagnostic(diagnostics, rule, (IEnumerable<string>)affectedIdentifiers);
    }
}
