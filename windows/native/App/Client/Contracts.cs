namespace Reflex.Client;

public sealed record Agent(string Pane, string Name, string Kind, string Status, string Cwd, string? Profile)
{
    public string Machine => Pane.Contains('/') ? Pane.Split('/')[0] : "This PC";
    public string Activity => Status switch
    {
        "idle" => "Idle", "working" => "Working", "blocked" => "Waiting",
        "done" => "Finished", _ => "Unknown"
    };
}

public sealed record Card(int Id, string Pane, string Kind, string Title, string Body);
public sealed record Snapshot(bool Herdr, Agent[] Agents, Card[] Inbox);
public sealed record Fleet(string[] Machines, Dictionary<string, string> MachineStates);
