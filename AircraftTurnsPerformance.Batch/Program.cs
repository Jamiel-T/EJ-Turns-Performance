using System.Text.Json;
using AircraftTurnsPerformance.Batch;

if (args.Length != 1)
{
    Console.Error.WriteLine("Usage: AircraftTurnsPerformance.Batch <turn-events.json>");
    return 1;
}

await using var input = File.OpenRead(args[0]);
var turns = await new AircraftTurnProcessor(Console.Error).ProcessAsync(input);
await JsonSerializer.SerializeAsync(
    Console.OpenStandardOutput(),
    turns,
    new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
await Console.Out.WriteLineAsync();
return 0;
