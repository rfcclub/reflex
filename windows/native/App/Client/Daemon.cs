using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace Reflex.Client;

// The preview owns the child daemon, never the persistent hc server.
internal sealed class Daemon : IDisposable
{
    private readonly Process child;
    private readonly HttpClient http;
    private readonly string hc;
    private Fleet? fleet;
    private long refreshAt;
    public string Session { get; }
    public string? LastError { get; private set; }

    public Daemon(string root, bool smoke)
    {
        string binary = Path.Combine(root, "reflexd.exe");
        hc = Path.Combine(root, "hc", "herdr-core.exe");
        if (!File.Exists(binary) || !File.Exists(hc))
            throw new FileNotFoundException("Run windows/build.ps1 to prepare reflexd and herdr-core.");
        Session = smoke ? Environment.GetEnvironmentVariable("HC_SESSION") ??
            throw new InvalidOperationException("Smoke requires an isolated HC_SESSION.") : "reflex-win";
        using var portProbe = new TcpListener(IPAddress.Loopback, 0);
        portProbe.Start();
        var port = ((IPEndPoint)portProbe.LocalEndpoint).Port;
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
        env["REFLEX_PORT"] = port.ToString();
        env["REFLEX_TOKEN"] = token;
        portProbe.Stop();
        child = Process.Start(info) ?? throw new InvalidOperationException("Cannot start reflexd.");
        child.ErrorDataReceived += (_, e) => { if (e.Data != null) LastError = e.Data; };
        child.BeginErrorReadLine();
        child.BeginOutputReadLine(); // Drain startup JSON; never mix it into the caller's telemetry.
        http = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
        {
            BaseAddress = new Uri($"http://127.0.0.1:{port}/"), Timeout = TimeSpan.FromSeconds(4)
        };
        http.DefaultRequestHeaders.Authorization = new("Bearer", token);
    }

    public async Task<(Snapshot, Fleet)> Read(CancellationToken token)
    {
        if (child.HasExited) throw new InvalidOperationException($"reflexd exited ({child.ExitCode}).");
        var state = await http.GetFromJsonAsync<Snapshot>("api/state", token)
            ?? throw new InvalidDataException("Empty daemon state.");
        if (fleet == null || Environment.TickCount64 >= refreshAt)
        {
            fleet = await http.GetFromJsonAsync<Fleet>("api/config", token)
                ?? throw new InvalidDataException("Empty machine inventory.");
            refreshAt = Environment.TickCount64 + 10000;
        }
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
        http.Dispose();
        if (!child.HasExited) child.Kill();
        child.Dispose();
    }
}
