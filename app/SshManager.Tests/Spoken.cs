global using static SshManager.Window.Texts;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using Jsy.Desktop;
using Jsy.Desktop.Testing;
using static Jsy.Desktop.Testing.Checks;

namespace SshManager.Window.Tests;

/// <summary>Opens every screen once more in Romanian and looks for English that stayed: a sentence that was made before the language changed, one that nobody translated, and one that never asked for another language.</summary>
internal static partial class Spoken
{
    // What ssh, Git or a server says, and the names that the invented person gave. Nobody translates these.
    private static readonly string[] Theirs = ["The connection was closed before an SSH identification string was received."];

    // Words that Romanian doesn't have. A piece of the name of a server, such as "reports-and-files", is none.
    [GeneratedRegex(@"(?<![-\w@/.])(the|with|your|you|and|of|this|that|isn't|doesn't|can't|didn't|was|has)(?![-\w@/])", RegexOptions.IgnoreCase)]
    private static partial Regex English { get; }

    /// <summary>The English texts that say something else in Romanian, as somebody reads them, with any value in the gaps.</summary>
    private static readonly Lazy<(HashSet<string> Whole, Regex[] WithGaps)> Known = new(() =>
    {
        using var words = JsonDocument.Parse(typeof(MainWindow).Assembly.GetManifestResourceStream("Romanian.json")!);
        string[] all = [.. words.RootElement.EnumerateObject().Where(one => one.Value.ValueKind == JsonValueKind.Array || Shown(one.Name) != Shown(one.Value.GetString()!)).Select(one => Shown(one.Name))];
        return ([.. all.Where(text => !text.Contains('{'))],
            [.. all.Where(text => text.Contains('{') && Gap.Replace(text, "").Count(char.IsLetter) > 5).Select(text => new Regex("^" + Gap.Replace(Regex.Escape(text).Replace("\\{", "{", StringComparison.Ordinal), "(.+?)") + "$", RegexOptions.Singleline))]);
    });
    [GeneratedRegex(@"\{\d+\}")] private static partial Regex Gap { get; }
    private static string Shown(string text) => text.Split('|')[0].Replace("_", "", StringComparison.Ordinal);

    public static IEnumerable<(string, Action)> Jobs(IEnumerable<(string Name, Action<Screen> Open)> screens, Func<MainWindow> make) => screens.Select(one => ("in Romanian: " + one.Name, (Action)(() =>
    {
        Lang.Use("ro");
        try
        {
            using var window = new TestWindow(make());
            try
            {
                one.Open(window.Steps);
                window.Render();
                Equal("", string.Join("\n        ", Read().Where(IsEnglish)), "English stayed");
                Equal("", string.Join(", ", Lang.Unknown), "These have no Romanian");
            }
            finally { Program.Unasked(window.Wait); }
        }
        finally { Lang.Use("en"); }
    })));

    /// <summary>
    /// A menu may go on below its window, because it is a window of its own. So in a narrow window at the lower edge of the screen every entry still has to lie on the screen, or come there when the menu scrolls.
    /// Windows lets a menu cover the taskbar. So Windows itself is asked whose window a press on the entry would reach.
    /// </summary>
    public static IEnumerable<(string, Action)> Menus(IEnumerable<(string Name, Action<Screen> Open)> screens, Func<MainWindow> make) => screens.SelectMany(one => Lang.Known.Select(language => ($"every entry can be reached, {language}: {one.Name}", (Action)(() =>
    {
        Lang.Use(language);
        try
        {
            using var window = new TestWindow(make());
            var (own, room) = (window.Window, SystemParameters.WorkArea);
            (own.Width, own.Height) = (own.MinWidth, Math.Min(700, room.Height));
            (own.Left, own.Top) = (room.Left, room.Bottom - own.Height);
            window.Render();
            using var watch = new MenuWatch();
            one.Open(window.Steps);
            MenuItem[] Entries() => [.. PresentationSource.CurrentSources.OfType<HwndSource>().Where(source => source.RootVisual is not System.Windows.Window).SelectMany(source => Parts<MenuItem>(source.RootVisual)).Where(item => item.IsVisible)];
            for (long begin = Environment.TickCount64; !watch.HasOpened && Environment.TickCount64 - begin < 5000;) window.Wait(TimeSpan.FromMilliseconds(50));
            window.Render();
            Check(Entries().Length > 1, "No menu is open. " + watch.What);
            var to = PresentationSource.FromVisual(own)!.CompositionTarget!.TransformToDevice.Transform(new Point(SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight));
            List<string> away = [];
            foreach (var entry in Entries())
            {
                entry.BringIntoView();
                window.Render();
                Point begins = entry.PointToScreen(default), ends = entry.PointToScreen(new(entry.ActualWidth, entry.ActualHeight));
                bool isOn = begins.X >= 0 && begins.Y >= 0 && ends.X <= to.X && ends.Y <= to.Y;
                // What a menu that scrolls hides lies on the screen by its numbers too. So the place itself is asked what is there.
                var source = (HwndSource)PresentationSource.FromVisual(entry)!;
                var root = (UIElement)source.RootVisual;
                nint there = WindowFromPoint(new((int)(begins.X + ends.X) / 2, (int)(begins.Y + ends.Y) / 2));
                bool isSeen = there == source.Handle && root.InputHitTest(root.PointFromScreen(new((begins.X + ends.X) / 2, (begins.Y + ends.Y) / 2))) is DependencyObject found && Above(found).Contains(entry);
                if (!isOn || !isSeen && entry.IsEnabled) away.Add($"{entry.Header} at {begins} to {ends}, the screen ends at {to}, there lies {(there == source.Handle ? "the menu" : MenuWatch.Called(there))}");
            }
            Equal("", string.Join("\n        ", away), "Nobody reaches these entries");
        }
        finally { Lang.Use("en"); }
    }))));

    [StructLayout(LayoutKind.Sequential)] private readonly record struct Spot(int X, int Y);
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(Spot point);

    /// <summary>Keeps when a menu opened and who closed it, so that a menu that is gone can be explained without another run.</summary>
    private sealed class MenuWatch : IDisposable
    {
        [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint window, System.Text.StringBuilder name, int size);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(nint window, System.Text.StringBuilder title, int size);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out int program);
        private static readonly System.ComponentModel.DependencyPropertyDescriptor IsOpen = System.ComponentModel.DependencyPropertyDescriptor.FromProperty(ContextMenu.IsOpenProperty, typeof(ContextMenu));
        private static MenuWatch? now;
        private readonly List<ContextMenu> menus = [];
        private readonly List<string> seen = [];

        static MenuWatch() => EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.OpenedEvent, new RoutedEventHandler((menu, _) => now?.Follow((ContextMenu)menu)));

        public MenuWatch() => now = this;
        public bool HasOpened => menus.Count > 0;
        public string What => seen.Count == 0 ? "None was opened." : string.Join("\n        ", [.. seen, $"Now {menus.Count(menu => menu.IsOpen)} of {menus.Count} are open, {menus.Count(menu => menu.IsVisible)} can be seen, in front: {Called(GetForegroundWindow())}."]);

        public static string Called(nint window)
        {
            if (window == 0) return "no window";
            System.Text.StringBuilder name = new(100), title = new(200);
            _ = GetClassName(window, name, name.Capacity);
            _ = GetWindowText(window, title, title.Capacity);
            _ = GetWindowThreadProcessId(window, out int id);
            string program;
            // The program can end between the two questions, and one of Windows itself doesn't always answer.
            try { using var its = System.Diagnostics.Process.GetProcessById(id); program = its.ProcessName; }
            catch (Exception error) when (error is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { program = "a program that is gone"; }
            return $"{name} of {program} ({id}), \"{title}\"";
        }

        private void Follow(ContextMenu menu)
        {
            menus.Add(menu);
            seen.Add("Opened.");
            IsOpen.AddValueChanged(menu, Changed);
        }

        private void Changed(object? menu, EventArgs e) => seen.Add($"{(((ContextMenu)menu!).IsOpen ? "Opened again" : "Closed")}. In front: {Called(GetForegroundWindow())}. {string.Join(" < ", new System.Diagnostics.StackTrace().GetFrames().Skip(1).Select(frame => frame.GetMethod()?.Name).Take(40))}");

        public void Dispose()
        {
            now = null;
            foreach (var menu in menus) IsOpen.RemoveValueChanged(menu, Changed);
        }
    }

    private static IEnumerable<DependencyObject> Above(DependencyObject part)
    {
        for (DependencyObject? at = part; at is not null; at = at is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at)) yield return at;
    }

    public static bool IsEnglish(string text) => !Theirs.Contains(text) && (Known.Value.Whole.Contains(text) || English.IsMatch(text) || Known.Value.WithGaps.Any(one => one.IsMatch(text)));

    /// <summary>What can be read now, in the window and in what is open above it, with the names for a screen reader and the hints.</summary>
    private static IEnumerable<string> Read() => PresentationSource.CurrentSources.Cast<PresentationSource>().Select(source => source.RootVisual).OfType<FrameworkElement>().ToArray()
        .SelectMany(Parts<FrameworkElement>).Where(part => part.IsVisible)
        .SelectMany(part => new[] { (part as TextBlock)?.Text, AutomationProperties.GetName(part), AutomationProperties.GetHelpText(part), part.ToolTip as string }).OfType<string>()
        .Select(text => text.Replace('\u00a0', ' ').Replace("\u200b", "", StringComparison.Ordinal).Replace("\ufeff", "", StringComparison.Ordinal).Trim()).Where(text => text.Length > 1).Distinct();
}
