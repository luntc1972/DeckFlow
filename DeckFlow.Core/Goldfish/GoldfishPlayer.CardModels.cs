using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Dispatches card-specific events alongside the general Oracle effects.</summary>
internal sealed partial class GoldfishPlayer
{
    private readonly GoldfishDeckFacts _models;
    internal bool HasManaModels => _models.HasManaModels;
    internal bool HasSpockModels => _models.HasSpockModels;
    private int _modelDraws;
    private int _lastModelDrawTurn = -1;
    private int _modelLifeGained;
    private int _lastLifeGainTurn = -1;
    private bool _dispatchingDraw;
    private Queue<(int Count, bool Second)>? _nestedDraws;

    /// <summary>Exact lines that card-specific simulation leaves open to user readings.</summary>
    /// <remarks>Keep partially modeled lines and other modes of a modeled choice out of this list.</remarks>
    internal static IReadOnlyList<(string Card, string Line)> OpenLines { get; } =
    [
        ("Animate Dead", "Enchanted creature gets -1/-0."),
        ("City of Death", "I — Create a Treasure token."),
        ("Genesis Device", "{3}{G}{G}, {T}, Sacrifice Genesis Device: Sacrifice any number of lands you control, then search your library for up to that many land cards, put them onto the battlefield tapped, then shuffle. Activate only as a sorcery."),
        ("Gleaming Splendor", "{2}{W}: Two target players each draw a card."),
        ("K'rrik, Son of Yawgmoth", "Whenever you cast a black spell, put a +1/+1 counter on K'rrik."),
        ("Minas Tirith", "{1}{W}, {T}: Draw a card. Activate only if you attacked with two or more creatures this turn."),
        ("Seven of Nine, Unassimilated", "{6}{U}: Seven of Nine's base power and toughness become 7/9. Activate only if you control seven or more differently named lands."),
        ("Spot, Felis catus", "{4}, Sacrifice a Food: Destroy target artifact."),
        ("Starscape Cleric", "This creature can't block."),
        ("Storm-Kiln Artist", "This creature gets +1/+0 for each artifact you control."),
        ("The Cabbage Merchant", "Tap two untapped Foods you control: Add one mana of any color."),
        ("Thousand Moons Smithy // Barracks of the Thousand", "At the beginning of your first main phase, you may tap five untapped artifacts and/or creatures you control. If you do, transform Thousand Moons Smithy."),
        ("Thousand Moons Smithy // Barracks of the Thousand", "{T}: Add {W}."),
        ("Thousand Moons Smithy // Barracks of the Thousand", "Whenever you cast an artifact or creature spell using mana produced by Barracks of the Thousand, create a white Gnome Soldier artifact creature token with"),
    ];

    /// <summary>Lines open to readings in one-deck runs because their native effects need real opponents.</summary>
    internal static IReadOnlyList<(string Card, string Line)> TableOnlyLines { get; } =
    [
        ("Antagonist Incorporator", "Artifact creatures you control have"),
        ("Archivist of Oghma", "Whenever an opponent searches their library, you gain 1 life and draw a card."),
        ("Authority of the Consuls", "Whenever a creature an opponent controls enters, you gain 1 life."),
        ("Esper Sentinel", "Whenever an opponent casts their first noncreature spell each turn, draw a card unless that player pays {X}, where X is this creature's power."),
        ("Gleaming Splendor", "Whenever an opponent draws their second card each turn, you create a Treasure token."),
        ("Kambal, Consul of Allocation", "Whenever an opponent casts a noncreature spell, that player loses 2 life and you gain 2 life."),
        ("Rhystic Study", "Whenever an opponent casts a spell, you may draw a card unless that player pays {1}."),
        ("Sheoldred, the Apocalypse", "Whenever an opponent draws a card, they lose 2 life."),
        ("Smothering Tithe", "Whenever an opponent draws a card, that player may pay {2}. If the player doesn't, you create a Treasure token."),
        ("The Cabbage Merchant", "Whenever an opponent casts a noncreature spell, create a Food token."),
        ("The Queen of Dale", "Whenever an opponent casts their first noncreature spell each turn, you recruit."),
        ("The Theorist, Jace Beleren", "At the beginning of each opponent's draw step, you draw a card."),
        ("U.S.S. Prometheus, Prototype", "8+ | Multivector Assault Mode — Whenever U.S.S. Prometheus deals combat damage to an opponent, it deals that much damage to each other opponent."),
        ("Walking Ballista", "Remove a +1/+1 counter from this creature: It deals 1 damage to any target."),
        ("Walking Ballista", "This creature enters with X +1/+1 counters on it."),
    ];

    /// <summary>Checks whether card-specific simulation already plays this Oracle line in this mode.</summary>
    internal static bool PlaysLine(GoldfishCard card, GoldfishOracleLine line, bool table) =>
        card.SimulationNote is not null && !OpenLines.Contains((card.Name, line.Text))
            && (table || !TableOnlyLines.Contains((card.Name, line.Text)));

    /// <summary>Describes specialized behavior separately from text recognized by the line parser.</summary>
    internal static string? ModelFor(string name) => SpockModel(name) ?? DoctorModel(name) ?? RalModel(name)
        ?? CounselModel(name) ?? ManaModel(name) ?? LandModel(name) ?? TableGame.InteractionModel(name);

    /// <summary>Visits opponents still in the game, using seat order for deterministic choices.</summary>
    private IEnumerable<TableGame.Seat> LiveRivals()
    {
        if (Driver is TableGame.Seat self)
        {
            foreach (var rival in self.Game.Seats)
            {
                if (rival != self && rival.Loss is null)
                {
                    yield return rival;
                }
            }
        }
    }

    /// <summary>Processes upkeep and opposing turn triggers before the draw step.</summary>
    private void StartCardModels()
    {
        if (_models.HasLandModels)
        {
            UpkeepLandModels();
        }
        if (_models.HasDoctorModels)
        {
            UpkeepDoctor();
        }
        if (_models.HasRalModels)
        {
            UpkeepRal();
        }
        if (_models.HasSpockModels)
        {
            UpkeepSpock();
        }
        if (_models.HasCounselModels)
        {
            UpkeepCounsel();
        }
        foreach (var seat in LiveRivals())
        {
            if (seat.Player._models.HasRalModels)
            {
                seat.Player.OpponentTurnRal();
            }
        }
    }

    /// <summary>Gets total life gained in the current turn.</summary>
    internal int LifeGainedThisTurn => _lastLifeGainTurn == Driver.Turn ? _modelLifeGained : 0;

    /// <summary>Records life gained this turn separately from the net life change.</summary>
    internal void RecordModelLifeGain(int amount)
    {
        if (_lastLifeGainTurn != Driver.Turn)
        {
            _lastLifeGainTurn = Driver.Turn;
            _modelLifeGained = 0;
        }
        _modelLifeGained += amount;
    }

    /// <summary>Processes the end step before temporary effects expire.</summary>
    private void EndCardModels()
    {
        if (_models.HasCounselModels)
        {
            EndCounsel();
        }
    }

    /// <summary>Tracks actual non-opening draws, including crossing the second draw in a batch.</summary>
    private void DrawCardModels(int count)
    {
        if (_lastModelDrawTurn != Driver.Turn)
        {
            _lastModelDrawTurn = Driver.Turn;
            _modelDraws = 0;
        }
        bool second = _modelDraws < 2 && _modelDraws + count >= 2;
        _modelDraws += count;
        if (_dispatchingDraw)
        {
            (_nestedDraws ??= new()).Enqueue((count, second));
            return;
        }

        _dispatchingDraw = true;
        try
        {
            do
            {
                if (_models.HasRalModels)
                {
                    DrawRal(count);
                }
                if (Driver is TableGame.Seat self)
                {
                    foreach (var rival in self.Game.Seats)
                    {
                        if (rival != self && rival.Loss is null && rival.Player._models.HasCounselModels)
                        {
                            rival.Player.OpponentDrawCounsel(self, count, second);
                        }
                    }
                }
                if (_nestedDraws is null || !_nestedDraws.TryDequeue(out var next))
                {
                    break;
                }
                (count, second) = next;
            } while (!Driver.Finished);
        }
        finally
        {
            _dispatchingDraw = false;
        }
    }

    /// <summary>Processes spell-cast triggers after payment, including reactions from other players.</summary>
    private void CastCardModels(int id)
    {
        if (_models.HasDoctorModels)
        {
            CastDoctor(id);
        }
        if (_models.HasSpockModels)
        {
            CastSpock(id);
        }
        if (_models.HasRalModels)
        {
            CastRal(id);
        }
        if (_models.HasCounselModels)
        {
            CastCounsel(id);
        }
        if (Driver is not TableGame.Seat self)
        {
            return;
        }

        foreach (var seat in self.Game.Seats)
        {
            if (seat == self || seat.Loss is not null)
            {
                continue;
            }
            var other = seat.Player;
            if (other._models.HasDoctorModels)
            {
                other.OpponentCastDoctor(Card(id));
            }
            if (other._models.HasSpockModels)
            {
                other.OpposingCastSpock(Card(id));
            }
            if (other._models.HasRalModels && SpellsCastThisTurn == 2)
            {
                other.OpponentSecondSpellRal();
            }
            if (other._models.HasCounselModels)
            {
                other.OpponentCastCounsel(self, Card(id));
            }
        }
    }

    /// <summary>Processes one battlefield entry, including land plays.</summary>
    private void EnterCardModels(Permanent permanent)
    {
        if (permanent.Land && _models.HasLandModels)
        {
            EnterLandModel(permanent);
        }
        if (_models.HasDoctorModels)
        {
            EnterDoctor(permanent);
        }
        if (_models.HasRalModels)
        {
            EnterRal(permanent);
        }
        if (permanent.Creature || permanent.Artifact)
        {
            if (Driver is TableGame.Seat self)
            {
                foreach (var seat in self.Game.Seats)
                {
                    if (seat.Loss is null && seat.Player._models.HasCounselModels)
                    {
                        seat.Player.EnterCounsel(permanent, seat != self);
                    }
                }
            }
            else if (_models.HasCounselModels)
            {
                EnterCounsel(permanent, false);
            }
        }
    }

    /// <summary>Records specialized death events after all cards in the batch have moved.</summary>
    private void LeaveCardModels(Permanent permanent)
    {
        if (_models.HasSpockModels)
        {
            LeaveSpock(permanent);
        }
        if (_models.HasCounselModels)
        {
            LeaveCounsel(permanent);
        }
    }

    /// <summary>Applies supplemental resolution effects before recording spent spells.</summary>
    private void ResolveCardModels(int id, Permanent? source, bool free)
    {
        if (HasManaModels)
        {
            ResolveManaModel(id, source, free);
        }
        if (_models.HasDoctorModels)
        {
            ResolveDoctor(id, source);
        }
        if (_models.HasSpockModels)
        {
            ResolveSpock(id, source);
        }
        if (_models.HasRalModels)
        {
            ResolveRal(id, source);
        }
        if (_models.HasCounselModels)
        {
            ResolveCounsel(id, source);
        }
        if (source is null && Card(id).IsInstantOrSorcerySpell && Card(id).Name != "Teferi's Protection")
        {
            RecordGraveyardCard(id);
        }
    }

    /// <summary>Runs activated abilities with the remaining main-phase resources.</summary>
    internal void ActivateCardModels()
    {
        if (_models.HasLandModels)
        {
            ActivateLandModels();
        }
        if (_models.HasDoctorModels)
        {
            ActivateDoctor();
        }
        if (_models.HasSpockModels)
        {
            ActivateSpock();
        }
        if (_models.HasRalModels)
        {
            ActivateRal();
        }
        if (_models.HasCounselModels)
        {
            ActivateCounsel();
        }
    }

    /// <summary>Applies combat-start effects before attackers are chosen.</summary>
    internal void StartModelCombat()
    {
        if (_models.HasRalModels)
        {
            BeforeCombatRal();
        }
    }
}
