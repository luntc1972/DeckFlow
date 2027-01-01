using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Plays supported spell, magecraft, loyalty and library decisions for the Ral package.</summary>
internal sealed partial class GoldfishPlayer
{
    private const string StormConduit = "Ral, Storm Conduit";
    private const string CracklingWit = "Ral, Crackling Wit";
    private const string ChandraChill = "Chandra, Chill of Compliance";
    private const string ChandraTorch = "Chandra, Torch of Defiance";
    private const string JaceStrategist = "Jace, Arcane Strategist";
    private const string JaceTheorist = "The Theorist, Jace Beleren";
    private const string Emperor = "The Emperor of Palamecia // The Lord Master of Hell";
    internal const string Stella = "Stella Lee, Wild Card";
    internal const string ValakutAwakening = "Valakut Awakening // Valakut Stoneforge";
    private const int ValakutLandsKept = 1;
    private const string Tezzeret = "Tezzeret, Cruel Captain";
    private const string Veyran = "Veyran, Voice of Duality";
    private const string Whale = "Dreamtide Whale";

    private int _ralCopies;
    private int _ralSpellTurn = -1;
    private int _ralStormEmblems;
    private int _ralDrawEmblems;
    private int _ralDamageEmblems;
    private int _ralDiscountUntil;
    private Dictionary<Permanent, int>? _ralUsed;
    private Dictionary<Permanent, int>? _ralLevels;

    /// <summary>Describes the actual modeled choices. Other printed modes remain subject to line coverage.</summary>
    internal static string? RalModel(string name) => name switch
    {
        "Ral, Monsoon Mage // Ral, Leyline Prodigy" => "Transformed loyalty discount and targeted damage with conditional draw.",
        Tezzeret => "Artifact loyalty, artifact search and untap.",
        "Chandra's Ignition" => "Strongest creature hits rivals and other creatures at the table.",
        ChandraChill => "Surveil into hand or cast-triggered draw emblem.",
        Whale => "Time counters and second-spell proliferation.",
        "Experimental Augury" => "Choose from the top three before proliferating.",
        "Expressive Iteration" => "Select a card for hand, exile one for this turn and bottom the rest.",
        "Flame of Anor" => "Removes a target or draws two cards.",
        "Galvanic Iteration" => "Copy the next instant or sorcery this turn.",
        "Harmonic Prodigy" => "Additional magecraft triggers from Shamans and other Wizards.",
        "Ichormoon Gauntlet" => "Add loyalty or a power counter on noncreature casts.",
        JaceStrategist => "Draw for loyalty and grow a creature on the second draw.",
        "Luxior, Giada's Gift" => "Equip an available planeswalker and animate it using loyalty.",
        "Proft's Eidetic Memory" => "No cleanup limit and beginning-of-combat counters.",
        "Radstorm" => "Storm copies for previous own casts this turn.",
        CracklingWit => "Noncreature loyalty, Otter, draw and storm emblem.",
        StormConduit => "Targeted damage on casts and copies, scry or copy the next spell.",
        "Sapphire Medallion" => "Reduce blue spell generic costs.",
        "Silundi Vision // Silundi Isle" => "Find a spell in the top six.",
        "Temur Battle Rage" => "Approximate double strike as extra attacking power with conditional trample.",
        Stella => "Playable exile on the second spell for this turn and tap for copies.",
        "Stealth Mission" => "Two counters and unblockable this turn.",
        "Tablet of Discovery" => "Play the top card during the turn of entry via temporary exile.",
        Emperor => "Transform after three counters using printed mana value and drain on attack.",
        "The Ozolith" => "Store departing power counters and redistribute at combat.",
        JaceTheorist => "Opponent draws, Illusions and a loyalty finisher.",
        ValakutAwakening => "Bottom spare lands and draw replacements plus one.",
        Veyran => "Temporary growth and additional modeled magecraft triggers.",
        "Vivi Ornitier" => "Produce blue or red mana once per own turn.",
        ChandraTorch => "Mana mode and spell damage emblem.",
        "Will of the Jeskai" or "Snort" or "Raphael's Technique" => "Optional hand exchange.",
        "Wizard Class" => "No cleanup limit, paid class levels, draw and power counters.",
        _ => null,
    };

    /// <summary>Checks whether this player ignores the maximum hand size.</summary>
    internal bool RalUnlimitedHand() => Board.Exists(p => !p.Land && p.Card.Name is "Wizard Class" or "Proft's Eidetic Memory");

    /// <summary>Checks blue mana symbols and the temporary transformed Ral discount before cost payment.</summary>
    internal int RalBlueDiscount(GoldfishCard card)
    {
        int discount = _ralDiscountUntil > Driver.OwnTurns && card.IsInstantOrSorcerySpell ? 1 : 0;
        if (card.CastingCost.Symbols.Any(symbol => (symbol.Colors & ManaColor.Blue) != 0))
        {
            discount += Board.Count(p => !p.Land && p.Card.Name == "Sapphire Medallion");
        }

        return discount;
    }

    /// <summary>Selects a creature to receive counters, preferring immediate attackers.</summary>
    private Permanent? RalTarget() => Board.Where(p => p.Creature && !p.Removed)
        .OrderByDescending(p => Ready(p) && !p.Tapped).ThenByDescending(p => p.Power).FirstOrDefault();

    /// <summary>Tracks delayed copies that expire at the end of this turn.</summary>
    private void ScheduleRalCopy()
    {
        _ralCopies = _ralSpellTurn == Driver.Turn ? _ralCopies + 1 : 1;
        _ralSpellTurn = Driver.Turn;
    }

    /// <summary>Handles cast events only. Copies cannot count as new casts or consume other delayed copies.</summary>
    private void CastRal(int id, bool removalMode)
    {
        GoldfishCard card = Card(id);
        if (_ralDrawEmblems > 0)
        {
            Draw(_ralDrawEmblems);
        }

        if (_ralDamageEmblems > 0)
        {
            Driver.DrainOpponents(true, _ralDamageEmblems * 5, null);
        }

        bool spell = card.IsInstantOrSorcerySpell;
        int spellCount = SpellsCastThisTurn;
        int stormEmblems = _ralStormEmblems;
        int delayedCopies = spell ? DelayedRalCopies : 0;
        int stellaCopies = 0;
        if (spell)
        {
            _ralCopies = 0;
        }

        foreach (var source in Board.ToArray())
        {
            if (Driver.Finished || source.Land || source.Removed)
            {
                continue;
            }

            switch (source.Card.Name)
            {
                case Whale when SpellsCastThisTurn == 2:
                    Proliferate();
                    break;
                case Stella when SpellsCastThisTurn == 2:
                    ExilePlayableTop();
                    break;
                case Stella when spell && SpellsCastThisTurn >= 3 && CanStellaCopy(source):
                    Tap(source);
                    stellaCopies++;
                    break;
                case CracklingWit when !card.IsCreature:
                    AddLoyaltyCounter(source);
                    break;
                case "Ichormoon Gauntlet" when !card.IsCreature:
                    if (Board.Find(p => p.LoyaltyCounters > 0) is { } walker)
                    {
                        AddLoyaltyCounter(walker);
                    }
                    else if (Board.Find(p => p.PowerCounters > 0) is { } grown)
                    {
                        GoldfishEffects.AddPowerCounters(this, grown, 1);
                    }
                    break;
                case Emperor when !card.IsCreature:
                    if (card.ManaValue >= 4)
                    {
                        GoldfishEffects.AddPowerCounters(this, source, 1);
                    }
                    if (source.PowerCounters >= 3)
                    {
                        source.SetFace(source.Card with { Name = "The Lord Master of Hell", Power = 3, Toughness = 3 });
                    }
                    break;
            }
        }

        if (!spell || Driver.Finished)
        {
            return;
        }

        int copies = RalCopyCount(card, spellCount, stormEmblems, delayedCopies, stellaCopies);
        RalMagecraft();
        for (int i = 0; i < copies && !Driver.Finished; i++)
        {
            RalMagecraft();
            ApplyResolutionEffects(card, null, free: false, removalMode: removalMode);
            ResolveRal(id, null);
        }
    }

    /// <summary>Returns the delayed copies available this turn.</summary>
    private int DelayedRalCopies => _ralSpellTurn == Driver.Turn ? _ralCopies : 0;

    /// <summary>Combines delayed, Stella, and storm copies for an instant or sorcery.</summary>
    private static int RalCopyCount(GoldfishCard card, int spellCount, int stormEmblems, int delayedCopies, int stellaCopies) =>
        delayedCopies + stellaCopies + (spellCount - 1) * (stormEmblems + (card.Name == "Radstorm" ? 1 : 0));

    /// <summary>Counts copies without tapping Stella or consuming delayed copies.</summary>
    internal int ForecastRalCopies(GoldfishCard card, int additionalCasts)
    {
        if (!_models.HasRalModels || !card.IsInstantOrSorcerySpell)
        {
            return 0;
        }

        int spellCount = SpellsCastThisTurn + additionalCasts;
        int stellaCopies = 0;
        if (spellCount >= 3 && (_models.HasForecastStellaCopies || (_models.HasMagecraftEvents && _models.HasForecastCastEvents)))
        {
            foreach (Permanent source in Board)
            {
                if (CanStellaCopy(source))
                {
                    stellaCopies++;
                }
            }
        }

        int delayedCopies = additionalCasts == 1 ? DelayedRalCopies : 0;
        return RalCopyCount(card, spellCount, _ralStormEmblems, delayedCopies, stellaCopies);
    }

    /// <summary>Checks whether a battlefield Stella can tap to copy the spell.</summary>
    private bool CanStellaCopy(Permanent source) =>
        source.Card.Name == Stella && !source.Land && !source.Removed && !source.Tapped && Ready(source);

    /// <summary>Triggers magecraft for each cast or copy, accounting for the controller's trigger multipliers.</summary>
    private void RalMagecraft()
    {
        int bonus = Board.Count(p => p.Card.Name == Veyran);
        int prodigies = Board.Count(p => p.Card.Name == "Harmonic Prodigy");
        Permanent[] sources = Board.ToArray();
        foreach (Permanent source in sources)
        {
            if (Driver.Finished || source.Removed)
            {
                continue;
            }

            int times = MagecraftRepetitions(source, bonus, prodigies);
            if (!source.Land)
            {
                ApplyNativeMagecraft(source, times);
            }

            if (_models.HasMagecraftEvents)
            {
                GoldfishEffects.ApplyMagecraft(this, source, times);
            }
        }
    }

    /// <summary>Counts the base trigger and the applicable Veyran and Prodigy additions.</summary>
    private static int MagecraftRepetitions(Permanent source, int veyrans, int prodigies) =>
        1 + veyrans + (source.Card.CreatureSubtypes.Any(t => t is "Wizard" or "Shaman") ? prodigies : 0);

    /// <summary>Applies magecraft effects still handled by the Ral models.</summary>
    private void ApplyNativeMagecraft(Permanent source, int times)
    {
        switch (source.Card.Name)
        {
            case Veyran:
                source.TemporaryPower += times;
                source.TemporaryToughness += times;
                break;
            case StormConduit:
                for (int i = 0; i < times && !Driver.Finished; i++)
                {
                    Driver.DrainOpponents(true, 1, null);
                }
                break;
        }
    }

    /// <summary>Resolves the selected spell mode or enters-the-battlefield ability alongside native effects.</summary>
    private void ResolveRal(int id, Permanent? source)
    {
        GoldfishCard card = Card(id);
        switch (card.Name)
        {
            case "Galvanic Iteration":
                ScheduleRalCopy();
                break;
            case "Experimental Augury":
                SelectRalCards(3, false);
                if (!card.Effects.Any(effect => effect.Kind == EffectKind.Proliferate))
                {
                    Proliferate();
                }
                break;
            case "Expressive Iteration":
                SelectRalCards(3, true);
                break;
            case "Silundi Vision // Silundi Isle":
                SelectRalCards(6, false, spellsOnly: true);
                break;
            case "Stealth Mission" when RalTarget() is { } target:
                GoldfishEffects.AddPowerCounters(this, target, 2);
                target.TemporaryUnblockable = true;
                break;
            case "Temur Battle Rage" when RalTarget() is { } attacker:
                attacker.TemporaryTrample |= Board.Any(p => p.Creature && GoldfishEffects.Power(this, p) >= 4);
                attacker.TemporaryPower += Math.Max(0, GoldfishEffects.Power(this, attacker));
                break;
            case "Tablet of Discovery" when source is not null:
                ExilePlayableTop();
                break;
            case ValakutAwakening:
                int replaced = 0;
                foreach (int land in Hand.Where(i => Card(i).IsLand).Skip(ValakutLandsKept).ToArray())
                {
                    Hand.Remove(land);
                    BottomRalCard(land);
                    replaced++;
                }
                Draw(replaced + 1);
                break;
            case "Chandra's Ignition" when RalTarget() is { } caster:
                ResolveIgnition(caster);
                break;
        }
    }

    /// <summary>Counts the lands that Valakut Awakening would put on the bottom.</summary>
    internal static int ValakutLandsToReplace(int lands) => Math.Max(0, lands - ValakutLandsKept);

    /// <summary>Mana required to cast Snort from the graveyard.</summary>
    private static readonly Cost SnortFlashback = new() { Generic = 5, Symbols = [new Symbol(ManaColor.Red)] };

    /// <summary>Returns Snort's alternate cost while it is in the graveyard.</summary>
    internal Cost? FlashbackCost(int id, GoldfishCard card) =>
        card.Name == "Snort" && card.HandExchangeDrawCount > 0
            && card.OracleText.Contains("Flashback {5}{R}", StringComparison.OrdinalIgnoreCase)
            && _graveyard?.Contains(id) == true ? SnortFlashback : null;

    /// <summary>Checks whether exchanging the hand adds cards without exhausting the library.</summary>
    internal bool CanExchangeHand(int cardsToDiscard, int drawCount, int drawsBefore = 0) =>
        cardsToDiscard < drawCount && _remaining - drawsBefore >= drawCount;

    /// <summary>Exchanges the pilot's hand when it produces a larger hand.</summary>
    private void ResolveHandExchange(int drawCount)
    {
        if (CanExchangeHand(Hand.Count, drawCount))
        {
            DiscardCards(Hand.Count);
            Draw(drawCount);
        }
    }

    /// <summary>Selects the creatures this player loses to Chandra's Ignition.</summary>
    private IEnumerable<Permanent> IgnitionVictims(Permanent caster, int damage)
    {
        foreach (Permanent permanent in Board)
        {
            if (permanent != caster && permanent.Creature && !TableProtection.IsIndestructible(this, permanent)
                && GoldfishEffects.Toughness(this, permanent) <= damage)
            {
                yield return permanent;
            }
        }
    }

    /// <summary>Resolves damage to other creatures and each opponent based on the chosen creature's current power.</summary>
    private void ResolveIgnition(Permanent caster)
    {
        int damage = GoldfishEffects.Power(this, caster);
        if (damage <= 0)
        {
            return;
        }

        IEnumerable<GoldfishPlayer> players = Driver is TableGame.Seat seat
            ? seat.Game.Seats.Where(s => s.Loss is null).Select(s => s.Player)
            : [this];
        foreach (var player in players)
        {
            var victims = player.IgnitionVictims(caster, damage).ToArray();
            if (victims.Length > 0)
            {
                player.RemoveCreatures(victims);
            }
        }

        Driver.DrainOpponents(false, damage, null);
    }

    /// <summary>Moves a card under the library without counting a draw.</summary>
    private void BottomRalCard(int id)
    {
        Array.Copy(_library, 0, _library, 1, _remaining);
        _library[0] = id;
        _remaining++;
    }

    /// <summary>Looks at the top cards, keeping the first eligible one and exiling or bottoming the others.</summary>
    private void SelectRalCards(int count, bool exile, bool spellsOnly = false)
    {
        bool kept = false;
        for (int i = Math.Min(_remaining, count); i > 0; i--)
        {
            int top = TopCard;
            if (!kept && (!spellsOnly || Card(top).IsInstantOrSorcerySpell))
            {
                RemoveTop();
                Hand.Add(top);
                kept = true;
            }
            else if (exile)
            {
                ExilePlayableTop();
                exile = false;
            }
            else
            {
                RemoveTop();
                BottomRalCard(top);
            }
        }
    }

    /// <summary>Records the second draw and the number of extra draws available to Proft's combat trigger.</summary>
    private void DrawRal(int count)
    {
        int counters = _modelDraws - count < 2 && _modelDraws >= 2 ? Board.Count(p => p.Card.Name == JaceStrategist) : 0;
        if (_ralLevels is not null)
        {
            counters += count * Board.Count(p => p.Card.Name == "Wizard Class" && _ralLevels.GetValueOrDefault(p) == 3);
        }

        if (counters > 0 && RalTarget() is { } target)
        {
            GoldfishEffects.AddPowerCounters(this, target, counters);
        }
    }

    /// <summary>Places time counters and rewards artifacts entering under Tezzeret.</summary>
    private void EnterRal(Permanent permanent)
    {
        if (permanent.Card.Name == Whale)
        {
            permanent.ForeshadowCounters = 2;
            RecordCreatureCounterPlacement(permanent, permanent.ForeshadowCounters);
        }

        if (permanent.Artifact)
        {
            foreach (var source in Board)
            {
                if (source.Card.Name == Tezzeret)
                {
                    AddLoyaltyCounter(source);
                }
            }
        }
    }

    /// <summary>Stores power counters on The Ozolith when a creature leaves.</summary>
    private void LeaveRal(Permanent p)
    {
        _ralUsed?.Remove(p);
        _ralLevels?.Remove(p);
        if (p.Creature && p.PowerCounters > 0 && Board.Find(x => x != p && x.Card.Name == "The Ozolith") is { } ozolith)
        {
            ozolith.PowerCounters += p.PowerCounters;
            RecordCreatureCounterPlacement(ozolith, p.PowerCounters);
        }
    }

    /// <summary>Handles vanishing at the beginning of each own turn.</summary>
    private void UpkeepRal()
    {
        foreach (var whale in Board.Where(p => p.Card.Name == Whale && p.ForeshadowCounters > 0).ToArray())
        {
            if (--whale.ForeshadowCounters == 0)
            {
                Remove(whale);
            }
        }
    }

    /// <summary>Triggers The Theorist at the beginning of each opponent's draw step.</summary>
    internal void OpponentTurnRal()
    {
        int cards = Board.Count(p => p.Card.Name == JaceTheorist);
        if (cards > 0)
        {
            Draw(cards);
        }
    }

    /// <summary>Proliferates once per Dreamtide Whale when another player casts their second spell.</summary>
    internal void OpponentSecondSpellRal()
    {
        for (int i = Board.Count(p => p.Card.Name == Whale); i > 0; i--)
        {
            Proliferate();
        }
    }

    /// <summary>Moves conserved counters and applies the extra-draw bonus before combat.</summary>
    internal void BeforeCombatRal()
    {
        if (RalTarget() is not { } target)
        {
            return;
        }

        foreach (var p in Board.ToArray())
        {
            if (p.Card.Name == "The Ozolith" && p.PowerCounters > 0)
            {
                int counters = p.PowerCounters;
                p.PowerCounters = 0;
                GoldfishEffects.AddPowerCounters(this, target, counters);
            }
            else if (p.Card.Name == "Proft's Eidetic Memory" && _lastModelDrawTurn == Driver.Turn && _modelDraws > 1)
            {
                GoldfishEffects.AddPowerCounters(this, target, _modelDraws - 1);
            }
        }
    }

    /// <summary>Resolves the transformed Emperor's Starfall using spell cards in the graveyard.</summary>
    internal void AttackRal(Permanent attacker)
    {
        if (attacker.Card.Name == "The Lord Master of Hell")
        {
            int damage = Graveyard.Count(id => !Card(id).IsCreature && !Card(id).IsLand);
            if (damage > 0)
            {
                Driver.DrainOpponents(false, damage, null);
            }
        }
    }

    /// <summary>Chooses class upgrades, mana and one loyalty ability per permanent each own turn.</summary>
    private void ActivateRal()
    {
        if (!_inOwnTurn)
        {
            return;
        }

        foreach (var p in Board.ToArray())
        {
            if (Driver.Finished || p.Removed || p.Land)
            {
                continue;
            }

            if (p.Card.Name == "Wizard Class")
            {
                UpgradeWizardClass(p);
                continue;
            }

            if (_ralUsed?.GetValueOrDefault(p, -1) == Driver.Turn)
            {
                continue;
            }

            switch (p.Card.Name)
            {
                case "Vivi Ornitier":
                    int amount = GoldfishEffects.Power(this, p);
                    if (amount <= 0)
                    {
                        continue;
                    }
                    Mana.Float(new Mana(ManaColor.Blue | ManaColor.Red, amount));
                    break;
                case "Luxior, Giada's Gift":
                    if (Board.Find(w => w.LoyaltyCounters > 0 && !w.Creature) is not { } equipped
                        || !Mana.Pay(new Cost { Generic = 1 }))
                    {
                        continue;
                    }

                    equipped.AnimatedBasePower = equipped.LoyaltyCounters;
                    break;
                case ChandraTorch:
                    if (p.LoyaltyCounters >= 7)
                    {
                        p.LoyaltyCounters -= 7;
                        _ralDamageEmblems++;
                    }
                    else
                    {
                        AddLoyaltyCounter(p);
                        Mana.Float(new Mana(ManaColor.Red, 2));
                    }
                    break;
                case ChandraChill:
                    if (p.LoyaltyCounters >= 6)
                    {
                        p.LoyaltyCounters -= 6;
                        _ralDrawEmblems++;
                    }
                    else
                    {
                        AddLoyaltyCounter(p);
                        if (TopCard >= 0 && !Card(TopCard).IsCreature && !Card(TopCard).IsLand)
                        {
                            Hand.Add(TopCard);
                            RemoveTop();
                        }
                    }
                    break;
                case JaceStrategist:
                    AddLoyaltyCounter(p);
                    Draw(1);
                    break;
                case JaceTheorist:
                    if (p.LoyaltyCounters >= 6 && Board.Exists(c => c.Creature))
                    {
                        p.LoyaltyCounters -= 6;
                        Draw(3);
                        foreach (var creature in Board.Where(c => c.Creature).ToArray())
                        {
                            GoldfishEffects.AddPowerCounters(this, creature, Hand.Count);
                        }
                    }
                    else
                    {
                        AddLoyaltyCounter(p);
                        GoldfishEffects.CreateToken(this, 1, subtypes: ["Illusion"], colors: ManaColor.Blue);
                    }
                    break;
                case StormConduit:
                    if (p.LoyaltyCounters >= 2 && Hand.Any(i => Card(i).IsInstantOrSorcerySpell))
                    {
                        p.LoyaltyCounters -= 2;
                        ScheduleRalCopy();
                    }
                    else
                    {
                        p.LoyaltyCounters += 2;
                        if (TopCard >= 0 && Card(TopCard).IsLand && Hand.Any(i => Card(i).IsLand))
                        {
                            int top = TopCard;
                            RemoveTop();
                            BottomRalCard(top);
                        }
                    }
                    break;
                case CracklingWit:
                    if (p.LoyaltyCounters >= 10)
                    {
                        p.LoyaltyCounters -= 10;
                        Draw(3);
                        _ralStormEmblems++;
                    }
                    else if (p.LoyaltyCounters > 3 && Hand.Count <= 3)
                    {
                        p.LoyaltyCounters -= 3;
                        Draw(3);
                        DiscardCards(2);
                    }
                    else
                    {
                        AddLoyaltyCounter(p);
                        GoldfishEffects.CreateToken(this, 1, subtypes: ["Otter"], colors: ManaColor.Blue | ManaColor.Red);
                    }
                    break;
                case "Ral, Leyline Prodigy":
                    if (p.LoyaltyCounters >= 2 && Board.Exists(c => c != p && (c.Card.PermanentColors & ManaColor.Blue) != 0))
                    {
                        p.LoyaltyCounters -= 2;
                        Driver.DrainOpponents(true, 2, null);
                        Draw(1);
                    }
                    else
                    {
                        AddLoyaltyCounter(p);
                        _ralDiscountUntil = Driver.OwnTurns + 1;
                    }
                    break;
                case Tezzeret:
                    ActivateTezzeret(p);
                    break;
                default:
                    continue;
            }

            if (p.Card.IsPlaneswalker && p.LoyaltyCounters == 0)
            {
                Remove(p);
            }
            else
            {
                (_ralUsed ??= new())[p] = Driver.Turn;
            }
        }
    }

    /// <summary>Pays for the next available level at sorcery speed, applying the draw before the next level.</summary>
    private void UpgradeWizardClass(Permanent source)
    {
        _ralLevels ??= new();
        int level = _ralLevels.GetValueOrDefault(source, 1);
        if (level == 1 && Mana.Pay(new Cost { Generic = 2, Symbols = [new Symbol(ManaColor.Blue)] }))
        {
            _ralLevels[source] = level = 2;
            Draw(2);
        }

        if (level == 2 && !Driver.Finished && Mana.Pay(new Cost { Generic = 4, Symbols = [new Symbol(ManaColor.Blue)] }))
        {
            _ralLevels[source] = 3;
        }
    }

    /// <summary>Finds a cheap artifact if available, otherwise untaps a useful permanent.</summary>
    private void ActivateTezzeret(Permanent source)
    {
        if (source.LoyaltyCounters >= 3)
        {
            for (int i = _remaining - 1; i >= 0; i--)
            {
                int id = _library[i];
                if (Card(id).ManaValue <= 1 && (Card(id).Types & CardType.Artifact) != 0)
                {
                    source.LoyaltyCounters -= 3;
                    Hand.Add(id);
                    SetAside(i);
                    Shuffle(searchedLibrary: true);
                    return;
                }
            }
        }

        var target = Board.Find(p => p.Artifact && p.Creature) ?? Board.Find(p => (p.Artifact || p.Creature) && p.Tapped);
        if (target is not null)
        {
            target.Tapped = false;
            if (target.Artifact && target.Creature)
            {
                GoldfishEffects.AddPowerCounters(this, target, 1);
            }
        }
    }
}
