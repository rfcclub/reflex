using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Reflex.Client;

namespace Reflex;

internal sealed partial class RailWindow : Window
{
    private string? previous;
    public event Action<string?, string>? TerminalRequested;

    public RailWindow()
    {
        InitializeComponent();
        SystemBackdrop = new DesktopAcrylicBackdrop();
        var work = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        int width = Math.Min(420, work.Width - 32), height = Math.Min(620, work.Height - 32);
        AppWindow.MoveAndResize(new(work.X + work.Width - width - 16, work.Y + (work.Height - height) / 2, width, height));
    }

    public void Offline(string reason)
    {
        Connection.Text = "Disconnected · " + reason;
        CountLabel.Text = "Offline";
        Cards.Opacity = .5;
        Cards.IsHitTestVisible = false;
        Inventory.IsEnabled = false;
    }

    public void Render(Snapshot state, Fleet fleet, string session)
    {
        Cards.Opacity = 1;
        Cards.IsHitTestVisible = true;
        Inventory.IsEnabled = true;
        CountLabel.Text = $"{state.Agents.Length} agents";
        Connection.Text = state.Herdr ? "Connected · " + session : "Waiting for herdr-core";
        Footer.Text = $"{state.Inbox.Length} inbox items   ·   Ctrl+\\ detaches the hc viewer";
        string signature = System.Text.Json.JsonSerializer.Serialize(new { state, fleet });
        if (previous == signature) return;
        previous = signature;
        Cards.Children.Clear();
        if (state.Agents.Length == 0)
            Cards.Children.Add(Line("No agents in this session yet. Start a supported CLI in herdr-core.", 15));
        var machines = new[] { "This PC" }.Concat(fleet.Machines).Concat(state.Agents.Select(a => a.Machine)).Distinct();
        foreach (string machine in machines)
        {
            var status = machine == "This PC" ? (state.Herdr ? "connected" : "unknown") :
                fleet.MachineStates.GetValueOrDefault(machine, "unknown");
            Cards.Children.Add(Line(machine + "   ·   " + status, 17));
            Cards.Children.Add(TerminalButton("New shell", null, machine, status));
            foreach (var agent in state.Agents.Where(a => a.Machine == machine).OrderByDescending(a => a.Status == "blocked"))
            {
                var stack = new StackPanel { Spacing = 5 };
                var badge = Line("●  " + agent.Activity + "    " + agent.Pane, 13);
                badge.Foreground = new SolidColorBrush(agent.Status switch
                {
                    "working" => Colors.DeepSkyBlue, "blocked" => Colors.Orange,
                    "done" => Colors.MediumSeaGreen, _ => Colors.Gray
                });
                stack.Children.Add(badge);
                stack.Children.Add(Line(agent.Kind + "   " + agent.Name, 17));
                stack.Children.Add(Line(agent.Cwd, 12));
                foreach (var item in state.Inbox.Where(i => i.Pane == agent.Pane && i.Kind == "ask"))
                    stack.Children.Add(Line(item.Title + "\n" + item.Body, 14));
                stack.Children.Add(TerminalButton("Open terminal", agent.Pane, machine, status));
                Cards.Children.Add(new Border {
                    Child = stack, Padding = new Thickness(14), CornerRadius = new CornerRadius(12),
                    Background = (Brush)Application.Current.Resources["LayerFillColorDefaultBrush"]
                });
            }
        }
    }
    private Button TerminalButton(string label, string? pane, string machine, string status)
    {
        var button = new Button { Content = label, IsEnabled = status == "connected" };
        button.Click += (_, _) => {
            try { TerminalRequested?.Invoke(pane, machine); }
            catch (Exception ex) { Footer.Text = ex.Message; }
        };
        return button;
    }

    private static TextBlock Line(string text, double size) =>
        new() { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap };
}
