using System.Text.Json;

// No app code, terminal, process launch, network, or user profile writes.
// The receipt lives alongside this harmless substitute in the fixture.
var runtime = Environment.GetEnvironmentVariable("REFLEX_RUNTIME_DIR");
var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
var config = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
var receipt = JsonSerializer.Serialize(new
{
    Executable = Environment.ProcessPath,
    WorkingDirectory = Environment.CurrentDirectory,
    Runtime = runtime,
    Daemon = runtime is null ? null : Path.Combine(runtime, "reflexd.exe"),
    Hc = runtime is null ? null : Path.Combine(runtime, "hc", "herdr-core.exe"),
    Local = local,
    Config = config,
    InheritedDevVariables = Environment.GetEnvironmentVariables().Keys.Cast<string>()
        .Where(key => key != "REFLEX_RUNTIME_DIR" && (key.StartsWith("REFLEX_") || key.StartsWith("HC_") ||
            key.StartsWith("XDG_") || key.StartsWith("DOTNET_") || key.StartsWith("DC_"))).ToArray()
});
var file = Path.Combine(AppContext.BaseDirectory, "fixture-receipt.json");
File.WriteAllText(file + ".tmp", receipt);
File.Move(file + ".tmp", file);
