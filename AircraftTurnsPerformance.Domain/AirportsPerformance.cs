namespace AircraftTurnsPerformance.Domain;

public class AirportsPerformance(
    AirportTurns airportTurns,
    IAirports airports)
{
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
