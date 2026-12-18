# Native typed inventory policy and R0 polling adapter

Run the deterministic console probe offline with the .NET 10 SDK:

    dotnet run --project windows/native/Tests/InventoryRead/InventoryRead.Probe.csproj

The probe starts no listener, daemon, agent, terminal, background timer,
notification delivery, or WinUI window. It uses Snapshot and Fleet DTOs, fake
read delegates, a monotonic/manual clock, and held tasks.

The R0 preview now runs a single poll at a time from its owned Daemon. Read
scope is the exact daemon instance and its session. Cancelled, replaced, or
disposed sources cannot publish a late result or schedule another read.
The only live view input is a successful complete snapshot; a healthy empty
snapshot still renders empty. Transport, malformed or incomplete data, and
an unavailable core use the existing Offline path, which disables the
inventory controls while leaving any last rendered rows alone. There are
no changes to the rail's controls, layout, or rendering code. The next
successful read safely restores the stock Render path.

Daemon.Read still reads /api/state and caches /api/config for 10 seconds.
The preview waits 1.5 seconds after each applied result, or 5 seconds
starting with the third consecutive failure. A complete live read resets
the streak; the smoke remains 500 ms with its original 24 attempts.
A state showing retained rows is not a new observation, and cannot clear
them as a successful empty inventory.

Selecting a new scope fences old completions and uses a silent first live
baseline. The policy deduplicates valid question/finished item identities
per session within the daemon lifetime, ignores conflicting duplicates, and
omits bodies from notices. The native adapter does not send or display these
notice records. This validates fake transport loss and recovery; it does
not qualify a live installation or daemon relaunch.
