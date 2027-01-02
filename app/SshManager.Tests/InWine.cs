// The checks say TestWindow. Here that is this one and not the one of the library.
global using TestWindow = SshManager.Window.Tests.TestWindow;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Jsy.Desktop;
using Jsy.Desktop.Testing;
using static Jsy.Desktop.Testing.Checks;

namespace SshManager.Window.Tests;

/// <summary>
/// Takes the place of the test window of JSY Desktop when the checks run in Wine, on a PC without a virtual machine. Wine has no client for UI Automation, so this asks
/// the window itself for what it would tell a screen reader. It proves the flows. That a screen reader really gets them, and how the window looks, only Windows can show.
/// </summary>
internal sealed class TestWindow : IDisposable
{
    public System.Windows.Window Window { get; }

    public TestWindow(System.Windows.Window window)
    {
        (Window = window).ShowInTaskbar = false;
        Window.Show();
        Window.Activate();
        Wait(TimeSpan.FromMilliseconds(50));
    }

    public Screen Steps => Program.StepsOf(Window);

    public void Wait(TimeSpan time)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(time, DispatcherPriority.Normal, (_, _) => frame.Continue = false, Window.Dispatcher);
        Dispatcher.PushFrame(frame);
        timer.Stop();
        Window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
    }

    public void Until(Func<bool> met, string otherwise)
    {
        for (int i = 0; i < 100 && !met(); i++) Wait(TimeSpan.FromMilliseconds(100));
        Check(met(), otherwise + "\n        The window says: " + Said());
    }

    /// <summary>All words that can be seen now, with the spaces and breaks that nobody sees written out.</summary>
    private static string Said() => string.Join(" | ", PresentationSource.CurrentSources.Cast<PresentationSource>().Select(source => source.RootVisual).OfType<FrameworkElement>().ToArray()
        .SelectMany(Parts<System.Windows.Controls.TextBlock>).Where(text => text.IsVisible && text.Text.Length > 0).Select(text => text.Text.Replace("\u00a0", "<nbsp>").Replace("\u200b", "<break>").Replace("\ufeff", "<join>").Replace("\n", "<line>")).Distinct());

    public Jsy.Desktop.Testing.TestWindow.Node? Find(string name, ControlType? type = null)
    {
        var peer = All().FirstOrDefault(peer => IsNamed(peer, name) && (type is null || "ControlType." + peer.GetAutomationControlType() == type.ProgrammaticName));
        return peer is null ? null : new(peer.GetName(), peer.GetAutomationControlType().ToString(), peer.GetItemStatus(), peer.IsEnabled(), [.. (peer.GetChildren() ?? []).Select(child => child.GetName())]);
    }

    public void Invoke(string name)
    {
        // A screen reader asks from outside, so it hears only what the window has finished drawing.
        Render();
        var peer = All().FirstOrDefault(peer => IsNamed(peer, name) && peer.GetPattern(PatternInterface.Invoke) is IInvokeProvider) ?? throw new InvalidOperationException($"There is no button \"{name}\".");
        // As for a screen reader, a switched-off button is no button.
        if (!peer.IsEnabled()) throw new ElementNotEnabledException($"\"{name}\" is switched off.");
        ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
        Wait(TimeSpan.FromMilliseconds(20));
    }

    public void Toggle(string name)
    {
        Render();
        var peer = All().FirstOrDefault(peer => IsNamed(peer, name) && peer.GetPattern(PatternInterface.Toggle) is IToggleProvider) ?? throw new InvalidOperationException($"There is no switch and no tick box \"{name}\".");
        ((IToggleProvider)peer.GetPattern(PatternInterface.Toggle)).Toggle();
        Wait(TimeSpan.FromMilliseconds(20));
    }

    /// <summary>The checks ask this only for the words of a failure, so it names everything that the window would tell.</summary>
    public string Ask(string name, Func<AutomationElement, string> read) => string.Join(", ", All().Select(peer => peer.GetName()).Where(said => said.Length > 0).Distinct());

    public void Render() => Wait(TimeSpan.FromMilliseconds(20));

    /// <summary>What a click does: the field gets the keyboard, the button works.</summary>
    public void Click(FrameworkElement element)
    {
        Check(element.IsVisible, $"Nobody can see {element}, so nobody can press it.");
        element.Focus();
        if (UIElementAutomationPeer.CreatePeerForElement(element) is { } peer)
            if (peer.GetPattern(PatternInterface.Toggle) is IToggleProvider tick) tick.Toggle();
            else if (peer.GetPattern(PatternInterface.Invoke) is IInvokeProvider button) button.Invoke();
        Render();
    }

    /// <summary>Files from the Explorer are let go above an element.</summary>
    public void Drag(FrameworkElement from, FrameworkElement over, FrameworkElement to, params string[] files)
    {
        foreach (var element in new[] { from, over, to }) Check(element.IsVisible, $"Nobody can see {element}, so nobody can press it.");
        var data = new DataObject(DataFormats.FileDrop, files);
        foreach (var what in new[] { DragDrop.PreviewDragEnterEvent, DragDrop.DragEnterEvent, DragDrop.PreviewDropEvent, DragDrop.DropEvent })
        {
            var args = (DragEventArgs)Activator.CreateInstance(typeof(DragEventArgs), BindingFlags.Instance | BindingFlags.NonPublic, null, [data, DragDropKeyStates.None, DragDropEffects.Copy, to, new Point(5, 5)], null)!;
            args.RoutedEvent = what;
            to.RaiseEvent(args);
        }
        Render();
    }

    [DllImport("user32")] private static extern nint GetFocus();
    private delegate bool Seen(nint window, nint more);
    [DllImport("user32")] private static extern bool EnumThreadWindows(uint thread, Seen seen, nint more);
    [DllImport("kernel32")] private static extern uint GetCurrentThreadId();
    [DllImport("user32", CharSet = CharSet.Unicode, EntryPoint = "GetClassNameW")] private static extern int GetClassName(nint window, System.Text.StringBuilder name, int length);
    [DllImport("user32")] private static extern bool IsWindowVisible(nint window);

    /// <summary>Do something that can open a dialog of Windows, and close the dialog. True when one came.</summary>
    public static bool OpensDialog(Action act)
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
    [DllImport("user32")] private static extern bool SetKeyboardState(byte[] keys);
    [DllImport("user32", EntryPoint = "PostMessageW")] private static extern bool PostMessage(nint window, int message, nint key, nint data);

    public void Press(Key key, ModifierKeys with = ModifierKeys.None)
    {
        nint window = GetFocus() is var focus && focus != 0 ? focus : new WindowInteropHelper(Window).Handle;
        int code = KeyInterop.VirtualKeyFromKey(key);
        byte[] held = new byte[256];
        foreach (var (one, number) in new[] { (ModifierKeys.Shift, 0x10), (ModifierKeys.Control, 0x11), (ModifierKeys.Alt, 0x12) })
            if (with.HasFlag(one)) held[number] = held[number == 0x10 ? 0xA0 : number == 0x11 ? 0xA2 : 0xA4] = 0x80;
        if (with != ModifierKeys.None) SetKeyboardState(held);
        Check(PostMessage(window, 0x100, code, 1) && PostMessage(window, 0x101, code, unchecked((int)0xc0000001)), $"Unable to deliver {key} to the test window.");
        Render();
        if (with != ModifierKeys.None) SetKeyboardState(new byte[256]);
    }

    /// <summary>The window and everything open above it, a menu for example, which is a window of its own.</summary>
    private static IEnumerable<AutomationPeer> All() => PresentationSource.CurrentSources.Cast<PresentationSource>().Select(source => source.RootVisual).OfType<UIElement>().ToArray()
        .Select(UIElementAutomationPeer.CreatePeerForElement).OfType<AutomationPeer>().SelectMany(Below);
    private static IEnumerable<AutomationPeer> Below(AutomationPeer peer)
    {
        // As for a screen reader, what nobody sees is not there. A page that waits behind another one is such a part.
        if (peer.IsControlElement()) yield return peer;
        peer.ResetChildrenCache();
        foreach (var child in peer.GetChildren() ?? []) foreach (var one in Below(child)) yield return one;
    }
    private static bool IsNamed(AutomationPeer peer, string name) => peer.GetName().Replace('\u00a0', ' ') == name.Replace('\u00a0', ' ');

    /// <summary>Closing during work asks first. A window whose question nobody answers would stay for the next check, which would then press the buttons of this one.</summary>
    public void Dispose()
    {
        Window.Close();
        if (Application.Current.Windows.OfType<AppShell>().Contains(Window)) typeof(AppShell).GetMethod("Leave", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(Window, null);
    }
}

/// <summary>A photograph of the screen stays black in Wine. So the window and its menus are drawn once more into a picture, without the screen. For looking at one's own work: how Windows draws them is seen only there.</summary>
internal static class Drawn
{
    /// <summary>Every screen, light and dark, wide and narrow, in both languages.</summary>
    public static int Run(string folder, IEnumerable<(string Name, Func<System.Windows.Window> Window, Action<Screen> Open)> screens, Action<Appearance, double> look)
    {
        int wrong = 0;
        foreach (var (name, window, open) in screens)
        {
            wrong += new Pictures(window, look).Add(name, screen => { open(screen); Save(screen.Window, Path.Combine(folder, screen.Shot + ".drawn")); }, Sizes.Wide | Sizes.Narrow).Run(folder, "1/1", Looks.Light | Looks.Dark);
            // The black photograph is there now, so the drawing can take its place. Other parts of the same run write into this folder too.
            foreach (string file in Directory.GetFiles(folder, name + "-*.drawn")) File.Move(file, Path.ChangeExtension(file, ".png"), true);
        }
        return wrong;
    }

    public static void Save(System.Windows.Window window, string file)
    {
        var origin = window.PointToScreen(default);
        var all = new DrawingVisual();
        using (var paper = all.RenderOpen())
            // A menu lies above the window to which it belongs.
            foreach (var root in PresentationSource.CurrentSources.OfType<HwndSource>().Select(source => source.RootVisual).OfType<FrameworkElement>()
                .Where(root => root.IsVisible && root.ActualWidth > 0 && root.ActualHeight > 0).OrderBy(root => root is System.Windows.Window ? 0 : 1).ToArray())
            {
                var part = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth), (int)Math.Ceiling(root.ActualHeight), 96, 96, PixelFormats.Pbgra32);
                part.Render(root);
                paper.DrawImage(part, new Rect((Point)(root.PointToScreen(default) - origin), new Size(part.Width, part.Height)));
            }
        var picture = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        picture.Render(all);
        using var target = File.Create(file);
        new PngBitmapEncoder { Frames = { BitmapFrame.Create(picture) } }.Save(target);
    }
}
