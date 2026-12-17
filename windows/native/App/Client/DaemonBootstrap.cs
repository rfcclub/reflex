using System.Globalization;
using System.Text.Json;

namespace Reflex.Client;

internal static class DaemonBootstrap
{
    // This is the owned process's redirected stdout, never HTTP /api/health.
    // Construct no client (and thus install no bearer header) until it reports
    // the loopback address it has already bound.
    public static async Task<T> AfterOwnedReadyAsync<T>(
        Func<CancellationToken, ValueTask<string?>> readLine,
        Func<bool> ownerAlive,
        Func<int, T> createClient,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);
        try
        {
            for (var i = 0; i < 32; i++)
            {
                deadline.Token.ThrowIfCancellationRequested();
                if (!ownerAlive()) throw Refused();
                var line = await readLine(deadline.Token).ConfigureAwait(false);
                deadline.Token.ThrowIfCancellationRequested();
                if (line == null || line.Length > 16384) throw Refused();
                if (!line.TrimStart().StartsWith('{')) continue;

                var port = ReadPort(line);
                if (port == null) continue;
                if (!ownerAlive()) throw Refused();
                return createClient(port.Value);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && deadline.IsCancellationRequested)
        {
            throw new TimeoutException("Timed out waiting for the owned reflexd process to listen.");
        }
        throw Refused();
    }

    private static int? ReadPort(string line)
    {
        try
        {
            using var parsed = JsonDocument.Parse(line);
            var ready = parsed.RootElement.EnumerateObject().Where(entry => entry.NameEquals("ready")).ToArray();
            if (ready.Length == 0) return null;
            if (ready.Length != 1 || ready[0].Value.ValueKind != JsonValueKind.Object) throw Refused();

            var fields = ready[0].Value.EnumerateObject().ToLookup(entry => entry.Name, StringComparer.Ordinal);
            if (fields["port"].Count() != 1 || fields["url"].Count() != 1 || fields["token"].Count() != 1 ||
                !fields["port"].Single().Value.TryGetInt32(out var port) || port is < 1 or > 65535 ||
                fields["url"].Single().Value.GetString() != "http://127.0.0.1:" + port.ToString(CultureInfo.InvariantCulture) ||
                fields["token"].Single().Value.GetString() != "(from REFLEX_TOKEN)") throw Refused();
            return port;
        }
        catch (JsonException) { throw Refused(); }
        catch (InvalidOperationException) { throw Refused(); }
    }

    private static InvalidDataException Refused() =>
        new("The owned reflexd process did not provide a valid loopback startup receipt.");
}
