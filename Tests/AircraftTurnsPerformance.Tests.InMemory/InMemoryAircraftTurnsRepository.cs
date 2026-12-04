namespace AircraftTurnsPerformance.Tests.InMemory;

public sealed class InMemoryAircraftTurnsRepository : IAircraftTurnsRepository
{
    private readonly List<AircraftTurn> _aircraftTurns = [];
    private readonly object _sync = new();

    public void Add(IEnumerable<AircraftTurn> turns)
    {
        lock (_sync)
        {
            _aircraftTurns.AddRange(turns);
        }
    }

    public Task<IReadOnlyList<AircraftTurn>> CompletedTurns(
        string airportCode,
        DateTime startTimeFrom,
        DateTime startTimeTo,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_sync)
        {
            IReadOnlyList<AircraftTurn> turns = _aircraftTurns
                .Where(turn =>
                    turn.AirportCode == airportCode
                    && turn.From is { } startTime
                    && startTime >= startTimeFrom
                    && startTime <= startTimeTo
                    && turn.To.HasValue)
                .ToArray();

            return Task.FromResult(turns);
        }
    }
}