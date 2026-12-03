using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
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
        using var client = await PerformanceClient();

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
        using var client = await PerformanceClient();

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
        await ProcessTurnEvents(CompletedTurnEventsFor(
            flightNumber, airportCode, outsideDate, "08:00:00", "08:10:00", "08:40:00"));

        using var client = await PerformanceClient();
        var outside = await WaitForAirportTurns(client, airportCode, outsideDate, outsideDate, flightNumber);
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
        using var client = await PerformanceClient();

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

        await ProcessTurnEvents(turnEvents);
        using var client = await PerformanceClient();
        var performance = await WaitForAirportTurns(
            client, airportCode, from, to, flightNumber, secondFlightNumber);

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

        await ProcessTurnEvents(turnEvents);
        using var client = await PerformanceClient();
        var performance = await WaitForAirportTurns(
            client, airportCode, date, date, flightNumber, secondFlightNumber);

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

        await ProcessTurnEvents(turnEvents);
        using var client = await PerformanceClient();
        var performance = await WaitForAirportTurns(client, airportCode, date, date, flightNumbers);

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

        await ProcessTurnEvents(turnEvents);
        using var client = await PerformanceClient();
        var performance = await WaitForAirportTurns(
            client, airportCode, firstDateText, secondDateText, flightNumbers);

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

        await ProcessTurnEvents(turnEvents);
        using var client = await PerformanceClient();
        var performance = await WaitForAirportTurns(
            client, airportCode, date, date, flightNumber, secondFlightNumber);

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

        await ProcessTurnEvents(turnEvents);
        using var client = await PerformanceClient();
        var man = await WaitForAirportTurns(client, "MAN", firstDateText, secondDateText, flights[0], flights[1]);
        var lgw = await WaitForAirportTurns(client, "LGW", firstDateText, secondDateText, flights[2], flights[3]);
        var brs = await WaitForAirportTurns(client, "BRS", outsideDateText, outsideDateText, flights[4]);
        var snapshot = await WaitForAllAirportPerformance(
            client, firstDateText, secondDateText, (man, [flights[0], flights[1]]), (lgw, [flights[2], flights[3]]));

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

        Assert.Equal(firstDateText, snapshot.Performance.From);
        Assert.Equal(secondDateText, snapshot.Performance.To);
        foreach (var detail in snapshot.Details)
        {
            var summary = Assert.Single(
                snapshot.Performance.Airports,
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
        using var client = await PerformanceClient();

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
    public async Task api_returns_latest_performance_after_batch_processing()
    {
        const string airportCode = "MAN";
        const string date = "2202-01-10";
        var flightNumber = FlightNumber();
        using var client = await PerformanceClient();

        Assert.DoesNotContain(
            (await AirportPerformance(client, airportCode, date, date)).Turns,
            turn => turn.FlightNumber == flightNumber);

        await ProcessTurnEvents(CompletedTurnEventsFor(
            flightNumber, airportCode, date, "08:00:00", "08:10:00", "08:40:00"));
        var updated = await WaitForAirportTurns(client, airportCode, date, date, flightNumber);
        Assert.Equal(ExpectedTurn(flightNumber, date, "08:00:00", 40),
            Assert.Single(updated.Turns, turn => turn.FlightNumber == flightNumber));

        var performance = await AllAirportPerformance(client, date, date);
        var summary = Assert.Single(performance.Airports, airport => airport.AirportCode == airportCode);
        Assert.Equal(updated.TurnCount, summary.TurnCount);
    }

    [Fact]
    public async Task performance_polling_accepts_unrelated_turns()
    {
        const string date = "2202-01-01";
        var expected = ExpectedTurn("test-flight", date, "08:00:00", 40);
        var unrelated = ExpectedTurn("other-flight", date, "09:00:00", 50);
        var daily = new[] { new DailyPerformanceSummary(date, 2, 45, 50) };
        var detail = new AirportPerformanceResponse(
            "MAN", date, date, 2, 45, 1, 1, 50, daily, [expected, unrelated]);
        var summary = new AirportPerformanceSummary("MAN", 2, 45, 1, 1, 50, daily);
        var otherAirport = new AirportPerformanceSummary("LGW", 1, 30, 1, 0, 100, []);
        using var client = new HttpClient(new PerformanceResponseHandler(
            detail, new AllAirportPerformanceResponse(date, date, [summary, otherAirport])))
        {
            BaseAddress = new Uri("https://localhost")
        };

        var actual = await WaitForAirportTurns(client, "MAN", date, date, expected.FlightNumber);
        var allAirports = await AllAirportPerformance(client, date, date);

        Assert.Equal(2, actual.Turns.Length);
        Assert.Equal(expected, Assert.Single(actual.Turns, turn => turn.FlightNumber == expected.FlightNumber));
        Assert.Equal(unrelated, Assert.Single(actual.Turns, turn => turn.FlightNumber == unrelated.FlightNumber));
        Assert.Equal(2, Assert.Single(allAirports.Airports, airport => airport.AirportCode == "MAN").TurnCount);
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

    private static async Task ProcessTurnEvents(IEnumerable<TurnOperationEvent> turnEvents)
    {
        var projectPath = Environment.GetEnvironmentVariable("AIRCRAFT_TURNS_BATCH_PROCESSOR_PROJECT");
        if (string.IsNullOrWhiteSpace(projectPath))
        {
            throw new InvalidOperationException(
                "Set AIRCRAFT_TURNS_BATCH_PROCESSOR_PROJECT to the batch processor project to run these E2E tests.");
        }

        projectPath = Path.GetFullPath(projectPath);
        if (!File.Exists(projectPath))
        {
            throw new FileNotFoundException("The configured batch processor project was not found.", projectPath);
        }

        var inputPath = Path.Combine(Path.GetTempPath(), $"turn-events-{Guid.NewGuid():N}.json");
        await File.WriteAllTextAsync(inputPath, JsonSerializer.Serialize(turnEvents, SerializerOptions));
        try
        {
            var startInfo = new ProcessStartInfo("dotnet")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = Path.GetDirectoryName(projectPath)!
            };
            startInfo.ArgumentList.Add("run");
            startInfo.ArgumentList.Add("--no-launch-profile");
            startInfo.ArgumentList.Add("--project");
            startInfo.ArgumentList.Add(projectPath);
            startInfo.ArgumentList.Add("--");
            startInfo.ArgumentList.Add(inputPath);

            using var process = new Process { StartInfo = startInfo };
            if (!process.Start())
            {
                throw new InvalidOperationException("The batch processor process could not be started.");
            }

            var standardOutput = process.StandardOutput.ReadToEndAsync();
            var standardError = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                    await process.WaitForExitAsync();
                }

                throw new TimeoutException("The batch processor did not finish within two minutes.");
            }

            var output = await standardOutput;
            var error = await standardError;
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"The batch processor exited with code {process.ExitCode}.{Environment.NewLine}{output}{error}");
            }
        }
        finally
        {
            File.Delete(inputPath);
        }
    }

    private static async Task<HttpClient> PerformanceClient()
    {
        var baseAddress = Environment.GetEnvironmentVariable("AIRCRAFT_TURNS_PERFORMANCE_BASE_URL")
            ?? "https://localhost:7031";
        var client = new HttpClient { BaseAddress = new Uri(baseAddress, UriKind.Absolute) };
        var timeout = Stopwatch.StartNew();
        HttpRequestException? lastError = null;
        while (timeout.Elapsed < TimeSpan.FromSeconds(30))
        {
            try
            {
                using var response = await client.GetAsync("/api/airports/slas");
                return client;
            }
            catch (HttpRequestException exception)
            {
                lastError = exception;
                await Task.Delay(TimeSpan.FromMilliseconds(250));
            }
        }

        client.Dispose();
        throw new HttpRequestException("The performance API did not accept connections within 30 seconds.", lastError);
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

    private static async Task<AirportPerformanceResponse> WaitForAirportTurns(
        HttpClient client,
        string airportCode,
        string from,
        string to,
        params string[] flightNumbers)
    {
        var timeout = Stopwatch.StartNew();
        AirportPerformanceResponse? performance = null;
        while (timeout.Elapsed < TimeSpan.FromSeconds(30))
        {
            performance = await AirportPerformance(client, airportCode, from, to);
            if (flightNumbers.All(flightNumber => performance.Turns.Any(
                    turn => turn.FlightNumber == flightNumber)))
            {
                return performance;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(250));
        }

        throw new TimeoutException(
            $"Expected flights {JsonSerializer.Serialize(flightNumbers)} were not returned for {airportCode}. "
            + $"Received {JsonSerializer.Serialize(performance?.Turns)}.");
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

    private static async Task<AllAirportPerformanceSnapshot> WaitForAllAirportPerformance(
        HttpClient client,
        string from,
        string to,
        params (AirportPerformanceResponse Detail, string[] FlightNumbers)[] expected)
    {
        var timeout = Stopwatch.StartNew();
        AllAirportPerformanceResponse? performance = null;
        while (timeout.Elapsed < TimeSpan.FromSeconds(30))
        {
            performance = await AllAirportPerformance(client, from, to);
            var matches = true;
            var details = new List<AirportPerformanceResponse>();
            foreach (var airport in expected)
            {
                var detail = await AirportPerformance(client, airport.Detail.AirportCode, from, to);
                details.Add(detail);
                matches &= airport.FlightNumbers.All(flight =>
                        detail.Turns.Any(turn => turn.FlightNumber == flight))
                    && performance.Airports.Any(summary => AirportSummaryMatches(summary, detail));
            }

            if (matches)
            {
                return new AllAirportPerformanceSnapshot(performance, details);
            }

            await Task.Delay(TimeSpan.FromMilliseconds(250));
        }

        throw new TimeoutException(
            $"All-airport summaries did not match detailed responses. "
            + $"Expected {JsonSerializer.Serialize(expected)}; received {JsonSerializer.Serialize(performance)}.");
    }

    private static bool AirportSummaryMatches(
        AirportPerformanceSummary summary,
        AirportPerformanceResponse detail) =>
        summary.AirportCode == detail.AirportCode
        && summary.TurnCount == detail.TurnCount
        && summary.AverageTurnMinutes == detail.AverageTurnMinutes
        && summary.TurnsMeetingSla == detail.TurnsMeetingSla
        && summary.TurnsMissingSla == detail.TurnsMissingSla
        && summary.SlaCompliancePercentage == detail.SlaCompliancePercentage
        && summary.DailyPerformance.OrderBy(day => day.Date, StringComparer.Ordinal)
            .SequenceEqual(detail.DailyPerformance.OrderBy(day => day.Date, StringComparer.Ordinal));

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

    private sealed record AllAirportPerformanceSnapshot(
        AllAirportPerformanceResponse Performance,
        IReadOnlyList<AirportPerformanceResponse> Details);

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


    private sealed class PerformanceResponseHandler(
        AirportPerformanceResponse detail,
        AllAirportPerformanceResponse allAirports) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var json = request.RequestUri?.AbsolutePath == "/api/airports/performance"
                ? JsonSerializer.Serialize(allAirports, SerializerOptions)
                : JsonSerializer.Serialize(detail, SerializerOptions);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
        }
    }
}
