using System.Collections.Immutable;

namespace AircraftTurnsPerformance;

public sealed record AircraftTurn(
    string FlightNumber,
    string AirportCode,
    DateTime Arrival,
    DateTime Departure,
    ImmutableArray<AircraftTurnOperation> Operations);

public sealed record AircraftTurnOperation(
    string EventType,
    DateTime StartedAt,
    DateTime CompletedAt);
