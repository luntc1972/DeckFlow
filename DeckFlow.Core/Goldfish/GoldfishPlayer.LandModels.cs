using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Handles land choices that depend on the current board or cards in hand.</summary>
internal sealed partial class GoldfishPlayer
{
    private const string LandBoseiju = "Boseiju, Who Endures";
    private const string LandOtawara = "Otawara, Soaring City";
    private int _lastChannelTurn = -1;

    /// <summary>Describes supplemental behavior beyond native land mana and cycling.</summary>
    internal static string? LandModel(string name) => name switch
    {
        "Academy Ruins" => "Puts an artifact card from the graveyard on top of the library.",
        "Mystic Sanctuary" => "Recovers an instant or sorcery on untapped entry.",
        "Inventors' Fair" => "Gains life and can search for an artifact with three artifacts in play.",
        "Karn's Bastion" => "Pays four and taps to proliferate.",
        "The Shire" => "Uses an untapped creature and pays mana to create Food.",
        "Rivendell" => "Scries two with a legendary creature in play.",
        "Rogue's Passage" => "Makes an available attacker unblockable.",
        "Okina, Temple to the Grandfathers" => "Pumps a legendary creature before combat.",
        "Minamo, School at Water's Edge" => "Untaps a tapped legendary permanent.",
        "Treasure Vault" => "Converts available mana into Treasure by sacrificing the land.",
        "Mutavault" or "Inkmoth Nexus" => "Pays one to animate the land for combat.",
        "Urza's Saga" => "Supports Construct creation and the final artifact search.",
        LandBoseiju or LandOtawara => "Channels from hand against a rival permanent using the legendary discount.",
        _ => null,
    };

    /// <summary>Checks entry conditions against the board before adding the new land.</summary>
    internal bool LandEntersTapped(GoldfishCard card)
    {
        if (_models.CardRules.LandEntry(card.Name) is not { } entry)
        {
            return !card.EntersUntapped;
        }

        return entry.Condition switch
        {
            GoldfishLandCondition.PayLife => Driver.Life <= entry.LifeFloor || Driver.Life <= entry.Count,
            GoldfishLandCondition.MinimumLands => Board.Count(p => p.Land) < entry.Count,
            GoldfishLandCondition.MaximumLands => Board.Count(p => p.Land) > entry.Count,
            GoldfishLandCondition.MinimumBasicLands => Board.Count(p => p.Land && p.Card.IsBasicLand) < entry.Count,
            GoldfishLandCondition.MinimumTypedLands =>
                Board.Count(p => p.Land && (p.Card.LandTypes & entry.LandTypes) != 0) < entry.Count,
            GoldfishLandCondition.RevealLand =>
                !Hand.Exists(id => Card(id).IsLand && (Card(id).LandTypes & entry.LandTypes) != 0),
            GoldfishLandCondition.MinimumOpponents => Driver.LivingOpponents < entry.Count,
            GoldfishLandCondition.LegendaryCreature => !Board.Exists(p => p.Creature && p.Card.IsLegendary),
            GoldfishLandCondition.MinimumOpponentLands when Driver is TableGame.Seat seat =>
                seat.Game.Seats.Where(s => s != seat && s.Loss is null).Sum(s => s.Player.Board.Count(p => p.Land)) < entry.Count,
            _ => !card.EntersUntapped,
        };
    }

    /// <summary>Resolves the chosen entry mode after forced tap effects have been applied.</summary>
    internal void EnterLandModel(Permanent land)
    {
        if (!land.Tapped && _models.CardRules.LandEntry(land.Card.Name) is
            { Condition: GoldfishLandCondition.PayLife, Count: int payment }
            && Driver.Life > payment && !LandsEnterUntapped)
        {
            Driver.ChangeLife(-payment, checkForLoss: true);
        }

        if (_models.CardRules.LandTrigger(land.Card.Name) is { } trigger && (!trigger.UntappedOnly || !land.Tapped))
        {
            var rule = trigger.OnDescendShortfall is { } mode && Driver.Life > trigger.LifeFloor && DescendShortfall > 0
                ? mode : trigger.Default;
            TriggerEntryRule(land, rule, DoublesEntryTrigger(land) ? 2 : 1);
        }

        switch (land.Card.Name)
        {
            case "Mystic Sanctuary" when !land.Tapped:
                ReturnLandTarget(c => c.IsInstantOrSorcerySpell);
                break;
        }
    }

    /// <summary>Inspects top cards, keeping combo pieces and sending expendable cards to the indicated zone.</summary>
    private void OrderLandCards(int count, bool surveil = false)
    {
        int seen = Math.Min(count, _remaining);
        for (int i = _remaining - seen; i < _remaining; i++)
        {
            int id = _library[i];
            RecordSlotAccess(id);
            var card = Card(id);
            bool spare = card.IsLand ? Hand.Count(h => Card(h).HasLandFace) >= 2 : !card.IsModelled;
            if (Policy.IsPiece(id) || !(spare || (surveil && DescendShortfall > 0 && (card.IsLand || card.IsPermanent))))
            {
                continue;
            }

            if (surveil)
            {
                MillFromTop(1);
                return;
            }

            Array.Copy(_library, 0, _library, 1, i);
            _library[0] = id;
        }
    }

    private bool _hasFetchLand;
    private bool _deferFetch;

    // A special action and its landfall triggers finish before an activation gets priority.
    private void OfferLandFetch(Permanent land)
    {
        if (!_models.HasFetchLands || _models.CardRules.LandFetch(land.Card) is null)
        {
            return;
        }
        _hasFetchLand = true;
        if (Driver is not TableGame.Seat { Game.StackPilot: not null })
        {
            ActivateFetchLands();
        }
    }

    /// <summary>Use eligible fetch lands only at a decision, never inside another stack item's resolution.</summary>
    internal void ActivateFetchLands()
    {
        if (!_hasFetchLand || _deferFetch || Driver.Finished)
        {
            return;
        }
        _deferFetch = true;
        try
        {
            while (!Driver.Finished && NextFetchLand() is { } land)
            {
                if (Driver is TableGame.Seat { Game.StackPilot: { } pilot } seat)
                {
                    if (!pilot.ActivateLandFetch(seat, land))
                    {
                        break;
                    }
                }
                else
                {
                    PayLandFetch(land);
                    ResolveLandFetch(land);
                }
            }
        }
        finally
        {
            _deferFetch = false;
        }
    }

    private Permanent? NextFetchLand()
    {
        _hasFetchLand = false;
        foreach (var source in Board)
        {
            if (!source.Land || source.Removed || _models.CardRules.LandFetch(source.Card) is not { } fetch)
            {
                continue;
            }
            _hasFetchLand = true;
            if (!source.Tapped && Ready(source) && Driver.Life > fetch.PayLife && FindFetchLand(fetch) >= 0)
            {
                return source;
            }
        }
        return null;
    }

    private int FindFetchLand(GoldfishLandFetch fetch)
    {
        for (int i = 0; i < _remaining; i++)
        {
            if (fetch.Matches(Card(_library[i])))
            {
                return i;
            }
        }
        return -1;
    }

    /// <summary>Pay the tap, life and sacrifice costs once the action is accepted.</summary>
    internal void PayLandFetch(Permanent land)
    {
        int life = _models.CardRules.LandFetch(land.Card)!.PayLife;
        Tap(land);
        if (life > 0)
        {
            Driver.ChangeLife(-life, checkForLoss: true);
        }
        Remove(land);
    }

    /// <summary>Search the current library, shuffle even on a miss, then perform any conditional untap.</summary>
    internal void ResolveLandFetch(Permanent source)
    {
        var fetch = _models.CardRules.LandFetch(source.Card)!;
        var search = CaptureLibrarySearch();
        int index = FindFetchLand(fetch);
        int id = -1;
        if (index >= 0)
        {
            id = _library[index];
            SetAside(index);
        }
        // EnterLand can resolve triggers inline. They must see the library after the search is complete.
        Shuffle();
        if (id >= 0)
        {
            EnterLand(id, forceTapped: fetch.EntersTapped);
        }
        if (id >= 0 && fetch.UntapAtLands > 0 && Board.Count(p => p.Land) >= fetch.UntapAtLands
            && Board.Find(p => p.Land && p.Id == id) is { } fetched)
        {
            fetched.Tapped = false;
        }
        search?.Resolve();
    }

    /// <summary>Moves an eligible original card onto the library, preserving its identity.</summary>
    private void ReturnLandTarget(Func<GoldfishCard, bool> match)
    {
        int target = DoctorChoice(Graveyard, match);
        if (target >= 0 && TakeFromGraveyard(target))
        {
            PutOnTop(target);
        }
    }

    /// <summary>Checks board-dependent upkeep and Saga conditions once each turn.</summary>
    internal void UpkeepLandModels()
    {
        foreach (var land in Board.Where(p => p.Land && p.Card.Name is "Inventors' Fair" or "Urza's Saga").ToArray())
        {
            if (land.Card.Name == "Inventors' Fair")
            {
                if (ArtifactCount >= 3)
                {
                    GainLife(1);
                }
            }
            else if (Driver.OwnTurns - land.EnteredOnOwnerTurn >= 2)
            {
                var search = CaptureLibrarySearch();
                int target = DoctorChoice(Library.ToArray(), card => card.Types.HasFlag(CardType.Artifact)
                    && card.CastingCost.Generic <= 1 && !card.CastingCost.HasX && card.CastingCost.Symbols.Count == 0);
                if (target >= 0)
                {
                    SetAside(Library.IndexOf(target));
                    Resolve(target);
                }
                Shuffle();
                Remove(land);
                search?.Resolve();
            }
        }
    }

    /// <summary>Uses spare mana for utility lands without letting the same land fund its tap cost.</summary>
    internal void ActivateLandModels()
    {
        if (Driver is not TableGame.Seat { Game.StackPilot: not null })
        {
            ActivateFetchLands();
        }
        ChannelLand();
        foreach (var land in Board.Where(p => p.Land && LandModel(p.Card.Name) is not null).ToArray())
        {
            if (Driver.Finished || land.Removed || land.Tapped)
            {
                continue;
            }

            switch (land.Card.Name)
            {
                case "Academy Ruins" when Graveyard.Any(id => Card(id).Types.HasFlag(CardType.Artifact))
                    && PayLandAbility(land, 1, ManaColor.Blue):
                    ReturnLandTarget(c => c.Types.HasFlag(CardType.Artifact));
                    break;
                case "Karn's Bastion" when WouldProliferateChangeAnything() && PayLandAbility(land, 4):
                    Proliferate();
                    break;
                case "The Shire":
                    var helper = Board.Find(p => !p.Tapped && p.Creature && p != land);
                    if (helper is not null && PayLandAbility(land, 1, ManaColor.Green, helper.Id))
                    {
                        Tap(helper);
                        MakeTokens(GoldfishTokenType.Food, 1);
                    }
                    break;
                case "Rivendell" when Board.Exists(p => p.Creature && p.Card.IsLegendary) && PayLandAbility(land, 1, ManaColor.Blue):
                    OrderLandCards(2);
                    break;
                case "Rogue's Passage" or "Okina, Temple to the Grandfathers" when !AfterCombat:
                    bool pump = land.Card.Name != "Rogue's Passage";
                    var attacker = Board.Where(p => p.Creature && !p.Tapped && Ready(p) && (!pump || p.Card.IsLegendary))
                        .MaxBy(p => p.Power);
                    if (attacker is not null && PayLandAbility(land, pump ? 0 : 4, pump ? ManaColor.Green : ManaColor.None, attacker.Id))
                    {
                        if (pump)
                        {
                            attacker.TemporaryPower++;
                            attacker.TemporaryToughness++;
                        }
                        else
                        {
                            attacker.TemporaryUnblockable = true;
                        }
                    }
                    break;
                case "Minamo, School at Water's Edge":
                    var legend = Board.Find(p => p != land && p.Tapped && p.Card.IsLegendary);
                    if (legend is not null && PayLandAbility(land, 0, ManaColor.Blue))
                    {
                        legend.Tapped = false;
                    }
                    break;
                case "Inventors' Fair" when ArtifactCount >= 3:
                    int target = DoctorChoice(Library.ToArray(), c => c.Types.HasFlag(CardType.Artifact));
                    if (target >= 0 && PayLandAbility(land, 4))
                    {
                        Remove(land);
                        var search = CaptureLibrarySearch();
                        SetAside(Library.IndexOf(target));
                        Hand.Add(target);
                        Shuffle();
                        search?.Resolve();
                    }
                    break;
                case "Treasure Vault" when AfterCombat && Board.Count(p => p.Land) >= 6:
                    int x = (Mana.Available - 1) / 2;
                    if (x >= 2 && PayLandAbility(land, x * 2))
                    {
                        Remove(land);
                        MakeTokens(GoldfishTokenType.Treasure, x);
                    }
                    break;
                case "Urza's Saga" when Driver.OwnTurns > land.EnteredOnOwnerTurn && PayLandAbility(land, 2):
                    MakeScalingToken(GoldfishScalingToken.Construct);
                    break;
                case "Mutavault" or "Inkmoth Nexus" when !AfterCombat && land.AnimatedBasePower is null && Ready(land)
                    && Mana.Pay(new Cost { Generic = 1 }, unavailable: [land.Id]):
                    land.AnimatedBasePower = land.Card.Name == "Mutavault" ? 2 : 1;
                    if (land.Card.Name == "Inkmoth Nexus")
                    {
                        land.SetFace(land.Card with
                        {
                            Types = land.Card.Types | CardType.Artifact | CardType.Creature,
                            HasFlying = true,
                            Effects = [new Effect(EffectKind.Infect, Trigger.Continuous, 1)],
                        });
                    }
                    break;
            }
        }
    }

    /// <summary>Reserves each tapped permanent while paying the activation cost.</summary>
    private bool PayLandAbility(Permanent land, int generic, ManaColor color = ManaColor.None, int? other = null)
    {
        var cost = new Cost { Generic = generic, Symbols = color == ManaColor.None ? [] : [new Symbol(color)] };
        ReadOnlySpan<int> excluded = other is int id ? [land.Id, id] : [land.Id];
        if (!Mana.Pay(cost, unavailable: excluded))
        {
            return false;
        }

        Tap(land);
        return true;
    }

    /// <summary>Channels against an eligible permanent controlled by a living rival.</summary>
    private void ChannelLand()
    {
        if (Driver is not TableGame.Seat seat || _lastChannelTurn == Driver.Turn || Driver.Finished)
        {
            return;
        }

        int slot = Hand.FindIndex(id => Card(id).Name is LandBoseiju or LandOtawara);
        if (slot < 0)
        {
            return;
        }

        int id = Hand[slot];
        bool destroy = Card(id).Name == LandBoseiju;
        Permanent? best = null;
        GoldfishPlayer? owner = null;
        foreach (var rival in seat.Game.Seats)
        {
            if (rival == seat || rival.Loss is not null)
            {
                continue;
            }

            foreach (var piece in rival.Player.Board)
            {
                bool eligible = piece.Artifact || piece.Card.Types.HasFlag(CardType.Enchantment)
                    || (destroy ? piece.Land && !piece.Card.IsBasicLand : piece.Creature || piece.Card.StartingLoyalty.HasValue);
                if (eligible && !TableProtection.IsActive(rival.Player, piece)
                    && (!destroy || !TableProtection.IsIndestructible(rival.Player, piece))
                    && (best is null || piece.Card.ManaValue > best.Card.ManaValue))
                {
                    best = piece;
                    owner = rival.Player;
                }
            }
        }

        var cost = new Cost
        {
            Generic = Math.Max(0, (destroy ? 1 : 3) - Board.Count(p => p.Creature && p.Card.IsLegendary)),
            Symbols = [new Symbol(destroy ? ManaColor.Green : ManaColor.Blue)],
        };
        if (best is null || owner is null || !Mana.Pay(cost))
        {
            return;
        }

        _lastChannelTurn = Driver.Turn;
        DiscardCard(id);
        if (Driver.Finished || best.Removed)
        {
            return;
        }

        if (!destroy)
        {
            owner.ReturnToHand(best);
            return;
        }

        owner.Remove(best);
        int replacement = owner.DoctorChoice(owner.Library.ToArray(), c => c.IsLand && c.LandTypes != ManaColor.None);
        if (replacement >= 0)
        {
            var search = owner.CaptureLibrarySearch();
            owner.SetAside(owner.Library.IndexOf(replacement));
            owner.EnterLand(replacement);
            owner.Shuffle();
            search?.Resolve();
        }
    }
}
