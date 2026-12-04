namespace AircraftTurnsPerformance.Batch;

public sealed record AircraftTurn(
    string EventId,
    string FlightNumber,
    string AirportCode,
    DateTime? From,
    DateTime? To,
    IReadOnlyList<TurnOperationEvent> OperationEvents,
    IReadOnlyList<AircraftTurnOperation> Operations);

public sealed record AircraftTurnOperation(
    string EventId,
    string EventType,
    DateTime StartedAt,
    DateTime CompletedAt);
