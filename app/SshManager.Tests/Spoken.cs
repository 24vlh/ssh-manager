global using static SshManager.Window.Texts;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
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

    public static bool IsEnglish(string text) => !Theirs.Contains(text) && (Known.Value.Whole.Contains(text) || English.IsMatch(text) || Known.Value.WithGaps.Any(one => one.IsMatch(text)));

    /// <summary>What can be read now, in the window and in what is open above it, with the names for a screen reader and the hints.</summary>
    private static IEnumerable<string> Read() => PresentationSource.CurrentSources.Cast<PresentationSource>().Select(source => source.RootVisual).OfType<FrameworkElement>().ToArray()
        .SelectMany(Parts<FrameworkElement>).Where(part => part.IsVisible)
        .SelectMany(part => new[] { (part as TextBlock)?.Text, AutomationProperties.GetName(part), AutomationProperties.GetHelpText(part), part.ToolTip as string }).OfType<string>()
        .Select(text => text.Replace('\u00a0', ' ').Replace("\u200b", "", StringComparison.Ordinal).Replace("\ufeff", "", StringComparison.Ordinal).Trim()).Where(text => text.Length > 1).Distinct();
}
