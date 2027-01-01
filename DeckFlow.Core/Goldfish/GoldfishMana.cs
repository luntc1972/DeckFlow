using System.Runtime.InteropServices;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Tracks floating mana and evaluates payments from the pilot's current sources.</summary>
internal sealed partial class GoldfishMana(GoldfishPlayer player)
{
    /// <summary>Caps alternate ritual attempts because every pilot decision can run this search.</summary>
    private const int RitualSearchStepLimit = 512;

    /// <summary>The payment used to check whether a reserve is affordable by itself.</summary>
    private static readonly Cost NoCost = new();

    private const ManaColor GenericConvoke = (ManaColor)64;
    private static readonly Mana UrzaMana = new(ManaColor.Blue, 1) { UrzaTap = true };
    internal const ManaColor AnyColor = ManaColor.White | ManaColor.Blue | ManaColor.Black | ManaColor.Red | ManaColor.Green;

    private Mana[] _sources = new Mana[104];
    private GoldfishPlayer.Permanent?[] _owners = new GoldfishPlayer.Permanent?[104];
    private int[] _spent = new int[104];
    private bool[] _talismanSources = new bool[104];
    private Mana[] _talismanUsed = [];
    private int[] _talismanAssigned = [];
    private readonly List<Mana> _floating = [];
    private int _sourceCount;
    private bool _usesConditionalMana;
    private bool _hasLegendaryColorChoice;
    private bool _paidWithLegendaryMana;

    /// <summary>Preserves the initial forecast sources for the alternate search.</summary>
    private RitualScratch? _ritualStart;

    /// <summary>Preserves the failed hand-order forecast if the alternate search exhausts its options.</summary>
    private RitualScratch? _ritualFailure;

    /// <summary>Reuses a payment snapshot at each depth of the alternate search.</summary>
    private readonly List<RitualScratch> _ritualBranches = [];

    /// <summary>Holds eligible rituals in hand order for the alternate search.</summary>
    private readonly List<RitualCandidate> _ritualCandidates = [];

    /// <summary>Tracks the previous copy of each ritual while collecting candidates.</summary>
    private readonly Dictionary<string, int> _lastRitualCopies = new(StringComparer.Ordinal);

    /// <summary>Reuses the ordered Culling victims for all branches of the current forecast.</summary>
    private List<GoldfishPlayer.Permanent>? _ritualVictims;

    /// <summary>Whether source owners must follow mana through the current forecast.</summary>
    private bool _trackRitualVictims;

    /// <summary>Identifies the plan whose pending payoff pieces are retained for draw-tax checks.</summary>
    private List<int>? _ritualPendingPlan;

    /// <summary>Reuses storage for the combo pieces whose costs can change after ritual payments.</summary>
    private List<int>? _ritualPendingPieces;

    /// <summary>Reuses the symbol buffer for repriced combo pieces.</summary>
    private List<Symbol>? _ritualPayoffSymbols;

    private GoldfishPlayer.Permanent? _drumCreature;
    private RitualTaxPayment? _ritualTaxPayment;
    internal int PaidColorCount { get; private set; }

    internal int Treasure
    {
        get => player.TokenCount(GoldfishTokenType.Treasure);
        set => player.SetTokenCount(GoldfishTokenType.Treasure, value);
    }

    /// <summary>Adds produced mana to the pool when the amount is positive.</summary>
    internal void Float(Mana mana)
    {
        if (mana.Amount > 0)
        {
            _floating.Add(mana);
        }
    }

    /// <summary>Clears unspent mana and other phase-scoped payment state.</summary>
    internal void ClearFloating()
    {
        _floating.Clear();
        _paidWithLegendaryMana = false;
    }

    /// <summary>Carries supported mana-granted protection from payment onto the spell on the stack.</summary>
    internal GoldfishCard ApplyPaidSpellProtection(GoldfishCard spell, bool free = false)
    {
        bool protectedByPayment = _paidWithLegendaryMana;
        _paidWithLegendaryMana = false;
        return protectedByPayment && !free && spell.IsLegendary ? TableCounterspell.WithCounterProtection(spell) : spell;
    }

    internal int Available
    {
        get
        {
            Refresh();
            return Total();
        }
    }

    /// <summary>Checks whether adding a hypothetical source would enable a currently unaffordable cost.</summary>
    internal bool Enables(Cost cost, Mana source, int tax)
    {
        Refresh();
        int life = (int)Math.Ceiling(player.Driver.Life) - 1;
        if (cost.Generic + cost.Symbols.Count + tax > Total() + source.Amount
            || CanPayWithUrzaOption(cost, tax, null, life, _sourceCount, false))
        {
            return false;
        }

        Add(source);
        return CanPayWithUrzaOption(cost, tax, null, life, _sourceCount, false);
    }

    /// <summary>Tests or commits a mana payment, accounting for tax, life, convoke, and reserves.</summary>
    internal bool Pay(Cost cost, int tax = 0, bool spend = true, Cost? reserve = null, ReadOnlySpan<int> unavailable = default,
        int effectLife = 0, bool convoke = false, bool persistentReserve = true, bool untappedOnly = false,
        bool allowReadyConvoke = false, Span<int> manaLeft = default) =>
        Pay(-1, out _, cost, tax, spend, reserve, unavailable, effectLife, convoke, persistentReserve,
            untappedOnly, allowReadyConvoke, manaLeft);

    /// <summary>Tries to pay a combo cost while keeping both the pending pieces and the answer affordable.</summary>
    internal bool PayKeepingComboAnswer(Cost cost, Cost answer, Cost? pendingCost, ReadOnlySpan<int> unavailable,
        int tax = 0, int effectLife = 0, bool spend = true) =>
        Pay(-1, out _, cost, tax, spend, reserve: answer, unavailable, effectLife, convoke: false,
            persistentReserve: true, untappedOnly: false, allowReadyConvoke: false, manaLeft: default, pendingCost);

    /// <summary>Pays a rival's draw tax from mana that is not committed to an answer or a combo.</summary>
    internal bool PayDrawTax(int amount, Cost? pendingCost, ReadOnlySpan<int> unavailable)
    {
        // The spell's color count and legendary mana protection still describe its own payment.
        int paidColorCount = PaidColorCount;
        bool paidWithLegendaryMana = _paidWithLegendaryMana;
        Cost cost = new() { Generic = amount };
        bool paid = _ritualTaxPayment is { } ritual
            ? amount <= 0 || (CanPayRitualDrawTax(cost, ritual, unavailable)
                && Pay(cost, unavailable: unavailable, persistentReserve: false))
            : PayNonRitualDrawTax(cost, pendingCost, unavailable);
        PaidColorCount = paidColorCount;
        _paidWithLegendaryMana = paidWithLegendaryMana;
        return paid;
    }

    /// <summary>Pays a draw tax while preserving any pending pieces and the current table answer.</summary>
    private bool PayNonRitualDrawTax(Cost cost, Cost? pendingCost, ReadOnlySpan<int> unavailable)
    {
        Cost? answer = player.Policy.TableReserve();
        if (pendingCost is not null && answer is not null)
        {
            if (PayKeepingComboAnswer(cost, answer, pendingCost, unavailable))
            {
                return true;
            }

            // Release the answer only when the pieces and answer were already unaffordable together.
            if (PayKeepingComboAnswer(NoCost, answer, pendingCost, unavailable, spend: false))
            {
                return false;
            }
        }

        return Pay(cost, reserve: pendingCost ?? answer, unavailable: unavailable, persistentReserve: pendingCost is null);
    }

    /// <summary>Validates X against the exact mana plan before committing either part of the cost.</summary>
    internal bool PaySweep(int id, out TableRemoval.Target target, Cost cost, int tax, bool spend, Cost? reserve,
        int effectLife, bool convoke, Span<int> manaLeft = default) =>
        Pay(id, out target, cost, tax, spend, reserve, default, effectLife, convoke, true, false, false, manaLeft);

    /// <summary>Plans the payment once so the forecast and the spending use the same mana sources.</summary>
    private bool Pay(int sweepId, out TableRemoval.Target sweep, Cost cost, int tax, bool spend, Cost? reserve,
        ReadOnlySpan<int> unavailable, int effectLife, bool convoke, bool persistentReserve, bool untappedOnly,
        bool allowReadyConvoke, Span<int> manaLeft, Cost? pendingComboCost = null)
    {
        sweep = default;
        if (spend && sweepId < 0)
        {
            _paidWithLegendaryMana = false;
        }

        if (effectLife > 0 && player.Driver.Life <= effectLife)
        {
            return false;
        }

        int life = (int)Math.Ceiling(player.Driver.Life) - 1 - effectLife;
        bool keepsReserveUntapped = persistentReserve && player.Driver.KeepsReserveUntapped;
        bool tapTreasures = CanTapTokenMana && Treasure > 0;
        int manaSources = PreparePayment(unavailable, convoke, untappedOnly, allowReadyConvoke, tapTreasures);
        if (!CanPayWithUrzaOption(cost, tax, reserve, life, manaSources, keepsReserveUntapped, pendingComboCost))
        {
            if (!tapTreasures)
            {
                return false;
            }

            // Try the printed Treasure ability when preserving all Treasures could not fund the payment.
            manaSources = PreparePayment(unavailable, convoke, untappedOnly, allowReadyConvoke, tapTreasures: false);
            if (!CanPayWithUrzaOption(cost, tax, reserve, life, manaSources, keepsReserveUntapped, pendingComboCost))
            {
                return false;
            }
        }

        int pain = player.HasManaModels ? TalismanDamage(cost, tax, life, manaSources, _floating.Count) : 0;
        if (pain > 0 && pain + cost.Life > life)
        {
            return false;
        }

        if (sweepId >= 0)
        {
            sweep = TableChosenSweep.ChooseAfterPayment(player, sweepId, player.Driver.Life - pain - cost.Life);
            if (sweep.Removal.Kind != TableRemoval.Kind.Sweep)
            {
                return false;
            }
        }

        if (!spend)
        {
            MeasureManaLeft(manaLeft, manaSources);
            return true;
        }

        PaidColorCount = player.HasManaModels ? SunburstColors(manaSources) : 0;
        _paidWithLegendaryMana = cost.LegendarySpell && _hasLegendaryColorChoice && UseLegendaryColorChoice(cost, tax, life);
        int floatingCount = _floating.Count;
        int treasureSpent = 0;
        if (_usesConditionalMana)
        {
            // Activate conditional sources before sacrificing permanents that enable them.
            for (int i = floatingCount + 1; i < manaSources; i++)
            {
                if (_spent[i] > 0 && _owners[i] is { Card.ConditionalMana: not ManaCondition.None } conditional)
                {
                    player.Tap(conditional);
                }
            }
        }
        for (int i = 0; i < _sourceCount; i++)
        {
            int used = _spent[i];
            if (used == 0)
            {
                continue;
            }

            Mana remaining = _sources[i] with { Amount = _sources[i].Amount - used };
            if (i < floatingCount)
            {
                _floating[i] = remaining;
            }
            else if (i == floatingCount)
            {
                Treasure -= used;
                treasureSpent = used;
            }
            else if (_owners[i] is { } owner)
            {
                if (i >= manaSources)
                {
                    player.Tap(owner);
                    continue;
                }

                if (!_sources[i].UrzaTap && owner.Card.Name == "Pentad Prism")
                {
                    owner.Charge -= used;
                    continue;
                }

                if (!_sources[i].UrzaTap && owner.Card.Name == "Springleaf Drum" && _drumCreature is not null)
                {
                    player.Tap(_drumCreature);
                }

                if (owner.Land && owner.Tapped && player.CanSacrificeLandForMana)
                {
                    player.Remove(owner);
                }
                else if (!_sources[i].UrzaTap && SacrificesForMana(owner))
                {
                    player.Remove(owner);
                }
                else if (owner.Card.ConditionalMana == ManaCondition.None)
                {
                    // Count a source once per payment so affordability never assumes a future untap.
                    player.Tap(owner);
                }

                Float(remaining);
            }
        }

        if (pain > 0)
        {
            player.Driver.DamageSelf(pain);
        }
        player.Driver.ChangeLife(-(double)cost.Life, checkForLoss: false);
        if (treasureSpent > 0)
        {
            player.TreasurePaymentCommitted(treasureSpent);
        }
        return true;
    }

    /// <summary>Collects sources eligible for the contemplated payment and adds supported alternatives.</summary>
    private int PreparePayment(ReadOnlySpan<int> unavailable, bool convoke, bool untappedOnly, bool allowReadyConvoke, bool tapTreasures)
    {
        Refresh(unavailable, tapTreasures);
        if (untappedOnly)
        {
            _sources.AsSpan(0, _floating.Count).Clear();
        }

        int manaSources = _sourceCount;
        if (convoke)
        {
            foreach (var creature in player.Board)
            {
                if (creature != _drumCreature && creature.Creature && !creature.Tapped && (allowReadyConvoke || player.AfterCombat || !player.Ready(creature))
                    && !unavailable.Contains(creature.Id) && Array.IndexOf(_owners, creature, 0, manaSources) < 0)
                {
                    ManaColor colors = creature.Card.CreatureColors;
                    Add(new Mana(colors == ManaColor.None ? GenericConvoke : colors, 1), creature);
                }
            }
        }

        return manaSources;
    }

    /// <summary>Tests whether discarding spare cards to Skirge would produce enough black mana without spending them.</summary>
    internal bool CanPayAfterSkirge(Cost cost, int tax = 0, Cost? reserve = null, int excluded = -1,
        ReadOnlySpan<int> unavailable = default, ReadOnlySpan<int> pending = default, int effectLife = 0)
    {
        if (!cost.IsPayable || !HasLiveSkirge())
        {
            return false;
        }

        int usable = 0;
        foreach (int id in player.Hand)
        {
            if (CanDiscardForMana(id, excluded, pending))
            {
                usable++;
            }
        }

        if (usable == 0)
        {
            return false;
        }

        Refresh(unavailable);
        int life = (int)Math.Ceiling(player.Driver.Life) - 1 - effectLife;
        bool persistent = player.Driver.KeepsReserveUntapped;
        if (life < 0 || CanPayForecastCost(cost, tax, reserve, life, persistent, _floating.Count, out _))
        {
            return false;
        }

        int index = _floating.Count;
        AddForecastFloating(new Mana(ManaColor.Black, usable), index);
        return CanPayForecastCost(cost, tax, reserve, life, persistent, index + 1, out _);
    }

    /// <summary>Chooses the least useful card that may be discarded for mana.</summary>
    private int SelectManaDiscard(int excluded, ReadOnlySpan<int> pending)
    {
        int discard = -1;
        int worst = int.MaxValue;
        foreach (int id in player.Hand)
        {
            if (CanDiscardForMana(id, excluded, pending))
            {
                int score = player.Policy.Score(id, player.Card(id));
                if (score < worst || (score == worst && player.Policy.Compare(id, discard) > 0))
                {
                    discard = id;
                    worst = score;
                }
            }
        }

        return discard;
    }

    /// <summary>Checks whether the pilot controls an active Skirge mana ability.</summary>
    private bool HasLiveSkirge() =>
        player.HasSkirgeMana && !player.Driver.Finished && player.Board.Any(permanent => !permanent.Removed
            && permanent.Card.Effects.Any(effect => effect.Kind == EffectKind.SkirgeDiscardMana && permanent.IsActive(effect)));

    /// <summary>Excludes the intended spell, pending pieces, and held answers from mana discards.</summary>
    private bool CanDiscardForMana(int id, int excluded, ReadOnlySpan<int> pending) =>
        id != excluded && !pending.Contains(id) && !player.Policy.IsPiece(id) && !GoldfishPolicy.IsHeldAnswer(player.Card(id));

    /// <summary>Checks the ritual casts and the spells they fund before any mana is spent.</summary>
    private (bool RitualsAllowed, bool PayoffAllowed) MayCastRitualPlan(List<int> plan, int excluded,
        ReadOnlySpan<int> pending, RitualProgress progress)
    {
        ReadOnlySpan<int> followup = excluded >= 0 ? stackalloc int[] { excluded } : pending;
        return player.MayCastSequence(CollectionsMarshal.AsSpan(plan), followup, RitualVictims(progress.Sacrifices));
    }

    /// <summary>Finds a sequence of rituals that can fund the target cost without committing the casts.</summary>
    internal List<int>? PlanRituals(Cost cost, int tax = 0, Cost? reserve = null,
        ReadOnlySpan<int> unavailable = default, ReadOnlySpan<int> pending = default, int excluded = -1, int effectLife = 0,
        Span<int> manaLeft = default, bool chosenSweep = false, TableRemoval.Target followupTarget = default)
    {
        if (!cost.IsPayable || !player.Hand.Any(id => player.RitualForecast(player.Card(id)).Amount > 0))
        {
            return null;
        }

        bool table = player.Driver.KeepsReserveUntapped;
        Refresh(unavailable);
        double startingLife = player.Driver.Life;
        int lifeBudget = (int)Math.Ceiling(startingLife) - 1;
        int floatingCount = _floating.Count;
        if (lifeBudget < effectLife
            || CanPayForecastCost(cost, tax, reserve, lifeBudget - effectLife, table, floatingCount, out _))
        {
            return null;
        }

        bool trackGraveyard = PrepareRitualForecast(CollectionsMarshal.AsSpan(player.Hand));
        var target = CreateRitualTarget(cost, tax, reserve, excluded, effectLife, chosenSweep, followupTarget)
            with
        { TrackGraveyard = trackGraveyard };
        var progress = new RitualProgress(lifeBudget, floatingCount, 0, 0);
        var start = (_ritualStart ??= new RitualScratch()).Save(this);
        List<int> plan = [];
        if (!TryRitualsInHandOrder(target, pending, unavailable, progress, plan))
        {
            var failed = (_ritualFailure ??= new RitualScratch()).Save(this);
            start.Restore(this);
            plan.Clear();
            if (!TryAlternateRituals(target, pending, unavailable, progress, plan, start))
            {
                failed.Restore(this);
                return null;
            }
        }

        if (target.Krrik && !pending.IsEmpty)
        {
            var pieces = _ritualPendingPieces ??= [];
            pieces.Clear();
            foreach (int id in pending)
            {
                pieces.Add(id);
            }

            _ritualPendingPlan = plan;
        }

        MeasureManaLeft(manaLeft, _sourceCount);
        return plan;
    }

    /// <summary>Preserves the previous planner's first successful sequence and payment.</summary>
    private bool TryRitualsInHandOrder(RitualTarget target, ReadOnlySpan<int> pending, ReadOnlySpan<int> unavailable,
        RitualProgress progress, List<int> plan)
    {
        foreach (int id in player.Hand)
        {
            if (id == target.Excluded || pending.Contains(id))
            {
                continue;
            }

            GoldfishCard card = player.Card(id);
            if (!TryApplyRitual(id, card, player.RitualForecast(card), target, unavailable, progress, out progress))
            {
                continue;
            }

            plan.Add(id);
            if (CanPayAfterRituals(target, pending, progress))
            {
                return MayCastRitualPlan(plan, target.Excluded, pending, progress).PayoffAllowed;
            }
        }

        return false;
    }

    /// <summary>Checks one ritual's costs and moves its forecast mana into the scratch pool.</summary>
    private bool TryApplyRitual(int id, GoldfishCard card, Mana output, RitualTarget target, ReadOnlySpan<int> unavailable,
        RitualProgress progress, out RitualProgress next)
    {
        next = progress;
        if (progress.AddedCards != 0 && card.Name is ("Cabal Ritual" or "Songs of the Damned"))
        {
            output = player.RitualOutput(card, progress.AddedCards, progress.AddedCreatures);
        }
        if (output.Amount <= 0)
        {
            return false;
        }

        GoldfishPlayer.Permanent? victim = null;
        if (_trackRitualVictims && card.Name == "Culling the Weak")
        {
            victim = ForecastCullingVictim(progress.Sacrifices);
            if (victim is null)
            {
                return false;
            }
        }

        var ritual = GoldfishCastForecast.Measure(player, card, earlierCasts: progress.Count,
            earlierDraws: progress.Draws, id: id);
        if (progress.Life < ritual.Loss)
        {
            return false;
        }

        Cost cost = player.CostToPay(id, out int tax, out _,
            forecastLife: target.Krrik ? target.PricingLife(progress) : null);
        int floatingCount = progress.FloatingCount;
        if (!CanPayForecastCost(cost, tax, target.Table ? target.Reserve : null, progress.Life - ritual.Loss,
            target.Table, floatingCount, out int pain))
        {
            return false;
        }

        // Mana from the ritual payment is already spent or floating when its victim leaves.
        SpendForecastMana(ref floatingCount);
        int sacrifices = progress.Sacrifices + (victim is null ? 0 : 1);
        if (victim is not null)
        {
            UpdateForecastManaAfterSacrifice(floatingCount, RitualVictims(sacrifices), unavailable);
        }

        AddForecastRitualOutput(output, player.ForecastRitualTreasure(card, progress.Count + 1,
            sacrificed: RitualVictims(sacrifices)), ref floatingCount);
        next = progress with
        {
            Life = progress.Life - cost.Life - ritual.Loss - pain,
            FloatingCount = floatingCount,
            Count = progress.Count + 1,
            Draws = progress.Draws + ritual.Draws,
            Sacrifices = sacrifices,
            SacrificedKrrik = progress.SacrificedKrrik || victim?.Card.Name == "K'rrik, Son of Yawgmoth",
        };
        if (target.TrackGraveyard)
        {
            next = CreditResolvedRitual(next, id, card);
            if (victim is not null && victim.Id >= player.CommanderCount)
            {
                next = next with
                {
                    AddedCards = next.AddedCards + 1,
                    AddedCreatures = next.AddedCreatures + (player.Card(victim.Id).IsCreature ? 1 : 0),
                };
            }
        }
        return true;
    }

    /// <summary>Enables the extra forecast state only for the ritual models in this sequence.</summary>
    private bool PrepareRitualForecast(ReadOnlySpan<int> ids)
    {
        _trackRitualVictims = false;
        _ritualVictims?.Clear();
        bool trackGraveyard = false;
        if (player.HasManaModels)
        {
            foreach (int id in ids)
            {
                string name = player.Card(id).Name;
                _trackRitualVictims |= name == "Culling the Weak";
                trackGraveyard |= name is "Cabal Ritual" or "Songs of the Damned";
            }
        }

        return trackGraveyard;
    }

    /// <summary>Returns the prefix of battlefield objects sacrificed in the current branch.</summary>
    private ReadOnlySpan<GoldfishPlayer.Permanent> RitualVictims(int count) =>
        count == 0 ? default : CollectionsMarshal.AsSpan(_ritualVictims)[..count];

    /// <summary>Finds the next victim in the live sacrifice order and reuses it across branches.</summary>
    private GoldfishPlayer.Permanent? ForecastCullingVictim(int sacrifices)
    {
        var victims = _ritualVictims ??= [];
        if (sacrifices < victims.Count)
        {
            return victims[sacrifices];
        }

        var victim = player.CullingVictim(RitualVictims(sacrifices));
        if (victim is not null)
        {
            victims.Add(victim);
        }

        return victim;
    }

    /// <summary>Credits a spent ritual after its output is determined, matching resolution order.</summary>
    private RitualProgress CreditResolvedRitual(RitualProgress progress, int id, GoldfishCard card) =>
        id >= player.CommanderCount && card.IsInstantOrSorcerySpell
            ? progress with { AddedCards = progress.AddedCards + 1 }
            : progress;

    /// <summary>Captures the quoted payoff and whether its ordinary price can change with K'rrik.</summary>
    private RitualTarget CreateRitualTarget(Cost cost, int tax, Cost? reserve, int excluded, int effectLife,
        bool chosenSweep, TableRemoval.Target followupTarget)
    {
        double life = player.Driver.Life;
        bool krrik = player.ControlsKrrik;
        bool reprice = krrik && excluded >= 0 && IsOrdinaryRitualPayoff(cost, excluded);
        return new RitualTarget(cost, tax, reserve, player.Driver.KeepsReserveUntapped, life,
            (int)Math.Ceiling(life) - 1, excluded, effectLife, chosenSweep, followupTarget, krrik, reprice);
    }

    /// <summary>Checks whether the caller supplied the ordinary cost, including its symbol values.</summary>
    private bool IsOrdinaryRitualPayoff(Cost cost, int id)
    {
        Cost ordinary = player.CostToPay(id, out _);
        return cost == ordinary || (cost.Generic == ordinary.Generic && cost.Life == ordinary.Life
            && cost.HasX == ordinary.HasX && cost.IsPayable == ordinary.IsPayable
            && cost.LegendarySpell == ordinary.LegendarySpell && cost.Symbols.SequenceEqual(ordinary.Symbols));
    }

    /// <summary>Rebuilds the combined cost of pending pieces at the life available for their payment.</summary>
    private Cost RepriceRitualPieces(Cost cost, ReadOnlySpan<int> pending, double life)
    {
        var symbols = _ritualPayoffSymbols ??= [];
        symbols.Clear();
        int generic = 0;
        int totalLife = 0;
        foreach (int id in pending)
        {
            Cost piece = player.CostToPay(id, out int tax, out _, forecastLife: life);
            if (!piece.IsPayable)
            {
                return piece;
            }

            generic += piece.Generic + tax;
            totalLife += piece.Life;
            symbols.AddRange(piece.Symbols);
        }

        return cost with { Generic = generic, Life = totalLife, Symbols = symbols };
    }

    /// <summary>Checks whether the current scratch pool and life can fund the intended follow-up.</summary>
    private bool CanPayAfterRituals(RitualTarget target, ReadOnlySpan<int> pending, RitualProgress progress)
    {
        int life = progress.Life;
        double lifeAfterRituals = target.ChosenSweep ? target.LifeAfter(life) : 0;
        Cost cost = target.Cost;
        if (target.RepricePayoff)
        {
            cost = player.CostToPay(target.Excluded, out _, out _, forecastLife: target.PricingLife(progress));
        }
        else if (target.Krrik && !pending.IsEmpty)
        {
            cost = RepriceRitualPieces(cost, pending, target.PricingLife(progress));
        }

        int loss = target.Excluded >= 0
            ? GoldfishCastForecast.LifeLoss(player, target.Excluded, target.FollowupTarget, progress.Count, progress.Draws)
            : pending.IsEmpty ? target.EffectLife : GoldfishCombos.ForecastPieceLoss(player, pending, progress.Count, progress.Draws);
        return life >= loss
            && CanPayForecastCost(cost, target.Tax, target.Reserve, life - loss, target.Table, progress.FloatingCount, out int pain)
            && (!target.ChosenSweep || TableChosenSweep.ChooseAfterPayment(player, target.Excluded,
                lifeAfterRituals - pain - cost.Life, progress.Count, progress.Draws).Removal.Kind == TableRemoval.Kind.Sweep);
    }

    /// <summary>Searches alternate sequences by length after ruling out a mana shortfall.</summary>
    private bool TryAlternateRituals(RitualTarget target, ReadOnlySpan<int> pending, ReadOnlySpan<int> unavailable,
        RitualProgress progress, List<int> plan, RitualScratch start)
    {
        _ritualCandidates.Clear();
        _lastRitualCopies.Clear();
        long mana = Total();
        foreach (int id in player.Hand)
        {
            GoldfishCard card = player.Card(id);
            Mana output = player.RitualForecast(card);
            int upperOutput = card.Name switch
            {
                "Cabal Ritual" => 5,
                "Songs of the Damned" when _trackRitualVictims => output.Amount + player.Board.Count,
                _ => output.Amount,
            };
            if (upperOutput <= 0 || id == target.Excluded || pending.Contains(id) || !player.CanCastManaModel(id))
            {
                continue;
            }

            mana += (long)upperOutput + player.ForecastRitualTreasure(card, player.Hand.Count);
            int previous = _lastRitualCopies.TryGetValue(card.Name, out int copy) ? copy : -1;
            _ritualCandidates.Add(new RitualCandidate(id, output, previous));
            _lastRitualCopies[card.Name] = id;
        }

        // This upper bound ignores ritual costs and lets every copy contribute its full output.
        if (mana < (long)target.Cost.Generic + target.Cost.Symbols.Count + target.Tax)
        {
            return false;
        }

        int stepsLeft = RitualSearchStepLimit;
        for (int length = 1; length <= _ritualCandidates.Count && stepsLeft > 0; length++)
        {
            if (SearchRituals(target, pending, unavailable, progress, plan, start, length, ref stepsLeft))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Visits sequences in hand order, restoring the parent payment before trying a sibling.</summary>
    private bool SearchRituals(RitualTarget target, ReadOnlySpan<int> pending, ReadOnlySpan<int> unavailable,
        RitualProgress progress, List<int> plan, RitualScratch parent, int remaining, ref int stepsLeft)
    {
        foreach (RitualCandidate candidate in _ritualCandidates)
        {
            if (stepsLeft == 0)
            {
                return false;
            }

            // Interchangeable copies must be used in their original hand order.
            if (plan.Contains(candidate.Id) || (candidate.PreviousCopy >= 0 && !plan.Contains(candidate.PreviousCopy)))
            {
                continue;
            }

            stepsLeft--;
            if (TryApplyRitual(candidate.Id, player.Card(candidate.Id), candidate.Output, target, unavailable,
                progress, out RitualProgress next))
            {
                plan.Add(candidate.Id);
                var (ritualsAllowed, payoffAllowed) = MayCastRitualPlan(plan, target.Excluded, pending, next);
                // Another Culling can lift a payoff restriction, but cannot legalize an earlier ritual.
                if (ritualsAllowed
                    && ((payoffAllowed && CanPayAfterRituals(target, pending, next))
                        || ((payoffAllowed || (_trackRitualVictims && player.Driver.ChecksCastingRestrictions))
                            && remaining > 1 && stepsLeft > 0 && SearchRituals(target, pending, unavailable, next, plan,
                                SaveRitualBranch(next.Count), remaining - 1, ref stepsLeft))))
                {
                    return true;
                }

                plan.RemoveAt(plan.Count - 1);
            }

            parent.Restore(this);
        }

        return false;
    }

    /// <summary>Captures one branch in buffers shared by all branches at the same depth.</summary>
    private RitualScratch SaveRitualBranch(int depth)
    {
        if (_ritualBranches.Count < depth)
        {
            _ritualBranches.Add(new RitualScratch());
        }

        return _ritualBranches[depth - 1].Save(this);
    }

    /// <summary>Holds the follow-up and the initial life budget shared by both passes.</summary>
    private readonly record struct RitualTarget(Cost Cost, int Tax, Cost? Reserve, bool Table, double StartingLife,
        int LifeBudget, int Excluded, int EffectLife, bool ChosenSweep, TableRemoval.Target FollowupTarget,
        bool Krrik, bool RepricePayoff, bool TrackGraveyard = false)
    {
        /// <summary>Converts the remaining integer budget back to the pilot's actual life.</summary>
        internal double LifeAfter(int life) => StartingLife - (LifeBudget - life);

        /// <summary>Disables K'rrik's substitution after its forecast sacrifice.</summary>
        internal double PricingLife(RitualProgress progress) => progress.SacrificedKrrik ? 0 : LifeAfter(progress.Life);
    }

    /// <summary>Tracks resources and forecast history after the rituals cast so far.</summary>
    private readonly record struct RitualProgress(int Life, int FloatingCount, int Count, int Draws,
        int Sacrifices = 0, int AddedCards = 0, int AddedCreatures = 0, bool SacrificedKrrik = false);

    /// <summary>Holds a ritual's hand entry, output, and the previous interchangeable copy.</summary>
    private readonly record struct RitualCandidate(int Id, Mana Output, int PreviousCopy);

    /// <summary>Preserves the active mana and payment data that ritual forecasts can modify.</summary>
    private sealed class RitualScratch
    {
        private Mana[] _sources = [];
        private bool[] _talismans = [];
        private int[] _spent = [];
        /// <summary>Preserves permanent identity when a branch can sacrifice mana sources.</summary>
        private GoldfishPlayer.Permanent?[] _owners = [];
        private int _count;

        /// <summary>Captures active source order, Talisman flags, and payment allocation.</summary>
        internal RitualScratch Save(GoldfishMana mana)
        {
            _count = mana._sourceCount;
            if (_sources.Length < _count)
            {
                int capacity = Math.Max(_count, _sources.Length * 2);
                _sources = new Mana[capacity];
                _talismans = new bool[capacity];
                _spent = new int[capacity];
            }

            Array.Copy(mana._sources, _sources, _count);
            Array.Copy(mana._talismanSources, _talismans, _count);
            Array.Copy(mana._spent, _spent, _count);
            if (mana._trackRitualVictims)
            {
                if (_owners.Length < _count)
                {
                    _owners = new GoldfishPlayer.Permanent?[_sources.Length];
                }

                Array.Copy(mana._owners, _owners, _count);
            }

            return this;
        }

        /// <summary>Restores the active sources and their most recent payment.</summary>
        internal void Restore(GoldfishMana mana)
        {
            Array.Copy(_sources, mana._sources, _count);
            Array.Copy(_talismans, mana._talismanSources, _count);
            Array.Copy(_spent, mana._spent, _count);
            if (mana._trackRitualVictims)
            {
                Array.Copy(_owners, mana._owners, _count);
            }

            mana._sourceCount = _count;
        }
    }

    /// <summary>Subtracts a forecast payment and floats unspent mana from the sources it used.</summary>
    private void SpendForecastMana(ref int floatingCount)
    {
        for (int i = 0; i < _sourceCount; i++)
        {
            _sources[i] = _sources[i] with { Amount = _sources[i].Amount - _spent[i] };
        }

        // Match real payment order: floating mana, Treasure, then untapped permanents.
        for (int i = floatingCount + 1; i < _sourceCount; i++)
        {
            if (_spent[i] != 0)
            {
                InsertForecastFloatingMana(floatingCount++, i, _sources[i]);
            }
        }
    }

    /// <summary>Adds projected ritual mana and Treasure to the forecast pool.</summary>
    private void AddForecastRitualOutput(Mana output, int treasure, ref int floatingCount)
    {
        Add(default);
        InsertForecastFloatingMana(floatingCount++, _sourceCount - 1, output);
        if (treasure > 0)
        {
            _sources[floatingCount] = _sources[floatingCount] with { Amount = _sources[floatingCount].Amount + treasure };
        }
    }

    /// <summary>Moves mana into the forecast's floating pool, where it no longer costs life.</summary>
    private void InsertForecastFloatingMana(int index, int last, Mana mana)
    {
        Array.Copy(_sources, index, _sources, index + 1, last - index);
        _sources[index] = mana;
        if (_trackRitualVictims)
        {
            Array.Copy(_owners, index, _owners, index + 1, last - index);
            _owners[index] = null;
        }

        if (player.HasManaModels)
        {
            Array.Copy(_talismanSources, index, _talismanSources, index + 1, last - index);
            _talismanSources[index] = false;
        }
    }

    /// <summary>Checks whether a forecast payment, including Talisman damage, fits the remaining life budget.</summary>
    private bool CanPayForecastCost(Cost cost, int tax, Cost? reserve, int life, bool table, int floatingCount, out int pain)
    {
        pain = 0;
        if (!CanPay(cost, tax, reserve, life, persistentReserve: table, floatingCount: floatingCount))
        {
            return false;
        }

        pain = player.HasManaModels ? TalismanDamage(cost, tax, life, _sourceCount, floatingCount) : 0;
        return pain == 0 || pain + cost.Life <= life;
    }

    /// <summary>Pays for and casts the selected rituals in their planned order.</summary>
    internal bool CastRituals(List<int> rituals, Cost payoff, int payoffTax = 0, ReadOnlySpan<int> unavailable = default,
        Cost? reserve = null, int payoffId = -1, int payoffLifeLoss = 0, TableRemoval.Target payoffTarget = default)
    {
        bool hasPendingPieces = rituals == _ritualPendingPlan;
        if (hasPendingPieces)
        {
            _ritualPendingPlan = null;
        }

        var target = CreateRitualTarget(payoff, payoffTax, reserve, payoffId, payoffLifeLoss,
            payoffId >= 0 && TableChosenSweep.IsVariable(player.Card(payoffId)), payoffTarget);
        for (int index = 0; index < rituals.Count; index++)
        {
            int id = rituals[index];
            if (player.Driver.Finished || !player.CanCastManaModel(id) || !Pay(player.CostToPay(id, out int tax), tax, reserve: reserve,
                unavailable: unavailable, effectLife: GoldfishCastForecast.LifeLoss(player, id)))
            {
                return false;
            }

            // Draw taxes can be asked before this cast's life-loss triggers resolve.
            double lifeAfterCast = player.Driver.Life - GoldfishCastForecast.LifeLoss(player, id);
            _ritualTaxPayment = new RitualTaxPayment(rituals, index, target, hasPendingPieces, lifeAfterCast);
            try
            {
                if (!player.Cast(id, unavailable: unavailable))
                {
                    return false;
                }
            }
            finally
            {
                _ritualTaxPayment = null;
            }
        }

        return true;
    }

    private readonly record struct RitualTaxPayment(List<int> Rituals, int Current, RitualTarget Target,
        bool HasPendingPieces, double LifeAfterCast);

    /// <summary>Tests the tax before the ritual resolves, then credits its output for later payments.</summary>
    private bool CanPayRitualDrawTax(Cost tax, RitualTaxPayment plan, ReadOnlySpan<int> unavailable)
    {
        if (!Pay(tax, spend: false, unavailable: unavailable, persistentReserve: false))
        {
            return false;
        }

        double life = Math.Min(player.Driver.Life, plan.LifeAfterCast);
        int lifeBudget = (int)Math.Ceiling(life) - 1;
        int floatingCount = _floating.Count;
        int pain = player.HasManaModels ? TalismanDamage(tax, 0, lifeBudget, _sourceCount, floatingCount) : 0;
        bool trackGraveyard = PrepareRitualForecast(CollectionsMarshal.AsSpan(plan.Rituals)[(plan.Current + 1)..]);
        SpendForecastMana(ref floatingCount);
        int current = plan.Rituals[plan.Current];
        GoldfishCard card = player.Card(current);
        // The current sacrifice and magecraft are already reflected in the live state.
        AddForecastRitualOutput(player.RitualForecast(card), player.ForecastRitualTreasure(card, 0, includeMagecraft: false),
            ref floatingCount);
        var target = plan.Target with { StartingLife = life, LifeBudget = lifeBudget, TrackGraveyard = trackGraveyard };
        var progress = new RitualProgress(lifeBudget - pain, floatingCount, 0, 0);
        if (trackGraveyard)
        {
            progress = CreditResolvedRitual(progress, current, card);
        }

        for (int index = plan.Current + 1; index < plan.Rituals.Count; index++)
        {
            int id = plan.Rituals[index];
            GoldfishCard later = player.Card(id);
            if (!TryApplyRitual(id, later, player.RitualForecast(later), target, unavailable, progress, out progress))
            {
                return false;
            }
        }

        ReadOnlySpan<int> pending = plan.HasPendingPieces ? CollectionsMarshal.AsSpan(_ritualPendingPieces) : default;
        return CanPayAfterRituals(target, pending, progress);
    }

    /// <summary>Tests a payment using an eligible artifact as an additional source of blue mana.</summary>
    private bool CanPayWithUrzaOption(Cost cost, int tax, Cost? reserve, int life, int manaSources, bool persistentReserve,
        Cost? pendingComboCost = null)
    {
        bool CanPayFromSources() => pendingComboCost is not null && reserve is not null
            ? CanPayKeepingComboAnswer(cost, tax, pendingComboCost, reserve, life, manaSources)
            : CanPay(cost, tax, reserve, life, manaSources, persistentReserve);

        if (CanPayFromSources())
        {
            return true;
        }

        if (!player.HasArtifactBlueMana)
        {
            return false;
        }

        // A multi-mana artifact can supply its own output or Urza's one blue, never both.
        for (int i = 0; i < manaSources; i++)
        {
            Mana native = _sources[i];
            if (!native.UrzaBlueAlternative)
            {
                continue;
            }

            _sources[i] = UrzaMana;
            if (CanPayFromSources())
            {
                return true;
            }

            _sources[i] = native;
        }

        return false;
    }

    /// <summary>Finds a payment that leaves the answer untapped and the pending pieces payable.</summary>
    private bool CanPayKeepingComboAnswer(Cost cost, int tax, Cost pendingCost, Cost answer, int life, int manaSources)
    {
        Cost combinedReserve = AddComboCost(answer, pendingCost) with { LegendarySpell = false };
        if (CanPay(cost, tax, combinedReserve, life, manaSources, persistentReserve: true))
        {
            return true;
        }

        // Pending pieces can use floating mana. Find untapped answer sources after a joint combo payment,
        // then set those sources aside while choosing the actual payment for this spell or tax.
        Cost comboPayment = AddComboCost(cost, pendingCost);
        if (!CanPay(comboPayment, tax, answer, life, manaSources, persistentReserve: true))
        {
            return false;
        }

        Span<int> answerSpent = manaSources <= ManaPayment.StackSourceLimit
            ? stackalloc int[manaSources] : new int[manaSources];
        int floatingCount = _floating.Count;
        if (!TryPayRemaining(answer, life - comboPayment.Life, true, floatingCount, answerSpent))
        {
            return false;
        }

        Span<Mana> sources = _sources.AsSpan(0, _sourceCount);
        Span<Mana> saved = _sourceCount <= ManaPayment.StackSourceLimit
            ? stackalloc Mana[_sourceCount] : new Mana[_sourceCount];
        sources.CopyTo(saved);
        sources[floatingCount] = sources[floatingCount] with { Amount = sources[floatingCount].Amount - answerSpent[floatingCount] };
        for (int i = floatingCount + 1; i < manaSources; i++)
        {
            if (answerSpent[i] > 0)
            {
                sources[i] = default;
            }
        }

        bool paid = CanPay(cost, tax, pendingCost, life, manaSources);
        saved.CopyTo(sources);
        SetLegendaryColorChoices(sources, cost.LegendarySpell);
        return paid && LeavesAnswer(answer, life - cost.Life, manaSources, true, floatingCount);
    }

    /// <summary>Adds the aggregate cost of pending combo pieces to another payment.</summary>
    private static Cost AddComboCost(Cost cost, Cost pendingCost) => cost with
    {
        Generic = cost.Generic + pendingCost.Generic,
        Life = cost.Life + pendingCost.Life,
        Symbols = [.. cost.Symbols, .. pendingCost.Symbols],
    };

    /// <summary>Checks current sources for a payment that satisfies the cost and retained reserve.</summary>
    private bool CanPay(Cost cost, int tax, Cost? reserve, int life, int manaSources = -1, bool persistentReserve = false,
        int floatingCount = -1)
    {
        floatingCount = floatingCount < 0 ? _floating.Count : floatingCount;
        SetLegendaryColorChoices(_sources.AsSpan(0, _sourceCount), cost.LegendarySpell);
        return cost.Generic + cost.Symbols.Count + tax <= Total()
            && ((ManaPayment.TryPay(_sources.AsSpan(0, _sourceCount), cost, _spent.AsSpan(0, _sourceCount), life, tax)
                    && (reserve is null || LeavesAnswer(reserve, life - cost.Life, manaSources < 0 ? _sourceCount : manaSources,
                        persistentReserve, floatingCount)))
                || (player.Driver.KeepsReserveUntapped && reserve is not null
                    && TryPayWithReserve(cost, reserve, tax, life, manaSources, persistentReserve, floatingCount)));
    }

    /// <summary>Tries an alternative allocation that keeps the selected answer affordable.</summary>
    private bool TryPayWithReserve(Cost cost, Cost reserve, int tax, int life, int manaSources, bool persistentReserve, int floatingCount)
    {
        int count = manaSources < 0 ? _sourceCount : manaSources;
        Array.Clear(_spent, count, _sourceCount - count);
        if (ManaPayment.TryPayWithReserve(_sources.AsSpan(0, count), cost, reserve, _spent.AsSpan(0, count), life, tax)
            && ((!persistentReserve && !_usesConditionalMana && !_hasLegendaryColorChoice)
                || LeavesAnswer(reserve, life - cost.Life, count, persistentReserve, floatingCount)))
        {
            return true;
        }

        if (!persistentReserve && !_usesConditionalMana && !_hasLegendaryColorChoice)
        {
            return false;
        }

        // Keep whole permanents untapped so their remaining mana survives the end of the turn.
        Span<Mana> usable = _sourceCount <= ManaPayment.StackSourceLimit
            ? stackalloc Mana[_sourceCount] : new Mana[_sourceCount];
        _sources.AsSpan(0, _sourceCount).CopyTo(usable);
        SetLegendaryColorChoices(usable, reserve.LegendarySpell);
        if (!ManaPayment.TryPay(usable[floatingCount..count], reserve, _spent.AsSpan(floatingCount, count - floatingCount), life - cost.Life))
        {
            return false;
        }

        _sources.AsSpan(0, _sourceCount).CopyTo(usable);
        usable[floatingCount] = usable[floatingCount] with { Amount = usable[floatingCount].Amount - _spent[floatingCount] };
        for (int i = floatingCount + 1; i < count; i++)
        {
            if (_spent[i] != 0)
            {
                usable[i] = default;
            }
        }

        return ManaPayment.TryPay(usable, cost, _spent.AsSpan(0, _sourceCount), life, tax)
            && ((!_usesConditionalMana && !_hasLegendaryColorChoice)
                || LeavesAnswer(reserve, life - cost.Life, count, persistentReserve, floatingCount));
    }

    /// <summary>Checks whether unspent eligible sources can still pay for the reserved answer.</summary>
    private bool LeavesAnswer(Cost cost, int life, int manaSources, bool persistentReserve, int floatingCount)
    {
        if (cost.Generic + cost.Symbols.Count > Total() - SpentTotal())
        {
            return false;
        }

        Span<int> spent = manaSources <= ManaPayment.StackSourceLimit
            ? stackalloc int[manaSources] : new int[manaSources];
        return TryPayRemaining(cost, life, persistentReserve, floatingCount, spent);
    }

    /// <summary>Allocates a reserved payment against the sources left by the current payment plan.</summary>
    private bool TryPayRemaining(Cost cost, int life, bool persistentReserve, int floatingCount, Span<int> spent)
    {
        int manaSources = spent.Length;
        Span<Mana> remaining = manaSources <= ManaPayment.StackSourceLimit
            ? stackalloc Mana[manaSources] : new Mana[manaSources];
        var conditions = ConditionsAfterPayment(floatingCount, manaSources);
        for (int i = 0; i < manaSources; i++)
        {
            remaining[i] = persistentReserve && (i < floatingCount || (i > floatingCount && _spent[i] > 0))
                ? default
                : RemainingMana(i, conditions);
        }

        SetLegendaryColorChoices(remaining, cost.LegendarySpell);
        return ManaPayment.TryPay(remaining, cost, spent, life);
    }

    /// <summary>Allows restricted colored mana for legendary spells while retaining colorless mode.</summary>
    private void SetLegendaryColorChoices(Span<Mana> sources, bool legendarySpell)
    {
        if (!_hasLegendaryColorChoice)
        {
            return;
        }

        foreach (ref Mana source in sources)
        {
            if (source.LegendaryColorChoice)
            {
                source = source with
                {
                    Colors = legendarySpell ? ManaColor.Colorless | AnyColor : ManaColor.Colorless,
                };
            }
        }
    }

    /// <summary>Verifies that a selected source paid in its legendary-only colored mode.</summary>
    private bool UseLegendaryColorChoice(Cost cost, int tax, int life)
    {
        Span<Mana> selected = _sourceCount <= ManaPayment.StackSourceLimit
            ? stackalloc Mana[_sourceCount] : new Mana[_sourceCount];
        Span<int> spent = _sourceCount <= ManaPayment.StackSourceLimit
            ? stackalloc int[_sourceCount] : new int[_sourceCount];
        for (int i = 0; i < selected.Length; i++)
        {
            selected[i] = _sources[i] with { Amount = _spent[i] };
        }

        // Confirm a legal payment with at least one selected source in its colored-only mode.
        // This distinguishes that ability from paying a colorless symbol with the same Halfling.
        for (int i = 0; i < selected.Length; i++)
        {
            Mana source = selected[i];
            if (!source.LegendaryColorChoice || source.Amount == 0)
            {
                continue;
            }

            selected[i] = source with { Colors = AnyColor };
            if (ManaPayment.TryPay(selected, cost, spent, life, tax) && spent[i] > 0)
            {
                spent.CopyTo(_spent);
                return true;
            }

            selected[i] = source;
        }

        return false;
    }

    internal bool CanTapLegendaryCreature => player.AfterCombat && player.HasLegendaryCreatureMana
        && HasManaGrant(EffectKind.LegendaryCreatureMana);

    /// <summary>Checks for a surviving permanent that grants a modeled mana ability.</summary>
    private bool HasManaGrant(EffectKind kind, ReadOnlySpan<GoldfishPlayer.Permanent> sacrificed = default)
    {
        foreach (var source in player.Board)
        {
            if (GoldfishPlayer.WasSacrificed(source, sacrificed) || (kind == EffectKind.TokenGreenMana && source.Removed))
            {
                continue;
            }

            var effects = source.Card.Effects;
            for (int i = 0; i < effects.Count; i++)
            {
                var effect = effects[i];
                if (effect.Kind == kind && source.IsActive(effect))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Collects creatures that may still be tapped when the spell is paid for.</summary>
    internal HashSet<GoldfishPlayer.Permanent> PotentialCreatureManaTaps()
    {
        // This can run inside a ritual forecast, so leave the scratch mana pool intact.
        bool artifactMana = player.HasArtifactBlueMana && HasManaGrant(EffectKind.ArtifactBlueMana);
        bool drum = player.HasManaModels && player.Board.Exists(source => source.Card.Name == "Springleaf Drum"
            && !source.Tapped && player.Ready(source));
        bool legendaryMana = CanTapLegendaryCreature;
        bool tokenMana = CanTapTokenMana;
        return player.Board.Where(creature => creature.Creature && !creature.Tapped
            && ((artifactMana && creature.Artifact) || drum
                || (legendaryMana && creature.Card.IsLegendary && creature.Card.SacrificeMana.Amount == 0)
                || (player.Ready(creature) && ((tokenMana && creature.Id == -1)
                    || (creature.Land && creature.Card.LandMana.Amount > 0)
                    || creature.Card.PermanentMana.Amount > 0 || creature.Card.ConditionalMana != ManaCondition.None
                    || (player.HasSpockModels && player.SpockMana(creature) > 0))))).ToHashSet();
    }

    /// <summary>Identifies an owner that is sacrificed instead of tapped when used for mana.</summary>
    private static bool SacrificesForMana(GoldfishPlayer.Permanent owner) =>
        owner.Card.SacrificeMana.Amount > 0 && owner.Card.PermanentMana.Amount == 0 && !owner.Land;

    /// <summary>Collects the modeled mana colors available from the pilot's legendary permanents.</summary>
    private ManaColor LegendaryColors(int manaSources = 0, ReadOnlySpan<GoldfishPlayer.Permanent> sacrificed = default)
    {
        ManaColor colors = ManaColor.None;
        foreach (var source in player.Board)
        {
            if (source.Card.IsLegendary && (source.Creature || source.Card.IsPlaneswalker) && !GoldfishPlayer.WasSacrificed(source, sacrificed))
            {
                int index = manaSources > 0 && SacrificesForMana(source) ? Array.IndexOf(_owners, source, 0, manaSources) : -1;
                if (index < 0 || _spent[index] == 0 || _sources[index].UrzaTap)
                {
                    colors |= source.Card.PermanentColors;
                }
            }
        }

        return colors;
    }

    /// <summary>Calculates remaining artifacts and legendary colors after the planned payment.</summary>
    private (int Artifacts, ManaColor Legendary) ConditionsAfterPayment(int floatingCount, int manaSources)
    {
        if (!_usesConditionalMana)
        {
            return default;
        }

        int artifacts = player.ArtifactCount - _spent[floatingCount];
        for (int i = floatingCount + 1; i < manaSources; i++)
        {
            if (_spent[i] > 0 && !_sources[i].UrzaTap && _owners[i] is { Artifact: true } owner && SacrificesForMana(owner))
            {
                artifacts--;
            }
        }

        return (artifacts, LegendaryColors(manaSources));
    }

    /// <summary>Computes the remaining mana of one source after spending and conditional-source adjustments.</summary>
    private Mana RemainingMana(int index, (int Artifacts, ManaColor Legendary) conditions)
    {
        Mana left = _sources[index] with { Amount = _sources[index].Amount - _spent[index] };
        return (left.UrzaTap ? null : _owners[index]?.Card.ConditionalMana) switch
        {
            ManaCondition.LegendaryColors when conditions.Legendary == ManaColor.None => default,
            ManaCondition.LegendaryColors => left with { Colors = left.Colors & conditions.Legendary },
            ManaCondition.Metalcraft when conditions.Artifacts < 3 => default,
            _ => left,
        };
    }

    internal bool CanTapTokenMana => player.HasTokenGreenMana && HasManaGrant(EffectKind.TokenGreenMana);

    /// <summary>Rebuilds the source list from floating mana, resources, and usable permanents.</summary>
    private void Refresh(ReadOnlySpan<int> unavailable = default, bool tapTreasures = false)
    {
        _sourceCount = 0;
        _drumCreature = null;
        _usesConditionalMana = false;
        _hasLegendaryColorChoice = false;
        foreach (Mana mana in _floating)
        {
            Add(mana);
        }

        Add(new Mana(AnyColor, tapTreasures ? 0 : Treasure));
        bool canTapLegendary = CanTapLegendaryCreature;
        bool canTapArtifact = player.HasArtifactBlueMana && HasManaGrant(EffectKind.ArtifactBlueMana);
        int? artifacts = null;
        ManaColor? legendary = null;
        bool canTapTokens = CanTapTokenMana;
        foreach (var permanent in player.Board)
        {
            if (unavailable.Contains(permanent.Id))
            {
                continue;
            }

            Mana mana = PermanentSourceMana(permanent, canTapLegendary, canTapArtifact, canTapTokens, tapTreasures,
                ref artifacts, ref legendary, unavailable);
            if (mana.Amount > 0)
            {
                Add(mana, permanent);
            }
        }
    }

    /// <summary>Reprices unspent permanent sources against the surviving battlefield in a ritual branch.</summary>
    private void UpdateForecastManaAfterSacrifice(int floatingCount, ReadOnlySpan<GoldfishPlayer.Permanent> sacrificed,
        ReadOnlySpan<int> unavailable)
    {
        bool canTapLegendary = player.AfterCombat && player.HasLegendaryCreatureMana
            && HasManaGrant(EffectKind.LegendaryCreatureMana, sacrificed);
        bool canTapArtifact = player.HasArtifactBlueMana && HasManaGrant(EffectKind.ArtifactBlueMana, sacrificed);
        bool canTapTokens = player.HasTokenGreenMana && HasManaGrant(EffectKind.TokenGreenMana, sacrificed);
        int? artifacts = null;
        ManaColor? legendary = null;

        for (int i = floatingCount + 1; i < _sourceCount; i++)
        {
            if (_sources[i].Amount <= 0 || _owners[i] is not { } owner)
            {
                continue;
            }

            if (GoldfishPlayer.WasSacrificed(owner, sacrificed))
            {
                _sources[i] = default;
                continue;
            }

            Mana mana = PermanentSourceMana(owner, canTapLegendary, canTapArtifact, canTapTokens,
                owner.ResourceToken == GoldfishTokenType.Treasure, ref artifacts, ref legendary, unavailable, sacrificed,
                hasDrumActivation: !_sources[i].UrzaTap);
            // A partially spent Prism can contribute only its remaining counters.
            _sources[i] = mana with { Amount = Math.Min(_sources[i].Amount, mana.Amount) };
        }
    }

    /// <summary>Models the permanent's native output and the mana abilities granted by other permanents.</summary>
    private Mana PermanentSourceMana(GoldfishPlayer.Permanent permanent, bool canTapLegendary, bool canTapArtifact,
        bool canTapTokens, bool tapTreasures, ref int? artifacts, ref ManaColor? legendary, ReadOnlySpan<int> unavailable,
        ReadOnlySpan<GoldfishPlayer.Permanent> sacrificed = default, bool hasDrumActivation = true)
    {
        if (permanent.Tapped && permanent.Land && player.CanSacrificeLandForMana)
        {
            return new Mana(ManaColor.Black, 1);
        }

        GoldfishCard card = permanent.Card;
        if (permanent.Tapped && card.Name != "Pentad Prism")
        {
            return default;
        }

        Mana mana = card.ConditionalMana switch
        {
            ManaCondition.LegendaryColors => new Mana(legendary ??= LegendaryColors(sacrificed: sacrificed), 1),
            ManaCondition.Metalcraft => (artifacts ??= ArtifactCountAfterSacrifice(sacrificed)) >= 3 ? card.PermanentMana : default,
            _ => permanent.Land ? card.LandMana : card.PermanentMana.Amount > 0 ? card.PermanentMana : card.SacrificeMana,
        };
        if (player.HasManaModels && !permanent.Land)
        {
            mana = card.Name switch
            {
                "Talisman of Progress" => new Mana(ManaColor.Colorless | ManaColor.White | ManaColor.Blue, 1),
                "Talisman of Hierarchy" => new Mana(ManaColor.Colorless | ManaColor.White | ManaColor.Black, 1),
                "Talisman of Creativity" => new Mana(ManaColor.Colorless | ManaColor.Blue | ManaColor.Red, 1),
                "Pentad Prism" => new Mana(AnyColor, permanent.Charge),
                "Springleaf Drum" => hasDrumActivation ? DrumMana(permanent, unavailable, canTapLegendary, sacrificed) : default,
                _ => mana,
            };
        }

        if (player.HasSpockModels && player.SpockMana(permanent) is int bonus && bonus > 0)
        {
            mana = new Mana(AnyColor, mana.Amount + bonus);
        }

        if (canTapTokens && permanent.Id == -1 && mana.Amount == 0
            && (tapTreasures || permanent.ResourceToken != GoldfishTokenType.Treasure))
        {
            mana = new Mana(ManaColor.Green, 1);
        }

        if (canTapLegendary && permanent.Creature && card.IsLegendary && card.SacrificeMana.Amount == 0
            && (mana.Amount <= 1 || !player.Ready(permanent)))
        {
            return new Mana(AnyColor, 1);
        }

        bool nativeReady = mana.Amount > 0 && mana.Colors != ManaColor.None && player.Ready(permanent);
        bool inTreasurePool = permanent.ResourceToken == GoldfishTokenType.Treasure && !tapTreasures && player.Ready(permanent);
        if (canTapArtifact && permanent.Artifact && !inTreasurePool)
        {
            return !nativeReady ? UrzaMana
                : mana.Amount == 1 && !SacrificesForMana(permanent) && !mana.LegendaryColorChoice
                    ? mana with
                    {
                        Colors = mana.Colors | ManaColor.Blue,
                    }
                    : mana with
                    {
                        UrzaBlueAlternative = true,
                    };
        }

        return nativeReady ? mana : default;
    }

    /// <summary>Counts artifacts still on the battlefield after the forecast sacrifices.</summary>
    private int ArtifactCountAfterSacrifice(ReadOnlySpan<GoldfishPlayer.Permanent> sacrificed)
    {
        int artifacts = player.ArtifactCount;
        foreach (var victim in sacrificed)
        {
            if (victim.Artifact)
            {
                artifacts--;
            }
        }

        return artifacts;
    }

    /// <summary>Offers a single Drum activation without double-using a creature that already produces mana.</summary>
    private Mana DrumMana(GoldfishPlayer.Permanent drum, ReadOnlySpan<int> unavailable, bool canTapLegendary,
        ReadOnlySpan<GoldfishPlayer.Permanent> sacrificed)
    {
        if (sacrificed.IsEmpty && _drumCreature is not null)
        {
            return default;
        }

        foreach (var creature in player.Board)
        {
            if (creature.Creature && creature != drum && !creature.Tapped && !unavailable.Contains(creature.Id)
                && creature.Card.PermanentMana.Amount == 0 && creature.Card.SacrificeMana.Amount == 0
                && !(creature.Artifact && player.HasArtifactBlueMana) && !(canTapLegendary && creature.Card.IsLegendary)
                && !GoldfishPlayer.WasSacrificed(creature, sacrificed))
            {
                // Forecasts only validate the existing Drum slot, leaving the live selection intact.
                if (sacrificed.IsEmpty)
                {
                    _drumCreature = creature;
                }

                return new Mana(AnyColor, 1);
            }
        }

        return default;
    }

    /// <summary>Rechecks selected mana with each Talisman restricted to colorless, charging only needed colors.</summary>
    private int TalismanDamage(Cost cost, int tax, int life, int manaSources, int floatingCount)
    {
        if (cost.Symbols.Count == 0)
        {
            return 0;
        }

        int first = floatingCount + 1;
        while (first < manaSources && !SpentTalisman(first))
        {
            first++;
        }

        if (first == manaSources)
        {
            return 0;
        }

        if (_sourceCount > ManaPayment.StackSourceLimit && _talismanUsed.Length < _sourceCount)
        {
            _talismanUsed = new Mana[_sources.Length];
            _talismanAssigned = new int[_sources.Length];
        }

        Span<Mana> used = _sourceCount <= ManaPayment.StackSourceLimit
            ? stackalloc Mana[_sourceCount] : _talismanUsed.AsSpan(0, _sourceCount);
        Span<int> assigned = _sourceCount <= ManaPayment.StackSourceLimit
            ? stackalloc int[_sourceCount] : _talismanAssigned.AsSpan(0, _sourceCount);
        for (int i = 0; i < _sourceCount; i++)
        {
            used[i] = _sources[i] with { Amount = _spent[i] };
        }

        int pain = 0;
        for (int i = first; i < manaSources; i++)
        {
            if (SpentTalisman(i))
            {
                var colored = used[i];
                used[i] = new Mana(ManaColor.Colorless, 1);
                if (!ManaPayment.TryPay(used, cost, assigned, life, tax))
                {
                    used[i] = colored;
                    pain++;
                }
            }
        }

        return pain;
    }

    /// <summary>Chooses distinct colors where possible for the two generic mana spent on Pentad Prism.</summary>
    private int SunburstColors(int manaSources)
    {
        ManaColor colors = ManaColor.None;
        int coloredUnits = 0;
        for (int i = 0; i < manaSources; i++)
        {
            if (_spent[i] > 0 && (_sources[i].Colors & AnyColor) != 0 && (_sources[i].Colors & ManaColor.Colorless) == 0)
            {
                colors |= _sources[i].Colors;
                coloredUnits += _spent[i];
            }
        }

        return Math.Min(2, Math.Min(coloredUnits, System.Numerics.BitOperations.PopCount((uint)colors)));
    }

    /// <summary>Identifies selected Talisman mana that may cost life.</summary>
    private bool SpentTalisman(int index) => _spent[index] > 0 && !_sources[index].UrzaTap && _talismanSources[index];

    /// <summary>Appends a mana source and records the permanent that provides it when applicable.</summary>
    private void Add(Mana mana, GoldfishPlayer.Permanent? owner = null)
    {
        if (_sourceCount == _sources.Length)
        {
            Array.Resize(ref _sources, _sourceCount * 2);
            Array.Resize(ref _owners, _sources.Length);
            Array.Resize(ref _spent, _sources.Length);
            Array.Resize(ref _talismanSources, _sources.Length);
        }

        _sources[_sourceCount] = mana;
        _talismanSources[_sourceCount] = owner?.Card.Name is
            "Talisman of Progress" or "Talisman of Hierarchy" or "Talisman of Creativity";
        _owners[_sourceCount++] = owner;
        _usesConditionalMana |= owner is { Card.ConditionalMana: not ManaCondition.None };
        _hasLegendaryColorChoice |= mana.LegendaryColorChoice;
    }

    /// <summary>Reports remaining mana from the current payment when the caller requests it.</summary>
    private void MeasureManaLeft(Span<int> result, int manaSources)
    {
        if (result.IsEmpty)
        {
            return;
        }

        int remaining = 0;
        var conditions = ConditionsAfterPayment(_floating.Count, manaSources);
        for (int i = 0; i < manaSources; i++)
        {
            remaining += RemainingMana(i, conditions).Amount;
        }

        result[0] = remaining;
    }

    /// <summary>Totals the mana offered by all currently enumerated sources.</summary>
    private int Total()
    {
        int total = 0;
        for (int i = 0; i < _sourceCount; i++)
        {
            total += _sources[i].Amount;
        }

        return total;
    }

    /// <summary>Totals mana consumed by the current payment allocation.</summary>
    private int SpentTotal()
    {
        int total = 0;
        for (int i = 0; i < _sourceCount; i++)
        {
            total += _spent[i];
        }

        return total;
    }
}
