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
        Connection.Text = label;
        ToolTipService.SetToolTip(Connection, reason);
        CountLabel.Text = "Offline";
        TabCount.Text = "!";
        AutomationProperties.SetName(EdgeTab, "Reflex offline, open last known inventory");
        ToolTipService.SetToolTip(EdgeTab, AutomationProperties.GetName(EdgeTab));
        Inventory.IsEnabled = false;
        foreach (var row in agentRows.Values)
        {
            row.Terminal.IsEnabled = false;
            row.ShowPeek(null);
        }
        foreach (var host in hostRows.Values) ((Button)host.Children[1]).IsEnabled = false;
        InventoryMessage.Text = agentCount == 0 ? "No connected inventory." : "Last known inventory. Terminal actions are unavailable.";
        InventoryMessage.Visibility = Visibility.Visible;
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
        agentCount = state.Agents.Length;
        CountLabel.Text = $"{agentCount} agents";
        Connection.Text = "Connected";
        ToolTipService.SetToolTip(Connection, $"Connected to {session}");
        TabCount.Text = agentCount > 99 ? "99+" : agentCount.ToString();
        var waiting = state.Agents.Count(a => a.Status == "blocked");
        AutomationProperties.SetName(EdgeTab, $"Open Reflex, {agentCount} agents, {waiting} waiting");
        ToolTipService.SetToolTip(EdgeTab, AutomationProperties.GetName(EdgeTab));
        Inventory.IsEnabled = true;
        InventoryMessage.Text = agentCount == 0 ? "No agents yet. Start a supported CLI in herdr-core." : "";
        InventoryMessage.Visibility = InventoryMessage.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Footer.Text = $"{state.Inbox.Length} inbox items  ·  Ctrl+\\ detaches the terminal";

        string HostStatus(string machine) => machine == "This PC" ? "connected" :
            fleet.MachineStates.GetValueOrDefault(machine, "unknown");
        // Full pane addresses are unique, not short pane numbers. An ambiguous address must never open a terminal.
        var agents = state.Agents.GroupBy(a => a.Pane, StringComparer.Ordinal)
            .Where(group => !string.IsNullOrWhiteSpace(group.Key) && group.Count() == 1)
            .Select(group => group.Single()).ToArray();
        if (agents.Length != state.Agents.Length)
        {
            InventoryMessage.Text = "Ambiguous or missing pane addresses are hidden.";
            InventoryMessage.Visibility = Visibility.Visible;
        }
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
                AgentRows.Children.Add(row.Container);
            }
            // Surviving controls stay in place even when the daemon reorders inventory.
            row.Update(agent, HostStatus(agent.Machine));
            row.ShowPeek(agent.Pane == peekPane ? questions[agent.Pane].MaxBy(i => i.Id) : null);
        }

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
        private readonly TextBlock title = Label(14);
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
            var content = new StackPanel { Spacing = 2 };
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
            var marker = agent.Status switch { "working" => "●", "blocked" => "◉", "done" => "✓", _ => "○" };
            activity.Text = hostStatus == "connected" ? $"{marker} {agent.Activity}" : $"○ {hostStatus} · last seen {agent.Activity}";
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
