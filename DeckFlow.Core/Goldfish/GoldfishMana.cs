using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Tracks floating mana and evaluates payments from the pilot's current sources.</summary>
internal sealed partial class GoldfishMana(GoldfishPlayer player, bool useArtifactGroups = false)
{
    // Tokens share a card ID. A tap cost or combat target reserves only the chosen permanent.
    internal readonly record struct ReservedPermanents(GoldfishPlayer.Permanent? Source,
        GoldfishPlayer.Permanent? Helper = null, GoldfishPlayer.Permanent? Target = null, bool PreferGrantedActivation = false,
        GoldfishPlayer.Permanent? KeepInPlay = null, bool LeavesAfterPayment = false)
    {
        internal bool Contains(GoldfishPlayer.Permanent piece) => piece == Source || piece == Helper || piece == Target
            || (PreferGrantedActivation && piece.Saga?.GrantedActivation is not null);

        internal bool CannotSacrifice(GoldfishPlayer.Permanent piece) => piece == KeepInPlay || Contains(piece);

        internal bool HasTreasure => Source?.ResourceToken == GoldfishTokenType.Treasure
            || Helper?.ResourceToken == GoldfishTokenType.Treasure || Target?.ResourceToken == GoldfishTokenType.Treasure
            || KeepInPlay?.ResourceToken == GoldfishTokenType.Treasure;
    }

    private const ManaColor GenericConvoke = (ManaColor)64;
    private static Mana TapGrant(ManaColor colors) => new(colors, 1) { UsesTapGrant = true };
    internal const ManaColor AnyColor = ManaColor.White | ManaColor.Blue | ManaColor.Black | ManaColor.Red | ManaColor.Green;

    private int _treasuresForReserve;
    private Mana[] _sources = new Mana[104];
    private GoldfishPlayer.Permanent?[] _owners = new GoldfishPlayer.Permanent?[104];
    private int[] _spent = new int[104];
    private ManaColor[] _damageColors = new ManaColor[104];
    private bool _hasDamageMana;
    private Mana[] _damageSources = [];
    private int[] _damageAssigned = [];
    private readonly List<Mana> _floating = [];
    private int _sourceCount;
    private bool _usesConditionalMana;
    private RitualSources? _conditionalForecast;
    private GoldfishPlayer.Permanent? _additionalSacrifice;
    private bool _hasLegendaryColorChoice;
    private bool _hasOneColorOutput;
    private bool _paidWithLegendaryMana;

    private Dictionary<GoldfishPlayer.Permanent, GoldfishPlayer.Permanent>? _additionalTaps;
    private Dictionary<int, GoldfishPlayer.Permanent>? _powerSlots;

    internal int PaidColorCount { get; private set; }
    private (int Slot, int Amount) _spellPayment;

    // Consume exactly once at announcement, before other spells or triggered abilities can spend mana.
    internal int ConsumePayment(int id, bool free)
    {
        var payment = _spellPayment;
        _spellPayment = default;
        return !free && payment.Slot == id + 1 ? payment.Amount : 0;
    }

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
        _spellPayment = default;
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
        Refresh(cost: cost);
        int life = (int)Math.Ceiling(player.Driver.Life) - 1;
        if (cost.Generic + cost.Symbols.Count + tax > Total() + source.Amount
            || CanPayWithOptions(cost, tax, null, life, _sourceCount, false))
        {
            return false;
        }

        Add(source);
        return CanPayWithOptions(cost, tax, null, life, _sourceCount, false);
    }

    /// <summary>Spends spare mana while retaining the spell's Sunburst and counter protection information.</summary>
    internal bool PayDrawTax(int price, Cost? pending, ReadOnlySpan<int> unavailable, bool ignoreReserve = false)
    {
        var payment = _spellPayment;
        int colors = PaidColorCount;
        bool legendary = _paidWithLegendaryMana;
        try
        {
            if (ignoreReserve)
            {
                // Scripted payment can spend strategically reserved mana, subject to normal payment legality.
                return Pay(new Cost { Generic = price });
            }
            return Pay(new Cost { Generic = price }, reserve: pending ?? player.Policy.TableReserve(),
                unavailable: unavailable, persistentReserve: pending is null);
        }
        finally
        {
            _spellPayment = payment;
            PaidColorCount = colors;
            _paidWithLegendaryMana = legendary;
        }
    }

    // Prefer keeping a spell's chosen creature untapped. If that fails, its tap abilities are
    // still legal, but paying for the spell should not sacrifice the intended recipient.
    internal bool PayForSpell(GoldfishCard spell, GoldfishPlayer.Permanent? target, Cost cost, int tax,
        bool spend = true, Cost? reserve = null,
        ReadOnlySpan<int> unavailable = default, int effectLife = 0, bool convoke = false, bool persistentReserve = true,
        Span<int> manaLeft = default) =>
        spell.SpellMode is { SacrificeCreature: true }
            ? target is { Removed: false, Creature: true } && player.Board.Contains(target)
                && Pay(cost, tax, spend, reserve, unavailable, effectLife, convoke, persistentReserve, manaLeft: manaLeft, sacrifice: target)
            : Pay(cost, tax, spend, reserve, unavailable, effectLife, convoke, persistentReserve, manaLeft: manaLeft, reserved: new(target))
        // A temporary combat bonus would be wasted if its recipient cannot attack.
        || target is not null && spell.SpellMode?.Action != GoldfishSpellAction.GrantDoubleStrike
            && Pay(cost, tax, spend, reserve, unavailable, effectLife, convoke, persistentReserve,
            manaLeft: manaLeft, reserved: new(null, KeepInPlay: target));

    /// <summary>Tests or commits a mana payment, accounting for tax, life, convoke, and reserves.</summary>
    internal bool Pay(Cost cost, int tax = 0, bool spend = true, Cost? reserve = null, ReadOnlySpan<int> unavailable = default,
        int effectLife = 0, bool convoke = false, bool persistentReserve = true, bool untappedOnly = false,
        bool allowReadyConvoke = false, Span<int> manaLeft = default, GoldfishPlayer.Permanent? sacrifice = null,
        ReservedPermanents reserved = default, bool preserveTreasures = false)
    {
        if (spend)
        {
            _spellPayment = default;
            _paidWithLegendaryMana = false;
        }

        if ((cost.Life > 0 && player.Driver is TableGame.Seat { ProtectedUntilUntap: true })
            || (effectLife > 0 && player.Driver.Life <= effectLife))
        {
            return false;
        }

        int life = (int)Math.Ceiling(player.Driver.Life) - 1 - effectLife;
        bool keepsReserveUntapped = persistentReserve && player.Driver.KeepsReserveUntapped;
        // Compare available mana against every eligible source. For actual payment,
        // keep a granted tap ability available only if doing so has no extra resource cost.
        bool preferActivation = manaLeft.IsEmpty && HasAvailableGrantedActivation;
        int manaSources;
        int pain;
        var choices = LifePaymentChoices(cost, life - (reserve?.Life ?? 0));
        // A grant can pay the current cost before its source leaves, but cannot fund a later answer.
        var heldChoices = reserve is null ? null : LifePaymentChoices(reserve, life - cost.Life, sacrifice,
            reserved.LeavesAfterPayment ? reserved.KeepInPlay : null);
        int heldCount = heldChoices?.Count ?? 1;
        int combinations = (choices?.Count ?? 1) * heldCount;
        int attempts = 0;
        for (int pair = 0; ; pair++)
        {
            if (pair >= combinations)
            {
                return false;
            }
            var candidate = choices?[pair / heldCount] ?? cost;
            var held = heldChoices?[pair % heldCount] ?? reserve;
            if (candidate.Life + (held?.Life ?? 0) > life)
            {
                continue;
            }
            // Bound solver calls across both costs and retain the unmodified mana-only fallback.
            if (++attempts == LifePaymentLimit && pair + 1 < combinations)
            {
                candidate = cost;
                held = reserve;
                pair = combinations - 1;
            }
            if ((preferActivation && TryPreparePayment(candidate, tax, held, life, keepsReserveUntapped, unavailable,
                    convoke, untappedOnly, allowReadyConvoke, null, out manaSources, out pain, sacrifice,
                    reserved with { PreferGrantedActivation = true }, preserveTreasures))
                || TryPreparePayment(candidate, tax, held, life, keepsReserveUntapped, unavailable, convoke, untappedOnly,
                    allowReadyConvoke, null, out manaSources, out pain, sacrifice, reserved, preserveTreasures))
            {
                cost = candidate;
                break;
            }
        }

        if (!spend)
        {
            MeasureManaLeft(manaLeft, manaSources);
            return true;
        }

        // Reserve matching leaves only the current cost in _spent. Convoke follows the mana sources.
        int paidMana = 0;
        if (cost.NoncreatureSpellSlot != 0)
        {
            for (int i = 0; i < manaSources; i++)
            {
                paidMana += _spent[i];
            }
        }
        PaidColorCount = player.HasChargeMana ? SunburstColors(cost, tax, manaSources) : 0;
        _paidWithLegendaryMana = cost.LegendarySpell && _hasLegendaryColorChoice && UseLegendaryColorChoice(cost, tax, life);
        int floatingCount = _floating.Count;
        int treasureSpent = 0;
        if (_powerSlots is { Count: > 0 })
        {
            // Use the ability at the quoted power, before sacrifices from the same payment.
            foreach (var (slot, source) in _powerSlots)
            {
                if (_spent[slot] != 0)
                {
                    source.LastPowerManaTurn = player.Driver.Turn;
                }
            }
        }
        if (_usesConditionalMana)
        {
            // Activate conditional sources before sacrificing permanents that enable them.
            for (int i = floatingCount + 1; i < manaSources; i++)
            {
                if (_spent[i] > 0 && _owners[i] is { } conditional && TapBeforeSacrifices(i, conditional))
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

            Mana remaining = AfterSpending(_sources[i], used);
            if (i < floatingCount)
            {
                _floating[i] = remaining;
            }
            else if (i == floatingCount)
            {
                if (sacrifice?.ResourceToken == GoldfishTokenType.Treasure || reserved.HasTreasure)
                {
                    int needed = used;
                    for (int j = player.Board.Count - 1; j >= 0 && needed > 0; j--)
                    {
                        var token = player.Board[j];
                        if (token != sacrifice && !reserved.CannotSacrifice(token) && AvailableTreasure(token, null))
                        {
                            player.Remove(token);
                            needed--;
                        }
                    }
                }
                else
                {
                    Treasure -= used;
                }
                treasureSpent = used;
            }
            else if (_owners[i] is { } owner)
            {
                if (i >= manaSources)
                {
                    player.Tap(owner);
                    continue;
                }

                if (_sources[i].ConsumesCharge)
                {
                    owner.Charge -= used;
                    continue;
                }

                if (AdditionalTap(owner, i) is { } helper)
                {
                    player.Tap(helper);
                }

                if (SacrificesSource(i, owner))
                {
                    player.Remove(owner);
                }
                else if (!TapBeforeSacrifices(i, owner))
                {
                    // Count a source once per payment so affordability never assumes a future untap.
                    player.Tap(owner);
                }

                Float(remaining);
            }
            else if (_powerSlots?.ContainsKey(i) == true)
            {
                Float(remaining);
            }
            else
            {
                _groups?.Commit(player, i);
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
        _spellPayment = (cost.NoncreatureSpellSlot, paidMana);
        return true;
    }

    private bool HasAvailableGrantedActivation => player.HasLandSagas
        && player.Board.Exists(static piece => !piece.Tapped && piece.Saga?.GrantedActivation is not null);

    /// <summary>Use the same source order for ritual forecasts and committed payments.</summary>
    private bool TryPreparePayment(Cost cost, int tax, Cost? reserve, int life, bool keepsReserveUntapped,
        ReadOnlySpan<int> unavailable, bool convoke, bool untappedOnly, bool allowReadyConvoke,
        RitualSources? forecast, out int manaSources, out int pain, GoldfishPlayer.Permanent? sacrifice,
        ReservedPermanents reserved = default, bool preserveTreasures = false)
    {
        pain = 0;
        int floatingCount = forecast?.Floating.Count ?? _floating.Count;
        // A granted tap ability can fund a spell without sacrificing a Treasure.
        bool tapTreasures = preserveTreasures || ((forecast?.Treasure ?? Treasure) > 0
            && GrantedColors(forecast).Any);
        manaSources = PreparePayment(cost, reserve, unavailable, convoke, untappedOnly, allowReadyConvoke, tapTreasures, forecast, sacrifice, reserved);
        if (tapTreasures && reserve is not null)
        {
            // Earlier forecast payments may already have tapped or sacrificed some live tokens.
            _treasuresForReserve = forecast?.Treasure ?? Treasure;
            // A granted tap can pay generic mana, but an untapped Treasure also preserves any color.
            for (int i = floatingCount + 1; i < manaSources; i++)
            {
                if (_owners[i]?.ResourceToken == GoldfishTokenType.Treasure)
                {
                    _sources[i] = _sources[i] with { SpendLastForGeneric = true };
                }
            }
            if (reserved.HasTreasure || sacrifice?.ResourceToken == GoldfishTokenType.Treasure)
            {
                _treasuresForReserve -= player.Board.Count(piece => (reserved.CannotSacrifice(piece) || piece == sacrifice)
                    && AvailableTreasure(piece, forecast));
            }
        }
        if (CanPayWithOptions(cost, tax, reserve, life, manaSources, keepsReserveUntapped, floatingCount)
            && SurvivesPayment(cost, tax, reserve, life, manaSources, keepsReserveUntapped, floatingCount, out pain))
        {
            return !reserved.PreferGrantedActivation || PreservesResources(floatingCount, manaSources, pain);
        }
        if (!tapTreasures || preserveTreasures || reserved.PreferGrantedActivation)
        {
            return false;
        }

        // Using a Treasure's printed ability may replace a lethal colored mode with a safe one.
        manaSources = PreparePayment(cost, reserve, unavailable, convoke, untappedOnly, allowReadyConvoke, tapTreasures: false, forecast, sacrifice, reserved);
        return CanPayWithOptions(cost, tax, reserve, life, manaSources, keepsReserveUntapped, floatingCount)
            && SurvivesPayment(cost, tax, reserve, life, manaSources, keepsReserveUntapped, floatingCount, out pain);
    }

    private bool PreservesResources(int floatingCount, int manaSources, int pain)
    {
        if (pain > 0 || _spent[floatingCount] > 0)
        {
            return false;
        }
        for (int i = floatingCount + 1; i < manaSources; i++)
        {
            if (_spent[i] > 0 && (_sources[i].ConsumesCharge || (_owners[i] is { } owner && SacrificesSource(i, owner))))
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>Collects sources eligible for the contemplated payment and adds supported alternatives.</summary>
    private int PreparePayment(Cost cost, Cost? reserve, ReadOnlySpan<int> unavailable, bool convoke,
        bool untappedOnly, bool allowReadyConvoke, bool tapTreasures, RitualSources? forecast, GoldfishPlayer.Permanent? sacrifice,
        ReservedPermanents reserved)
    {
        Refresh(unavailable, tapTreasures, cost, reserve, forecast, sacrifice, reserved);
        if (untappedOnly)
        {
            _sources.AsSpan(0, _floating.Count).Clear();
        }

        int manaSources = _sourceCount;
        if (convoke)
        {
            foreach (var creature in player.Board)
            {
                if (_additionalTaps?.ContainsValue(creature) != true && creature.Creature && !creature.Tapped && (allowReadyConvoke || player.AfterCombat || !player.CanDeclareAttacker(creature))
                    && !unavailable.Contains(creature.Id) && !reserved.Contains(creature) && Array.IndexOf(_owners, creature, 0, manaSources) < 0)
                {
                    ManaColor colors = creature.Card.CreatureColors;
                    Add(new Mana(colors == ManaColor.None ? GenericConvoke : colors, 1), creature);
                    _groups?.BindConvoke(this, creature, _sourceCount - 1);
                }
            }
        }

        return manaSources;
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

    /// <summary>Excludes the intended spell, pending pieces, and held answers from mana discards.</summary>
    private bool CanDiscardForMana(int id, int excluded, ReadOnlySpan<int> pending) =>
        id != excluded && !pending.Contains(id) && !player.Policy.IsPiece(id) && !GoldfishPolicy.IsHeldAnswer(player.Card(id));

    /// <summary>Finds a sequence of rituals that can fund the target cost without committing the casts.</summary>
    internal List<int>? PlanRituals(Cost cost, int tax = 0, Cost? reserve = null,
        ReadOnlySpan<int> unavailable = default, ReadOnlySpan<int> pending = default, int excluded = -1, int effectLife = 0,
        Span<int> manaLeft = default, GoldfishCombos.PendingLine? line = null)
    {
        if (!cost.IsPayable || !player.Hand.Any(id => player.RitualForecast(player.Card(id)).Amount > 0))
        {
            return null;
        }

        bool needsVictim = excluded >= 0 && NeedsCreature(player.Card(excluded));
        foreach (int id in pending)
        {
            needsVictim |= NeedsCreature(player.Card(id));
        }
        bool retry = false;
        var plan = PlanRitualOrder(cost, tax, reserve, unavailable, pending, excluded, effectLife, manaLeft,
            player.Hand, line, needsVictim, ref retry);
        if (plan is not null || !retry)
        {
            return plan;
        }

        // Try another opening ritual if the first used up a restricted cast or left a limit in play.
        // Retain hand order for the other cards and bound the extra work on large hands.
        int attemptsLeft = 8;
        if (needsVictim)
        {
            // Moving a single ritual to the front cannot skip an early sacrifice
            // when two or more other rituals must resolve before the follow-up.
            var safe = player.Hand.FindAll(id => player.Card(id).Ritual?.SacrificeCreature != true);
            if (safe.Count < player.Hand.Count)
            {
                plan = PlanRitualOrder(cost, tax, reserve, unavailable, pending, excluded, effectLife, manaLeft,
                    safe, line, needsVictim, ref retry);
                if (plan is not null)
                {
                    return plan;
                }
            }
        }
        var order = new List<int>(player.Hand);
        for (int index = 1; index < order.Count && attemptsLeft > 0; index++)
        {
            int id = order[index];
            if (id == excluded || pending.Contains(id) || player.RitualForecast(player.Card(id)).Amount <= 0)
            {
                continue;
            }
            attemptsLeft--;
            order.RemoveAt(index);
            order.Insert(0, id);
            plan = PlanRitualOrder(cost, tax, reserve, unavailable, pending, excluded, effectLife, manaLeft,
                order, line, needsVictim, ref retry);
            if (plan is not null)
            {
                return plan;
            }
            order.RemoveAt(0);
            order.Insert(index, id);
        }
        return null;
    }

    private List<int>? PlanRitualOrder(Cost cost, int tax, Cost? reserve, ReadOnlySpan<int> unavailable,
        ReadOnlySpan<int> pending, int excluded, int effectLife, Span<int> manaLeft, List<int> order,
        GoldfishCombos.PendingLine? line, bool needsVictim, ref bool retry)
    {
        bool table = player.Driver.KeepsReserveUntapped;
        int life = (int)Math.Ceiling(player.Driver.Life) - 1;
        int floatingCount = _floating.Count;
        bool tracksCreatures = needsVictim || player.Hand.Any(id => player.Card(id).Ritual?.SacrificeCreature == true);
        // Choosing a color for one payment must not bind an untapped source for the next.
        bool tracksConditions = player.HasRestrictedMana || player.HasPowerMana || player.HasChargeOutput || player.Board.Exists(source =>
            source.Card.ConditionalMana is ManaCondition.LegendaryColors or ManaCondition.MinimumArtifacts);
        RitualSources? forecast = _groups is null && !tracksCreatures && !tracksConditions ? null : new(_floating, Treasure);
        if (forecast is null)
        {
            Refresh(unavailable);
        }
        if (life < effectLife || (player.MayCastSequence(pending, excluded)
            && CanPayFollowup(cost, tax, reserve, life - effectLife, table, floatingCount,
                unavailable, forecast, 0, pending, excluded, line?.Required)))
        {
            return null;
        }

        // Spend only scratch mana until a legal sequence pays for the follow-up.
        List<int> plan = [];
        GoldfishCastingRestrictions.Projection earlier = default;
        bool landGrantPlanned = false;
        int tokens = 0;
        foreach (int id in order)
        {
            GoldfishCard card = player.Card(id);
            Mana output = player.RitualForecast(card, forecast?.Sacrificed);
            if (output.Amount <= 0 || id == excluded || pending.Contains(id)
                || (landGrantPlanned && card.Ritual?.SacrificeLandUntilEndOfTurn == true))
            {
                continue;
            }

            // A victim still imposes its restriction on the spell that sacrifices it.
            if (player.Driver.ChecksCastingRestrictions && !player.Driver.MayCastSpell(card, true, earlier))
            {
                retry = true;
                continue;
            }

            GoldfishPlayer.Permanent? victim = null;
            if (card.Ritual?.SacrificeCreature == true)
            {
                victim = player.RitualSacrifice(forecast!.Sacrificed, line?.Required);
                if (victim is null && tokens == 0)
                {
                    continue;
                }
            }

            int lifeLoss = GoldfishPolicy.LifeLoss(player, id);
            if (life < lifeLoss)
            {
                continue;
            }

            Cost ritualCost = player.CostToPay(id, out int ritualTax);
            if (!CanPayRitualPlanCost(ritualCost, ritualTax, table ? reserve : null, life - lifeLoss,
                table, floatingCount, unavailable, forecast, out int pain, victim))
            {
                continue;
            }

            plan.Add(id);
            // A second grant cannot create another set of lands. A sacrificed creature also loses its mana ability.
            landGrantPlanned |= card.Ritual?.SacrificeLandUntilEndOfTurn == true;
            if (victim is not null)
            {
                if (AvailableTreasure(victim, forecast))
                {
                    forecast!.Treasure--;
                }
                tokens += player.ForecastDeathTokens(victim, forecast!.Sacrificed);
                forecast.Sacrifice(victim);
            }
            else if (card.Ritual?.SacrificeCreature == true)
            {
                tokens--;
            }
            if (forecast is null)
            {
                SpendForecastMana(output, ref floatingCount);
            }
            else
            {
                // Keep the grant attached to each land. A creature cost can consume an animated land first.
                if (card.Ritual?.SacrificeLandUntilEndOfTurn == true)
                {
                    forecast.LandSacrificeColors = output.Colors;
                    output = default;
                }
                SpendGroupedForecast(forecast, output);
                floatingCount = forecast.Floating.Count;
            }
            life -= ritualCost.Life + lifeLoss + pain;
            if (player.Driver.ChecksCastingRestrictions)
            {
                earlier = earlier.After(card) with { Sacrificed = forecast?.Sacrificed };
                if (!(line?.CanFollow(pending, earlier) ?? player.MayCastSequence(pending, excluded, earlier)))
                {
                    retry = true;
                    continue;
                }
            }
            if (life >= effectLife && CanPayFollowup(cost, tax, reserve, life - effectLife, table,
                floatingCount, unavailable, forecast, tokens, pending, excluded, line?.Required))
            {
                MeasureManaLeft(manaLeft, _sourceCount, floatingCount);
                return plan;
            }
            // Another opening ritual can leave a creature available for the follow-up.
            retry |= needsVictim && victim is not null;
        }

        return null;
    }

    // After tapping a source, the excess is mana in the pool. It retains any
    // spending restriction, but cannot be exchanged for a different tap ability.
    private static Mana AfterSpending(Mana source, int amount) => source with
    {
        Amount = source.Amount - amount,
        GrantedTapAlternative = amount == 0 ? source.GrantedTapAlternative : ManaColor.None,
        UsesTapGrant = amount == 0 && source.UsesTapGrant,
        MergedTapColors = amount == 0 ? source.MergedTapColors : ManaColor.None,
    };

    private void SpendForecastMana(Mana output, ref int floatingCount)
    {
        for (int i = 0; i < _sourceCount; i++)
        {
            _sources[i] = AfterSpending(_sources[i], _spent[i]);
        }

        // Match real payment order: floating mana, Treasure, then untapped permanents.
        for (int i = floatingCount + 1; i < _sourceCount; i++)
        {
            if (_spent[i] == 0)
            {
                continue;
            }

            InsertForecastFloatingMana(floatingCount++, i, _sources[i]);
        }

        Add(default);
        InsertForecastFloatingMana(floatingCount++, _sourceCount - 1, output);
    }

    /// <summary>Moves mana into the forecast's floating pool, where it no longer costs life.</summary>
    private void InsertForecastFloatingMana(int index, int last, Mana mana)
    {
        Array.Copy(_sources, index, _sources, index + 1, last - index);
        Array.Copy(_owners, index, _owners, index + 1, last - index);
        _owners[index] = null;
        _sources[index] = mana;
        if (_hasDamageMana)
        {
            Array.Copy(_damageColors, index, _damageColors, index + 1, last - index);
            _damageColors[index] = ManaColor.None;
        }
    }

    /// <summary>Checks a forecast payment against the life left after earlier rituals.</summary>
    private bool CanPayRitualPlanCost(Cost cost, int tax, Cost? reserve, int life, bool table, int floatingCount,
        ReadOnlySpan<int> unavailable, RitualSources? forecast, out int pain, GoldfishPlayer.Permanent? sacrifice = null)
    {
        if (forecast is not null)
        {
            return TryPreparePayment(cost, tax, reserve, life, table, unavailable, convoke: false, untappedOnly: false,
                allowReadyConvoke: false, forecast, out _, out pain, sacrifice);
        }

        pain = 0;
        if (!CanPay(cost, tax, reserve, life, persistentReserve: table, floatingCount: floatingCount))
        {
            return false;
        }

        return SurvivesPayment(cost, tax, reserve, life, _sourceCount, table, floatingCount, out pain);
    }

    /// <summary>Pays for and casts the selected rituals in their planned order.</summary>
    internal bool CastRituals(List<int> rituals, ReadOnlySpan<int> unavailable = default, Cost? reserve = null,
        IReadOnlyList<GoldfishPlayer.Permanent>? protectedPieces = null)
    {
        foreach (int id in rituals)
        {
            bool needsCreature = player.Card(id).Ritual?.SacrificeCreature == true;
            var victim = needsCreature ? player.RitualSacrifice(protectedPieces: protectedPieces) : null;
            if (player.Driver.Finished || (needsCreature && victim is null)
                || !Pay(player.CostToPay(id, out int tax), tax, reserve: reserve,
                    unavailable: unavailable, effectLife: GoldfishPolicy.LifeLoss(player, id), sacrifice: victim)
                || !player.Cast(id, ritualVictim: victim))
            {
                return false;
            }
        }

        return true;
    }

    private readonly record struct TapGrants(ManaColor Artifacts, ManaColor Tokens)
    {
        internal bool Any => (Artifacts | Tokens) != ManaColor.None;
    }

    internal ManaColor GrantedTokenColors => GrantedColors(null).Tokens;

    private bool HasTapGrants => player.HasArtifactTapMana || player.HasTokenTapMana;

    // Only token tap abilities use the token's own tap symbol. An artifact grant can also
    // tap a newly entered creature because the permanent providing that grant pays the cost.
    private ManaColor TapColors(TapGrants grants, GoldfishPlayer.Permanent source)
    {
        ManaColor colors = source.Artifact ? grants.Artifacts : ManaColor.None;
        if (grants.Tokens != ManaColor.None && source.Id == -1 && player.Ready(source)
            && _additionalTaps?.ContainsValue(source) != true)
        {
            colors |= grants.Tokens;
        }
        return colors;
    }

    private TapGrants GrantedColors(RitualSources? forecast, int manaSources = 0)
    {
        ManaColor artifacts = ManaColor.None;
        ManaColor tokens = ManaColor.None;
        if (HasTapGrants)
        {
            foreach (var source in player.Board)
            {
                if (source.Removed || forecast?.Sacrificed?.Contains(source) == true
                    || (manaSources > 0 && source == _additionalSacrifice))
                {
                    continue;
                }
                foreach (var effect in source.Card.Effects)
                {
                    if (effect.Trigger != Trigger.Continuous || effect.Kind is not (EffectKind.ArtifactTapMana or EffectKind.GrantTokenMana))
                    {
                        continue;
                    }

                    int charge = source.Charge - (forecast?.ChargeSpent.GetValueOrDefault(source) ?? 0);
                    for (int i = 0; i < manaSources; i++)
                    {
                        if (_owners[i] != source || _spent[i] == 0)
                        {
                            continue;
                        }
                        if (_sources[i].ConsumesCharge)
                        {
                            charge -= _spent[i];
                        }
                        else if (SacrificesSource(i, source))
                        {
                            charge = -1;
                            break;
                        }
                    }
                    if (charge >= effect.MinimumCharge)
                    {
                        artifacts |= effect.ArtifactTapColor;
                        tokens |= effect.TokenTapColor;
                    }
                }
            }
        }
        return new(artifacts, tokens);
    }

    /// <summary>Tests the native and granted mana abilities without reusing a physical source.</summary>
    private bool CanPayWithTapGrant(Cost cost, int tax, Cost? reserve, int life, int manaSources, bool persistentReserve,
        int floatingCount)
    {
        if (CanPay(cost, tax, reserve, life, manaSources, persistentReserve, floatingCount))
        {
            // Prefer a tap to sacrificing the source or tapping a second creature.
            if (HasTapGrants)
            {
                for (int i = floatingCount + 1; i < manaSources; i++)
                {
                    Mana native = _sources[i];
                    if (_spent[i] == 0 || native.GrantedTapAlternative == ManaColor.None || _owners[i] is not { } owner
                        || (!SacrificesSource(i, owner) && _additionalTaps?.ContainsKey(owner) != true))
                    {
                        continue;
                    }

                    _sources[i] = TapGrant(native.GrantedTapAlternative);
                    if (!CanPay(cost, tax, reserve, life, manaSources, persistentReserve, floatingCount))
                    {
                        _sources[i] = native;
                        if (!CanPay(cost, tax, reserve, life, manaSources, persistentReserve, floatingCount))
                        {
                            return false;
                        }
                    }
                }
            }
            return true;
        }

        if (!HasTapGrants && !player.HasRestrictedMana)
        {
            return false;
        }

        // A multi-mana permanent can supply its own output or a granted tap, never both.
        int alternatives = 0;
        int restricted = 0;
        for (int i = 0; i < manaSources; i++)
        {
            Mana native = _sources[i];
            if (native.GrantedTapAlternative == ManaColor.None)
            {
                continue;
            }

            alternatives++;
            if (native.NoncreatureSpellOnly || native.InstantOrSorceryOnly)
            {
                restricted++;
            }
            _sources[i] = TapGrant(native.GrantedTapAlternative);
            if (CanPay(cost, tax, reserve, life, manaSources, persistentReserve, floatingCount))
            {
                return true;
            }

            _sources[i] = native;
        }

        // Try smaller sets first. Otherwise the first source can consume the search
        // budget even when its printed output is the only way to pay another symbol.
        int limit = cost.Symbols.Count + (reserve?.Symbols.Count ?? 0);
        if (restricted > 0 && reserve is not null && (cost.InstantOrSorcerySpell != reserve.InstantOrSorcerySpell
            || (cost.NoncreatureSpellSlot == 0) != (reserve.NoncreatureSpellSlot == 0)))
        {
            // The other payment cannot use native spell-only mana even for generic costs.
            // A two-brid symbol already contributes one unit to the bound above.
            bool firstRestricted = cost.InstantOrSorcerySpell != reserve.InstantOrSorcerySpell
                ? cost.InstantOrSorcerySpell : cost.NoncreatureSpellSlot != 0;
            var other = firstRestricted ? reserve : cost;
            long generic = (long)other.Generic + (firstRestricted ? 0 : tax);
            foreach (var symbol in other.Symbols)
            {
                generic += Math.Max(0, symbol.GenericAlternative - 1);
            }
            limit += (int)Math.Min(restricted, generic);
        }
        int budget;
        for (int needed = 2; needed <= Math.Min(limit, alternatives); needed++)
        {
            // Reserve attempts for each size. A payment with three red symbols
            // must still try three grants after exhausting the pairs.
            budget = 64;
            if (TryGrants(0, alternatives, needed))
            {
                return true;
            }
        }
        return false;

        bool TryGrants(int start, int remaining, int needed)
        {
            HashSet<Mana>? seen = null;
            for (int i = start; i < manaSources && remaining >= needed && budget > 0; i++)
            {
                Mana native = _sources[i];
                if (native.GrantedTapAlternative == ManaColor.None)
                {
                    continue;
                }

                remaining--;
                // Plain taps with equal outputs are interchangeable at this depth.
                // Recurse before skipping copies so several copies can still pay together.
                bool plain = native.Amount > 1 && _damageColors[i] == ManaColor.None
                    && _owners[i] is { Card.ConditionalMana: ManaCondition.None, ResourceToken: null } owner
                    && owner != _additionalSacrifice && !SacrificesSource(i, owner)
                    && _additionalTaps?.ContainsKey(owner) != true;
                if (plain && !(seen ??= []).Add(native))
                {
                    continue;
                }
                _sources[i] = TapGrant(native.GrantedTapAlternative);
                if (needed == 1)
                {
                    budget--;
                    if (CanPay(cost, tax, reserve, life, manaSources, persistentReserve, floatingCount))
                    {
                        return true;
                    }
                }
                else if (TryGrants(i + 1, remaining, needed - 1))
                {
                    return true;
                }
                _sources[i] = native;
            }
            return false;
        }
    }

    /// <summary>Checks current sources for a payment that satisfies the cost and retained reserve.</summary>
    private bool CanPay(Cost cost, int tax, Cost? reserve, int life, int manaSources = -1, bool persistentReserve = false,
        int floatingCount = -1)
    {
        if (_hasOneColorOutput)
        {
            // Commit to one color per source before matching individual pips. Leave the chosen
            // color on the source so any excess mana floats in that same color.
            ManaColor needed = (NeededColors(cost) | NeededColors(reserve)) & AnyColor;
            int budget = 256;
            return ChooseOutput(0, needed == ManaColor.None ? ManaColor.Blue : needed, ref budget,
                cost, tax, reserve, life, manaSources, persistentReserve, floatingCount);
        }
        return CanPaySelected(cost, tax, reserve, life, manaSources, persistentReserve, floatingCount);
    }

    private bool ChooseOutput(int index, ManaColor needed, ref int budget, Cost cost, int tax, Cost? reserve, int life,
        int manaSources, bool persistentReserve, int floatingCount)
    {
        for (int i = index; i < _sourceCount; i++)
        {
            Mana source = _sources[i];
            if (!source.OneColorOutput)
            {
                continue;
            }
            // Copies can make this combinatorial. Only consider colors relevant to this payment.
            Mana basic = _owners[i]!.Card.PermanentMana;
            for (int bit = 1; bit <= (int)ManaColor.Colorless && budget > 0; bit <<= 1)
            {
                var color = (ManaColor)bit;
                if (color == ManaColor.Colorless ? basic.Amount <= 0 : (color & needed) == 0)
                {
                    continue;
                }
                budget--;
                _sources[i] = color == ManaColor.Colorless
                    ? basic with { GrantedTapAlternative = source.GrantedTapAlternative, OneColorOutput = true }
                    : source with { Colors = color };
                if (ChooseOutput(i + 1, needed, ref budget, cost, tax, reserve, life, manaSources, persistentReserve, floatingCount))
                {
                    // The matcher prefers fixed sources. Any surplus now has a fixed color too.
                    _sources[i] = _sources[i] with { OneColorOutput = false };
                    return true;
                }
            }
            _sources[i] = source;
            return false;
        }
        return CanPaySelected(cost, tax, reserve, life, manaSources, persistentReserve, floatingCount);
    }

    private bool CanPaySelected(Cost cost, int tax, Cost? reserve, int life, int manaSources, bool persistentReserve,
        int floatingCount)
    {
        floatingCount = floatingCount < 0 ? _floating.Count : floatingCount;
        SetLegendaryColorChoices(_sources.AsSpan(0, _sourceCount), cost.LegendarySpell);
        return cost.Generic + cost.Symbols.Count + tax <= Total()
            && ((ManaPayment.TryPay(_sources.AsSpan(0, _sourceCount), cost, _spent.AsSpan(0, _sourceCount), life, tax)
                    && (reserve is null || LeavesAnswer(reserve, life - cost.Life, manaSources < 0 ? _sourceCount : manaSources,
                        persistentReserve, floatingCount)))
                || (reserve is not null && (player.Driver.KeepsReserveUntapped
                    || cost.InstantOrSorcerySpell != reserve.InstantOrSorcerySpell
                    || (cost.NoncreatureSpellSlot == 0) != (reserve.NoncreatureSpellSlot == 0))
                    && TryPayWithReserve(cost, reserve, tax, life, manaSources, persistentReserve, floatingCount)));
    }

    /// <summary>Checks the chosen allocation before any taps or discards, including the life needed for a reserve.</summary>
    private bool SurvivesPayment(Cost cost, int tax, Cost? reserve, int life, int manaSources,
        bool persistentReserve, int floatingCount, out int damage)
    {
        damage = 0;
        if (!_hasDamageMana)
        {
            return true;
        }

        if (CanSurviveAllocation(out damage))
        {
            return true;
        }

        // A generic payment can consume the only safe source of a reserved color. Match both costs together once.
        return reserve is not null
            && TryPayWithReserve(cost, reserve, tax, life, manaSources, persistentReserve, floatingCount)
            && CanSurviveAllocation(out damage);

        bool CanSurviveAllocation(out int paymentDamage)
        {
            paymentDamage = ManaDamage(_sources.AsSpan(0, _sourceCount), _spent, cost, tax, life, manaSources, floatingCount);
            int left = life - cost.Life - paymentDamage;
            return left >= 0 && (reserve is null
                || LeavesAnswer(reserve, left, manaSources, persistentReserve, floatingCount, checkDamage: true));
        }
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
        if (persistentReserve && _powerSlots is { Count: > 0 })
        {
            foreach (int slot in _powerSlots.Keys)
            {
                usable[slot] = default;
            }
        }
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
                // Charge counters persist independently, unlike mana from a tap ability.
                usable[i] = usable[i].ConsumesCharge ? usable[i] with { Amount = usable[i].Amount - _spent[i] } : default;
            }
        }

        return ManaPayment.TryPay(usable, cost, _spent.AsSpan(0, _sourceCount), life, tax)
            && ((!_usesConditionalMana && !_hasLegendaryColorChoice)
                || LeavesAnswer(reserve, life - cost.Life, count, persistentReserve, floatingCount));
    }

    /// <summary>Checks whether unspent eligible sources can still pay for the reserved answer.</summary>
    private bool LeavesAnswer(Cost cost, int life, int manaSources, bool persistentReserve, int floatingCount,
        bool checkDamage = false)
    {
        if (cost.Generic + cost.Symbols.Count > Total() - SpentTotal() + _treasuresForReserve)
        {
            return false;
        }

        Span<Mana> remaining = manaSources <= ManaPayment.StackSourceLimit
            ? stackalloc Mana[manaSources] : new Mana[manaSources];
        Span<int> spent = manaSources <= ManaPayment.StackSourceLimit
            ? stackalloc int[manaSources] : new int[manaSources];
        var conditions = ConditionsAfterPayment(floatingCount, manaSources);
        for (int i = 0; i < manaSources; i++)
        {
            remaining[i] = persistentReserve && (i < floatingCount || _powerSlots?.ContainsKey(i) == true
                || (i > floatingCount && _spent[i] > 0 && !_sources[i].ConsumesCharge))
                ? default
                : RemainingMana(i, conditions);
        }

        if (_treasuresForReserve > 0)
        {
            // A Treasure token tapped during the payment cannot pay again. An unused one
            // can still be sacrificed for any color instead of using a granted tap ability.
            int available = _treasuresForReserve;
            for (int i = floatingCount + 1; i < manaSources; i++)
            {
                if (_owners[i] is not { } piece)
                {
                    continue;
                }
                if (AvailableTreasure(piece, _conditionalForecast))
                {
                    remaining[i] = default;
                    if (_spent[i] > 0)
                    {
                        available--;
                    }
                }
                if (_spent[i] > 0 && AdditionalTap(piece, i) is { } helper && AvailableTreasure(helper, _conditionalForecast))
                {
                    available--;
                }
            }
            remaining[floatingCount] = new Mana(AnyColor, available);
        }

        SetLegendaryColorChoices(remaining, cost.LegendarySpell);
        return ManaPayment.TryPay(remaining, cost, spent, life)
            && (!checkDamage || ManaDamage(remaining, spent, cost, 0, life, manaSources, floatingCount) + cost.Life <= life);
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
        // This distinguishes that ability from paying a colorless symbol with the same source.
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
        && player.Board.Exists(source => source.Card.Effects.Any(effect =>
            effect.Kind == EffectKind.LegendaryCreatureMana && source.IsActive(effect)));

    private bool AvailableTreasure(GoldfishPlayer.Permanent token, RitualSources? forecast) =>
        token.ResourceToken == GoldfishTokenType.Treasure && !token.Tapped && player.Ready(token)
        && forecast?.Spent.Contains(token) != true;

    /// <summary>Identifies an owner that is sacrificed instead of tapped when used for mana.</summary>
    private static bool SacrificesForMana(GoldfishPlayer.Permanent owner) =>
        owner.Card.SacrificeMana.Amount > 0 && owner.Card.PermanentMana.Amount == 0 && !owner.Land;

    // A helper may become tapped during payment. Only the chosen mana mode can sacrifice it.
    private bool TapBeforeSacrifices(int index, GoldfishPlayer.Permanent owner) =>
        !_sources[index].ConsumesCharge && (owner.Card.ConditionalMana != ManaCondition.None
            || _sources[index].UsesTapGrant || _sources[index].MergedTapColors != ManaColor.None);

    private bool SacrificesSource(int index, GoldfishPlayer.Permanent owner) =>
        _sources[index].SacrificesLand || (!_sources[index].UsesTapGrant && SacrificesForMana(owner));

    /// <summary>Collects the modeled mana colors available from the pilot's legendary permanents.</summary>
    private ManaColor LegendaryColors(int manaSources = 0)
    {
        ManaColor colors = ManaColor.None;
        foreach (var source in player.Board)
        {
            if (!source.Removed && source.Card.IsLegendary && (source.Creature || source.Card.IsPlaneswalker)
                && _conditionalForecast?.Sacrificed?.Contains(source) != true
                && (manaSources == 0 || source != _additionalSacrifice))
            {
                int index = manaSources > 0 ? Array.IndexOf(_owners, source, 0, manaSources) : -1;
                if (index < 0 || _spent[index] == 0 || !SacrificesSource(index, source))
                {
                    colors |= source.Card.PermanentColors;
                }
            }
        }

        return colors;
    }

    private int CurrentArtifacts() => player.ArtifactCount
        - (_conditionalForecast?.Sacrificed?.Count(source => source.Artifact) ?? 0)
        - (_conditionalForecast?.UntrackedTreasuresSpent ?? 0);

    /// <summary>Calculates remaining artifacts and legendary colors after the planned payment.</summary>
    private (int Artifacts, ManaColor Legendary, TapGrants Granted) ConditionsAfterPayment(int floatingCount, int manaSources)
    {
        if (!_usesConditionalMana)
        {
            return default;
        }

        int artifacts = CurrentArtifacts() - _spent[floatingCount];
        if (_additionalSacrifice is { Artifact: true })
        {
            artifacts--;
        }
        for (int i = floatingCount + 1; i < manaSources; i++)
        {
            if (_spent[i] > 0 && _owners[i] is { Artifact: true } owner && SacrificesSource(i, owner))
            {
                artifacts--;
            }
        }

        return (artifacts, LegendaryColors(manaSources), GrantedColors(_conditionalForecast, manaSources));
    }

    /// <summary>Computes the remaining mana of one source after spending and conditional-source adjustments.</summary>
    private Mana RemainingMana(int index, (int Artifacts, ManaColor Legendary, TapGrants Granted) conditions)
    {
        if (_additionalSacrifice is not null && (_owners[index] == _additionalSacrifice
            || (_spent[index] == 0 && _powerSlots?.GetValueOrDefault(index) == _additionalSacrifice)))
        {
            return default;
        }
        Mana left = _sources[index] with { Amount = _sources[index].Amount - _spent[index] };
        if (left.UsesTapGrant)
        {
            var owner = _owners[index]!;
            var live = TapColors(conditions.Granted, owner);
            if (owner.Card.RestrictedSpellMana.Amount > 0 && player.Ready(owner))
            {
                live |= owner.Card.PermanentMana.Colors;
            }
            return Retain(live);
        }
        if (left.MergedTapColors != ManaColor.None)
        {
            var live = left.MergedTapColors & TapColors(conditions.Granted, _owners[index]!);
            left = left with { Colors = left.NativeTapColors | live, MergedTapColors = live };
        }
        return _owners[index]?.Card.ConditionalMana switch
        {
            ManaCondition.LegendaryColors => Retain(conditions.Legendary | left.MergedTapColors),
            ManaCondition.MinimumArtifacts when conditions.Artifacts < _owners[index]!.Card.ManaArtifactThreshold =>
                Retain(left.MergedTapColors),
            _ => left,
        };

        Mana Retain(ManaColor available) => (left.Colors & available) == ManaColor.None
            ? default : left with { Colors = left.Colors & available };
    }

    /// <summary>Rebuilds the source list from floating mana, resources, and usable permanents.</summary>
    private void Refresh(ReadOnlySpan<int> unavailable = default, bool tapTreasures = false, Cost? cost = null,
        Cost? reserve = null, RitualSources? forecast = null, GoldfishPlayer.Permanent? sacrifice = null,
        ReservedPermanents reserved = default)
    {
        _sourceCount = 0;
        _powerSlots?.Clear();
        _treasuresForReserve = 0;
        _additionalTaps?.Clear();
        _usesConditionalMana = false;
        _conditionalForecast = forecast;
        _additionalSacrifice = sacrifice;
        _hasDamageMana = false;
        _hasLegendaryColorChoice = false;
        _hasOneColorOutput = false;
        foreach (Mana mana in forecast?.Floating ?? _floating)
        {
            Add(mana);
        }

        int treasure = tapTreasures ? 0 : forecast?.Treasure ?? Treasure;
        if (treasure > 0 && sacrifice is not null && AvailableTreasure(sacrifice, forecast))
        {
            treasure--;
        }
        if (treasure > 0 && reserved.HasTreasure)
        {
            foreach (var token in player.Board)
            {
                if (token != sacrifice && reserved.CannotSacrifice(token) && AvailableTreasure(token, forecast))
                {
                    treasure--;
                }
            }
        }
        Add(new Mana(AnyColor, treasure));
        bool canTapLegendary = CanTapLegendaryCreature;
        TapGrants grants = GrantedColors(forecast);
        _usesConditionalMana |= grants.Any;
        int? artifacts = null;
        ManaColor? legendary = null;
        foreach (var permanent in player.Board)
        {
            if (unavailable.Contains(permanent.Id) || reserved.Contains(permanent) || forecast?.Sacrificed?.Contains(permanent) == true)
            {
                continue;
            }

            // Removing counters is independent of tapping the same artifact for another ability.
            if (permanent.Card.ChargeMana && !permanent.Land)
            {
                int charge = permanent.Charge - (forecast?.ChargeSpent.GetValueOrDefault(permanent) ?? 0);
                if (charge > 0)
                {
                    Add(new Mana(AnyColor, charge) { ConsumesCharge = true }, permanent);
                }
            }

            if (forecast?.Spent.Contains(permanent) == true || (permanent.Land && _additionalTaps?.ContainsValue(permanent) == true))
            {
                continue;
            }

            ManaColor landSacrifice = permanent.Tapped && permanent.Land
                ? player.LandSacrificeColors(permanent) | (forecast?.LandSacrificeColors ?? ManaColor.None)
                : ManaColor.None;
            if (landSacrifice != ManaColor.None
                && permanent != sacrifice && permanent != reserved.KeepInPlay)
            {
                Add(new Mana(landSacrifice, 1) { SacrificesLand = true }, permanent);
                continue;
            }

            GoldfishCard card = permanent.Card;
            if (permanent.Tapped)
            {
                continue;
            }
            Mana mana = card.ConditionalMana switch
            {
                // Keep the restriction until the matcher knows which cost this source pays.
                ManaCondition.NoncreatureSpell => cost is not { NoncreatureSpellSlot: 0 } || reserve is { NoncreatureSpellSlot: not 0 }
                    ? card.PermanentMana with { NoncreatureSpellOnly = true } : default,
                ManaCondition.LegendaryColors => new Mana(legendary ??= LegendaryColors(), 1),
                ManaCondition.MinimumArtifacts => (artifacts ??= CurrentArtifacts()) >= card.ManaArtifactThreshold
                    ? card.PermanentMana : default,
                _ => permanent.Land ? permanent.LandMana : card.PermanentMana.Amount > 0 ? card.PermanentMana : card.SacrificeMana,
            };
            if (!permanent.Land && card.Rules.Count > 0 && NeedsCreatureTap(permanent) && player.Ready(permanent))
            {
                mana = WithCreatureMana(permanent, unavailable, forecast, grants.Tokens != ManaColor.None,
                    grants.Artifacts != ManaColor.None, reserved);
            }

            if (player.HasChargeOutput && !permanent.Land && permanent.Charge > 0
                && GoldfishPlayer.Grants(permanent, EffectKind.ManaEqualToCharge))
            {
                mana = new Mana(AnyColor, permanent.Charge) { OneColorOutput = true };
                _hasOneColorOutput = true;
            }

            bool inTreasurePool = permanent.ResourceToken == GoldfishTokenType.Treasure && !tapTreasures && player.Ready(permanent);
            ManaColor granted = TapColors(grants, permanent);
            if (card.RestrictedSpellMana.Amount > 0 && player.Ready(permanent)
                && (cost is null or { InstantOrSorcerySpell: true } || reserve is { InstantOrSorcerySpell: true }))
            {
                // The ordinary tap competes with the restricted tap and external grants.
                granted |= card.PermanentMana.Colors;
                mana = card.RestrictedSpellMana;
            }
            if (canTapLegendary && permanent.Creature && card.IsLegendary && card.SacrificeMana.Amount == 0
                && !inTreasurePool && (mana.Amount <= 1 || !player.Ready(permanent)))
            {
                // One tap can use the legendary ability or a grant, including a colorless grant.
                Add(new Mana(AnyColor | granted, 1)
                {
                    NativeTapColors = AnyColor,
                    MergedTapColors = granted,
                }, permanent);
            }
            else
            {
                // A creature can tap before being sacrificed for the spell, but cannot be sacrificed twice.
                bool nativeReady = mana.Amount > 0 && mana.Colors != ManaColor.None && player.Ready(permanent)
                    && (!SacrificesForMana(permanent) || (permanent != sacrifice && permanent != reserved.KeepInPlay));
                if (granted != ManaColor.None && !inTreasurePool)
                {
                    Mana available = !nativeReady ? TapGrant(granted)
                        : mana.Amount == 1 && !SacrificesForMana(permanent) && !mana.LegendaryColorChoice
                            && !mana.NoncreatureSpellOnly && _additionalTaps?.ContainsKey(permanent) != true
                            ? mana with
                            {
                                Colors = mana.Colors | granted,
                                NativeTapColors = mana.Colors,
                                MergedTapColors = granted,
                            }
                            : mana with { GrantedTapAlternative = granted };
                    Add(available, permanent, card.DamageManaColors);
                }
                else if (nativeReady)
                {
                    Add(mana, permanent, card.DamageManaColors);
                }
            }
        }

        if (player.HasPowerMana)
        {
            // These slots have no tap owner. Convoke and granted tap abilities remain independent.
            foreach (var piece in player.Board)
            {
                if (piece.Removed || piece.Land || piece.LastPowerManaTurn == player.Driver.Turn
                    || unavailable.Contains(piece.Id) || forecast?.Sacrificed?.Contains(piece) == true
                    || forecast?.PowerSpent?.Contains(piece) == true)
                {
                    continue;
                }
                foreach (var effect in piece.Card.Effects)
                {
                    if (effect.Kind != EffectKind.PowerMana || !piece.IsActive(effect))
                    {
                        continue;
                    }
                    int amount = GoldfishEffects.Power(player, piece);
                    if (amount > 0)
                    {
                        (_powerSlots ??= [])[_sourceCount] = piece;
                        Add(new Mana(effect.PowerManaColors, amount));
                    }
                    break;
                }
            }
        }

        if (_groups is not null)
        {
            _groups.Refresh(this, player, unavailable, NeededColors(cost) | NeededColors(reserve), forecast?.Spent, reserved);
        }
    }

    private static ManaColor NeededColors(Cost? cost)
    {
        ManaColor colors = ManaColor.None;
        if (cost is not null)
        {
            foreach (var symbol in cost.Symbols)
            {
                colors |= symbol.Colors;
            }
        }
        return colors;
    }

    private static bool NeedsCreatureTap(GoldfishPlayer.Permanent source)
    {
        foreach (var rule in source.Card.Rules)
        {
            if (rule.Actions[0].Action == GoldfishOperation.TapWithCreatureForMana && source.Charge >= rule.MinimumCharge)
            {
                return true;
            }
        }
        return false;
    }

    private GoldfishPlayer.Permanent? AdditionalTap(GoldfishPlayer.Permanent owner, int index) =>
        _sources[index].UsesTapGrant ? null : _additionalTaps?.GetValueOrDefault(owner);

    /// <summary>Pair a mana source with an otherwise idle creature, including one that just entered.</summary>
    private Mana WithCreatureMana(GoldfishPlayer.Permanent source, ReadOnlySpan<int> unavailable, RitualSources? forecast,
        bool canTapTokens, bool canTapArtifact, ReservedPermanents reserved)
    {
        GoldfishPlayer.Permanent? helper = null;
        foreach (var creature in player.Board)
        {
            if (creature.Creature && creature != source && !creature.Tapped && !creature.Removed
                && !unavailable.Contains(creature.Id) && !reserved.Contains(creature) && forecast?.Spent.Contains(creature) != true
                && _additionalTaps?.ContainsValue(creature) != true
                && creature.Card.PermanentMana.Amount == 0 && creature.Card.SacrificeMana.Amount == 0
                && !(creature.Artifact && canTapArtifact) && !(CanTapLegendaryCreature && creature.Card.IsLegendary)
                && creature.ResourceToken != GoldfishTokenType.Treasure && !NeedsCreatureTap(creature))
            {
                helper = creature;
                if (!creature.Land && (!canTapTokens || creature.Id != -1 || !player.Ready(creature)))
                {
                    break;
                }
            }
        }

        if (helper is null)
        {
            return default;
        }

        // A token or animated land might already have its own tap ability in the payment plan.
        if (helper.Land || (canTapTokens && helper.Id == -1))
        {
            int slot = Array.IndexOf(_owners, helper, 0, _sourceCount);
            if (slot >= 0)
            {
                _sources[slot] = default;
            }
        }
        (_additionalTaps ??= new())[source] = helper;
        return new Mana(AnyColor, 1);
    }

    /// <summary>Restrict selected sources to safe modes and charge only unavoidable uses of their damaging colors.</summary>
    private int ManaDamage(ReadOnlySpan<Mana> sources, ReadOnlySpan<int> spent, Cost cost, int tax, int life,
        int manaSources, int floatingCount)
    {
        if (cost.Symbols.Count == 0)
        {
            return 0;
        }

        int first = floatingCount + 1;
        while (first < manaSources && (spent[first] == 0 || _damageColors[first] == ManaColor.None))
        {
            first++;
        }
        if (first >= manaSources)
        {
            return 0;
        }

        if (sources.Length > ManaPayment.StackSourceLimit && _damageSources.Length < sources.Length)
        {
            _damageSources = new Mana[_sources.Length];
            _damageAssigned = new int[_sources.Length];
        }

        Span<Mana> used = sources.Length <= ManaPayment.StackSourceLimit
            ? stackalloc Mana[sources.Length] : _damageSources.AsSpan(0, sources.Length);
        Span<int> assigned = sources.Length <= ManaPayment.StackSourceLimit
            ? stackalloc int[sources.Length] : _damageAssigned.AsSpan(0, sources.Length);
        for (int i = 0; i < sources.Length; i++)
        {
            used[i] = sources[i] with { Amount = spent[i] };
        }

        int damage = 0;
        for (int i = first; i < manaSources; i++)
        {
            if (spent[i] == 0 || _damageColors[i] == ManaColor.None || sources[i].UsesTapGrant)
            {
                continue;
            }

            var full = used[i];
            // Only a still-active grant bypasses damage for a printed painful color.
            var painful = _damageColors[i] & ~sources[i].MergedTapColors;
            used[i] = full with { Colors = full.Colors & ~painful };
            if (!ManaPayment.TryPay(used, cost, assigned, life, tax))
            {
                used[i] = full;
                damage++;
            }
        }

        return damage;
    }

    /// <summary>Counts distinct colors spent, honoring required symbols before assigning generic mana.</summary>
    private int SunburstColors(Cost cost, int tax, int manaSources)
    {
        Span<bool> possible = stackalloc bool[32];
        possible.Clear();
        possible[0] = true;
        int best = 0;
        if (cost.Symbols.Count == 0)
        {
            return CountGeneric(_spent, possible);
        }

        // Replay only the units actually spent, including any convoke used to satisfy symbols.
        // This retains the payment solver's hybrid choices without spending a unit twice.
        Span<Mana> paid = _sourceCount <= ManaPayment.StackSourceLimit
            ? stackalloc Mana[_sourceCount] : new Mana[_sourceCount];
        Span<int> generic = _sourceCount <= ManaPayment.StackSourceLimit
            ? stackalloc int[_sourceCount] : new int[_sourceCount];
        Span<int> sources = cost.Symbols.Count <= ManaPayment.StackSourceLimit
            ? stackalloc int[cost.Symbols.Count] : new int[cost.Symbols.Count];
        for (int i = 0; i < _sourceCount; i++)
        {
            paid[i] = _sources[i] with { Amount = _spent[i] };
        }
        if (!ManaPayment.TryPay(paid, cost, generic, int.MaxValue, tax, sources))
        {
            throw new InvalidOperationException("The committed payment cannot satisfy its own mana cost.");
        }

        for (int i = 0; i < sources.Length; i++)
        {
            int source = sources[i];
            if (source >= 0 && source < manaSources)
            {
                generic[source]--;
                Include(possible, paid[source].Colors & cost.Symbols[i].Colors, 1);
            }
        }
        return CountGeneric(generic, possible);

        int CountGeneric(ReadOnlySpan<int> spent, Span<bool> masks)
        {
            for (int i = 0; i < manaSources; i++)
            {
                ManaColor colors = _sources[i].Colors;
                if (spent[i] > 0 && (colors & ManaColor.Colorless) == 0)
                {
                    Include(masks, colors, spent[i]);
                }
            }
            return best;
        }

        // Each unit can add one new color to any already achievable subset of the five colors.
        void Include(Span<bool> possible, ManaColor colors, int amount)
        {
            int options = (int)(colors & AnyColor);
            int units = Math.Min(amount, System.Numerics.BitOperations.PopCount((uint)options));
            for (int unit = 0; unit < units; unit++)
            {
                for (int mask = possible.Length - 1; mask >= 0; mask--)
                {
                    if (!possible[mask])
                    {
                        continue;
                    }
                    for (int choices = options & ~mask; choices != 0; choices &= choices - 1)
                    {
                        int next = mask | (choices & -choices);
                        possible[next] = true;
                        best = Math.Max(best, System.Numerics.BitOperations.PopCount((uint)next));
                    }
                }
            }
        }
    }

    /// <summary>Appends a mana source and records the permanent that provides it when applicable.</summary>
    private void Add(Mana mana, GoldfishPlayer.Permanent? owner = null, ManaColor damageColors = ManaColor.None)
    {
        if (_sourceCount == _sources.Length)
        {
            Array.Resize(ref _sources, _sourceCount * 2);
            Array.Resize(ref _owners, _sources.Length);
            Array.Resize(ref _spent, _sources.Length);
            Array.Resize(ref _damageColors, _sources.Length);
        }

        _sources[_sourceCount] = mana;
        _damageColors[_sourceCount] = damageColors;
        _hasDamageMana |= damageColors != ManaColor.None;
        _owners[_sourceCount++] = owner;
        _usesConditionalMana |= owner is { Card.ConditionalMana: not ManaCondition.None };
        _hasLegendaryColorChoice |= mana.LegendaryColorChoice;
    }

    /// <summary>Reports remaining mana from the current payment when the caller requests it.</summary>
    private void MeasureManaLeft(Span<int> result, int manaSources, int? floatingCount = null)
    {
        if (result.IsEmpty)
        {
            return;
        }

        int remaining = 0;
        var conditions = ConditionsAfterPayment(floatingCount ?? _floating.Count, manaSources);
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
