# Architecture decision · one Reflex runtime, two desktop clients

Baseline [README](../../../../README.md), [Meniscus](../../../../docs/design.md), [terminal networking](../../../../docs/terminal-streaming.md). The existing [Swift client](../../../../app/Sources/Reflex/Client.swift) and [CoreLink](../../../../app/Sources/Reflex/CoreLink.swift) define the observable desktop behavior. The current Windows files outside this change are a prototype.

```mermaid
flowchart TB
  W["WinUI 3 · edge rail / Ask / inbox / feed / tray"] -->|authenticated loopback HTTP| D
  W -->|open pane| V["Terminal window · renderer adapter"]
  V <-->|hc connect · framed attach| H
  subgraph Local["Windows user session"]
    D["reflexd.exe · same TypeScript + Bun"] --> P["route / core.step / policy"]
    P -->|typed decision via existing adapter| S["Configured System 1 provider"]
    S -->|decision| P
    P -->|effects via daemon| A["hc.ts · control transport"]
    A <-->|JSON-RPC| H["hc.exe · local core"]
    H --> T["Local CLI agents in persistent terminals"]
  end
  H <-->|registered machine| M["Mac hc · existing Mac agents"]
  H <-->|registered machine| B["Sandbox hc"]
  R["Existing phone companion"] -. paired route .-> D
```

The figure describes the target. Only the daemon chooses dispatches. The viewer can send interactive keystrokes to its attached stream. It cannot implement Ask, approve on its own or create separate sessions. Other Mac clients continue using their own daemon. Start with one local Windows daemon per profile and a local core that knows its peers. No separate direct-to-Mac fleet database.

## Decisions and evidence

1. **Native desktop.** Use [WinUI 3](https://learn.microsoft.com/en-us/windows/apps/winui/winui3/) with C# on .NET 10, Windows App SDK and small Win32 interop for HWND positioning, focus, monitors, tray and shortcuts. First qualification target is Windows 11 x64. Validate SDK packaging in R0. Keep C++/WinRT available for measured rendering bottlenecks. WSL is unnecessary for the main path. Reimplementing the actor in C# would fork both decisions and proof obligations.
2. **Terminal rendering is replaceable.** Start with a local-only WebView2 hosting pinned xterm.js assets inside the terminal rectangle. Native chrome owns the window. Restrict navigation, prohibit remote scripts and keep daemon credentials out of page context. Compare a native renderer if IME, latency, Win32 input or accessibility gates fail. An external Windows Terminal can be explored as an optional user launch target. It is not the embedded protocol or a source of status.
3. **Windows core is real.** The README heading about windows describes SwiftTerm windows. [hc installation](https://github.com/herdrdev/herdr-core#install) separately documents Windows x64, PowerShell and sh for quoted commands/templates. [hc protocol](https://github.com/herdrdev/herdr-core/blob/master/schema/README.md) describes Windows named pipes and portable stdio. Prefer hc connect for the first Windows RPC adapter. Benchmark persistent framed RPC before optimizing to direct named pipes. Keep the existing Unix socket default intact.
4. **Same logic.** Keep daemon/src/core.ts, route.ts, folders.ts, feed-policy.ts, size-policy.ts and gate policy authoritative. Keep the subscription CLIs and current harness catalog. Never introduce agent SDKs, ACP, message-rewriting chat or a second candidate ranker. Use current provider configuration. This checkout names gemini-decision-2, while the earlier excerpt names -1. Record actual provider/model per build instead of hardcoding either in the client.
5. **Same trust boundary.** [README proofs](../../../../README.md#architecture--formal-proofs) cover pure policy. The Windows supervisor, IO, stream decoder, credentials, hooks, harnesses and providers need separate tests. Keep the actor free of platform imports. Preserve legacy herdr on supported hosts without assuming a Windows legacy binary.

## Three end-to-end flows

**Ask.** Capture original text and attachments once. Pin machine, pane, profile or project explicitly when selected. Send candidate/route requests in the same order as CommandBar.swift for the action. The daemon filters and bounds candidates, asks its configured decision model a typed question, validates the result and schedules through the actor. Uncertainty opens choices. Explicit selection remains usable without a configured model. Undo cancels by pending ID. Reconcile after timeouts before allowing a retry. Never silently reroute to local when a Mac disconnects.

**Attention.** Poll state with upstream semantics. A blocked agent surfaces Peek and an Inbox item. Answer using item ID, pane and key, then reconcile against fresh state. A dismissed card is distinct from an answer. For You replies, permission vetoes and ordinary terminal input are separate commands. The UI cannot invent a successful approval. Keep the last known snapshot marked stale during loss.

**Terminal.** Resolve the full pane address through the local core. Attach and render first paint, drain with bounded credit, honor focus/size ownership and detach on window close. Explicitly closing a pane is a separate daemon action. On core restart invalidate stream handles, refetch inventory and reattach only after matching identity. Never replay user input automatically.

## Mac experience on Windows

| Mac reference in app/Sources/Reflex | Windows surface and acceptance |
| --- | --- |
| EdgeStrip.swift, Panels.swift | Right edge tab for active agents, idle dwell, expanding bead rail, Peek beside the relevant bead. Passive hover never steals typing focus. |
| Design.swift, docs/design.md | Use source tokens for working blue, waiting amber ring, finished green and idle grey. Acrylic where supported, solid text surfaces, shapes and accessible names alongside color. Respect reduced motion and high contrast. |
| CommandBar.swift | Remappable global Ask shortcut, chips, Tab targeting, image paste, candidate choices, undo countdown, Esc. Validate double Alt against AltGr, IME and app menu behavior before choosing defaults. |
| InboxView.swift, Client.swift | Trailing inbox, real answer keys, feed, stopped sessions and profile-aware resume. One tray entry for Settings, Setup, status and exit. |
| AgentPopout.swift, CoreLink.swift | One themed popout per target, solid Tokyo Night baseline, font and link parity, clipboard images, correct paste and resize, independent phone observer. |

Use Mac visual fixtures and recordings from the pinned revision at idle, working, blocked, mixed, Ask, undo, offline and reconnect. Compare layout and interaction with Windows at 100/150/200% scaling, multiple displays, light/dark and Vietnamese IME. Capture both platforms with synthetic terminal content. If documentation drifts, record the observed Swift behavior and explicitly approve deviations before parity signoff.

## Test strategy

[Release gates](tasks.md) map [acceptance cases](specs/reflex-native/spec.md) to test owners. Freeze protocol fixtures before UI implementation. Require real Windows and Mac runs alongside deterministic tests. A screenshot or a successful compile alone cannot qualify a release.
