using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Resolves the historic, artifact and library abilities used by the Fourth Doctor pilot.</summary>
internal sealed partial class GoldfishPlayer
{
    private const string GandalfWhite = "Gandalf the White";
    private const string DoctorSmithy = "Thousand Moons Smithy // Barracks of the Thousand";
    private const string DoctorUrza = "Urza, Lord High Artificer";
    private const string DoctorFoodEngine = "The Cabbage Merchant";
    private const string DoctorSpot = "Spot, Felis catus";
    private const string DoctorTop = "Sensei's Divining Top";
    private const string DoctorSeven = "Seven of Nine, Unassimilated";
    private const string DoctorJadzia = "Jadzia Dax, Living Legacy";
    private const string DoctorGnome = "Gnome Soldier";
    private const string DoctorConstruct = "Construct";
    private static readonly Cost TransmuteCost = new() { Generic = 1, Symbols = [new(ManaColor.Blue), new(ManaColor.Blue)] };
    private int _doctorActivatedTurn = -1;
    private int _doctorFlashTurn = -1;

    /// <summary>Reports the supported part of each profile separately from full Oracle text coverage.</summary>
    internal static string? DoctorModel(string name) => name switch
    {
        "City of Death" => "Copies an available non-Saga resource or scaled artifact token in chapters II–VI.",
        "Finale of Devastation" => "Pays X from spare mana to recruit a creature, with the team bonus at ten.",
        GandalfWhite => "Additional creature entry triggers for legends and artifacts, plus reactive flash.",
        "High Fae Trickster" => "May cast a permanent in response to an opponent's spell.",
        DoctorJadzia => "Adds a counter and produces green mana at the first main phase.",
        "Nature's Rhythm" => "Pays X from spare mana to recruit a creature from the library.",
        "Oko, Thief of Crowns" => "Uses +2 to create Food once per turn.",
        "Samwise Gamgee" => "Trades three Foods to recover a historic card.",
        DoctorTop => "Orders the best of the top three first and can exchange itself for a draw.",
        DoctorSeven => "Draws and conditionally discards based on differently named lands.",
        DoctorSpot => "Creates Food for nontoken legendary entries, including itself.",
        "Sylvan Library" => "Buys up to two extra cards above the pilot's life reserve.",
        "Teshar, Ancestor's Apostle" => "Returns a small creature on a historic cast.",
        DoctorFoodEngine => "Makes Food for opposing noncreature spells and sacrifices Food when hit.",
        DoctorSmithy => "Makes a Gnome Soldier scaled by the artifact and creature count.",
        DoctorUrza => "Creates a scaled Construct and can spend five mana for top-library access.",
        "Walking Ballista" => "Table play supports paid counters and lethal counter damage.",
        "Smothering Tithe" => "Uses the native opposing draw tax and Treasure event.",
        "Muddle the Mixture" => "Transmutes for a card with mana value two.",
        "Drift of Phantasms" => "Transmutes for a card with mana value three.",
        _ => null,
    };

    /// <summary>Checks for a current source without treating a modal land back as its front.</summary>
    private bool ControlsDoctorCard(string name) => Board.Exists(p => !p.Land && p.Card.Name == name);

    /// <summary>Handles nontoken entries after the permanent has joined the board.</summary>
    internal void EnterDoctor(Permanent permanent)
    {
        bool legend = permanent.Card.IsLegendary && !permanent.Land;
        bool doubled = (legend || permanent.Artifact) && ControlsDoctorCard(GandalfWhite);
        if (legend && permanent.Id >= 0 && ControlsDoctorCard(DoctorSpot))
        {
            MakeTokens(GoldfishTokenType.Food, doubled ? 2 : 1);
        }

        if (doubled && permanent.Creature && !permanent.Removed)
        {
            QueueCreatureEntered(permanent, permanent.Id < 0);
            ResolveTriggers();
        }
    }

    /// <summary>Creates the artifact creature supplied by each factory's entry ability.</summary>
    internal void ResolveDoctor(int id, Permanent? source)
    {
        if (source?.Card.Name != DoctorSmithy)
        {
            return;
        }

        const string token = DoctorGnome;
        MakeDoctorConstruct(token);
        if (ControlsDoctorCard(GandalfWhite))
        {
            MakeDoctorConstruct(token);
        }
    }

    /// <summary>Creates a distinct artifact creature and publishes creature and token events.</summary>
    private void MakeDoctorConstruct(string name)
    {
        var token = new GoldfishCard { Name = name, IsPermanent = true, IsCreature = true, Types = CardType.Creature | CardType.Artifact };
        var creature = new Permanent(token, -1, Driver.Turn, false, false, 0, Driver.OwnTurns)
        {
            ScalingController = this,
        };
        Board.Add(creature);
        CreatureEntered(creature, isToken: true);
    }

    /// <summary>Resolves Teshar before the historic spell resolves.</summary>
    internal void CastDoctor(int id)
    {
        if (!Card(id).IsHistoric || !ControlsDoctorCard("Teshar, Ancestor's Apostle"))
        {
            return;
        }

        int target = TesharTarget();
        if (target >= 0 && TakeFromGraveyard(target))
        {
            Resolve(target);
        }
    }

    private int TesharTarget() => DoctorChoice(Graveyard, static card => card.IsCreature && card.ManaValue <= 3);

    /// <summary>Prioritizes modeled combo pieces and breaks ties by mana value.</summary>
    private int DoctorChoice(IReadOnlyList<int> cards, Func<GoldfishCard, bool> eligible)
    {
        int best = -1;
        double score = -1;
        foreach (int id in cards)
        {
            var card = Card(id);
            double value = card.ManaValue + (Policy.IsPiece(id) ? 100 : 0);
            if (value > score && eligible(card))
            {
                best = id;
                score = value;
            }
        }

        return best;
    }

    private const int DoctorSearchMaxX = 100;

    private static bool IsDoctorBattlefieldTutor(string name) => name is "Finale of Devastation" or "Nature's Rhythm";

    /// <summary>Uses the largest payable X for the two creature tutors and respects free casts at X zero.</summary>
    private bool TryDoctorSearch(int id, bool free)
    {
        string name = Card(id).Name;
        bool finale = name == "Finale of Devastation";
        if (!IsDoctorBattlefieldTutor(name))
        {
            return false;
        }

        int x = free ? 0 : Math.Min(Mana.Available, DoctorSearchMaxX);
        while (x > 0 && !Mana.Pay(new Cost { Generic = x }))
        {
            x--;
        }

        bool Eligible(GoldfishCard card) => card.IsCreature && card.ManaValue <= x;
        int target = DoctorChoice(Library.ToArray(), Eligible);
        int buried = finale ? DoctorChoice(Graveyard, Eligible) : -1;
        if (buried >= 0 && (target < 0 || (Policy.IsPiece(buried) && !Policy.IsPiece(target))))
        {
            if (TakeFromGraveyard(buried))
            {
                Resolve(buried);
            }
        }
        else
        {
            if (target >= 0)
            {
                SetAside(Library.IndexOf(target));
            }
            Shuffle(searchedLibrary: true);
            if (target >= 0)
            {
                Resolve(target);
            }
        }

        if (finale && x >= 10)
        {
            foreach (var creature in Board.Where(p => p.Creature))
            {
                creature.TemporaryPower += x;
                creature.TemporaryToughness += x;
                if (!Ready(creature))
                {
                    creature.SetFace(creature.Card with { HasHaste = true });
                }
            }
        }
        return true;
    }

    /// <summary>Uses Sylvan Library's optional draw only when both cards and life can be spent safely.</summary>
    internal void UpkeepDoctor()
    {
        if (ControlsDoctorCard("Sylvan Library"))
        {
            int count = Math.Min(Math.Max(0, Library.Length - 1), Driver.Life > 16 ? 2 : Driver.Life > 12 ? 1 : 0);
            if (count > 0)
            {
                Draw(count, lifeLoss: count * 4);
            }
        }
    }

    /// <summary>Handles first-main abilities once per owner turn.</summary>
    internal void MainDoctor()
    {
        foreach (var permanent in Board.ToArray())
        {
            if (permanent.Land || permanent.Removed || Driver.Finished)
            {
                continue;
            }

            switch (permanent.Card.Name)
            {
                case DoctorJadzia:
                    GoldfishEffects.AddPowerCounters(this, permanent, 1);
                    Mana.Float(new Mana(ManaColor.Green, permanent.PowerCounters));
                    break;
                case DoctorSeven:
                    Draw(1);
                    if (Policy.DistinctLandNames() < 5)
                    {
                        DiscardCards(1);
                    }
                    break;
                case "City of Death":
                    int age = Driver.OwnTurns - permanent.EnteredOnOwnerTurn;
                    if (age is >= 1 and <= 5)
                    {
                        CopyDoctorToken();
                        if (age == 5 && !permanent.Removed)
                        {
                            Remove(permanent);
                        }
                    }
                    break;
            }
        }
    }

    /// <summary>Prefers a scaling creature token when available, otherwise copies a resource token.</summary>
    private void CopyDoctorToken()
    {
        var token = Board.Find(p => p.Id < 0 && p.Card.Name is DoctorConstruct or DoctorGnome);
        if (token is not null)
        {
            MakeDoctorConstruct(token.Card.Name);
            return;
        }

        foreach (var type in Enum.GetValues<GoldfishTokenType>())
        {
            if (ResourceTokenCount(type) > 0)
            {
                MakeTokens(type, 1);
                return;
            }
        }
    }

    /// <summary>Responds to opposing casts at most once a turn while preserving ordinary payment and answers.</summary>
    internal void OpponentCastDoctor(GoldfishCard card)
    {
        if (!card.IsCreature && ControlsDoctorCard(DoctorFoodEngine))
        {
            MakeTokens(GoldfishTokenType.Food, 1);
        }

        bool anyPermanent = ControlsDoctorCard("High Fae Trickster");
        if (_doctorFlashTurn == Driver.Turn || (!anyPermanent && !ControlsDoctorCard(GandalfWhite)) || Driver.Finished)
        {
            return;
        }

        foreach (int id in Hand)
        {
            var response = Card(id);
            if (!response.IsPermanent || response.IsLand || !response.CastingCost.IsPayable || response.CastingCost.HasX
                || (!anyPermanent && !response.IsLegendary && !response.Types.HasFlag(CardType.Artifact))
                || !MayCast(id) || !Mana.Pay(CostToPay(id, out int tax), tax, effectLife: GoldfishCastForecast.LifeLoss(this, id)))
            {
                continue;
            }

            _doctorFlashTurn = Driver.Turn;
            Cast(id);
            break;
        }
    }

    /// <summary>Each creature that connects makes the Merchant sacrifice one available Food.</summary>
    internal void DamagedDoctor()
    {
        if (ControlsDoctorCard(DoctorFoodEngine))
        {
            TrySacrificeTokens(GoldfishTokenType.Food, 1);
        }
    }

    /// <summary>Spends spare mana or resources on supported main-phase options once per turn.</summary>
    internal void ActivateDoctor()
    {
        if (_doctorActivatedTurn == Driver.Turn || Driver.Finished)
        {
            return;
        }

        _doctorActivatedTurn = Driver.Turn;
        Transmute("Drift of Phantasms", 3);
        Transmute("Muddle the Mixture", 2);
        foreach (var source in Board.ToArray())
        {
            if (Driver.Finished || source.Removed || source.Land)
            {
                continue;
            }

            switch (source.Card.Name)
            {
                case "Oko, Thief of Crowns":
                    source.LoyaltyCounters += 2;
                    MakeTokens(GoldfishTokenType.Food, 1);
                    break;
                case "Samwise Gamgee" when ResourceTokenCount(GoldfishTokenType.Food) >= 3:
                    int target = DoctorChoice(Graveyard, c => c.IsHistoric);
                    if (target >= 0 && TrySacrificeTokens(GoldfishTokenType.Food, 3) && TakeFromGraveyard(target))
                    {
                        Hand.Add(target);
                    }
                    break;
                case DoctorTop:
                    UseDoctorTop(source);
                    break;
                case DoctorUrza when TopCard >= 0 && (!Driver.ChecksCastingRestrictions || CanCastFromLibrary())
                    && Mana.Pay(new Cost { Generic = 5 }):
                    Shuffle(searchedLibrary: false);
                    int id = TopCard;
                    if (id >= 0 && !Card(id).IsLand && Policy.WantsFreeCast(id, Card(id)))
                    {
                        Cast(id, free: true, fromTop: true);
                    }
                    if (id >= 0 && TopCard == id)
                    {
                        RemoveTop();
                    }
                    break;
            }
        }
    }

    /// <summary>Checks whether a possible Urza result is castable before the shuffle picks a card.</summary>
    private bool CanCastFromLibrary()
    {
        foreach (int id in Library)
        {
            if (!Card(id).IsLand && MayCast(id, fromTop: true))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Put a priority spell first. Use the tap ability to draw a combo piece when available.</summary>
    private void UseDoctorTop(Permanent top)
    {
        if (Library.Length == 0)
        {
            return;
        }

        if (Mana.Pay(new Cost { Generic = 1 }))
        {
            int best = _remaining - 1;
            for (int i = best; i >= Math.Max(0, _remaining - 3); i--)
            {
                int id = _library[i];
                RecordSlotAccess(id);
                if (Policy.Score(id, Card(id)) > Policy.Score(_library[best], Card(_library[best])))
                {
                    best = i;
                }
            }

            SwapLibraryCards(best, _remaining - 1);
        }

        if (!top.Tapped && Policy.IsPiece(TopCard) && (!top.Creature || Ready(top)))
        {
            Tap(top);
            Draw(1);
            if (!top.Removed)
            {
                RemoveFromBoard(top);
                if (top.Id >= CommanderCount)
                {
                    PutOnTop(top.Id);
                }
            }
        }
    }

    /// <summary>Transmute discards the card rather than casting it, then shuffles after the search.</summary>
    private void Transmute(string name, int manaValue)
    {
        int index = Hand.FindIndex(id => Card(id).Name == name);
        if (index < 0 || Driver.Finished)
        {
            return;
        }

        int target = DoctorChoice(Library.ToArray(), card => card.ManaValue == manaValue);
        if (target < 0 || !Mana.Pay(TransmuteCost))
        {
            return;
        }

        DiscardCard(Hand[index]);
        int slot = Library.IndexOf(target);
        if (slot >= 0 && !Driver.Finished)
        {
            SetAside(slot);
            Hand.Add(target);
            Shuffle(searchedLibrary: true);
        }
    }
}
