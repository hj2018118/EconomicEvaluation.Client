using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EconomicEvaluation.Client.Configuration;
using EconomicEvaluation.Client.ViewModels;

namespace EconomicEvaluation.Client.Services.Logging;

public sealed class HttpLogSink : IClientLogSink
{
    private readonly ConfigSettings _settings;

    public HttpLogSink(ConfigSettings settings)
    {
        _settings = settings;
    }

    public async ValueTask WriteBatchAsync(IReadOnlyList<ClientLogEntry> entries, CancellationToken ct)
    {
        if (entries.Count == 0)
            return;

        var baseAddress = ServerEndpointResolver.GetServerBaseUri(_settings);
        var ingestPath = ServerEndpointResolver.NormalizePath(_settings.ClientLogIngestPath, "/api/client-logs");
        using var http = new HttpClient
        {
            BaseAddress = baseAddress,
            Timeout = TimeSpan.FromSeconds(5)
        };

        if (!string.IsNullOrWhiteSpace(UserSession.Token))
        {
            try
            {
                http.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", UserSession.Token);
            }
            catch
            {
            }
        }

        var json = JsonSerializer.Serialize(entries, new JsonSerializerOptions
        {
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        });

        using var content = new StringContent(json, Encoding.UTF8, "application/json");
        try
        {
            using var resp = await http.PostAsync(ingestPath, content, ct).ConfigureAwait(false);
            _ = resp.IsSuccessStatusCode;
        }
        catch
        {
        }
    }
}
