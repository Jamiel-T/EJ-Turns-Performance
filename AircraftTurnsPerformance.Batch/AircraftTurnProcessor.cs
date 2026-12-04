using System.Collections.Immutable;

namespace AircraftTurnsPerformance.Batch;

public sealed class AircraftTurnProcessor(TextWriter errorOutput)
{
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
        await errorOutput.WriteAsync(string.Concat(duplicateIds.Select(DuplicateMessage)));
        return orderedEvents
            .DistinctBy(turnEvent => turnEvent.EventId, StringComparer.Ordinal)
            .GroupBy(turnEvent => (turnEvent.FlightNumber, turnEvent.AirportCode))
            .SelectMany(g => AircraftTurns(g.Key.FlightNumber, g.Key.AirportCode, g))
            .OrderBy(turn => turn.Arrival ?? turn.Departure)
            .ThenBy(turn => turn.FlightNumber, StringComparer.Ordinal)
            .ThenBy(turn => turn.AirportCode, StringComparer.Ordinal)
            .ToArray();
    }

    private static string DuplicateMessage(string eventId) =>
        $"Error: duplicate turn-operation event {eventId} in input.{Environment.NewLine}";

    private static IEnumerable<AircraftTurn> AircraftTurns(string flightNumber, string airportCode, IEnumerable<TurnOperationEvent> events)
    {

        var orderedEvents = events.OrderBy(turnEvent => turnEvent.EventDateTime).ThenBy(BoundaryOrder).ToList();

        while (orderedEvents.Any())
        {
            var arrivalIndex = orderedEvents.FindIndex(e => e.EventType == "aircraftArrival");
            var departureIndex = orderedEvents.FindIndex(e => e.EventType == "aircraftDeparture");
            var intermediateOperationEvents = orderedEvents.Slice(arrivalIndex + 1, departureIndex - arrivalIndex - 1);
            var intermediateOperations = CompletedOperations(intermediateOperationEvents);

            yield return new AircraftTurn(flightNumber, airportCode, orderedEvents[arrivalIndex].EventDateTime, orderedEvents[departureIndex].EventDateTime, intermediateOperations);

            orderedEvents = orderedEvents.Skip(departureIndex + 1).ToList();
        }
    }


    private static AircraftTurnOperation[] CompletedOperations(IEnumerable<TurnOperationEvent> events) =>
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
            .ToArray();

    private static bool IsBoundary(TurnOperationEvent turnEvent, string eventType) =>
        turnEvent.EventType == eventType && turnEvent.State == "COMPLETED";

    private static int BoundaryOrder(TurnOperationEvent turnEvent) =>
        IsBoundary(turnEvent, "aircraftDeparture") ? 0
        : IsBoundary(turnEvent, "aircraftArrival") ? 1
        : 2;
}
