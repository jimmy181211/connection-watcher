// Regression fixtures for program.
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using ConnectionWatcher.Core.Configuration;
using ConnectionWatcher.Core.Logging;
using ConnectionWatcher.Core.Models;
using ConnectionWatcher.Core.Monitoring;
using ConnectionWatcher.Core.Rules;

List<(string Name, Func<Task> Run)> tests =
[
    ("Attribution is shared only within its polling round", PollAttributionChecks.VerifyReuse),
    ("Native attribution reuse timings", PollAttributionChecks.MeasureNativeReuse),
    ("Port range parsing", TestPortRange),
    ("Exact connection rule matching", TestRuleMatching),
    ("Local listener matching", TestListenerMatching),
    ("Rule validation", TestValidation),
    ("Ongoing connection is logged once", TestOngoingConnectionDeduplication),
    ("Connection completion reports observed duration", TestConnectionCompletion),
    ("Brief disappearance remains the same connection", TestBriefDisappearance),
    ("Reconnect is logged after grace period", TestReconnect),
    ("Highest matching action wins", TestOverlappingRules),
    ("New rule can match an ongoing connection", TestNewRuleMatch),
    ("CSV event log round trip", TestCsvLog),
    ("Legacy CSV logs remain readable", TestLegacyCsvCompatibility),
    ("Version 1.2 CSV logs remain readable", TestVersionTwoCsvCompatibility),
    ("CSV event log rotation is bounded", TestCsvRotation),
    ("CSV log limit can be changed at runtime", TestCsvRuntimeLimit),
    ("Settings round trip", TestSettings),
    ("Windows TCP provider smoke test", TestWindowsProvider),
    ("Windows process context smoke test", TestWindowsProcessContext),
    ("Check interval changes wake the monitor", TestDynamicCheckInterval),
    ("Live local TCP monitoring end to end", TestLiveMonitoring),
];

int failures = 0;
foreach ((string name, Func<Task> run) in tests)
{
    try
    {
        await run();
        Console.WriteLine($"PASS  {name}");
    }
    catch (Exception ex)
    {
        failures++;
        Console.WriteLine($"FAIL  {name}: {ex.Message}");
    }
}

Console.WriteLine($"{tests.Count - failures}/{tests.Count} tests passed.");
return failures == 0 ? 0 : 1;

/// <summary>
/// Verify port range.
/// </summary>
static Task TestPortRange()
{
    Assert(PortRange.TryParse("1433", false, out PortRange single));
    Assert(single.Contains(1433));
    Assert(!single.Contains(1434));
    Assert(PortRange.TryParse("1400-1500", false, out PortRange range));
    Assert(range.Contains(1433));
    Assert(!PortRange.TryParse("70000", false, out _));
    Assert(PortRange.TryParse(null, true, out PortRange any) && any.IsAny);
    return Task.CompletedTask;
}

/// <summary>
/// Verify rule matching.
/// </summary>
static Task TestRuleMatching()
{
    MonitoringRule rule = NewRule(
        "UCSD",
        "103.1.40.235",
        new PortRange(1433, 1433),
        PortRange.Any,
        MatchAction.PopupAlert
    );
    Assert(RuleMatcher.Matches(rule, Connection("103.1.40.235", 1433)));
    Assert(!RuleMatcher.Matches(rule, Connection("103.1.40.236", 1433)));
    Assert(!RuleMatcher.Matches(rule, Connection("103.1.40.235", 443)));
    return Task.CompletedTask;
}

/// <summary>
/// Verify listener matching.
/// </summary>
static Task TestListenerMatching()
{
    MonitoringRule rule = new()
    {
        Name = "Local SQL listener",
        Type = MonitoringRuleType.LocalListener,
        LocalPort = new PortRange(1433, 1433),
    };
    TcpConnectionInfo listener = new(
        IPAddress.Loopback,
        1433,
        IPAddress.Any,
        0,
        TcpState.Listen,
        42,
        "server",
        null
    );
    Assert(RuleMatcher.Matches(rule, listener));
    Assert(!RuleMatcher.Matches(rule, listener with { LocalPort = 1434 }));
    return Task.CompletedTask;
}

/// <summary>
/// Verify validation.
/// </summary>
static Task TestValidation()
{
    MonitoringRule empty = new();
    IReadOnlyList<RuleValidationError> errors = RuleValidator.Validate(empty);
    Assert(errors.Contains(RuleValidationError.NameRequired));
    Assert(errors.Contains(RuleValidationError.AtLeastOneConditionRequired));

    MonitoringRule valid = NewRule(
        "Port 1433",
        null,
        new PortRange(1433, 1433),
        PortRange.Any,
        MatchAction.SilentLog
    );
    Assert(RuleValidator.Validate(valid).Count == 0);
    return Task.CompletedTask;
}

/// <summary>
/// Verify ongoing connection deduplication.
/// </summary>
static Task TestOngoingConnectionDeduplication()
{
    ConnectionTracker tracker = new();
    MonitoringRule rule = NewRule(
        "UCSD",
        "103.1.40.235",
        new PortRange(1433, 1433),
        PortRange.Any,
        MatchAction.PopupAlert
    );
    TcpConnectionInfo connection = Connection("103.1.40.235", 1433);
    Assert(tracker.Process([connection], [rule], DateTimeOffset.Now).DetectedEvents.Count == 1);
    Assert(tracker.Process([connection], [rule], DateTimeOffset.Now).DetectedEvents.Count == 0);
    Assert(tracker.Process([connection], [rule], DateTimeOffset.Now).DetectedEvents.Count == 0);
    return Task.CompletedTask;
}

/// <summary>
/// Verify connection completion.
/// </summary>
static Task TestConnectionCompletion()
{
    ConnectionTracker tracker = new();
    MonitoringRule rule = NewRule(
        "Duration",
        "103.1.40.235",
        new PortRange(1433, 1433),
        PortRange.Any,
        MatchAction.SilentLog
    );
    TcpConnectionInfo connection = Connection("103.1.40.235", 1433);
    DateTimeOffset start = DateTimeOffset.Now;
    ConnectionEvent detected = tracker.Process([connection], [rule], start).DetectedEvents.Single();
    tracker.Process([connection], [rule], start.AddSeconds(5));
    Assert(tracker.Process([], [rule], start.AddSeconds(6)).CompletedEvents.Count == 0);
    ConnectionEvent completed = tracker
        .Process([], [rule], start.AddSeconds(7))
        .CompletedEvents.Single();
    Assert(ReferenceEquals(detected, completed));
    Assert(!completed.IsActive);
    Assert(completed.GetObservedDuration(start.AddSeconds(20)) == TimeSpan.FromSeconds(5));
    return Task.CompletedTask;
}

/// <summary>
/// Verify reconnect.
/// </summary>
static Task TestReconnect()
{
    ConnectionTracker tracker = new();
    MonitoringRule rule = NewRule(
        "UCSD",
        "103.1.40.235",
        new PortRange(1433, 1433),
        PortRange.Any,
        MatchAction.PopupAlert
    );
    TcpConnectionInfo connection = Connection("103.1.40.235", 1433);
    DateTimeOffset start = DateTimeOffset.Now;
    tracker.Process([connection], [rule], start);
    tracker.Process([], [rule], start.AddSeconds(1));
    Assert(tracker.Process([], [rule], start.AddSeconds(2)).CompletedEvents.Count == 1);
    Assert(tracker.Process([connection], [rule], start.AddSeconds(2.1)).DetectedEvents.Count == 1);
    return Task.CompletedTask;
}

/// <summary>
/// Verify brief disappearance.
/// </summary>
static Task TestBriefDisappearance()
{
    ConnectionTracker tracker = new();
    MonitoringRule rule = NewRule(
        "Brief gap",
        "103.1.40.235",
        new PortRange(1433, 1433),
        PortRange.Any,
        MatchAction.SilentLog
    );
    TcpConnectionInfo connection = Connection("103.1.40.235", 1433);
    DateTimeOffset start = DateTimeOffset.Now;
    ConnectionEvent original = tracker.Process([connection], [rule], start).DetectedEvents.Single();
    Assert(tracker.Process([], [rule], start.AddSeconds(1.9)).CompletedEvents.Count == 0);
    Assert(tracker.Process([connection], [rule], start.AddSeconds(1.95)).DetectedEvents.Count == 0);
    Assert(original.LastSeenAt == start.AddSeconds(1.95));
    return Task.CompletedTask;
}

/// <summary>
/// Verify overlapping rules.
/// </summary>
static Task TestOverlappingRules()
{
    ConnectionTracker tracker = new();
    MonitoringRule broad = NewRule(
        "All 1433",
        null,
        new PortRange(1433, 1433),
        PortRange.Any,
        MatchAction.SilentLog
    );
    MonitoringRule urgent = NewRule(
        "UCSD",
        "103.1.40.235",
        new PortRange(1433, 1433),
        PortRange.Any,
        MatchAction.PopupAlert
    );
    IReadOnlyList<ConnectionEvent> events = tracker
        .Process([Connection("103.1.40.235", 1433)], [broad, urgent], DateTimeOffset.Now)
        .DetectedEvents;
    Assert(events.Count == 1);
    Assert(events[0].Action == MatchAction.PopupAlert);
    Assert(events[0].RuleNames.Count == 2);
    return Task.CompletedTask;
}

/// <summary>
/// Verify new rule match.
/// </summary>
static Task TestNewRuleMatch()
{
    ConnectionTracker tracker = new();
    TcpConnectionInfo connection = Connection("103.1.40.235", 1433);
    MonitoringRule first = NewRule(
        "Broad",
        null,
        new PortRange(1433, 1433),
        PortRange.Any,
        MatchAction.SilentLog
    );
    MonitoringRule second = NewRule(
        "Exact",
        "103.1.40.235",
        new PortRange(1433, 1433),
        PortRange.Any,
        MatchAction.PopupAlert
    );
    tracker.Process([connection], [first], DateTimeOffset.Now);
    IReadOnlyList<ConnectionEvent> events = tracker
        .Process([connection], [first, second], DateTimeOffset.Now)
        .DetectedEvents;
    Assert(events.Count == 1);
    Assert(events[0].RuleNames.SequenceEqual(["Exact"]));
    return Task.CompletedTask;
}

/// <summary>
/// Verify csv log.
/// </summary>
static async Task TestCsvLog()
{
    string directory = Path.Combine(
        Path.GetTempPath(),
        "ConnectionWatcherTests",
        Guid.NewGuid().ToString("N")
    );
    try
    {
        CsvEventLogger logger = new(directory, maximumFileBytes: 1024, maximumFiles: 5);
        MonitoringRule rule = NewRule(
            "Rule, with comma",
            "103.1.40.235",
            new PortRange(1433, 1433),
            PortRange.Any,
            MatchAction.PopupAlert
        );
        ConnectionTracker tracker = new();
        DateTimeOffset start = DateTimeOffset.Now;
        ConnectionEvent entry = tracker
            .Process([Connection("103.1.40.235", 1433)], [rule], start)
            .DetectedEvents.Single();
        entry.ProcessProductName = "Remote Support Client";
        entry.ProcessCompanyName = "Example Company";
        entry.ProcessFileDescription = "Remote support component";
        entry.ParentProcesses =
        [
            new ProcessSnapshot(
                100,
                "parent.exe",
                @"C:\Example\parent.exe",
                "Remote Support",
                "Example Company",
                "Parent process"
            ),
        ];
        entry.RelatedServices =
        [
            new WindowsServiceSnapshot(2480, "ExampleService", "Example Service"),
        ];
        await logger.AppendAsync(entry);
        tracker.Process([Connection("103.1.40.235", 1433)], [rule], start.AddSeconds(4));
        tracker.Process([], [rule], start.AddSeconds(5));
        ConnectionEvent completed = tracker
            .Process([], [rule], start.AddSeconds(6))
            .CompletedEvents.Single();
        await logger.AppendCompletionAsync(completed);
        IReadOnlyList<ConnectionEvent> read = await logger.ReadRecentAsync();
        Assert(read.Count == 1);
        Assert(read[0].RemoteAddress == "103.1.40.235");
        Assert(read[0].RuleNames.Single() == "Rule, with comma");
        Assert(read[0].ProcessProductName == "Remote Support Client");
        Assert(read[0].ParentProcesses.Single().ProcessName == "parent.exe");
        Assert(read[0].RelatedServices.Single().ServiceName == "ExampleService");
        Assert(!read[0].IsActive);
        Assert(read[0].GetObservedDuration(DateTimeOffset.Now) == TimeSpan.FromSeconds(4));
    }
    finally
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}

/// <summary>
/// Verify csv rotation.
/// </summary>
static async Task TestCsvRotation()
{
    string directory = Path.Combine(
        Path.GetTempPath(),
        "ConnectionWatcherTests",
        Guid.NewGuid().ToString("N")
    );
    try
    {
        CsvEventLogger logger = new(directory, maximumFileBytes: 500, maximumFiles: 3);
        MonitoringRule rule = NewRule(
            "Rotation rule",
            "103.1.40.235",
            new PortRange(1433, 1433),
            PortRange.Any,
            MatchAction.SilentLog
        );
        for (int index = 0; index < 30; index++)
        {
            ConnectionEvent entry = ConnectionEvent.Create(
                DateTimeOffset.Now.AddSeconds(index),
                Connection("103.1.40.235", 1433) with
                {
                    ProcessName = "process-with-a-long-name-for-rotation-testing.exe",
                },
                [rule]
            );
            await logger.AppendAsync(entry);
        }

        Assert(Directory.GetFiles(directory, "events*.csv").Length <= 3);
    }
    finally
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}

/// <summary>
/// Verify legacy csv compatibility.
/// </summary>
static async Task TestLegacyCsvCompatibility()
{
    string directory = Path.Combine(
        Path.GetTempPath(),
        "ConnectionWatcherTests",
        Guid.NewGuid().ToString("N")
    );
    try
    {
        Directory.CreateDirectory(directory);
        string header =
            "Time/时间,Rules/规则,Action/操作,TCP State/TCP状态,"
            + "Local IP/本地IP,Local Port/本地端口,Remote IP/远程IP,"
            + "Remote Port/远程端口,PID,Program/程序,Path/路径,Event ID/事件ID";
        string[] fields =
        [
            DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz"),
            "Legacy rule",
            MatchAction.SilentLog.ToString(),
            TcpState.Established.ToString(),
            "172.20.10.2",
            "61659",
            "103.1.40.235",
            "1433",
            "2480",
            "legacy.exe",
            @"C:\Legacy\legacy.exe",
            Guid.NewGuid().ToString(),
        ];
        string line = string.Join(
            ',',
            fields.Select(
                // Project each entry to $"\"{value}\"".
                value =>
                $"\"{value}\""
            )
        );
        await File.WriteAllTextAsync(
            Path.Combine(directory, "events.csv"),
            header + Environment.NewLine + line + Environment.NewLine,
            new UTF8Encoding(true)
        );

        CsvEventLogger logger = new(directory, maximumFileBytes: 4096, maximumFiles: 5);
        IReadOnlyList<ConnectionEvent> legacy = await logger.ReadRecentAsync();
        Assert(legacy.Count == 1);
        Assert(!legacy[0].IsActive);
        Assert(legacy[0].GetObservedDuration(DateTimeOffset.Now) is null);

        ConnectionEvent current = ConnectionEvent.Create(
            DateTimeOffset.Now,
            Connection("103.1.40.235", 1433),
            [
                NewRule(
                    "Current",
                    "103.1.40.235",
                    new PortRange(1433, 1433),
                    PortRange.Any,
                    MatchAction.SilentLog
                ),
            ]
        );
        await logger.AppendAsync(current);
        IReadOnlyList<ConnectionEvent> combined = await logger.ReadRecentAsync();
        Assert(combined.Count == 2);
    }
    finally
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}

/// <summary>
/// Verify version two csv compatibility.
/// </summary>
static async Task TestVersionTwoCsvCompatibility()
{
    string directory = Path.Combine(
        Path.GetTempPath(),
        "ConnectionWatcherTests",
        Guid.NewGuid().ToString("N")
    );
    try
    {
        Directory.CreateDirectory(directory);
        string header =
            "Record Type/记录类型,First Seen/首次发现,Last Seen/最后发现,"
            + "Ended At/结束时间,Rules/规则,Action/操作,TCP State/TCP状态,"
            + "Local IP/本地IP,Local Port/本地端口,Remote IP/远程IP,"
            + "Remote Port/远程端口,PID,Program/程序,Path/路径,Event ID/事件ID";
        DateTimeOffset detectedAt = DateTimeOffset.Now.AddSeconds(-4);
        string[] fields =
        [
            "End",
            detectedAt.ToString("yyyy-MM-dd HH:mm:ss zzz"),
            detectedAt.AddSeconds(3).ToString("yyyy-MM-dd HH:mm:ss zzz"),
            detectedAt.AddSeconds(3).ToString("yyyy-MM-dd HH:mm:ss zzz"),
            "Version 1.2 rule",
            MatchAction.SilentLog.ToString(),
            TcpState.Established.ToString(),
            "172.20.10.2",
            "61659",
            "103.1.40.235",
            "1433",
            "2480",
            "old-owner.exe",
            @"C:\Old\old-owner.exe",
            Guid.NewGuid().ToString(),
        ];
        string line = string.Join(
            ',',
            fields.Select(
                // Project each entry to $"\"{value}\"".
                value =>
                $"\"{value}\""
            )
        );
        await File.WriteAllTextAsync(
            Path.Combine(directory, "events.csv"),
            header + Environment.NewLine + line + Environment.NewLine,
            new UTF8Encoding(true)
        );

        CsvEventLogger logger = new(directory, maximumFileBytes: 4096, maximumFiles: 5);
        ConnectionEvent previous = (await logger.ReadRecentAsync()).Single();
        Assert(previous.ProcessName == "old-owner.exe");
        Assert(previous.ProcessProductName is null);
        Assert(!previous.IsActive);
    }
    finally
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}

/// <summary>
/// Verify csv runtime limit.
/// </summary>
static async Task TestCsvRuntimeLimit()
{
    string directory = Path.Combine(
        Path.GetTempPath(),
        "ConnectionWatcherTests",
        Guid.NewGuid().ToString("N")
    );
    try
    {
        CsvEventLogger logger = new(directory, maximumFileBytes: 1200, maximumFiles: 3);
        MonitoringRule rule = NewRule(
            "Runtime limit rule",
            "103.1.40.235",
            new PortRange(1433, 1433),
            PortRange.Any,
            MatchAction.SilentLog
        );
        for (int index = 0; index < 30; index++)
        {
            await logger.AppendAsync(
                ConnectionEvent.Create(
                    DateTimeOffset.Now.AddSeconds(index),
                    Connection("103.1.40.235", 1433) with
                    {
                        ProcessName = "runtime-log-limit-test-process.exe",
                    },
                    [rule]
                )
            );
        }

        await logger.UpdateMaximumTotalBytesAsync(1200);
        long totalBytes = Directory
            .GetFiles(directory, "events*.csv")
            .Sum(
                // Run file info for this callback.
                path =>
                new FileInfo(path).Length
            );
        Assert(totalBytes <= 1200);
    }
    finally
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}

/// <summary>
/// Verify settings.
/// </summary>
static Task TestSettings()
{
    string directory = Path.Combine(
        Path.GetTempPath(),
        "ConnectionWatcherTests",
        Guid.NewGuid().ToString("N")
    );
    try
    {
        SettingsStore store = new(directory);
        AppSettings settings = new()
        {
            Language = "zh-CN",
            AlertVolumePercent = 65,
            LogLimitMb = 80,
            CheckIntervalSeconds = 2.5m,
            EventLogDisplayCutoff = DateTimeOffset.Now.AddMinutes(-10),
            Rules =
            [
                NewRule(
                    "UCSD",
                    "103.1.40.235",
                    new PortRange(1433, 1433),
                    PortRange.Any,
                    MatchAction.PopupAlert
                ),
            ],
        };
        store.Save(settings);
        AppSettings loaded = store.Load();
        Assert(loaded.Language == "zh-CN");
        Assert(loaded.AlertVolumePercent == 65);
        Assert(loaded.LogLimitMb == 80);
        Assert(loaded.CheckIntervalSeconds == 2.5m);
        Assert(loaded.EventLogDisplayCutoff == settings.EventLogDisplayCutoff);
        Assert(loaded.Rules.Count == 1);
        Assert(loaded.Rules[0].RemotePort.Contains(1433));
    }
    finally
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    return Task.CompletedTask;
}

/// <summary>
/// Verify windows provider.
/// </summary>
static Task TestWindowsProvider()
{
    WindowsTcpConnectionProvider provider = new();
    IReadOnlyList<TcpConnectionInfo> connections = provider.GetConnections();
    Assert(
        connections.All(
            // Return connection.LocalPort is >= 0 and <= 65535 for this
            // callback.

            connection =>
            connection.LocalPort is >= 0 and <= 65535
        )
    );
    return Task.CompletedTask;
}

/// <summary>
/// Verify windows process context.
/// </summary>
static Task TestWindowsProcessContext()
{
    using System.Diagnostics.Process current = System.Diagnostics.Process.GetCurrentProcess();
    WindowsProcessContextProvider provider = new();
    ProcessContext context = provider.GetContext(current.Id, current.ProcessName, null);
    Assert(context.Owner.ProcessId == current.Id);
    Assert(!string.IsNullOrWhiteSpace(context.Owner.ProcessName));
    Assert(context.ParentProcesses.Count <= 3);
    return Task.CompletedTask;
}

/// <summary>
/// Verify dynamic check interval.
/// </summary>
static async Task TestDynamicCheckInterval()
{
    CountingConnectionProvider provider = new();
    MemoryLogger logger = new();
    MonitoringRule rule = NewRule(
        "Interval test",
        "103.1.40.235",
        new PortRange(1433, 1433),
        PortRange.Any,
        MatchAction.SilentLog
    );
    await using MonitoringEngine engine = new(
        provider,
        logger,
        // Apply the event update to [rule].
        () => [rule],
        interval: TimeSpan.FromSeconds(10)
    );
    engine.Start();
    await provider.FirstPoll.Task.WaitAsync(TimeSpan.FromSeconds(2));
    engine.UpdateInterval(TimeSpan.FromSeconds(0.5));
    await provider.SecondPoll.Task.WaitAsync(TimeSpan.FromSeconds(2));
    Assert(engine.Interval == TimeSpan.FromSeconds(0.5));
    await engine.StopAsync();
}

/// <summary>
/// Verify live monitoring.
/// </summary>
static async Task TestLiveMonitoring()
{
    using TcpListener listener = new(IPAddress.Loopback, 0);
    listener.Start();
    int port = ((IPEndPoint)listener.LocalEndpoint).Port;
    using TcpClient client = new();
    Task<TcpClient> accept = listener.AcceptTcpClientAsync();
    await client.ConnectAsync(IPAddress.Loopback, port);
    using TcpClient accepted = await accept;

    MonitoringRule rule = NewRule(
        "Live loopback test",
        "127.0.0.1",
        new PortRange(port, port),
        PortRange.Any,
        MatchAction.SilentLog
    );
    MemoryLogger logger = new();
    await using MonitoringEngine engine = new(
        new WindowsTcpConnectionProvider(),
        logger,
        // Apply the event update to [rule].
        () => [rule]
    );
    TaskCompletionSource<ConnectionEvent> detected = new(
        TaskCreationOptions.RunContinuationsAsynchronously
    );
    engine.EventDetected +=
        // Handle the event by calling detected.try set result.
        (_, entry) => detected.TrySetResult(entry);
    engine.Start();

    ConnectionEvent result = await detected.Task.WaitAsync(TimeSpan.FromSeconds(5));
    Assert(result.RemoteAddress == "127.0.0.1");
    Assert(result.RemotePort == port);
    await Task.Delay(1200);
    Assert(logger.Entries.Count == 1);
    await engine.StopAsync();
    Assert(!result.IsActive);
    Assert(logger.Completions.Count == 1);
}

/// <summary>
/// New rule.
/// </summary>
static MonitoringRule NewRule(
    string name,
    string? remoteIp,
    PortRange remotePort,
    PortRange localPort,
    MatchAction action
)
{
    return new MonitoringRule
    {
        Name = name,
        RemoteIp = remoteIp,
        RemotePort = remotePort,
        LocalPort = localPort,
        Action = action,
        Enabled = true,
    };
}

/// <summary>
/// Connection.
/// </summary>
static TcpConnectionInfo Connection(string remoteIp, int remotePort)
{
    return new TcpConnectionInfo(
        IPAddress.Parse("172.20.10.2"),
        61659,
        IPAddress.Parse(remoteIp),
        remotePort,
        TcpState.Established,
        2480,
        "taskhostw",
        @"C:\Windows\System32\taskhostw.exe"
    );
}

/// <summary>
/// Fail the test when its required condition is not satisfied.
/// </summary>
static void Assert(bool condition)
{
    if (!condition)
    {
        throw new InvalidOperationException("Assertion failed.");
    }
}

/// <summary>
/// Retain logged events in memory for isolated monitoring
/// assertions.
/// </summary>
sealed class MemoryLogger : IEventLogger
{
    public List<ConnectionEvent> Entries { get; } = [];
    public List<ConnectionEvent> Completions { get; } = [];

    /// <summary>
    /// Append async.
    /// </summary>
    public Task AppendAsync(
        ConnectionEvent connectionEvent,
        CancellationToken cancellationToken = default
    )
    {
        lock (Entries)
        {
            Entries.Add(connectionEvent);
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Append completion async.
    /// </summary>
    public Task AppendCompletionAsync(
        ConnectionEvent connectionEvent,
        CancellationToken cancellationToken = default
    )
    {
        lock (Completions)
        {
            Completions.Add(connectionEvent);
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Read recent async.
    /// </summary>
    public Task<IReadOnlyList<ConnectionEvent>> ReadRecentAsync(
        int maximumEntries = 2000,
        CancellationToken cancellationToken = default
    )
    {
        lock (Entries)
        {
            return Task.FromResult<IReadOnlyList<ConnectionEvent>>(
                Entries.TakeLast(maximumEntries).Reverse().ToArray()
            );
        }
    }
}

/// <summary>
/// Return fixture snapshots while counting monitoring poll requests.
/// </summary>
sealed class CountingConnectionProvider : ITcpConnectionProvider
{
    private int _polls;
    public TaskCompletionSource FirstPoll { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource SecondPoll { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// Get connections.
    /// </summary>
    public IReadOnlyList<TcpConnectionInfo> GetConnections()
    {
        int polls = Interlocked.Increment(ref _polls);
        if (polls >= 1)
        {
            FirstPoll.TrySetResult();
        }
        if (polls >= 2)
        {
            SecondPoll.TrySetResult();
        }
        return Array.Empty<TcpConnectionInfo>();
    }
}
