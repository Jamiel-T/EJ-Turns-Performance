namespace AircraftTurnsPerformance.Domain;

public interface IAirportPerformance
{
    string AirportCode { get; }
    long TurnCount { get; }
    double? AverageTurnMinutes { get; }
    int TurnsMeetingSla { get; }
    int TurnsMissingSla { get; }
    double SlaCompliancePercentage { get; }
    IReadOnlyList<IAirportDailyPerformance> DailyPerformance { get; }
}

public interface IAirportPerformanceSummary : IAirportPerformance
{
    DateOnly From { get; }
    DateOnly To { get; }
    IReadOnlyList<IAirportTurnPerformance> Turns { get; }
}

public interface IAirportDailyPerformance
{
    DateOnly Date { get; }
    int TurnCount { get; }
    double? AverageTurnMinutes { get; }
    double SlaCompliancePercentage { get; }
}

public interface IAirportTurnPerformance
{
    string FlightNumber { get; }
    string ArrivalDateTime { get; }
    string DepartureDateTime { get; }
    double TotalTurnMinutes { get; }
    int SlaTargetMinutes { get; }
    bool MetSla { get; }
    IReadOnlyList<IAirportOperationPerformance> Operations { get; }
}

public interface IAirportOperationPerformance
{
    string EventType { get; }
    string StartedAt { get; }
    string CompletedAt { get; }
    double DurationMinutes { get; }
}
