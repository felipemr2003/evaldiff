using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Globalization;
using EvalDiff.Application.Telemetry;

namespace EvalDiff.Infrastructure.Telemetry;

/// <summary>
/// OpenTelemetry GenAI Semantic Conventions (gen_ai.*) instrumentation built on .NET 10 BCL
/// ActivitySource + Meter (zero heavy SDK dependencies, 100% OTLP/Prometheus compatible).
/// </summary>
public sealed class GenAiTelemetry : IDisposable
{
    public const string SourceName = "EvalDiff.GenAI";
    public const string Version = "3.2.0";

    private readonly ActivitySource _activitySource = new(SourceName, Version);
    private readonly Meter _meter = new(SourceName, Version);
    private readonly Counter<long> _tokenUsageCounter;
    private readonly Histogram<double> _operationDurationHistogram;
    private readonly Counter<long> _requestCounter;
    private readonly Counter<double> _costUsdCounter;
    private readonly Histogram<double> _rateLimitWaitHistogram;

    // Eagerly accepts optional collector so ActivityListener is always attached before request #1.
    public GenAiTelemetry(IGenAiTelemetryCollector? collector = null)
    {
        _ = collector;

        _tokenUsageCounter = _meter.CreateCounter<long>(
            "gen_ai.client.token.usage",
            unit: "{token}",
            description: "Number of input and output tokens consumed by LLM calls.");

        _operationDurationHistogram = _meter.CreateHistogram<double>(
            "gen_ai.client.operation.duration",
            unit: "s",
            description: "Duration of LLM client operations in seconds.");

        _requestCounter = _meter.CreateCounter<long>(
            "evaldiff.gen_ai.requests",
            unit: "{request}",
            description: "Total LLM provider requests by outcome.");

        _costUsdCounter = _meter.CreateCounter<double>(
            "evaldiff.gen_ai.cost_usd",
            unit: "USD",
            description: "Accumulated FinOps USD cost across LLM provider calls.");

        _rateLimitWaitHistogram = _meter.CreateHistogram<double>(
            "evaldiff.rate_limit.wait_ms",
            unit: "ms",
            description: "Token-bucket throttling wait time in milliseconds.");
    }

    public static string MapGenAiSystem(string providerName) =>
        providerName.Trim().ToLowerInvariant() switch
        {
            "gemini" => "gcp.gemini",
            "openai" => "openai",
            "bedrock" => "aws.bedrock",
            "fake" => "evaldiff.fake",
            var other => other
        };

    public Activity? StartChatSpan(string providerName, string modelName, double temperature)
    {
        var system = MapGenAiSystem(providerName);
        var activity = _activitySource.StartActivity($"chat {modelName}", ActivityKind.Client);
        if (activity is null)
        {
            return null;
        }

        activity.SetTag("gen_ai.operation.name", "chat");
        activity.SetTag("gen_ai.system", system);
        activity.SetTag("gen_ai.request.model", modelName);
        activity.SetTag("gen_ai.request.temperature", Math.Round(temperature, 4));
        return activity;
    }

    public void RecordCompletion(
        Activity? activity,
        string providerName,
        string modelName,
        int inputTokens,
        int outputTokens,
        decimal costUsd,
        double durationSeconds,
        double rateLimitWaitMs,
        bool safetyBlocked)
    {
        var system = MapGenAiSystem(providerName);

        if (activity is not null)
        {
            activity.SetTag("gen_ai.usage.input_tokens", inputTokens);
            activity.SetTag("gen_ai.usage.output_tokens", outputTokens);
            activity.SetTag("evaldiff.cost_usd", costUsd);
            activity.SetTag("evaldiff.rate_limit.wait_ms", Math.Round(rateLimitWaitMs, 2));
            activity.SetTag("evaldiff.safety_blocked", safetyBlocked);
            activity.SetStatus(ActivityStatusCode.Ok);
        }

        _tokenUsageCounter.Add(inputTokens,
            new KeyValuePair<string, object?>("gen_ai.system", system),
            new KeyValuePair<string, object?>("gen_ai.request.model", modelName),
            new KeyValuePair<string, object?>("gen_ai.token.type", "input"));

        _tokenUsageCounter.Add(outputTokens,
            new KeyValuePair<string, object?>("gen_ai.system", system),
            new KeyValuePair<string, object?>("gen_ai.request.model", modelName),
            new KeyValuePair<string, object?>("gen_ai.token.type", "output"));

        _operationDurationHistogram.Record(Math.Max(0.0, durationSeconds),
            new KeyValuePair<string, object?>("gen_ai.system", system),
            new KeyValuePair<string, object?>("gen_ai.request.model", modelName));

        _requestCounter.Add(1,
            new KeyValuePair<string, object?>("gen_ai.system", system),
            new KeyValuePair<string, object?>("gen_ai.request.model", modelName),
            new KeyValuePair<string, object?>("evaldiff.status", safetyBlocked ? "blocked" : "ok"));

        if (costUsd > 0m)
        {
            _costUsdCounter.Add((double)costUsd,
                new KeyValuePair<string, object?>("gen_ai.system", system),
                new KeyValuePair<string, object?>("gen_ai.request.model", modelName));
        }

        if (rateLimitWaitMs > 0.0)
        {
            _rateLimitWaitHistogram.Record(rateLimitWaitMs,
                new KeyValuePair<string, object?>("gen_ai.system", system));
        }
    }

    public void RecordError(
        Activity? activity,
        string providerName,
        string modelName,
        Exception ex,
        double durationSeconds,
        double rateLimitWaitMs)
    {
        var system = MapGenAiSystem(providerName);
        var errorType = ex.GetType().Name;

        if (activity is not null)
        {
            activity.SetTag("evaldiff.rate_limit.wait_ms", Math.Round(rateLimitWaitMs, 2));
            // Never record raw ex.Message on spans (protects against upstream key/ARN echoes or canary leakage).
            activity.SetTag("error.type", errorType);
            activity.SetStatus(ActivityStatusCode.Error, errorType);
        }

        _operationDurationHistogram.Record(Math.Max(0.0, durationSeconds),
            new KeyValuePair<string, object?>("gen_ai.system", system),
            new KeyValuePair<string, object?>("gen_ai.request.model", modelName));

        _requestCounter.Add(1,
            new KeyValuePair<string, object?>("gen_ai.system", system),
            new KeyValuePair<string, object?>("gen_ai.request.model", modelName),
            new KeyValuePair<string, object?>("evaldiff.status", "error"));
    }

    public void Dispose()
    {
        _activitySource.Dispose();
        _meter.Dispose();
    }
}

/// <summary>
/// Bounded 50-span circular ring buffer fed by System.Diagnostics.ActivityListener for live inspection
/// via GET /api/v1/telemetry/summary with zero PII/prompt capture and bounded memory (~25 KB).
/// </summary>
public sealed class GenAiTelemetryCollector : IGenAiTelemetryCollector, IDisposable
{
    public const int RingCapacity = 50;

    private readonly Lock _lock = new();
    private readonly GenAiSpanSnapshot?[] _ring = new GenAiSpanSnapshot?[RingCapacity];
    private readonly ActivityListener _listener;

    private int _writeIndex;
    private int _count;
    private long _totalRequests;
    private long _totalInputTokens;
    private long _totalOutputTokens;
    private decimal _totalCostUsd;
    private long _totalSafetyBlocks;
    private long _totalErrors;
    private double _totalDurationMs;
    private double _totalRateLimitWaitMs;

    public GenAiTelemetryCollector()
    {
        _listener = new ActivityListener
        {
            ShouldListenTo = source => string.Equals(source.Name, GenAiTelemetry.SourceName, StringComparison.Ordinal),
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = OnActivityStopped
        };

        ActivitySource.AddActivityListener(_listener);
    }

    public GenAiTelemetrySnapshot GetSnapshot()
    {
        lock (_lock)
        {
            var spans = new List<GenAiSpanSnapshot>(_count);
            for (var i = 0; i < _count; i++)
            {
                // Walk newest-first
                var idx = (_writeIndex - 1 - i + RingCapacity) % RingCapacity;
                var item = _ring[idx];
                if (item is not null)
                {
                    spans.Add(item);
                }
            }

            var avgDuration = _totalRequests > 0
                ? Math.Round(_totalDurationMs / _totalRequests, 1)
                : 0.0;

            return new GenAiTelemetrySnapshot(
                SourceName: GenAiTelemetry.SourceName,
                Version: GenAiTelemetry.Version,
                Totals: new GenAiTotalsSnapshot(
                    TotalRequests: _totalRequests,
                    TotalInputTokens: _totalInputTokens,
                    TotalOutputTokens: _totalOutputTokens,
                    TotalCostUsd: Math.Round(_totalCostUsd, 8, MidpointRounding.AwayFromZero),
                    TotalSafetyBlocks: _totalSafetyBlocks,
                    TotalErrors: _totalErrors,
                    AverageDurationMs: avgDuration,
                    TotalRateLimitWaitMs: Math.Round(_totalRateLimitWaitMs, 1)),
                RecentSpans: spans);
        }
    }

    private void OnActivityStopped(Activity activity)
    {
        var opName = ReadStringTag(activity, "gen_ai.operation.name") ?? "chat";
        var system = ReadStringTag(activity, "gen_ai.system") ?? "unknown";
        var model = ReadStringTag(activity, "gen_ai.request.model") ?? "unknown";
        var temperature = ReadDoubleTag(activity, "gen_ai.request.temperature");
        var inputTokens = ReadIntTag(activity, "gen_ai.usage.input_tokens");
        var outputTokens = ReadIntTag(activity, "gen_ai.usage.output_tokens");
        var costUsd = ReadDecimalTag(activity, "evaldiff.cost_usd");
        var rateLimitWaitMs = ReadDoubleTag(activity, "evaldiff.rate_limit.wait_ms");
        var safetyBlocked = ReadBoolTag(activity, "evaldiff.safety_blocked");
        var errorType = ReadStringTag(activity, "error.type");
        var isError = activity.Status == ActivityStatusCode.Error || !string.IsNullOrWhiteSpace(errorType);
        var durationMs = Math.Round(Math.Max(0.0, activity.Duration.TotalMilliseconds), 2);

        var span = new GenAiSpanSnapshot(
            TraceId: activity.TraceId.ToString(),
            SpanId: activity.SpanId.ToString(),
            OperationName: opName,
            GenAiSystem: system,
            Model: model,
            Temperature: temperature,
            InputTokens: inputTokens,
            OutputTokens: outputTokens,
            CostUsd: costUsd,
            RateLimitWaitMs: rateLimitWaitMs,
            DurationMs: durationMs,
            SafetyBlocked: safetyBlocked,
            Status: isError ? "Error" : (safetyBlocked ? "Blocked" : "Ok"),
            ErrorType: errorType,
            TimestampUtc: new DateTimeOffset(DateTime.SpecifyKind(activity.StartTimeUtc, DateTimeKind.Utc)));

        lock (_lock)
        {
            _ring[_writeIndex] = span;
            _writeIndex = (_writeIndex + 1) % RingCapacity;
            if (_count < RingCapacity) _count++;

            _totalRequests++;
            _totalInputTokens += inputTokens;
            _totalOutputTokens += outputTokens;
            _totalCostUsd += costUsd;
            if (safetyBlocked) _totalSafetyBlocks++;
            if (isError) _totalErrors++;
            _totalDurationMs += durationMs;
            _totalRateLimitWaitMs += rateLimitWaitMs;
        }
    }

    private static string? ReadStringTag(Activity activity, string key) =>
        activity.GetTagItem(key)?.ToString();

    private static int ReadIntTag(Activity activity, string key)
    {
        var raw = activity.GetTagItem(key);
        return raw switch
        {
            int i => i,
            long l => (int)Math.Clamp(l, 0, int.MaxValue),
            string s when int.TryParse(s, CultureInfo.InvariantCulture, out var parsed) => parsed,
            _ => 0
        };
    }

    private static double ReadDoubleTag(Activity activity, string key)
    {
        var raw = activity.GetTagItem(key);
        return raw switch
        {
            double d when double.IsFinite(d) => d,
            float f when float.IsFinite(f) => f,
            int i => i,
            decimal m => (double)m,
            string s when double.TryParse(s, CultureInfo.InvariantCulture, out var parsed) && double.IsFinite(parsed) => parsed,
            _ => 0.0
        };
    }

    private static decimal ReadDecimalTag(Activity activity, string key)
    {
        var raw = activity.GetTagItem(key);
        return raw switch
        {
            decimal m => m,
            double d when double.IsFinite(d) => Math.Round((decimal)d, 8, MidpointRounding.AwayFromZero),
            string s when decimal.TryParse(s, CultureInfo.InvariantCulture, out var parsed) => parsed,
            _ => 0m
        };
    }

    private static bool ReadBoolTag(Activity activity, string key) =>
        activity.GetTagItem(key) is true;

    public void Dispose() => _listener.Dispose();
}
