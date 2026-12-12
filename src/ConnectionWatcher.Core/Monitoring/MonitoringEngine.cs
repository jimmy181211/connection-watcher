// TCP monitoring and process attribution: monitoring engine.
using ConnectionWatcher.Core.Logging;
using ConnectionWatcher.Core.Models;

namespace ConnectionWatcher.Core.Monitoring;

/// <summary>
/// Coordinate polling, rule matching, attribution, event logging and
/// monitor shutdown.
/// </summary>
public sealed class MonitoringEngine : IAsyncDisposable
{
    private readonly ITcpConnectionProvider _provider;
    private readonly IEventLogger _logger;
    private readonly Func<IReadOnlyList<MonitoringRule>> _rulesProvider;
    private readonly IProcessContextProvider? _processContextProvider;
    private readonly ConnectionTracker _tracker = new();
    private readonly object _intervalGate = new();
    private TaskCompletionSource _intervalChanged = new(
        TaskCreationOptions.RunContinuationsAsynchronously
    );
    private TimeSpan _interval;
    private CancellationTokenSource? _cancellation;
    private Task? _worker;

    /// <summary>
    /// Initialize monitoring engine.
    /// </summary>
    public MonitoringEngine(
        ITcpConnectionProvider provider,
        IEventLogger logger,
        Func<IReadOnlyList<MonitoringRule>> rulesProvider,
        IProcessContextProvider? processContextProvider = null,
        TimeSpan? interval = null
    )
    {
        _provider = provider;
        _logger = logger;
        _rulesProvider = rulesProvider;
        _processContextProvider = processContextProvider;
        _interval = interval ?? TimeSpan.FromSeconds(1);
    }

    public event EventHandler<ConnectionEvent>? EventDetected;
    public event EventHandler<ConnectionEvent>? EventCompleted;
    public event EventHandler<Exception>? MonitoringError;
    public event EventHandler? MonitoringRecovered;

    public bool IsRunning => _worker is { IsCompleted: false };
    public TimeSpan Interval
    {
        // Read the interval under the same lock used by settings updates.
        get
        {
            lock (_intervalGate)
            {
                return _interval;
            }
        }
    }

    /// <summary>
    /// Wake the waiting worker after safely replacing the polling interval.
    /// </summary>
    public void UpdateInterval(TimeSpan interval)
    {
        if (interval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(interval));
        }

        TaskCompletionSource changed;
        lock (_intervalGate)
        {
            if (_interval == interval)
            {
                return;
            }

            _interval = interval;
            changed = _intervalChanged;
            _intervalChanged = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        changed.TrySetResult();
    }

    /// <summary>
    /// Start one polling worker only when an enabled rule exists.
    /// </summary>
    public void Start()
    {
        if (IsRunning)
        {
            return;
        }

        if (
            !_rulesProvider()
                .Any(
                    // Consider only monitoring rules currently enabled by the user.
                    rule =>
                    rule.Enabled
                )
        )
        {
            throw new InvalidOperationException("At least one enabled rule is required.");
        }

        _tracker.Reset();
        _cancellation = new CancellationTokenSource();
        _worker = Task.Run(
            // Run the monitor loop on the worker using its shutdown token.
            () => RunAsync(_cancellation.Token)
        );
    }

    /// <summary>
    /// Finish tracked connections before releasing the worker and its signals.
    /// </summary>
    public async Task StopAsync()
    {
        if (_cancellation is null || _worker is null)
        {
            return;
        }

        _cancellation.Cancel();
        try
        {
            await _worker.ConfigureAwait(false);
        }
        catch (OperationCanceledException) { }
        finally
        {
            try
            {
                foreach (ConnectionEvent connectionEvent in _tracker.CompleteAll())
                {
                    try
                    {
                        await _logger.AppendCompletionAsync(connectionEvent).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        MonitoringError?.Invoke(this, ex);
                    }

                    EventCompleted?.Invoke(this, connectionEvent);
                }
            }
            finally
            {
                _cancellation.Dispose();
                _cancellation = null;
                _worker = null;
                _tracker.Reset();
            }
        }
    }

    /// <summary>
    /// Poll, log transitions, and report recovery without duplicating
    /// connections.
    /// </summary>
    private async Task RunAsync(CancellationToken cancellationToken)
    {
        bool recoveringFromError = false;
        do
        {
            try
            {
                IReadOnlyList<TcpConnectionInfo> connections = _provider.GetConnections();
                ConnectionTrackingResult result = _tracker.Process(
                    connections,
                    _rulesProvider(),
                    DateTimeOffset.Now
                );
                IProcessContextProvider? snapshot = null;
                Dictionary<int, ProcessContext> contexts = [];
                foreach (ConnectionEvent connectionEvent in result.DetectedEvents)
                {
                    if (_processContextProvider is not null)
                    {
                        try
                        {
                            snapshot ??= _processContextProvider.CaptureSnapshot();
                            if (!contexts.TryGetValue(connectionEvent.ProcessId, out var context))
                            {
                                context = snapshot.GetContext(
                                    connectionEvent.ProcessId,
                                    connectionEvent.ProcessName,
                                    connectionEvent.ProcessPath
                                );
                                contexts.Add(connectionEvent.ProcessId, context);
                            }
                            connectionEvent.ApplyProcessContext(context);
                        }
                        catch
                        {
                            // Attribution is best-effort and must never stop
                            // monitoring.
                        }
                    }

                    await _logger
                        .AppendAsync(connectionEvent, cancellationToken)
                        .ConfigureAwait(false);
                    EventDetected?.Invoke(this, connectionEvent);
                }
                foreach (ConnectionEvent connectionEvent in result.CompletedEvents)
                {
                    await _logger
                        .AppendCompletionAsync(connectionEvent, cancellationToken)
                        .ConfigureAwait(false);
                    EventCompleted?.Invoke(this, connectionEvent);
                }

                if (recoveringFromError)
                {
                    recoveringFromError = false;
                    MonitoringRecovered?.Invoke(this, EventArgs.Empty);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                recoveringFromError = true;
                MonitoringError?.Invoke(this, ex);
            }
        } while (await WaitForNextPollAsync(cancellationToken).ConfigureAwait(false));
    }

    /// <summary>
    /// Wait for the next interval, a settings change, or monitoring
    /// shutdown.
    /// </summary>
    private async Task<bool> WaitForNextPollAsync(CancellationToken cancellationToken)
    {
        TimeSpan interval;
        Task intervalChanged;
        lock (_intervalGate)
        {
            interval = _interval;
            intervalChanged = _intervalChanged.Task;
        }
        using CancellationTokenSource waitCancellation =
            CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Task delay = Task.Delay(interval, waitCancellation.Token);
        await Task.WhenAny(delay, intervalChanged).ConfigureAwait(false);
        // Cancel the superseded timer immediately; completed signals need no disposal list.
        await waitCancellation.CancelAsync().ConfigureAwait(false);
        return !cancellationToken.IsCancellationRequested;
    }

    /// <summary>
    /// Stop asynchronous work and release the resources owned by this
    /// instance.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
    }
}
