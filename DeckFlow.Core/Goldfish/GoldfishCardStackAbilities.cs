using System.Globalization;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal enum PlayerHexproofDuration { None, WhileControlled, UntilEndOfTurn }

/// <summary>Shared wording used to validate complete, independently schedulable abilities.</summary>
internal sealed record GoldfishCardStackAbilities(string Any, string Noncreature, string FirstNoncreature,
    string RequiredDraw, string OptionalDraw, string SourcePower, string Drain, string StaticWard, string TemporaryWard,
    string FirstStrike, string DoubleStrike, string Infect, string Flash, string Station, string Flying, string InstantSorceryDiscount)
{
    private readonly string[] _discount = InstantSorceryDiscount.TrimEnd('.').Split("{amount}", StringSplitOptions.None);

    internal bool TryDiscount(string text, out int amount)
    {
        amount = 0;
        var line = text.AsSpan().TrimEnd('.');
        if (_discount.Length != 2 || line.Length < _discount[0].Length + _discount[1].Length + 3
            || !line.StartsWith(_discount[0], StringComparison.OrdinalIgnoreCase)
            || !line.EndsWith(_discount[1], StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        var cost = line[_discount[0].Length..^_discount[1].Length];
        return cost is ['{', .., '}'] && int.TryParse(cost[1..^1], NumberStyles.None, CultureInfo.InvariantCulture, out amount)
            && amount > 0;
    }

    internal EffectKind? CombatAbility(string keyword) =>
        keyword.Equals(FirstStrike, StringComparison.OrdinalIgnoreCase) ? EffectKind.FirstStrike
        : keyword.Equals(DoubleStrike, StringComparison.OrdinalIgnoreCase) ? EffectKind.DoubleStrike
        : keyword.Equals(Infect, StringComparison.OrdinalIgnoreCase) ? EffectKind.Infect
        : null;

    internal bool SupportsCombatAbility(GoldfishCard card)
    {
        if (card.Effects is not [var ability])
        {
            return false;
        }
        string keyword = card.OracleText.Length == 0 ? Infect : card.OracleText;
        return CombatAbility(keyword) is { } kind && ability == new Effect(kind, Trigger.Continuous, 1);
    }

    internal bool SupportsEventKeyword(GoldfishCard card, string line)
    {
        if (line == Flash)
        {
            return card.IsInstantSpeed;
        }
        return card.Station is { } profile && (GoldfishCardProfiler.RuleLine(line) == Station
            || (card.HasFlying && GoldfishStation.TryTier(line, out int charge, out string text)
                && profile.Tiers.Contains(charge) && text == Flying));
    }

    // Restricted games can schedule only the complete, verified trigger. Full games also support
    // authored mappings for other printed instructions, including a rule among many abilities.
    internal bool SupportsOpponentTrigger(GoldfishCard card)
    {
        const CardType Sources = CardType.Creature | CardType.Artifact | CardType.Enchantment;
        if (!card.IsPermanent || card.IsLand || (card.Types & Sources) == 0 || (card.Types & ~Sources) != 0
            || card.IsCreature != card.Types.HasFlag(CardType.Creature) || card.Effects.Count != 0 || card.Rules is not [var rule]
            || rule.When != GoldfishRuleEvent.OpponentCastsSpell || rule.MinimumCharge != 0
            || rule.Controller is not null || rule.Spell is not null || rule.Actions is not [var action]
            || card.Lines is not [{ Status: GoldfishLineStatus.Read } line]
            || line.Text != rule.Line || card.OracleText != rule.Line)
        {
            return false;
        }

        string? trigger = rule.Scope switch
        {
            "any" => Any,
            "noncreature" => Noncreature,
            "firstNoncreatureEachTurn" => FirstNoncreature,
            _ => null,
        };
        if (trigger is null)
        {
            return false;
        }

        string amount = action.Count.ToString(CultureInfo.InvariantCulture);
        string instruction;
        if (action.Action == GoldfishOperation.DrainCaster && action.Count is > 0 and <= 100
            && action == new GoldfishRuleAction(GoldfishOperation.DrainCaster, Count: action.Count))
        {
            instruction = Drain.Replace("{count}", amount, StringComparison.Ordinal);
        }
        else if (action.Action == GoldfishOperation.DrawUnlessPaid && action.Choice is "required" or "accept" or "decline"
            && (action.SourcePower ? card.IsCreature && action.Count == 0 : action.Count is > 0 and <= 100)
            && action == new GoldfishRuleAction(GoldfishOperation.DrawUnlessPaid, Count: action.Count)
            { Choice = action.Choice, SourcePower = action.SourcePower })
        {
            string draw = action.Choice == "required" ? RequiredDraw : OptionalDraw;
            string price = action.SourcePower ? SourcePower : "{" + amount + "}";
            instruction = draw.Replace("{cost}", price, StringComparison.Ordinal);
        }
        else
        {
            return false;
        }
        return rule.Line == $"{trigger}, {instruction}";
    }

    internal GoldfishCard BindHexproof(GoldfishCard card, string oracle, int frontCount)
    {
        bool permanent = card.IsPermanent || card.IsLand;
        if (!permanent && !card.IsInstantOrSorcerySpell)
        {
            return card;
        }
        string grant = permanent ? StaticWard : TemporaryWard;
        if (!oracle.Contains(grant, StringComparison.Ordinal)
            || !oracle.Split('\n', StringSplitOptions.TrimEntries).Contains(grant, StringComparer.Ordinal))
        {
            return card;
        }
        var lines = card.Lines.ToArray();
        for (int i = 0; i < frontCount; i++)
        {
            if (lines[i].Text == grant)
            {
                lines[i] = lines[i] with { Status = GoldfishLineStatus.Read };
            }
        }
        return card with
        {
            PlayerHexproof = permanent ? PlayerHexproofDuration.WhileControlled : PlayerHexproofDuration.UntilEndOfTurn,
            Lines = Array.AsReadOnly(lines),
            IsModelled = true,
        };
    }
}
