// Windows application support for tcp connection info.
using System.Net;
using System.Net.NetworkInformation;

namespace ConnectionWatcher.Core.Models;

/// <summary>
/// Represent one TCP table row with endpoints, state and owning
/// process ID.
/// </summary>
public sealed record TcpConnectionInfo(
    IPAddress LocalAddress,
    int LocalPort,
    IPAddress RemoteAddress,
    int RemotePort,
    TcpState State,
    int ProcessId,
    string ProcessName,
    string? ProcessPath
)
{
    public ConnectionKey Key =>
        new(LocalAddress.ToString(), LocalPort, RemoteAddress.ToString(), RemotePort, ProcessId);
}

/// <summary>
/// Identify a connection consistently across successive TCP
/// snapshots.
/// </summary>
public readonly record struct ConnectionKey(
    string LocalAddress,
    int LocalPort,
    string RemoteAddress,
    int RemotePort,
    int ProcessId
);
