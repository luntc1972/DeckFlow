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
        "Shadowy Backstreet" or "Thundering Falls" => "Surveils one when the land enters.",
        "Federation Outpost" => "Chooses life or surveil on untapped entry.",
        "Ni'Var Science Academy" or "Q Continuum" => "Chooses surveil on untapped entry.",
        "Earth, Sector 001" or "Vulcan" or "Risa" => "Gains one life on entry.",
        "Temple of Plenty" or "Temple of Mystery" or "Temple of Enlightenment" or "The Grey Havens" => "Scries one on entry.",
        "Academy Ruins" => "Puts an artifact card from the graveyard on top of the library.",
        "Mystic Sanctuary" => "Recovers an instant or sorcery on untapped entry.",
        "Inventors' Fair" => "Gains life and can search for an artifact with three artifacts in play.",
        "Karn's Bastion" => "Pays four and taps to proliferate.",
        "The Shire" => "Uses an untapped creature and pays mana to create Food.",
        "Rivendell" => "Scries two with a legendary creature in play.",
        "Minas Tirith" => "Checks for a legendary creature on entry.",
        "Rogue's Passage" => "Makes an available attacker unblockable.",
        "Okina, Temple to the Grandfathers" => "Pumps a legendary creature before combat.",
        "Minamo, School at Water's Edge" => "Untaps a tapped legendary permanent.",
        "Treasure Vault" => "Converts available mana into Treasure by sacrificing the land.",
        "Mutavault" or "Inkmoth Nexus" => "Pays one to animate the land for combat.",
        "Urza's Saga" => "Supports Construct creation and the final artifact search.",
        "Fabled Passage" or "Marsh Flats" or "Polluted Delta" or "Scalding Tarn" or "Tranquil Landscape"
            => "Sacrifices the fetch land and searches for an eligible land.",
        LandBoseiju or LandOtawara => "Channels from hand against a rival permanent using the legendary discount.",
        "Turbulent Moor" or "Turbulent Springs" or "Sodden Verdure" or "Eclipsed Steppe" or "Canopy Vista" or "Prairie Stream"
            or "Seachrome Coast" or "Spirebluff Canal" or "Concealed Courtyard" or "Dreamroot Cascade" or "Deserted Beach"
            or "Stormcarved Coast" or "Shattered Sanctum" or "Glacial Fortress" or "Sunpetal Grove" or "Hinterland Harbor"
            or "Isolated Chapel" or "Sulfur Falls" or "Port Town" or "Fortified Village" or "Shineshadow Snarl" or "Vineglimmer Snarl"
            or "Godless Shrine" or "Steam Vents" or "Temple Garden" or "Hallowed Fountain" or "Breeding Pool"
            or "Training Center" or "Rejuvenating Springs" or "Sea of Clouds" or "Vault of Champions"
            or "Boggart Trawler // Boggart Bog" or "Witch Enchanter // Witch-Blessed Meadow"
            or "Shatterskull Smashing // Shatterskull, the Hammer Pass" => "Uses current game state to decide whether the land enters tapped.",
        _ => null,
    };

    /// <summary>Returns the optional life cost to have a shock land or modal back face enter untapped.</summary>
    private static int LandEntryLife(string name) => name switch
    {
        "Godless Shrine" or "Steam Vents" or "Temple Garden" or "Hallowed Fountain" or "Breeding Pool" => 2,
        "Boggart Trawler // Boggart Bog" or "Witch Enchanter // Witch-Blessed Meadow"
            or "Shatterskull Smashing // Shatterskull, the Hammer Pass" => 3,
        _ => 0,
    };

    /// <summary>Checks entry conditions against the board before adding the new land.</summary>
    internal bool LandEntersTapped(GoldfishCard card)
    {
        ManaColor pair = card.Name switch
        {
            "Glacial Fortress" or "Port Town" => ManaColor.White | ManaColor.Blue,
            "Sunpetal Grove" or "Fortified Village" => ManaColor.White | ManaColor.Green,
            "Hinterland Harbor" or "Vineglimmer Snarl" => ManaColor.Green | ManaColor.Blue,
            "Isolated Chapel" or "Shineshadow Snarl" => ManaColor.White | ManaColor.Black,
            "Sulfur Falls" => ManaColor.Blue | ManaColor.Red,
            _ => ManaColor.None,
        };
        if (pair != ManaColor.None)
        {
            return card.Name is "Port Town" or "Fortified Village" or "Vineglimmer Snarl" or "Shineshadow Snarl"
                ? !Hand.Exists(id => Card(id).IsLand && (Card(id).LandTypes & pair) != 0)
                : !Board.Exists(p => p.Land && (p.Card.LandTypes & pair) != 0);
        }

        return card.Name switch
        {
            "Federation Outpost" or "Ni'Var Science Academy" or "Q Continuum" or "Dreamroot Cascade" or "Deserted Beach"
                or "Stormcarved Coast" or "Shattered Sanctum" => Board.Count(p => p.Land) < 2,
            "Mystic Sanctuary" => Board.Count(p => p.Land && (p.Card.LandTypes & ManaColor.Blue) != 0) < 3,
            "Eclipsed Steppe" or "Canopy Vista" or "Prairie Stream" or "Sodden Verdure" => Board.Count(p => p.Land && p.Card.IsBasicLand) < 2,
            "Seachrome Coast" or "Spirebluff Canal" or "Concealed Courtyard" => Board.Count(p => p.Land) > 2,
            "Training Center" or "Rejuvenating Springs" or "Sea of Clouds" or "Vault of Champions" => Driver.LivingOpponents < 2,
            "Minas Tirith" or "The Shire" or "Rivendell" => !Board.Exists(p => p.Creature && p.Card.IsLegendary),
            "Turbulent Moor" or "Turbulent Springs" when Driver is TableGame.Seat seat =>
                seat.Game.Seats.Where(s => s != seat && s.Loss is null).Sum(s => s.Player.Board.Count(p => p.Land)) < 8,
            _ => LandEntryLife(card.Name) > 0 ? Driver.Life <= 8 : !card.EntersUntapped,
        };
    }

    /// <summary>Resolves the chosen entry mode after forced tap effects have been applied.</summary>
    internal void EnterLandModel(Permanent land)
    {
        int payment = LandEntryLife(land.Card.Name);
        if (!land.Tapped && payment > 0 && Driver.Life > payment && !_hasUntappedLands)
        {
            Driver.ChangeLife(-payment, checkForLoss: true);
        }

        switch (land.Card.Name)
        {
            case "Earth, Sector 001" or "Vulcan" or "Risa":
                GainLife(1);
                break;
            case "Federation Outpost" when !land.Tapped && (DescendShortfall == 0 || Driver.Life <= 8):
                GainLife(2);
                break;
            case "Shadowy Backstreet" or "Thundering Falls":
            case "Federation Outpost" or "Ni'Var Science Academy" or "Q Continuum" when !land.Tapped:
                OrderLandCards(1, surveil: true);
                break;
            case "The Grey Havens" or "Temple of Enlightenment" or "Temple of Mystery" or "Temple of Plenty":
                OrderLandCards(1);
                break;
            case "Mystic Sanctuary" when !land.Tapped:
                ReturnLandTarget(c => c.IsInstantOrSorcerySpell);
                break;
            case var _ when !land.Tapped && IsBasicFetchLand(land.Card):
            case "Fabled Passage" or "Tranquil Landscape" or "Marsh Flats" or "Polluted Delta" or "Scalding Tarn" when !land.Tapped:
                UseFetchLand(land);
                break;
        }
    }

    /// <summary>Recognizes lands that sacrifice themselves to fetch any tapped basic.</summary>
    internal static bool IsBasicFetchLand(GoldfishCard card) => card.IsLand
        && card.OracleText.AsSpan().Trim().Equals("{T}, Sacrifice this land: Search your library for a basic land card, put it onto the battlefield tapped, then shuffle.",
            StringComparison.OrdinalIgnoreCase);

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

    /// <summary>Activates a fetch only when a legal land remains, accounting for life, sacrifice and shuffle.</summary>
    private void UseFetchLand(Permanent land)
    {
        ManaColor colors = land.Card.Name switch
        {
            "Polluted Delta" => ManaColor.Blue | ManaColor.Black,
            "Marsh Flats" => ManaColor.White | ManaColor.Black,
            "Scalding Tarn" => ManaColor.Blue | ManaColor.Red,
            "Tranquil Landscape" => ManaColor.White | ManaColor.Green | ManaColor.Blue,
            _ => ManaColor.None,
        };
        bool basic = land.Card.Name is "Fabled Passage" or "Tranquil Landscape" || IsBasicFetchLand(land.Card);
        if (!basic && Driver.Life <= 1)
        {
            return;
        }

        for (int i = 0; i < _remaining; i++)
        {
            var target = Card(_library[i]);
            if (!target.IsLand || (basic && !target.IsBasicLand) || (colors != ManaColor.None && (target.LandTypes & colors) == 0))
            {
                continue;
            }

            Tap(land);
            if (!basic)
            {
                Driver.ChangeLife(-1, checkForLoss: true);
            }
            Remove(land);
            var search = CaptureLibrarySearch();
            int id = _library[i];
            SetAside(i);
            Shuffle();
            bool tapped = basic && (land.Card.Name != "Fabled Passage" || Board.Count(p => p.Land) < 3);
            EnterLand(id, forceTapped: tapped);
            search?.Resolve();
            return;
        }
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
                case "Karn's Bastion" when Board.Exists(p => p.PowerCounters + p.LoyaltyCounters + p.Charge > 0)
                    && PayLandAbility(land, 4):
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
