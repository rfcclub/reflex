# Rules for coding agents in this repository

This repository is a fork of Reflex (upstream `monotykamary/reflex`, MIT) that adds a Windows desktop client and a headless Mac host. Read `docs/windows/design.md` before any work; it is the source of truth. The herdr-core stream protocol is in `docs/windows/herdr-core-stream-protocol.md`.

## Scope

- Work on exactly one issue per pull request. The issue lists its goal, interfaces, out-of-scope items and the check that proves it is done. Do not widen the scope; open nothing new without the owner.
- New code goes only in `linkd/`, `host/`, `windows/` and `docs/windows/`. Do not edit upstream folders (`app/`, `daemon/`, `web/`, `scripts/`, `keys/`, `site/`, `film/`, `integrations/`, `deploy/`) unless the issue explicitly allows it.
- If the design is wrong or incomplete for your issue, say so in the pull request description and stop at the smallest change that keeps the design consistent. Do not silently invent a different protocol, port or file layout.

## Language and content

- Everything committed or posted to GitHub is English: code, comments, commit messages, pull request text, review replies.
- Never commit real IP addresses, host names, user names, absolute home paths, tokens, pairing codes or terminal contents. Use placeholders such as `<host-tailnet-ip>`.

## Tooling

- Bun for TypeScript (`bun install`, `bun test`, `bun build`); no npm, Vite, Jest or Node-only APIs where Bun has one.
- Rust for `windows/src-tauri` (Tauri v2). Windows-only code behind `#[cfg(windows)]`; keep pure logic platform-independent with `cargo test` coverage.
- Tests come first: write a failing test, then the code. Every pull request lists the exact commands it ran and their results.

## Safety

- Never connect to or modify a real herdr-core: integration tests start a disposable core with their own `HC_SESSION` and state folder, and stop it afterwards. Tests needing `hc` skip with a clear message when it is missing.
- Never bind a server to `0.0.0.0` by default.
- Never log tokens, pairing codes or terminal contents.
