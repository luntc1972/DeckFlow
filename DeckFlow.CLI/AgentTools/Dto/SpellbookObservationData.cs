using DeckFlow.Core.Integration;
using DeckFlow.Core.Models;
using DeckFlow.Web.Services;

namespace DeckFlow.CLI.AgentTools.Dto;

internal sealed record SpellbookObservationData(IReadOnlyList<DeckEntry> Entries, CommanderSpellbookResult Combos);
