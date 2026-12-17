# Reflex native Windows client

**Proposed for review** against [Reflex v0.1.263](https://github.com/monotykamary/reflex/tree/58bec84f8c3a360b045dd365b113729718ab4e44). No Windows compatibility claim yet.

## Why

The Electron experiment demonstrated local and SSH shell interaction. It bypasses the Reflex actor, starts independent PTYs, uses tmux for persistence and has no authoritative agent state. It cannot establish Reflex compatibility. Retain it as an isolated experiment. Exclude its launcher, dependencies, tests and data from the native distribution.

## What changes

Build a sibling desktop client using C# / WinUI 3 and Win32. Port the OS boundary of the existing Bun daemon and use the official Windows x64 herdr-core. Preserve upstream UI behavior, routing, laws, peer model and real subscription-backed agent CLIs. Ship an explicit support matrix for each build.

Start with [architecture](design.md), [module contracts](modules.md), [compatibility scenarios](specs/reflex-native/spec.md), [release gates](tasks.md) and [upstream strategy](upstream.md).
