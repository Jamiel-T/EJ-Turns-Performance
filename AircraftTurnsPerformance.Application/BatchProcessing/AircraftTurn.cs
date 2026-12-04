namespace AircraftTurnsPerformance.Batch;

public sealed record AircraftTurn(
    string FlightNumber,
    string AirportCode,
    DateTime? Arrival,
    DateTime? Departure,
    IEnumerable<AircraftTurnOperation> Operations);

public sealed record AircraftTurnOperation(
    string EventType,
    DateTime StartedAt,
    DateTime CompletedAt);
