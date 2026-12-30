global using static SshManager.Window.Texts;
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
            one.Open(window.Steps);
            window.Render();
            Equal("", string.Join("\n        ", Read().Where(IsEnglish)), "English stayed");
            Equal("", string.Join(", ", Lang.Unknown), "These have no Romanian");
        }
        finally { Lang.Use("en"); }
    })));

    /// <summary>
    /// A menu may go on below its window, because it is a window of its own. So in a narrow window at the lower edge of the screen every entry still has to lie on the screen, or come there when the menu scrolls.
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
            one.Open(window.Steps);
            window.Render();
            MenuItem[] Entries() => [.. PresentationSource.CurrentSources.OfType<HwndSource>().Where(source => source.RootVisual is not System.Windows.Window).SelectMany(source => Parts<MenuItem>(source.RootVisual)).Where(item => item.IsVisible)];
            Check(Entries().Length > 1, "No menu is open.");
            var toPixels = PresentationSource.FromVisual(own)!.CompositionTarget!.TransformToDevice;
            var (from, to) = (toPixels.Transform(room.TopLeft), toPixels.Transform(room.BottomRight));
            List<string> away = [];
            foreach (var entry in Entries())
            {
                entry.BringIntoView();
                window.Render();
                Point begins = entry.PointToScreen(default), ends = entry.PointToScreen(new(entry.ActualWidth, entry.ActualHeight));
                bool isOn = begins.X >= from.X && begins.Y >= from.Y && ends.X <= to.X && ends.Y <= to.Y;
                // What a menu that scrolls hides lies on the screen by its numbers too. So the place itself is asked what is there.
                var root = (UIElement)PresentationSource.FromVisual(entry)!.RootVisual;
                bool isSeen = root.InputHitTest(root.PointFromScreen(new((begins.X + ends.X) / 2, (begins.Y + ends.Y) / 2))) is DependencyObject found && Above(found).Contains(entry);
                if (!isOn || !isSeen && entry.IsEnabled) away.Add($"{entry.Header} at {begins} to {ends}, the screen ends at {to}");
            }
            Equal("", string.Join("\n        ", away), "Nobody reaches these entries");
        }
        finally { Lang.Use("en"); }
    }))));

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
