using DeckFlow.Core.Normalization;

namespace DeckFlow.Core.Manabase;

public static partial class CastabilitySimulator
{
    private sealed class HoldPaymentBudget
    {
        private const int MaxSearchNodes = 4096;
        private int _remaining;

        public bool Exhausted { get; private set; }

        public void Reset()
        {
            _remaining = MaxSearchNodes;
            Exhausted = false;
        }

        public bool TryVisit()
        {
            if (_remaining == 0)
            {
                Exhausted = true;
                return false;
            }

            _remaining--;
            return true;
        }
    }

    private sealed class AnswerHoldGoal
    {
        private readonly (int Bit, int Count)[] _commanderPips;
        private readonly (int Bit, int Count)[] _answerPips;
        private readonly (int Bit, int Count)[] _combinedPips;
        private readonly int _commanderCost;
        private readonly int _answerCost;
        private readonly List<(int Mask, int Amount)> _commanderSources = new(20);
        private readonly List<(int Mask, int Amount)> _heldSources = new(8);
        private readonly HoldPaymentBudget _budget = new();
        private readonly string _answerName;
        private readonly string? _answerIssue;
        private int _heldTrials;
        private int _answerMissingTrials;
        private int _insufficientManaTrials;
        private int _unsupportedPaymentTrials;
        private int _searchBudgetTrials;

        public GoalTrialOutcome LastOutcome { get; private set; }

        public AnswerHoldGoal(SpellRequirement answer, (int Bit, int Count)[] commanderPips, int commanderCost, bool colorlessSnow)
        {
            _commanderPips = commanderPips;
            _commanderCost = commanderCost;
            _answerName = answer.Name;
            _answerPips = PipArray(answer, colorlessSnow);
            _answerCost = Math.Max(answer.ManaValue, TotalPips(_answerPips));
            _combinedPips = [.. _commanderPips, .. _answerPips];
        }

        public AnswerHoldGoal(
            ManabaseDeck deck,
            string requestedName,
            List<LibraryCard> library,
            (int Bit, int Count)[] commanderPips,
            int commanderCost,
            bool colorlessSnow)
        {
            _commanderPips = commanderPips;
            _commanderCost = commanderCost;
            _answerPips = [];
            _combinedPips = [];
            string name = requestedName.Trim();
            SpellRequirement? answer = deck.Spells.FirstOrDefault(spell => spell.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (answer is null)
            {
                string normalized = CardNormalizer.Normalize(name);
                SpellRequirement[] matches = deck.Spells
                    .Where(spell => CardNormalizer.Normalize(spell.Name) == normalized)
                    .Take(2)
                    .ToArray();
                answer = matches.Length == 1 ? matches[0] : null;
            }

            _answerName = answer?.Name ?? name;
            if (answer is null || answer.IsCommander || answer.Kinds != SpellKinds.Instant || answer.Quantity <= 0
                || answer.HasUnscoredBoardScaledCost || answer.IsManaSource
                || deck.Sources.Any(source => source.Name.Equals(answer.Name, StringComparison.OrdinalIgnoreCase))
                || deck.OneShots.Any(ritual => ritual.Name.Equals(answer.Name, StringComparison.OrdinalIgnoreCase))
                || (!answer.IsCostOverridden && deck.UnsupportedInteractions.Any(card =>
                    card.Name.Equals(answer.Name, StringComparison.OrdinalIgnoreCase))))
            {
                _answerIssue = "The named answer must resolve to a supported fixed-cost instant in the library.";
                return;
            }

            _answerPips = PipArray(answer, colorlessSnow);
            _answerCost = Math.Max(answer.ManaValue, TotalPips(_answerPips));
            _combinedPips = [.. _commanderPips, .. _answerPips];
            if (!TagAnswerCopies(library, answer))
            {
                _answerIssue = "The modeled library could not identify every physical answer copy.";
            }
        }

        private static bool TagAnswerCopies(List<LibraryCard> library, SpellRequirement answer)
        {
            int copies = answer.Quantity;
            for (int i = 0; i < library.Count && copies > 0; i++)
            {
                LibraryCard card = library[i];
                if (card.Kind == CardKind.Filler && card.PlanName == answer.Name)
                {
                    library[i] = card with { IsHeldAnswer = true };
                    copies--;
                }
            }

            // The unnamed filler slots already include the remaining copies. Keep their indices and
            // every shuffle/keep trait unchanged so this opt-in cannot change the commander trials.
            for (int i = library.Count - 1; i >= 0 && copies > 0; i--)
            {
                LibraryCard card = library[i];
                if (card.Kind == CardKind.Filler && card.PlanName is null && card.Creature is null)
                {
                    library[i] = card with { IsHeldAnswer = true };
                    copies--;
                }
            }

            return copies == 0;
        }

        public void ObserveFirstCast(
            IReadOnlyList<LibraryCard> library,
            List<int> hand,
            List<PlayedLand> lands,
            List<PlayedRamp> ramp,
            int currentTurn)
        {
            LastOutcome = GoalTrialOutcome.Failed;
            if (_answerIssue is not null)
            {
                LastOutcome = GoalTrialOutcome.Unscored;
                _unsupportedPaymentTrials++;
                return;
            }

            if (!hand.Any(index => library[index].IsHeldAnswer))
            {
                _answerMissingTrials++;
                return;
            }

            _commanderSources.Clear();
            bool hasUnsupportedSources = false;
            foreach (PlayedLand land in lands)
            {
                if (land.OnlineTurn <= currentTurn)
                {
                    hasUnsupportedSources |= AddSupportedSource(land.Mask, land.Amount, land.IsUnsupportedForAnswerHold);
                }
            }

            foreach (PlayedRamp source in ramp)
            {
                if (source.OnlineTurn <= currentTurn)
                {
                    hasUnsupportedSources |= AddSupportedSource(source.Mask, source.Amount, source.IsUnsupportedForAnswerHold);
                }
            }

            // Ritual bursts add net mana to the base view. That representation cannot certify a
            // payment trace or carry any floating mana into the answer's later priority window.
            _budget.Reset();
            if (!ColorsCoverable(_commanderSources, _commanderPips, _commanderCost, _budget))
            {
                LastOutcome = GoalTrialOutcome.Unscored;
                if (_budget.Exhausted)
                {
                    _searchBudgetTrials++;
                }
                else
                {
                    _unsupportedPaymentTrials++;
                }

                return;
            }

            int total = TotalMana(_commanderSources);
            if ((long)_commanderCost + _answerCost > total)
            {
                CountNoWitness(hasUnsupportedSources);
                return;
            }

            bool held;
            if (_commanderSources.All(source => source.Amount <= 1))
            {
                // Each unit is a separate activation, so joint matching also proves separation.
                held = ColorsCoverable(_commanderSources, _combinedPips, _commanderCost + _answerCost, _budget);
            }
            else
            {
                _commanderSources.Sort();
                _heldSources.Clear();
                held = SeekHeldSources(start: 0, total, heldMana: 0);
            }

            if (held)
            {
                LastOutcome = GoalTrialOutcome.Succeeded;
                _heldTrials++;
            }
            else if (_budget.Exhausted)
            {
                LastOutcome = GoalTrialOutcome.Unscored;
                _searchBudgetTrials++;
            }
            else
            {
                CountNoWitness(hasUnsupportedSources);
            }
        }

        // True means the board contains an online source we cannot use in a proof.
        private bool AddSupportedSource(int mask, int amount, bool unsupported)
        {
            if (!unsupported)
            {
                _commanderSources.Add((mask, amount));
            }

            return unsupported;
        }

        private void CountNoWitness(bool hasUnsupportedSources)
        {
            if (hasUnsupportedSources)
            {
                LastOutcome = GoalTrialOutcome.Unscored;
                _unsupportedPaymentTrials++;
            }
            else
            {
                _insufficientManaTrials++;
            }
        }

        private bool SeekHeldSources(int start, int commanderMana, int heldMana)
        {
            if (!_budget.TryVisit())
            {
                return false;
            }

            if (heldMana >= _answerCost && ColorsCoverable(_heldSources, _answerPips, _answerCost, _budget))
            {
                // Holding more sources cannot improve the commander's payment.
                return ColorsCoverable(_commanderSources, _commanderPips, _commanderCost, _budget);
            }

            // Every source in a minimal answer allocation must contribute at least one of its mana units.
            if (_heldSources.Count >= _answerCost)
            {
                return false;
            }

            for (int i = start; i < _commanderSources.Count && !_budget.Exhausted; i++)
            {
                (int Mask, int Amount) source = _commanderSources[i];
                if (source.Amount == 0 || commanderMana - source.Amount < _commanderCost
                    || (i > start && source == _commanderSources[i - 1]))
                {
                    continue;
                }

                _heldSources.Add(source);
                _commanderSources[i] = default;
                bool held = SeekHeldSources(i + 1, commanderMana - source.Amount, heldMana + source.Amount);
                _commanderSources[i] = source;
                _heldSources.RemoveAt(_heldSources.Count - 1);
                if (held)
                {
                    return true;
                }
            }

            return false;
        }

        public CommanderAnswerHoldResult BuildResult(int trials, int castTrials)
            => new(_answerName, trials, trials - castTrials, _heldTrials, _answerMissingTrials, _insufficientManaTrials,
                _unsupportedPaymentTrials, _searchBudgetTrials, _answerIssue ?? (_unsupportedPaymentTrials > 0
                    ? "Some payments depend on temporary mana or on a source whose activation cannot be verified."
                    : null));
    }
}
