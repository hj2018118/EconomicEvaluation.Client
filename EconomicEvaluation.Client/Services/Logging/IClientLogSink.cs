using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace EconomicEvaluation.Client.Services.Logging;

public interface IClientLogSink
{
    ValueTask WriteBatchAsync(IReadOnlyList<ClientLogEntry> entries, CancellationToken ct);
}

