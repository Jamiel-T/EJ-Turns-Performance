using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace AircraftTurnsPerformance.Tests.EndToEnd;

public sealed class BatchProcessingEndToEndTests
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    [Fact]
    public async Task api_returns_airport_slas()
    {
        using var api = StartApi([]);
        var client = api.Client;

        using var response = await client.GetAsync("/api/airports/slas");
        Assert.True(response.IsSuccessStatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        var slas = await response.Content.ReadFromJsonAsync<AirportSla[]>(SerializerOptions);

        Assert.NotNull(slas);
        Assert.Contains(slas, sla => sla.AirportCode == "MAN" && sla.TargetTurnMinutes == 42);
    }

    [Fact]
    public async Task api_returns_not_found_for_airport_without_sla()
    {
        using var api = StartApi([]);
        var client = api.Client;

        using var response = await client.GetAsync(
            "/api/airports/INVALID/performance?from=2200-01-01&to=2200-01-01");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task api_excludes_turns_outside_the_requested_date_range()
    {
        const string airportCode = "MAN";
        const string date = "2299-01-01";
        const string outsideDate = "2299-01-02";
        var flightNumber = FlightNumber();
        using var api = StartApi(CompletedTurnEventsFor(
            flightNumber, airportCode, outsideDate, "08:00:00", "08:10:00", "08:40:00"));
        var client = api.Client;
        var outside = await AirportPerformance(client, airportCode, outsideDate, outsideDate);
        Assert.Equal(ExpectedTurn(flightNumber, outsideDate, "08:00:00", 40),
            Assert.Single(outside.Turns, turn => turn.FlightNumber == flightNumber));

        var performance = await AirportPerformance(client, airportCode, date, date);
        Assert.DoesNotContain(performance.Turns, turn => turn.FlightNumber == flightNumber);
    }

    [Theory]
    [InlineData("/api/airports/MAN/performance?from=invalid&to=2200-01-01")]
    [InlineData("/api/airports/MAN/performance?from=2200-01-01&to=invalid")]
    [InlineData("/api/airports/MAN/performance?from=2200-01-02&to=2200-01-01")]
    [InlineData("/api/airports/performance?from=invalid&to=2200-01-01")]
    [InlineData("/api/airports/performance?from=2200-01-01&to=invalid")]
    [InlineData("/api/airports/performance?from=2200-01-02&to=2200-01-01")]
    public async Task api_returns_bad_request_for_invalid_performance_dates(string requestPath)
    {
        using var api = StartApi([]);
        var client = api.Client;

        using var response = await client.GetAsync(requestPath);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("2201-01-01", "2201-01-01", 2)]
    [InlineData("2201-01-02", "2201-01-02", 2)]
    public async Task api_returns_turn_count_for_one_airport(
        string from,
        string to,
        int expectedTurnCount)
    {
        const string airportCode = "MAN";
        var flightNumber = FlightNumber();
        var secondFlightNumber = FlightNumber();
        var turnEvents = CompletedTurnEventsFor(
                flightNumber, airportCode, from, "08:00:00", "08:10:00", "08:40:00")
            .Concat(CompletedTurnEventsFor(
                secondFlightNumber, airportCode, from, "09:00:00", "09:10:00", "09:40:00"))
            .ToArray();

        using var api = StartApi(turnEvents);
        var client = api.Client;
        var performance = await AirportPerformance(client, airportCode, from, to);

        Assert.Equal(expectedTurnCount, performance.Turns.Count(turn =>
            turn.FlightNumber == flightNumber || turn.FlightNumber == secondFlightNumber));
        Assert.Equal(performance.Turns.Length, performance.TurnCount);
        Assert.Single(performance.Turns, turn => turn.FlightNumber == flightNumber);
        Assert.Single(performance.Turns, turn => turn.FlightNumber == secondFlightNumber);
    }

    [Fact]
    public async Task api_returns_average_turn_time_for_one_airport()
    {
        const string airportCode = "MAN";
        const string date = "2202-01-01";
        var flightNumber = FlightNumber();
        var secondFlightNumber = FlightNumber();
        var turnEvents = CompletedTurnEventsFor(
                flightNumber, airportCode, date, "08:00:00", "08:10:00", "08:40:00")
            .Concat(CompletedTurnEventsFor(
                secondFlightNumber, airportCode, date, "09:00:00", "09:10:00", "09:50:00"))
            .ToArray();

        using var api = StartApi(turnEvents);
        var client = api.Client;
        var performance = await AirportPerformance(client, airportCode, date, date);

        Assert.Equal(40, Assert.Single(performance.Turns, turn => turn.FlightNumber == flightNumber).TotalTurnMinutes);
        Assert.Equal(50, Assert.Single(performance.Turns, turn => turn.FlightNumber == secondFlightNumber).TotalTurnMinutes);
        Assert.NotNull(performance.AverageTurnMinutes);
        Assert.Equal(
            performance.Turns.Average(turn => turn.TotalTurnMinutes),
            performance.AverageTurnMinutes.Value,
            6);
    }

    [Fact]
    public async Task api_returns_count_of_turns_that_meet_and_miss_sla_for_one_airport()
    {
        const string airportCode = "MAN";
        const int slaTargetMinutes = 42;
        const string date = "2202-01-02";
        var flightNumbers = Enumerable.Range(0, 3).Select(_ => FlightNumber()).ToArray();
        var turnEvents = CompletedTurnEventsFor(
                flightNumbers[0], airportCode, date, "08:00:00", "08:10:00", "08:41:00")
            .Concat(CompletedTurnEventsFor(
                flightNumbers[1], airportCode, date, "09:00:00", "09:10:00", "09:42:00"))
            .Concat(CompletedTurnEventsFor(
                flightNumbers[2], airportCode, date, "10:00:00", "10:10:00", "10:43:00"))
            .ToArray();

        using var api = StartApi(turnEvents);
        var client = api.Client;
        var performance = await AirportPerformance(client, airportCode, date, date);

        Assert.Equal(ExpectedTurn(flightNumbers[0], date, "08:00:00", 41),
            Assert.Single(performance.Turns, turn => turn.FlightNumber == flightNumbers[0]));
        Assert.Equal(ExpectedTurn(flightNumbers[1], date, "09:00:00", 42),
            Assert.Single(performance.Turns, turn => turn.FlightNumber == flightNumbers[1]));
        Assert.Equal(ExpectedTurn(flightNumbers[2], date, "10:00:00", 43),
            Assert.Single(performance.Turns, turn => turn.FlightNumber == flightNumbers[2]));
        var meeting = performance.Turns.Count(turn => turn.TotalTurnMinutes <= slaTargetMinutes);
        Assert.Equal(meeting, performance.TurnsMeetingSla);
        Assert.Equal(performance.Turns.Length - meeting, performance.TurnsMissingSla);
        Assert.Equal(meeting / (double)performance.Turns.Length * 100, performance.SlaCompliancePercentage, 6);
    }

    [Fact]
    public async Task api_returns_daily_performance_summary_for_one_airport()
    {
        const string airportCode = "MAN";
        var firstDate = new DateOnly(2202, 1, 3);
        var secondDate = firstDate.AddDays(1);
        var firstDateText = firstDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var secondDateText = secondDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var flightNumbers = Enumerable.Range(0, 3).Select(_ => FlightNumber()).ToArray();
        var turnEvents = CompletedTurnEventsFor(
                flightNumbers[0], airportCode, firstDateText, "08:00:00", "08:10:00", "08:40:00")
            .Concat(CompletedTurnEventsFor(
                flightNumbers[1], airportCode, firstDateText, "09:00:00", "09:10:00", "09:50:00"))
            .Concat(CompletedTurnEventsFor(
                flightNumbers[2], airportCode, secondDateText, "08:00:00", "08:10:00", "08:42:00"))
            .ToArray();

        using var api = StartApi(turnEvents);
        var client = api.Client;
        var performance = await AirportPerformance(client, airportCode, firstDateText, secondDateText);

        Assert.Equal(ExpectedTurn(flightNumbers[0], firstDateText, "08:00:00", 40),
            Assert.Single(performance.Turns, turn => turn.FlightNumber == flightNumbers[0]));
        Assert.Equal(ExpectedTurn(flightNumbers[1], firstDateText, "09:00:00", 50),
            Assert.Single(performance.Turns, turn => turn.FlightNumber == flightNumbers[1]));
        Assert.Equal(ExpectedTurn(flightNumbers[2], secondDateText, "08:00:00", 42),
            Assert.Single(performance.Turns, turn => turn.FlightNumber == flightNumbers[2]));

        var groupedTurns = performance.Turns
            .GroupBy(turn => turn.ArrivalDateTime[..10])
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(groupedTurns.Length, performance.DailyPerformance.Length);
        for (var index = 0; index < groupedTurns.Length; index++)
        {
            var group = groupedTurns[index];
            var daily = performance.DailyPerformance[index];
            Assert.Equal(group.Key, daily.Date);
            Assert.Equal(group.Count(), daily.TurnCount);
            Assert.Equal(group.Average(turn => turn.TotalTurnMinutes), daily.AverageTurnMinutes);
            Assert.Equal(
                group.Count(turn => turn.TotalTurnMinutes <= 42) / (double)group.Count() * 100,
                daily.SlaCompliancePercentage,
                6);
        }
    }

    [Fact]
    public async Task api_returns_turns_for_one_airport_when_input_events_are_out_of_order()
    {
        const string airportCode = "MAN";
        const string date = "2202-01-05";
        var flightNumber = FlightNumber();
        var secondFlightNumber = FlightNumber();
        var turnEvents = CompletedTurnEventsFor(
                flightNumber, airportCode, date, "08:00:00", "08:10:00", "08:40:00")
            .Concat(CompletedTurnEventsFor(
                secondFlightNumber, airportCode, date, "09:00:00", "09:10:00", "09:50:00"))
            .Reverse()
            .ToArray();

        using var api = StartApi(turnEvents);
        var client = api.Client;
        var performance = await AirportPerformance(client, airportCode, date, date);

        Assert.Equal(ExpectedTurn(flightNumber, date, "08:00:00", 40),
            Assert.Single(performance.Turns, turn => turn.FlightNumber == flightNumber));
        Assert.Equal(ExpectedTurn(secondFlightNumber, date, "09:00:00", 50),
            Assert.Single(performance.Turns, turn => turn.FlightNumber == secondFlightNumber));
    }

    [Fact]
    public async Task api_returns_performance_summary_for_all_airports()
    {
        var firstDate = new DateOnly(2202, 1, 6);
        var secondDate = firstDate.AddDays(1);
        var outsideDate = secondDate.AddDays(1);
        var firstDateText = FormatDate(firstDate);
        var secondDateText = FormatDate(secondDate);
        var outsideDateText = FormatDate(outsideDate);
        var flights = Enumerable.Range(0, 5).Select(_ => FlightNumber()).ToArray();
        var turnEvents = CompletedTurnEventsFor(
                flights[0], "MAN", firstDateText, "08:00:00", "08:10:00", "08:40:00")
            .Concat(CompletedTurnEventsFor(
                flights[1], "MAN", secondDateText, "09:00:00", "09:10:00", "09:50:00"))
            .Concat(CompletedTurnEventsFor(
                flights[2], "LGW", firstDateText, "10:00:00", "10:10:00", "10:35:00"))
            .Concat(CompletedTurnEventsFor(
                flights[3], "LGW", secondDateText, "11:00:00", "11:10:00", "11:45:00"))
            .Concat(CompletedTurnEventsFor(
                flights[4], "BRS", outsideDateText, "12:00:00", "12:10:00", "12:40:00"))
            .ToArray();

        using var api = StartApi(turnEvents);
        var client = api.Client;
        var man = await AirportPerformance(client, "MAN", firstDateText, secondDateText);
        var lgw = await AirportPerformance(client, "LGW", firstDateText, secondDateText);
        var brs = await AirportPerformance(client, "BRS", outsideDateText, outsideDateText);
        var performance = await AllAirportPerformance(client, firstDateText, secondDateText);

        Assert.Equal(ExpectedTurn(flights[0], firstDateText, "08:00:00", 40),
            Assert.Single(man.Turns, turn => turn.FlightNumber == flights[0]));
        Assert.Equal(ExpectedTurn(flights[1], secondDateText, "09:00:00", 50),
            Assert.Single(man.Turns, turn => turn.FlightNumber == flights[1]));
        Assert.Equal(ExpectedTurn(flights[2], firstDateText, "10:00:00", 35, 40),
            Assert.Single(lgw.Turns, turn => turn.FlightNumber == flights[2]));
        Assert.Equal(ExpectedTurn(flights[3], secondDateText, "11:00:00", 45, 40),
            Assert.Single(lgw.Turns, turn => turn.FlightNumber == flights[3]));
        Assert.Equal(ExpectedTurn(flights[4], outsideDateText, "12:00:00", 40, 38),
            Assert.Single(brs.Turns, turn => turn.FlightNumber == flights[4]));
        Assert.DoesNotContain(
            (await AirportPerformance(client, "BRS", firstDateText, secondDateText)).Turns,
            turn => turn.FlightNumber == flights[4]);

        Assert.Equal(firstDateText, performance.From);
        Assert.Equal(secondDateText, performance.To);
        foreach (var detail in new[] { man, lgw })
        {
            var summary = Assert.Single(
                performance.Airports,
                airport => airport.AirportCode == detail.AirportCode);
            Assert.Equal(detail.TurnCount, summary.TurnCount);
            Assert.Equal(detail.AverageTurnMinutes, summary.AverageTurnMinutes);
            Assert.Equal(detail.TurnsMeetingSla, summary.TurnsMeetingSla);
            Assert.Equal(detail.TurnsMissingSla, summary.TurnsMissingSla);
            Assert.Equal(detail.SlaCompliancePercentage, summary.SlaCompliancePercentage);
            Assert.Equal(
                detail.DailyPerformance.OrderBy(day => day.Date, StringComparer.Ordinal),
                summary.DailyPerformance.OrderBy(day => day.Date, StringComparer.Ordinal));
        }
    }

    [Fact]
    public async Task api_returns_airport_summaries_for_the_requested_date_range()
    {
        const string date = "2202-01-09";
        using var api = StartApi([]);
        var client = api.Client;

        var performance = await AllAirportPerformance(client, date, date);

        Assert.Equal(date, performance.From);
        Assert.Equal(date, performance.To);
        foreach (var airport in performance.Airports)
        {
            var detail = await AirportPerformance(client, airport.AirportCode, date, date);
            Assert.Equal(detail.TurnCount, airport.TurnCount);
            Assert.Equal(detail.AverageTurnMinutes, airport.AverageTurnMinutes);
            Assert.Equal(detail.TurnsMeetingSla, airport.TurnsMeetingSla);
            Assert.Equal(detail.TurnsMissingSla, airport.TurnsMissingSla);
            Assert.Equal(detail.SlaCompliancePercentage, airport.SlaCompliancePercentage);
        }
    }

    [Fact]
    public async Task api_returns_performance_for_processed_batch_in_airport_and_all_airport_views()
    {
        const string airportCode = "MAN";
        const string date = "2202-01-10";
        var flightNumber = FlightNumber();
        using var api = StartApi(CompletedTurnEventsFor(
            flightNumber, airportCode, date, "08:00:00", "08:10:00", "08:40:00"));
        var client = api.Client;

        var updated = await AirportPerformance(client, airportCode, date, date);
        Assert.Equal(ExpectedTurn(flightNumber, date, "08:00:00", 40),
            Assert.Single(updated.Turns, turn => turn.FlightNumber == flightNumber));

        var performance = await AllAirportPerformance(client, date, date);
        var summary = Assert.Single(performance.Airports, airport => airport.AirportCode == airportCode);
        Assert.Equal(updated.TurnCount, summary.TurnCount);
    }

    [Fact]
    public async Task api_returns_operation_timestamps_from_processed_events()
    {
        using var api = StartApi(
        [
            new("arrival", "EZY1", "MAN", "aircraftArrival", "COMPLETED", "2202-01-10T08:00:00"),
            new("cleaning-start", "EZY1", "MAN", "aircraftCleaning", "STARTED", "2202-01-10T08:10:00"),
            new("cleaning-end", "EZY1", "MAN", "aircraftCleaning", "COMPLETED", "2202-01-10T08:15:30"),
            new("departure", "EZY1", "MAN", "aircraftDeparture", "COMPLETED", "2202-01-10T08:40:00")
        ]);

        using var response = await api.Client.GetAsync("/api/airports/MAN/performance?from=2202-01-10&to=2202-01-10");
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var turn = Assert.Single(json.RootElement.GetProperty("turns").EnumerateArray());
        var operation = Assert.Single(turn.GetProperty("operations").EnumerateArray());

        Assert.Equal("aircraftCleaning", operation.GetProperty("eventType").GetString());
        Assert.Equal("2202-01-10T08:10:00", operation.GetProperty("startedAt").GetString());
        Assert.Equal("2202-01-10T08:15:30", operation.GetProperty("completedAt").GetString());
        Assert.Equal(5.5, operation.GetProperty("durationMinutes").GetDouble());
    }

    private static string FlightNumber() => $"TEST-{Guid.NewGuid():N}";

    private static string FormatDate(DateOnly date) =>
        date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static TurnOperationEvent[] CompletedTurnEventsFor(
        string flightNumber,
        string airportCode,
        string date,
        string arrivalTime,
        string cleaningTime,
        string departureTime)
    {
        const string state = "COMPLETED";
        return
        [
            new($"{flightNumber}-arrival", flightNumber, airportCode, "aircraftArrival", state, $"{date}T{arrivalTime}"),
            new($"{flightNumber}-cleaning", flightNumber, airportCode, "aircraftCleaning", state, $"{date}T{cleaningTime}"),
            new($"{flightNumber}-departure", flightNumber, airportCode, "aircraftDeparture", state, $"{date}T{departureTime}")
        ];
    }

    private static BatchApi StartApi(IEnumerable<TurnOperationEvent> turnEvents) => new(turnEvents);

    private sealed class BatchApi : IDisposable
    {
        private readonly string _inputPath = Path.Combine(Path.GetTempPath(), $"turn-events-{Guid.NewGuid():N}.json");
        private readonly WebApplicationFactory<Program> _factory;

        public BatchApi(IEnumerable<TurnOperationEvent> turnEvents)
        {
            File.WriteAllText(_inputPath, JsonSerializer.Serialize(turnEvents, SerializerOptions));
            _factory = new WebApplicationFactory<Program>()
                .WithWebHostBuilder(builder => builder.UseSetting("TurnEventsPath", _inputPath));
            Client = _factory.CreateClient();
        }

        public HttpClient Client { get; }

        public void Dispose()
        {
            Client.Dispose();
            _factory.Dispose();
            File.Delete(_inputPath);
        }
    }
    private static TurnPerformanceSummary ExpectedTurn(
        string flightNumber,
        string date,
        string arrivalTime,
        int durationMinutes,
        int targetMinutes = 42)
    {
        var arrival = DateTime.ParseExact(
            $"{date}T{arrivalTime}", "yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
        return new TurnPerformanceSummary(
            flightNumber,
            arrival.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture),
            arrival.AddMinutes(durationMinutes).ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture),
            durationMinutes,
            targetMinutes,
            durationMinutes <= targetMinutes);
    }

    private static async Task<AirportPerformanceResponse> AirportPerformance(
        HttpClient client,
        string airportCode,
        string from,
        string to)
    {
        var path = $"/api/airports/{airportCode}/performance?from={from}&to={to}";
        using var response = await client.GetAsync(path);
        Assert.True(response.IsSuccessStatusCode, $"GET {path} returned {(int)response.StatusCode}.");
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        var performance = await response.Content.ReadFromJsonAsync<AirportPerformanceResponse>(SerializerOptions);
        Assert.NotNull(performance);
        Assert.Equal(airportCode, performance.AirportCode);
        Assert.Equal(from, performance.From);
        Assert.Equal(to, performance.To);
        Assert.NotNull(performance.Turns);
        Assert.NotNull(performance.DailyPerformance);
        return performance;
    }

    private static async Task<AllAirportPerformanceResponse> AllAirportPerformance(
        HttpClient client,
        string from,
        string to)
    {
        var path = $"/api/airports/performance?from={from}&to={to}";
        using var response = await client.GetAsync(path);
        Assert.True(response.IsSuccessStatusCode, $"GET {path} returned {(int)response.StatusCode}.");
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        var performance = await response.Content.ReadFromJsonAsync<AllAirportPerformanceResponse>(SerializerOptions);
        Assert.NotNull(performance);
        Assert.Equal(from, performance.From);
        Assert.Equal(to, performance.To);
        Assert.NotNull(performance.Airports);
        return performance;
    }

    private sealed record TurnOperationEvent(
        string EventId,
        string FlightNumber,
        string AirportCode,
        string EventType,
        string State,
        string EventDateTime);

    private sealed record AirportSla(string AirportCode, int TargetTurnMinutes);

    private sealed record DailyPerformanceSummary(
        string Date,
        int TurnCount,
        double? AverageTurnMinutes,
        double SlaCompliancePercentage);

    private sealed record TurnPerformanceSummary(
        string FlightNumber,
        string ArrivalDateTime,
        string DepartureDateTime,
        double TotalTurnMinutes,
        int SlaTargetMinutes,
        bool MetSla);

    private sealed record AllAirportPerformanceResponse(
        string From,
        string To,
        AirportPerformanceSummary[] Airports);

    private sealed record AirportPerformanceResponse(
        string AirportCode,
        string From,
        string To,
        int TurnCount,
        double? AverageTurnMinutes,
        int TurnsMeetingSla,
        int TurnsMissingSla,
        double SlaCompliancePercentage,
        DailyPerformanceSummary[] DailyPerformance,
        TurnPerformanceSummary[] Turns);

    private sealed record AirportPerformanceSummary(
        string AirportCode,
        int TurnCount,
        double? AverageTurnMinutes,
        int TurnsMeetingSla,
        int TurnsMissingSla,
        double SlaCompliancePercentage,
        DailyPerformanceSummary[] DailyPerformance);
}
