using System.Text.Json;
using Reflex.Client;

var clock = new ManualClock();
var a = new InventoryScope(Guid.NewGuid(), "reflex-win");
var b = new InventoryScope(Guid.NewGuid(), "reflex-win");
var c = new InventoryScope(b.DaemonInstance, "secondary");
var work = new Queue<Func<Task<(Snapshot, Fleet)>>>();
var requested = new List<InventoryScope>();
var store = new InventoryReadStore((scope, _) =>
{
    requested.Add(scope);
    return work.Dequeue()();
}, clock);
int checks = 0;
void Check(bool ok, string message)
{
    if (!ok) throw new Exception(message);
}
void Pass(string label) { checks++; Console.WriteLine("PASS " + label); }

static (Snapshot, Fleet) Payload(bool available = true, Agent[]? agents = null, Card[]? cards = null) =>
    (new(available, agents ?? [], cards ?? []), new(["peer"], new() { ["peer"] = "connected" }));
static Card Item(int id, string kind, string pane = "peer/t1") => new(id, pane, kind, kind, "fixture");
static Agent Agent(string pane) => new(pane, "Fixture", "claude", "idle", "fixture", null);
void Give(bool available = true, Agent[]? agents = null, Card[]? cards = null) =>
    work.Enqueue(() => Task.FromResult(Payload(available, agents, cards)));
void Fail(Exception error) => work.Enqueue(() => Task.FromException<(Snapshot, Fleet)>(error));
Task<InventoryReadUpdate> Read(InventoryScope scope, CancellationToken token = default) => store.PollAsync(scope, token);
TaskCompletionSource<(Snapshot, Fleet)> Defer()
{
    var t = new TaskCompletionSource<(Snapshot, Fleet)>(TaskCreationOptions.RunContinuationsAsynchronously);
    work.Enqueue(() => t.Task);
    return t;
}

store.Select(a);
Check(store.View.Freshness == InventoryFreshness.Starting && store.DueIn == TimeSpan.Zero,
    "first scheduled poll must be due without claiming inventory");
Fail(new HttpRequestException("fixture offline"));
var cold = await Read(a);
Check(cold.Applied && cold.View.Freshness == InventoryFreshness.Unavailable && cold.View.Data is null &&
      cold.View.LastGoodAt is null && cold.Notices.Count == 0, "first failure is unavailable, not empty");
Give(true, [Agent("peer/t1")], [Item(10, "ready"), Item(11, "ask"), Item(12,"route")]);
var baseline = await Read(a);
Check(baseline.View.Freshness == InventoryFreshness.Live && baseline.View.Failures == 0 &&
      baseline.View.Data!.Agents.Single().Pane == "peer/t1" &&
      baseline.View.Data.Inbox.Select(c => c.Id).SequenceEqual([11,10,12]) &&
      baseline.Notices.Count == 0, "first complete baseline sorts inbox questions first and is silent");
Check(store.DueIn == TimeSpan.FromMilliseconds(1500), "steady reads are due after 1.5s");
clock.Advance(TimeSpan.FromMilliseconds(1499));
Check(store.DueIn == TimeSpan.FromMilliseconds(1), "cadence uses precise monotonic timestamp");
clock.JumpWall(TimeSpan.FromDays(-1));
Check(store.DueIn == TimeSpan.FromMilliseconds(1), "wall-clock correction cannot alter poll cadence");
clock.Advance(TimeSpan.FromMilliseconds(1));
Check(store.DueIn == TimeSpan.Zero, "steady deadline reached");
Pass("Cold unavailable is not empty; first live inventory is silent and cadence uses monotonic time");

var prior = baseline.View.Data;
var last = baseline.View.LastGoodAt;
Fail(new HttpRequestException("fixture failure 1"));
var miss1 = (await Read(a)).View;
Give(false, [], [Item(99, "ask")]);
var miss2 = (await Read(a)).View;
Fail(new JsonException("fixture failure 3"));
var miss3 = (await Read(a)).View;
Check(miss1.Failures == 1 && miss2.Failures == 2 && miss3.Failures == 3,
    "network, unreachable core and malformed payload count consistently");
Check(miss1.PollInterval == TimeSpan.FromMilliseconds(1500) &&
      miss2.PollInterval == TimeSpan.FromMilliseconds(1500) &&
      miss3.PollInterval == TimeSpan.FromSeconds(5) && store.DueIn == TimeSpan.FromSeconds(5),
    "third consecutive failure backs off to 5s");
Check(miss3.Freshness == InventoryFreshness.Stale && ReferenceEquals(prior,miss3.Data) &&
      miss3.LastGoodAt == last && miss2.Data!.Inbox.All(c => c.Id != 99), "failed snapshots cannot clear or publish inventory");
Fail(new InvalidOperationException("fixture owned child has exited"));
Check((await Read(a)).View.PollInterval == TimeSpan.FromSeconds(5), "backoff caps at 5s");
Give();
var empty = await Read(a);
Check(empty.View.Freshness == InventoryFreshness.Live && empty.View.Failures == 0 &&
      empty.View.Data!.Agents.Count == 0 && empty.View.Data.Inbox.Count == 0 &&
      store.DueIn == TimeSpan.FromMilliseconds(1500), "successful empty clears retained stale cards and resets cadence");
Pass("Third failure backs off to 5s, failures retain the last complete snapshot, true empty clears it");

Give(true,[],[Item(10,"ready"),Item(11,"ask"),Item(12,"ask"),Item(20,"ready"),Item(21,"ask"),Item(22,"note"),
    Item(23,"ask"),Item(23,"ready","t1"),Item(24,"ask"),Item(24,"ask")]);
var notices = await Read(a);
Check(notices.Notices.Select(n => n.ItemId).SequenceEqual([21,24,20]) &&
      notices.Notices[0].Pane == "peer/t1" &&
      notices.Notices[0].Kind == InventoryNoticeKind.Question &&
      notices.Notices[^1].Kind == InventoryNoticeKind.Finished, "notice identity, ordering, entry kind and collision handling");
Give();
Check((await Read(a)).Notices.Count == 0, "removed cards do not notify");
Give(true,[],[Item(20,"ready"),Item(21,"ask"),Item(22,"ready"),Item(23,"ask"),Item(24,"ask")]);
Check((await Read(a)).Notices.Count == 0, "same IDs do not re-notify after removal, kind drift or conflicting duplicate");
Give(false,[],[Item(99,"ask")]);
Check((await Read(a)).Notices.Count == 0,"an unavailable partial read cannot emit");
Give(true,[],[Item(99,"ask")]);
Check((await Read(a)).Notices.Single().ItemId == 99,"an unavailable partial read cannot consume a later verified notice");
Pass("Stable IDs yield one question/finished notice, never for conflicting items or unavailable payloads");

var old = Defer();
var p1 = Read(a);
var newOne = Defer();
var p2 = Read(a);
newOne.SetResult(Payload(true,[Agent("new/t1")],[Item(100,"ready")]));
var newer = await p2;
old.SetResult(Payload(true,[Agent("old/t1")],[Item(101,"ask")]));
var discarded = await p1;
Check(newer.Notices.Single().ItemId == 100 && !discarded.Applied && discarded.Notices.Count == 0 &&
      store.View.Data!.Agents.Single().Pane == "new/t1", "late success cannot republish an old read");
old = Defer(); p1 = Read(a);
newOne = Defer(); p2 = Read(a);
old.SetException(new HttpRequestException("fixture stale timeout"));
Check(!(await p1).Applied && store.View.Failures == 0, "a superseded failure cannot back off even before latest completes");
newOne.SetResult(Payload()); await p2;
Pass("Newest started attempt wins, stale successes and stale failures do not change inventory, notices or cadence");

old = Defer(); p1 = Read(a);
store.Select(b);
Check(store.View.Freshness == InventoryFreshness.Starting && store.View.Data is null && store.DueIn == TimeSpan.Zero,
    "new daemon must not inherit last-good data or cadence");
Give(true,[],[Item(20,"ask")]);
Check((await Read(b)).Notices.Count == 0,"same pane/ID for a new daemon is a new silent baseline");
old.SetResult(Payload(true,[],[Item(102,"ask")]));
Check(!(await p1).Applied,"old daemon completion fenced even when session names match");
Give(true,[],[Item(21,"ask")]);
Check((await Read(b)).Notices.Single().ItemId == 21,"reused item ID can notify in a new daemon after baseline");
store.Select(c);
Give(true,[],[Item(22,"ask")]);
Check((await Read(c)).Notices.Count == 0,"switching session takes its own silent baseline");
store.Select(b);
Give(true,[],[Item(23,"ask")]);
Check((await Read(b)).Notices.Count == 0,"returning to a session resets view and takes a silent baseline");
Give(true,[],[Item(21,"ask"),Item(23,"ask"),Item(24,"ready")]);
Check((await Read(b)).Notices.Single().ItemId == 24,"returning to same daemon/session remembers previously verified IDs");
Pass("Daemon instance/session fences and per-session dedupe survive returning to the same scope");

using (var cancelled = new CancellationTokenSource())
{
    old = Defer(); p1 = Read(b,cancelled.Token);
    cancelled.Cancel();
    old.SetResult(Payload(true,[Agent("cancelled/t1")],[Item(25,"ask")]));
    Check(!(await p1).Applied && store.View.Failures == 0 && store.View.Data!.Agents.Count == 0,
        "caller cancellation ignores late result without incrementing failure streak");
    Check(!(await Read(b,cancelled.Token)).Applied, "pre-cancellation doesn't issue a read");
}
var agentRows = new[] {Agent("isolated-copy/t1")};
work.Enqueue(() => Task.FromResult(Payload(true,agentRows,[])));
var retained = (await Read(b)).View;
agentRows[0] = Agent("outside-write/t1");
Check(retained.Data!.Agents.Single().Pane == "isolated-copy/t1", "store copies mutable source arrays");
Check(!(await Read(a)).Applied && work.Count == 0 && requested[^1] == b,"wrong scope never calls client");
Pass("Cancellation and wrong scope are non-mutating; source array mutation is not published");
var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
var wireState = JsonSerializer.Deserialize<Snapshot>(
    """{"herdr":true,"agents":[],"inbox":[{"id":90,"pane":"peer/t1","kind":"ask","title":"Question","body":"fixture","options":[],"at":150}],"futureField":true}""", json)!;
var wireFleet = JsonSerializer.Deserialize<Fleet>(
    """{"ok":true,"machines":["peer"],"machineStates":{"peer":"connected"},"futureField":40}""", json)!;
work.Enqueue(() => Task.FromResult((wireState, wireFleet)));
var wiredPayload = await Read(b);
Check(wiredPayload.View.Freshness == InventoryFreshness.Live &&
      wiredPayload.View.Data!.MachineStates["peer"] == "connected" &&
      wiredPayload.Notices.Single().ItemId == 90, "actual DTO shape tolerates extra backend fields");
work.Enqueue(() => Task.FromResult((wireState, (Fleet)null!)));
var partial = await Read(b);
Check(partial.View.Freshness == InventoryFreshness.Stale && ReferenceEquals(wiredPayload.View.Data, partial.View.Data),
    "No half-published inventory when configuration fails");
Pass("Existing JSON DTOs tolerate extra fields; partial client result cannot replace last-good data");
var owner = a;
bool disposed = false;
int issued = 0;
var adapter = new InventoryPollAdapter(a, (_, _) =>
{
    issued++;
    return work.Dequeue()();
}, scope => !disposed && owner == scope, clock);

Give(true, [Agent("peer/t1")]);
var rendered = await adapter.PollAsync();
Check(rendered?.Current?.Snapshot is { Herdr: true } populated && populated.Agents.Single().Pane == "peer/t1",
    "fresh adapter output must go to the stock render path");
var receipt = Defer();
var pendingRead = adapter.PollAsync();
Check(await adapter.PollAsync() is null && issued == 2, "overlap must not call the client twice");
receipt.SetResult(Payload(false, [Agent("peer/t1")]));
var offline = (await pendingRead)!;
Check(offline.Current is null && offline.Delay == TimeSpan.FromMilliseconds(1500),
    "false Herdr with stale rows must be offline and carry no actionable projection");
Fail(new HttpRequestException("disposable transport unavailable"));
Check((await adapter.PollAsync())!.Current is null, "transport failure is offline");
Fail(new JsonException("disposable malformed response"));
Check((await adapter.PollAsync()) is { Current: null, Delay.TotalSeconds: 5 }, "offline backs off after three failures");
Give();
var resumed = (await adapter.PollAsync())!;
Check(resumed.Current?.Snapshot is { Herdr: true, Agents.Length: 0 } && resumed.Delay.TotalSeconds == 1.5,
    "resumed healthy but empty source renders empty and immediately restores normal cadence");
Pass("Adapter maps stale/down to stock Offline, authentic empty to Render, with single-flight and recovery");

receipt = Defer();
pendingRead = adapter.PollAsync();
owner = b;
receipt.SetResult(Payload(true, [Agent("old-owner/t1")]));
Check(await pendingRead is null, "retired owner cannot publish a late healthy result");
int fencedCalls = issued;
Check(await adapter.PollAsync() is null && issued == fencedCalls, "retired owner cannot issue new reads");
owner = a;
using (var cancellation = new CancellationTokenSource())
{
    receipt = Defer();
    pendingRead = adapter.PollAsync(cancellation.Token);
    cancellation.Cancel();
    receipt.SetException(new HttpRequestException("disposable interrupted response"));
    Check(await pendingRead is null, "cancelled owner cannot publish late Offline");
    fencedCalls = issued;
    Check(await adapter.PollAsync(cancellation.Token) is null && issued == fencedCalls, "pre-cancellation issues no read");
}
receipt = Defer();
pendingRead = adapter.PollAsync();
disposed = true;
receipt.SetException(new InvalidOperationException("disposable Daemon already closed"));
Check(await pendingRead is null && await adapter.PollAsync() is null, "disposed daemon cannot publish or issue another read");
Pass("Disposed/replaced or cancelled source cannot render a late success or late failure");

Console.WriteLine($"{checks} checks passed");

sealed class ManualClock : TimeProvider
{
    private long ticks;
    private DateTimeOffset wall = DateTimeOffset.UnixEpoch;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => ticks;
    public override DateTimeOffset GetUtcNow() => wall;
    internal void Advance(TimeSpan d) { ticks += d.Ticks; wall += d; }
    internal void JumpWall(TimeSpan d) => wall += d;
}
