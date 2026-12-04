using System.Collections.Immutable;
using Microsoft.Extensions.Logging;

namespace AircraftTurnsPerformance.Batch;

public sealed class AircraftTurnProcessor(ILogger<AircraftTurnProcessor> logger)
{
    private const string AircraftArrival = "aircraftArrival";
    private const string AircraftDeparture = "aircraftDeparture";

    /// <summary>Reads turn-operation events and builds complete aircraft turns.</summary>
    /// <remarks>Duplicate events and incomplete turns are logged and excluded; event times are airport-local.</remarks>
    /// <param name="input">A stream containing a JSON array of events.</param>
    /// <param name="cancellationToken">A token for cancelling the input read.</param>
    /// <returns>The complete turns, ordered by arrival, flight number, and airport code.</returns>
    /// <exception cref="InvalidDataException">The event data has missing fields or invalid local timestamps.</exception>
    /// <exception cref="System.Text.Json.JsonException">The input is not valid JSON.</exception>
    public async Task<IReadOnlyList<AircraftTurn>> ProcessAsync(
        Stream input,
        CancellationToken cancellationToken = default)
    {
        var events = await TurnEventReader.ReadAsync(input, cancellationToken);
        var orderedEvents = events.OrderBy(turnEvent => turnEvent.EventDateTime).ToArray();
        var duplicateIds = orderedEvents
            .GroupBy(turnEvent => turnEvent.EventId, StringComparer.Ordinal)
            .Where(duplicates => duplicates.Skip(1).Any())
            .Select(duplicates => duplicates.Key);
        LogDuplicates(duplicateIds.ToList());
        return orderedEvents
            .DistinctBy(turnEvent => turnEvent.EventId, StringComparer.Ordinal)
            .GroupBy(turnEvent => (turnEvent.FlightNumber, turnEvent.AirportCode))
            .SelectMany(g => AircraftTurns(g.Key.FlightNumber, g.Key.AirportCode, g))
            .OrderBy(turn => turn.Arrival)
            .ThenBy(turn => turn.FlightNumber, StringComparer.Ordinal)
            .ThenBy(turn => turn.AirportCode, StringComparer.Ordinal)
            .ToArray();
    }

    private IEnumerable<AircraftTurn> AircraftTurns(string flightNumber, string airportCode, IEnumerable<TurnOperationEvent> events)
    {
        var orderedEvents = events.OrderBy(turnEvent => turnEvent.EventDateTime).ThenBy(BoundaryOrder).ToList();

        while (orderedEvents.Any())
        {
            var arrivalIndex = orderedEvents.FindIndex(e => e.EventType == AircraftArrival);
            if (arrivalIndex < 0)
            {
                LogSkipped(flightNumber, airportCode, orderedEvents, "arrival");
                yield break;
            }

            if (arrivalIndex > 0)
            {
                LogSkipped(flightNumber, airportCode, orderedEvents.Take(arrivalIndex), "arrival");
                orderedEvents = orderedEvents.Skip(arrivalIndex).ToList();
                continue;
            }

            var nextArrivalIndex = orderedEvents.FindIndex(1, e => e.EventType == AircraftArrival);
            var departureIndex = orderedEvents.FindIndex(1, e => e.EventType == AircraftDeparture);

            if (nextArrivalIndex >= 0 && (departureIndex < 0 || nextArrivalIndex < departureIndex))
            {
                LogSkipped(flightNumber, airportCode, orderedEvents.Take(nextArrivalIndex), "departure");
                orderedEvents = orderedEvents.Skip(nextArrivalIndex).ToList();
                continue;
            }

            if (departureIndex < 0)
            {
                LogSkipped(flightNumber, airportCode, orderedEvents, "departure");
                yield break;
            }

            var intermediateOperations = CompletedOperations(orderedEvents.Slice(1, departureIndex - 1));

            yield return new AircraftTurn(flightNumber, airportCode, orderedEvents[0].EventDateTime, orderedEvents[departureIndex].EventDateTime, intermediateOperations);

            orderedEvents = orderedEvents.Skip(departureIndex + 1).ToList();
        }
    }
    private void LogDuplicates(IReadOnlyCollection<string> duplicateIds)
    {
        if (duplicateIds.Count > 0)
        {
            logger.LogWarning(
                "{Count} duplicate turn-operation events ignored: {EventIds}",
                duplicateIds.Count,
                string.Join(", ", duplicateIds));
        }
    }
    private void LogSkipped(string flightNumber, string airportCode, IEnumerable<TurnOperationEvent> skipped, string missing) =>
        logger.LogWarning(
            "Skipped events {EventIds} for flight {FlightNumber} at {AirportCode}: no complete turn, missing {Missing}",
            string.Join(", ", skipped.Select(turnEvent => turnEvent.EventId)),
            flightNumber,
            airportCode,
            missing);

    private static ImmutableArray<AircraftTurnOperation> CompletedOperations(IEnumerable<TurnOperationEvent> events) =>
        events
            .GroupBy(turnEvent => turnEvent.EventType)
            .SelectMany(operation => operation
                .Where(turnEvent => turnEvent.State == "STARTED")
                .Zip(
                    operation.Where(turnEvent => turnEvent.State == "COMPLETED"),
                    (started, completed) => new AircraftTurnOperation(
                        started.EventType,
                        started.EventDateTime,
                        completed.EventDateTime)))
            .OrderBy(operation => operation.StartedAt)
            .ToImmutableArray();

    private static bool IsBoundary(TurnOperationEvent turnEvent, string eventType) =>
        turnEvent.EventType == eventType && turnEvent.State == "COMPLETED";

    // Tie-break for equal timestamps: a departure closes its turn before an arrival opens the next, and other events follow both.
    private static int BoundaryOrder(TurnOperationEvent turnEvent) =>
        IsBoundary(turnEvent, AircraftDeparture) ? 0
        : IsBoundary(turnEvent, AircraftArrival) ? 1
        : 2;
}
