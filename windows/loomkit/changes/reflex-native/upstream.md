# Contribution strategy

The working fork is [rfcclub/reflex](https://github.com/rfcclub/reflex) (origin). Track [monotykamary/reflex](https://github.com/monotykamary/reflex) as upstream. The checkout is MIT licensed. Preserve notices and check each separately distributed dependency, including hc, fonts and runtime redistributables. Prefer discovery of an existing supported hc until redistribution is confirmed. No publication or upstream contact is part of this design.

For each new pure policy, save gdp-wired laws, a deliberately broken variant, comparison against production code and permanent Bun regression tests. Register the suite in daemon/laws/run.ts. See daemon/laws/pane-answers.ts and daemon/tests/pane-answers.test.ts for the actor portion of B1. HTTP item resolution and live machine delivery need separate integration coverage.

| Proposed change | Destination | Evidence to include |
| --- | --- | --- |
| 1. Portable hc executable resolution | Reflex daemon/src/core-stream.ts | Test Windows PATH delimiter, hc.exe, Unicode, overrides and unchanged Unix lookup. |
| 2. Injectable RPC transport | Reflex daemon/src/hc.ts and host.ts | Transport-independent request/answer fixtures, stdin/stdout lifecycle, Unix regression and Windows CI. |
| 3. Host configuration and build | Reflex daemon/src/main.ts load and package scripts | Separate local paths from remote commands. Show Windows smoke, Darwin/Linux checks and unchanged laws. |
| 4. Desktop contract fixtures | Reflex tests and docs | Share DTO examples, terminal negotiation fixtures, Mac parity recordings with synthetic data and a platform matrix. |
| 5. Windows shell | Separate Windows tree pending maintainer agreement | Submit as an optional sibling client only after R2 evidence and discussion of maintenance, CI, naming and release ownership. |
| Reproducible hc protocol defects | [herdr-core](https://github.com/herdrdev/herdr-core) | Minimal disposable repro, schema, OS and version. Keep Reflex policy out of the core. |

Before proposing a PR, check current upstream guidance and open work, rebase the smallest independent patch and reproduce the base failure. Avoid bundling the Electron prototype, unrelated formatting or release metadata. If upstream declines Windows-specific code, maintain a short adapter patch series and a standalone client with a pinned compatibility manifest. For every upstream update diff Client.swift, CoreLink.swift, daemon API/model, laws and hc schema, then rerun the gate matrix before promotion.

## R0 API scope and remaining acceptance

R0 changes the shared daemon's answer route for Windows, macOS and browser
clients. A stale item ID is refused, not sent to another current question on the
same pane. A supplied non-empty pane hint must match the active item's pane;
omission and empty hints are still compatibility inputs. The Mac client omits
empty panes, and the browser sends an empty string when a card has no pane.
The daemon actor's numeric item IDs are scoped to one daemon lifetime; neither
the ID nor the pane hint proves the same generation after daemon restart.
Changing the compatibility contract or adding a generation guard requires a
separate client migration with Mac and browser tests. R0 has no Windows
answer control, so the handler tests/laws do not qualify native Windows answer
delivery.

The Windows preview requests port zero and waits for the owned daemon's
post-bind ready record on redirected stdout before creating its authenticated
HTTP client. The startup gate is verified with synthetic output/lifecycle
fixtures; this does not claim authentication of arbitrary loopback listeners
or coverage of a live Windows installation.
