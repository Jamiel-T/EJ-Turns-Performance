namespace AircraftTurnsPerformance.Domain;

public class AirportsPerformance(
    AirportTurns airportTurns,
    IAirports airports)
{
    /// <summary>Calculates performance for configured airports with turns in the inclusive local-date range.</summary>
    /// <param name="fromDate">The first airport-local date to include.</param>
    /// <param name="toDate">The last airport-local date to include.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>Performance summaries for airports with at least one turn.</returns>
    /// <exception cref="InvalidDataException">An airport returned by the airport list cannot be found by code.</exception>
    public async Task<IReadOnlyList<AirportPerformanceSummary>> ForDates(
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken cancellationToken)
    {
        var allAirports = await airports.All(cancellationToken);
        var turns = airportTurns;

        return await allAirports.ToAsyncEnumerable()
            .Select((airport, token) => AirportPerformance(turns, airport, fromDate, toDate, token))
            .Where(airport => airport.TurnCount > 0)
            .ToArrayAsync(cancellationToken);
    }

    private static async ValueTask<AirportPerformanceSummary> AirportPerformance(
        AirportTurns airportTurns,
        Airport airport,
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken cancellationToken)
    {
        return await airportTurns.Performance(airport.Code, fromDate, toDate, cancellationToken)
            ?? throw new InvalidDataException(
                $"Airport with code '{airport.Code}' not found.");
    }
}
