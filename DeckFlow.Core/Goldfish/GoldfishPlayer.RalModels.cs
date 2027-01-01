using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Plays supported spell, magecraft, loyalty and library decisions for the Ral package.</summary>
internal sealed partial class GoldfishPlayer
{
    private const string Emperor = "The Emperor of Palamecia // The Lord Master of Hell";
    private const string Stella = "Stella Lee, Wild Card";
    private const string Veyran = "Veyran, Voice of Duality";
    private const string Whale = "Dreamtide Whale";

    private int _delayedSpellCopies;
    private int _delayedCopyTurn = -1;
    private int _ralDiscountUntil;
    private Dictionary<Permanent, int>? _ralUsed;
    private Dictionary<Permanent, int>? _ralLevels;

    /// <summary>Describes the actual modeled choices. Other printed modes remain subject to line coverage.</summary>
    internal static string? RalModel(string name) => name switch
    {
        "Ral, Monsoon Mage // Ral, Leyline Prodigy" => "Transformed loyalty discount and targeted damage with conditional draw.",
        Whale => "Time counters and second-spell proliferation.",
        "Galvanic Iteration" => "Copy the next instant or sorcery this turn.",
        "Harmonic Prodigy" => "Additional magecraft triggers from Shamans and other Wizards.",
        "Ichormoon Gauntlet" => "Add loyalty or a power counter on noncreature casts.",
        "Luxior, Giada's Gift" => "Equip a planeswalker and give it +1/+1 for each counter on it.",
        "Proft's Eidetic Memory" => "No cleanup limit and beginning-of-combat counters.",
        "Radstorm" => "Storm copies for previous own casts this turn.",
        Stella => "Playable exile on the second spell for this turn and tap for copies.",
        "Tablet of Discovery" => "Play the top card during the turn of entry via temporary exile.",
        Emperor => "Transform after three counters using printed mana value and drain on attack.",
        "The Ozolith" => "Store departing power counters and redistribute at combat.",
        "Valakut Awakening // Valakut Stoneforge" => "Bottom spare lands and draw replacements plus one.",
        Veyran => "Temporary growth and additional modeled magecraft triggers.",
        "Vivi Ornitier" => "Produce blue or red mana once per own turn.",
        "Will of the Jeskai" => "Optional hand exchange for five cards.",
        "Wizard Class" => "No cleanup limit, paid class levels, draw and power counters.",
        _ => null,
    };

    /// <summary>Checks whether this player ignores the maximum hand size.</summary>
    internal bool RalUnlimitedHand() => Board.Exists(p => !p.Land && p.Card.Name is "Wizard Class" or "Proft's Eidetic Memory");

    /// <summary>Applies the temporary transformed Ral discount before cost payment.</summary>
    internal int RalDiscount(GoldfishCard card) =>
        _ralDiscountUntil > Driver.OwnTurns && card.IsInstantOrSorcerySpell ? 1 : 0;

    /// <summary>Selects a creature to receive counters, preferring immediate attackers.</summary>
    private Permanent? RalTarget() => Board.Where(p => p.Creature && !p.Removed)
        .OrderByDescending(p => Ready(p) && !p.Tapped).ThenByDescending(p => p.Power).FirstOrDefault();

    /// <summary>Tracks delayed copies that expire at the end of this turn.</summary>
    private void ScheduleNextSpellCopy()
    {
        _delayedSpellCopies = _delayedCopyTurn == Driver.Turn ? _delayedSpellCopies + 1 : 1;
        _delayedCopyTurn = Driver.Turn;
    }

    /// <summary>Handles cast events only. Copies cannot count as new casts or consume other delayed copies.</summary>
    private void CastRal(int id, List<PendingLoyalty>? loyalty, Permanent? modeTarget, int sweepX)
    {
        GoldfishCard card = Card(id);
        TriggerCastEmblems();

        bool spell = card.IsInstantOrSorcerySpell;
        int copies = 0;
        if (spell)
        {
            copies = _delayedCopyTurn == Driver.Turn ? _delayedSpellCopies : 0;
            _delayedSpellCopies = 0;
            copies += (SpellsCastThisTurn - 1) * (_stormEmblems + (card.Name == "Radstorm" ? 1 : 0));
        }

        foreach (var source in Board.ToArray())
        {
            if (Driver.Finished || source.Land || source.Removed)
            {
                continue;
            }

            if (loyalty is not null)
            {
                foreach (var pending in loyalty)
                {
                    if (pending.Source == source)
                    {
                        AddSourceCounters(source, pending.Action);
                    }
                }
            }

            switch (source.Card.Name)
            {
                case Whale when SpellsCastThisTurn == 2:
                    Proliferate();
                    break;
                case Stella when SpellsCastThisTurn == 2:
                    ExilePlayableTop();
                    break;
                case Stella when spell && SpellsCastThisTurn >= 3 && Ready(source) && !source.Tapped:
                    Tap(source);
                    copies++;
                    break;
                case "Ichormoon Gauntlet" when !card.IsCreature:
                    if (Board.Find(p => p.LoyaltyCounters > 0) is { } walker)
                    {
                        walker.LoyaltyCounters++;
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

        TriggerMagecraft();
        for (int i = 0; i < copies && !Driver.Finished; i++)
        {
            if (Driver is TableGame.Seat { Game.StackPilot: { UseCardModels: true } stack })
            {
                if (!stack.CaptureNextSpellCopy(this, id, card))
                {
                    break;
                }
            }
            else
            {
                TriggerMagecraft();
                ResolveModeledCopy(id, card, modeTarget, sweepX);
            }
        }
    }

    internal void ResolveModeledCopy(int id, GoldfishCard card, Permanent? modeTarget, int sweepX)
    {
        if (card.VariableSweep is not null)
        {
            ResolveVariableSweep(card, sweepX);
            return;
        }
        if (card.SpellMode is not null)
        {
            ResolveSpellMode(card, modeTarget);
            return;
        }
        GoldfishEffects.Apply(this, card, Trigger.Resolution, null);
        ResolveSpellRules(card);
        ResolveRal(id, null);
    }

    /// <summary>Triggers magecraft for each cast or copy, accounting for the controller's trigger multipliers.</summary>
    internal void TriggerMagecraft()
    {
        int bonus = Board.Count(p => p.Card.Name == Veyran);
        int prodigies = Board.Count(p => p.Card.Name == "Harmonic Prodigy");
        foreach (var source in Board.ToArray())
        {
            if (Driver.Finished || source.Land || source.Removed)
            {
                continue;
            }

            int times = 1 + bonus;
            if (source.Card.CreatureSubtypes.Any(t => t is "Wizard" or "Shaman"))
            {
                times += prodigies;
            }

            if (source.Card.Rules.Count > 0)
            {
                foreach (var rule in source.Card.Rules)
                {
                    if (rule.When == GoldfishRuleEvent.CastOrCopyInstantOrSorcery && source.Charge >= rule.MinimumCharge)
                    {
                        var action = rule.Actions[0];
                        if (action.Action != GoldfishOperation.DamageOpponent)
                        {
                            ResolveRuleAction(source, action, times);
                            continue;
                        }
                        for (int i = 0; i < times && !Driver.Finished; i++)
                        {
                            if (Driver is TableGame.Seat { Game.StackPilot: { UseCardModels: true } pilot })
                            {
                                pilot.CaptureRule(this, source, action, this);
                            }
                            else
                            {
                                Driver.DrainOpponents(true, action.Count, null);
                            }
                        }
                    }
                }
            }

            if (source.Card.Name == Veyran)
            {
                source.TemporaryPower += times;
                source.TemporaryToughness += times;
            }
        }
    }

    /// <summary>Resolves the selected spell mode or enters-the-battlefield ability alongside native effects.</summary>
    private void ResolveRal(int id, Permanent? source)
    {
        GoldfishCard card = Card(id);
        switch (card.Name)
        {
            case "Galvanic Iteration":
                ScheduleNextSpellCopy();
                break;
            case "Tablet of Discovery" when source is not null:
                ExilePlayableTop();
                break;
            case "Valakut Awakening // Valakut Stoneforge":
                int replaced = 0;
                foreach (int land in Hand.Where(i => Card(i).IsLand).Skip(1).ToArray())
                {
                    Hand.Remove(land);
                    BottomRalCard(land);
                    replaced++;
                }
                Draw(replaced + 1);
                break;
            case "Will of the Jeskai" when CanExchangeJeskaiHand(Hand.Count):
                DiscardCards(Hand.Count);
                Draw(5);
                break;
        }
    }

    /// <summary>Checks whether Will of the Jeskai can exchange the hand for more cards.</summary>
    internal bool CanExchangeJeskaiHand(int cardsToDiscard) => cardsToDiscard < 5 && _remaining >= 5;

    /// <summary>Moves a card under the library without counting a draw.</summary>
    private void BottomRalCard(int id)
    {
        Array.Copy(_library, 0, _library, 1, _remaining);
        _library[0] = id;
        _remaining++;
    }

    /// <summary>Resolves the level-three class counter trigger for each draw.</summary>
    private void DrawRal(int count)
    {
        int counters = _ralLevels is null ? 0
            : count * Board.Count(p => p.Card.Name == "Wizard Class" && _ralLevels.GetValueOrDefault(p) == 3);
        if (counters > 0 && RalTarget() is { } target)
        {
            GoldfishEffects.AddPowerCounters(this, target, counters);
        }
    }

    /// <summary>Places the initial time counters.</summary>
    private void EnterRal(Permanent permanent)
    {
        if (permanent.Card.Name == Whale)
        {
            permanent.ForeshadowCounters = 2;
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

            if (p.Card.LoyaltyModes.Count > 0)
            {
                TryActivateLoyalty(p);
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
                    if (p.Creature || p.EquippedCreature is not null
                        || Board.Find(w => w.Card.IsPlaneswalker && w.LoyaltyCounters > 0 && !w.Creature) is not { } equipped
                        || !Mana.Pay(new Cost { Generic = 1 }))
                    {
                        continue;
                    }

                    p.AttachTo(equipped, animateWithCounters: true);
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
                        p.LoyaltyCounters++;
                        _ralDiscountUntil = Driver.OwnTurns + 1;
                    }
                    break;
                default:
                    continue;
            }

            if (p.Card.IsPlaneswalker && (p.AnimatedByCounterEquipment
                ? GoldfishEffects.Toughness(this, p) <= 0 : p.LoyaltyCounters == 0))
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
}
