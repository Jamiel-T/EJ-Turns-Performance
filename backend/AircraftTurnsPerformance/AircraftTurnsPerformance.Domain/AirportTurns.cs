namespace AircraftTurnsPerformance.Domain;

public sealed class AirportTurns
{
    private readonly IReadOnlyList<AircraftTurn> _aircraftTurns;
    private readonly IAirports _airports;

    public AirportTurns(IReadOnlyList<AircraftTurn> aircraftTurns, IAirports airports)
    {
        _aircraftTurns = aircraftTurns;
        _airports = airports;
    }

    /// <summary>Calculates turn and SLA performance for an airport over an inclusive local-date range.</summary>
    /// <param name="airportCode">The airport code to match.</param>
    /// <param name="fromDate">The first airport-local date to include.</param>
    /// <param name="toDate">The last airport-local date to include.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The performance summary, or <see langword="null"/> if the airport is not configured.</returns>
    public async Task<AirportPerformanceSummary?> Performance(
        string airportCode,
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken cancellationToken)
    {
        var airport = await _airports.Airport(airportCode, cancellationToken);
        if (airport is null)
        {
            return null;
        }

        cancellationToken.ThrowIfCancellationRequested();
        var startTimeFrom = StartOfDay(fromDate);
        var startTimeTo = EndOfDay(toDate);
        var turns = _aircraftTurns
            .Where(turn => turn.AirportCode == airportCode)
            .Where(turn => turn.Arrival >= startTimeFrom && turn.Arrival <= startTimeTo)
            .ToArray();

        return Performance(airportCode, fromDate, toDate, turns, airport.Sla);
    }

    private static DateTime StartOfDay(DateOnly date) => date.ToDateTime(TimeOnly.MinValue);

    private static DateTime EndOfDay(DateOnly date) => date.ToDateTime(TimeOnly.MaxValue);


    private static AirportPerformanceSummary Performance(
        string airportCode,
        DateOnly fromDate,
        DateOnly toDate,
        IReadOnlyList<AircraftTurn> turns,
        int targetTurnMinutes)
    {
        var turnPerformance = new TurnPerformance(turns, targetTurnMinutes).Value();

        var turnsMeetingSla = TurnsMeetingSla(turnPerformance);

        var dailyPerformance = new DailyPerformance(turns, targetTurnMinutes).Value();

        return new AirportPerformanceSummary(
            airportCode,
            fromDate,
            toDate,
            turns.Count,
            AverageTurnTime(turnPerformance),
            turnsMeetingSla,
            turns.Count - turnsMeetingSla,
            turns.Count == 0 ? 0 : turnsMeetingSla / (double)turns.Count * 100,
            dailyPerformance,
            turnPerformance);
    }

    private static double? AverageTurnTime(AirportTurnPerformance[] turnPerformance)
    {
        return turnPerformance.Length == 0
            ? null
            : turnPerformance.Average(turn => turn.TotalTurnMinutes);
    }

    private static int TurnsMeetingSla(AirportTurnPerformance[] turnPerformance)
    {
        return turnPerformance.Count(turn => turn.MetSla);
    }
}

public sealed record AirportDailyPerformance(
    DateOnly Date,
    int TurnCount,
    double? AverageTurnMinutes,
    double SlaCompliancePercentage) : IAirportDailyPerformance;

public sealed record AirportPerformanceSummary(
    string AirportCode,
    DateOnly From,
    DateOnly To,
    long TurnCount,
    double? AverageTurnMinutes,
    int TurnsMeetingSla,
    int TurnsMissingSla,
    double SlaCompliancePercentage,
    IReadOnlyList<IAirportDailyPerformance> DailyPerformance,
    IReadOnlyList<IAirportTurnPerformance> Turns) : IAirportPerformanceSummary;

public sealed record AirportTurnPerformance(
    string FlightNumber,
    DateTime ArrivalDateTime,
    DateTime DepartureDateTime,
    double TotalTurnMinutes,
    int SlaTargetMinutes,
    bool MetSla,
    IReadOnlyList<IAirportOperationPerformance> Operations) : IAirportTurnPerformance;

public sealed record AirportOperationPerformance(
    string EventType,
    DateTime StartedAt,
    DateTime CompletedAt,
    double DurationMinutes) : IAirportOperationPerformance;
