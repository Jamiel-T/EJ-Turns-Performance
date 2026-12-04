namespace AircraftTurnsPerformance.Domain;

public interface IAirports
{
    /// <summary>Returns the configured airports and their turn-time SLA targets.</summary>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The configured airports.</returns>
    Task<Airport[]> All(CancellationToken cancellationToken);

    /// <summary>Finds an airport by its code.</summary>
    /// <param name="airportCode">The airport code to match.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The matching airport, or <see langword="null"/> if none exists.</returns>
    Task<Airport?> Airport(string airportCode, CancellationToken cancellationToken);
}

public interface IAirport
{
    string Code { get; }
    int Sla { get; }
}

public sealed record Airport(string Code, int Sla) : IAirport;
