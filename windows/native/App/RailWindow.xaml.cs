using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Reflex.Client;

namespace Reflex;

internal sealed partial class RailWindow : Window
{
    private readonly Dictionary<string, AgentRow> agentRows = new(StringComparer.Ordinal);
    private readonly Dictionary<string, StackPanel> hostRows = new(StringComparer.Ordinal);
    private Snapshot? previous;
    private Fleet? previousFleet;
    private string? previousSession;
    private int agentCount;
    private readonly TextBlock attentionHeading = SectionHeading();
    private readonly TextBlock otherHeading = SectionHeading();
    private int ExpandedHeightDip => agentRows.Count switch { 0 => 288, <= 2 => 387, _ => 490 };
    private bool keyboardFocus;
    private string? peekPane;

    public event Action<string?, string>? TerminalRequested;

    public RailWindow()
    {
        InitializeComponent();
        InitializeEdge();
    }

    public void Offline(string reason) => Unavailable("Disconnected", reason);

    private void Unavailable(string label, string reason)
    {
        previous = null;
        Connection.Text = "Offline";
        ConnectionDetail.Text = label;
        ToolTipService.SetToolTip(ConnectionDetail, reason);
        CountLabel.Text = "";
        attentionHeading.Text = "Last known waiting";
        AutomationProperties.SetName(EdgeTab, "Reflex offline, open last known inventory");
        ToolTipService.SetToolTip(EdgeTab, AutomationProperties.GetName(EdgeTab));
        Inventory.IsEnabled = false;
        foreach (var row in agentRows.Values)
        {
            row.Terminal.IsEnabled = false;
            row.ShowPeek(null);
        }
        foreach (var host in hostRows.Values) ((Button)host.Children[1]).IsEnabled = false;
        ShowNotice("Can't reach herdr-core", agentCount == 0
            ? "Reflex will retry automatically. No terminal actions are available while it reconnects."
            : "Showing last known agents. Terminal actions are disabled until Reflex reconnects.");
        Footer.Text = "Waiting to reconnect";
    }

    public void Render(Snapshot state, Fleet fleet, string session)
    {
        if (!state.Herdr)
        {
            Unavailable("Waiting for herdr-core", "Terminal actions require a current core inventory.");
            return;
        }
        if (previous != null && previousSession == session && previousFleet != null &&
            previous.Agents.SequenceEqual(state.Agents) && previous.Inbox.SequenceEqual(state.Inbox) &&
            previousFleet.Machines.SequenceEqual(fleet.Machines) &&
            previousFleet.MachineStates.Count == fleet.MachineStates.Count &&
            previousFleet.MachineStates.All(pair => fleet.MachineStates.GetValueOrDefault(pair.Key) == pair.Value)) return;

        previous = state;
        previousFleet = fleet;
        previousSession = session;
        int previousHeight = ExpandedHeightDip;
        Connection.Text = "Connected";
        ConnectionDetail.Text = "herdr-core available";
        ToolTipService.SetToolTip(ConnectionDetail, $"Connected to {session}");
        Inventory.IsEnabled = true;
        Footer.Text = "Ctrl+\\ detaches from a terminal";

        string HostStatus(string machine) => machine == "This PC" ? "connected" :
            fleet.MachineStates.GetValueOrDefault(machine, "unknown");
        // Full pane addresses are unique, not short pane numbers. An ambiguous address must never open a terminal.
        var agents = state.Agents.GroupBy(a => a.Pane, StringComparer.Ordinal)
            .Where(group => !string.IsNullOrWhiteSpace(group.Key) && group.Count() == 1)
            .Select(group => group.Single()).ToArray();
        bool NeedsAttention(Agent agent) => agent.Status == "blocked" && HostStatus(agent.Machine) == "connected";
        agentCount = agents.Length;
        CountLabel.Text = agentCount == 1 ? "1 agent" : $"{agentCount} agents";
        var waiting = agents.Count(NeedsAttention);
        AutomationProperties.SetName(EdgeTab, $"Open Reflex, {CountLabel.Text}, {waiting} waiting");
        ToolTipService.SetToolTip(EdgeTab, AutomationProperties.GetName(EdgeTab));
        if (agents.Length != state.Agents.Length)
            ShowNotice("Inventory incomplete", "Reflex hid panes whose identity it could not verify.");
        else if (agentCount == 0)
            ShowNotice("No agents running", "Open a shell on a connected machine, then start your coding CLI. It will appear here.");
        else
            InventoryNotice.Visibility = Visibility.Collapsed;
        var panes = agents.Select(a => a.Pane).ToHashSet(StringComparer.Ordinal);
        foreach (var gone in agentRows.Keys.Where(key => !panes.Contains(key)).ToArray())
        {
            var row = agentRows[gone];
            row.Terminal.IsEnabled = false;
            AgentRows.Children.Remove(row.Container);
            agentRows.Remove(gone);
        }

        var questions = state.Inbox.Where(i => i.Kind == "ask").ToLookup(i => i.Pane, StringComparer.Ordinal);
        var waitingPanes = agents.Where(a => a.Status == "blocked" && HostStatus(a.Machine) == "connected" && questions.Contains(a.Pane))
            .Select(a => a.Pane).ToHashSet(StringComparer.Ordinal);
        if (peekPane == null || !waitingPanes.Contains(peekPane))
            peekPane = waitingPanes.FirstOrDefault();
        foreach (var agent in agents)
        {
            if (!agentRows.TryGetValue(agent.Pane, out var row))
            {
                var button = TerminalButton("Open terminal", agent.Pane, agent.Machine);
                row = new AgentRow(button);
                agentRows.Add(agent.Pane, row);
            }
            // Move existing rows between groups without replacing their terminal controls.
            row.Update(agent, HostStatus(agent.Machine));
            row.ShowPeek(agent.Pane == peekPane ? questions[agent.Pane].MaxBy(i => i.Id) : null);
        }

        attentionHeading.Text = $"Needs attention ({waiting})";
        var remaining = agents.Where(a => !NeedsAttention(a))
            .OrderBy(a => a.Status == "working" && HostStatus(a.Machine) == "connected" ? 0 : 1)
            .ThenBy(a => a.Pane, StringComparer.Ordinal);
        otherHeading.Text = waiting == 0 ? "Agents" : "Other agents";
        List<UIElement> order = [];
        if (waiting > 0)
        {
            order.Add(attentionHeading);
            order.AddRange(agents.Where(NeedsAttention).OrderBy(a => a.Pane, StringComparer.Ordinal)
                .Select(a => agentRows[a.Pane].Container));
        }
        if (agentCount > waiting)
        {
            order.Add(otherHeading);
            order.AddRange(remaining.Select(a => agentRows[a.Pane].Container));
        }
        ReorderAgentRows(order);

        var machines = new[] { "This PC" }.Concat(fleet.Machines).Concat(agents.Select(a => a.Machine))
            .Distinct(StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal);
        foreach (var gone in hostRows.Keys.Where(key => !machines.Contains(key)).ToArray())
        {
            ((Button)hostRows[gone].Children[1]).IsEnabled = false;
            HostRows.Children.Remove(hostRows[gone]);
            hostRows.Remove(gone);
        }
        foreach (var machine in machines)
        {
            if (!hostRows.TryGetValue(machine, out var host))
            {
                host = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                host.Children.Add(new TextBlock { FontSize = 12, VerticalAlignment = VerticalAlignment.Center });
                host.Children.Add(TerminalButton("New shell", null, machine));
                hostRows.Add(machine, host);
                HostRows.Children.Add(host);
            }
            string status = HostStatus(machine);
            ((TextBlock)host.Children[0]).Text = $"{machine} · {status}";
            ((Button)host.Children[1]).IsEnabled = status == "connected";
        }
        if (expanded && previousHeight != ExpandedHeightDip) Reposition();
    }

    private void ShowNotice(string title, string message)
    {
        InventoryTitle.Text = title;
        InventoryMessage.Text = message;
        InventoryNotice.Visibility = Visibility.Visible;
    }

    private static TextBlock SectionHeading()
    {
        var heading = new TextBlock
        {
            FontSize = 13, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Margin = new Thickness(1, 4, 0, 1)
        };
        AutomationProperties.SetHeadingLevel(heading, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level2);
        return heading;
    }

    private void ReorderAgentRows(List<UIElement> order)
    {
        var children = AgentRows.Children;
        var keep = order.ToHashSet();
        for (int index = children.Count - 1; index >= 0; index--)
            if (!keep.Contains(children[index])) children.RemoveAt(index);
        for (int index = 0; index < order.Count; index++)
        {
            var item = order[index];
            if (index < children.Count && ReferenceEquals(children[index], item)) continue;
            int prior = children.IndexOf(item);
            if (prior >= 0) children.RemoveAt(prior);
            children.Insert(index, item);
        }
    }

    private Button TerminalButton(string label, string? pane, string machine)
    {
        var button = new Button { Content = label, IsEnabled = false, FontSize = 12 };
        AutomationProperties.SetAutomationId(button, pane == null ? $"shell:{machine}" : $"attach:{pane}");
        AutomationProperties.SetName(button, pane == null ? $"{label} on {machine}" : $"{label} {pane} on {machine}");
        button.Click += (_, _) =>
        {
            if (!button.IsEnabled || !Inventory.IsEnabled) return;
            try { TerminalRequested?.Invoke(pane, machine); }
            catch (Exception ex) { Footer.Text = ex.Message; }
        };
        return button;
    }

    private sealed class AgentRow
    {
        private readonly TextBlock title = Label(15);
        private readonly TextBlock metadata = Label(12);
        private readonly TextBlock activity = Label(12);
        private readonly TextBlock peekText = new()
        {
            FontSize = 12, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 3
        };
        private readonly Border peek;
        public Button Terminal { get; }
        public Border Container { get; }

        public AgentRow(Button terminal)
        {
            Terminal = terminal;
            title.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
            var content = new StackPanel { Spacing = 3 };
            content.Children.Add(title);
            content.Children.Add(metadata);
            content.Children.Add(activity);
            var grid = new Grid { ColumnSpacing = 6, RowSpacing = 6 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetColumn(Terminal, 1);
            Terminal.VerticalAlignment = VerticalAlignment.Center;
            grid.Children.Add(content);
            grid.Children.Add(Terminal);
            peek = new Border
            {
                Child = peekText, Padding = new Thickness(8, 5, 8, 5), CornerRadius = new CornerRadius(6),
                Background = Resource("ControlFillColorDefaultBrush"), Visibility = Visibility.Collapsed
            };
            AutomationProperties.SetAutomationId(peek, "agent-peek");
            Grid.SetRow(peek, 1);
            Grid.SetColumnSpan(peek, 2);
            grid.Children.Add(peek);
            Container = new Border
            {
                Child = grid, Padding = new Thickness(9, 7, 8, 7), CornerRadius = new CornerRadius(8),
                Background = Resource("LayerFillColorDefaultBrush")
            };
        }

        public void Update(Agent agent, string hostStatus)
        {
            title.Text = string.IsNullOrWhiteSpace(agent.Name) ? agent.Kind : agent.Name;
            var path = (agent.Cwd ?? "").TrimEnd('/', '\\');
            string project = path[(path.LastIndexOfAny(['/', '\\']) + 1)..];
            metadata.Text = string.IsNullOrWhiteSpace(project) ? agent.Machine : $"{project} · {agent.Machine}";
            ToolTipService.SetToolTip(metadata, agent.Cwd);
            activity.Text = hostStatus != "connected" ? $"Last seen: {agent.Activity} ({hostStatus})"
                : agent.Status == "blocked" ? "Needs attention" : agent.Activity;
            Terminal.IsEnabled = hostStatus == "connected";
        }

        public void ShowPeek(Card? question)
        {
            var text = question is null ? "" : $"Waiting · {question.Title}\n{question.Body}";
            peekText.Text = text;
            ToolTipService.SetToolTip(peek, question is null ? null : text);
            peek.Visibility = question is null ? Visibility.Collapsed : Visibility.Visible;
        }

        private static TextBlock Label(double size) =>
            new() { FontSize = size, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap };

        private static Brush Resource(string key) => (Brush)Application.Current.Resources[key];
    }
}
