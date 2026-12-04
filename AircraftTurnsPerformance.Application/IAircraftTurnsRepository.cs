namespace AircraftTurnsPerformance;

public interface IAircraftTurnsRepository
{
    Task<IReadOnlyList<AircraftTurn>> CompletedTurns(
        string airportCode,
        DateTime startTimeFrom,
        DateTime startTimeTo,
        CancellationToken cancellationToken);
}