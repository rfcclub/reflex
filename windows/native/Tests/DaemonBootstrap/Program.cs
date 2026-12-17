using Reflex.Client;

// All input is synthetic child stdout/process lifecycle. No HTTP client,
// network, real process, host or token is used by the test.
const string ready = """{"ready":{"url":"http://127.0.0.1:30123","port":30123,"token":"(from REFLEX_TOKEN)"}}""";
int created = 0;
int Client(int port)
{
    created++;
    return port;
}
Func<CancellationToken, ValueTask<string?>> Lines(params string[] values)
{
    int i = 0;
    return _ => ValueTask.FromResult<string?>(i < values.Length ? values[i++] : null);
}
Task<int> Start(Func<CancellationToken, ValueTask<string?>> read, Func<bool>? owner = null,
    TimeSpan? timeout = null, CancellationToken cancellation = default) =>
    DaemonBootstrap.AfterOwnedReadyAsync(read, owner ?? (() => true), Client,
        timeout ?? TimeSpan.FromSeconds(1), cancellation);
async Task Reject<T>(Func<Task<int>> action) where T : Exception
{
    try { _ = await action(); }
    catch (T)
    {
        if (created == 0) return;
        throw new Exception("A client was created before startup readiness.");
    }
    throw new Exception("Expected rejection.");
}

var release = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
var pending = Start(token => new(release.Task.WaitAsync(token)));
if (created != 0 || pending.IsCompleted) throw new Exception("Factory ran before the child receipt.");
release.SetResult(ready);
if (await pending != 30123 || created != 1) throw new Exception("Did not use the bound port from the private pipe.");
created = 0;
if (await Start(Lines("fixture informational line", ready)) != 30123 || created != 1)
    throw new Exception("Failed to find the exact bounded readiness receipt.");
Console.WriteLine("PASS no client before owned receipt; actual reported port only");

created = 0;
foreach (var bad in new[] {
    """{"ready":{"url":"http://127.0.0.1:0","port":0,"token":"(from REFLEX_TOKEN)"}}""",
    """{"ready":{"url":"http://127.0.0.1:65536","port":65536,"token":"(from REFLEX_TOKEN)"}}""",
    """{"ready":{"url":"http://127.0.0.2:30123","port":30123,"token":"(from REFLEX_TOKEN)"}}""",
    """{"ready":{"url":"http://127.0.0.1:30124","port":30123,"token":"(from REFLEX_TOKEN)"}}""",
    """{"ready":{"url":"http://127.0.0.1:30123","port":"30123","token":"(from REFLEX_TOKEN)"}}""",
    """{"ready":{"url":"http://127.0.0.1:30123","port":30123,"token":"not-the-redaction-marker"}}""",
    """{"ready":{"url":"http://127.0.0.1:30123","port":30123,"port":30123,"token":"(from REFLEX_TOKEN)"}}""",
    """{"ready":[],"ready":{"url":"http://127.0.0.1:30123","port":30123,"token":"(from REFLEX_TOKEN)"}}""",
    "{\"ready\":"
}) await Reject<InvalidDataException>(() => Start(Lines(bad)));
Console.WriteLine("PASS malformed, non-loopback and ambiguous receipts never create client");

await Reject<InvalidDataException>(() => Start(Lines()));
await Reject<InvalidDataException>(() => Start(Lines(Enumerable.Repeat("fixture noise", 32).ToArray())));
await Reject<InvalidDataException>(() => Start(Lines(new string('x', 16385), ready)));
await Reject<InvalidDataException>(() => Start(Lines(ready), () => false));
int checks = 0;
await Reject<InvalidDataException>(() => Start(Lines(ready), () => ++checks == 1));
Console.WriteLine("PASS EOF, bounded output and owner exit refuse before creating client");

await Reject<TimeoutException>(() => Start(async token => {
    await Task.Delay(Timeout.Infinite, token);
    return null;
}, timeout: TimeSpan.FromMilliseconds(25)));
using var cancelled = new CancellationTokenSource();
cancelled.Cancel();
await Reject<OperationCanceledException>(() => Start(Lines(ready), cancellation: cancelled.Token));
Console.WriteLine("PASS timeout is distinct from requested cancellation; neither creates client");
