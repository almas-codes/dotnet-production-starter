using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry.Trace;

namespace ProductionStarter.IntegrationTests;

[Collection("Database")]
public class TelemetryTests
{
    private readonly CustomWebApplicationFactory _factory;

    public TelemetryTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Request_ProducesServerSpanDatabaseSpanRequestMetricAndRequestId()
    {
        // Arrange
        _factory.Services.GetService<TracerProvider>().Should().NotBeNull();

        var activities = new ConcurrentBag<Activity>();
        var durations = new ConcurrentBag<double>();

        using var activityListener = new ActivityListener
        {
            ShouldListenTo = source => source.Name is "Microsoft.AspNetCore" or "Npgsql",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activities.Add
        };
        ActivitySource.AddActivityListener(activityListener);

        using var meterListener = new MeterListener();
        meterListener.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter.Name == "Microsoft.AspNetCore.Hosting" && instrument.Name == "http.server.request.duration")
                listener.EnableMeasurementEvents(instrument);
        };
        meterListener.SetMeasurementEventCallback<double>((_, value, _, _) => durations.Add(value));
        meterListener.Start();

        var client = _factory.CreateClient();

        // Act: a GET runs a Dapper query, so it produces a database span as well
        var response = await client.GetAsync($"/api/orders/{Guid.NewGuid()}");

        // Assert
        activities.Should().Contain(a => a.Source.Name == "Microsoft.AspNetCore" && a.Kind == ActivityKind.Server);
        activities.Should().Contain(a => a.Source.Name == "Npgsql");
        durations.Should().NotBeEmpty();
        response.Headers.Contains("X-Request-Id").Should().BeTrue();
    }
}
