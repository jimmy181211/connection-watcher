// TCP monitoring and process attribution: iprocess context provider.
using ConnectionWatcher.Core.Models;

namespace ConnectionWatcher.Core.Monitoring;

/// <summary>
/// Provide best-effort process attribution for observed TCP
/// connections.
/// </summary>
public interface IProcessContextProvider
{
    /// <summary>
    /// Share expensive system snapshots only within the current polling
    /// round.
    /// </summary>
    IProcessContextProvider CaptureSnapshot() => this;

    /// <summary>
    /// Read the owner, its parent chain, and related services.
    /// </summary>
    ProcessContext GetContext(int processId, string fallbackName, string? fallbackPath);
}
