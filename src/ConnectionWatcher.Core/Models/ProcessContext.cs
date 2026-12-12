// Windows application support for process context.
namespace ConnectionWatcher.Core.Models;

/// <summary>
/// Record executable metadata for one process in the attributed
/// parent chain.
/// </summary>
public sealed record ProcessSnapshot(
    int ProcessId,
    string ProcessName,
    string? ProcessPath,
    string? ProductName,
    string? CompanyName,
    string? FileDescription
);

/// <summary>
/// Record the name and state of a Windows service hosted by a
/// process.
/// </summary>
public sealed record WindowsServiceSnapshot(int ProcessId, string ServiceName, string DisplayName);

/// <summary>
/// Collect best-effort executable, parent-process and service
/// attribution for a PID.
/// </summary>
public sealed record ProcessContext(
    ProcessSnapshot Owner,
    IReadOnlyList<ProcessSnapshot> ParentProcesses,
    IReadOnlyList<WindowsServiceSnapshot> RelatedServices
);
