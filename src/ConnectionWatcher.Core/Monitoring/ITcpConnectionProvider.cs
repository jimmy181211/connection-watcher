// TCP monitoring and process attribution: itcp connection provider.
using ConnectionWatcher.Core.Models;

namespace ConnectionWatcher.Core.Monitoring;

/// <summary>
/// Supply one current TCP snapshot without coupling tracking to
/// native Windows APIs.
/// </summary>
public interface ITcpConnectionProvider
{
    /// <summary>
    /// Get connections.
    /// </summary>
    IReadOnlyList<TcpConnectionInfo> GetConnections();
}
