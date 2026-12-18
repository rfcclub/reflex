namespace Reflex.Client;

internal sealed record InventoryRenderInput(Snapshot Snapshot, Fleet Fleet);
internal sealed record InventoryPollCycle(InventoryRenderInput? Current, TimeSpan Delay);

/// <summary>One poll at a time for one owned daemon/session. No timer, widgets, or notifications.</summary>
internal sealed class InventoryPollAdapter
{
    private readonly InventoryScope scope;
    private readonly Func<InventoryScope, bool> isCurrent;
    private readonly InventoryReadStore store;
    private int inFlight;

    internal InventoryPollAdapter(InventoryScope scope,
        Func<InventoryScope, CancellationToken, Task<(Snapshot, Fleet)>> read,
        Func<InventoryScope, bool> isCurrent, TimeProvider clock)
    {
        this.scope = scope;
        this.isCurrent = isCurrent;
        store = new(read, clock);
        store.Select(scope);
    }

    internal bool CanPublish(CancellationToken ct) => !ct.IsCancellationRequested && isCurrent(scope);

    internal async Task<InventoryPollCycle?> PollAsync(CancellationToken ct = default)
    {
        if (!CanPublish(ct) || Interlocked.CompareExchange(ref inFlight, 1, 0) != 0) return null;
        try
        {
            if (!CanPublish(ct)) return null;
            var update = await store.PollAsync(scope, ct);
            if (!CanPublish(ct) || !update.Applied) return null;
            if (update.View is not { Freshness: InventoryFreshness.Live, Data: { } live })
                return new(null, store.DueIn); // The caller uses stock Offline; retained rows are never projected.

            return new(new InventoryRenderInput(
                new Snapshot(true, live.Agents.ToArray(), live.Inbox.ToArray()),
                new Fleet(live.Machines.ToArray(), new(live.MachineStates, StringComparer.Ordinal))), store.DueIn);
        }
        finally { Volatile.Write(ref inFlight, 0); }
    }
}
