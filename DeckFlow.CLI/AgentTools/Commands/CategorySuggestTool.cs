using System.CommandLine;
using DeckFlow.CLI.AgentTools.Dto;
using DeckFlow.Web.Models;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.Categories;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.CLI.AgentTools.Commands;

/// <summary>Exposes category suggestions and the shared Web ranking to agents.</summary>
internal static class CategorySuggestTool
{
    /// <summary>Creates the category-suggest command.</summary>
    public static Command Create(AgentToolCommandContext context)
    {
        var command = new Command("category-suggest", "Suggest categories for a card.");
        var card = new Option<string>("--card", "Card name.") { IsRequired = true };
        var mode = new Option<string>("--mode", () => "all", "Suggestion sources: cached, reference, tagger, or all.")
            .FromAmong("cached", "reference", "tagger", "all");
        var referenceDeck = new Option<string?>("--reference-deck", "Reference mode only: public deck URL, text file, or '-' for stdin.");
        command.AddOption(card);
        command.AddOption(mode);
        command.AddOption(referenceDeck);
        AgentToolCommands.Configure(command, context, async (parsed, services, cancellationToken) =>
        {
            var selectedMode = parsed.GetValueForOption(mode) switch
            {
                "cached" => CategorySuggestionMode.CachedData,
                "reference" => CategorySuggestionMode.ReferenceDeck,
                "tagger" => CategorySuggestionMode.ScryfallTagger,
                _ => CategorySuggestionMode.All,
            };
            var deckValue = parsed.GetValueForOption(referenceDeck);
            if (selectedMode == CategorySuggestionMode.ReferenceDeck && string.IsNullOrWhiteSpace(deckValue))
            {
                throw new AgentToolInputException("Mode reference requires --reference-deck.");
            }

            if (selectedMode != CategorySuggestionMode.ReferenceDeck && deckValue is not null)
            {
                throw new AgentToolInputException("--reference-deck is only valid with --mode reference.");
            }

            var request = new CategorySuggestionRequest
            {
                CardName = parsed.GetValueForOption(card)!,
                Mode = selectedMode,
            };
            if (selectedMode == CategorySuggestionMode.ReferenceDeck)
            {
                var deck = AgentDeckInput.Parse(deckValue!, context.Stdin);
                request.ArchidektInputSource = deck.Source;
                request.ArchidektUrl = deck.Url;
                request.ArchidektText = deck.Text;
            }

            var result = await services.GetRequiredService<ICategorySuggestionService>()
                .SuggestAsync(request, cancellationToken).ConfigureAwait(false);
            return Map(result);
        });
        return command;
    }

    internal static AgentToolOutcome Map(CategorySuggestionResult result)
    {
        var presentation = CategorySuggestionPresentation.Build(result);
        return new AgentToolOutcome(new CategorySuggestData(
            result.CardName, result.ExactCategories.ToArray(), result.InferredCategories.ToArray(),
            result.EdhrecCategories.ToArray(), result.TaggerCategories.ToArray(), result.CategoryDeckCounts,
            CardDeckTotalsData.From(result.CardDeckTotals), result.UsedSources.ToArray(), result.NothingFound,
            presentation.RankedRows.Select(row => new CategoryWeightRowData(
                row.Category, row.DeckCount, row.Percent, row.SourceCount, row.SourceTotal)).ToArray(),
            presentation.MergedCategoriesText, presentation.NoSuggestionsMessage), null, [], null);
    }
}
