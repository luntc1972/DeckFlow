using System.Text.RegularExpressions;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;
using Seat = DeckFlow.Core.Goldfish.TableGame.Seat;

namespace DeckFlow.Core.Goldfish;

/// <summary>Reads supported removal wording and applies eligible removal targets in table games.</summary>
internal static class TableRemoval
{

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

    internal enum Kind { None, Unsupported, Targeted, Sweep, PlayerBounce, OpponentsBounce }

    [Flags]
    internal enum Victims { None = 0, Creature = 1, Artifact = 2, Enchantment = 4, Planeswalker = 8, Land = 16, Nonland = 32, Any = 64 }

    /// <summary>Describes the legal victims and resolution mode for a modeled removal spell.</summary>
    internal readonly record struct Interaction(
        Kind Kind, Victims Types = Victims.None, bool Exile = false, bool Nonartifact = false, int? ToughnessLimit = null,
        GoldfishTargetProfile? TargetRule = null, bool ReducesToughness = false,
        bool Bounces = false, Cost? OverloadCost = null)
    {
        internal GoldfishCard? ModalSource { get; init; }
        internal int SelectedChoice { get; init; }
        internal int SpellDamage { get; init; }

        // Toughness and indestructible affect our initial preference, not target legality.
        // Freeze the type of the selected instruction so a copy cannot switch modes.
        internal Interaction ForTarget(Seat owner, Permanent permanent, Seat? caster, bool onlyEffective = true)
        {
            if (ModalSource?.SpellMode is not { } mode || SelectedChoice != 0)
            {
                return this;
            }
            if (onlyEffective && TableProtection.IsIndestructible(owner.Player, permanent))
            {
                return default;
            }
            foreach (var option in mode.Removal)
            {
                var selected = this with { SelectedChoice = option.Choice, Types = option.Target, SpellDamage = option.Damage };
                if (!selected.Matches(owner, permanent, caster))
                {
                    continue;
                }
                if (!onlyEffective || option.Damage == 0 || TableCombat.HasLethalDamage(owner.Player, permanent,
                    option.Damage + (owner.Game.StackPilot?.MarkedDamage(permanent) ?? permanent.LegacyDamage)))
                {
                    return selected;
                }
            }
            return default;
        }

        internal GoldfishSubtypeSweep? SubtypeSweep { get; init; }
        internal bool ExcludeSubtype { get; init; }

        internal bool IsSupported => Kind is TableRemoval.Kind.Targeted or TableRemoval.Kind.Sweep or TableRemoval.Kind.PlayerBounce;

        /// <summary>Checks the permanent's types and protections against the removal's requirements.</summary>
        internal bool Matches(Seat owner, Permanent permanent, Seat? caster = null, GoldfishEffects.BoardStats? stats = null)
        {
            if (ModalSource is { } spell)
            {
                if (SelectedChoice == 0)
                {
                    return ForTarget(owner, permanent, caster).Kind == TableRemoval.Kind.Targeted;
                }
                if (!GoldfishCounterEngineCards.CanTargetFromHand(spell, permanent, opposing: owner != caster))
                {
                    return false;
                }
            }
            if (TargetRule?.Overload is not null && owner == caster)
            {
                return false;
            }
            if (Kind == TableRemoval.Kind.Targeted && ProtectedFromTargeting(owner, permanent, caster))
            {
                return false;
            }

            if (SubtypeSweep is { } group)
            {
                return group.CanDestroy(owner.Player, permanent, ExcludeSubtype);
            }

            if (Kind == TableRemoval.Kind.Sweep && !Exile && !ReducesToughness && TableProtection.IsIndestructible(owner.Player, permanent)
                && (!permanent.Creature || (stats?.Toughness(permanent) ?? GoldfishEffects.Toughness(owner.Player, permanent)) > 0))
            {
                return false;
            }

            bool artifact = permanent.Card.Types.HasFlag(CardType.Artifact);
            return (!Nonartifact || !artifact)
                && (Types.HasFlag(Victims.Any)
                    || (Types.HasFlag(Victims.Nonland) && !permanent.Land)
                    || (Types.HasFlag(Victims.Creature) && permanent.Creature)
                    || (Types.HasFlag(Victims.Artifact) && artifact)
                    || (Types.HasFlag(Victims.Enchantment) && permanent.Card.Types.HasFlag(CardType.Enchantment))
                    || (Types.HasFlag(Victims.Planeswalker) && permanent.Planeswalker)
                    || (Types.HasFlag(Victims.Land) && permanent.Land))
                && (ToughnessLimit is not int limit || (stats?.Toughness(permanent) ?? GoldfishEffects.Toughness(owner.Player, permanent)) <= limit);
        }
    }

    private static bool ProtectedFromTargeting(Seat owner, Permanent permanent, Seat? caster) =>
        caster == owner ? permanent.HasEquipmentShroud : TableProtection.IsActive(owner.Player, permanent);

    /// <summary>Builds a culture-invariant regex for the supported removal wording.</summary>
    private static Regex Pattern(string pattern) => new(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Holds the selected seat or permanent and the removal mode that will resolve against it.</summary>
    internal readonly record struct Target(Seat? Controller, Permanent? Permanent, Interaction Removal, Seat? Caster = null)
    {
        internal bool IsModal => Removal.ModalSource is not null;

        // This is a policy budget only. Never outlaw a legal target or skip a trigger at resolution.
        internal int DeathLoss()
        {
            if (Removal.Kind != Kind.Targeted || Removal.Exile || Removal.Bounces
                || Removal.TargetRule?.Action is GoldfishTargetProfile.Operation.PhaseOut or GoldfishTargetProfile.Operation.Shuffle
                || Caster is not { ProtectedUntilUntap: false } caster || Controller is not { Loss: null } owner
                || caster == owner || Permanent is not { Removed: false, Creature: true } victim)
            {
                return 0;
            }

            if (Removal.SpellDamage > 0)
            {
                int marked = owner.Game.StackPilot?.MarkedDamage(victim) ?? victim.LegacyDamage;
                if (!TableCombat.HasLethalDamage(owner.Player, victim, marked + Removal.SpellDamage))
                {
                    return 0;
                }
            }
            else if (TableProtection.IsIndestructible(owner.Player, victim))
            {
                return 0;
            }

            return owner.Player.ForecastOpposingDeathLoss(victim, caster);
        }

        // Losing all targets also cancels instructions such as drawing a card.
        internal bool IsLegal => Removal.Kind switch
        {
            Kind.Targeted => LegalPermanentTarget,
            Kind.PlayerBounce => Caster is { } caster && Controller is { } owner && caster.Game.CanTargetPlayer(caster, owner),
            _ => true,
        };

        internal bool LegalPermanentTarget =>
            Controller is { Loss: null } owner && Permanent is { Removed: false } permanent
            && (!IsModal || Removal.SelectedChoice > 0)
            && owner.Player.Board.Contains(permanent) && Removal.Matches(owner, permanent, Caster);

        /// <summary>Rechecks the chosen objects and applies their supported destruction, exile, or bounce effect.</summary>
        internal void Resolve()
        {
            if (Removal.SubtypeSweep is not null && Caster is { Loss: null } casterSeat && !casterSeat.Game.Finished)
            {
                casterSeat.Sweep(Removal);
                return;
            }
            if (Removal.Kind == Kind.OpponentsBounce && Caster is { Loss: null } overloadCaster)
            {
                overloadCaster.ReturnOpposingNonlands();
                return;
            }

            if (Controller is not { Loss: null } controller)
            {
                return;
            }

            GoldfishPlayer player = controller.Player;
            if (Removal.Kind == Kind.PlayerBounce && Caster is { } caster)
            {
                if (!caster.Game.CanTargetPlayer(caster, controller))
                {
                    return;
                }
                caster.SweepersCast++;
                if (player.ReturnNonlandsToHand())
                {
                    controller.SweepersSuffered++;
                }

                return;
            }

            if (Permanent is not { Removed: false } permanent || !player.Board.Contains(permanent))
            {
                return;
            }

            if (Removal.Kind == Kind.Targeted && (Removal.TargetRule is null
                ? ProtectedFromTargeting(controller, permanent, Caster) : !LegalPermanentTarget))
            {
                return;
            }

            if (IsModal && !LegalPermanentTarget)
            {
                return;
            }
            if (Removal.SpellDamage > 0)
            {
                int marked = controller.Game.StackPilot is { } stack
                    ? stack.MarkDamage(permanent, Removal.SpellDamage)
                    : (permanent.LegacyDamage += Removal.SpellDamage);
                if (TableCombat.HasLethalDamage(player, permanent, marked))
                {
                    player.Remove(permanent);
                }
                return;
            }
            var riders = Removal.TargetRule?.Removal;
            if (Removal.TargetRule?.Action == GoldfishTargetProfile.Operation.Shuffle)
            {
                TableGame.ShuffleIntoLibrary(player, permanent);
                if (riders?.RevealTopPermanent == true)
                {
                    TableGame.PutTopPermanentIntoPlay(player);
                }
                return;
            }

            if (Removal.TargetRule is { Action: GoldfishTargetProfile.Operation.PhaseOut } phase)
            {
                controller.Game.SlipCreature(controller, permanent, phase.PowerCounters, Caster);
                return;
            }

            if (Removal.Bounces)
            {
                if (Caster != controller || riders is not null)
                {
                    player.ReturnToHand(permanent);
                    if (riders?.ProliferateAtMost is int limit && permanent.Card.ManaValue <= limit)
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
                riders?.ControllerToken?.Create(player);
                return;
            }

            int life = riders?.GainPower == true ? Math.Max(0, GoldfishEffects.Power(player, permanent)) : 0;
            player.RemoveFromBoard(permanent);
            player.GainLife(life);
        }
    }

    /// <summary>Use the profiler's exact spell type and unstripped Oracle match for the table.</summary>
    internal static Interaction Profile(string text, bool spell, bool targeted, bool sweeper, string cardName, bool hasXCost,
        GoldfishCardRules rules, GoldfishTargetProfile? target)
    {
        if (spell && target?.Removal is not null)
        {
            var victims = target.Target switch
            {
                GoldfishTargetProfile.Subject.Artifact => Victims.Artifact,
                GoldfishTargetProfile.Subject.Creature => Victims.Creature,
                GoldfishTargetProfile.Subject.NonlandPermanent => Victims.Nonland,
                GoldfishTargetProfile.Subject.Permanent => Victims.Any,
                _ => Victims.None,
            };
            return new(Kind.Targeted, victims, Exile: target.Action == GoldfishTargetProfile.Operation.Exile,
                TargetRule: target, Bounces: target.Action == GoldfishTargetProfile.Operation.Bounce,
                OverloadCost: target.Overload is { } overload ? GoldfishCostParser.Parse(overload) : null);
        }

        if (spell && target is { Action: GoldfishTargetProfile.Operation.PhaseOut })
        {
            return new(Kind.Targeted, Victims.Creature, TargetRule: target);
        }

        if (spell && target?.Action == GoldfishTargetProfile.Operation.ReturnNonlands)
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
                    removal = candidate;
                }
                else if (RemovalWords.IsMatch(part) || (!Rider.IsMatch(part) && !ReadsEffect(part, cardName, hasXCost, rules)))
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
    private static bool ReadsEffect(string sentence, string cardName, bool hasXCost, GoldfishCardRules rules)
    {
        GoldfishOracle.Effects([(Trigger.Resolution, sentence, 0, 0, false)], cardName, hasXCost, out _, out var reads,
            rules, out _);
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
                if (game.CanTargetPlayer(caster, opponent) && opponent.Player.Board.Exists(permanent => !permanent.Land))
                {
                    best = new(opponent, null, spell.TableInteraction, caster);
                    bestThreat = threat;
                }

                continue;
            }

            Target target = default;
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
                    var candidate = new Target(opponent, permanent, spell.TableInteraction.ForTarget(opponent, permanent, caster), caster);
                    int loss = candidate.DeathLoss();
                    if (loss > 0 && caster.Life <= loss + GoldfishPolicy.SpellResolutionLoss(spell))
                    {
                        continue;
                    }

                    target = candidate;
                    bestTargetThreat = targetThreat;
                }
            }

            if (target.Controller is not null)
            {
                best = target;
                bestThreat = threat;
            }
        }

        return best;
    }
}
