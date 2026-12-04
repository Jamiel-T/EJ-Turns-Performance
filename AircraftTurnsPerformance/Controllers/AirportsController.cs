using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using AircraftTurnsPerformance.Contracts;
using AircraftTurnsPerformance.Domain;

namespace AircraftTurnsPerformance.Controllers;

[ApiController]
[Route("api/airports")]
public sealed class AirportsController : ControllerBase
{
    private const string InvalidDateFormatMessage = "from and to must be dates in YYYY-MM-DD format.";
    private readonly AirportTurns _airportTurns;
    private readonly AirportsPerformance _airportsPerformance;
    private readonly IAirports _airports;

    public AirportsController(
        AirportTurns airportTurns,
        AirportsPerformance airportsPerformance,
        IAirports airports)
    {
        _airportTurns = airportTurns;
        _airportsPerformance = airportsPerformance;
        _airports = airports;
    }

    /// <summary>Returns the configured airport SLA targets.</summary>
    /// <param name="cancellationToken">A token for cancelling the request.</param>
    /// <returns>The airport codes and their target turn times in minutes.</returns>
    [HttpGet("slas")]
    public async Task<ActionResult<AirportSlaApiContract[]>> Slas(CancellationToken cancellationToken)
    {
        var airports = await _airports.All(cancellationToken);

        return Ok(airports.Select(airport => new AirportSlaApiContract(airport)).ToArray());
    }

    /// <summary>Returns performance for airports with turns in the requested date range.</summary>
    /// <param name="from">The first airport-local date, in YYYY-MM-DD format.</param>
    /// <param name="to">The last airport-local date, in YYYY-MM-DD format.</param>
    /// <param name="cancellationToken">A token for cancelling the request.</param>
    /// <returns>Performance summaries, or a bad request if the dates are invalid or reversed.</returns>
    [HttpGet("performance")]
    public async Task<IActionResult> AllAirportPerformance(
        [FromQuery] string? from,
        [FromQuery] string? to,
        CancellationToken cancellationToken)
    {
        if (!(TryParseDate(from, out var fromDate)
            && TryParseDate(to, out var toDate)))
        {
            return BadRequest(InvalidDateFormatMessage);
        }

        if (fromDate > toDate)
        {
            return BadRequest("from must be earlier than or equal to to.");
        }

        var airportPerformance = await _airportsPerformance.ForDates(fromDate, toDate, cancellationToken);

        return Ok(new AirportPerformanceApiContract(fromDate, toDate, airportPerformance));
    }

    /// <summary>Returns performance for one airport over the requested date range.</summary>
    /// <param name="airportCode">The airport code to match.</param>
    /// <param name="from">The first airport-local date, in YYYY-MM-DD format.</param>
    /// <param name="to">The last airport-local date, in YYYY-MM-DD format.</param>
    /// <param name="cancellationToken">A token for cancelling the request.</param>
    /// <returns>The performance summary, a bad request for invalid dates, or not found for an unknown airport.</returns>
    [HttpGet("{airportCode}/performance")]
    public async Task<IActionResult> AirportPerformance(
        string airportCode,
        [FromQuery] string? from,
        [FromQuery] string? to,
        CancellationToken cancellationToken)
    {
        if (!(TryParseDate(from, out var fromDate)
            && TryParseDate(to, out var toDate)))
        {
            return BadRequest(InvalidDateFormatMessage);
        }

        if (fromDate > toDate)
        {
            return BadRequest("from must be earlier than or equal to to.");
        }

        var airportPerformance = await _airportTurns.Performance(
            airportCode,
            fromDate,
            toDate,
            cancellationToken);

        if (airportPerformance is null)
        {
            return NotFound();
        }

        return Ok(new AirportTurnsSummaryApiContract(airportPerformance));
    }

    private static bool TryParseDate(string? value, out DateOnly date) =>
        DateOnly.TryParseExact(
            value,
            "yyyy-MM-dd",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out date);
}
