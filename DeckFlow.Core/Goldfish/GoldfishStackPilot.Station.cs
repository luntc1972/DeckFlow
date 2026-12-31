namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishStackPilot
{
    internal sealed record StationActivation(GoldfishPlayer.Permanent Ship, GoldfishPlayer.Permanent Crew)
    {
        internal int? LastRawCharge { get; set; }
    }

    // Station is sorcery-speed, so there can be only one pending activation in this pilot.
    private StationActivation? _pendingStation;

    /// <summary>Activates station as the active player’s main-phase action on an empty stack.</summary>
    internal bool Station(TableGame.Seat controller, GoldfishPlayer.Permanent ship, GoldfishPlayer.Permanent crew)
    {
        var player = controller.Player;
        if (controller.Game != _game || controller.Position != _active || controller.Loss is not null
            || !controller.MainPhase || _game.Finished || _advancing || _stack.Stopped || _stack.Depth != 0
            || ship.Removed || ship.Card.Station is null || !player.Board.Contains(ship)
            || crew.Removed || !player.Board.Contains(crew) || !GoldfishStation.CanTapForStation(ship, crew))
        {
            return false;
        }

        var activation = new StationActivation(ship, crew);
        try
        {
            return AdvanceRoot(() =>
            {
                var item = new Item(ship.Id, Source: ship, Station: activation);
                int id = _stack.Commit(controller.Position, item);
                if (id != 0)
                {
                    _pendingStation = activation;
                    player.Tap(crew);
                    if (RecordTrace)
                    {
                        _trace.Add($"Station {id} parent=0 seat={controller.Position} ship={ship.Id} crew={crew.Id}");
                    }
                }
                return id;
            });
        }
        finally
        {
            _pendingStation = null;
        }
    }

    /// <summary>Remember power before a zone change removes the crew’s continuous bonuses.</summary>
    internal void BeforeStationCrewLeaves(GoldfishPlayer player, GoldfishPlayer.Permanent permanent)
    {
        if (_pendingStation is { LastRawCharge: null } activation && activation.Crew == permanent)
        {
            activation.LastRawCharge = GoldfishStation.RawCharge(permanent, GoldfishEffects.Power(player, permanent));
        }
    }

    private StackOutcome ResolveStation(TableGame.Seat seat, StationActivation activation)
    {
        var player = seat.Player;
        if (!activation.Ship.Removed && player.Board.Contains(activation.Ship))
        {
            var crew = activation.Crew;
            int rawCharge = activation.LastRawCharge ?? GoldfishStation.RawCharge(crew, GoldfishEffects.Power(player, crew));
            player.AddCharge(activation.Ship, rawCharge);
        }
        return StackOutcome.Resolved;
    }
}
