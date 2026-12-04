using System.Text.Json;
using AircraftTurnsPerformance.Domain;

namespace AircraftTurnsPerformance.Services;

public sealed class FileAirports : IAirports
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    /// <inheritdoc />
    public async Task<Airport?> Airport(string airportCode, CancellationToken cancellationToken)
    {
        var airports = await All(cancellationToken);
        return airports.FirstOrDefault(airport => airport.Code == airportCode);
    }

    /// <inheritdoc />
    public async Task<Airport[]> All(CancellationToken cancellationToken)
    {
        using var fileContents = FileContents();
        var airportSlas = await JsonSerializer.DeserializeAsync<AirportSla[]>(
            fileContents,
            SerializerOptions,
            cancellationToken: cancellationToken);

        return (airportSlas
            ?? throw new InvalidDataException("airport-slas.json must contain a JSON array of airport SLAs."))
            .Select(AirportFromSla)
            .ToArray();
    }

    private static Airport AirportFromSla(AirportSla sla) => new(sla.AirportCode, sla.TargetTurnMinutes);

    private static FileStream FileContents()
    {
        var slaFilePath = Path.Combine(AppContext.BaseDirectory, "airport-slas.json");
        var slaFile = File.OpenRead(slaFilePath);
        return slaFile;
    }

    private sealed record AirportSla(string AirportCode, int TargetTurnMinutes);
}
