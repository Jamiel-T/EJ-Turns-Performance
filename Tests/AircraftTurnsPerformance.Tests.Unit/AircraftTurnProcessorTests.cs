using System.Text;
using System.Text.Json;
using AircraftTurnsPerformance.Batch;

namespace AircraftTurnsPerformance.Tests.Unit;

public sealed class AircraftTurnProcessorTests
{
    [Fact]
    public async Task sorts_and_deduplicates_before_building_turns_and_pairing_operations()
    {
        var events = new[]
        {
            Event("departure", "aircraftDeparture", "COMPLETED", "08:40:00"),
            Event("clean-2-end", "aircraftCleaning", "COMPLETED", "08:25:00"),
            Event("arrival", "aircraftArrival", "COMPLETED", "08:30:00"),
            Event("clean-1-end", "aircraftCleaning", "COMPLETED", "08:20:00"),
            Event("arrival", "aircraftArrival", "COMPLETED", "08:00:00"),
            Event("clean-2-start", "aircraftCleaning", "STARTED", "08:11:00"),
            Event("clean-1-start", "aircraftCleaning", "STARTED", "08:10:00")
        };
        using var errors = new StringWriter();

        var turn = Assert.Single(await Process(events, errors));

        Assert.Equal("arrival", turn.EventId);
        Assert.Equal("EZY1", turn.FlightNumber);
        Assert.Equal("MAN", turn.AirportCode);
        Assert.Equal(At("08:00:00"), turn.Arrival);
        Assert.Equal(At("08:40:00"), turn.Departure);
        Assert.Equal(DateTimeKind.Unspecified, turn.Arrival!.Value.Kind);
        Assert.Equal(
            ["arrival", "clean-1-start", "clean-2-start", "clean-1-end", "clean-2-end", "departure"],
            turn.OperationEvents.Select(operation => operation.EventId));
        Assert.Equal(
            [
                new AircraftTurnOperation("aircraftCleaning", At("08:10:00"), At("08:20:00")),
                new AircraftTurnOperation("aircraftCleaning", At("08:11:00"), At("08:25:00"))
            ],
            turn.Operations);
        Assert.Contains("duplicate turn-operation event arrival", errors.ToString());
    }

    [Fact]
    public async Task splits_consecutive_arrivals_and_preserves_incomplete_turns()
    {
        var events = new[]
        {
            Event("no-arrival", "aircraftDeparture", "COMPLETED", "07:00:00"),
            Event("first", "aircraftArrival", "COMPLETED", "08:00:00"),
            Event("before-split", "aircraftCleaning", "STARTED", "08:10:00"),
            Event("second", "aircraftArrival", "COMPLETED", "08:20:00"),
            Event("after-split", "aircraftCleaning", "COMPLETED", "08:25:00"),
            Event("departure", "aircraftDeparture", "COMPLETED", "08:40:00"),
            Event("no-departure", "aircraftArrival", "COMPLETED", "09:00:00")
        };

        var turns = await Process(events);

        Assert.Equal(4, turns.Count);
        Assert.Null(turns[0].Arrival);
        Assert.Equal(At("07:00:00"), turns[0].Departure);
        Assert.Equal((At("08:00:00"), At("08:20:00")), (turns[1].Arrival, turns[1].Departure));
        Assert.Equal((At("08:20:00"), At("08:40:00")), (turns[2].Arrival, turns[2].Departure));
        Assert.Equal(At("09:00:00"), turns[3].Arrival);
        Assert.Null(turns[3].Departure);
        Assert.Equal(["first", "before-split"], turns[1].OperationEvents.Select(turnEvent => turnEvent.EventId));
        Assert.Equal(["second", "after-split", "departure"], turns[2].OperationEvents.Select(turnEvent => turnEvent.EventId));
        Assert.Empty(turns[1].Operations);
        Assert.Empty(turns[2].Operations);
        Assert.Equal(4, turns.Select(turn => turn.EventId).Distinct().Count());
    }

    [Fact]
    public async Task groups_events_by_both_airport_and_flight()
    {
        var events = new[]
        {
            Event("man-arrival", "aircraftArrival", "COMPLETED", "08:00:00"),
            Event("lgw-arrival", "aircraftArrival", "COMPLETED", "08:05:00", airport: "LGW"),
            Event("other-arrival", "aircraftArrival", "COMPLETED", "08:10:00", flight: "EZY2"),
            Event("lgw-departure", "aircraftDeparture", "COMPLETED", "08:20:00", airport: "LGW"),
            Event("man-departure", "aircraftDeparture", "COMPLETED", "08:30:00"),
            Event("other-departure", "aircraftDeparture", "COMPLETED", "08:40:00", flight: "EZY2")
        };

        var turns = await Process(events);

        Assert.Equal(3, turns.Count);
        Assert.Equal(("EZY1", "MAN", At("08:30:00")), (turns[0].FlightNumber, turns[0].AirportCode, turns[0].Departure));
        Assert.Equal(("EZY1", "LGW", At("08:20:00")), (turns[1].FlightNumber, turns[1].AirportCode, turns[1].Departure));
        Assert.Equal(("EZY2", "MAN", At("08:40:00")), (turns[2].FlightNumber, turns[2].AirportCode, turns[2].Departure));
    }

    [Fact]
    public async Task consecutive_arrivals_split_even_without_a_later_departure()
    {
        var turns = await Process(
        [
            Event("second", "aircraftArrival", "COMPLETED", "08:20:00"),
            Event("first", "aircraftArrival", "COMPLETED", "08:00:00")
        ]);

        Assert.Equal(2, turns.Count);
        Assert.Equal((At("08:00:00"), At("08:20:00")), (turns[0].Arrival, turns[0].Departure));
        Assert.Equal(At("08:20:00"), turns[1].Arrival);
        Assert.Null(turns[1].Departure);
    }

    [Fact]
    public async Task assigns_boundary_events_using_half_open_intervals()
    {
        var events = new[]
        {
            Event("start-at-next", "aircraftCleaning", "STARTED", "08:20:00"),
            Event("second", "aircraftArrival", "COMPLETED", "08:20:00"),
            Event("first", "aircraftArrival", "COMPLETED", "08:00:00"),
            Event("same-arrival-time", "aircraftArrival", "COMPLETED", "08:00:00"),
            Event("end-at-departure", "aircraftCleaning", "COMPLETED", "08:40:00"),
            Event("departure", "aircraftDeparture", "COMPLETED", "08:40:00")
        };

        var turns = await Process(events);

        Assert.Equal(2, turns.Count);
        Assert.Equal(["first", "same-arrival-time"], turns[0].OperationEvents.Select(turnEvent => turnEvent.EventId));
        Assert.Equal(["second", "start-at-next", "departure"], turns[1].OperationEvents.Select(turnEvent => turnEvent.EventId));
        Assert.Empty(turns[1].Operations);
    }

    [Fact]
    public async Task a_departure_at_the_next_arrival_closes_the_earlier_turn()
    {
        var events = new[]
        {
            Event("first", "aircraftArrival", "COMPLETED", "08:00:00"),
            Event("second", "aircraftArrival", "COMPLETED", "08:20:00"),
            Event("clean-start", "aircraftCleaning", "STARTED", "08:20:00"),
            Event("first-departure", "aircraftDeparture", "COMPLETED", "08:20:00"),
            Event("clean-end", "aircraftCleaning", "COMPLETED", "08:25:00"),
            Event("second-departure", "aircraftDeparture", "COMPLETED", "08:40:00")
        };

        var turns = await Process(events);

        Assert.Equal(2, turns.Count);
        Assert.Equal(["first", "first-departure"], turns[0].OperationEvents.Select(turnEvent => turnEvent.EventId));
        Assert.Equal(
            ["second", "clean-start", "clean-end", "second-departure"],
            turns[1].OperationEvents.Select(turnEvent => turnEvent.EventId));
        Assert.Equal(
            new AircraftTurnOperation("aircraftCleaning", At("08:20:00"), At("08:25:00")),
            Assert.Single(turns[1].Operations));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""[{"eventId":"evt-1"}]""")]
    [InlineData("""[{"eventId":"evt-1","flightNumber":"EZY1","airportCode":"MAN","eventType":"aircraftArrival","state":"COMPLETED","eventDateTime":"2026-03-29T01:30:00Z"}]""")]
    [InlineData("""[{"eventId":"evt-1","flightNumber":"EZY1","airportCode":"MAN","eventType":"aircraftArrival","state":"COMPLETED","eventDateTime":"2026-03-29T01:30:00+01:00"}]""")]
    public async Task rejects_invalid_input(string json)
    {
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(json));
        using var errors = new StringWriter();

        await Assert.ThrowsAsync<InvalidDataException>(() => new AircraftTurnProcessor(errors).ProcessAsync(input));
    }

    [Fact]
    public async Task returns_no_turns_for_an_empty_batch()
    {
        Assert.Empty(await Process([]));
    }

    private static async Task<IReadOnlyList<AircraftTurn>> Process(
        IEnumerable<TurnOperationEvent> events,
        TextWriter? errors = null)
    {
        var json = JsonSerializer.Serialize(events, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        });
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(json));
        return await new AircraftTurnProcessor(errors ?? TextWriter.Null).ProcessAsync(input);
    }

    private static TurnOperationEvent Event(
        string id,
        string type,
        string state,
        string time,
        string flight = "EZY1",
        string airport = "MAN") =>
        new(id, flight, airport, type, state, At(time));

    private static DateTime At(string time) =>
        DateTime.ParseExact(
            $"2026-03-29T{time}",
            "yyyy-MM-dd'T'HH:mm:ss",
            System.Globalization.CultureInfo.InvariantCulture);
}
