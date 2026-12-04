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
            .SelectMany(AircraftTurns)
            .OrderBy(turn => turn.From ?? turn.To)
            .ThenBy(turn => turn.FlightNumber, StringComparer.Ordinal)
            .ThenBy(turn => turn.AirportCode, StringComparer.Ordinal)
            .ToArray();
    }

    private static string DuplicateMessage(string eventId) =>
        $"Error: duplicate turn-operation event {eventId} in input.{Environment.NewLine}";

    private static IReadOnlyList<AircraftTurn> AircraftTurns(
        IGrouping<(string FlightNumber, string AirportCode), TurnOperationEvent> events) =>
        events
            .OrderBy(turnEvent => turnEvent.EventDateTime)
            .ThenBy(BoundaryOrder)
            .Aggregate(TurnState.Empty, (state, turnEvent) => state.Apply(turnEvent))
            .Finished()
            .Turns;

    private sealed record TurnState(
        TurnOperationEvent? Arrival,
        ImmutableList<TurnOperationEvent> Events,
        ImmutableList<AircraftTurn> Turns)
    {
        public static TurnState Empty { get; } = new(null, [], []);

        public TurnState Apply(TurnOperationEvent turnEvent)
        {
            if (IsBoundary(turnEvent, "aircraftArrival"))
            {
                return Arrival?.EventDateTime == turnEvent.EventDateTime
                    ? With(turnEvent)
                    : Closed(turnEvent.EventDateTime).Started(turnEvent);
            }

            if (IsBoundary(turnEvent, "aircraftDeparture"))
            {
                return With(turnEvent).Closed(turnEvent.EventDateTime) with { Arrival = null, Events = [] };
            }

            return Arrival is null ? this : With(turnEvent);
        }

        public TurnState Finished() => Arrival is null ? this : Closed(null);

        private TurnState With(TurnOperationEvent turnEvent) => this with { Events = Events.Add(turnEvent) };

        private TurnState Started(TurnOperationEvent arrival) =>
            this with { Arrival = arrival, Events = [arrival] };

        private TurnState Closed(DateTime? to) =>
            Arrival is null && Events.IsEmpty
                ? this
                : this with { Turns = Turns.Add(Turn(Arrival, to, Events)) };
    }
    private static AircraftTurn Turn(
        TurnOperationEvent? arrival,
        DateTime? to,
        IReadOnlyList<TurnOperationEvent> events)
    {
        var identity = arrival ?? events[^1];
        return new AircraftTurn(
            identity.EventId,
            identity.FlightNumber,
            identity.AirportCode,
            arrival?.EventDateTime,
            to,
            events.ToArray(),
            CompletedOperations(events));
    }

    private static IReadOnlyList<AircraftTurnOperation> CompletedOperations(
        IReadOnlyList<TurnOperationEvent> events) =>
        events
            .Where(turnEvent => turnEvent.EventType is not ("aircraftArrival" or "aircraftDeparture"))
            .Aggregate(PairingState.Empty, (state, turnEvent) => state.Apply(turnEvent))
            .Operations;

    private sealed record PairingState(
        ImmutableDictionary<string, ImmutableQueue<TurnOperationEvent>> Started,
        ImmutableList<AircraftTurnOperation> Operations)
    {
        public static PairingState Empty { get; } =
            new(ImmutableDictionary.Create<string, ImmutableQueue<TurnOperationEvent>>(StringComparer.Ordinal), []);

        public PairingState Apply(TurnOperationEvent turnEvent) =>
            turnEvent.State switch
            {
                "STARTED" => this with
                {
                    Started = Started.SetItem(turnEvent.EventType, Pending(turnEvent.EventType).Enqueue(turnEvent))
                },
                "COMPLETED" when !Pending(turnEvent.EventType).IsEmpty => Completed(turnEvent),
                _ => this
            };

        private PairingState Completed(TurnOperationEvent turnEvent)
        {
            var remaining = Pending(turnEvent.EventType).Dequeue(out var start);
            return new PairingState(
                Started.SetItem(turnEvent.EventType, remaining),
                Operations.Add(new AircraftTurnOperation(
                    turnEvent.EventId,
                    turnEvent.EventType,
                    start.EventDateTime,
                    turnEvent.EventDateTime)));
        }

        private ImmutableQueue<TurnOperationEvent> Pending(string eventType) =>
            Started.GetValueOrDefault(eventType, ImmutableQueue<TurnOperationEvent>.Empty);
    }
    private static bool IsBoundary(TurnOperationEvent turnEvent, string eventType) =>
        turnEvent.EventType == eventType && turnEvent.State == "COMPLETED";

    private static int BoundaryOrder(TurnOperationEvent turnEvent) =>
        IsBoundary(turnEvent, "aircraftDeparture") ? 0
        : IsBoundary(turnEvent, "aircraftArrival") ? 1
        : 2;
}
