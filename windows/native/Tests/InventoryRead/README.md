# Native typed inventory policy probe

Run offline with the .NET 10 SDK:

    dotnet run --project windows/native/Tests/InventoryRead/InventoryRead.Probe.csproj

This is an opt-in read store and deterministic console probe. It starts no
listener, daemon, agents, terminals, timer, notification delivery, or WinUI
window. The tests use current Snapshot and Fleet DTOs, a fake read delegate,
a monotonic/manual clock, and held tasks that complete out of order.

The existing app calls Daemon.Read, reads /api/state, and caches /api/config
for 10 seconds after a successful read. Its 2-second preview and 500-ms
smoke delays are unchanged. The future consumer can select a scope consisting
of its known child-daemon instance ID and exact Daemon.Session; an injected
reader can wrap that instance's Daemon.Read. A timer-owning caller uses DueIn
for the next check and can request an explicit refresh earlier. Intervals
are measured from an applied completion, 1.5 seconds normally and 5 seconds
from the third consecutive failure. The next complete live snapshot resets
the streak. Unreachable, malformed, or incomplete reads cannot turn retained
data into a successful empty list. Cancellation is not a failed poll.

A newer poll start supersedes outstanding attempts, even if an older result
arrives first. Selecting a new scope clears last-good data and fences old
completions. The first complete live snapshot after each selection is a
silent baseline. Stable item IDs are remembered per session for the lifetime
of the selected daemon instance, including a return to a previously selected
session. Exact duplicates yield one event, conflicting uses of an ID yield
none; removal/reappearance and refresh do not replay. Only ask and ready
produce question and finished notices, in the same order as the question-first
inbox. No body text is copied into notice records. This requires the caller to
rotate the scope when the daemon instance changes; a cached Fleet read remains
subject to the existing cache policy. No surface is wired to the store yet.

## Why this branch does not wire the R0 poll loop

R0's existing Render method re-enables inventory even for a backend-unavailable
snapshot and can show the empty-agent message. Its other entry, Offline, safely
disables inventory, but would change what the existing unavailable state
displays. Preserve the existing renderer and compatibility behavior here.
A future integration must explicitly agree on the unavailable presentation
before wiring the full policy. An isolated cadence-only change would not
establish correct retained-versus-empty rendering.
