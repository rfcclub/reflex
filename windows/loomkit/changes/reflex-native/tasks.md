# Release plan · R0 in progress

Approved stack: .NET 10, C# WinUI 3, Win32 interop and Windows Composition. Keep the existing Bun daemon and hc. Scope WebView2 to the future terminal surface. Measure before adding native C++ rendering.

Provisional targets on Windows x64: GUI idle CPU below 0.5% and working set below 100 MB without a terminal, rail at least 60 FPS, Ask below 100 ms, cold start below 1.5 s, local terminal input below 16 ms. Record Release build, hardware, display scale, separately measured child processes and p95 of repeated timings. Unmeasured targets remain open.

Use independent preview identifiers for Windows. Each build records upstream SHA, daemon build, hc version and schema digest, Windows build, Mac peer versions, renderer version, proof output and test results. Promote by evidence. Do not infer runtime compatibility from versions alone.

| Stage | Deliverable | Required exit evidence |
| --- | --- | --- |
| R0 · feasibility | Disposable Windows x64 hc session, Bun compile probe, WinUI shell and reference fixtures | Run the three probes below. Resolve blockers before investing in UI polish. |
| R1 · developer preview | Same reflexd running on Windows, native tray plus read-only Meniscus rail, hardware and agent setup diagnostics | B3, D1. Match state with Mac fixtures, local Windows and registered Mac terminals visible. No unsupported actions enabled. |
| R2 · private alpha | End-to-end Ask, targeting, schedule/undo, inbox answers, popout, terminal resume and explicit close | A1–C3, D2. Demonstrate both machines concurrently, one real CLI on each, no duplicate dispatch or loss on GUI restart. First useful daily workflow. |
| R3 · beta | Feed, profiles, history/resume, Permission Guard, machine lifecycle, sandbox and paired phone interoperability | Run key/lease, gate, feed, mobile, resize, link and disconnect tests. Publish harness-by-harness support and document missing hooks. Verify recovery and upgrade from R2. |
| R4 · 1.0 | Signed Windows installer and update channel, native accessibility and measured Mac experience | Clean install, update, rollback and uninstall on clean Windows x64. Pass all required scenarios on pinned versions, compare latency with Mac, complete visual review and publish known limitations. |
| Later opt-in | Desktop streaming, audio/video, Cua, device passthrough, additional architectures | Qualify each independently with owner consent, platform-specific permissions and recovery tests. No blanket parity claim. |

## R0 evidence · 2026-12-16

- [x] Build .NET 10 WinUI 3 Release and Bun Windows x64 executable. Verify loopback state + config in the C# client. Existing Unix gate/feed/Cua sockets are disabled on Windows and need a separate local IPC design.
- [x] Run windows/smoke.ps1 locally and with a preconfigured test Mac. hc Windows 0.1.23 and Mac 0.1.22 listed separate local and qualified remote t1 panes together. Framed input echo, resize request, observer repaint and survival after GUI exit passed using labelled fixtures. This does not assert actual resize ownership or interactive agent behavior.
- [x] Save terminal identity decisions in daemon/laws/terminal-identity.ts and regressions in daemon/tests/windows-hc.test.ts. 308 law rows passed, 16 tests in three targeted files passed. Full cross-platform qualification remains open.
- [ ] Performance budget. One 16-logical-processor Release sample, zero agents: first window handle 375 ms, GUI working set 142.30 MiB (over budget), private memory 96.14 MiB, idle CPU 0.077% normalized over ten seconds. Excludes child processes. Repeat with real workloads and measure first usable paint, daemon and core independently.
- [ ] Qualify the native Meniscus UI, embedded renderer, Win32 keyboard mode, peer outage, full actor flow, Windows hooks and packaging before promotion. The external hc console is an interim integration.

## Post-restart verification (R0 remains open)

Local native branch based on 58bec84, Windows 10.0.26300, AMD64 family 25 model 97, 16 logical processors, 100% scale. WinUI Release x64 and Bun 1.4.2 compiled. Windows hc 0.1.23 retained its registered peer (Mac hc 0.1.22), which changed from connecting to connected. Zero live terminals after restart: registration persisted; terminal survival across OS restart is **not** established.

- On the inherited build, isolated local and dual-host probes passed framed echo, resize request, observer repaint, WinUI inventory and retention after GUI exit. Not proof of interactive input or actual resize ownership.
- Integrated build: four targeted daemon test files, 23 tests, 51,329 assertions; 314 law rows, ALL LAWS PROVEN. The HTTP handler rejects stale, contradictory and already-pending answers. No paid prompts or live approvals.
- Integrated build: WinUI automation peers exercised both buttons with colliding t1 and mini/t1, checked process-start arguments, offline gating and reconnect without replay. Interactive shell, attach, IME, embedded viewer and visual parity remain unverified.
- Three fresh GUI launches against a warm core with no terminals; 4 s settling, 10 s sampling per run. Nearest-rank p95: handle 206 ms, connected inventory frame 837 ms, GUI working set **136.11 MiB** (above 100 MB target), GUI CPU 0.059%, daemon 50.45 MiB / 0.020%, core 11.27 MiB / 0.000%. Private resident GUI memory 34.09-34.53 MiB, shareable resident 101.56-101.84 MiB. Shareable does not imply currently shared. No trimming or redefinition of the budget. These are warm-session observations, not cold-launch or workload qualification.

## R0 execution order

- [ ] Record current Mac client and daemon behavior using an isolated profile. Capture synthetic state, decision, answer, pending, cancellation and first-paint fixtures. Pin exact hc versions at both ends. README minimum 0.1.14+ is a baseline only.
- [ ] **Core probe.** Check Windows hc.exe, hc schema, PowerShell and sh requirements. Launch a harmless disposable terminal. Exercise plain JSON-RPC over hc connect, then framed hello, list, attach, input, resize, detach, reattach, core restart and cleanup. Repeat against an explicitly registered Mac. If transport fails, test the documented Windows pipe. Do not silently substitute tmux.
- [ ] **Daemon probe.** Build a Windows Bun binary from the pinned TypeScript with only host seams changed. Verify loopback health and authenticated state, deterministic route fixtures, cancel and shutdown under a non-admin user and paths with spaces and Unicode. List missing native helpers. A build without working IO fails.
- [ ] **Viewer probe.** Verify WinUI focus and mixed DPI, local WebView2 rendering, first paint, keyboard modes, composition and phone observer size ownership. Compare cold start, idle memory, attach-to-first-paint and input latency with Mac on equivalent workloads. Choose renderer only after measurements.

## Qualification matrix

- [ ] Test Windows local only, Windows plus Mac, Mac viewer of the same session, Mac offline and reconnect, shared phone observer, registered sandbox and an older peer lacking optional extensions. Verify unsupported capabilities are reported rather than emulated.
- [ ] For Claude Code, Codex, pi, pi-fabric, agy, opencode, amp and Grok, record installed version, launch, identity/status source, send, blocked answers, profile/resume, hooks, images and close per OS. Unavailable means unverified. No SDK adapters.
- [ ] Map A to daemon route fixtures and scripts/test-asks.sh. Map B to scripts/test-agent-status.py, test-core-daemon.py, test-lost-machine.sh plus Windows isolation tests. Map C to test-core.py, test-corelink.sh, test-resize.sh, test-size-ownership.sh and a Windows stream harness. Map D to native UI automation and Mac reference captures. Run Unix-only suites on supported runners. Add Windows equivalents for native IO.
- [ ] In daemon/ run bun run check and bun run laws separately. Require ALL LAWS PROVEN against the pinned source, plus keys and frontend checks when affected. Keep proof regressions and integration failures as separate release blockers.
- [ ] Before beta run scripts/test-machine-link.py, test-mobile-link.py, test-gate-hooks.sh and test-profiles-choices.sh where supported. Test offline shell, no provider, unsupported peer, stale question, contradictory machine IDs, session restart and failed update.
- [ ] Ship matched UI and daemon artifacts, preserve hc-owned sessions and user data across updates. Keep the previous signed pair and a compatible data backup. Roll back on misdelivery, duplicate input, session loss, failed proof or permission regression. Never automatically downgrade a separately managed hc installation.
