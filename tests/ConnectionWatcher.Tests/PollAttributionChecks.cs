// Regression and timing checks for attribution shared within one polling round.
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using ConnectionWatcher.Core.Logging;
using ConnectionWatcher.Core.Models;
using ConnectionWatcher.Core.Monitoring;

/// <summary>
/// Verify poll-scoped reuse without carrying a PID cache into the
/// next round.
/// </summary>
internal static class PollAttributionChecks
{
    /// <summary>
    /// Observe two new connections per round and require fresh
    /// attribution next round.
    /// </summary>
    internal static async Task VerifyReuse()
    {
        var provider = new Connections();
        var context = new Contexts();
        var logger = new Logger();
        var rule = new MonitoringRule { Name = "all", Enabled = true };
        await using var engine = new MonitoringEngine(
            provider,
            logger,
            // Apply the event update to [rule].
            () => [rule],
            context,
            TimeSpan.FromMilliseconds(10)
        );
        engine.Start();
        await logger.Complete.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await engine.StopAsync();
        if (context.Captures != 2 || context.Reads != 2 || logger.Count != 4)
            throw new InvalidOperationException(
                $"Expected 2 snapshots/2 PID reads/4 events; got "
                    + $"{context.Captures}/{context.Reads}/{logger.Count}."
            );
    }

    /// <summary>
    /// Report native attribution costs for 50 connections owned by the
    /// same live process.
    /// </summary>
    internal static Task MeasureNativeReuse()
    {
        using var process = Process.GetCurrentProcess();
        var provider = new WindowsProcessContextProvider();
        provider.GetContext(process.Id, process.ProcessName, null);
        long allocated = GC.GetTotalAllocatedBytes();
        var watch = Stopwatch.StartNew();
        for (int index = 0; index < 50; index++)
            provider.GetContext(process.Id, process.ProcessName, null);
        watch.Stop();
        double repeatedMs = watch.Elapsed.TotalMilliseconds;
        long repeatedBytes = GC.GetTotalAllocatedBytes() - allocated;
        allocated = GC.GetTotalAllocatedBytes();
        watch.Restart();
        var snapshot = provider.CaptureSnapshot();
        var owner = snapshot.GetContext(process.Id, process.ProcessName, null);
        for (int index = 0; index < 50; index++)
            if (owner.Owner.ProcessId != process.Id)
                throw new InvalidOperationException("Attribution changed the connection owner.");
        watch.Stop();
        Console.WriteLine(
            $"PERF 50 same-PID connections: repeated={repeatedMs:F2}ms/{repeatedBytes}B; "
                + $"shared={watch.Elapsed.TotalMilliseconds:F2}ms/"
                + $"{GC.GetTotalAllocatedBytes() - allocated}B (synthetic native workload)"
        );
        return Task.CompletedTask;
    }

    /// <summary>
    /// Produce two new endpoints in each of two rounds with the same
    /// process identity.
    /// </summary>
    private sealed class Connections : ITcpConnectionProvider
    {
        private int polls;

        /// <summary>
        /// Keep the final snapshot stable so later polls add no extra
        /// events.
        /// </summary>
        public IReadOnlyList<TcpConnectionInfo> GetConnections()
        {
            int round = Math.Min(Interlocked.Increment(ref polls), 2);
            var result = new List<TcpConnectionInfo>();
            for (int index = 0; index < round * 2; index++)
                result.Add(
                    new(
                        IPAddress.Loopback,
                        10000 + index,
                        IPAddress.Loopback,
                        443,
                        TcpState.Established,
                        123,
                        "fixture",
                        null
                    )
                );
            return result;
        }
    }

    /// <summary>
    /// Count expensive boundaries separately from per-process detail
    /// reads.
    /// </summary>
    private sealed class Contexts : IProcessContextProvider
    {
        internal int Captures;
        internal int Reads;

        /// <summary>
        /// Count the start of a round containing new connections.
        /// </summary>
        public IProcessContextProvider CaptureSnapshot()
        {
            Interlocked.Increment(ref Captures);
            return this;
        }

        /// <summary>
        /// Return deterministic context so all connection records remain
        /// inspectable.
        /// </summary>
        public ProcessContext GetContext(int id, string name, string? path)
        {
            Interlocked.Increment(ref Reads);
            return new(new(id, name, path, null, null, null), [], []);
        }
    }

    /// <summary>
    /// Signal completion only after the engine has logged both rounds.
    /// </summary>
    private sealed class Logger : IEventLogger
    {
        internal int Count;
        internal readonly TaskCompletionSource Complete = new(
            TaskCreationOptions.RunContinuationsAsynchronously
        );

        /// <summary>
        /// Count detected events, notifying the test after four records.
        /// </summary>
        public Task AppendAsync(
            ConnectionEvent entry,
            CancellationToken cancellationToken = default
        )
        {
            if (Interlocked.Increment(ref Count) == 4)
                Complete.TrySetResult();
            return Task.CompletedTask;
        }

        /// <summary>
        /// Ignore completion writes after the test explicitly stops its
        /// engine.
        /// </summary>
        public Task AppendCompletionAsync(
            ConnectionEvent entry,
            CancellationToken cancellationToken = default
        ) => Task.CompletedTask;

        /// <summary>
        /// Expose no historical events in this isolated polling fixture.
        /// </summary>
        public Task<IReadOnlyList<ConnectionEvent>> ReadRecentAsync(
            int maximumEntries = 2000,
            CancellationToken cancellationToken = default
        ) => Task.FromResult<IReadOnlyList<ConnectionEvent>>([]);
    }
}
