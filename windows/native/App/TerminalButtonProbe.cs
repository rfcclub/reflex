using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Reflex.Client;

namespace Reflex;

// Synthetic inventory, real WinUI buttons and production argument builder.
// Stop at the process boundary: no shells, agent calls or user terminal input.
internal sealed partial class RailWindow
{
    internal async Task CheckTerminalButtons()
    {
        const string session = "rxprobe-buttons";
        var local = new Agent("t1", "Local", "claude", "working", "C:\\Test", null);
        var remote = new Agent("mini/t1", "Remote", "codex", "blocked", "/tmp", null);
        var state = new Snapshot(true, [local, remote], []);
        var fleet = new Fleet(["mini"], new() { ["mini"] = "connected" });
        var calls = new List<(string? Pane, string Machine)>();
        TerminalRequested += (pane, machine) => calls.Add((pane, machine));

        Button Find(string id)
        {
            var button = Buttons(Cards).Single(b => AutomationProperties.GetAutomationId(b) == id);
            if (string.IsNullOrWhiteSpace(AutomationProperties.GetName(button)))
                throw new InvalidOperationException($"Missing accessible name for {id}");
            return button;
        }
        async Task Invoke(string id, string? pane, string machine, params string[] arguments)
        {
            var button = Find(id);
            if (!button.IsEnabled || !Inventory.IsEnabled) throw new InvalidOperationException($"Disabled: {id}");
            var peer = new ButtonAutomationPeer(button);
            var provider = (IInvokeProvider)peer.GetPattern(PatternInterface.Invoke);
            calls.Clear();
            provider.Invoke();
            for (int i = 0; calls.Count == 0 && i < 100; i++) await Task.Delay(10);
            if (calls.Count != 1 || calls[0] != (pane, machine))
                throw new InvalidOperationException($"Wrong launch target or count: {id}");
            var info = Daemon.TerminalStartInfo("herdr-core.exe", session, calls[0].Pane, calls[0].Machine);
            if (info.FileName != "herdr-core.exe" || info.UseShellExecute ||
                info.Environment["HC_SESSION"] != session || info.Environment.ContainsKey("HC_SOCKET") ||
                info.Environment.ContainsKey("HC_TERMINAL_ID") || !info.ArgumentList.SequenceEqual(arguments))
                throw new InvalidOperationException($"Unexpected launch arguments: {id}");
        }

        Render(state, fleet, session);
        await Invoke("shell:This PC", null, "This PC", "run");
        await Invoke("shell:mini", null, "mini", "run", "--on", "mini");
        await Invoke("attach:t1", "t1", "This PC", "attach", "--", "t1");
        await Invoke("attach:mini/t1", "mini/t1", "mini", "attach", "--", "mini/t1");
        Offline("Synthetic outage");
        if (Inventory.IsEnabled) throw new InvalidOperationException("Offline inventory remained active.");
        Render(state with { Herdr = false }, fleet, session);
        if (Buttons(Cards).Any(b => b.IsEnabled)) throw new InvalidOperationException("Stale core admitted a command.");
        Render(state, new Fleet(["mini"], new() { ["mini"] = "disconnected" }), session);
        if (Find("shell:mini").IsEnabled || Find("attach:mini/t1").IsEnabled || !Find("attach:t1").IsEnabled)
            throw new InvalidOperationException("Incorrect partition after remote outage.");
        Render(state, fleet, session);
        if (calls.Count != 1) throw new InvalidOperationException("Unexpected automatic replay.");
        await Invoke("attach:mini/t1", "mini/t1", "mini", "attach", "--", "mini/t1");
    }

    private static IEnumerable<Button> Buttons(UIElement element)
    {
        if (element is Button button) yield return button;
        if (element is Border { Child: { } child })
            foreach (var nested in Buttons(child)) yield return nested;
        if (element is Panel panel)
            foreach (var item in panel.Children)
                foreach (var nested in Buttons(item)) yield return nested;
    }
}
