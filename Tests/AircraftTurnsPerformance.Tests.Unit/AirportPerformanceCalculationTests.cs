using AircraftTurnsPerformance.Domain;

namespace AircraftTurnsPerformance.Tests.Unit;

public sealed class AirportPerformanceCalculationTests
{
    [Fact]
    public void turn_performance_includes_completed_turns_in_order_and_applies_sla()
    {
        var turns = new[]
        {
            Turn("boundary", "2202-01-01T08:00:00", "2202-01-01T08:42:00"),
            Turn("incomplete", "2202-01-01T09:00:00", null),
            Turn("late", "2202-01-01T10:00:00", "2202-01-01T10:43:00")
        };

        var result = new TurnPerformance(turns, 42).Value();

        Assert.Collection(result,
            turn =>
            {
                Assert.Equal("boundary", turn.FlightNumber);
                Assert.Equal("2202-01-01T08:00:00", turn.ArrivalDateTime);
                Assert.Equal("2202-01-01T08:42:00", turn.DepartureDateTime);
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
    public void daily_performance_groups_and_sorts_days_and_marks_incomplete_averages()
    {
        var turns = new[]
        {
            Turn("later", "2202-01-02T08:00:00", "2202-01-02T08:42:00"),
            Turn("first", "2202-01-01T08:00:00", "2202-01-01T08:40:00"),
            Turn("missing", "2202-01-01T09:00:00", null),
            Turn("late", "2202-01-02T09:00:00", "2202-01-02T09:52:00")
        };

        var result = new DailyPerformance(turns, 42).Value();

        Assert.Collection(result,
            day => Assert.Equal(new AirportDailyPerformance(new DateOnly(2202, 1, 1), 2, null, 50), day),
            day => Assert.Equal(new AirportDailyPerformance(new DateOnly(2202, 1, 2), 2, 47, 50), day));
        Assert.Empty(new DailyPerformance([], 42).Value());
    }

    [Fact]
    public void turn_durations_ignores_missing_departures_and_keeps_fractional_minutes()
    {
        var turns = new[]
        {
            Turn("first", "2202-01-01T08:00:00", "2202-01-01T08:40:30"),
            Turn("missing", "2202-01-01T09:00:00", null),
            Turn("second", "2202-01-01T10:00:00", "2202-01-01T10:20:00")
        };

        var result = new TurnDurations(turns).Value();

        Assert.Equal([40.5, 20], result);
        Assert.Empty(new TurnDurations([]).Value());
    }

    [Fact]
    public void operation_performance_filters_empty_entries_and_calculates_duration()
    {
        var turn = Turn("flight", "2202-01-01T08:00:00", "2202-01-01T08:42:00",
            new AircraftTurnOperation(),
            Operation("cleaning", "2202-01-01T08:10:00", "2202-01-01T08:15:30"));

        var result = new OperationPerformance(turn).Value();

        var operation = Assert.Single(result);
        Assert.Equal("cleaning", operation.EventType);
        Assert.Equal("2202-01-01T08:10:00", operation.StartedAt);
        Assert.Equal("2202-01-01T08:15:30", operation.CompletedAt);
        Assert.Equal(5.5, operation.DurationMinutes);
        Assert.Empty(new OperationPerformance(new AircraftTurn { Operations = null }).Value());
    }

    [Theory]
    [InlineData(null, "2202-01-01T08:10:00", "2202-01-01T08:15:00", "eventType")]
    [InlineData("cleaning", "invalid", "2202-01-01T08:15:00", "startedAt")]
    [InlineData("cleaning", "2202-01-01T08:10:00", null, "completedAt")]
    public void operation_performance_rejects_incomplete_or_invalid_operations(
        string? eventType, string? startedAt, string? completedAt, string field)
    {
        var turn = Turn("flight", "2202-01-01T08:00:00", "2202-01-01T08:42:00",
            Operation(eventType, startedAt, completedAt));

        var exception = Assert.Throws<InvalidDataException>(() => new OperationPerformance(turn).Value());

        Assert.Contains(field, exception.Message);
    }

    [Fact]
    public async Task airports_performance_returns_only_airports_with_turns()
    {
        var airports = new TestAirports([new("MAN", 42), new("LGW", 30)]);
        var repository = new TestTurns([Turn("flight", "2202-01-01T08:00:00", "2202-01-01T08:40:00", airport: "MAN")]);
        var calculation = AirportsPerformance(airports, repository);

        var result = await calculation.ForDates(new DateOnly(2202, 1, 1), new DateOnly(2202, 1, 2), default);

        var manchester = Assert.Single(result);
        Assert.Equal("MAN", manchester.AirportCode);
        Assert.Equal(1, manchester.TurnCount);
        Assert.Equal(1, manchester.TurnsMeetingSla);
        Assert.Equal(["MAN", "LGW"], repository.RequestedAirportCodes);
    }

    [Fact]
    public async Task airports_performance_rejects_a_listed_airport_that_cannot_be_found()
    {
        var airports = new TestAirports([new("MAN", 42)], singleLookupAvailable: false);
        var calculation = AirportsPerformance(airports, new TestTurns([]));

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
        var calculation = AirportsPerformance(airports, new TestTurns([]));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            calculation.ForDates(new DateOnly(2202, 1, 1), new DateOnly(2202, 1, 2), cancellation.Token));
    }

    [Fact]
    public async Task airports_performance_uses_dates_for_each_calculation()
    {
        var airports = new TestAirports([new("MAN", 42)]);
        var repository = new TestTurns([
            Turn("first", "2202-01-01T08:00:00", "2202-01-01T08:40:00"),
            Turn("second", "2202-01-02T08:00:00", "2202-01-02T08:40:00")
        ]);
        var calculation = AirportsPerformance(airports, repository);

        var first = await calculation.ForDates(new DateOnly(2202, 1, 1), new DateOnly(2202, 1, 1), default);
        var second = await calculation.ForDates(new DateOnly(2202, 1, 2), new DateOnly(2202, 1, 2), default);

        Assert.Equal("first", Assert.Single(Assert.Single(first).Turns).FlightNumber);
        Assert.Equal("second", Assert.Single(Assert.Single(second).Turns).FlightNumber);
    }

    private static AirportsPerformance AirportsPerformance(
        IAirports airports, IAircraftTurnsRepository repository) =>
        new(new AirportTurns(repository, airports), airports);

    private static AircraftTurn Turn(
        string flight, string from, string? to, params AircraftTurnOperation[] operations) =>
        Turn(flight, from, to, "MAN", operations);

    private static AircraftTurn Turn(
        string flight, string from, string? to, string airport, params AircraftTurnOperation[] operations) =>
        new()
        {
            FlightNumber = flight,
            AirportCode = airport,
            From = DateTime.Parse(from, System.Globalization.CultureInfo.InvariantCulture),
            To = to is null ? null : DateTime.Parse(to, System.Globalization.CultureInfo.InvariantCulture),
            Operations = [.. operations]
        };

    private static AircraftTurnOperation Operation(string? type, string? startedAt, string? completedAt) =>
        new() { EventType = type, StartedAt = startedAt, CompletedAt = completedAt };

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

    private sealed class TestTurns(AircraftTurn[] turns) : IAircraftTurnsRepository
    {
        public List<string> RequestedAirportCodes { get; } = [];

        public Task<IReadOnlyList<AircraftTurn>> CompletedTurns(
            string airportCode, DateTime startTimeFrom, DateTime startTimeTo, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            RequestedAirportCodes.Add(airportCode);
            IReadOnlyList<AircraftTurn> result = turns
                .Where(turn => turn.AirportCode == airportCode
                    && turn.From >= startTimeFrom && turn.From <= startTimeTo)
                .ToArray();
            return Task.FromResult(result);
        }
    }
}
