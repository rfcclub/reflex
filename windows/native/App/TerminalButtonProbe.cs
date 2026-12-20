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
    internal async Task<string> CheckTerminalButtons()
    {
        EnsureTopmost();
        var style = GetWindowLongPtr(hwnd, ExStyle);
        if (!AppWindow.IsShownInSwitchers || (style & (AppWindowStyle | Topmost | NoActivate | ToolWindow)) !=
            (AppWindowStyle | Topmost | NoActivate) || IsWindowVisible(hwnd))
            throw new InvalidOperationException("A hidden passive icon must be taskbar-eligible and topmost without showing.");
        if (EdgeTab.Content is not Image || string.IsNullOrWhiteSpace(AutomationProperties.GetName(EdgeTab)) ||
            string.IsNullOrWhiteSpace(ToolTipService.GetToolTip(EdgeTab)?.ToString()) ||
            !File.Exists(Path.Combine(AppContext.BaseDirectory, "Assets", "Reflex.png")))
            throw new InvalidOperationException("The collapsed icon art, accessible name or tooltip is missing.");
        var monitor = new Windows.Graphics.RectInt32(-1920, -120, 1920, 1040);
        var at96 = EdgeBounds(monitor, 96, false);
        var at144 = EdgeBounds(monitor, 144, true);
        var at192 = EdgeBounds(monitor, 192, true);
        if (at96.Width != 39 || at96.Height != 39 || at144.Width != 528 || at192.Width != 704 ||
            at96.X + at96.Width != 0 || at144.X + at144.Width != 0 || at192.X + at192.Width != 0 ||
            at192.Y < monitor.Y || at192.Y + at192.Height > monitor.Y + monitor.Height)
            throw new InvalidOperationException("Rail failed to fit a scaled work area left of the primary display.");
        var compact = CheckEdgeGeometry(false);
        int compactWidth = AppWindow.Size.Width;
        if (expanded || EdgeTab.Visibility != Visibility.Visible || ExpandedRail.Visibility != Visibility.Collapsed)
            throw new InvalidOperationException("Window did not start as a collapsed tab.");
        var edgePeer = new ButtonAutomationPeer(EdgeTab);
        ((IInvokeProvider)edgePeer.GetPattern(PatternInterface.Invoke)).Invoke();
        for (int i = 0; !expanded && i < 100; i++) await Task.Delay(10);
        if (!expanded || AppWindow.Size.Width <= compactWidth || ExpandedRail.Visibility != Visibility.Visible)
            throw new InvalidOperationException("Edge button did not open a compact rail.");
        var wide = CheckEdgeGeometry(true);
        if (!HandleRailKey(Windows.System.VirtualKey.Escape) || expanded || AppWindow.Size.Width != compactWidth)
            throw new InvalidOperationException("Escape did not return to the skinny tab.");
        var collapsed = CheckEdgeGeometry(false);
        HandleWindowActivation(WindowActivationState.CodeActivated);
        if (!expanded || !pinned || !keyboardFocus || (GetWindowLongPtr(hwnd, ExStyle) & NoActivate) != 0)
            throw new InvalidOperationException("Explicit activation did not reopen and focus the rail.");
        HandleWindowActivation(WindowActivationState.Deactivated);
        if (keyboardFocus || (GetWindowLongPtr(hwnd, ExStyle) & (AppWindowStyle | NoActivate)) != (AppWindowStyle | NoActivate))
            throw new InvalidOperationException("Losing activation did not restore the passive taskbar window.");
        await InvokeClickAndWait(EdgeTab, edgePeer);
        if (!expanded || !pinned || ExpandedRail.Visibility != Visibility.Visible)
            throw new InvalidOperationException("Late EdgeTab click after activation collapsed the rail.");
        await InvokeClickAndWait(CollapseButton, new ButtonAutomationPeer(CollapseButton));
        if (expanded || pinned || EdgeTab.Visibility != Visibility.Visible || AppWindow.Size.Width != compactWidth)
            throw new InvalidOperationException("Explicit collapse did not restore the compact icon.");

        static async Task InvokeClickAndWait(Button button, ButtonAutomationPeer peer)
        {
            int clicks = 0;
            RoutedEventHandler observed = (_, _) => clicks++;
            button.Click += observed;
            try
            {
                ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
                for (int i = 0; clicks == 0 && i < 100; i++) await Task.Delay(10);
                if (clicks != 1) throw new InvalidOperationException("Expected a delivered single Click.");
            }
            finally { button.Click -= observed; }
        }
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

        Render(state with { Agents = [] }, fleet, session);
        if (ExpandedHeightDip != 288 || InventoryTitle.Text != "No agents running" ||
            InventoryNotice.Visibility != Visibility.Visible || Connection.Text != "Connected" ||
            AgentRows.Children.Count != 0)
            throw new InvalidOperationException("Empty connected inventory did not show a compact, actionable notice.");
        var emptyPanel = CheckEdgeGeometry(true);
        Render(state, fleet, session);
        if (ExpandedHeightDip != 387 || InventoryNotice.Visibility != Visibility.Collapsed ||
            !ReferenceEquals(AgentRows.Children[0], attentionHeading) || attentionHeading.Text != "Needs attention (1)" ||
            !ReferenceEquals(AgentRows.Children[1], agentRows["mini/t1"].Container) ||
            !ReferenceEquals(AgentRows.Children[2], otherHeading) ||
            !ReferenceEquals(AgentRows.Children[3], agentRows["t1"].Container))
            throw new InvalidOperationException("Attention did not precede the working agent, with the same exact pane identities.");
        var populatedPanel = CheckEdgeGeometry(true);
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
        if (Connection.Text != "Offline" || InventoryTitle.Text != "Can't reach herdr-core" ||
            attentionHeading.Text != "Last known waiting" || InventoryNotice.Visibility != Visibility.Visible ||
            !ReferenceEquals(Find("attach:mini/t1"), nativeRemoteButton))
            throw new InvalidOperationException("Disconnected panel did not clearly separate stale inventory from current work.");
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
        return $"compact {compact}; expanded {wide}; collapsed {collapsed}; empty {emptyPanel}; attention/populated {populatedPanel}; offline state verified; late Open and explicit Collapse verified";
    }


    private string CheckEdgeGeometry(bool open)
    {
        var display = Microsoft.UI.Windowing.DisplayArea.GetFromWindowId(AppWindow.Id,
            Microsoft.UI.Windowing.DisplayAreaFallback.Primary);
        var work = display.WorkArea;
        var dpi = GetDpiForWindow(hwnd);
        var expected = EdgeBounds(work, dpi, open, ExpandedHeightDip);
        if (IsWindowVisible(hwnd) || (GetWindowLongPtr(hwnd, -20) & 0x08000000) == 0)
            throw new InvalidOperationException("Geometry probe must stay hidden and nonactivating.");
        if (!GetWindowRect(hwnd, out var outer) || !GetClientRect(hwnd, out var client))
            throw new InvalidOperationException("Could not measure native edge and client rectangles.");

        double dipPerPixel = 96.0 / dpi;
        double clientWidth = (client.Right - client.Left) * dipPerPixel;
        double clientHeight = (client.Bottom - client.Top) * dipPerPixel;
        if (clientWidth <= 0 || clientHeight <= 0) throw new InvalidOperationException("Empty edge client.");
        if (!open) EdgeTab.ApplyTemplate();
        RailSurface.Measure(new Windows.Foundation.Size(clientWidth, clientHeight));
        RailSurface.Arrange(new Windows.Foundation.Rect(0, 0, clientWidth, clientHeight));
        RailSurface.UpdateLayout();

        var actualWidth = outer.Right - outer.Left;
        var actualHeight = outer.Bottom - outer.Top;
        string receipt = $"dpi={dpi} expected={expected.X},{expected.Y} {expected.Width}x{expected.Height} " +
            $"native={outer.Left},{outer.Top} {actualWidth}x{actualHeight} client={clientWidth}x{clientHeight}";
        if (outer.Left != expected.X || outer.Top != expected.Y || actualWidth != expected.Width ||
            actualHeight != expected.Height || outer.Right != work.X + work.Width)
            throw new InvalidOperationException("Native edge geometry does not fit the requested work-area strip: " + receipt);
        if (open) return receipt;

        var offset = EdgeTab.ActualOffset;
        var padding = EdgeTab.Padding;
        var glyph = (FrameworkElement)EdgeTab.Content;
        // No compositor is attached in the hidden probe, so measure the real glyph
        // content at its natural size and check the centered button's available space.
        glyph.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        var glyphSize = glyph.DesiredSize;
        if (EdgeTab.ActualWidth <= 0 || EdgeTab.ActualHeight <= 0 || offset.X < -0.5 || offset.Y < -0.5 ||
            offset.X + EdgeTab.ActualWidth > clientWidth + 0.5 || offset.Y + EdgeTab.ActualHeight > clientHeight + 0.5 ||
            EdgeTab.HorizontalContentAlignment != HorizontalAlignment.Center ||
            EdgeTab.VerticalContentAlignment != VerticalAlignment.Center ||
            glyphSize.Width <= 0 || glyphSize.Height <= 0 ||
            glyphSize.Width + padding.Left + padding.Right > EdgeTab.ActualWidth ||
            glyphSize.Height + padding.Top + padding.Bottom > EdgeTab.ActualHeight)
            throw new InvalidOperationException($"Collapsed tab/glyph does not fit: {receipt}; " +
                $"button={offset.X},{offset.Y} {EdgeTab.ActualWidth}x{EdgeTab.ActualHeight} glyph={glyphSize}");
        return receipt + $" button={offset.X},{offset.Y} {EdgeTab.ActualWidth}x{EdgeTab.ActualHeight} glyph={glyphSize}";
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct ProbeRect { public int Left, Top, Right, Bottom; }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint handle, out ProbeRect value);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool GetClientRect(nint handle, out ProbeRect value);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(nint handle);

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
