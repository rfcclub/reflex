using Microsoft.UI.Xaml.Media;

namespace Reflex;

// Optional Release timing marker. Signal only after a connected state has been
// applied and XAML has rendered a frame, not just when the HWND is created.
internal sealed class PaintProbe(EventWaitHandle signal) : IDisposable
{
    private bool requested;

    public static PaintProbe? FromArguments()
    {
        const string prefix = "--measure=";
        var arg = Environment.GetCommandLineArgs().FirstOrDefault(a => a.StartsWith(prefix, StringComparison.Ordinal));
        return arg != null && Guid.TryParseExact(arg[prefix.Length..], "N", out var id) &&
            EventWaitHandle.TryOpenExisting($@"Local\Reflex.Paint.{id:N}", out var handle)
            ? new PaintProbe(handle) : null;
    }

    public void InventoryReady()
    {
        if (requested) return;
        requested = true;
        CompositionTarget.Rendered += OnRendered;
    }

    private void OnRendered(object? sender, RenderedEventArgs args)
    {
        CompositionTarget.Rendered -= OnRendered;
        signal.Set();
    }

    public void Dispose()
    {
        if (requested) CompositionTarget.Rendered -= OnRendered;
        signal.Dispose();
    }
}
