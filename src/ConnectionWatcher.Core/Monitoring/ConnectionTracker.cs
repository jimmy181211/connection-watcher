// TCP monitoring and process attribution: connection tracker.
using ConnectionWatcher.Core.Models;
using ConnectionWatcher.Core.Rules;

namespace ConnectionWatcher.Core.Monitoring;

/// <summary>
/// Return newly detected and completed connections from one tracking
/// update.
/// </summary>
public sealed record ConnectionTrackingResult(
    IReadOnlyList<ConnectionEvent> DetectedEvents,
    IReadOnlyList<ConnectionEvent> CompletedEvents
);

/// <summary>
/// Compare polling snapshots and retain observed connection
/// lifetimes.
/// </summary>
public sealed class ConnectionTracker
{
    public static readonly TimeSpan DisappearanceGracePeriod = TimeSpan.FromSeconds(2);

    private readonly Dictionary<ConnectionKey, TrackedConnection> _tracked = [];

    /// <summary>
    /// Compare one TCP snapshot with tracked entries and apply enabled rules.
    /// </summary>
    public ConnectionTrackingResult Process(
        IEnumerable<TcpConnectionInfo> connections,
        IReadOnlyList<MonitoringRule> rules,
        DateTimeOffset detectedAt
    )
    {
        HashSet<ConnectionKey> seen = [];
        List<ConnectionEvent> detectedEvents = [];
        List<ConnectionEvent> completedEvents = [];
        MonitoringRule[] enabledRules = rules
            .Where(
                // Consider only monitoring rules currently enabled by the user.
                rule =>
                rule.Enabled
            )
            .ToArray();

        foreach (TcpConnectionInfo connection in connections)
        {
            MonitoringRule[] matches = enabledRules
                .Where(
                    // Keep rules whose endpoint and process conditions match this observation.
                    rule =>
                    RuleMatcher.Matches(rule, connection)
                )
                .ToArray();

            if (matches.Length == 0)
            {
                continue;
            }

            ConnectionKey key = connection.Key;
            seen.Add(key);
            if (!_tracked.TryGetValue(key, out TrackedConnection? tracked))
            {
                tracked = new TrackedConnection();
                _tracked[key] = tracked;
            }

            foreach (ConnectionEvent trackedEvent in tracked.Events)
            {
                trackedEvent.MarkSeen(detectedAt);
            }

            MonitoringRule[] newlyMatched = matches
                .Where(
                    // Remember this rule and retain only its first match for the connection.
                    rule =>
                    tracked.MatchedRuleIds.Add(rule.Id)
                )
                .ToArray();
            if (newlyMatched.Length > 0)
            {
                ConnectionEvent connectionEvent = ConnectionEvent.Create(
                    detectedAt,
                    connection,
                    newlyMatched
                );
                tracked.Events.Add(connectionEvent);
                detectedEvents.Add(connectionEvent);
            }
        }

        foreach ((ConnectionKey key, TrackedConnection tracked) in _tracked.ToArray())
        {
            if (seen.Contains(key))
            {
                continue;
            }

            DateTimeOffset lastSeenAt =
                tracked.Events.Count == 0
                    ? detectedAt
                    : tracked.Events.Max(
                        // Return connectionEvent.LastSeenAt for this callback.
                        connectionEvent =>
                        connectionEvent.LastSeenAt
                    );
            if (detectedAt - lastSeenAt >= DisappearanceGracePeriod)
            {
                completedEvents.AddRange(Complete(tracked));
                _tracked.Remove(key);
            }
        }

        return new ConnectionTrackingResult(detectedEvents, completedEvents);
    }

    /// <summary>
    /// Finish every active event when monitoring stops.
    /// </summary>
    public IReadOnlyList<ConnectionEvent> CompleteAll()
    {
        List<ConnectionEvent> completedEvents = [];
        foreach (TrackedConnection tracked in _tracked.Values)
        {
            completedEvents.AddRange(Complete(tracked));
        }

        _tracked.Clear();
        return completedEvents;
    }

    /// <summary>
    /// Reset.
    /// </summary>
    public void Reset()
    {
        _tracked.Clear();
    }

    /// <summary>
    /// Complete.
    /// </summary>
    private static IReadOnlyList<ConnectionEvent> Complete(TrackedConnection tracked)
    {
        foreach (ConnectionEvent connectionEvent in tracked.Events)
        {
            connectionEvent.Complete();
        }

        return tracked.Events.ToArray();
    }

    /// <summary>
    /// Retain the last-seen time and event associated with an active
    /// connection key.
    /// </summary>
    private sealed class TrackedConnection
    {
        public HashSet<Guid> MatchedRuleIds { get; } = [];
        public List<ConnectionEvent> Events { get; } = [];
    }
}
