using System.Text.RegularExpressions;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;
using Seat = DeckFlow.Core.Goldfish.TableGame.Seat;

namespace DeckFlow.Core.Goldfish;

/// <summary>Reads supported removal wording and applies eligible removal targets in table games.</summary>
internal static class TableRemoval
{
    private const string ExileWithLifeGain = "Exile target creature. Its controller gains life equal to its power.";

    private const string PlayerBounce = "Return all nonland permanents target player controls to their owner's hand";
    private const string RiftOracle = "Return target nonland permanent you don't control to its owner's hand.\nOverload {6}{U}";
    private static readonly Cost RiftOverload = new() { Generic = 6, Symbols = [new Symbol(ManaColor.Blue)] };

    private static readonly Regex Targeting = Pattern(
        @"^(destroy|exile) (?:up to one )?target (.+?)(?: you don't control| an opponent controls)?$");
    private static readonly Regex Sweep = Pattern(@"^(destroy|exile) all (.+)$");
    private static readonly Regex Damage = Pattern(@"^(.+) deals ([0-9]+) damage to each creature$");
    private static readonly Regex Shrink = Pattern(@"^all creatures get -([0-9]+)/-\1 until end of turn$");
    private static readonly Regex RemovalWords = Pattern(@"\b(?:target|destroy|exile|choose)\b");
    private static readonly Regex UnsupportedRemoval = Pattern(
        @"\b(?:destroy|exile) (?:up to [a-z0-9]+ )?(?:target|all)\b|\bdamage to each creature\b|^all creatures get -");
    private static readonly Regex Rider = Pattern(
        @"^(?:(?:its controller|that creature's controller) .+|that player may search .+"
        + @"|(?:it|they) can't be regenerated|this spell can't be countered)$");
    private static readonly Regex CostLine = Pattern(
        @"^(?:(?:overload|kicker|flashback|cleave)(?:\s+|\s*—\s*)"
        + @"(?:(?:\{[^{}]+\})+|pay [0-9]+ life|(?:discard|sacrifice|return|reveal|tap) [^,.!?]+)"
        + @"|this spell costs [^.]+ less(?: [^.]+)?)\.?$");
    private static readonly Regex TargetSeparator = Pattern(@", *(?:or )?| or ");
    private static readonly Regex SweepSeparator = Pattern(@", *(?:(?:and|or) )?| (?:and|or) ");
    private static readonly char[] SentenceEndings = ['.', '!', '?'];

    /// <summary>Fallback behavior for the supported modal removal spells.</summary>
    internal enum Modal { None, Hold, GainFour, DrawTwo }

    internal enum Kind { None, Unsupported, Targeted, Sweep, PlayerBounce, OpponentsBounce }

    /// <summary>Checks whether the table simulator supports the card's removal effect.</summary>
    internal static bool SupportsInteraction(GoldfishCard card) =>
        card.TableInteraction.IsSupported || TableChosenSweep.IsSpecial(card);

    [Flags]
    internal enum Victims { None = 0, Creature = 1, Artifact = 2, Enchantment = 4, Planeswalker = 8, Land = 16, Nonland = 32, Any = 64 }

    /// <summary>Describes the legal victims and resolution mode for a modeled removal spell.</summary>
    internal readonly record struct Interaction(
        Kind Kind, Victims Types = Victims.None, bool Exile = false, bool Nonartifact = false, int? ToughnessLimit = null,
        bool ControllerGainsLifeEqualToPower = false, bool ReducesToughness = false,
        bool Bounces = false, Cost? OverloadCost = null, string? Rider = null, Modal Fallback = Modal.None,
        bool? Dragons = null)
    {
        internal bool IsSupported => Kind is TableRemoval.Kind.Targeted or TableRemoval.Kind.Sweep or TableRemoval.Kind.PlayerBounce;

        /// <summary>Checks the permanent's types and protections against the removal's requirements.</summary>
        internal bool Matches(Seat owner, Permanent permanent, Seat? caster = null, GoldfishEffects.BoardStats? stats = null)
        {
            if (Kind == TableRemoval.Kind.Targeted && caster != owner && TableProtection.IsActive(owner.Player, permanent))
            {
                return false;
            }

            if (Fallback != Modal.None && TableProtection.IsIndestructible(owner.Player, permanent))
            {
                return false;
            }

            if (Kind == TableRemoval.Kind.Sweep && !Exile && !ReducesToughness && TableProtection.IsIndestructible(owner.Player, permanent)
                && (!permanent.Creature || (stats?.Toughness(permanent) ?? GoldfishEffects.Toughness(owner.Player, permanent)) > 0))
            {
                return false;
            }

            bool artifact = permanent.Card.Types.HasFlag(CardType.Artifact);
            return (!Nonartifact || !artifact)
                && (Dragons is not bool dragons || GoldfishWinota.IsCreatureType(permanent.Card, "Dragon") == dragons)
                && (Types.HasFlag(Victims.Any)
                    || (Types.HasFlag(Victims.Nonland) && !permanent.Land)
                    || (Types.HasFlag(Victims.Creature) && permanent.Creature)
                    || (Types.HasFlag(Victims.Artifact) && artifact)
                    || (Types.HasFlag(Victims.Enchantment) && permanent.Card.Types.HasFlag(CardType.Enchantment))
                    || (Types.HasFlag(Victims.Planeswalker) && permanent.Card.IsPlaneswalker)
                    || (Types.HasFlag(Victims.Land) && permanent.Land))
                && (ToughnessLimit is not int limit || (Fallback == Modal.DrawTwo && artifact) || (stats?.Toughness(permanent) ?? GoldfishEffects.Toughness(owner.Player, permanent)) <= limit);
        }
    }

    /// <summary>Builds a culture-invariant regex for the supported removal wording.</summary>
    private static Regex Pattern(string pattern) => new(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Holds the selected seat or permanent and the removal mode that will resolve against it.</summary>
    internal readonly record struct Target(Seat? Controller, Permanent? Permanent, Interaction Removal, Seat? Caster = null)
    {
        /// <summary>Rechecks the chosen objects and applies their supported destruction, exile, or bounce effect.</summary>
        internal void Resolve()
        {
            if (Removal.Kind == Kind.OpponentsBounce && Caster is { Loss: null } overloadCaster)
            {
                overloadCaster.ReturnOpposingNonlands();
                return;
            }

            if (Removal.Kind == Kind.Sweep && Caster is { Loss: null } sweeper && !sweeper.Game.Finished)
            {
                sweeper.Sweep(Removal);
                return;
            }

            if (Controller is not { Loss: null } controller)
            {
                return;
            }

            GoldfishPlayer player = controller.Player;
            if (Removal.Kind == Kind.PlayerBounce && Caster is { } caster)
            {
                Permanent[] returned = player.Board.Where(permanent => !permanent.Land).ToArray();
                foreach (Permanent permanentToReturn in returned)
                {
                    player.ReturnToHand(permanentToReturn);
                }

                caster.SweepersCast++;
                if (returned.Length > 0)
                {
                    controller.SweepersSuffered++;
                }

                return;
            }

            if (Permanent is not { Removed: false } permanent)
            {
                return;
            }

            if (Removal.Fallback != Modal.None && !Removal.Matches(controller, permanent, Caster))
            {
                return;
            }

            bool protectedPermanent = TableProtection.IsActive(player, permanent);
            if (Removal.Kind == Kind.Targeted && Caster != controller && protectedPermanent)
            {
                return;
            }

            if (Removal.Rider == "Chaos Warp")
            {
                TableGame.WarpPermanent(player, permanent);
                return;
            }

            if (Removal.Rider == "Slip Out the Back")
            {
                controller.Game.SlipCreature(controller, permanent, Caster);
                return;
            }

            if (Removal.Bounces)
            {
                if (Caster != controller)
                {
                    player.ReturnToHand(permanent);
                    if (Removal.Rider == "Serum Snare" && permanent.Card.ManaValue <= 3)
                    {
                        Caster?.Player.Proliferate();
                    }
                }

                return;
            }

            if (!Removal.Exile)
            {
                if (!TableProtection.IsIndestructible(player, permanent))
                {
                    player.Remove(permanent);
                }
                if (Removal.Rider == "Rapid Hybridization")
                {
                    GoldfishEffects.CreateToken(player, 3, subtypes: ["Frog", "Lizard"], toughness: 3, colors: ManaColor.Green);
                }
                return;
            }

            int life = 0;
            if (Removal.ControllerGainsLifeEqualToPower)
            {
                if (!permanent.Creature || !player.Board.Contains(permanent))
                {
                    return;
                }

                life = GoldfishEffects.Power(player, permanent);
            }

            player.RemoveFromBoard(permanent);
            player.GainLife(life);
        }
    }

    /// <summary>Recognizes exile wording with life gain based on the removed creature's power.</summary>
    internal static bool IsExileWithLifeGain(string line) =>
        line.Equals(ExileWithLifeGain, StringComparison.OrdinalIgnoreCase);

    /// <summary>Recognizes supported bounce wording that selects a player or that player's whole board.</summary>
    internal static bool IsPlayerBounce(string text) =>
        text.Trim().TrimEnd('.').Replace('’', '\'').Equals(PlayerBounce, StringComparison.OrdinalIgnoreCase);

    /// <summary>Reads the supported removal and fallback modes from their separate printed bullets.</summary>
    private static Interaction ReadModal(string text, string cardName)
    {
        if (cardName is not ("Light of Hope" or "Flame of Anor" or "Izzet Charm")
            || !text.TrimStart().StartsWith("Choose one", StringComparison.OrdinalIgnoreCase))
        {
            return default;
        }

        Victims victims = Victims.None;
        Modal fallback = Modal.Hold;
        int? damage = null;
        foreach (string part in text.Split('•').Skip(1))
        {
            string mode = part.Trim().TrimEnd('.');
            Interaction removal = ReadRemoval(mode, cardName);
            if (removal.Kind == Kind.Targeted)
            {
                victims |= removal.Types;
            }
            else if (mode.Equals("You gain 4 life", StringComparison.OrdinalIgnoreCase))
            {
                fallback = Modal.GainFour;
            }
            else if (mode.Equals("Target player draws two cards", StringComparison.OrdinalIgnoreCase))
            {
                fallback = Modal.DrawTwo;
            }
            else if (mode.Equals($"{cardName} deals 5 damage to target creature", StringComparison.OrdinalIgnoreCase)
                || mode.Equals($"{cardName} deals 2 damage to target creature", StringComparison.OrdinalIgnoreCase))
            {
                victims |= Victims.Creature;
                damage = cardName == "Flame of Anor" ? 5 : 2;
            }
        }

        return victims == Victims.None ? default
            : new(Kind.Targeted, victims, ToughnessLimit: damage, Fallback: fallback);
    }

    /// <summary>Builds a removal profile from the card's supported printed clauses and modes.</summary>
    internal static Interaction Profile(string text, bool spell, bool targeted, bool sweeper, string cardName, bool hasXCost)
    {
        if (spell && text.Trim().Replace('’', '\'').ReplaceLineEndings("\n").Equals(RiftOracle, StringComparison.OrdinalIgnoreCase))
        {
            return new(Kind.Targeted, Victims.Nonland, Bounces: true, OverloadCost: RiftOverload);
        }

        if (spell)
        {
            Interaction modal = ReadModal(text, cardName);
            if (modal.IsSupported)
            {
                return modal;
            }

            switch (cardName)
            {
                case "Chaos Warp" when text.Contains("shuffles it into", StringComparison.OrdinalIgnoreCase):
                    return new(Kind.Targeted, Victims.Any, Rider: cardName);
                case "Rapid Hybridization" when text.Contains("Frog Lizard", StringComparison.OrdinalIgnoreCase):
                case "Slip Out the Back" when text.Contains("phases out", StringComparison.OrdinalIgnoreCase):
                    return new(Kind.Targeted, Victims.Creature, Rider: cardName);
                case "Serum Snare" when text.Contains("proliferate", StringComparison.OrdinalIgnoreCase):
                    return new(Kind.Targeted, Victims.Nonland, Bounces: true, Rider: cardName);
                case "Untimely Malfunction" when text.Contains("Destroy target artifact", StringComparison.OrdinalIgnoreCase):
                    return new(Kind.Targeted, Victims.Artifact);
                case "Aetherize":
                    return new(Kind.Unsupported);
            }
        }

        if (spell && IsPlayerBounce(text))
        {
            return new(Kind.PlayerBounce, Victims.Nonland);
        }

        if (!spell || (!targeted && !sweeper && !UnsupportedRemoval.IsMatch(text)))
        {
            return default;
        }

        Interaction removal = default;
        bool unread = false;
        foreach (string line in text.Replace('’', '\'').Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (CostLine.IsMatch(line) && !RemovalWords.IsMatch(line))
            {
                continue;
            }

            foreach (string part in line.Split(SentenceEndings, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                Interaction candidate = ReadRemoval(part, cardName);
                if (candidate.Kind != Kind.None)
                {
                    unread |= removal.Kind != Kind.None;
                    removal = candidate with { ControllerGainsLifeEqualToPower = IsExileWithLifeGain(line) };
                }
                else if (RemovalWords.IsMatch(part) || (!Rider.IsMatch(part) && !ReadsEffect(part, cardName, hasXCost)))
                {
                    unread = true;
                }
            }
        }

        if (removal.Kind != Kind.None && !unread)
        {
            return removal;
        }

        return new(Kind.Unsupported);
    }

    /// <summary>Parses a removal clause into its target requirements and battlefield effect.</summary>
    private static Interaction ReadRemoval(string sentence, string cardName)
    {
        Match match = Targeting.Match(sentence);
        if (match.Success)
        {
            string description = match.Groups[2].Value.ToLowerInvariant();
            bool nonartifact = description == "nonartifact creature";
            Victims types = description switch
            {
                "permanent" => Victims.Any,
                "nonland permanent" => Victims.Nonland,
                "nonartifact creature" => Victims.Creature,
                _ => ReadTypes(description, plural: false),
            };
            if (types != Victims.None)
            {
                return new(Kind.Targeted, types, IsExile(match), nonartifact);
            }
        }

        match = Sweep.Match(sentence);
        if (match.Success)
        {
            string description = match.Groups[2].Value.ToLowerInvariant();
            bool exile = IsExile(match);
            Victims types = description == "nonland permanents" ? Victims.Nonland : ReadTypes(description, plural: true);
            if (types != Victims.None && (!exile || types == Victims.Creature))
            {
                return new(Kind.Sweep, types, exile);
            }
        }

        match = Shrink.Match(sentence);
        if (match.Success && int.TryParse(match.Groups[1].Value, out int shrink))
        {
            return new(Kind.Sweep, Victims.Creature, ToughnessLimit: shrink, ReducesToughness: true);
        }

        match = Damage.Match(sentence);
        if (match.Success && (match.Groups[1].Value.Equals(cardName, StringComparison.OrdinalIgnoreCase)
            || match.Groups[1].Value.Equals("this spell", StringComparison.OrdinalIgnoreCase))
            && int.TryParse(match.Groups[2].Value, out int damage))
        {
            return new(Kind.Sweep, Victims.Creature, ToughnessLimit: damage);
        }

        return default;
    }

    /// <summary>Translates printed victim types into the table's supported target filters.</summary>
    private static Victims ReadTypes(string description, bool plural)
    {
        Victims types = Victims.None;
        Regex separator = plural ? SweepSeparator : TargetSeparator;
        foreach (string part in separator.Split(description))
        {
            if (plural && !part.EndsWith('s'))
            {
                return Victims.None;
            }

            string type = plural ? part[..^1] : part;
            Victims flag = type switch
            {
                "creature" => Victims.Creature,
                "artifact" => Victims.Artifact,
                "enchantment" => Victims.Enchantment,
                "planeswalker" => Victims.Planeswalker,
                "land" => Victims.Land,
                _ => Victims.None,
            };
            if (flag == Victims.None || (types & flag) != 0)
            {
                return Victims.None;
            }

            types |= flag;
        }

        return types;
    }

    /// <summary>Identifies whether the clause moves the affected permanent to exile.</summary>
    private static bool IsExile(Match match) => match.Groups[1].Value.Equals("exile", StringComparison.OrdinalIgnoreCase);

    /// <summary>Checks whether the removal reader accounts for the supplied Oracle clause.</summary>
    private static bool ReadsEffect(string sentence, string cardName, bool hasXCost)
    {
        GoldfishOracle.Effects([(Trigger.Resolution, sentence, 0, 0, false)], cardName, hasXCost, out _, out var reads);
        if (!reads.TryGetValue(0, out var spans) || spans[0].Start != 0 || spans[^1].End != sentence.Length)
        {
            return false;
        }

        for (int i = 1; i < spans.Count; i++)
        {
            int previousEnd = spans[i - 1].End;
            Match separator = GoldfishOracle.ActionBoundary.Match(sentence, previousEnd);
            if (!separator.Success || separator.Index != previousEnd || separator.Index + separator.Length != spans[i].Start)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Selects a suitable legal permanent for the caster's supported removal.</summary>
    internal static Target Find(TableGame game, Seat caster, GoldfishCard spell)
    {
        if (spell.TableInteraction.Kind is not (Kind.Targeted or Kind.PlayerBounce))
        {
            return default;
        }

        Target best = default;
        int bestThreat = int.MinValue;
        int start = Array.IndexOf(game.Order, caster.Position);
        for (int offset = 1; offset < TableSimulator.SeatCount; offset++)
        {
            Seat opponent = game.SeatAtOffset(start, offset);
            if (opponent.Loss is not null)
            {
                continue;
            }

            int threat = TableGame.Threat(opponent);
            if (threat <= bestThreat)
            {
                continue;
            }

            if (spell.TableInteraction.Kind == Kind.PlayerBounce)
            {
                if (opponent.Player.Board.Exists(permanent => !permanent.Land))
                {
                    best = new(opponent, null, spell.TableInteraction, caster);
                    bestThreat = threat;
                }

                continue;
            }

            Permanent? target = null;
            int bestTargetThreat = int.MinValue;
            var stats = new GoldfishEffects.BoardStats(opponent.Player);
            foreach (Permanent permanent in opponent.Player.Board)
            {
                if (!spell.TableInteraction.Matches(opponent, permanent, caster, stats))
                {
                    continue;
                }

                int targetThreat = GoldfishPolicy.Threat(permanent.Card);
                if (permanent.Creature)
                {
                    targetThreat += 3 * (stats.Power(permanent) - permanent.Card.Power);
                }
                if (opponent.Player.IsCommander(permanent.Id))
                {
                    targetThreat += 5;
                }

                if (targetThreat > bestTargetThreat)
                {
                    target = permanent;
                    bestTargetThreat = targetThreat;
                }
            }

            if (target is not null)
            {
                best = new Target(opponent, target, spell.TableInteraction, caster);
                bestThreat = threat;
            }
        }

        return best;
    }
}
