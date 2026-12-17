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

Reflex starts as a small icon at the right edge of its monitor. Hover briefly (a longer dwell when empty) to peek, or click the icon to keep the rail open without taking foreground focus. The running app appears in the Windows taskbar; activate it there or with Alt+Tab to reopen the rail for the keyboard. The in-panel **Focus** button also gives Reflex keyboard focus. Use **Escape** or the collapse button to return to the icon, and **Exit** to close the app. The icon and rail occupy only their reserved rectangles, not a full-screen overlay.

The panel distinguishes connected, empty and stale inventory. Connected agents that need attention come first, followed by the other agents with their name, project, host and explicit status. The full folder path is available on demand over the project label. One blocked, currently connected pane at a time can show a question in a read-only Peek. Last known rows stay visible when the core disconnects, but Peek and terminal actions are disabled until fresh inventory confirms their target. No answers or approval decisions are sent by the rail.

Choose **New shell** on the intended machine to launch the hc console. Start a supported CLI there. **Open terminal** attaches to a listed agent. Ctrl+backslash detaches. Only agents managed by this core or a registered peer appear. A shell on its own is not an agent. The preview uses an external hc console until the embedded viewer is qualified. It does not implement Ask, answer buttons, tray, hooks, phone setup or full Mac UI parity.

To register another trusted Mac with hc already available and SSH configured, use the same session in PowerShell. Check the list first. On the development machine mini already points to nams-mac-mini.

```powershell
$env:HC_SESSION = 'reflex-win'
$hc = '.\windows\.runtime\hc\herdr-core.exe'
& $hc machine ls
# Example for another configured SSH alias:
# & $hc machine add my-mac --name studio
```

## Reproduce the checks

```powershell
pwsh -File windows/smoke.ps1
pwsh -File windows/smoke.ps1 -Mac nams-mac-mini
pwsh -File windows/native/Tests/buttons.ps1
pwsh -File windows/measure.ps1 -Samples 3 -Seconds 10
cd daemon
bun test tests/windows-hc.test.ts tests/pane-answers.test.ts tests/laws.test.ts tests/http-answers.test.ts
bun run laws
```

The optional Mac test expects ~/.local/bin/hc on the remote host. It creates a unique temporary session on both sides and uses labelled echo programs, never paid agent prompts. It exercises daemon inventory, the WinUI rendering path and a separate protocol probe. It closes the test terminals after checking persistence.

The WinUI probe uses synthetic local and remote agents with the same terminal number. It checks the passive, taskbar-eligible topmost HWND policy, icon invoke, the activation handler and Escape, scale-aware bounds, empty and attention-first states, keyed control identity, single Peek, stale inventory, ambiguous addresses and exact shell/attach arguments. It stops before daemon or terminal creation. Verify the actual Shell taskbar entry, real pointer/keyboard focus, physical mixed-DPI monitors, high contrast, live terminal I/O, and memory on a release fixture before qualifying the UI for release.

The Release measurement refuses to close an existing preview. It starts one fresh GUI per run, waits for a XAML frame after a successful connected inventory, then samples CPU and memory over the specified interval after four seconds of settling. It closes its preview and owned daemon only. A running hc is shared across launches and may have other clients. The JSON output separates the GUI, owned daemon and that core server, not all descendant processes. CPU is normalized across logical processors. Private bytes are committed memory; separate private/shareable resident counters are included when available. P95 uses nearest rank (the maximum for three samples). A connected inventory frame is neither full interaction readiness nor evidence of a cold hc launch.

The HTTP answer fixtures exercise the real request handler with an in-memory actor. A stale ID cannot answer a newer question with the same key. A contradictory pane or an answer already pending is rejected. The original ID remains valid without a pane hint for older clients. Success means accepted into the undo window, not delivered to a terminal.

The superseded Electron experiment is not part of this native branch. Use the WinUI launcher, not npm.
