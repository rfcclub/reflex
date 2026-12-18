# Reflex for Windows · native preview

The native preview uses C# / WinUI 3, the upstream Bun daemon and herdr-core.
Start with the [architecture](loomkit/changes/reflex-native/design.md), [module contracts](loomkit/changes/reflex-native/modules.md) and [release plan](loomkit/changes/reflex-native/tasks.md).

## Build and launch

Use Windows 11 x64, .NET 10 SDK, Bun and PowerShell 7.3+. From the repository root:

```powershell
pwsh -File windows/build.ps1
.\windows\Reflex.cmd
```

The build verifies the pinned hc 0.1.23 archive, compiles reflexd.exe and builds the Release GUI. It keeps runtime files in windows/.runtime. No global PATH changes. The desktop app owns its daemon and requests authenticated /api/state and /api/config on loopback. Use one window at a time. The standalone hc session is named reflex-win.

Choose **New shell** on the intended machine to launch the hc console. Start a supported CLI there. **Open terminal** attaches to a listed agent. Ctrl+backslash detaches. Only agents managed by this core or a registered peer appear. A shell on its own is not an agent. The preview uses an external hc console until the embedded viewer is qualified. It does not implement Ask, answer buttons, tray, hooks, phone setup or full Mac UI parity.

To register a trusted Mac with hc already available and SSH configured, use the same session in PowerShell. Check the list first. Replace example-mac with your preconfigured SSH alias.

```powershell
$env:HC_SESSION = 'reflex-win'
$hc = '.\windows\.runtime\hc\herdr-core.exe'
& $hc machine ls
# Example for another configured SSH alias:
# & $hc machine add example-mac --name studio
```

## Portable package rehearsal

On Windows x64, first restore the locked daemon/WinUI dependencies and the
pinned hc archive using the build setup above. Then build from a clean commit:

```powershell
pwsh -File windows/package.ps1
pwsh -File windows/native/Tests/portable-resources.ps1
dotnet build windows/native/Tests/PortableLaunch/PortableLaunch.csproj -c Release
pwsh -File windows/native/Tests/portable-launch.ps1 -Archive <zip> -ExpectedSha256 <sha256> -ExpectedSource <commit>
```

The packager works from restored dependencies; it does not install anything.
It stages App.xbf, RailWindow.xbf and Reflex.pri from the same Release build,
checks the pinned hc archive and executable, and records sorted SHA-256
checksums. Rebuilding from the same inputs is supported; the ZIP bytes
themselves are not promised to match across builds.

Extract all files into a folder you own (a path with spaces is fine), then
open `Start-Reflex.cmd`. It sets the runtime directory for that launch only,
relative to itself. For an Explorer shortcut, target that launcher, not
`Reflex.exe` directly: the executable's no-override fallback is for a source
checkout. The two packaged helpers are `runtime/reflexd.exe` and
`runtime/hc/herdr-core.exe`. With no developer overrides, daemon data belongs in
`%LOCALAPPDATA%\Reflex\Preview`. The standalone hc session stores state in
`%LOCALAPPDATA%\herdr-core\reflex-win` and reads config from
`%APPDATA%\herdr-core\config.toml`. Neither normally writes runtime data
into the payload directory.

A target Windows 11 x64 machine needs [x64 .NET 10 Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)
and [Visual C++ Redistributable x64](https://learn.microsoft.com/cpp/windows/latest-supported-vc-redist);
the Windows App SDK itself is bundled app-locally. Bun, the .NET SDK, and
developer shell tools are not target prerequisites. This ZIP is not an
installer, does not sign or register the app, and does not configure startup.

The fake-sibling launcher check opens no app window and starts no daemon/core.
It exercises the exact ZIP launcher from a moved spaced directory with a
different working directory and clean child environment. The separate
`portable-smoke.ps1` fixture explicitly injects runtime and disposable core
paths for a hidden real-app check; that is not an ordinary Explorer launch.
Still qualify the ordinary shortcut under a standard user on clean Windows,
and install/uninstall/rollback separately when an actual installer exists.

## Reproduce the checks

```powershell
pwsh -File windows/smoke.ps1
pwsh -File windows/smoke.ps1 -Mac example-mac
pwsh -File windows/native/Tests/buttons.ps1
pwsh -File windows/measure.ps1 -Samples 3 -Seconds 10
cd daemon
bun test tests/windows-hc.test.ts tests/pane-answers.test.ts tests/laws.test.ts tests/http-answers.test.ts
bun run laws
```

The optional Mac test expects ~/.local/bin/hc on the remote host. It creates a unique temporary session on both sides and uses labelled echo programs, never paid agent prompts. It exercises daemon inventory, the WinUI rendering path and a separate protocol probe. It closes the test terminals after checking persistence.

The WinUI button probe uses synthetic local and remote agents with the same terminal number. It invokes the real buttons through automation peers, verifies the exact hc argument list and session, and checks offline and reconnect transitions. It stops before process creation; it does not prove that either interactive console accepts input.

The Release measurement refuses to close an existing preview. It starts one fresh GUI per run, waits for a XAML frame after a successful connected inventory, then samples CPU and memory over the specified interval after four seconds of settling. It closes its preview and owned daemon only. A running hc is shared across launches and may have other clients. The JSON output separates the GUI, owned daemon and that core server, not all descendant processes. CPU is normalized across logical processors. Private bytes are committed memory; separate private/shareable resident counters are included when available. P95 uses nearest rank (the maximum for three samples). A connected inventory frame is neither full interaction readiness nor evidence of a cold hc launch.

The HTTP answer fixtures exercise the real request handler with an in-memory actor. A stale ID cannot answer a newer question with the same key. A contradictory pane or an answer already pending is rejected. The original ID remains valid without a pane hint for older clients. Success means accepted into the undo window, not delivered to a terminal.

The superseded Electron experiment is not part of this native branch. Use the WinUI launcher, not npm.
