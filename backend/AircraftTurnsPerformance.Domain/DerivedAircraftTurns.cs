using System.Collections.Immutable;
using Microsoft.Extensions.Logging;

namespace AircraftTurnsPerformance.Domain;

/// <summary>Builds aircraft turns from turn-operation events.</summary>
/// <param name="operationEvents">The turn-operation events to process.</param>
/// <param name="logger">The logger used for processing warnings.</param>
public sealed class DerivedAircraftTurns(IEnumerable<TurnOperationEvent> operationEvents, ILogger<DerivedAircraftTurns> logger)
{
    private const string AircraftArrival = "aircraftArrival";
    private const string AircraftDeparture = "aircraftDeparture";

    /// <summary>Builds complete aircraft turns from turn-operation events.</summary>
    /// <remarks>Duplicate events and incomplete turns are logged and excluded; event times are airport-local.</remarks>
    /// <returns>The complete turns.</returns>
    public IReadOnlyList<AircraftTurn> All()
    {
        var orderedEvents = operationEvents.OrderBy(turnEvent => turnEvent.EventDateTime).ToArray();

        var uniqueOrderedEvents = Deduplicated(orderedEvents);

        return uniqueOrderedEvents
            .GroupBy(turnEvent => (turnEvent.FlightNumber, turnEvent.AirportCode))
            .SelectMany(g => AircraftTurns(g.Key.FlightNumber, g.Key.AirportCode, g))
            .ToArray();
    }

    private IEnumerable<TurnOperationEvent> Deduplicated(TurnOperationEvent[] orderedEvents)
    {
        var duplicateIds = orderedEvents
            .GroupBy(turnEvent => turnEvent.EventId, StringComparer.Ordinal)
            .Where(duplicates => duplicates.Skip(1).Any())
            .Select(duplicates => duplicates.Key);

        LogDuplicates(duplicateIds.ToList());

        var uniqueOrderedEvents = orderedEvents
            .DistinctBy(turnEvent => turnEvent.EventId, StringComparer.Ordinal);

        return uniqueOrderedEvents;
    }

    private IEnumerable<AircraftTurn> AircraftTurns(string flightNumber, string airportCode, IEnumerable<TurnOperationEvent> events)
    {
        var orderedEvents = events.OrderBy(turnEvent => turnEvent.EventDateTime).ThenBy(BoundaryOrder).ToList();

        while (orderedEvents.Any())
        {
            var arrivalEventIndex = orderedEvents.FindIndex(e => e.EventType == AircraftArrival);
            var noArrivalEvent = arrivalEventIndex < 0;
            if (noArrivalEvent)
            {
                LogSkipped(flightNumber, airportCode, orderedEvents, "arrival");
                yield break;
            }

            var firstEventIsntArrival = arrivalEventIndex > 0;
            if (firstEventIsntArrival)
            {
                var eventsBeforeFirstArrival = orderedEvents.Take(arrivalEventIndex);
                LogSkipped(flightNumber, airportCode, eventsBeforeFirstArrival, "arrival");

                orderedEvents = orderedEvents.Skip(arrivalEventIndex).ToList();
                continue;
            }

            var nextArrivalIndex = orderedEvents.FindIndex(1, e => e.EventType == AircraftArrival);
            var departureIndex = orderedEvents.FindIndex(1, e => e.EventType == AircraftDeparture);

            var noDeparture = departureIndex < 0;
            var noDepartureAfterArrival = nextArrivalIndex >= 0 && (noDeparture || nextArrivalIndex < departureIndex);
            if (noDepartureAfterArrival)
            {
                LogSkipped(flightNumber, airportCode, orderedEvents.Take(nextArrivalIndex), "departure");
                orderedEvents = orderedEvents.Skip(nextArrivalIndex).ToList();
                continue;
            }

            if (noDeparture)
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
