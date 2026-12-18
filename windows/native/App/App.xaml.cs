using Microsoft.UI.Xaml;
using Reflex.Client;

namespace Reflex;

public partial class App : Application
{
    private RailWindow? window;
    private Daemon? daemon;
    private readonly CancellationTokenSource stop = new();

    public App() => InitializeComponent();

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        bool smoke = Environment.GetCommandLineArgs().Contains("--smoke");
        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../../.runtime"));
        root = Environment.GetEnvironmentVariable("REFLEX_RUNTIME_DIR") ?? root;
        if (Environment.GetCommandLineArgs().Contains("--probe-buttons"))
        {
            try
            {
                window = new RailWindow();
                var geometry = await window.CheckTerminalButtons();
                File.WriteAllText(Path.Combine(root, "buttons.txt"), "PASS WinUI: passive edge, scaled bounds, Escape, stable panes, one Peek, stale/reconnect, exact shell/attach intents; " + geometry);
            }
            catch (Exception ex)
            {
                File.WriteAllText(Path.Combine(root, "buttons.txt"), "FAIL " + ex);
                Environment.ExitCode = 1;
            }
            finally { window?.Close(); Exit(); }
            return;
        }
        string? error = null;
        try
        {
            window = new RailWindow();
            window.Closed += (_, _) => { stop.Cancel(); daemon?.Dispose(); };
            if (!smoke) window.ShowEdge();
            using var probe = smoke ? null : PaintProbe.FromArguments();
            daemon = new Daemon(root, smoke);
            window.TerminalRequested += daemon.OpenTerminal;
            int attempts = 0;
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    var (state, fleet) = await daemon.Read(stop.Token);
                    if (stop.IsCancellationRequested) return;
                    window.Render(state, fleet, daemon.Session);
                    if (state.Herdr) probe?.InventoryReady();
                    error = null;
                    var expected = Environment.GetEnvironmentVariable("REFLEX_EXPECT_PANE")?.Split(',');
                    if (smoke && state.Herdr && expected is { Length: > 0 } &&
                        expected.All(p => state.Agents.Any(a => a.Pane == p)))
                    {
                        File.WriteAllText(Path.Combine(root, "smoke.txt"), $"PASS WinUI · {state.Agents.Length} agent(s)");
                        window.Close();
                        return;
                    }
                }
                catch (Exception ex) when (!stop.IsCancellationRequested)
                {
                    error = ex.Message;
                    window.Offline(error);
                }
                if (smoke && ++attempts >= 24)
                    throw new TimeoutException(error ?? "Expected fixture missing from daemon inventory.");
                await Task.Delay(smoke ? 500 : 2000, stop.Token);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (smoke)
            {
                File.WriteAllText(Path.Combine(root, "smoke.txt"), "FAIL " + ex + Environment.NewLine + daemon?.LastError);
                Environment.ExitCode = 1;
                window?.Close();
                Exit();
            }
            else window?.Offline(ex.Message);
        }
    }
}
