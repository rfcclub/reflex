using System.Collections.ObjectModel;
using System.Text.Json;

namespace Reflex.Client;

/// <summary>Caller-issued identity for one known daemon instance and one exact core session.</summary>
internal sealed record InventoryScope(Guid DaemonInstance, string Session);
internal enum InventoryFreshness { Starting, Unavailable, Stale, Live }
internal enum InventoryNoticeKind { Question, Finished }
internal sealed record InventoryNotice(int ItemId, string Pane, InventoryNoticeKind Kind);
internal sealed record InventoryData(
    IReadOnlyList<Agent> Agents, IReadOnlyList<Card> Inbox,
    IReadOnlyList<string> Machines, IReadOnlyDictionary<string, string> MachineStates);
internal sealed record InventoryReadView(
    InventoryFreshness Freshness, InventoryData? Data, DateTimeOffset? LastGoodAt,
    int Failures, TimeSpan PollInterval);
internal sealed record InventoryReadUpdate(
    bool Applied, InventoryReadView View, IReadOnlyList<InventoryNotice> Notices);

/// <summary>
/// Optional read-only state reducer. The caller schedules polls and may render
/// notices only on an applied completion. No background timer or delivery.
/// </summary>
internal sealed class InventoryReadStore(
    Func<InventoryScope, CancellationToken, Task<(Snapshot Snapshot, Fleet Fleet)>> read,
    TimeProvider clock)
{
    private static readonly TimeSpan Steady = TimeSpan.FromMilliseconds(1500);
    private static readonly TimeSpan Backoff = TimeSpan.FromSeconds(5);
    private readonly object guard = new();
    private readonly Dictionary<string, HashSet<int>> seenBySession = new(StringComparer.Ordinal);
    private InventoryReadView view = Starting();
    private InventoryScope? selected;
    private bool baselineNeeded;
    private long revision;
    private long? completedAt;

    internal InventoryReadView View
    {
        get { lock (guard) return view; }
    }

    /// <summary>Remaining wait for an automatic poll; manual refresh may call PollAsync sooner.</summary>
    internal TimeSpan DueIn
    {
        get
        {
            lock (guard)
            {
                if (completedAt is not long last) return TimeSpan.Zero;
                var elapsed = clock.GetElapsedTime(last);
                if (elapsed <= TimeSpan.Zero) return view.PollInterval;
                return elapsed >= view.PollInterval ? TimeSpan.Zero : view.PollInterval - elapsed;
            }
        }
    }

    internal void Select(InventoryScope scope)
    {
        if (scope.DaemonInstance == Guid.Empty || string.IsNullOrWhiteSpace(scope.Session))
            throw new ArgumentException("A known daemon instance and exact session are required.", nameof(scope));
        lock (guard)
        {
            if (selected == scope) return;
            if (selected?.DaemonInstance != scope.DaemonInstance) seenBySession.Clear();
            selected = scope;
            if (!seenBySession.ContainsKey(scope.Session)) seenBySession.Add(scope.Session, []);
            revision++;
            baselineNeeded = true;
            completedAt = null;
            view = Starting();
        }
    }

    internal async Task<InventoryReadUpdate> PollAsync(InventoryScope scope, CancellationToken ct = default)
    {
        long attempt;
        lock (guard)
        {
            if (selected != scope || ct.IsCancellationRequested) return Ignored();
            attempt = ++revision;
        }

        InventoryData? next = null;
        try
        {
            var (snapshot, fleet) = await read(scope, ct).ConfigureAwait(false);
            next = CopyIfLive(snapshot, fleet);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException
            or InvalidDataException or InvalidOperationException or JsonException)
        {
            // Daemon.Read uses InvalidOperationException when its child has exited.
            // A cancelled caller is ignored below; transport timeouts are failed polls.
        }

        lock (guard)
        {
            if (selected != scope || revision != attempt || ct.IsCancellationRequested) return Ignored();
            completedAt = clock.GetTimestamp();

            if (next is null)
            {
                int failures = view.Failures < int.MaxValue ? view.Failures + 1 : int.MaxValue;
                view = view with
                {
                    Freshness = view.Data is null ? InventoryFreshness.Unavailable : InventoryFreshness.Stale,
                    Failures = failures, PollInterval = failures >= 3 ? Backoff : Steady
                };
                return new(true, view, []);
            }

            var seen = seenBySession[scope.Session];
            var notices = new List<InventoryNotice>();
            foreach (var group in next.Inbox.Where(item => item.Id > 0).GroupBy(item => item.Id))
            {
                bool unseen = seen.Add(group.Key);
                if (!unseen || baselineNeeded) continue;
                var item = group.First();
                // Identical duplicates are harmless; contradictory cards with one ID are never notified.
                if (group.Any(other => other != item) || string.IsNullOrWhiteSpace(item.Pane)) continue;
                if (item.Kind == "ask") notices.Add(new(item.Id, item.Pane, InventoryNoticeKind.Question));
                else if (item.Kind == "ready") notices.Add(new(item.Id, item.Pane, InventoryNoticeKind.Finished));
            }

            baselineNeeded = false;
            view = new(InventoryFreshness.Live, next, clock.GetUtcNow(), 0, Steady);
            return new(true, view, notices.AsReadOnly());
        }
    }

    private static InventoryData? CopyIfLive(Snapshot? snapshot, Fleet? fleet)
    {
        if (snapshot is not { Herdr: true, Agents: not null, Inbox: not null }
            || fleet is not { Machines: not null, MachineStates: not null }
            || snapshot.Agents.Any(a => a is null) || snapshot.Inbox.Any(i => i is null)
            || fleet.Machines.Any(m => m is null))
            return null;

        return new(Array.AsReadOnly(snapshot.Agents.ToArray()),
            Array.AsReadOnly(snapshot.Inbox.OrderBy(i => i.Kind == "ask" ? 0 : 1).ToArray()),
            Array.AsReadOnly(fleet.Machines.ToArray()),
            new ReadOnlyDictionary<string, string>(new Dictionary<string, string>(fleet.MachineStates, StringComparer.Ordinal)));
    }

    private static InventoryReadView Starting() => new(InventoryFreshness.Starting, null, null, 0, Steady);
    private InventoryReadUpdate Ignored() => new(false, view, []);
}
