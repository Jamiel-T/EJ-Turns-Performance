using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using AircraftTurnsPerformance.Domain;
using AircraftTurnsPerformance.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AircraftTurnsPerformance.Tests.InMemory;

public sealed class AirportTurnOperationsPerformanceTests
{
    [Theory]
    [InlineData("{}")]
    [InlineData("""[{"eventId":"evt-1"}]""")]
    [InlineData("""[{"eventId":"evt-1","flightNumber":" ","airportCode":"MAN","eventType":"aircraftArrival","state":"COMPLETED","eventDateTime":"2026-03-29T01:30:00"}]""")]
    [InlineData("""[{"eventId":"evt-1","flightNumber":"EZY1","airportCode":"MAN","eventType":"","state":"COMPLETED","eventDateTime":"2026-03-29T01:30:00"}]""")]
    [InlineData("""[{"eventId":"evt-1","flightNumber":"EZY1","airportCode":"MAN","eventType":" ","state":"COMPLETED","eventDateTime":"2026-03-29T01:30:00"}]""")]
    [InlineData("""[{"eventId":"evt-1","flightNumber":"EZY1","airportCode":"MAN","eventType":"aircraftArrival","state":"COMPLETED","eventDateTime":"2026-03-29T01:30:00Z"}]""")]
    [InlineData("""[{"eventId":"evt-1","flightNumber":"EZY1","airportCode":"MAN","eventType":"aircraftArrival","state":"COMPLETED","eventDateTime":"2026-03-29T01:30:00+01:00"}]""")]
    public async Task event_reader_rejects_invalid_input(string json)
    {
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(json));

        await Assert.ThrowsAsync<InvalidDataException>(() => TurnEventReader.ReadAsync(input, CancellationToken.None));
    }

    [Fact]
    public async Task api_serves_swagger_ui_and_openapi_document_in_production()
    {
        await using var baseFactory = new AircraftTurnsWebApplicationFactory();
        await using var factory = baseFactory.WithWebHostBuilder(builder => builder.UseEnvironment("Production"));
        using var client = PerformanceClient(factory);

        using var ui = await client.GetAsync("/swagger/index.html");
        Assert.Equal(HttpStatusCode.OK, ui.StatusCode);
        Assert.Contains("index.js", await ui.Content.ReadAsStringAsync());

        using var initializer = await client.GetAsync("/swagger/index.js");
        Assert.Equal(HttpStatusCode.OK, initializer.StatusCode);
        Assert.Contains("../openapi/v1.json", await initializer.Content.ReadAsStringAsync());

        using var script = await client.GetAsync("/swagger/swagger-ui-bundle.js");
        Assert.Equal(HttpStatusCode.OK, script.StatusCode);

        using var response = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var paths = document.RootElement.GetProperty("paths");
        Assert.True(paths.TryGetProperty("/api/airports/slas", out _));
        Assert.True(paths.TryGetProperty("/api/airports/performance", out _));
        Assert.True(paths.TryGetProperty("/api/airports/{airportCode}/performance", out _));
    }

    [Fact]
    public async Task file_airports_returns_airports_and_finds_codes_case_sensitively()
    {
        IAirports airports = new FileAirports();

        var all = await airports.All(CancellationToken.None);
        var manchester = await airports.Airport("MAN", CancellationToken.None);
        var lowerCase = await airports.Airport("man", CancellationToken.None);
        var missing = await airports.Airport("INVALID", CancellationToken.None);

        Assert.Equal(new Airport("MAN", 42), Assert.Single(all, airport => airport.Code == "MAN"));
        Assert.Equal(new Airport("MAN", 42), manchester);
        Assert.Null(lowerCase);
        Assert.Null(missing);
    }

    [Fact]
    public async Task file_airports_honours_cancellation_for_collection_and_single_lookup()
    {
        IAirports airports = new FileAirports();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => airports.All(cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => airports.Airport("MAN", cancellation.Token));
    }

    [Fact]
    public async Task api_returns_airport_slas()
    {
        await using var factory = new AircraftTurnsWebApplicationFactory();
        using var client = PerformanceClient(factory);
        await using var stream = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "airport-slas.json"));
        var expected = await JsonSerializer.DeserializeAsync<JsonElement>(stream);

        var actual = await JsonResponse(client, "/api/airports/slas");

        Assert.Equal(JsonValueKind.Array, actual.ValueKind);
        var expectedSlas = expected.EnumerateArray()
            .Select(AirportSla)
            .OrderBy(sla => sla.Code).ToArray();
        var actualSlas = actual.EnumerateArray()
            .Select(AirportSla)
            .OrderBy(sla => sla.Code).ToArray();
        Assert.Equal(expectedSlas, actualSlas);
    }

    [Fact]
    public async Task api_contracts_preserve_response_shapes()
    {
        await using var factory = new AircraftTurnsWebApplicationFactory();
        using var client = PerformanceClient(factory);
        const string date = "2202-01-01";
        var sample = CompletedTurn("first", "MAN", date, "08:00:00", 40);
        var operationWithFractionalSeconds = sample.Operations[0] with
        {
            StartedAt = sample.Operations[0].StartedAt.AddTicks(1234567),
            CompletedAt = sample.Operations[0].CompletedAt.AddTicks(1234567)
        };
        await PublishTurns(factory, sample with
        {
            Arrival = sample.Arrival.AddTicks(1234567),
            Departure = sample.Departure.AddTicks(1234567),
            Operations = [operationWithFractionalSeconds]
        });

        var sla = (await JsonResponse(client, "/api/airports/slas")).EnumerateArray().First();
        var detail = await AirportPerformance(client, "MAN", date, date);
        var all = await AllAirportPerformance(client, date, date);
        var summary = Assert.Single(all.GetProperty("airports").EnumerateArray());
        var daily = Assert.Single(detail.GetProperty("dailyPerformance").EnumerateArray());
        var turn = Assert.Single(detail.GetProperty("turns").EnumerateArray());
        var operation = Assert.Single(turn.GetProperty("operations").EnumerateArray());

        AssertProperties(sla, "airportCode", "targetTurnMinutes");
        AssertProperties(all, "from", "to", "airports");
        AssertProperties(summary, "airportCode", "turnCount", "averageTurnMinutes", "turnsMeetingSla",
            "turnsMissingSla", "slaCompliancePercentage", "dailyPerformance");
        AssertProperties(detail, "airportCode", "from", "to", "turnCount", "averageTurnMinutes",
            "turnsMeetingSla", "turnsMissingSla", "slaCompliancePercentage", "dailyPerformance", "turns");
        AssertProperties(daily, "date", "turnCount", "averageTurnMinutes", "slaCompliancePercentage");
        AssertProperties(turn, "flightNumber", "arrivalDateTime", "departureDateTime", "totalTurnMinutes",
            "slaTargetMinutes", "metSla", "operations");
        AssertProperties(operation, "eventType", "startedAt", "completedAt", "durationMinutes");
        Assert.Equal("2202-01-01T08:00:00", turn.GetProperty("arrivalDateTime").GetString());
        Assert.Equal("2202-01-01T08:40:00", turn.GetProperty("departureDateTime").GetString());
        Assert.Equal("2202-01-01T08:10:00", operation.GetProperty("startedAt").GetString());
        Assert.Equal("2202-01-01T08:10:00", operation.GetProperty("completedAt").GetString());
    }

    [Fact]
    public async Task api_uses_configured_airport_slas_for_all_performance_endpoints()
    {
        await using var baseFactory = new AircraftTurnsWebApplicationFactory();
        var airports = new TestAirports();
        await using var factory = baseFactory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IAirports>();
                services.AddSingleton<IAirports>(airports);
            }));
        using var client = PerformanceClient(factory);
        const string date = "2202-01-01";
        await PublishTurns(factory, CompletedTurn("first", "MAN", date, "08:00:00", 40));

        var sla = Assert.Single((await JsonResponse(client, "/api/airports/slas")).EnumerateArray());
        var detail = await AirportPerformance(client, "MAN", date, date);
        var summary = Assert.Single((await AllAirportPerformance(client, date, date))
            .GetProperty("airports").EnumerateArray());
        using var missing = await client.GetAsync(
            $"/api/airports/LGW/performance?from={date}&to={date}");

        Assert.Equal("MAN", sla.GetProperty("airportCode").GetString());
        Assert.Equal(30, sla.GetProperty("targetTurnMinutes").GetInt32());
        Assert.Equal(0, detail.GetProperty("turnsMeetingSla").GetInt32());
        Assert.Equal(0, summary.GetProperty("turnsMeetingSla").GetInt32());
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal(["MAN", "MAN", "LGW"], airports.RequestedAirportCodes);
    }

    [Fact]
    public async Task api_returns_not_found_for_airport_without_sla()
    {
        await using var factory = new AircraftTurnsWebApplicationFactory();
        using var client = PerformanceClient(factory);

        using var response = await client.GetAsync(
            "/api/airports/INVALID/performance?from=2200-01-01&to=2200-01-01");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData("MAN", "man")]
    [InlineData("man", "MAN")]
    public async Task airport_codes_and_performance_are_case_sensitive(
        string firstCode, string secondCode)
    {
        await using var baseFactory = new AircraftTurnsWebApplicationFactory();
        await using var factory = baseFactory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IAirports>();
                services.AddSingleton<IAirports, CaseSensitiveAirports>();
            }));
        using var client = PerformanceClient(factory);
        const string date = "2202-01-01";
        await PublishTurns(factory,
            CompletedTurn("upper", "MAN", date, "08:00:00", 40),
            CompletedTurn("lower", "man", date, "09:00:00", 50));

        var first = await AirportPerformance(client, firstCode, date, date);
        var second = await AirportPerformance(client, secondCode, date, date);

        AssertCaseSensitivePerformance(first, firstCode);
        AssertCaseSensitivePerformance(second, secondCode);
    }

    [Fact]
    public async Task airport_performance_does_not_match_an_unknown_code_with_different_casing()
    {
        await using var factory = new AircraftTurnsWebApplicationFactory();
        using var client = PerformanceClient(factory);
        const string date = "2202-01-01";

        await AirportPerformance(client, "MAN", date, date);
        using var response = await client.GetAsync(
            $"/api/airports/man/performance?from={date}&to={date}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task api_returns_empty_performance_when_date_range_contains_no_turns()
    {
        await using var factory = new AircraftTurnsWebApplicationFactory();
        using var client = PerformanceClient(factory);
        const string date = "2299-01-01";

        var performance = await AirportPerformance(client, "MAN", date, date);

        Assert.Equal("MAN", performance.GetProperty("airportCode").GetString());
        Assert.Equal(date, performance.GetProperty("from").GetString());
        Assert.Equal(date, performance.GetProperty("to").GetString());
        Assert.Equal(0, performance.GetProperty("turnCount").GetInt32());
        Assert.Equal(JsonValueKind.Null, performance.GetProperty("averageTurnMinutes").ValueKind);
        Assert.Equal(0, performance.GetProperty("turnsMeetingSla").GetInt32());
        Assert.Equal(0, performance.GetProperty("turnsMissingSla").GetInt32());
        Assert.Equal(0, performance.GetProperty("slaCompliancePercentage").GetDouble());
        Assert.Empty(performance.GetProperty("dailyPerformance").EnumerateArray());
        Assert.Empty(performance.GetProperty("turns").EnumerateArray());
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
        await using var factory = new AircraftTurnsWebApplicationFactory();
        using var client = PerformanceClient(factory);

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
        await using var factory = new AircraftTurnsWebApplicationFactory();
        using var client = PerformanceClient(factory);
        await PublishTurns(factory,
            CompletedTurn("first", "MAN", from, "08:00:00", 40),
            CompletedTurn("second", "MAN", from, "09:00:00", 40));

        var performance = await AirportPerformance(client, "MAN", from, to);

        Assert.Equal(expectedTurnCount, performance.GetProperty("turnCount").GetInt32());
    }

    [Fact]
    public async Task api_returns_average_turn_time_for_one_airport()
    {
        await using var factory = new AircraftTurnsWebApplicationFactory();
        using var client = PerformanceClient(factory);
        const string date = "2202-01-01";
        await PublishTurns(factory,
            CompletedTurn("first", "MAN", date, "08:00:00", 40),
            CompletedTurn("second", "MAN", date, "09:00:00", 50));

        var performance = await AirportPerformance(client, "MAN", date, date);

        Assert.Equal(2, performance.GetProperty("turnCount").GetInt32());
        Assert.Equal(45, performance.GetProperty("averageTurnMinutes").GetDouble());
    }

    [Fact]
    public async Task api_returns_count_of_turns_that_meet_and_miss_sla_for_one_airport()
    {
        await using var factory = new AircraftTurnsWebApplicationFactory();
        using var client = PerformanceClient(factory);
        const string date = "2202-01-01";
        await PublishTurns(factory,
            CompletedTurn("first", "MAN", date, "08:00:00", 41),
            CompletedTurn("second", "MAN", date, "09:00:00", 42),
            CompletedTurn("third", "MAN", date, "10:00:00", 43));

        var performance = await AirportPerformance(client, "MAN", date, date);

        Assert.Equal(3, performance.GetProperty("turnCount").GetInt32());
        Assert.Equal(2, performance.GetProperty("turnsMeetingSla").GetInt32());
        Assert.Equal(1, performance.GetProperty("turnsMissingSla").GetInt32());
        Assert.Equal(Math.Round(2d / 3 * 100, 1),
            Math.Round(performance.GetProperty("slaCompliancePercentage").GetDouble(), 1));
    }

    [Fact]
    public async Task api_returns_daily_performance_summary_for_one_airport()
    {
        await using var factory = new AircraftTurnsWebApplicationFactory();
        using var client = PerformanceClient(factory);
        const string firstDate = "2202-01-01";
        const string secondDate = "2202-01-02";
        await PublishTurns(factory,
            CompletedTurn("first", "MAN", firstDate, "08:00:00", 40),
            CompletedTurn("second", "MAN", firstDate, "09:00:00", 50),
            CompletedTurn("third", "MAN", secondDate, "08:00:00", 42));

        var performance = await AirportPerformance(client, "MAN", firstDate, secondDate);

        Assert.Equal(3, performance.GetProperty("turnCount").GetInt32());
        AssertDailyPerformance(performance,
            new DailyPerformance(firstDate, 2, 45, 50),
            new DailyPerformance(secondDate, 1, 42, 100));
    }

    [Fact]
    public async Task api_returns_turns_for_one_airport()
    {
        await using var factory = new AircraftTurnsWebApplicationFactory();
        using var client = PerformanceClient(factory);
        const string date = "2202-01-01";
        await PublishTurns(factory,
            CompletedTurn("first", "MAN", date, "08:00:00", 40),
            CompletedTurn("second", "MAN", date, "09:00:00", 50));

        var performance = await AirportPerformance(client, "MAN", date, date);

        Assert.Equal(2, performance.GetProperty("turnCount").GetInt32());

        var turns = performance.GetProperty("turns").EnumerateArray().ToArray();
        var first = Assert.Single(turns, turn => turn.GetProperty("flightNumber").GetString() == "first");
        var second = Assert.Single(turns, turn => turn.GetProperty("flightNumber").GetString() == "second");

        AssertTurn(first, "2202-01-01T08:00:00", "2202-01-01T08:40:00", 40, true);
        AssertTurn(second, "2202-01-01T09:00:00", "2202-01-01T09:50:00", 50, false);
        var operation = Assert.Single(first.GetProperty("operations").EnumerateArray());
        Assert.Equal("aircraftCleaning", operation.GetProperty("eventType").GetString());
        Assert.Equal("2202-01-01T08:10:00", operation.GetProperty("startedAt").GetString());
        Assert.Equal("2202-01-01T08:10:00", operation.GetProperty("completedAt").GetString());
    }

    [Fact]
    public async Task api_returns_performance_summary_for_all_airports()
    {
        await using var factory = new AircraftTurnsWebApplicationFactory();
        using var client = PerformanceClient(factory);
        const string firstDate = "2202-01-01";
        const string secondDate = "2202-01-02";
        await PublishTurns(factory,
            CompletedTurn("man-1", "MAN", firstDate, "08:00:00", 40),
            CompletedTurn("man-2", "MAN", secondDate, "09:00:00", 50),
            CompletedTurn("lgw-1", "LGW", firstDate, "10:00:00", 35),
            CompletedTurn("lgw-2", "LGW", secondDate, "11:00:00", 45),
            CompletedTurn("brs-1", "BRS", "2202-01-03", "12:00:00", 40));

        var performance = await AllAirportPerformance(client, firstDate, secondDate);

        Assert.Equal(firstDate, performance.GetProperty("from").GetString());
        Assert.Equal(secondDate, performance.GetProperty("to").GetString());
        var airports = performance.GetProperty("airports").EnumerateArray().ToArray();
        Assert.Equal(2, airports.Length);
        var man = Assert.Single(airports, airport => airport.GetProperty("airportCode").GetString() == "MAN");
        var lgw = Assert.Single(airports, airport => airport.GetProperty("airportCode").GetString() == "LGW");
        Assert.False(man.TryGetProperty("turns", out _));
        Assert.False(lgw.TryGetProperty("turns", out _));
        AssertAirportSummary(man, 2, 45, 1, 1, 50);
        AssertAirportSummary(lgw, 2, 40, 1, 1, 50);
        AssertDailyPerformance(man,
            new DailyPerformance(firstDate, 1, 40, 100),
            new DailyPerformance(secondDate, 1, 50, 0));
        AssertDailyPerformance(lgw,
            new DailyPerformance(firstDate, 1, 35, 100),
            new DailyPerformance(secondDate, 1, 45, 0));
    }

    [Fact]
    public async Task api_returns_empty_airports_when_no_turns_match_the_date_range()
    {
        await using var factory = new AircraftTurnsWebApplicationFactory();
        using var client = PerformanceClient(factory);
        const string date = "2202-01-01";

        var performance = await AllAirportPerformance(client, date, date);

        Assert.Equal(date, performance.GetProperty("from").GetString());
        Assert.Equal(date, performance.GetProperty("to").GetString());
        Assert.Empty(performance.GetProperty("airports").EnumerateArray());
    }

    [Fact]
    public async Task api_returns_latest_performance_after_a_turn_is_added()
    {
        await using var factory = new AircraftTurnsWebApplicationFactory();
        using var client = PerformanceClient(factory);
        const string date = "2202-01-01";

        var initial = await AirportPerformance(client, "MAN", date, date);
        var initialAll = await AllAirportPerformance(client, date, date);
        Assert.Equal(0, initial.GetProperty("turnCount").GetInt32());
        Assert.Empty(initialAll.GetProperty("airports").EnumerateArray());

        await PublishTurns(factory, CompletedTurn("latest", "MAN", date, "08:00:00", 40));
        var updated = await AirportPerformance(client, "MAN", date, date);
        var updatedAll = await AllAirportPerformance(client, date, date);
        AssertAirportSummary(updated, 1, 40, 1, 0, 100);
        var airport = Assert.Single(updatedAll.GetProperty("airports").EnumerateArray());
        Assert.Equal("MAN", airport.GetProperty("airportCode").GetString());
        AssertAirportSummary(airport, 1, 40, 1, 0, 100);
        AssertDailyPerformance(airport, new DailyPerformance(date, 1, 40, 100));
    }

    private static HttpClient PerformanceClient(WebApplicationFactory<Program> factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });

    private static Task<JsonElement> AirportPerformance(
        HttpClient client, string airportCode, string from, string to) =>
        JsonResponse(client, $"/api/airports/{airportCode}/performance?from={from}&to={to}");

    private static Task<JsonElement> AllAirportPerformance(
        HttpClient client, string from, string to) =>
        JsonResponse(client, $"/api/airports/performance?from={from}&to={to}");

    private static async Task<JsonElement> JsonResponse(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static AircraftTurn CompletedTurn(
        string flightNumber, string airportCode, string date, string arrivalTime, int durationMinutes)
    {
        var startTime = DateTime.ParseExact(
            $"{date}T{arrivalTime}",
            "yyyy-MM-dd'T'HH:mm:ss",
            CultureInfo.InvariantCulture);
        var cleaningTime = startTime.AddMinutes(10);
        return new AircraftTurn(
            flightNumber,
            airportCode,
            startTime,
            startTime.AddMinutes(durationMinutes),
            [new AircraftTurnOperation("aircraftCleaning", cleaningTime, cleaningTime)]);
    }

    private static Task PublishTurns(
        WebApplicationFactory<Program> factory, params AircraftTurn[] turns)
    {
        var aircraftTurns = (List<AircraftTurn>)factory.Services.GetRequiredService<IReadOnlyList<AircraftTurn>>();
        aircraftTurns.AddRange(turns);
        return Task.CompletedTask;
    }

    private static void AssertAirportSummary(
        JsonElement airport, int turnCount, double average, int meeting, int missing, double percentage)
    {
        Assert.Equal(turnCount, airport.GetProperty("turnCount").GetInt32());
        Assert.Equal(average, airport.GetProperty("averageTurnMinutes").GetDouble());
        Assert.Equal(meeting, airport.GetProperty("turnsMeetingSla").GetInt32());
        Assert.Equal(missing, airport.GetProperty("turnsMissingSla").GetInt32());
        Assert.Equal(percentage, airport.GetProperty("slaCompliancePercentage").GetDouble());
    }

    private static void AssertProperties(JsonElement value, params string[] expected)
    {
        var actual = value.EnumerateObject().Select(property => property.Name).OrderBy(name => name);
        Assert.Equal(expected.OrderBy(name => name), actual);
    }

    private static void AssertCaseSensitivePerformance(JsonElement performance, string airportCode)
    {
        Assert.Equal(airportCode, performance.GetProperty("airportCode").GetString());
        var turn = Assert.Single(performance.GetProperty("turns").EnumerateArray());
        Assert.Equal(airportCode == "MAN" ? "upper" : "lower",
            turn.GetProperty("flightNumber").GetString());
        Assert.Equal(airportCode == "MAN" ? 0 : 1,
            performance.GetProperty("turnsMeetingSla").GetInt32());
    }

    private static void AssertDailyPerformance(JsonElement airport, params DailyPerformance[] expected)
    {
        var actual = airport.GetProperty("dailyPerformance").EnumerateArray()
            .Select(DailyPerformanceFromJson)
            .OrderBy(day => day.Date, StringComparer.Ordinal);
        Assert.Equal(expected.OrderBy(day => day.Date, StringComparer.Ordinal), actual);
    }

    private static (string? Code, int Target) AirportSla(JsonElement sla) =>
        (sla.GetProperty("airportCode").GetString(), sla.GetProperty("targetTurnMinutes").GetInt32());

    private static DailyPerformance DailyPerformanceFromJson(JsonElement day) =>
        new(
            day.GetProperty("date").GetString()!,
            day.GetProperty("turnCount").GetInt32(),
            day.GetProperty("averageTurnMinutes").GetDouble(),
            day.GetProperty("slaCompliancePercentage").GetDouble());

    private static void AssertTurn(
        JsonElement turn, string arrival, string departure, double duration, bool metSla)
    {
        Assert.Equal(arrival, turn.GetProperty("arrivalDateTime").GetString());
        Assert.Equal(departure, turn.GetProperty("departureDateTime").GetString());
        Assert.Equal(duration, turn.GetProperty("totalTurnMinutes").GetDouble());
        Assert.Equal(42, turn.GetProperty("slaTargetMinutes").GetInt32());
        Assert.Equal(metSla, turn.GetProperty("metSla").GetBoolean());
    }

    private sealed class TestAirports : IAirports
    {
        public List<string> RequestedAirportCodes { get; } = [];

        public Task<Airport?> Airport(string airportCode, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            RequestedAirportCodes.Add(airportCode);
            return Task.FromResult<Airport?>(airportCode == "MAN" ? new("MAN", 30) : null);
        }

        public Task<Airport[]> All(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult<Airport[]>([new("MAN", 30)]);
        }
    }

    private sealed class CaseSensitiveAirports : IAirports
    {
        public async Task<Airport?> Airport(string airportCode, CancellationToken cancellationToken)
        {
            var airports = await All(cancellationToken);
            return airports.FirstOrDefault(airport => airport.Code == airportCode);
        }

        public Task<Airport[]> All(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult<Airport[]>([new("MAN", 30), new("man", 60)]);
        }
    }

    private sealed record DailyPerformance(string Date, int TurnCount, double Average, double Percentage);
}
