# Module contracts

Proposed paths under windows/native/. Keep the deployable projects small. Subdirectories below are ownership boundaries, not a requirement for a project per class. Prefer files below 300 lines. Review splits early and keep handwritten source under 800 lines. Generated output stays separate. No runtime dependency on windows/ui, node-pty or tmux.

| Owner | Inputs → outputs | Boundary and failure behavior |
| --- | --- | --- |
| App/Bootstrap | Profile → daemon health, version, ownership | Single instance per profile. Resolve configured tools, start only owned processes. Use per-user storage and authenticated loopback. Reuse healthy matching services. Never terminate hc or externally owned daemons on exit. |
| App/Platform | Window intents → Win32 events | Tray, hotkeys, focus policy, startup, notifications, monitor coordinates. Handle shortcut conflicts and DPI changes independently. |
| App/Meniscus | View state → Rail, Peek, Ask, Inbox, Feed, Settings | UI thread only. Forward actions to client interfaces. No shell or routing logic. |
| Client/Contracts | Upstream JSON → immutable DTOs | Mirror app/Sources/Reflex/Client.swift and daemon/src/model.ts. Preserve optional fields. Reject invalid target IDs. Unknown enums display as unknown. |
| Client/State | Health, state, stopped, machine and feed snapshots → view state | Coalesce polling, cancel obsolete requests, drop earlier generations. Full pane address plus profile identifies a pane. Track last success separately from online status. |
| Client/Commands | User intent → daemon request → pending/result | Preserve actual upstream payloads and IDs. Do not replay a timed-out mutation. Re-read state and ask the user if the outcome is indeterminate. |
| Terminal/CoreLink | hc connect bytes → control and stream frames | Dedicated binary stdio, independent stderr. Bounded lengths, request correlation, early-frame handling, cancellation, reconnect. |
| Terminal/Surface | Frames → render, keyboard, focus and measured cells | Hide renderer behind an interface. No daemon secrets. Normalize keyboard only as required by negotiated modes. |
| Tests | Recorded public contracts, synthetic state, disposable core → gate evidence | Separate protocol fixtures, native UI automation and live integration. Never record private terminal contents. |

## Shared daemon seams

| Current source under daemon/src | Minimal change |
| --- | --- |
| main.ts load, host.ts | Resolve home, data, temp, app resources, shell, executable suffix and PATH delimiter per OS. Honor explicit env and test overrides. Keep Unix defaults byte-compatible. Separate host and target path semantics, including spaces, Unicode, drive roots and UNC. |
| hc.ts call, host.ts unixCall | Preserve existing request/answer codec and error kinds. Inject a transport for the selected HC_SESSION. Prototype stdio via hc connect with timeouts, exit cleanup and session isolation. Keep plain RPC separate from framed streams. |
| core-stream.ts findHcBinary | Replace colon-only PATH parsing and bare executable assumptions. Test explicit paths, hc.exe discovery, missing tools and correct installed version. |
| main.ts effects, hc.ts discovery, shell helpers | Use argument arrays, distinguish local PowerShell, sh templates and remote Unix commands. Audit hardcoded zsh, mkdir/sh, Darwin process inspection, feed.sock and hook installers separately. Unsupported capabilities stay disabled with a reason. |
| daemon/package.json, build assets | Add an independent Bun Windows x64 compile target and Windows packaging smoke test. Confirm web assets, provider helpers, gate components and profiles can resolve from installed locations. Preserve existing Darwin/Linux targets. |

## Commands and state

Use the same local bearer-authenticated service as the Mac client. Check real DTOs for each pinned revision. Route names below use the /api prefix.

| Intent | Contract |
| --- | --- |
| Inspect | health, state, stopped, pane, folders. Connection health, agent status, viewer attachment and pending decisions remain independent. |
| Ask | candidates, route, send, spawn, resume, cancel. Keep the selected machine, profile and full terminal address. |
| Respond | answer with item/pane/key, dismiss, gate/status, gate/config, gate/veto. Preserve daemon policy and actual user choices. |
| Collaborate | feed, feed/open, feed/reply, feed/resolve, feed/dismiss, feed/snooze. Use upstream ordering and sync. |
| Manage | reindex, machine/pausing, close. Match upstream machine registration through hc. Keep SSH host discovery as setup input only. |
| Interactive terminal | Direct framed stream for keyboard and repaint. Preserve daemon keys/text paths for clients that use them. Closing a viewer detaches. |

Agent status comes from the daemon. Internal idle, working, blocked, finished, unknown serialize as idle, working, blocked, done, unknown. An OSC 7501 status, supported fallback and identity labels have different meanings in hc.ts. Do not infer work from recent output or process existence. Keep terminal identity scoped to its core session and machine, e.g. t7 versus mini/t7. Never split remote identifiers using host filesystem conventions.

## Transport detail

- Follow CoreLink.swift and core-stream.ts. After framed hello, channel zero carries JSON-RPC. Header is channel u32 LE, kind u8, length u32 LE. Bound buffer sizes. Handle fragmented/coalesced frames and early data. Baseline kinds 0–5 are DATA, CREDIT, CLOSE, RESIZE, FOCUS and FACTS. Return credit after consumption, including the initial 256 KiB window in the Mac baseline.
- The [published protocol](https://github.com/herdrdev/herdr-core/blob/master/schema/README.md) can be newer than the pinned app. Negotiate automatic_input and size_control before using extension frames. Preserve origin of device replies. Test Win32 input mode CSI ?9001h/l, paste, IME, Ctrl+C and duplicate replies. A read-only viewer never writes or resizes.
- Register remote machines through [hc machines](https://github.com/herdrdev/herdr-core/blob/master/docs/machines.md). Start with authorized SSH peers and the existing machine model. Verify [Reflex Link](../../../../docs/reflex-link.md) separately before enabling direct paired routes. Keep peer authorization and unpair behavior intact. No new inbound daemon exposure.
