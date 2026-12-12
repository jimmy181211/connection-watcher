// Windows application support for ievent logger.
using ConnectionWatcher.Core.Models;

namespace ConnectionWatcher.Core.Logging;

/// <summary>
/// Define the event-history persistence boundary used by monitoring.
/// </summary>
public interface IEventLogger
{
    /// <summary>
    /// Append async.
    /// </summary>
    Task AppendAsync(
        ConnectionEvent connectionEvent,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// Append completion async.
    /// </summary>
    Task AppendCompletionAsync(
        ConnectionEvent connectionEvent,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// Read recent async.
    /// </summary>
    Task<IReadOnlyList<ConnectionEvent>> ReadRecentAsync(
        int maximumEntries = 2000,
        CancellationToken cancellationToken = default
    );
}
