namespace AircraftTurnsPerformance;

public interface IAircraftTurnsRepository
{
    /// <summary>Returns completed turns for an airport whose arrival falls within the inclusive time range.</summary>
    /// <param name="airportCode">The airport code to match.</param>
    /// <param name="startTimeFrom">The inclusive lower bound in airport-local time.</param>
    /// <param name="startTimeTo">The inclusive upper bound in airport-local time.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The matching turns.</returns>
    Task<IReadOnlyList<AircraftTurn>> CompletedTurns(
        string airportCode,
        DateTime startTimeFrom,
        DateTime startTimeTo,
        CancellationToken cancellationToken);
}