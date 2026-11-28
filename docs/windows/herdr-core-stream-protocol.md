# herdr-core terminal stream protocol (as used by the Reflex Mac app)

Status: reverse-read from source, not an official specification.

- Source: upstream Reflex commit `60880c9` (app/Sources/Reflex/CoreLink.swift, CoreSize.swift, PhoneLink.swift, HerdrCore.swift, AgentPopout.swift, app/Tests/CoreLinkHarness).
- Core version on the reference machine: `hc 0.1.22`.
- The protocol is undocumented upstream and may change with herdr-core releases. Any implementation must pin the herdr-core version it was tested against and fail loudly (not silently) on an unexpected handshake.

Paths below are relative to `app/Sources/Reflex/` (S) and `daemon/src/` (D). Anything the source does not state is marked as unclear; the open questions are collected at the end.

## 1. Attaching to a terminal stream (CoreLink.swift)

**Two ways to reach the core:**
- **Plain JSON-RPC:** one request per Unix-socket connection. A newline-terminated `{"jsonrpc":"2.0","id":1,"method","params"}` goes out, one JSON line comes back (HerdrCore.swift:96-111, 143-185).
  - Errors arrive as `error.message`, plus `error.data.kind` and `error.data.hint`.
  - The socket path is chosen in this order (HerdrCore.swift:49-60): `HC_SOCKET`; then a top-level `socket = "..."` in `$XDG_CONFIG_HOME|~/.config/herdr-core/config.toml`; then `$XDG_RUNTIME_DIR/herdr-core/<session>.sock`; then `/run/user/<uid>/herdr-core/<session>.sock` if that directory exists; then `$XDG_STATE_HOME|~/.local/state/herdr-core/<session>/<session>.sock`.
  - The session is `HC_SESSION`, default `"default"`.
- **Framed streams:** these do not open the socket directly. The app spawns `herdr-core connect` (or `hc connect`) and talks over its stdin/stdout (CoreLink.swift:51-60). That command finds the socket and starts the core if needed. Its env sets `HC_SESSION` and unsets `HC_TERMINAL_ID` (HerdrCore.swift:28-30).

**Handshake** (CoreLink.swift:63-75):
- Send one plain line: `{"jsonrpc":"2.0","id":0,"method":"hello","params":{"framed":true}}\n`.
- The reply is one plain line, which must contain `result.framed == true`. `result.generation` should be 1; any other value is only logged.
- Read that line byte by byte. Everything after it is framed.

**Frame format** (CoreLink.swift:8-9, 190-202): `[channel u32 LE][kind u8][len u32 LE][payload]`. Kinds are data=0, credit=1, close=2, resize=3, focus=4, facts=5 (CoreLink.swift:24). Unknown kinds are skipped.
- **Channel 0** carries JSON-RPC both ways as `data` frames. Requests use increasing ids starting at 1. Replies are matched by `id`, with a 10 s timeout (CoreLink.swift:143-154, 218-265). Messages on channel 0 without an id are dropped; whether the core ever sends them is unclear.
- **Attach** is the call `terminal.attach` with params `{terminal, cols≥1, rows≥1, history, observe, display?}` (CoreLink.swift:270-276). Its result holds `channel` (u32, non-zero). Other result fields are unused or unknown.
- **Early frames:** frames for a channel can arrive before its reply is handled. Buffer them per channel (`early`) and replay them when the stream registers (CoreLink.swift:156-170, 286-296).
- **First paint:** after attaching, the first `data` bytes are the paint, then the program's raw output follows (CoreLink.swift:11). According to AgentPopout.swift:172-173, the core "paints it whole (screen, history, modes)". Before a paint, the window feeds `ESC[?1049h ESC[2J ESC[?1049l ESC c` into its emulator (CoreSize.swift:22-24). This is the client's own clearing step and is not sent to the core. `history` is the number of scrollback lines included: the window uses 2000, the phone 500.
- **Input:** raw key bytes go in a `data` frame on the stream channel (CoreLink.swift:365).
- **Resize:** a `resize` frame with payload u16 LE cols followed by u16 LE rows, each clamped to at least 1 (CoreLink.swift:367-372).
- **Focus:** a `focus` frame with one byte, 1 or 0 (CoreLink.swift:374).
- **Facts:** a `facts` frame with a JSON payload such as `{fg,bg,cursor,cell:[w,h] in device px}`. Send it before a resize (CoreLink.swift:376-381; AgentPopout.swift:144-154).
- **Flow control:** the core sends 256 KiB up front. After each `data` chunk has been consumed, the client sends `credit` with a u32 LE byte count equal to that chunk's length (CoreLink.swift:13-14, 345). The client never sends an initial credit, and credits every stream, including subscribe streams. The test expects more than 600 KB to get through (Tests/CoreLinkHarness/main.swift:27-31).
- **Detach:** send `close` with an empty payload. After that, drop anything that arrives on the channel until the core's own `close` (CoreLink.swift:204-211, 383-388). A `close` from the core carries `{"reason": "..."}`. Reasons named in the code: exited, killed, lost, detached, not_found (CoreLink.swift:318-319; AgentPopout.swift:135-139).
- **Late attach replies:** if an attach reply arrives after its timeout, close its channel straight away (CoreLink.swift:229-236, 251-260).
- **Connection loss:** if stdout hits EOF, fail every pending call with kind `unavailable` and close every stream with reason `lost` (CoreLink.swift:174-188). The next call reconnects.
- **Reattach after a core restart** (AgentPopout.swift:229-252): retry `attachCore` when the reason is one of lost, unavailable, timeout, signaled, server_stop, stopped_by_restart, or holder_lost.
  - Local terminals: up to 30 tries, 1 s apart.
  - Remote terminals: up to 230 tries, 2.5 s apart once past the first 30.
  - If a stream shows nothing within 15 s, attach again (AgentPopout.swift:212-218).
- **Size events:** `events.subscribe {terminal}` opens a channel that carries JSON lines. Each line is a notification `{params:{type, data}}`, with a heartbeat every 15 s (CoreLink.swift:278-282). The window uses only `type=="size"`, reading `data.cols` and `data.rows` (AgentPopout.swift:280-296).

**Size ownership** (CoreSize.swift:3-15; AgentPopout.swift:111-115, 311-375):
- Whichever viewer last typed, resized or focused sets the size. Observe streams never type or resize.
- When a size event differs from the window's own grid and is not one the window asked for in the last 5 s, the window stops resizing and instead opens an observe attach at that size (`follow`), pinning its grid.
- When its own size comes back, or its own resize settles, it opens a fresh observe attach to repaint.
- These steps are debounced by 0.15 s. The displayed stream is swapped only when the new stream's first paint arrives.
- The interactive stream stays open the whole time. Typing, resizing or focusing reclaims the size (`takeSize`): facts, then resize, then focus, then a repaint.

## 2. PhoneLink (PhoneLink.swift)

- **Socket:** `<support>/link.sock`, or `$TMPDIR/reflex-link-<fnv1a hex>.sock` if the path is 100 bytes or more. Mode 0600. One JSON line in and one line out per connection, with an 8 s cap (PhoneLink.swift:280-360). The request is `{method, params}`. reflexd's client is in D/link.ts.
- **Yes, the app keeps a screen buffer.** Each terminal gets a headless SwiftTerm `Terminal` (80x24 to start, 2000 lines of scrollback) that is fed the stream bytes (PhoneLink.swift:9-10, 100, 121).
- **Opening a viewer** (PhoneLink.swift:107-132): call `terminal.get` (plain RPC) to get cols and rows, clamped to at least 20x5. Then `terminal.attach` with `history:500, observe:!active`. A watcher opens at the terminal's own size. When it needs to become active, it closes and reopens with `observe:false`. Viewers idle for more than 30 s are closed (sweep runs every 10 s).
- **`screen`:** opens the viewer (watching), then renders each row with `getLine` (PhoneLink.swift:170-250):
  - SGR codes are `0` plus 1/2/3/4/7/8/9 for style.
  - ansi256 colours below 8 use 30/40+n, below 16 use 90/100+n-8, and the rest use 38/48;5;n. Truecolor uses 38/48;2;r;g;b.
  - Plain-background spaces are written only when something follows them, and trailing empty rows are trimmed.
  - The screen only; scrollback is not included.
- **`type {terminal, text}`:** active open, then a UTF-8 `data` write. No Enter is added (PhoneLink.swift:68-71, 139-142).
- **`control {terminal, cols, rows, take, scroll, n}`** (PhoneLink.swift:72-81):
  - If `take` is false, the phone has not sized or typed yet, and a visible Mac window `terminal:<pane>` exists, it returns `{ok:false, held:true}` and stays watching.
  - Otherwise it opens active. If the size differs, it resizes the emulator and sends a `resize` frame.
  - `scroll` up/down with `n` (clamped 1-12) is sent as typed bytes (PhoneLink.swift:154-166). In mouse mode that is SGR wheel `ESC[<64|65;cols/2;rows/2M`. On the alternate screen it is arrows (`ESC OA/OB` in application-cursor mode, else `ESC[A/B`). Otherwise nothing is sent.
- The emulator's query replies are forwarded only while the viewer is active (PhoneLink.swift:256-259).

## 3. herdr-core methods the app uses that reflexd does not

reflexd's hc.ts uses terminal.label, list, read, get, send, keys, kill, rm, run, plus machine.list and server.status (D/hc.ts:197-444). The app also uses:
- `hello {framed:true}` (CoreLink.swift:63)
- `terminal.attach {terminal, cols, rows, history, observe, display?}` → `{channel}`
- `events.subscribe {terminal}` → `{channel}`
- `terminal.put {terminal, name, data: base64}` → `{path}` (Attachments.swift:112)
- `machine.exec {on, line, input: base64, timeout≤600}` → `{code, stdout: base64}` (HerdrCore.swift:320-323; Attachments.swift:128)
- `machine.connect {machine}` (SettingsView.swift:1208)
- CLI commands rather than RPC: `hc connect`, `hc server status --json`, `hc machine rm <name> --json` (HerdrCore.swift:214, 300).

**Points the source leaves unclear:** the full attach result and paint contents, whether the core sends notifications on channel 0, and any event types other than `size`.

## Open questions (must be answered by measurement, not assumed)

1. The full result object of `terminal.attach` (only `channel` is used by the app).
2. Whether the core ever sends id-less notifications on channel 0.
3. Event types on an `events.subscribe` channel other than `size`.
4. The exact content of the first paint (screen, history, terminal modes) and whether it can be replayed into a fresh emulator byte for byte.
5. How `hc connect` behaves on Windows (named pipe or other transport), for the native Windows host milestone.
