using System;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace EconomicEvaluation.Client.Services.Logging;

public static class ClientLogSanitizer
{
    private static readonly Regex BearerRegex = new Regex(@"Bearer\s+([A-Za-z0-9\-\._~\+/]+=*)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static ClientLogEntry Sanitize(ClientLogEntry entry)
    {
        entry.Message = SanitizeText(entry.Message);
        entry.Exception = SanitizeText(entry.Exception);
        entry.Data = SanitizeJson(entry.Data);
        return entry;
    }

    public static string? SanitizeText(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return text;

        return BearerRegex.Replace(text, "Bearer ***");
    }

    public static JsonObject? SanitizeJson(JsonObject? data)
    {
        if (data is null)
            return null;

        var clone = new JsonObject();
        foreach (var kv in data)
        {
            if (IsSecretKey(kv.Key))
            {
                clone[kv.Key] = "***";
                continue;
            }

            clone[kv.Key] = SanitizeNode(kv.Value);
        }

        return clone;
    }

    private static JsonNode? SanitizeNode(JsonNode? node)
    {
        if (node is null)
            return null;

        if (node is JsonValue v)
        {
            if (v.TryGetValue<string>(out var s))
            {
                return SanitizeText(s);
            }

            return node.DeepClone();
        }

        if (node is JsonObject obj)
        {
            var o = new JsonObject();
            foreach (var kv in obj)
            {
                if (IsSecretKey(kv.Key))
                {
                    o[kv.Key] = "***";
                    continue;
                }

                o[kv.Key] = SanitizeNode(kv.Value);
            }

            return o;
        }

        if (node is JsonArray arr)
        {
            var a = new JsonArray();
            foreach (var item in arr)
            {
                a.Add(SanitizeNode(item));
            }

            return a;
        }

        return node.DeepClone();
    }

    private static bool IsSecretKey(string key)
        => key.Equals("Authorization", StringComparison.OrdinalIgnoreCase)
           || key.Equals("Token", StringComparison.OrdinalIgnoreCase)
           || key.EndsWith("Token", StringComparison.OrdinalIgnoreCase)
           || key.EndsWith("ApiKey", StringComparison.OrdinalIgnoreCase)
           || key.EndsWith("Secret", StringComparison.OrdinalIgnoreCase);
}
