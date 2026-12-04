using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using AircraftTurnsPerformance.Batch;

namespace AircraftTurnsPerformance.Tests.Unit;

using AircraftTurn = AircraftTurnsPerformance.Batch.AircraftTurn;
using AircraftTurnOperation = AircraftTurnsPerformance.Batch.AircraftTurnOperation;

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
        var logger = new CapturingLogger();

        var turn = Assert.Single(await Process(events, logger));

        Assert.Equal("EZY1", turn.FlightNumber);
        Assert.Equal("MAN", turn.AirportCode);
        Assert.Equal(At("08:00:00"), turn.Arrival);
        Assert.Equal(At("08:40:00"), turn.Departure);
        Assert.Equal(DateTimeKind.Unspecified, turn.Arrival!.Value.Kind);
        Assert.Equal(
            [
                new AircraftTurnOperation("aircraftCleaning", At("08:10:00"), At("08:20:00")),
                new AircraftTurnOperation("aircraftCleaning", At("08:11:00"), At("08:25:00"))
            ],
            turn.Operations);
        var message = Assert.Single(logger.Messages);
        Assert.Equal("1 duplicate turn-operation events ignored: arrival", message);
    }

    [Fact]
    public async Task builds_consecutive_turns_for_the_same_flight_in_order()
    {
        var events = new[]
        {
            Event("second-departure", "aircraftDeparture", "COMPLETED", "10:40:00"),
            Event("second-arrival", "aircraftArrival", "COMPLETED", "10:00:00"),
            Event("first-departure", "aircraftDeparture", "COMPLETED", "08:40:00"),
            Event("first-arrival", "aircraftArrival", "COMPLETED", "08:00:00")
        };

        var turns = await Process(events);

        Assert.Equal(2, turns.Count);
        Assert.Equal((At("08:00:00"), At("08:40:00")), (turns[0].Arrival, turns[0].Departure));
        Assert.Equal((At("10:00:00"), At("10:40:00")), (turns[1].Arrival, turns[1].Departure));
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
    [Theory]
    [InlineData("{}")]
    [InlineData("""[{"eventId":"evt-1"}]""")]
    [InlineData("""[{"eventId":"evt-1","flightNumber":"EZY1","airportCode":"MAN","eventType":"aircraftArrival","state":"COMPLETED","eventDateTime":"2026-03-29T01:30:00Z"}]""")]
    [InlineData("""[{"eventId":"evt-1","flightNumber":"EZY1","airportCode":"MAN","eventType":"aircraftArrival","state":"COMPLETED","eventDateTime":"2026-03-29T01:30:00+01:00"}]""")]
    public async Task rejects_invalid_input(string json)
    {
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(json));

        await Assert.ThrowsAsync<InvalidDataException>(() => new AircraftTurnProcessor(new CapturingLogger()).ProcessAsync(input));
    }

    [Fact]
    public async Task skips_and_logs_events_without_an_arrival()
    {
        var logger = new CapturingLogger();

        var turns = await Process(
        [
            Event("departure", "aircraftDeparture", "COMPLETED", "08:40:00"),
            Event("other-arrival", "aircraftArrival", "COMPLETED", "08:00:00", flight: "EZY2"),
            Event("other-departure", "aircraftDeparture", "COMPLETED", "08:30:00", flight: "EZY2")
        ], logger);

        Assert.Equal("EZY2", Assert.Single(turns).FlightNumber);
        AssertSkipped(logger, "departure", "EZY1", "arrival");
    }

    [Fact]
    public async Task skips_and_logs_an_arrival_without_a_departure()
    {
        var logger = new CapturingLogger();

        var turns = await Process(
        [
            Event("first-arrival", "aircraftArrival", "COMPLETED", "08:00:00"),
            Event("first-departure", "aircraftDeparture", "COMPLETED", "08:40:00"),
            Event("second-arrival", "aircraftArrival", "COMPLETED", "10:00:00")
        ], logger);

        Assert.Equal(At("08:00:00"), Assert.Single(turns).Arrival);
        AssertSkipped(logger, "second-arrival", "EZY1", "departure");
    }

    [Fact]
    public async Task logs_an_incomplete_turn_and_restarts_at_the_next_arrival()
    {
        var logger = new CapturingLogger();

        var turns = await Process(
        [
            Event("first-arrival", "aircraftArrival", "COMPLETED", "08:00:00"),
            Event("second-arrival", "aircraftArrival", "COMPLETED", "10:00:00"),
            Event("second-departure", "aircraftDeparture", "COMPLETED", "10:40:00")
        ], logger);

        var turn = Assert.Single(turns);
        Assert.Equal(At("10:00:00"), turn.Arrival);
        Assert.Equal(At("10:40:00"), turn.Departure);
        AssertSkipped(logger, "first-arrival", "EZY1", "departure");
    }

    [Fact]
    public async Task logs_a_departure_that_precedes_the_first_arrival()
    {
        var logger = new CapturingLogger();

        var turns = await Process(
        [
            Event("orphan-departure", "aircraftDeparture", "COMPLETED", "07:00:00"),
            Event("arrival", "aircraftArrival", "COMPLETED", "08:00:00"),
            Event("departure", "aircraftDeparture", "COMPLETED", "08:40:00")
        ], logger);

        Assert.Equal(At("08:00:00"), Assert.Single(turns).Arrival);
        AssertSkipped(logger, "orphan-departure", "EZY1", "arrival");
    }

    [Fact]
    public async Task returns_no_turns_for_an_empty_batch()
    {
        Assert.Empty(await Process([]));
    }

    private static void AssertSkipped(CapturingLogger logger, string eventIds, string flight, string missing)
    {
        var message = Assert.Single(logger.Messages);
        Assert.Contains(eventIds, message);
        Assert.Contains(flight, message);
        Assert.EndsWith($"missing {missing}", message);
    }

    private static async Task<IReadOnlyList<AircraftTurn>> Process(
        IEnumerable<TurnOperationEvent> events,
        CapturingLogger? logger = null)
    {
        var json = JsonSerializer.Serialize(events, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        });
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(json));
        return await new AircraftTurnProcessor(logger ?? new CapturingLogger()).ProcessAsync(input);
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

    private sealed class CapturingLogger : ILogger<AircraftTurnProcessor>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Messages.Add(formatter(state, exception));
    }
}
