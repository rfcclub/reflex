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
pwsh -File windows/measure.ps1
cd daemon
bun test tests/windows-hc.test.ts tests/pane-answers.test.ts tests/laws.test.ts
```

The optional Mac test expects ~/.local/bin/hc on the remote host. It creates a unique temporary session on both sides and uses labelled echo programs, never paid agent prompts. It exercises daemon inventory, the WinUI rendering path and a separate protocol probe. It closes the test terminals after checking persistence. Measurement opens and closes the normal app. The first window handle is an approximation of startup, not an interactive readiness measurement.

## Earlier Electron experiment

The following instructions run an independent terminal prototype. It does not implement Reflex routing, hc session ownership or daemon state.

On Windows x64 with Node 24 and npm, run `npm ci` here once and use `npm start` for this older experiment only.

- Choose the Windows computer, use **Folder…** to select a working directory for future sessions, then open an installed agent or PowerShell. Local processes end with Reflex. Interrupt sends Ctrl+C and behavior depends on the foreground program.
- Pick a literal Host alias from ~/.ssh/config. Only select trusted Macs configured for noninteractive OpenSSH and known host keys. Wildcards and Include files are skipped. The app checks selected machines every 30 seconds until quit. It runs zsh login commands and shows available tools. No software is installed on the Mac.
- With tmux installed, remote launches use new tmux sessions. **Close** disconnects SSH. **Check status** then **Attach** resumes a listed session. Attaching shares the existing terminal with any viewers. To finish the process use its own exit command. Without tmux, closing can stop the remote process.
- **Open** means a local terminal process exists. **New output** means an unselected terminal received bytes. Neither proves an agent is working or waiting for approval. No automated approvals or transcript storage. Existing sessions outside tmux and Reflex are not imported.

Run `npm test` and `npm run smoke`. To include SSH set `$env:REFLEX_TEST_MAC='nams-mac-mini'` before the smoke test. It creates and removes a uniquely named temporary tmux session. The smoke test never submits prompts to paid agents.

See [LoomKit design](loomkit/changes/fleet/design.md).
