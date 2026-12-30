namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPlayer
{
    private bool QueueCreatureEntryRules(Permanent entering)
    {
        bool queued = false;
        if (Driver is TableGame.Seat self)
        {
            if (!self.Game.HasCreatureEntryRules || Driver.Finished)
            {
                return false;
            }

            foreach (var seat in self.Game.Seats)
            {
                queued |= seat.Player.QueueEntryListeners(entering, opponent: seat != self);
            }
        }
        else
        {
            queued = QueueEntryListeners(entering, opponent: false);
        }

        return queued;
    }

    private bool QueueEntryListeners(Permanent entering, bool opponent)
    {
        if (!_models.HasCreatureEntryRules || _triggers is not { HasRoom: true } || Driver.Finished)
        {
            return false;
        }

        // The additional trigger belongs to the listener's controller, even for an opposing entry.
        bool doubled = DoublesEntryTrigger(entering);
        bool queued = false;
        foreach (var source in Board)
        {
            if (source == entering || source.Removed || source.Land)
            {
                continue;
            }

            var rules = source.Card.Rules;
            for (int index = 0; index < rules.Count; index++)
            {
                var rule = rules[index];
                if (rule.When != GoldfishRuleEvent.OtherCreatureEnters || source.Charge < rule.MinimumCharge
                    || (rule.Controller != "any" && rule.Controller != (opponent ? "opponent" : "you")))
                {
                    continue;
                }

                if (rule.Actions[0].Choice == "decline")
                {
                    continue;
                }

                _triggers.EnqueueEntryRule(this, source, index);
                queued = true;
                if (doubled)
                {
                    _triggers.EnqueueEntryRule(this, source, index);
                }
            }
        }

        return queued;
    }
}
