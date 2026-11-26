using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Trace;
using Xunit;

namespace Workshop.Tests;

public sealed class TelemetryTests
{
    [Fact]
    public async Task DefaultsCaptureHttpAndDurableSpansAndCorrelatedStructuredLogsButNotHealthProbes()
    {
        var spans = new SpanCollector();
        var records = new LogCollector();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = Environments.Production
        });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.AddServiceDefaults();
        builder.Services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddProcessor(spans));
        builder.Logging.AddOpenTelemetry(logging => logging.AddProcessor(records));
        await using var app = builder.Build();
        app.MapDefaultEndpoints();
        app.MapGet("/exercise", (ILogger<TelemetryTests> logger) =>
        {
            using var source = new ActivitySource("Microsoft.DurableTask");
            using var activity = source.StartActivity("activity:Validate");
            logger.LogInformation("Validating order {OrderId}", "telemetry-order");
            return "done";
        });
        await app.StartAsync();
        try
        {
            using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
            foreach (var path in new[] { "/health", "/alive", "/exercise" })
            {
                using var response = await client.GetAsync(path);
                response.EnsureSuccessStatusCode();
            }
        }
        finally
        {
            await app.StopAsync();
        }

        var activitySpan = Assert.Single(spans.Items, span => span.OperationName == "activity:Validate");
        Assert.Contains(spans.Items, span => span.Kind == ActivityKind.Server && span.TraceId == activitySpan.TraceId);
        Assert.DoesNotContain(spans.Items, span => span.GetTagItem("url.path") is "/health" or "/alive");
        var record = Assert.Single(records.Items, item => item.OrderId == "telemetry-order");
        Assert.Equal(activitySpan.TraceId, record.TraceId);
    }

    private sealed class SpanCollector : BaseProcessor<Activity>
    {
        public ConcurrentBag<Activity> Items { get; } = [];

        public override void OnEnd(Activity data)
        {
            Items.Add(data);
        }
    }

    private sealed class LogCollector : BaseProcessor<LogRecord>
    {
        public ConcurrentBag<(ActivityTraceId TraceId, string? OrderId)> Items { get; } = [];

        public override void OnEnd(LogRecord data)
        {
            var order = data.Attributes?.FirstOrDefault(item => item.Key == "OrderId").Value?.ToString();
            Items.Add((data.TraceId, order));
        }
    }
}
