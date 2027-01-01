using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Models the crew, equipment and Spacecraft actions not shared with generic Station rules.</summary>
internal sealed partial class GoldfishPlayer
{
    private const string Resupply = "Federation Resupply";
    private static readonly Cost OneManaForCrew = new() { Generic = 1 };
    private static readonly Cost BeamMeUp = new() { Generic = 3, Symbols = [new Symbol(ManaColor.White)] };

    private int _lastTubeTurn = -1;

    /// <summary>Describes the additional supported mechanics, without marking other abilities as read.</summary>
    internal static string? SpockModel(string name) => name switch
    {
        "Antagonist Incorporator" => "Pays one for a Borg when an artifact creature deals combat damage.",
        Resupply => "Can pay the graveyard cost and return a creature to reuse the tutor.",
        "Jefferies Tube" => "Can spend three mana and tap to make an attacker unblockable.",
        "Zefram Cochrane, Warp Pioneer" => "Casts an affordable artifact from the library once per turn.",
        _ => null,
    };

    /// <summary>Chooses legal actions in a main phase with payment and tap checks.</summary>
    internal void ActivateSpock()
    {
        if (!Board.Exists(static p => p.Card.Name is "Jefferies Tube" or "Zefram Cochrane, Warp Pioneer")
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
                        && MayCast(top, fromTop: true) && Mana.Pay(CostToPay(top, out int tax), tax))
                    {
                        source.LastHistoricPlayTurn = Driver.Turn;
                        Cast(top, fromTop: true);
                    }
                    break;
            }
        }

        if (!Driver.Finished && Graveyard.Count > 0)
        {
            int resupply = Graveyard.FirstOrDefault(id => Card(id).Name == Resupply, -1);
            if (resupply >= 0 && MayCast(resupply)
                && Board.Find(static p => p.Creature && p.Id >= 0 && !p.Land) is { } target
                && Mana.Pay(BeamMeUp) && TakeFromGraveyard(resupply))
            {
                ReturnToHand(target);
                Cast(resupply);
                TakeFromGraveyard(resupply);
            }
        }
    }

    /// <summary>Pays for optional Borg tokens after artifact combat damage.</summary>
    internal void CombatSpock(Permanent attacker, int damage)
    {
        if (damage <= 0)
        {
            return;
        }

        if (!Driver.Finished && attacker.Artifact && Board.Exists(static p => p.Card.Name == "Antagonist Incorporator")
            && Mana.Pay(OneManaForCrew))
        {
            var borg = new GoldfishCard
            {
                Name = "Borg",
                IsCreature = true,
                IsPermanent = true,
                Types = CardType.Creature | CardType.Artifact,
                Power = 1,
                Toughness = 1,
            };
            var token = new Permanent(borg, -1, Driver.Turn, false, false, 1, Driver.OwnTurns);
            var additions = CreatureBatchAdditions();
            Board.Add(token);
            CreatureTokenEntered(token, additions);
        }
    }
}
