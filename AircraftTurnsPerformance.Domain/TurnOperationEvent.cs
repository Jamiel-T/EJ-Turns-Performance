namespace AircraftTurnsPerformance.Domain;

public sealed record TurnOperationEvent(
    string EventId,
    string FlightNumber,
    string AirportCode,
    string EventType,
    string State,
    DateTime EventDateTime);
