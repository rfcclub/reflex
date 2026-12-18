using System.Diagnostics;
using System.Net.Http.Json;
using System.Security.Cryptography;

namespace Reflex.Client;

// The preview owns the child daemon, never the persistent hc server.
internal sealed class Daemon : IDisposable
{
    private readonly Process child;
    private readonly Task<HttpClient> startup;
    private readonly CancellationTokenSource startupStop = new();
    private int disposed;
    private readonly string hc;
    private Fleet? fleet;
    private long refreshAt;
    public string Session { get; }
    internal InventoryScope ReadScope { get; }
    internal bool IsReadScopeCurrent(InventoryScope scope) =>
        scope == ReadScope && Volatile.Read(ref disposed) == 0;
    public string? LastError { get; private set; }

    public Daemon(string root, bool smoke)
    {
        string binary = Path.Combine(root, "reflexd.exe");
        hc = Path.Combine(root, "hc", "herdr-core.exe");
        if (!File.Exists(binary) || !File.Exists(hc))
            throw new FileNotFoundException("Run windows/build.ps1 to prepare reflexd and herdr-core.");
        Session = smoke ? Environment.GetEnvironmentVariable("HC_SESSION") ??
            throw new InvalidOperationException("Smoke requires an isolated HC_SESSION.") : "reflex-win";
        // Let the owned child bind an ephemeral loopback port itself. There
        // is no separate listener reservation to release before it binds.
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var info = new ProcessStartInfo(binary)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true,
            WorkingDirectory = root, RedirectStandardOutput = true
        };
        var env = info.Environment;
        env.Remove("HC_SOCKET");
        env.Remove("HC_TERMINAL_ID");
        env.Remove("REFLEX_TEST_HC");
        env["HC_SESSION"] = Session;
        env["REFLEX_HC_BINARY"] = hc;
        env["REFLEX_CORE_SOCKET"] = "hc:stdio";
        env["REFLEX_BACKEND"] = "core";
        env["REFLEX_DATA"] = smoke ? Path.Combine(root, "smoke-data") :
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Reflex", "Preview");
        env["REFLEX_BIND"] = "127.0.0.1";
        env["REFLEX_PORT"] = "0";
        env["REFLEX_TOKEN"] = token;
        child = Process.Start(info) ?? throw new InvalidOperationException("Cannot start reflexd.");
        ReadScope = new(Guid.NewGuid(), Session);
        child.ErrorDataReceived += (_, e) => { if (e.Data != null) LastError = e.Data; };
        child.BeginErrorReadLine();
        startup = OpenOwnedClientAsync(child, token, startupStop.Token);
    }

    private static async Task<HttpClient> OpenOwnedClientAsync(Process child, string bearer, CancellationToken stop)
    {
        var stdout = child.StandardOutput;
        var client = await DaemonBootstrap.AfterOwnedReadyAsync(stdout.ReadLineAsync, () => !child.HasExited,
            port =>
            {
                var http = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
                {
                    BaseAddress = new UriBuilder("http", "127.0.0.1", port).Uri, Timeout = TimeSpan.FromSeconds(4)
                };
                http.DefaultRequestHeaders.Authorization = new("Bearer", bearer);
                return http;
            }, TimeSpan.FromSeconds(5), stop).ConfigureAwait(false);
        _ = DiscardOutputAsync(stdout, stop);
        return client;
    }

    private static async Task DiscardOutputAsync(StreamReader stdout, CancellationToken stop)
    {
        try
        {
            var buffer = new char[1024];
            while (await stdout.ReadAsync(buffer.AsMemory(), stop).ConfigureAwait(false) != 0) { }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (IOException) { }
        catch (ObjectDisposedException) { }
    }

    public async Task<(Snapshot, Fleet)> Read(CancellationToken token)
    {
        var http = await startup.WaitAsync(token);
        if (child.HasExited) throw new InvalidOperationException($"reflexd exited ({child.ExitCode}).");
        var state = await http.GetFromJsonAsync<Snapshot>("api/state", token)
            ?? throw new InvalidDataException("Empty daemon state.");
        if (fleet == null || Environment.TickCount64 >= refreshAt)
        {
            fleet = await http.GetFromJsonAsync<Fleet>("api/config", token)
                ?? throw new InvalidDataException("Empty machine inventory.");
            refreshAt = Environment.TickCount64 + 10000;
        }
        if (child.HasExited) throw new InvalidOperationException($"reflexd exited ({child.ExitCode}).");
        return (state, fleet);
    }

    // hc owns the terminal. Open its interactive viewer in a separate console
    // until the embedded renderer passes keyboard and viewer ownership tests.
    public void OpenTerminal(string? pane, string machine)
    {
        using var viewer = Process.Start(TerminalStartInfo(hc, Session, pane, machine))
            ?? throw new InvalidOperationException("Cannot launch the hc viewer.");
    }

    internal static ProcessStartInfo TerminalStartInfo(string binary, string session, string? pane, string machine)
    {
        var info = new ProcessStartInfo(binary) { UseShellExecute = false };
        info.Environment.Remove("HC_SOCKET");
        info.Environment.Remove("HC_TERMINAL_ID");
        info.Environment["HC_SESSION"] = session;
        if (pane != null)
        {
            info.ArgumentList.Add("attach");
            info.ArgumentList.Add("--");
            info.ArgumentList.Add(pane);
        }
        else
        {
            info.ArgumentList.Add("run");
            if (machine != "This PC")
            {
                info.ArgumentList.Add("--on");
                info.ArgumentList.Add(machine);
            }
        }
        return info;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        startupStop.Cancel();
        try { if (!child.HasExited) child.Kill(); }
        finally { _ = DisposeAfterStartupAsync(); }
    }

    private async Task DisposeAfterStartupAsync()
    {
        try { (await startup.ConfigureAwait(false)).Dispose(); }
        catch { /* Read reports startup failures; shutdown must still release the child. */ }
        finally
        {
            child.Dispose();
            startupStop.Dispose();
        }
    }
}
