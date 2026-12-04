using System.Globalization;
using AircraftTurnsPerformance.Batch;

namespace AircraftTurnsPerformance.Services;

public sealed class BatchAircraftTurns(IReadOnlyList<AircraftTurn> turns) : IAircraftTurnsRepository
{
    private const string DateTimeFormat = "yyyy-MM-dd'T'HH:mm:ss";

    public static async Task<BatchAircraftTurns> Load(IConfiguration configuration, ILogger<AircraftTurnProcessor> logger, CancellationToken cancellationToken)
    {
        var path = configuration["TurnEventsPath"] ?? Path.Combine(AppContext.BaseDirectory, "turn-events.json");
        await using var input = File.OpenRead(path);
        var processed = await new AircraftTurnProcessor(logger).ProcessAsync(input, cancellationToken);

        return new BatchAircraftTurns(processed
            .Where(turn => turn.Arrival is not null && turn.Departure is not null)
            .Select(CompletedTurn)
            .ToArray());
    }

    public Task<IReadOnlyList<AircraftTurn>> CompletedTurns(
        string airportCode,
        DateTime startTimeFrom,
        DateTime startTimeTo,
        CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<AircraftTurn>>(turns
            .Where(turn => turn.AirportCode == airportCode)
            .Where(turn => turn.From >= startTimeFrom && turn.From <= startTimeTo)
            .ToArray());

    private static AircraftTurn CompletedTurn(Batch.AircraftTurn turn) =>
        new()
        {
            EventId = $"{turn.FlightNumber}-{turn.AirportCode}-{Text(turn.Arrival!.Value)}",
            FlightNumber = turn.FlightNumber,
            AirportCode = turn.AirportCode,
            From = turn.Arrival,
            To = turn.Departure,
            Operations = turn.Operations.Select(Operation).ToList()
        };

    private static AircraftTurnOperation Operation(Batch.AircraftTurnOperation operation) =>
        new()
        {
            EventType = operation.EventType,
            StartedAt = Text(operation.StartedAt),
            CompletedAt = Text(operation.CompletedAt)
        };

    private static string Text(DateTime dateTime) => dateTime.ToString(DateTimeFormat, CultureInfo.InvariantCulture);
}
