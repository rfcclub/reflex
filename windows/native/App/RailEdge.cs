using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Windows.Graphics;
using VirtualKey = Windows.System.VirtualKey;

namespace Reflex;

internal sealed partial class RailWindow
{
    private const int ExStyle = -20, ToolWindow = 0x80, Topmost = 0x8, AppWindowStyle = 0x40000, NoActivate = 0x08000000;
    private DispatcherQueueTimer dwell = null!;
    private nint hwnd;
    private bool expanded;
    private bool pinned;
    private bool suppressHover;

    private void InitializeEdge()
    {
        hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(false, false);
            presenter.IsResizable = false;
            presenter.IsMinimizable = false;
            presenter.IsMaximizable = false;
            presenter.IsAlwaysOnTop = true;
        }
        AppWindow.IsShownInSwitchers = true;
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "Reflex.ico"));
        SetPassive(true);
        dwell = DispatcherQueue.CreateTimer();
        dwell.IsRepeating = false;
        dwell.Tick += (_, _) => SetExpanded(true);
        Activated += (_, args) => HandleWindowActivation(args.WindowActivationState);
        Closed += (_, _) => dwell.Stop();
        Reposition();
    }

    internal void ShowEdge()
    {
        AppWindow.Show(false);
        EnsureTopmost();
    }

    private void EnsureTopmost()
    {
        // Show can leave the presenter topmost without the corresponding HWND style.
        // Keep the rail visible without activating it or touching any other window.
        const uint flags = 0x0001 | 0x0002 | 0x0010 | 0x0200; // no size, move, activate, or owner Z order
        if ((GetWindowLongPtr(hwnd, ExStyle) & Topmost) == 0 && !SetWindowPos(hwnd, -1, 0, 0, 0, 0, flags))
            throw new InvalidOperationException("Cannot surface the Reflex edge icon.");
    }

    private void HandleWindowActivation(WindowActivationState state)
    {
        if (state == WindowActivationState.Deactivated)
        {
            if (!keyboardFocus) return;
            keyboardFocus = false;
            SetPassive(true);
            return;
        }

        // The taskbar and Alt+Tab can explicitly activate the window.
        // ShowEdge and mouse dwell do not request foreground activation.
        if (keyboardFocus) return;
        pinned = true;
        suppressHover = false;
        dwell.Stop();
        SetPassive(false);
        keyboardFocus = true;
        if (!expanded) SetExpanded(true);
        else CollapseButton.Focus(FocusState.Keyboard);
    }

    private void SurfaceEntered(object sender, PointerRoutedEventArgs e)
    {
        if (expanded || suppressHover || e.Pointer.PointerDeviceType != Microsoft.UI.Input.PointerDeviceType.Mouse) return;
        dwell.Interval = TimeSpan.FromMilliseconds(agentCount == 0 ? 500 : 220);
        dwell.Start();
    }

    private void SurfaceExited(object sender, PointerRoutedEventArgs e)
    {
        suppressHover = false;
        dwell.Stop();
        if (expanded && !pinned && !keyboardFocus) SetExpanded(false);
    }

    private void OpenRail(object sender, RoutedEventArgs e)
    {
        // Window activation can expand the rail before this Click arrives.
        // The edge tab opens the rail even when it is already open.
        dwell.Stop();
        pinned = true;
        suppressHover = false;
        SetExpanded(true);
    }

    private void CollapseRail(object sender, RoutedEventArgs e)
    {
        dwell.Stop();
        pinned = false;
        suppressHover = true;
        SetExpanded(false);
    }


    private void SetExpanded(bool value)
    {
        if (expanded == value) return;
        expanded = value;
        EdgeTab.Visibility = expanded ? Visibility.Collapsed : Visibility.Visible;
        ExpandedRail.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        Reposition();
        if (keyboardFocus) (expanded ? CollapseButton : EdgeTab).Focus(FocusState.Keyboard);
    }

    private void FocusRail(object sender, RoutedEventArgs e)
    {
        pinned = true;
        SetPassive(false);
        keyboardFocus = SetForegroundWindow(hwnd);
        if (keyboardFocus) CollapseButton.Focus(FocusState.Keyboard);
        else SetPassive(true);
    }

    private void RailKeyDown(object sender, KeyRoutedEventArgs e) => e.Handled |= HandleRailKey(e.Key);

    private bool HandleRailKey(VirtualKey key)
    {
        if (key != VirtualKey.Escape || !expanded) return false;
        pinned = false;
        suppressHover = true;
        dwell.Stop();
        SetExpanded(false);
        return true;
    }

    private void ExitRail(object sender, RoutedEventArgs e) => Close();

    private void Reposition()
    {
        // Init, the dwell timer and the UI handlers all reposition on this HWND's dispatcher.
        if (!SetWindowSubclass(hwnd, edgeMinimum, 0, expanded ? (nuint)0 : 1))
            throw new InvalidOperationException("Cannot configure the Reflex edge width.");
        var work = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        AppWindow.MoveAndResize(EdgeBounds(work, GetDpiForWindow(hwnd), expanded, ExpandedHeightDip));
    }

    private static RectInt32 EdgeBounds(RectInt32 work, uint dpi, bool expanded, int panelHeightDip = 490)
    {
        int Pixels(int dip) => (int)Math.Round(dip * Math.Max(dpi, 96u) / 96.0);
        int width = Math.Min(Pixels(expanded ? 352 : 39), Math.Max(1, work.Width));
        int height = Math.Min(Pixels(expanded ? panelHeightDip : 39), Math.Max(1, work.Height - Pixels(12)));
        return new(work.X + work.Width - width, work.Y + (work.Height - height) / 2, width, height);
    }

    private void SetPassive(bool passive)
    {
        var style = GetWindowLongPtr(hwnd, ExStyle);
        // APPWINDOW makes a passive NOACTIVATE window eligible for the taskbar.
        var eligible = (style | AppWindowStyle) & ~ToolWindow;
        var intended = passive ? eligible | NoActivate : eligible & ~NoActivate;
        if (style == intended) return;
        if (SetWindowLongPtr(hwnd, ExStyle, intended) == 0 && Marshal.GetLastWin32Error() != 0)
            throw new InvalidOperationException("Cannot set the Reflex window activation mode.");
    }

    // Win32's tracking minimum otherwise widens the compact window without moving its
    // origin, pushing the tab content past the edge of the display.
    // Root the callback for the lifetime of the native windows; remove it on WM_NCDESTROY.
    private static readonly WindowSubclass edgeMinimum = AdjustEdgeMinimum;

    private static nint AdjustEdgeMinimum(nint handle, uint message, nuint wParam, nint lParam,
        nuint subclassId, nuint referenceData)
    {
        const uint getMinMaxInfo = 0x0024, ncDestroy = 0x0082;
        if (message == ncDestroy) RemoveWindowSubclass(handle, edgeMinimum, subclassId);
        var result = DefSubclassProc(handle, message, wParam, lParam);
        if (message == getMinMaxInfo && referenceData == 1 && lParam != 0)
        {
            var limits = Marshal.PtrToStructure<MinMaxInfo>(lParam);
            limits.MinTrackSize.X = 1;
            Marshal.StructureToPtr(limits, lParam, false);
            return 0;
        }
        return result;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TrackPoint { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo
    {
        public TrackPoint Reserved, MaxSize, MaxPosition, MinTrackSize, MaxTrackSize;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate nint WindowSubclass(nint handle, uint message, nuint wParam,
        nint lParam, nuint subclassId, nuint referenceData);

    [DllImport("comctl32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowSubclass(nint handle, WindowSubclass callback, nuint id, nuint data);

    [DllImport("comctl32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RemoveWindowSubclass(nint handle, WindowSubclass callback, nuint id);

    [DllImport("comctl32.dll")]
    private static extern nint DefSubclassProc(nint handle, uint message, nuint wParam, nint lParam);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint handle, nint insertAfter, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern nint GetWindowLongPtr(nint handle, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern nint SetWindowLongPtr(nint handle, int index, nint value);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint handle);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint handle);
}
