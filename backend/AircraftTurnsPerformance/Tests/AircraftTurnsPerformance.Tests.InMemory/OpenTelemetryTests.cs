using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.AspNetCore.Mvc.Testing;

namespace AircraftTurnsPerformance.Tests.InMemory;

[CollectionDefinition("OpenTelemetry environment", DisableParallelization = true)]
public sealed class OpenTelemetryEnvironmentCollection;

[Collection("OpenTelemetry environment")]
public sealed class OpenTelemetryTests
{
    [Fact]
    public async Task api_exports_request_traces_runtime_metrics_and_logs_to_otlp()
    {
        await using var collector = new OtlpCollector();
        using var environment = new TelemetryEnvironment(collector.Endpoint);
        await using var factory = new AircraftTurnsWebApplicationFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost")
        });

        using var response = await client.GetAsync("/api/airports/slas");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var exports = await collector.Exports.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Contains("aircraft-turns-test", exports.Traces);
        Assert.Contains("/api/airports/slas", exports.Traces);
        Assert.Contains("aircraft-turns-test", exports.Metrics);
        Assert.Contains("dotnet.", exports.Metrics);
        Assert.Contains("http.server.request.duration", exports.Metrics);
        Assert.Contains("aircraft-turns-test", exports.Logs);
    }

    [Fact]
    public async Task api_rejects_an_invalid_otlp_endpoint()
    {
        using var environment = new TelemetryEnvironment("not-a-url");
        await using var factory = new AircraftTurnsWebApplicationFactory();

        var exception = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());

        Assert.Contains("OTEL_EXPORTER_OTLP_ENDPOINT", exception.Message);
    }

    [Fact]
    public async Task api_exports_traces_using_a_signal_specific_endpoint()
    {
        await using var collector = new OtlpCollector();
        using var environment = new TelemetryEnvironment(null, $"{collector.Endpoint}/v1/traces");
        await using var factory = new AircraftTurnsWebApplicationFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost")
        });

        using var response = await client.GetAsync("/api/airports/slas");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var traces = await collector.Traces.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Contains("/api/airports/slas", traces);
    }

    private sealed class TelemetryEnvironment : IDisposable
    {
        private readonly Dictionary<string, string?> _originalValues;

        public TelemetryEnvironment(string? endpoint, string? tracesEndpoint = null)
        {
            var settings = new Dictionary<string, string?>
            {
                ["OTEL_EXPORTER_OTLP_ENDPOINT"] = endpoint,
                ["OTEL_EXPORTER_OTLP_PROTOCOL"] = "http/protobuf",
                ["OTEL_EXPORTER_OTLP_TRACES_ENDPOINT"] = tracesEndpoint,
                ["OTEL_EXPORTER_OTLP_METRICS_ENDPOINT"] = null,
                ["OTEL_EXPORTER_OTLP_LOGS_ENDPOINT"] = null,
                ["OTEL_EXPORTER_OTLP_TRACES_PROTOCOL"] = null,
                ["OTEL_EXPORTER_OTLP_METRICS_PROTOCOL"] = null,
                ["OTEL_EXPORTER_OTLP_LOGS_PROTOCOL"] = null,
                ["OTEL_SERVICE_NAME"] = "aircraft-turns-test",
                ["OTEL_SDK_DISABLED"] = null,
                ["OTEL_TRACES_SAMPLER"] = null,
                ["OTEL_METRIC_EXPORT_INTERVAL"] = "1000",
                ["OTEL_BSP_SCHEDULE_DELAY"] = "1000",
                ["OTEL_BLRP_SCHEDULE_DELAY"] = "1000"
            };
            _originalValues = settings.Keys.ToDictionary(name => name, Environment.GetEnvironmentVariable);
            foreach (var setting in settings)
            {
                Environment.SetEnvironmentVariable(setting.Key, setting.Value);
            }
        }

        public void Dispose()
        {
            foreach (var setting in _originalValues)
            {
                Environment.SetEnvironmentVariable(setting.Key, setting.Value);
            }
        }
    }

    private sealed class OtlpCollector : IAsyncDisposable
    {
        private readonly HttpListener _listener = new();
        private readonly TaskCompletionSource<ExportedSignals> _exports = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<string> _traces = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly Task _listenerTask;

        public OtlpCollector()
        {
            var socket = new TcpListener(IPAddress.Loopback, 0);
            socket.Start();
            var port = ((IPEndPoint)socket.LocalEndpoint).Port;
            socket.Stop();
            Endpoint = $"http://127.0.0.1:{port}";
            _listener.Prefixes.Add($"{Endpoint}/");
            _listener.Start();
            _listenerTask = Collect();
        }

        public string Endpoint { get; }
        public Task<ExportedSignals> Exports => _exports.Task;
        public Task<string> Traces => _traces.Task;

        public async ValueTask DisposeAsync()
        {
            _listener.Close();
            try
            {
                await _listenerTask;
            }
            catch (HttpListenerException) when (!_listener.IsListening)
            {
            }
            catch (ObjectDisposedException)
            {
            }
        }

        private async Task Collect()
        {
            var received = new Dictionary<string, string>();
            while (true)
            {
                var context = await _listener.GetContextAsync();
                using var buffer = new MemoryStream();
                await context.Request.InputStream.CopyToAsync(buffer);
                var path = context.Request.Url!.AbsolutePath;
                if (path is "/v1/traces" or "/v1/metrics" or "/v1/logs")
                {
                    received[path] = Encoding.UTF8.GetString(buffer.ToArray());
                    if (path == "/v1/traces")
                    {
                        _traces.TrySetResult(received[path]);
                    }
                }

                context.Response.StatusCode = 200;
                context.Response.ContentType = "application/x-protobuf";
                context.Response.Close();

                if (received.Count == 3)
                {
                    _exports.TrySetResult(new ExportedSignals(received["/v1/traces"], received["/v1/metrics"], received["/v1/logs"]));
                }
            }
        }
    }

    private sealed record ExportedSignals(string Traces, string Metrics, string Logs);
}
