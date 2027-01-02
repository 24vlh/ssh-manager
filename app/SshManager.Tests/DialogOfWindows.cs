using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace SshManager.Window.Tests;

/// <summary>The dialogs for a file and a folder belong to Windows, also in Wine. A check sees only whether one comes.</summary>
internal static class DialogOfWindows
{
    /// <summary>Do something that can open a dialog of Windows, and close the dialog. True when one came.</summary>
    public static bool Opens(Action act)
    {
        bool came = false;
        // The dialog holds up this call until it closes, and the clock goes on in it.
        var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(100), DispatcherPriority.Normal, (_, _) => EnumThreadWindows(GetCurrentThreadId(), (window, _) =>
        {
            var name = new System.Text.StringBuilder(64);
            GetClassName(window, name, name.Capacity);
            if (name.ToString() != "#32770" || !IsWindowVisible(window)) return true;
            came = true;
            PostMessage(window, 0x0010, 0, 0);
            return true;
        }, 0), Dispatcher.CurrentDispatcher);
        try { act(); }
        finally { timer.Stop(); }
        return came;
    }

    private delegate bool Seen(nint window, nint more);
    [DllImport("user32")] private static extern bool EnumThreadWindows(uint thread, Seen seen, nint more);
    [DllImport("kernel32")] private static extern uint GetCurrentThreadId();
    [DllImport("user32", CharSet = CharSet.Unicode, EntryPoint = "GetClassNameW")] private static extern int GetClassName(nint window, System.Text.StringBuilder name, int length);
    [DllImport("user32")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32", EntryPoint = "PostMessageW")] private static extern bool PostMessage(nint window, int message, nint key, nint data);
}
