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
        if (AppWindow.IsShownInSwitchers || AppWindow.Presenter is not Microsoft.UI.Windowing.OverlappedPresenter { IsAlwaysOnTop: true } ||
            (GetWindowLongPtr(hwnd, -20) & 0x08000000) == 0)
            throw new InvalidOperationException("Edge window is not passive, on top, and hidden from task switching.");
        var monitor = new Windows.Graphics.RectInt32(-1920, -120, 1920, 1040);
        var at96 = EdgeBounds(monitor, 96, false);
        var at144 = EdgeBounds(monitor, 144, true);
        var at192 = EdgeBounds(monitor, 192, true);
        if (at96.Width != 39 || at144.Width != 528 || at192.Width != 704 ||
            at96.X + at96.Width != 0 || at144.X + at144.Width != 0 || at192.X + at192.Width != 0 ||
            at192.Y < monitor.Y || at192.Y + at192.Height > monitor.Y + monitor.Height)
            throw new InvalidOperationException("Rail failed to fit a scaled work area left of the primary display.");
        int compactWidth = AppWindow.Size.Width;
        if (expanded || EdgeTab.Visibility != Visibility.Visible || ExpandedRail.Visibility != Visibility.Collapsed)
            throw new InvalidOperationException("Window did not start as a collapsed tab.");
        var edgePeer = new ButtonAutomationPeer(EdgeTab);
        ((IInvokeProvider)edgePeer.GetPattern(PatternInterface.Invoke)).Invoke();
        for (int i = 0; !expanded && i < 100; i++) await Task.Delay(10);
        if (!expanded || AppWindow.Size.Width <= compactWidth || ExpandedRail.Visibility != Visibility.Visible)
            throw new InvalidOperationException("Edge button did not open a compact rail.");
        if (!HandleRailKey(Windows.System.VirtualKey.Escape) || expanded || AppWindow.Size.Width != compactWidth)
            throw new InvalidOperationException("Escape did not return to the skinny tab.");
        SetExpanded(true);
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
        var nativeRemoteButton = Find("attach:mini/t1");
        Render(state with { Agents = [remote with { Name = "Renamed remote", Status = "working" }, local] }, fleet, session);
        if (!ReferenceEquals(nativeRemoteButton, Find("attach:mini/t1")))
            throw new InvalidOperationException("Refreshing the same pane replaced its native control.");
        await Invoke("shell:This PC", null, "This PC", "run");
        await Invoke("shell:mini", null, "mini", "run", "--on", "mini");
        await Invoke("attach:t1", "t1", "This PC", "attach", "--", "t1");
        await Invoke("attach:mini/t1", "mini/t1", "mini", "attach", "--", "mini/t1");
        var remoteQuestion = new Card(1, "mini/t1", "ask", "Remote fixture question", "No external action");
        var localQuestion = new Card(2, "t1", "ask", "Local fixture question", "No external action");
        Render(state with { Agents = [local with { Status = "blocked" }, remote], Inbox = [remoteQuestion, localQuestion] }, fleet, session);
        if (agentRows.Values.Count(row => HasPeek(row.Container)) != 1)
            throw new InvalidOperationException("A single Peek must be visible even with two blocked panes.");
        Offline("Synthetic outage");
        if (agentRows.Values.Any(row => HasPeek(row.Container)))
            throw new InvalidOperationException("Offline must hide Peek.");
        if (Inventory.IsEnabled) throw new InvalidOperationException("Offline inventory remained active.");
        Render(state with { Herdr = false, Agents = [] }, fleet, session);
        if (!ReferenceEquals(nativeRemoteButton, Find("attach:mini/t1")))
            throw new InvalidOperationException("An empty stale inventory removed the last known row.");
        if (Buttons(Cards).Any(b => b.IsEnabled)) throw new InvalidOperationException("Stale core admitted a command.");
        Render(state, new Fleet(["mini"], new() { ["mini"] = "disconnected" }), session);
        if (Find("shell:mini").IsEnabled || Find("attach:mini/t1").IsEnabled || !Find("attach:t1").IsEnabled)
            throw new InvalidOperationException("Incorrect partition after remote outage.");
        Render(state, fleet, session);
        if (calls.Count != 1) throw new InvalidOperationException("Unexpected automatic replay.");
        Render(state with { Agents = [local, remote, remote with { Name = "Ambiguous" }] }, fleet, session);
        if (nativeRemoteButton.IsEnabled || Buttons(Cards).Any(b => AutomationProperties.GetAutomationId(b) == "attach:mini/t1"))
            throw new InvalidOperationException("An ambiguous pane remained actionable.");
        Render(state, fleet, session);
        foreach (var theme in new[] { ElementTheme.Dark, ElementTheme.Light })
        {
            RailSurface.RequestedTheme = theme;
            RailSurface.UpdateLayout();
        }
        await Invoke("attach:mini/t1", "mini/t1", "mini", "attach", "--", "mini/t1");
    }

    private static bool HasPeek(Border row) => row.Child is Panel panel && panel.Children
        .OfType<Border>().Any(part => AutomationProperties.GetAutomationId(part) == "agent-peek" && part.Visibility == Visibility.Visible);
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
