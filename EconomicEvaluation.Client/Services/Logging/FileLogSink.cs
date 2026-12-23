using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using EconomicEvaluation.Client.Configuration;

namespace EconomicEvaluation.Client.Services.Logging;

public sealed class FileLogSink : IClientLogSink
{
    private readonly ConfigSettings _settings;
    private readonly Encoding _encoding = new UTF8Encoding(false);

    public FileLogSink(ConfigSettings settings)
    {
        _settings = settings;
    }

    public ValueTask WriteBatchAsync(IReadOnlyList<ClientLogEntry> entries, CancellationToken ct)
    {
        try
        {
            foreach (var entry in entries)
            {
                if (ct.IsCancellationRequested)
                    break;

                WriteEntry(entry);
            }
        }
        catch
        {
        }

        return ValueTask.CompletedTask;
    }

    private void WriteEntry(ClientLogEntry entry)
    {
        var maxBytes = _settings.ClientLogMaxFileBytes <= 0 ? 10 * 1024 * 1024 : _settings.ClientLogMaxFileBytes;
        var maxCount = _settings.ClientLogMaxFileCount <= 0 ? 20 : _settings.ClientLogMaxFileCount;
        var dir = Services.RuntimeOutputPaths.GetClientLogsDirectory(entry.ProjectKey);
        var filePath = Path.Combine(dir, "client.log.jsonl");

        TryRotate(filePath, maxBytes, maxCount);

        var line = ClientLogger.ToJsonLine(entry);
        File.AppendAllText(filePath, line, _encoding);
    }

    private static void TryRotate(string filePath, int maxBytes, int maxCount)
    {
        try
        {
            var fi = new FileInfo(filePath);
            if (!fi.Exists)
                return;

            if (fi.Length < maxBytes)
                return;

            var dir = fi.DirectoryName;
            if (string.IsNullOrWhiteSpace(dir))
                return;

            var baseName = Path.Combine(dir, "client.log");
            var oldest = $"{baseName}.{maxCount}.jsonl";
            if (File.Exists(oldest))
                File.Delete(oldest);

            for (var i = maxCount - 1; i >= 1; i--)
            {
                var src = $"{baseName}.{i}.jsonl";
                if (!File.Exists(src))
                    continue;

                var dest = $"{baseName}.{i + 1}.jsonl";
                File.Move(src, dest, true);
            }

            File.Move(filePath, $"{baseName}.1.jsonl", true);
        }
        catch
        {
        }
    }
}

