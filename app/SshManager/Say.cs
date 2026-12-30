using System.Windows;
using Jsy.Desktop;

namespace SshManager.Window;

/// <summary>Small helps for sentences and lines that several pages use.</summary>
internal static class Say
{
    /// <summary>What follows from a tick. A screen reader changes it without a click, so nobody listens to that.</summary>
    public static void Hear(System.Windows.Controls.Primitives.ToggleButton tick, Action look)
    {
        tick.Checked += (_, _) => look();
        tick.Unchecked += (_, _) => look();
    }

    /// <summary>"a", "a and b", "a, b and c".</summary>
    public static string Together(IReadOnlyList<string> names) => names.Count < 2 ? string.Concat(names) : T("{0} and {1}", string.Join(", ", names.Take(names.Count - 1)), names[^1]);

    /// <summary>For the pages where a person would drop a file. Windows stops it without a word when only this app runs as administrator.</summary>
    public static Notice NoDrop(MainWindow window) => new() { Outcome = Outcome.Information, Message = T("You can't drop files here, because SSH Manager runs as administrator. Choose them with a button instead."), Visibility = window.Desk.Now.IsRaised ? Visibility.Visible : Visibility.Collapsed };

    /// <summary>A line that leads somewhere.</summary>
    public static LineButton Way(string glyph, string title, string detail, Action go, object? end = null)
    {
        var line = new LineButton(glyph, title, detail, end);
        line.Click += (_, _) => go();
        return line;
    }
}
