namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPlayer
{
    // Search eligibility belongs to the controller of each opposing permanent at search time.
    // A simple shuffle, or looking at cards to plan a move, never opens this event.
    internal OpponentReactions? CaptureLibrarySearch() =>
        CaptureRivalReactions(GoldfishRuleEvent.OpponentSearchesLibrary);

    private OpponentReactions? CaptureRivalReactions(GoldfishRuleEvent when)
    {
        OpponentReactions? pending = null;
        if (Driver is TableGame.Seat self)
        {
            foreach (var rival in self.Game.Seats)
            {
                if (rival == self || rival.Loss is not null)
                {
                    continue;
                }
                var models = rival.Player._models;
                bool listens = when switch
                {
                    GoldfishRuleEvent.OpponentSearchesLibrary => models.HasRivalSearchRules,
                    GoldfishRuleEvent.OpponentDrawStep => models.HasRivalDrawStepRules,
                    GoldfishRuleEvent.OpponentDrawsSecondCard => models.HasRivalSecondDrawRules,
                    _ => false,
                };
                if (listens)
                {
                    pending = rival.Player.CaptureOpponentRules(when, pending);
                }
            }
        }
        return pending;
    }

    private OpponentReactions? CaptureOpponentRules(GoldfishRuleEvent when, OpponentReactions? pending)
    {
        if (_triggers is null || Driver.Finished)
        {
            return pending;
        }

        foreach (var source in Board)
        {
            if (source.Land || source.Removed || source.Card.Rules.Count == 0)
            {
                continue;
            }

            foreach (var rule in source.Card.Rules)
            {
                if (rule.When != when || source.Charge < rule.MinimumCharge)
                {
                    continue;
                }
                if (Driver is TableGame.Seat { Game.StackPilot: { } pilot })
                {
                    pilot.CaptureAbility(this, source, rule);
                    continue;
                }
                if (!_triggers.TryReserveImmediateReaction())
                {
                    return pending;
                }
                (pending ??= new()).Add(this, source, rule);
            }
        }
        return pending;
    }

    /// <summary>Holds a bounded snapshot while a search or draw changes the battlefield.</summary>
    internal sealed class OpponentReactions
    {
        private readonly List<(GoldfishPlayer Owner, Permanent Source, GoldfishCardRule Rule)> _pending = [];

        internal void Add(GoldfishPlayer owner, Permanent source, GoldfishCardRule rule) =>
            _pending.Add((owner, source, rule));

        internal void Resolve(GoldfishPlayer? onlyOwner = null)
        {
            foreach (var (owner, source, rule) in _pending)
            {
                if ((onlyOwner is not null && owner != onlyOwner) || owner.Driver.Finished)
                {
                    continue;
                }
                using var scope = rule.Actions.Count > 1 ? owner._triggers!.DeferUntilRuleCompletes() : default;
                foreach (var action in rule.Actions)
                {
                    if (owner.Driver.Finished)
                    {
                        break;
                    }
                    owner.ResolveRuleAction(source, action, 1);
                }
            }
        }
    }
}
