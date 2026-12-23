using System;
using System.Text.Json.Nodes;

namespace EconomicEvaluation.Client.Services.Logging;

public sealed class ClientLogEntry
{
    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
    public string Level { get; set; } = "Info";
    public string Category { get; set; } = "app";
    public string Event { get; set; } = "";
    public string? Message { get; set; }
    public string? Exception { get; set; }
    public JsonObject? Data { get; set; }
    public string? TraceId { get; set; }
    public string? SessionId { get; set; }
    public string? Username { get; set; }
    public string? ProjectKey { get; set; }
    public string Platform { get; set; } = "";
}

