# Reflex for Windows: design

Status: accepted design, ready for implementation. Owner of the design: the repository owner. Implementation is done by coding agents, one issue at a time.

Upstream base: `monotykamary/reflex` at commit `60880c9` (MIT). Companion document: [herdr-core-stream-protocol.md](herdr-core-stream-protocol.md).

**Review before starting M1:** the design was written against `60880c9`. Upstream has since added `link/` (Go, terminal streams over QUIC), which overlaps linkd. The linkd issues (#1 to #3) need a review against it before any work starts.

## 1. Goal

Give a person whose desktop is **Windows** and whose phone is **Android** the Reflex experience: one place to see, answer and talk to every coding agent they run, with a global Ask bar, a screen-edge rail, question cards, notifications and real terminals.

Upstream Reflex is a macOS-only Swift app (AppKit, SwiftUI, SwiftTerm, about 20k lines). Swift on Windows has no mature GUI story and none of those frameworks exist there, so the GUI is rebuilt, not ported.

### Non-goals (v1)

- Running agents on Windows. Agents keep running on a Mac host (milestone 3 only studies this).
- Jev routing setup, provider keys, machine management, instabox sandboxes, lanes, profiles editing, moving sessions between machines, keep-awake, onboarding that installs herdr. These stay on the Mac side or out of scope.
- Pasting images into requests or terminals (needs an upload path to the host; a later issue).
- An iPhone app. The phone is served by the existing web page.

## 2. Feasibility findings

Every claim is tagged **measured** (run on the reference Mac host) or **docs** (read in official documentation, not yet run).

| # | Finding | Evidence |
|---|---|---|
| F1 | reflexd runs headless, without the Swift app, from source with `bun src/main.ts`. Startup needs no app files; missing data files read as empty. | measured |
| F2 | reflexd binds to a chosen address (`REFLEX_BIND`, here the host's Tailscale address) and `/api/health` answers `{"ok":true}`. | measured |
| F3 | With a token from `REFLEX_TOKEN`, the API works end to end: `/api/state`, `/api/spawn` (a Claude Code agent started in herdr-core), `/api/pane`, `/api/keys`, `/api/text`. | measured |
| F4 | The pairing code and the token are minted by the Swift app (`Pairing.swift`, `Settings.swift`); reflexd only compares the code with `<data>/pair.txt`, empties it, and returns its token. A headless host can write `pair.txt` itself. | source read |
| F5 | Without the app's `link.sock`, herdr-core panes lose `/api/pane?format=ansi` (the phone always asks for it), `/api/text` and `/api/term`. `/api/keys` still works (it talks to the core directly). | source read, measured (`format=ansi` returned an error before a stand-in existed) |
| F6 | A 60-line Bun stand-in for `link.sock` (screen via `terminal.read`, type via `terminal.keys`, control accepted) made `format=ansi` and `/api/text` work. It returns plain text without colours; the real component must keep a screen buffer (see section 5.2). The stand-in was a spike and is not committed. | measured |
| F7 | herdr and herdr-core publish Windows x86_64 builds installed with PowerShell. Whether `hc connect` and the RPC are the same on Windows is unknown. | docs |
| F8 | Tauri v2 can cross-build a Windows NSIS installer on Linux or macOS with `cargo-xwin`; the docs call it a last resort and less tested. MSI needs Windows. | docs |
| F9 | Tauri v2 supports tray icons on Windows, `transparent` and `skipTaskbar` windows; `alwaysOnTop` and `decorations` exist in the window config. Notifications work only for installed apps. | docs (alwaysOnTop/decorations: summary only) |
| F10 | Tauri's global-shortcut plugin registers chords (`Ctrl+Shift+C`). It does not document modifier-only or double-tap shortcuts. | docs |

## 3. Architecture

```text
 Windows desktop (Tauri app)                 Android phone (browser)
 tray · edge rail · Ask bar · inbox ·        upstream web page, served by reflexd
 terminal windows                            (paired once with a code)
      │  plain HTTP over Tailscale (WireGuard-encrypted)      │
      │  REST: bearer token        terminals: WebSocket             │
      ▼                                                             ▼
 ┌──────────────────────────── Mac host ─────────────────────────────────┐
 │ reflexd  (upstream, unchanged)  :47823  REST API + phone web page     │
 │    ├── herdr-core socket (agents, status, prompts, keys)              │
 │    └── <data>/link.sock ──────────────┐                               │
 │ linkd  (new, Bun)  :47824             │                               │
 │    ├── serves link.sock  (screen / type / control, as the app did)    │
 │    ├── WebSocket terminal relay  (/term, token auth)                  │
 │    └── one `hc connect` child: framed herdr-core streams              │
 │ herdr-core  (agents run here: Claude Code, Codex, pi, ...)            │
 └───────────────────────────────────────────────────────────────────────┘
```

Decisions:

- **D1. Agents stay on the Mac host.** The Windows app is a client: agents run on the host and the Windows desktop sits in front of it.
- **D2. reflexd is not modified.** All new host code lives in `linkd/` and `host/`. If a reflexd change ever becomes necessary it must be small, additive and suitable to offer upstream, and it needs its own issue.
- **D3. linkd replaces the Swift app's host-side duties:** the `link.sock` contract and live terminal streams. It is the only component that speaks the framed herdr-core protocol.
- **D4. The Windows app is Tauri v2** (Rust shell, WebView2 frontend). Reasons: small native binary, Rust gives direct Win32 access for the keyboard hook and Credential Manager, and the frontend can reuse upstream's xterm.js assets and web-page logic.
- **D5. Frontend: TypeScript + React, bundled with Bun, tested with `bun test`.** No Vite.
- **D6. Network:** reflexd and linkd bind to the host's Tailscale address only, never `0.0.0.0`. No TLS of our own; Tailscale provides encryption.

## 4. Repository layout and upstream policy

```text
app/  daemon/  web/  scripts/  ...   upstream, untouched (merged from upstream/main)
linkd/                               new: Bun service (section 5)
host/                                new: launchd templates, host CLI, runbook
windows/                             new: Tauri app
  src-tauri/                         Rust
  ui/                                TypeScript + React frontend
docs/windows/                        this design, protocol notes, checklists
AGENTS.md                            rules for coding agents
```

- Upstream is the `upstream` remote. Sync by merge (not rebase) into `main` in a dedicated PR. New code never edits upstream folders; the only allowed upstream-file edits are ones explicitly approved in an issue.
- Everything written to this repository and its issues is English.

## 5. Mac host components

### 5.1 herdr-core and reflexd

- herdr-core is installed with its own installer and runs its own server (`hc server status`).
- reflexd runs from `daemon/` with Bun (`bun src/main.ts`), configured only by environment:

| Variable | Value on the host |
|---|---|
| `REFLEX_BIND` / `REFLEX_PORT` | the host's Tailscale IPv4 / `47823` |
| `REFLEX_TOKEN` | contents of the token file (section 5.4) |
| `REFLEX_DATA` | a host data folder, for example `~/.local/share/reflex` |
| `REFLEX_WEB` | `<repo>/web` |
| `REFLEX_SCAN` / `REFLEX_FORK` | `<repo>/scripts/reflex-scan.sh` / `reflex-fork.sh` |
| `REFLEX_LINK_SOCKET` | optional; default `<data>/link.sock`, shared with linkd |

### 5.2 linkd

A single long-running Bun process. Modules (pure logic separated from IO, as upstream does in `daemon/src`):

1. **core client** (`linkd/src/core/`): spawns `hc connect` (env `HC_SESSION`, `HC_TERMINAL_ID` unset), sends the `hello {framed:true}` handshake, then multiplexes frames `[channel u32 LE][kind u8][len u32 LE][payload]`. Channel 0 is JSON-RPC with increasing ids and a 10 s timeout. Implements `terminal.attach`, `events.subscribe`, data, credit, close, resize, focus and facts frames, early-frame buffering, late-reply cleanup and reconnect on EOF exactly as described in the protocol document. The handshake must check `result.framed === true` and log `generation`.
2. **viewer** (`linkd/src/viewer/`): a headless terminal per attached pane, using `@xterm/headless` with 2000 lines of scrollback, fed the stream bytes after a reset at each first paint.
3. **link.sock server** (`linkd/src/link/`): listens on `REFLEX_LINK_SOCKET` (mode 0600, the 100-byte path limit handled as upstream does), one JSON line in and one out per connection, 8 s cap. Contract is `daemon/src/link.ts`:
   - `screen {terminal}` → `{ok, text}`: rows rendered to SGR as `PhoneLink.swift` does (style codes 0/1/2/3/4/7/8/9; 8/16/256/truecolor rules; trailing blank rows trimmed; screen only, no scrollback).
   - `type {terminal, text}` → `{ok}`: opens the viewer active and writes UTF-8 bytes as a data frame. No Enter is added.
   - `control {terminal, cols, rows, take, scroll, n}` → `{ok, held, error}`: `held` is true when `take` is false and a WebSocket client currently holds the terminal interactively; otherwise resize. Scroll is translated as in `PhoneLink.swift` (SGR wheel in mouse mode, arrows on the alternate screen, else nothing).
   - Viewers open as observers at the terminal's own size (`terminal.get`, at least 20x5), become active on demand, and close after 30 s idle (sweep every 10 s).
4. **WebSocket relay** (`linkd/src/ws/`): `Bun.serve` on `LINKD_BIND`:`LINKD_PORT` (default port 47824), path `/term`, plus `GET /health`.
   - Auth: the first text message must be `{"type":"auth","token":"..."}` within 5 s, compared in constant time with the reflexd token; otherwise close with code 4401. Never accept the token in the URL.
   - Client → server text messages: `attach {pane, cols, rows, history?, observe?}`, `resize {cols, rows}`, `focus {on}`, `facts {...}`, `detach`. Binary messages are input bytes.
   - Server → client text messages: `ready`, `attached {pane}`, `paint` (the client must reset its emulator; the next binary bytes are the paint), `size {cols, rows}` (from `events.subscribe`), `reattaching {attempt}`, `closed {reason}`. Binary messages are output bytes.
   - Flow control: credit the core for a chunk only after it was handed to the socket and `bufferedAmount` is below 1 MiB; otherwise defer the credit. One slow client must not stall other panes.
   - Size ownership: the last client that typed, resized or focused owns the size (protocol document, section 1).
   - Reattach on the reasons listed in the protocol document, with its retry limits; report `reattaching` to the client.
   - Panes whose id contains `:` (classic herdr) are refused with `closed {reason:"unsupported"}`; the client falls back to polling (section 6.6).
5. **config**: `REFLEX_TOKEN` or `REFLEX_TOKEN_FILE`, `REFLEX_DATA`, `REFLEX_LINK_SOCKET`, `HC_SESSION`, `HC_BIN` (default `hc`), `LINKD_BIND`, `LINKD_PORT`. Structured JSON logs to stdout; never log the token or terminal contents.

### 5.3 Host CLI and supervision (`host/`)

- `host/reflex-host` (Bun CLI):
  - `init`: creates the data folder and the token file (`~/.config/reflex/token`, 24 random bytes hex, mode 0600) if missing.
  - `pair`: writes a fresh 16-byte hex code to `<data>/pair.txt`, prints the pairing link `http://<bind>:47823/?p=<code>` and a terminal QR code, and removes the code after 10 minutes if it was not used.
  - `doctor`: checks `hc server status`, reflexd `/api/health`, linkd `/health`, that both bind addresses are in `100.64.0.0/10` (Tailscale) and not `0.0.0.0`, and the token file mode. Exit code non-zero on any failure.
  - `token rotate`: writes a new token and restarts both services (invalidates paired clients).
- launchd agent templates for reflexd and linkd (`KeepAlive`, logs to a host log folder), installed by `reflex-host install` and removed by `reflex-host uninstall`.
- `host/RUNBOOK.md`: install, pair the Android phone and the Windows app, rotate the token, read logs, upgrade herdr-core.

### 5.4 Security

- One bearer token for reflexd and linkd, stored in a 0600 file on the host and in Windows Credential Manager on the client. The phone keeps it in browser storage (upstream behaviour).
- Pairing codes are single-use (reflexd empties `pair.txt`) and expire after 10 minutes (`reflex-host pair`).
- Services listen on the Tailscale address only. `doctor` fails otherwise.
- Logs never contain tokens, pairing codes or terminal contents.

## 6. Windows client (`windows/`)

### 6.1 Process model

- Rust (`src-tauri`): window management, tray, low-level keyboard hook, Credential Manager, notifications, HTTP through `tauri-plugin-http` (reflexd sends no CORS headers, so the WebView must not call it directly), autostart.
- Frontend (`ui/`): React views, the state store, the API client and xterm.js terminals. WebSocket connections to linkd are opened from the frontend.
- Windows-only Rust code sits behind `#[cfg(windows)]`; pure logic (double-tap detector, icon state, settings parsing) is platform-independent and unit-tested.

### 6.2 Connection and pairing

- Settings: host URL (for example `http://<host-tailnet-ip>:47823`), terminal relay URL (default: same host, port 47824), pairing by code or by pasting the pairing link, test button (`/api/health` + `/health` + an authenticated `/api/state`).
- Pairing: `POST /api/pair {code}` → token → Credential Manager (`keyring` crate). The token never reaches the frontend's local storage.

### 6.3 State

- Poll `GET /api/state` every 1.5 s while any window is visible or the tray is showing counts (the phone page does the same); back off to 5 s after 3 failures and show offline.
- Store: agents (`pane, name, kind, status, cwd, title, session, parent`), inbox (questions first, then updates), pending dispatches, receipts. The authoritative shapes are in `daemon/src/model.ts` and `main.ts`; the client must tolerate unknown fields.

### 6.4 Surfaces

1. **Tray icon**: amber count for questions, blue for working agents; click opens the rail; menu: Ask, Inbox, Settings, Pause notifications, Quit.
2. **Edge tab and rail**: an undecorated, transparent, always-on-top, skip-taskbar window at the right edge of the chosen monitor. Collapsed: a thin tab showing a ring per working agent, amber for waiting, green for done. Hover (or rest on the empty edge for 0.5 s) expands it: inbox, agents (grouped by project when a project has several, state chips, type-to-filter), Ask, Settings. A waiting question can be answered with 1, 2, 3. Transparent areas must pass clicks through.
3. **Ask bar** (hotkey, section 6.5): a centered, undecorated, always-on-top window that hides on focus loss but keeps an unsent draft. Behaviour follows upstream `CommandBar.swift`: a few words search sessions (`/api/sessions`) and folders (`/api/folders?q=`); a sentence becomes a request with candidates (`/api/candidates`) and Jev's pick (`/api/route` with `dry`); Enter sends, Ctrl+Enter sends and opens the terminal; Shift+Enter adds a line; slash commands `/claude`, `/pi`, `/codex`, `/new`, `/btw`, `/folder`, `/resume`; `@machine` scoping. Dispatch through `/api/route`, `/api/send`, `/api/side`, `/api/spawn`, `/api/resume`.
4. **Question cards**: in the rail and the inbox; answer with `/api/answer {item, key}`, dismiss with `/api/dismiss`.
5. **Terminal windows**: one decorated window per pane (section 6.6).
6. **Stopped agents**: `/api/stopped`; Resume via `/api/resume`, forget via `/api/close` or dismiss as upstream does.
7. **Notifications**: a Windows toast for a new question and for a finished turn, deduplicated by inbox item id; clicking opens the related terminal or the rail. Off switch in Settings and the tray menu.
8. **Settings**: connection, hotkey, rail side and monitor, theme (light, dark, system), notifications, start at login.

### 6.5 Hotkey

- A Win32 low-level keyboard hook (`WH_KEYBOARD_LL`) observes key events and never swallows them.
- Default trigger: **double-tap Ctrl** (two Ctrl presses within 350 ms with no other key in between). Upstream uses double-tap Option on macOS; a lone Alt press on Windows focuses menu bars in many applications, so Alt is not the default.
- Options: double-tap Ctrl, double-tap right Alt, or a chord registered through the global-shortcut plugin (default chord `Ctrl+Alt+Space`).
- The detector is a pure state machine with unit tests; the hook only feeds it events.

### 6.6 Terminals

- xterm.js (upstream ships `xterm 6.0.0` and the fit, unicode11 and webgl addons in `web/`).
- herdr-core panes: linkd WebSocket. On `paint`, reset the emulator; write binary output; send input as binary; send `resize` after fit; send `focus` on window focus; show `reattaching` and `closed` states in the header.
- Classic herdr panes (id contains `:`) or linkd unavailable: fall back to the phone's method, polling `/api/pane?format=ansi` and sending `/api/text` and `/api/keys`; the header says "limited".
- Keys: Ctrl+C copies when there is a selection, otherwise sends ^C; Ctrl+V pastes text; Ctrl+Backspace deletes a word; Shift+Enter starts a new line in Claude Code (use the byte sequence upstream sends, see `AgentPopout.swift`); links open in the default browser.

### 6.7 Packaging

- NSIS installer. Build either on Windows (`bun run tauri build`) or on Linux with `cargo-xwin` (F8). Unsigned builds are acceptable for personal use; SmartScreen will warn.
- Start at login through `tauri-plugin-autostart`.

## 7. Build, test and CI

- linkd: `bun test`. Integration tests start a disposable herdr-core with its own `HC_SESSION` and state folder (as upstream `scripts/test-core.py` does) and never touch the user's core. Tests that need `hc` skip with a clear message when it is absent.
- windows/ui: `bun test` for the store, API client (against a mock server), Ask bar parsing and the terminal message protocol.
- windows/src-tauri: `cargo test` for pure modules; `cargo check --target x86_64-pc-windows-msvc` via `cargo-xwin` for Windows-only code.
- Manual checks on Windows are listed per issue in `docs/windows/checklists/`.
- CI: not decided (see open decisions). Until then each PR states the commands it ran and their output.

## 8. Milestones

- **M1, host**: linkd (core client, viewers and link.sock, WebSocket relay) and the host CLI. Done when the Android phone shows coloured herdr-core screens and types into them, and a WebSocket client can attach, type, resize and reattach after `hc server restart`.
- **M2, Windows app**: the surfaces in section 6. Done when the owner can, from Windows only: see agents, answer a question, send a request from the Ask bar, and work in a live terminal.
- **M3, native Windows host (study only)**: can agents, herdr-core and reflexd run on Windows itself? Output is a report with a go or no-go, not code.

## 9. Open decisions (owner)

1. CI location: GitHub-hosted runners (free for a public repository), a self-hosted runner with `cargo-xwin`, or building on the owner's Windows machine.
2. Whether to offer any linkd or host change upstream.
