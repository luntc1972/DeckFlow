using System.CommandLine;
using DeckFlow.CLI.AgentTools.Dto;
using DeckFlow.Web.Services.Discovery;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.CLI.AgentTools.Commands;

/// <summary>Discovers legal cards for a commander or deck using the shared Web service.</summary>
internal static class DiscoverTool
{
    /// <summary>Creates the discover command.</summary>
    public static Command Create(AgentToolCommandContext context)
    {
        var command = new Command("discover", "Find ranked, legal card candidates for a deck role.");
        var commander = new Option<string[]>("--commander", "Commander name; repeat for a second commander.");
        var deck = AgentToolOptions.Deck();
        deck.IsRequired = false;
        var role = new Option<string>("--role", $"Required role: {string.Join(", ", DiscoveryRoles.All)}.") { IsRequired = true };
        var minManaValue = new Option<double?>("--min-mana-value", "Inclusive minimum mana value.");
        var maxManaValue = new Option<double?>("--max-mana-value", "Inclusive maximum mana value.");
        var type = new Option<string?>("--type", "Card type filter.");
        var oracleText = new Option<string?>("--oracle-text", "Oracle text search phrase.");
        var exclude = new Option<string[]>("--exclude", "Card name to exclude; repeat for multiple cards.");
        var playExperience = new Option<string?>("--play-experience", "Desired play experience: casual, focused, or cedh.")
            .FromAmong("casual", "focused", "cedh");
        var limit = new Option<int>("--limit", () => DiscoveryLimits.DefaultLimit, $"Maximum candidates (1-{DiscoveryLimits.MaxLimit}).");
        command.AddOption(commander);
        command.AddOption(deck);
        command.AddOption(role);
        command.AddOption(minManaValue);
        command.AddOption(maxManaValue);
        command.AddOption(type);
        command.AddOption(oracleText);
        command.AddOption(exclude);
        command.AddOption(playExperience);
        command.AddOption(limit);
        AgentToolCommands.Configure(command, context, async (parsed, services, cancellationToken) =>
        {
            var commanders = parsed.GetValueForOption(commander) ?? [];
            var deckValue = parsed.GetValueForOption(deck);
            if (commanders.Length == 0 && deckValue is null)
            {
                throw new AgentToolInputException("Specify commander names or a deck source.");
            }

            if (commanders.Length > 0 && deckValue is not null)
            {
                throw new AgentToolInputException("Specify either commander names or a deck source, not both.");
            }

            if (commanders.Length > DiscoveryLimits.MaxCommanders)
            {
                throw new AgentToolInputException($"Specify at most {DiscoveryLimits.MaxCommanders} commanders.");
            }

            var roleKey = parsed.GetValueForOption(role)!;
            if (!DiscoveryRoles.All.Contains(roleKey, StringComparer.Ordinal))
            {
                throw new AgentToolInputException($"Unknown discovery role: {roleKey}.");
            }

            var input = deckValue is null ? null : AgentDeckInput.Parse(deckValue, context.Stdin);
            var request = new CardDiscoveryRequest
            {
                CommanderNames = commanders,
                DeckSource = input is null ? null : input.Url.Length > 0 ? input.Url : input.Text,
                RoleKey = roleKey,
                MinManaValue = parsed.GetValueForOption(minManaValue),
                MaxManaValue = parsed.GetValueForOption(maxManaValue),
                TypeLine = parsed.GetValueForOption(type),
                OracleText = parsed.GetValueForOption(oracleText),
                Exclude = parsed.GetValueForOption(exclude) ?? [],
                PlayExperience = parsed.GetValueForOption(playExperience),
                Limit = parsed.GetValueForOption(limit),
            };
            CardDiscoveryResult result;
            try
            {
                result = await services.GetRequiredService<ICardDiscoveryService>()
                    .DiscoverAsync(request, cancellationToken).ConfigureAwait(false);
            }
            catch (CardDiscoveryInputException exception)
            {
                throw new AgentToolInputException(exception.Message);
            }
            catch (DiscoverySearchException exception)
            {
                string detail = exception.StatusCode is not null
                    ? $"HTTP {(int)exception.StatusCode.Value}"
                    : exception.InnerException?.Message ?? exception.Message;
                return new AgentToolOutcome(null, null, [], $"Scryfall search failed: {detail}");
            }

            var candidates = result.Candidates.Select(candidate => new DiscoveryCandidateData(
                candidate.Name, candidate.OracleId, candidate.ScryfallId, candidate.ManaValue, candidate.TypeLine,
                candidate.OracleText, candidate.ColorIdentity, candidate.CommanderLegality, candidate.Roles,
                candidate.Evidence, candidate.CommanderObservationCount, candidate.MaxCategoryDeckCount,
                candidate.CommanderCategories)).ToArray();
            var data = new DiscoverData(result.CommanderNames, result.ColorIdentity, result.RoleKey, result.ScryfallQuery,
                candidates, result.ScannedCount, result.ExcludedCounts, result.SearchTruncated);
            return new AgentToolOutcome(data, null, result.Warnings, null);
        });
        return command;
    }
}
