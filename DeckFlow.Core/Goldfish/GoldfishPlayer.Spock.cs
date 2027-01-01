using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Models the crew, equipment and Spacecraft actions not shared with generic Station rules.</summary>
internal sealed partial class GoldfishPlayer
{
    internal const string ResearchCraft = "Uthros Research Craft";
    private const string Defiant = "U.S.S. Defiant, Tough Little Ship";
    private const string Stargazer = "U.S.S. Stargazer, Here and There";
    internal const string EnterpriseC = "U.S.S. Enterprise-C, Time-Tossed";
    private const string EnterpriseE = "U.S.S. Enterprise-E, Sovereign";
    private const string CommanderData = "Lieutenant Commander Data";
    private const string Broodship = "Exploration Broodship";
    private const string Resupply = "Federation Resupply";
    private const string Boots = "Swiftfoot Boots";
    private const string Greaves = "Lightning Greaves";
    private static readonly Cost OneManaForCrew = new() { Generic = 1 };
    private static readonly Cost BeamMeUp = new() { Generic = 3, Symbols = [new Symbol(ManaColor.White)] };
    private static readonly GoldfishCard Illusion = new()
    {
        Name = "Spacecraft Illusion",
        IsCreature = true,
        IsPermanent = true,
        Types = CardType.Creature | CardType.Artifact | CardType.Spacecraft,
        Power = 4,
        Toughness = 3,
        HasFlying = true,
    };

    private List<Permanent>? _phasedShips;
    private Permanent? _equippedCreature;
    private Permanent? _equippedBoots;
    private int _dawnsireAttack = -1;
    private int _lastTubeTurn = -1;

    /// <summary>Describes the additional supported mechanics, without marking other abilities as read.</summary>
    internal static string? SpockModel(string name) => name switch
    {
        "Antagonist Incorporator" => "Pays one for a Borg when an artifact creature deals combat damage.",
        "Captain Sisay" => "Taps to find a legendary card.",
        "Chimil, the Inner Sun" => "Protects spells from counterspells.",
        "Dawnsire, Sunstar Dreadnought" => "At ten charge, removes a vulnerable opposing creature or planeswalker on attack.",
        Broodship => "At eight charge, may sacrifice a land to recast a permanent once per turn.",
        Resupply => "Can pay the graveyard cost and return a creature to reuse the tutor.",
        "Genesis Device" => "Puts a basic land onto the battlefield tapped on entry.",
        "Jefferies Tube" => "Can spend three mana and tap to make an attacker unblockable.",
        "K'Vort-Class Raider" => "Protects itself and creatures on its controller's turn.",
        CommanderData => "Counts noncreature spells, then spends power counters to draw.",
        Greaves or Boots => "Equips a creature for haste and protection from opposing removal.",
        "Mind Stone" => "Can trade itself and one mana for a card.",
        "Rutherford, Upgraded Ensign" => "Digs six for an artifact and adds counters on Spacecraft casts.",
        "The Eternity Elevator" => "Uses its charge total as mana output at twenty charge.",
        "The Seriema" => "Finds a legendary creature and protects other tapped legendary creatures.",
        "U.S.S. Defiant, Mirror Migrant" => "Phases itself out until its controller's next turn.",
        Defiant => "Destroys an opposing artifact or enchantment on entry.",
        EnterpriseC => "Can exchange the hand for new cards on entry or death.",
        EnterpriseE => "Destroys tapped creatures without indestructible on entry.",
        "U.S.S. Prometheus, Prototype" => "At eight charge, repeats player damage to the other table opponents.",
        Stargazer => "Creates a flying 4/3 attacking token for this combat.",
        ResearchCraft => "Draws and adds charge on artifact casts at three charge. Counts artifacts for power.",
        "Zefram Cochrane, Warp Pioneer" => "Casts an affordable artifact from the library once per turn.",
        _ => null,
    };

    /// <summary>Shares the hand-modeled entry searches with the search and landfall forecasts.</summary>
    private static (Func<GoldfishCard, bool> Matches, bool PutLand)? SpockEntrySearch(string name) => name switch
    {
        "Genesis Device" => (static (GoldfishCard card) => card.IsLand && card.IsBasicLand, true),
        "The Seriema" => (static (GoldfishCard card) => card.IsCreature && card.IsLegendary, false),
        _ => null,
    };

    /// <summary>Finds a matching card and shuffles the remainder, even on a failed search.</summary>
    private void SearchWithCrew(Func<GoldfishCard, bool> matches, bool putLand = false)
    {
        int selected = -1;
        for (int i = _remaining - 1; i >= 0; i--)
        {
            if (matches(Card(_library[i])) && (selected < 0 || Policy.Compare(_library[i], _library[selected]) < 0))
            {
                selected = i;
            }
        }

        if (selected >= 0)
        {
            int id = _library[selected];
            SetAside(selected);
            if (putLand)
            {
                EnterLand(id, forceTapped: true);
            }
            else
            {
                Hand.Add(id);
            }
        }

        Shuffle(searchedLibrary: true);
    }

    /// <summary>Rutherford takes one artifact, preserving the order of all cards outside the six looked at.</summary>
    private void RutherfordSearch()
    {
        Span<int> bottom = stackalloc int[6];
        int count = 0;
        bool found = false;
        for (int i = 0; i < 6 && _remaining > 0; i++)
        {
            int id = TopCard;
            RemoveTop();
            if (!found && (Card(id).Types & CardType.Artifact) != 0)
            {
                Hand.Add(id);
                found = true;
            }
            else
            {
                bottom[count++] = id;
            }
        }

        _shuffle.Shuffle(bottom[..count]);
        Array.Copy(_library, 0, _library, count, _remaining);
        bottom[..count].CopyTo(_library);
        _remaining += count;
    }

    /// <summary>Handles printed enter abilities once the permanent has entered.</summary>
    internal void ResolveSpock(int id, Permanent? source)
    {
        if (source is null || source.Removed || Driver.Finished)
        {
            return;
        }

        if (SpockEntrySearch(source.Card.Name) is { } search)
        {
            SearchWithCrew(search.Matches, search.PutLand);
            return;
        }

        switch (source.Card.Name)
        {
            case "Rutherford, Upgraded Ensign":
                RutherfordSearch();
                break;
            case "U.S.S. Defiant, Mirror Migrant":
                Board.Remove(source);
                (_phasedShips ??= []).Add(source);
                break;
            case Defiant:
                RemoveFleetTarget(damage: false);
                break;
            case EnterpriseC:
                ExchangeCrewHand();
                break;
            case EnterpriseE:
                if (Driver is TableGame.Seat seat)
                {
                    foreach (var target in seat.Game.Seats)
                    {
                        if (target.Loss is null)
                        {
                            target.Player.SweepTappedCrew();
                        }
                    }
                }
                else
                {
                    SweepTappedCrew();
                }
                break;
        }
    }

    /// <summary>Destroys the selected target for Defiant or Dawnsire.</summary>
    private void RemoveFleetTarget(bool damage)
    {
        if (FindFleetTarget(damage) is { } target)
        {
            target.Owner.Remove(target.Permanent);
        }
    }

    /// <summary>Shares target priority and protection checks between resolution and forecasting.</summary>
    private (GoldfishPlayer Owner, Permanent Permanent)? FindFleetTarget(bool damage)
    {
        if (Driver is not TableGame.Seat seat)
        {
            return null;
        }

        GoldfishPlayer? owner = null;
        Permanent? best = null;
        foreach (var rival in seat.Game.Seats)
        {
            if (rival == seat || rival.Loss is not null)
            {
                continue;
            }

            foreach (var item in rival.Player.Board)
            {
                bool eligible = damage
                    ? (item.Creature && GoldfishEffects.Toughness(rival.Player, item) <= 100)
                        || (item.Card.IsPlaneswalker && item.LoyaltyCounters <= 100)
                    : item.Artifact || (item.Card.Types & CardType.Enchantment) != 0;
                if (eligible && !TableProtection.IsActive(rival.Player, item)
                    && !TableProtection.IsIndestructible(rival.Player, item)
                    && (best is null || item.Card.ManaValue > best.Card.ManaValue))
                {
                    owner = rival.Player;
                    best = item;
                }
            }
        }

        return best is null ? null : (owner!, best);
    }

    /// <summary>Destroys eligible tapped creatures as one group per controller.</summary>
    private void SweepTappedCrew()
    {
        var dying = TappedCrew().ToArray();
        if (dying.Length > 0)
        {
            RemoveCreatures(dying);
        }
    }

    private IEnumerable<Permanent> TappedCrew(HashSet<Permanent>? manaTaps = null) =>
        Board.Where(p => p.Creature && (p.Tapped || manaTaps?.Contains(p) == true) && !TableProtection.IsIndestructible(this, p));

    /// <summary>Declines Enterprise-C's optional exchange if a combo piece would be lost.</summary>
    private void ExchangeCrewHand()
    {
        if (CanExchangeCrewHand(Hand.Count))
        {
            int discarded = Hand.Count;
            DiscardCards(discarded);
            if (!Driver.Finished)
            {
                Draw(discarded);
            }
        }
    }

    /// <summary>Checks whether Enterprise-C can replace the hand without discarding a combo piece.</summary>
    internal bool CanExchangeCrewHand(int cardsToDiscard, int castId = -1, int cardsBefore = 0)
    {
        if (cardsToDiscard <= 0 || cardsToDiscard > _remaining - cardsBefore)
        {
            return false;
        }

        foreach (int id in Hand)
        {
            if (id != castId && Policy.IsPiece(id))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Finds Enterprise-C when a destroy sweep matches the ship, including before it is stationed.</summary>
    internal GoldfishCard? SweptEnterpriseC(TableGame.Seat seat, TableRemoval.Interaction removal)
    {
        if (HasSpockModels)
        {
            foreach (Permanent permanent in Board)
            {
                if (permanent.Card.Name == EnterpriseC && removal.Matches(seat, permanent))
                {
                    return permanent.Card;
                }
            }
        }

        return null;
    }

    /// <summary>Death, unlike exile or a return to hand, enables the optional exchange.</summary>
    internal void LeaveSpock(Permanent permanent)
    {
        if (permanent.Card.Name == EnterpriseC && !Driver.Finished)
        {
            ExchangeCrewHand();
        }
    }

    /// <summary>Returns the phased ship as the same object with its charge counters intact.</summary>
    internal void UpkeepSpock()
    {
        if (_phasedShips is { Count: > 0 })
        {
            foreach (var ship in _phasedShips)
            {
                ship.Tapped = false;
                Board.Add(ship);
            }
            _phasedShips.Clear();
        }
    }

    /// <summary>Checks whether Chimil is protecting the caster.</summary>
    internal bool SpockUncounterable() => Board.Exists(static p => p.Card.Name == "Chimil, the Inner Sun");

    /// <summary>Applies opposing targeted-removal restrictions during the relevant turns.</summary>
    internal bool SpockProtected(Permanent permanent) =>
        (permanent.Card.Name == Defiant && permanent.Charge >= 5)
        || SpockHaste(permanent)
        || (_inOwnTurn && (permanent.Card.Name == "K'Vort-Class Raider"
            || (permanent.Creature && Board.Exists(static p => p.Card.Name == "K'Vort-Class Raider"))));

    /// <summary>Seriema only protects other tapped legendary creatures.</summary>
    internal bool SpockIndestructible(Permanent permanent) =>
        permanent.Tapped && permanent.Creature && permanent.Card.IsLegendary && permanent.Card.Name != "The Seriema"
        && Board.Exists(static p => p.Card.Name == "The Seriema");

    /// <summary>Equipment remains attached only while both permanents remain in play.</summary>
    internal bool SpockHaste(Permanent permanent) =>
        permanent == _equippedCreature && permanent.Creature && _equippedBoots is { Removed: false } && Board.Contains(_equippedBoots);

    /// <summary>Counts artifacts for Uthros's power modifier.</summary>
    internal int SpockPower(Permanent permanent)
    {
        if (permanent.Card.Name != ResearchCraft || !permanent.Creature)
        {
            return 0;
        }

        return ArtifactCount;
    }

    /// <summary>Returns additional mana beyond the Elevator's base three.</summary>
    internal int SpockMana(Permanent permanent) =>
        permanent.Card.Name == "The Eternity Elevator" && permanent.Charge >= 20 ? permanent.Charge - 3 : 0;

    /// <summary>Data counts opposing noncreature spells even when they are countered later.</summary>
    internal void OpposingCastSpock(GoldfishCard card)
    {
        if (card.IsCreature || !Board.Exists(static p => p.Card.Name == CommanderData))
        {
            return;
        }

        foreach (var data in Board.FindAll(static p => p.Card.Name == CommanderData))
        {
            GoldfishEffects.AddPowerCounters(this, data, 1);
        }
    }

    /// <summary>Processes own spell casts, including the two charge and crew triggers.</summary>
    internal void CastSpock(int id)
    {
        var card = Card(id);
        OpposingCastSpock(card);
        if ((card.Types & CardType.Spacecraft) != 0)
        {
            foreach (var rutherford in Board.FindAll(static p => p.Card.Name == "Rutherford, Upgraded Ensign"))
            {
                var target = Board.Where(p => p.Creature).MaxBy(p => p.Power);
                if (target is not null)
                {
                    GoldfishEffects.AddPowerCounters(this, target, 1);
                }
            }
        }

        if (TriggersResearchCraft(card) && Board.Exists(IsChargedResearchCraft))
        {
            foreach (var craft in Board.FindAll(IsChargedResearchCraft))
            {
                Draw(1);
                if (!craft.Removed)
                {
                    AddCharge(craft, 1);
                }
            }
        }
    }

    /// <summary>Checks whether the cast can trigger Uthros Research Craft.</summary>
    private static bool TriggersResearchCraft(GoldfishCard card) => (card.Types & CardType.Artifact) != 0;

    /// <summary>Checks whether the Craft has reached its artifact-cast trigger tier.</summary>
    private static bool IsChargedResearchCraft(Permanent source) => source.Card.Name == ResearchCraft && source.Charge >= 3;

    /// <summary>Counts draws from charged Research Craft on an artifact cast.</summary>
    internal int ForecastResearchCraftDraws(GoldfishCard card)
    {
        if (!_models.HasForecastResearchCraft || !TriggersResearchCraft(card))
        {
            return 0;
        }

        int draws = 0;
        foreach (Permanent source in Board)
        {
            if (IsChargedResearchCraft(source))
            {
                draws++;
            }
        }

        return draws;
    }

    /// <summary>Chooses legal actions in a main phase with payment and tap checks.</summary>
    internal void ActivateSpock()
    {
        if (!Board.Exists(static p => p.Card.Name is "Captain Sisay" or Greaves or Boots or CommanderData or "Mind Stone"
            or "Jefferies Tube" or "Zefram Cochrane, Warp Pioneer" or Broodship)
            && !Graveyard.Any(id => Card(id).Name == Resupply))
        {
            return;
        }

        foreach (var source in Board.ToArray())
        {
            if (source.Removed || Driver.Finished || source.Land)
            {
                continue;
            }

            switch (source.Card.Name)
            {
                case "Captain Sisay" when !source.Tapped && Ready(source):
                    Tap(source);
                    SearchWithCrew(static card => card.IsLegendary);
                    break;
                case Greaves:
                case Boots:
                    EquipCrew(source);
                    break;
                case CommanderData:
                    SpendCrewCounters();
                    break;
                case "Mind Stone" when !source.Tapped && Hand.Count <= 2 && _remaining > 0:
                    if (Mana.Pay(OneManaForCrew, unavailable: [source.Id]))
                    {
                        Tap(source);
                        Remove(source);
                        Draw(1);
                    }
                    break;
                case "Jefferies Tube" when !source.Tapped && !AfterCombat && _lastTubeTurn != Driver.Turn:
                    var attacker = Board.Where(p => p.Creature && !p.Tapped && Ready(p)).MaxBy(p => p.Power);
                    if (attacker is not null && Mana.Pay(new Cost { Generic = 3 }, unavailable: [source.Id]))
                    {
                        Tap(source);
                        _lastTubeTurn = Driver.Turn;
                        attacker.TemporaryUnblockable = true;
                    }
                    break;
                case "Zefram Cochrane, Warp Pioneer" when source.LastHistoricPlayTurn != Driver.Turn:
                    int top = TopCard;
                    if (top >= 0 && !Card(top).IsLand && (Card(top).Types & CardType.Artifact) != 0
                        && MayCast(top, fromTop: true)
                        && Mana.Pay(CostToPay(top, out int tax), tax, effectLife: GoldfishCastForecast.LifeLoss(this, top, fromTop: true)))
                    {
                        source.LastHistoricPlayTurn = Driver.Turn;
                        Cast(top, fromTop: true);
                    }
                    break;
                case Broodship when source.Charge >= 8 && source.LastHistoricPlayTurn != Driver.Turn:
                    RecastWithBroodship(source);
                    break;
            }
        }

        if (!Driver.Finished && Graveyard.Count > 0)
        {
            int resupply = Graveyard.FirstOrDefault(id => Card(id).Name == Resupply, -1);
            if (resupply >= 0 && MayCast(resupply)
                && Board.Find(static p => p.Creature && p.Id >= 0 && !p.Land) is { } target
                && Mana.Pay(BeamMeUp, effectLife: GoldfishCastForecast.LifeLoss(this, resupply)) && TakeFromGraveyard(resupply))
            {
                ReturnToHand(target);
                Cast(resupply);
                TakeFromGraveyard(resupply);
            }
        }
    }

    /// <summary>Spends a land and the spell's actual mana cost for the stationed Broodship.</summary>
    private void RecastWithBroodship(Permanent source)
    {
        if (Graveyard.Count == 0 || !Board.Exists(static p => p.Land))
        {
            return;
        }

        foreach (int id in Graveyard.ToArray())
        {
            var card = Card(id);
            if (card.IsLand || !card.IsPermanent || !MayCast(id) || !Mana.Pay(CostToPay(id, out int tax), tax, effectLife: GoldfishCastForecast.LifeLoss(this, id)))
            {
                continue;
            }

            var land = Board.Find(static p => p.Land && p.Tapped) ?? Board.Find(static p => p.Land);
            if (land is not null && TakeFromGraveyard(id))
            {
                source.LastHistoricPlayTurn = Driver.Turn;
                Remove(land);
                Cast(id);
            }
            return;
        }
    }

    /// <summary>Chooses a newly arrived creature first, then the most powerful remaining creature.</summary>
    private void EquipCrew(Permanent source)
    {
        var target = Board.Where(p => p.Creature).OrderByDescending(p => p.Entered).ThenByDescending(p => p.Power).FirstOrDefault();
        if (target is null || target == _equippedCreature && SpockHaste(target))
        {
            return;
        }

        if (source.Card.Name == Greaves || Mana.Pay(OneManaForCrew))
        {
            _equippedCreature = target;
            _equippedBoots = source;
        }
    }

    /// <summary>Spends only actual +1/+1 counters on creatures and keeps charge counters intact.</summary>
    private void SpendCrewCounters()
    {
        if (_remaining == 0 || Board.Where(p => p.Creature).Sum(p => p.PowerCounters) < 3 || !Mana.Pay(OneManaForCrew))
        {
            return;
        }

        int remaining = 3;
        foreach (var creature in Board)
        {
            if (creature.Creature)
            {
                int paid = Math.Min(remaining, creature.PowerCounters);
                creature.PowerCounters -= paid;
                creature.Power -= paid;
                remaining -= paid;
            }
        }
        Draw(1);
    }

    /// <summary>Fires Dawnsire once for declaring attackers, even when several creatures attack.</summary>
    internal void AttackSpock(Permanent attacker)
    {
        if (_dawnsireAttack != Driver.Turn && Board.Exists(static p => p.Card.Name == "Dawnsire, Sunstar Dreadnought" && p.Charge >= 10))
        {
            _dawnsireAttack = Driver.Turn;
            RemoveFleetTarget(damage: true);
        }
    }

    /// <summary>Creates the tapped and attacking Spacecraft Illusion and fires token-entry listeners.</summary>
    internal Permanent StargazerToken()
    {
        var token = new Permanent(Illusion, -1, Driver.Turn, false, true, 4, Driver.OwnTurns) { LeavesAfterCombat = true };
        int extraFood = TookFoodReplacementCount;
        Board.Add(token);
        CreatureTokenEntered(token, extraFood);
        return token;
    }

    /// <summary>Adds one attacking token per declared Stargazer after declaring attackers.</summary>
    internal void AddStargazerAttackers(HashSet<Permanent> attackers)
    {
        int ships = attackers.Count(static p => p.Card.Name == Stargazer && !p.Removed);
        for (int i = 0; i < ships; i++)
        {
            attackers.Add(StargazerToken());
        }
    }

    /// <summary>Exiles the remaining temporary Illusions without firing death abilities.</summary>
    internal void EndStargazerCombat()
    {
        for (int i = Board.Count - 1; i >= 0; i--)
        {
            if (ReferenceEquals(Board[i].Card, Illusion))
            {
                RemoveFromBoard(Board[i]);
            }
        }
    }

    /// <summary>Applies Prometheus to opponents other than its defender and pays for optional Borg tokens.</summary>
    internal void CombatSpock(Permanent attacker, int damage, int? defendingPosition)
    {
        if (damage <= 0)
        {
            return;
        }

        if (attacker.Card.Name == "U.S.S. Prometheus, Prototype" && attacker.Charge >= 8
            && defendingPosition is int defended && Driver is TableGame.Seat seat)
        {
            var changes = seat.Game.Seats.Where(rival => rival.Loss is null && rival != seat && rival.Position != defended)
                .Select(rival => new TableGame.LifeChange(rival.Position, -damage, seat.Position, TableLossCause.Combat)).ToArray();
            seat.Game.ApplyLifeBatch(changes);
        }

        if (!Driver.Finished && attacker.Artifact && Board.Exists(static p => p.Card.Name == "Antagonist Incorporator")
            && Mana.Pay(OneManaForCrew))
        {
            var borg = Illusion with { Name = "Borg", Power = 1, Toughness = 1, HasFlying = false, Types = CardType.Creature | CardType.Artifact };
            var token = new Permanent(borg, -1, Driver.Turn, false, false, 1, Driver.OwnTurns);
            int extraFood = TookFoodReplacementCount;
            Board.Add(token);
            CreatureTokenEntered(token, extraFood);
        }
    }
}
