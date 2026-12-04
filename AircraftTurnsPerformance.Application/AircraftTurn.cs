namespace AircraftTurnsPerformance;

public sealed class AircraftTurn
{
    public string EventId { get; init; } = string.Empty;

    public string FlightNumber { get; init; } = string.Empty;

    public string AirportCode { get; init; } = string.Empty;

    public DateTime? From { get; init; }

    public DateTime? To { get; init; }

    public List<AircraftTurnOperation>? Operations { get; init; } = [];

}

public sealed class AircraftTurnOperation
{
    public string? EventId { get; init; }

    public string? EventType { get; init; }

    public string? StartedAt { get; init; }

    public string? CompletedAt { get; init; }
}
