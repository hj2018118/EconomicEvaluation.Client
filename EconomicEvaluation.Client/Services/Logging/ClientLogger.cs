using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using EconomicEvaluation.Client.Configuration;

namespace EconomicEvaluation.Client.Services.Logging;

public static class ClientLogger
{
    private static readonly object Sync = new();
    private static Channel<ClientLogEntry>? _channel;
    private static Task? _worker;
    private static List<IClientLogSink>? _sinks;
    private static string? _platform;

    public static void EnsureInitialized()
    {
        if (_worker != null)
            return;

        lock (Sync)
        {
            if (_worker != null)
                return;

            var settings = ConfigManager.Settings;
            if (!settings.ClientLogEnabled)
                return;

            _platform = OperatingSystem.IsBrowser() ? "Browser" : "Desktop";
            _sinks = new List<IClientLogSink>();

            if (!OperatingSystem.IsBrowser())
            {
                _sinks.Add(new FileLogSink(settings));
            }

            if (settings.ClientLogUploadEnabled)
            {
                _sinks.Add(new HttpLogSink(settings));
            }

            if (_sinks.Count == 0)
                return;

            _channel = Channel.CreateUnbounded<ClientLogEntry>(new UnboundedChannelOptions
            {
                AllowSynchronousContinuations = false,
                SingleReader = true,
                SingleWriter = false
            });

            _worker = Task.Run(ProcessAsync);
        }
    }

    public static void Info(string evt, string? message = null, JsonObject? data = null, string? category = null, string? traceId = null, string? sessionId = null, string? username = null, string? projectKey = null)
        => Enqueue(Create("Info", evt, message, null, data, category, traceId, sessionId, username, projectKey));

    public static void Warn(string evt, string? message = null, JsonObject? data = null, string? category = null, string? traceId = null, string? sessionId = null, string? username = null, string? projectKey = null)
        => Enqueue(Create("Warn", evt, message, null, data, category, traceId, sessionId, username, projectKey));

    public static void Error(string evt, Exception? ex, string? message = null, JsonObject? data = null, string? category = null, string? traceId = null, string? sessionId = null, string? username = null, string? projectKey = null)
        => Enqueue(Create("Error", evt, message, ex, data, category, traceId, sessionId, username, projectKey));

    private static ClientLogEntry Create(string level, string evt, string? message, Exception? ex, JsonObject? data, string? category, string? traceId, string? sessionId, string? username, string? projectKey)
    {
        return ClientLogSanitizer.Sanitize(new ClientLogEntry
        {
            TimestampUtc = DateTime.UtcNow,
            Level = level,
            Category = string.IsNullOrWhiteSpace(category) ? "app" : category!,
            Event = evt ?? "",
            Message = message,
            Exception = ex?.ToString(),
            Data = data,
            TraceId = traceId,
            SessionId = sessionId,
            Username = username,
            ProjectKey = projectKey,
            Platform = _platform ?? (OperatingSystem.IsBrowser() ? "Browser" : "Desktop")
        });
    }

    private static void Enqueue(ClientLogEntry entry)
    {
        try
        {
            EnsureInitialized();
            var ch = _channel;
            if (ch == null)
                return;

            ch.Writer.TryWrite(entry);
        }
        catch
        {
        }
    }

    private static async Task ProcessAsync()
    {
        var reader = _channel!.Reader;
        var sinks = _sinks!;
        var settings = ConfigManager.Settings;
        var batchSize = settings.ClientLogUploadBatchSize <= 0 ? 20 : settings.ClientLogUploadBatchSize;
        var flushDelay = TimeSpan.FromMilliseconds(250);
        var buffer = new List<ClientLogEntry>(batchSize);
        var nextFlush = DateTime.UtcNow + flushDelay;

        while (await reader.WaitToReadAsync().ConfigureAwait(false))
        {
            while (reader.TryRead(out var entry))
            {
                buffer.Add(entry);
                if (buffer.Count >= batchSize)
                    break;
            }

            var now = DateTime.UtcNow;
            if (buffer.Count > 0 && (buffer.Count >= batchSize || now >= nextFlush))
            {
                await FlushAsync(sinks, buffer).ConfigureAwait(false);
                buffer.Clear();
                nextFlush = DateTime.UtcNow + flushDelay;
            }

            if (buffer.Count == 0)
            {
                var delay = nextFlush - DateTime.UtcNow;
                if (delay > TimeSpan.Zero)
                {
                    try
                    {
                        await Task.Delay(delay).ConfigureAwait(false);
                    }
                    catch
                    {
                    }
                }
            }
        }
    }

    private static async ValueTask FlushAsync(List<IClientLogSink> sinks, List<ClientLogEntry> batch)
    {
        foreach (var sink in sinks)
        {
            try
            {
                await sink.WriteBatchAsync(batch, CancellationToken.None).ConfigureAwait(false);
            }
            catch
            {
            }
        }
    }

    public static string ToJsonLine(ClientLogEntry entry)
    {
        var json = JsonSerializer.Serialize(entry, new JsonSerializerOptions
        {
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        });
        return json + "\n";
    }
}

