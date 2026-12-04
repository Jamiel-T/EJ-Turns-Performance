using AircraftTurnsPerformance.Batch;

namespace AircraftTurnsPerformance.Services;

public sealed class BatchAircraftTurns(IReadOnlyList<AircraftTurn> turns) : IAircraftTurnsRepository
{
    /// <summary>Loads and processes the configured events file into an in-memory repository.</summary>
    /// <param name="configuration">Configuration containing the optional TurnEventsPath setting.</param>
    /// <param name="logger">The logger used for processing warnings.</param>
    /// <param name="cancellationToken">A token for cancelling the input read.</param>
    /// <returns>A repository containing the processed complete turns.</returns>
    public static async Task<BatchAircraftTurns> Load(IConfiguration configuration, ILogger<AircraftTurnProcessor> logger, CancellationToken cancellationToken)
    {
        var path = configuration["TurnEventsPath"] ?? Path.Combine(AppContext.BaseDirectory, "turn-events.json");
        await using var input = File.OpenRead(path);
        var events = await TurnEventReader.ReadAsync(input, cancellationToken);
        var processed = new AircraftTurnProcessor(logger).Process(events);

        return new BatchAircraftTurns(processed);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<AircraftTurn>> CompletedTurns(
        string airportCode,
        DateTime startTimeFrom,
        DateTime startTimeTo,
        CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<AircraftTurn>>(turns
            .Where(turn => turn.AirportCode == airportCode)
            .Where(turn => turn.Arrival >= startTimeFrom && turn.Arrival <= startTimeTo)
            .ToArray());
}
