using AircraftTurnsPerformance.Domain;
using System.Collections.Immutable;

namespace AircraftTurnsPerformance.Tests.Unit;

public sealed class AirportPerformanceCalculationTests
{
    [Fact]
    public void turn_performance_includes_completed_turns_in_order_and_applies_sla()
    {
        var turns = new[]
        {
            Turn("boundary", "2202-01-01T08:00:00.1234567", "2202-01-01T08:42:00.1234567"),
            Turn("late", "2202-01-01T10:00:00", "2202-01-01T10:43:00")
        };

        var result = new TurnPerformance(turns, 42).Value();

        Assert.Collection(result,
            turn =>
            {
                Assert.Equal("boundary", turn.FlightNumber);
                Assert.Equal(Time("2202-01-01T08:00:00.1234567"), turn.ArrivalDateTime);
                Assert.Equal(Time("2202-01-01T08:42:00.1234567"), turn.DepartureDateTime);
                Assert.Equal(42, turn.TotalTurnMinutes);
                Assert.Equal(42, turn.SlaTargetMinutes);
                Assert.True(turn.MetSla);
            },
            turn =>
            {
                Assert.Equal("late", turn.FlightNumber);
                Assert.Equal(43, turn.TotalTurnMinutes);
                Assert.False(turn.MetSla);
            });
    }

    [Fact]
    public void turn_performance_rejects_missing_flight_number()
    {
        var turns = new[] { Turn(" ", "2202-01-01T08:00:00", "2202-01-01T08:42:00") };

        var exception = Assert.Throws<InvalidDataException>(() => new TurnPerformance(turns, 42).Value());

        Assert.Contains("flightNumber", exception.Message);
    }

    [Fact]
    public void daily_performance_groups_and_sorts_days()
    {
        var turns = new[]
        {
            Turn("later", "2202-01-02T08:00:00", "2202-01-02T08:42:00"),
            Turn("first", "2202-01-01T08:00:00", "2202-01-01T08:40:00"),
            Turn("second", "2202-01-01T09:00:00", "2202-01-01T09:50:00"),
            Turn("late", "2202-01-02T09:00:00", "2202-01-02T09:52:00")
        };

        var result = new DailyPerformance(turns, 42).Value();

        Assert.Collection(result,
            day => Assert.Equal(new AirportDailyPerformance(new DateOnly(2202, 1, 1), 2, 45, 50), day),
            day => Assert.Equal(new AirportDailyPerformance(new DateOnly(2202, 1, 2), 2, 47, 50), day));
        Assert.Empty(new DailyPerformance([], 42).Value());
    }

    [Fact]
    public void turn_durations_keep_fractional_minutes()
    {
        var turns = new[]
        {
            Turn("first", "2202-01-01T08:00:00", "2202-01-01T08:40:30"),
            Turn("second", "2202-01-01T10:00:00", "2202-01-01T10:20:00")
        };

        var result = new TurnDurations(turns).Value();

        Assert.Equal([40.5, 20], result);
        Assert.Empty(new TurnDurations([]).Value());
    }

    [Fact]
    public void operation_performance_calculates_duration()
    {
        var turn = Turn("flight", "2202-01-01T08:00:00", "2202-01-01T08:42:00",
            Operation("cleaning", "2202-01-01T08:10:00.1234567", "2202-01-01T08:15:30.1234567"));

        var result = new OperationPerformance(turn).Value();

        var operation = Assert.Single(result);
        Assert.Equal("cleaning", operation.EventType);
        Assert.Equal(Time("2202-01-01T08:10:00.1234567"), operation.StartedAt);
        Assert.Equal(Time("2202-01-01T08:15:30.1234567"), operation.CompletedAt);
        Assert.Equal(5.5, operation.DurationMinutes);
        Assert.Empty(new OperationPerformance(Turn("flight", "2202-01-01T08:00:00", "2202-01-01T08:42:00")).Value());
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void operation_performance_rejects_empty_event_types(string eventType)
    {
        var turn = Turn("flight", "2202-01-01T08:00:00", "2202-01-01T08:42:00",
            Operation(eventType, "2202-01-01T08:10:00", "2202-01-01T08:15:00"));

        var exception = Assert.Throws<InvalidDataException>(() => new OperationPerformance(turn).Value());

        Assert.Contains("eventType", exception.Message);
    }

    [Fact]
    public async Task airports_performance_returns_only_airports_with_turns()
    {
        var airports = new TestAirports([new("MAN", 42), new("LGW", 30)]);
        var turns = new[] { Turn("flight", "2202-01-01T08:00:00", "2202-01-01T08:40:00", airport: "MAN") };
        var calculation = AirportsPerformance(airports, turns);

        var result = await calculation.ForDates(new DateOnly(2202, 1, 1), new DateOnly(2202, 1, 2), default);

        var manchester = Assert.Single(result);
        Assert.Equal("MAN", manchester.AirportCode);
        Assert.Equal(1, manchester.TurnCount);
        Assert.Equal(1, manchester.TurnsMeetingSla);
    }

    [Fact]
    public async Task airports_performance_rejects_a_listed_airport_that_cannot_be_found()
    {
        var airports = new TestAirports([new("MAN", 42)], singleLookupAvailable: false);
        var calculation = AirportsPerformance(airports, []);

        var exception = await Assert.ThrowsAsync<InvalidDataException>(() =>
            calculation.ForDates(new DateOnly(2202, 1, 1), new DateOnly(2202, 1, 2), default));

        Assert.Contains("MAN", exception.Message);
    }

    [Fact]
    public async Task airports_performance_propagates_cancellation()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var airports = new TestAirports([new("MAN", 42)]);
        var calculation = AirportsPerformance(airports, []);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            calculation.ForDates(new DateOnly(2202, 1, 1), new DateOnly(2202, 1, 2), cancellation.Token));
    }

    [Fact]
    public async Task airports_performance_uses_dates_for_each_calculation()
    {
        var airports = new TestAirports([new("MAN", 42)]);
        AircraftTurn[] turns = [
            Turn("first", "2202-01-01T08:00:00", "2202-01-01T08:40:00"),
            Turn("second", "2202-01-02T08:00:00", "2202-01-02T08:40:00")
        ];
        var calculation = AirportsPerformance(airports, turns);

        var first = await calculation.ForDates(new DateOnly(2202, 1, 1), new DateOnly(2202, 1, 1), default);
        var second = await calculation.ForDates(new DateOnly(2202, 1, 2), new DateOnly(2202, 1, 2), default);

        Assert.Equal("first", Assert.Single(Assert.Single(first).Turns).FlightNumber);
        Assert.Equal("second", Assert.Single(Assert.Single(second).Turns).FlightNumber);
    }

    [Fact]
    public async Task airport_performance_filters_turns_by_airport_and_inclusive_arrival_date()
    {
        var airports = new TestAirports([new("MAN", 42)]);
        AircraftTurn[] turns = [
            Turn("before", "2201-12-31T23:59:59", "2202-01-01T00:10:00"),
            Turn("start", "2202-01-01T00:00:00", "2202-01-01T00:40:00"),
            Turn("end", "2202-01-01T23:59:59", "2202-01-02T00:39:59"),
            Turn("after", "2202-01-02T00:00:00", "2202-01-02T00:40:00"),
            Turn("other", "2202-01-01T08:00:00", "2202-01-01T08:40:00", airport: "LGW")
        ];
        var calculation = new AirportTurns(turns, airports);
        var date = new DateOnly(2202, 1, 1);

        var result = await calculation.Performance("MAN", date, date, default);

        Assert.NotNull(result);
        Assert.Equal(2, result.TurnCount);
        Assert.Equal(["start", "end"], result.Turns.Select(turn => turn.FlightNumber));
    }

    private static AirportsPerformance AirportsPerformance(
        IAirports airports, IReadOnlyList<AircraftTurn> turns) =>
        new(new AirportTurns(turns, airports), airports);

    private static AircraftTurn Turn(
        string flight, string from, string to, params AircraftTurnOperation[] operations) =>
        Turn(flight, from, to, "MAN", operations);

    private static AircraftTurn Turn(
        string flight, string from, string to, string airport, params AircraftTurnOperation[] operations) =>
        new(flight, airport, Time(from), Time(to), operations.ToImmutableArray());

    private static AircraftTurnOperation Operation(string type, string startedAt, string completedAt) =>
        new(type, Time(startedAt), Time(completedAt));

    private static DateTime Time(string value) =>
        DateTime.Parse(value, System.Globalization.CultureInfo.InvariantCulture);

    private sealed class TestAirports(Airport[] airports, bool singleLookupAvailable = true) : IAirports
    {
        public Task<Airport[]> All(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(airports);
        }

        public Task<Airport?> Airport(string airportCode, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(singleLookupAvailable
                ? airports.FirstOrDefault(airport => airport.Code == airportCode)
                : null);
        }
    }

}
