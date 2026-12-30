using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Models supported Orzhov interactions, including actual draw, spell and graveyard events.</summary>
internal sealed partial class GoldfishPlayer
{
    private int _sweepAmount;
    private int _silencedOn = -1;
    private int _lurrusTurn = -1;
    private int _orbTurn = -1;
    private int _lastDoomDraw = -1;
    private Permanent? _rebirth;
    private int _rebirthTurn;
    private Permanent? _mindStone;
    private Permanent? _soulStone;

    /// <summary>Describes card-specific policies independently of generic parser coverage.</summary>
    internal static string? CounselModel(string name) => name switch
    {
        "Teferi's Protection" => "Phases the board and locks life totals until untap when attacked.",
        "Animate Dead" => "Reanimates an eligible creature from the pilot's graveyard.",
        "Archivist of Oghma" => "Draws and gains one when a rival searches.",
        "Authority of the Consuls" => "Taps entering enemy creatures and gains life.",
        "Beseech the Mirror" => "Finds a card for hand without bargaining.",
        "Black Market Connections" => "Uses the Treasure and draw modes while life permits.",
        "Blind Obedience" => "Taps rival creatures and artifacts and offers extort.",
        "Cabal Ritual" => "Checks actual graveyard size for threshold.",
        "Chain of Smog" => "Can target self to fuel Descend or discard from a rival.",
        "Dawn's Truce" => "Gifts a rival a draw and protects the pilot's battlefield.",
        "Diabolic Intent" => "Sacrifices a creature as an additional cost.",
        "Doctor Doom, Unrivaled" => "Taps for cards and checks the remaining library.",
        "Enduring Tenacity" => "Drains a target for actual life gained and returns as an enchantment.",
        "Esper Sentinel" => "Checks each rival's first noncreature spell and offers payment.",
        "Gleaming Splendor" => "Makes a Treasure on a rival's second draw.",
        "Grand Abolisher" => "Prevents rival spell casts on its controller's turn.",
        "Haliya, Guided by Light" => "Checks total life gained for the end step draw.",
        "K'rrik, Son of Yawgmoth" => "Can pay life for black mana symbols on spells.",
        "Kambal, Consul of Allocation" => "Drains the caster of a noncreature spell.",
        "Light of Hope" => "Uses the four-life mode.",
        "Lotho, Corrupt Shirriff" => "Pays life for Treasure on second spells.",
        "Lurrus of the Dream-Den" => "Casts a low-cost permanent from the graveyard once per turn.",
        "Malakir Rebirth // Malakir Mire" => "Protects a creature against death for the current turn.",
        "March of Wretched Sorrow" => "Pays X for creature damage and life gain.",
        "Reanimate" => "Returns a creature from the pilot's graveyard and loses life equal to mana value.",
        "Revival // Revenge" => "Uses the six-mana Revenge half and a single life-loss target.",
        "Sheoldred, the Apocalypse" => "Each opponent loses two life per draw.",
        "Sickening Dreams" => "Discards spare cards for symmetric damage.",
        "Silence" => "Blocks opposing spell casts for the rest of the turn.",
        "Soul's Attendant" => "Gains life for other creatures entering.",
        "Starscape Cleric" => "Can pay offspring to add a second drain source.",
        "Tendrils of Agony" => "Resolves one targeted drain per storm copy and original.",
        "The Mind Stone" => "Pays to harness and blinks a nonland permanent at end step.",
        "The Queen of Dale" => "Recruits on each rival's first noncreature spell.",
        "The Soul Stone" => "Pays and exiles a creature to harness, then reanimates at upkeep.",
        "Toxic Deluge" => "Pays life for a creature toughness reduction.",
        "Ulamog, the Infinite Gyre" => "Annihilator four and graveyard shuffle.",
        "Zuran Orb" => "Trades a land for life when low or driving a draw engine.",
        "Cyclonic Rift" => "Table interaction supports single-target and overloaded bounce.",
        "Rhystic Study" => "Offers a one-mana payment when a rival casts a spell.",
        _ => null,
    };

    /// <summary>Checks the controller's own battlefield, excluding lands played on their back face.</summary>
    private bool ControlsCounsel(string name) => Board.Exists(p => !p.Land && !p.Removed && p.Card.Name == name);

    /// <summary>Checks turn locks and whether required sacrifices and targets exist.</summary>
    private bool CanCastCounsel(int id)
    {
        if (_silencedOn == Driver.Turn || (Driver is TableGame.Seat self && self.Game.SpellLocked(self)))
        {
            return false;
        }

        return !_models.HasCounselModels || Card(id).Name switch
        {
            "Diabolic Intent" => Board.Exists(p => p.Creature),
            "Animate Dead" or "Reanimate" => Graveyard.Any(i => Card(i).IsCreature),
            "Sickening Dreams" => Hand.Count > 1,
            _ => true,
        };
    }

    /// <summary>Chooses Revenge and substitutes life for payable black symbols.</summary>
    private Cost CounselCost(GoldfishCard card, Cost cost)
    {
        if (card.Name == "Revival // Revenge")
        {
            cost = new Cost { Generic = 4, Symbols = [new(ManaColor.White), new(ManaColor.Black)] };
        }
        if (card.Name == "March of Wretched Sorrow")
        {
            cost = cost with { Generic = 2, HasX = false, IsPayable = true };
        }
        if (cost.Symbols.Count > 0 && ControlsCounsel("K'rrik, Son of Yawgmoth"))
        {
            int black = cost.Symbols.Count(s => s.Colors == ManaColor.Black);
            if (black > 0 && Driver.Life > cost.Life + 2 * black + 4)
            {
                cost = cost with { Life = cost.Life + 2 * black, Symbols = cost.Symbols.Where(s => s.Colors != ManaColor.Black).ToArray() };
            }
        }
        return cost;
    }

    /// <summary>Processes life gain and tapped-entry replacement effects for creatures and artifacts.</summary>
    private void EnterCounsel(Permanent entering, bool enemy)
    {
        if (enemy && (ControlsCounsel("Blind Obedience") || (entering.Creature && ControlsCounsel("Authority of the Consuls"))))
        {
            entering.Tapped = true;
        }
        if (!entering.Creature)
        {
            return;
        }
        if (enemy && ControlsCounsel("Authority of the Consuls"))
        {
            GainLife(1);
        }
        if (Board.Exists(p => p != entering && p.Card.Name == "Soul's Attendant"))
        {
            GainLife(1);
        }
    }

    /// <summary>Uses the actual caster as the target of noncreature-spell triggers.</summary>
    private void OpponentCastCounsel(TableGame.Seat caster, GoldfishCard card)
    {
        GoldfishPlayer rival = caster.Player;
        if (rival.SpellsCastThisTurn == 2)
        {
            TriggerLotho();
        }
        if (ControlsCounsel("Rhystic Study") && !rival.Mana.Pay(new Cost { Generic = 1 }))
        {
            Draw(1);
        }
        if (card.IsCreature || Driver.Finished)
        {
            return;
        }
        if (ControlsCounsel("Kambal, Consul of Allocation"))
        {
            Driver.DrainOpponents(true, 2, caster.Position);
            GainLife(2);
        }
        if (rival.NoncreatureSpellsCastThisTurn == 1)
        {
            var sentinel = Board.Find(p => p.Card.Name == "Esper Sentinel");
            if (sentinel is not null && !rival.Mana.Pay(new Cost { Generic = Math.Max(0, GoldfishEffects.Power(this, sentinel)) }))
            {
                Draw(1);
            }
            if (ControlsCounsel("The Queen of Dale"))
            {
                Draw(1);
                if (Hand.Count > 0)
                {
                    int discarded = Policy.Discard();
                    RecordGraveyardCard(discarded);
                    Driver.CardsDiscarded(this, 1);
                    ResolveTriggers();
                    if (!Card(discarded).IsLand)
                    {
                        GoldfishEffects.CreateToken(this, 1, colors: ManaColor.White, subtypes: ["Human", "Soldier"]);
                    }
                }
            }
        }
    }

    /// <summary>Reacts to the exact number of cards drawn and to the second-card threshold.</summary>
    private void OpponentDrawCounsel(TableGame.Seat rival, int count, bool second)
    {
        if (second && ControlsCounsel("Gleaming Splendor"))
        {
            MakeTokens(GoldfishTokenType.Treasure, 1);
        }
        if (ControlsCounsel("Sheoldred, the Apocalypse"))
        {
            for (int i = 0; i < count && !Driver.Finished && rival.Loss is null; i++)
            {
                Driver.DrainOpponents(true, 2, rival.Position);
            }
        }
    }

    /// <summary>Resolves the second-spell trigger once for each player.</summary>
    private void TriggerLotho()
    {
        if (ControlsCounsel("Lotho, Corrupt Shirriff"))
        {
            Driver.DamageSelf(1);
            MakeTokens(GoldfishTokenType.Treasure, 1);
        }
    }

    /// <summary>Processes additional costs and the pilot's cast triggers.</summary>
    private void CastCounsel(int id)
    {
        if (Card(id).Name == "Tendrils of Agony")
        {
            // Only spells cast before the original contribute. Countering the original leaves these copies.
            int prior = SpellsCastThisTurn - 1 + LiveRivals().Sum(s => s.Player.SpellsCastThisTurn);
            for (int i = 0; i < prior && !Driver.Finished; i++)
            {
                Driver.DrainOpponents(true, 2, null);
                GainLife(2);
            }
        }
        if (Card(id).Name is "Sickening Dreams" or "Toxic Deluge")
        {
            _sweepAmount = Card(id).Name == "Sickening Dreams" ? Math.Min(Hand.Count, 3) : Math.Min((int)Driver.Life - 1, 4);
            if (Card(id).Name == "Sickening Dreams")
            {
                DiscardCards(_sweepAmount);
            }
            else
            {
                Driver.DamageSelf(_sweepAmount);
            }
        }
        if (Card(id).Name == "Diabolic Intent" && Board.Where(p => p.Creature).MinBy(p => p.Card.ManaValue) is { } victim)
        {
            Remove(victim);
        }
        if (SpellsCastThisTurn == 2)
        {
            TriggerLotho();
        }
        if (ControlsCounsel("Blind Obedience") && Mana.Pay(new Cost { Symbols = [new(ManaColor.White | ManaColor.Black)] }))
        {
            if (Driver.DrainOpponents(false, 1, null) is int lost)
            {
                GainLife(lost);
            }
        }
    }

    /// <summary>Chooses an eligible creature from the pilot's own graveyard.</summary>
    private int ReanimationTarget() => Graveyard.Where(i => Card(i).IsCreature)
        .OrderByDescending(i => Card(i).ManaValue).FirstOrDefault(-1);

    /// <summary>Returns a tracked creature card exactly once.</summary>
    private void ReanimateCounsel(bool loseLife)
    {
        int id = ReanimationTarget();
        if (id >= 0 && TakeFromGraveyard(id))
        {
            Resolve(id);
            if (loseLife)
            {
                Driver.DamageSelf((int)Card(id).ManaValue);
            }
        }
    }

    /// <summary>Returns eligible creatures after a death, retaining Tenacity only as an enchantment.</summary>
    private void LeaveCounsel(Permanent permanent)
    {
        if (permanent.Id < CommanderCount || !permanent.Creature)
        {
            return;
        }
        if (permanent == _rebirth && Driver.Turn == _rebirthTurn && TakeFromGraveyard(permanent.Id))
        {
            Resolve(permanent.Id, entersTapped: true);
        }
        else if (permanent.Card.Name == "Enduring Tenacity" && TakeFromGraveyard(permanent.Id))
        {
            var card = permanent.Card with { IsCreature = false, Types = CardType.Enchantment };
            Board.Add(new Permanent(card, permanent.Id, Driver.Turn, false, false, 0));
        }
    }

    /// <summary>Uses a fixed mode where the policy cannot compare all possible targets.</summary>
    private void ResolveCounsel(int id, Permanent? source)
    {
        var spell = Card(id);
        switch (spell.Name)
        {
            case "Toxic Deluge":
            case "Sickening Dreams":
                bool damage = spell.Name == "Sickening Dreams";
                if (damage && _sweepAmount > 0)
                {
                    Driver.DrainOpponents(false, _sweepAmount, null);
                    Driver.DamageSelf(_sweepAmount);
                }
                if (Driver is TableGame.Seat self)
                {
                    foreach (var seat in self.Game.Seats)
                    {
                        var player = seat.Player;
                        var dying = player.Board.Where(p => p.Creature && (!damage || !TableProtection.IsIndestructible(player, p))
                            && GoldfishEffects.Toughness(player, p) <= _sweepAmount).ToArray();
                        player.RemoveCreatures(dying);
                    }
                }
                break;
            case "Reanimate":
            case "Animate Dead":
                ReanimateCounsel(spell.Name == "Reanimate");
                break;
            case "Beseech the Mirror" when spell.Search is null && _remaining > 0:
                int pick = Enumerable.Range(0, _remaining).MaxBy(i => Policy.IsPiece(_library[i]) ? 1000 : Policy.Score(_library[i], Card(_library[i])));
                Hand.Add(_library[pick]);
                SetAside(pick);
                Shuffle();
                break;
            case "Chain of Smog":
                if (_tracksDescend && !HasDescendEight && Hand.Count >= 2)
                {
                    DiscardCards(2);
                }
                else
                {
                    LiveRivals().MaxBy(s => s.Player.Hand.Count)?.Player.DiscardCards(2);
                }
                break;
            case "Revival // Revenge":
                if (LiveRivals().MaxBy(s => s.Life) is { } victim)
                {
                    Driver.DrainOpponents(true, (int)Math.Ceiling(victim.Life / 2), victim.Position);
                }
                GainLife((int)Driver.Life);
                break;
            case "Tendrils of Agony":
                Driver.DrainOpponents(true, 2, null);
                GainLife(2);
                break;
            case "Teferi's Protection" when Driver is TableGame.Seat owner:
                owner.Game.ProtectUntilUntap(owner);
                break;
            case "Light of Hope" when !spell.Effects.Any(e => e.Kind == EffectKind.LifeGain):
                GainLife(4);
                break;
            case "Dawn's Truce":
                LiveRivals().FirstOrDefault()?.Player.Draw(1);
                TableProtection.Grant(this);
                break;
            case "Silence":
                foreach (var rival in LiveRivals())
                {
                    rival.Player._silencedOn = Driver.Turn;
                }
                break;
            case "Malakir Rebirth // Malakir Mire":
                _rebirth = Board.Where(p => p.Creature).MaxBy(p => p.Card.ManaValue);
                _rebirthTurn = Driver.Turn;
                if (!spell.Effects.Any(e => e.Kind == EffectKind.LifeLoss))
                {
                    Driver.DamageSelf(2);
                }
                break;
            case "Starscape Cleric" when source is not null && Mana.Pay(new Cost { Generic = 2, Symbols = [new(ManaColor.Black)] }):
                var offspring = new Permanent(spell, -1, Driver.Turn, false, false, 1) { BaseToughness = 1 };
                Board.Add(offspring);
                CreatureEntered(offspring);
                break;
            case "March of Wretched Sorrow":
                if (LiveRivals().SelectMany(s => s.Player.Board.Select(p => (s.Player, p)))
                    .FirstOrDefault(x => x.p.Creature && x.p.BaseToughness <= 2) is var target && target.p is not null)
                {
                    target.Player.Remove(target.p);
                    GainLife(2);
                }
                break;
        }
    }

    /// <summary>Handles upkeep reanimation and the first-main resource choice.</summary>
    private void UpkeepCounsel()
    {
        if (_soulStone is { Removed: false })
        {
            ReanimateCounsel(false);
        }
    }

    /// <summary>Chooses the Treasure and card modes once at the first main phase.</summary>
    private void StartCounselMain()
    {
        if (Driver.Life > 4 && ControlsCounsel("Black Market Connections"))
        {
            MakeTokens(GoldfishTokenType.Treasure, 1);
            Draw(1, lifeLoss: 3);
        }
    }

    /// <summary>Uses end-step thresholds and the harnessed Mind Stone's blink.</summary>
    private void EndCounsel(int gained)
    {
        if (gained >= 3 && ControlsCounsel("Haliya, Guided by Light"))
        {
            Draw(1);
        }
        if (_mindStone is { Removed: false } && Board.Find(p => p.Creature && p.Id >= CommanderCount) is { } target)
        {
            RemoveFromBoard(target);
            Resolve(target.Id);
        }
    }

    /// <summary>Uses once-per-turn choices for activated draw and graveyard effects.</summary>
    private void ActivateCounsel()
    {
        if (Driver.Finished)
        {
            return;
        }
        if (_lurrusTurn != Driver.Turn && ControlsCounsel("Lurrus of the Dream-Den"))
        {
            int id = Graveyard.FirstOrDefault(i => Card(i).IsPermanent && !Card(i).IsLand && Card(i).ManaValue <= 2, -1);
            if (id >= 0 && Mana.Pay(CostToPay(id, out int tax), tax) && TakeFromGraveyard(id))
            {
                _lurrusTurn = Driver.Turn;
                Hand.Add(id);
                Cast(id);
            }
        }
        if (_orbTurn != Driver.Turn && (Driver.Life <= 8 || ControlsCounsel("Niv-Mizzet, Ghost Counsel"))
            && ControlsCounsel("Zuran Orb") && Board.Find(p => p.Land && p.Tapped) is { } land)
        {
            _orbTurn = Driver.Turn;
            Remove(land);
            GainLife(2);
        }
        if (_lastDoomDraw != Driver.Turn && Board.Find(p => p.Card.Name == "Doctor Doom, Unrivaled" && !p.Tapped && Ready(p)) is { } doom)
        {
            _lastDoomDraw = Driver.Turn;
            Tap(doom);
            if (_remaining <= 1)
            {
                Driver.WinByCombo();
            }
            else if (Driver.Life > 1)
            {
                Draw(1, lifeLoss: 1);
            }
        }
        if ((_soulStone is null || _soulStone.Removed) && Board.Find(p => p.Card.Name == "The Soul Stone" && !p.Tapped) is { } soul
            && Board.Find(p => p.Creature && !IsCommander(p.Id)) is { } fodder
            && Mana.Pay(new Cost { Generic = 6, Symbols = [new(ManaColor.Black)] }, unavailable: [soul.Id]))
        {
            Tap(soul);
            RemoveFromBoard(fodder);
            _soulStone = soul;
        }
        if ((_mindStone is null || _mindStone.Removed) && Board.Find(p => p.Card.Name == "The Mind Stone" && !p.Tapped) is { } mind
            && Mana.Pay(new Cost { Generic = 5, Symbols = [new(ManaColor.White)] }, unavailable: [mind.Id]))
        {
            Tap(mind);
            _mindStone = mind;
        }
    }
}
