namespace AircraftTurnsPerformance.Domain;

public interface IAirports
{
    Task<Airport[]> All(CancellationToken cancellationToken);
    Task<Airport?> Airport(string airportCode, CancellationToken cancellationToken);
}

public interface IAirport
{
    string Code { get; }
    int Sla { get; }
}

public sealed record Airport(string Code, int Sla) : IAirport;
