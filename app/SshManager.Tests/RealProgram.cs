using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace SshManager.Window.Tests;

/// <summary>
/// The delivered program, used from outside as a person or a screen reader does: by the names of its buttons and fields. It has the real engine, the real settings of this account and
/// real programs around it, so this runs only in a test VM.
/// </summary>
internal sealed class RealProgram : IDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);
    private readonly string exe, pictures;
    private readonly Action<string> say;
    private int number;

    public RealProgram(string exe, string pictures, Action<string> say) => (this.exe, this.pictures, this.say) = (exe, Directory.CreateDirectory(pictures).FullName, say);

    /// <summary>Start it and wait for its window. The first one ends right away, because it starts the guarded one.</summary>
    /// <returns>The milliseconds until the window was there.</returns>
    public long Start(params string[] words)
    {
        var watch = Stopwatch.StartNew();
        using (Process.Start(new ProcessStartInfo(exe, words) { WorkingDirectory = Path.GetDirectoryName(exe)! })) { }
        // Windows looks through a program that it has never seen before, and that takes half a minute. How long is long enough decides whoever reads the time.
        var alone = Stopwatch.StartNew();
        Until(() =>
        {
            if (Running.Length > 0) alone.Restart();
            return MainOne() is not null || alone.Elapsed > TimeSpan.FromSeconds(5);
        }, "The window didn't come.", TimeSpan.FromSeconds(90));
        long time = watch.ElapsedMilliseconds;
        if (MainOne() is null) throw new InvalidOperationException("The program ended before its window was there.");
        say($"started after {time} ms, memory {Memory()}");
        HasItsLook();
        return time;
    }

    /// <summary>A window without the styles of the library shows the grey buttons of Windows. It still does everything, so nothing but its picture tells. This grey stands nowhere in the look of the app.</summary>
    private void HasItsLook()
    {
        if (MainOne() is null) return;
        Thread.Sleep(400);
        var screen = Shot();
        var dots = new int[screen.PixelWidth * screen.PixelHeight];
        new FormatConvertedBitmap(screen, System.Windows.Media.PixelFormats.Bgra32, null, 0).CopyPixels(dots, screen.PixelWidth * 4, 0);
        int grey = dots.Count(dot => (dot & 0xFFFFFF) == 0xDDDDDD);
        if (grey < 1500) return;
        Picture("without-its-look");
        throw new InvalidOperationException($"The window came without its look: {grey} dots have the grey of a plain button of Windows.");
    }

    public static string Memory() => string.Join(" + ", Running.Select(one => $"{one.WorkingSet64 / 1048576} MB"));

    /// <summary>The window of the program itself, not one of its questions.</summary>
    private static AutomationElement? MainOne() => Windows().FirstOrDefault(window => Safe(() => window.Current.Name, "") == "SSH Manager");

    /// <summary>All windows of the program: its own, its questions, its open lists and the dialogs of Windows that it shows.</summary>
    private static AutomationElement[] Windows()
    {
        var ids = Running.Select(one => one.Id).ToHashSet();
        return Safe(() => AutomationElement.RootElement.FindAll(TreeScope.Children, System.Windows.Automation.Condition.TrueCondition).Cast<AutomationElement>().Where(window => ids.Contains(Safe(() => window.Current.ProcessId, 0))).ToArray(), []);
    }

    public static bool IsShown => MainOne() is not null;

    /// <summary>The cross in the corner of the window.</summary>
    public static void Close() => ((WindowPattern)MainOne()!.GetCurrentPattern(WindowPattern.Pattern)).Close();

    public static Process[] Running => Process.GetProcessesByName("SSH Manager");

    private static T Safe<T>(Func<T> read, T other)
    {
        try { return read(); }
        catch (Exception error) when (error is ElementNotAvailableException or COMException or InvalidOperationException or TimeoutException) { return other; }
    }

    public static void Until(Func<bool> done, string otherwise, TimeSpan? patience = null) => Until(done, () => otherwise, patience);

    private static void Until(Func<bool> done, Func<string> otherwise, TimeSpan? patience = null)
    {
        var watch = Stopwatch.StartNew();
        while (!done())
        {
            if (watch.Elapsed > (patience ?? Patience)) throw new TimeoutException(otherwise());
            Thread.Sleep(80);
        }
    }

    private sealed record Part(AutomationElement Element, string Name, ControlType Type, bool IsOn, bool IsHidden);

    /// <summary>Everything in all windows, read in one go. Numbers and their units stand together with a space that doesn't part them, and here it is an ordinary one.</summary>
    private static IEnumerable<Part> Parts()
    {
        var once = new CacheRequest { TreeFilter = Automation.RawViewCondition };
        foreach (var what in new[] { AutomationElement.NameProperty, AutomationElement.ControlTypeProperty, AutomationElement.IsEnabledProperty, AutomationElement.IsOffscreenProperty }) once.Add(what);
        using (once.Activate())
            return [.. Windows().SelectMany(window => Safe(() => window.FindAll(TreeScope.Subtree, System.Windows.Automation.Condition.TrueCondition).Cast<AutomationElement>().Select(one => new Part(one, one.Cached.Name.Replace('\u00a0', ' '), one.Cached.ControlType, one.Cached.IsEnabled, one.Cached.IsOffscreen)).ToArray(), []))];
    }

    private static AutomationElement Wait(Func<Part, bool> fits, string what)
    {
        AutomationElement? found = null;
        var watch = Stopwatch.StartNew();
        Until(() =>
        {
            var there = Parts().Where(part => part.IsOn && fits(part)).ToArray();
            // What a person would have to scroll to counts only when nothing else has this name.
            return (found = there.FirstOrDefault(part => !part.IsHidden)?.Element ?? (watch.Elapsed.TotalSeconds > 3 ? there.FirstOrDefault()?.Element : null)) is not null;
        }, () => $"There is no {what}. The windows say: {Text()}");
        return found!;
    }

    private static object? Way(AutomationElement element, AutomationPattern pattern) => Safe(() => element.TryGetCurrentPattern(pattern, out object way) ? way : null, null);

    /// <summary>Press a button, a line, a menu entry or a page by its name.</summary>
    public void Press(string name)
    {
        // Windows takes the first underline out of the name of a button: "Repair · id_ed25519" is read as "Repair · ided25519".
        string heard = name.Replace("_", "", StringComparison.Ordinal);
        bool Fits(string its, string wanted) => its == wanted || its.StartsWith(wanted + " · ", StringComparison.Ordinal);
        var part = Wait(one => (Fits(one.Name, name) || one.Type == ControlType.Button && Fits(one.Name, heard)) && (one.Type == ControlType.Button || one.Type == ControlType.Hyperlink || one.Type == ControlType.MenuItem || one.Type == ControlType.TabItem || one.Type == ControlType.SplitButton), $"button “{name}” that can be pressed");
        if (Way(part, InvokePattern.Pattern) is InvokePattern press) press.Invoke();
        else if (Way(part, SelectionItemPattern.Pattern) is SelectionItemPattern select) select.Select();
        else if (Way(part, ExpandCollapsePattern.Pattern) is ExpandCollapsePattern open) open.Expand();
        else throw new InvalidOperationException($"Nobody can press “{name}”.");
        say("pressed: " + name);
        Thread.Sleep(200);
    }

    /// <summary>Press with the real pointer, where a person would.</summary>
    public void Click(string name)
    {
        ToFront();
        var at = Wait(one => one.Name == name, $"place “{name}”").Current.BoundingRectangle;
        SetCursorPos((int)(at.X + at.Width / 2), (int)(at.Y + at.Height / 2));
        Thread.Sleep(200);
        mouse_event(2, 0, 0, 0, 0);
        mouse_event(4, 0, 0, 0, 0);
        say("clicked: " + name);
        Thread.Sleep(400);
    }

    /// <summary>Where the window of the program lies.</summary>
    public static Rect Place => Safe(() => MainOne()!.Current.BoundingRectangle, Rect.Empty);

    /// <summary>Press a button of a question. The page behind it can have one with the same name.</summary>
    public void PressInQuestion(string name)
    {
        // Both windows have the name of the program. Only the main one has the settings.
        PropertyCondition Named(string its) => new(AutomationElement.NameProperty, its);
        var question = Windows().First(window => window.FindFirst(TreeScope.Descendants, Named(name)) is not null && window.FindFirst(TreeScope.Descendants, Named("Settings")) is null);
        ((InvokePattern)question.FindFirst(TreeScope.Descendants, new AndCondition(new PropertyCondition(AutomationElement.NameProperty, name), new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button))).GetCurrentPattern(InvokePattern.Pattern)).Invoke();
        say("pressed in the question: " + name);
        Thread.Sleep(200);
    }

    public void Type(string field, string words)
    {
        var box = Wait(one => one.Name == field && one.Type == ControlType.Edit, $"field “{field}”");
        ((ValuePattern)box.GetCurrentPattern(ValuePattern.Pattern)).SetValue(words);
        say("typed into: " + field);
        Thread.Sleep(100);
    }

    public void Tick(string name, bool isOn)
    {
        var toggle = (TogglePattern)Wait(one => one.Name == name && (one.Type == ControlType.CheckBox || one.Type == ControlType.Button) && Way(one.Element, TogglePattern.Pattern) is not null, $"box “{name}”").GetCurrentPattern(TogglePattern.Pattern);
        if (toggle.Current.ToggleState == ToggleState.On != isOn) toggle.Toggle();
        say($"{(isOn ? "ticked" : "unticked")}: {name}");
        Thread.Sleep(150);
    }

    public void Pick(string name)
    {
        ((SelectionItemPattern)Wait(one => one.Name == name && one.Type == ControlType.RadioButton, $"choice “{name}”").GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
        say("picked: " + name);
        Thread.Sleep(150);
    }

    /// <summary>Open a list and leave it open. A command can stand below its lines.</summary>
    public void Open(string list)
    {
        ToFront();
        ((ExpandCollapsePattern)List(list).GetCurrentPattern(ExpandCollapsePattern.Pattern)).Expand();
        say("opened: " + list);
        Thread.Sleep(200);
    }

    /// <summary>
    /// Open a list, go to one line of it with the arrow keys and take it with Enter, as somebody does with the keyboard. A line that only gets the focus isn't enough: a list of Windows then takes
    /// the line that was chosen before. The test goes on only when the list shows the new choice.
    /// </summary>
    public void Choose(string list, string item)
    {
        Open(list);
        var line = Wait(one => one.Name == item && one.Type == ControlType.ListItem, $"line “{item}” in the list “{list}”");
        bool isThere() => Safe(() => line.Current.HasKeyboardFocus, false);
        Key(0x24);
        Thread.Sleep(100);
        for (int i = 0; i < 60 && !isThere(); i++)
        {
            Key(0x28);
            Thread.Sleep(60);
        }
        if (!isThere()) throw new InvalidOperationException($"The arrow keys don't lead to “{item}” in the list “{list}”.");
        Key(0x0D);
        say("chose: " + item);
        // A new language gives the list itself another name.
        Until(() => Lists(list).All(one => Shown(one) == item), () => $"The list “{list}” doesn't take “{item}”. It shows “{string.Join("”, “", Lists(list).Select(Shown))}”.");
        Thread.Sleep(200);
    }

    private static AutomationElement List(string name) => Wait(one => one.Name == name && one.Type == ControlType.ComboBox, $"list “{name}”");
    private static AutomationElement[] Lists(string name) => [.. Parts().Where(one => one.Name == name && one.Type == ControlType.ComboBox).Select(one => one.Element)];
    /// <summary>A list of Windows says its chosen line, and one of the library its value.</summary>
    private static string Shown(AutomationElement list) => Safe(() => Way(list, SelectionPattern.Pattern) is SelectionPattern lines ? lines.Current.GetSelection().Single().Current.Name : ((ValuePattern)list.GetCurrentPattern(ValuePattern.Pattern)).Current.Value, "").Replace('\u00a0', ' ');

    /// <summary>What a list shows as chosen.</summary>
    public static string Chosen(string list) => Shown(List(list));

    public static bool IsTicked(string name) => ((TogglePattern)Wait(one => one.Name == name && Way(one.Element, TogglePattern.Pattern) is not null, $"box “{name}”").GetCurrentPattern(TogglePattern.Pattern)).Current.ToggleState == ToggleState.On;

    /// <summary>The dialog of Windows for a file.</summary>
    public void File(string path)
    {
        Type("File name:", path);
        Press("Open");
    }

    /// <summary>All words that can be read in the windows now.</summary>
    public static string Text() => string.Join(" | ", Parts().Where(part => !part.IsHidden && part.Name.Length > 0).Select(part => part.Name).Distinct());
    /// <summary>The same with what lies outside of the part in view.</summary>
    public static string[] Names() => [.. Parts().Select(part => part.Name).Where(name => name.Length > 0)];

    /// <summary>Wait until one of these can be read.</summary>
    public void Reads(params string[] words) => Until(() => words.Any(Says), () => $"Nobody says “{string.Join("” or “", words)}”. The windows say: {Text()}");
    public static bool Says(string words) => Names().Any(name => name.Contains(words, StringComparison.Ordinal));

    /// <summary>Close the open panel.</summary>
    public void Escape()
    {
        ToFront();
        Key(0x1B);
        say("pressed: Escape");
        Thread.Sleep(300);
    }

    public static void ToFront()
    {
        if (MainOne() is not { } window) return;
        nint own = Safe(() => window.Current.NativeWindowHandle, 0);
        // Alt opens the menu of Windows in a window that has the keyboard already, and the next key would go there.
        if (GetForegroundWindow() == own) return;
        // Windows gives the front only to a program that got a key press just now.
        Key(0x12);
        SetForegroundWindow(own);
        Thread.Sleep(300);
    }

    private static void Key(byte key)
    {
        keybd_event(key, 0, 0, 0);
        keybd_event(key, 0, 2, 0);
    }

    /// <summary>What the screen shows, for whoever reads the results.</summary>
    public void Picture(string name)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(Shot()));
        using var file = System.IO.File.Create(Path.Combine(pictures, $"{++number:00}-{name}.png"));
        encoder.Save(file);
    }

    private static BitmapSource Shot()
    {
        int width = GetSystemMetrics(0), height = GetSystemMetrics(1);
        nint screen = GetDC(0), copy = CreateCompatibleDC(screen), bitmap = CreateCompatibleBitmap(screen, width, height), old = SelectObject(copy, bitmap);
        try
        {
            BitBlt(copy, 0, 0, width, height, screen, 0, 0, 0x00CC0020);
            return Imaging.CreateBitmapSourceFromHBitmap(bitmap, 0, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        }
        finally
        {
            SelectObject(copy, old);
            DeleteObject(bitmap);
            DeleteDC(copy);
            ReleaseDC(0, screen);
        }
    }

    /// <summary>End it hard, as the Task Manager does.</summary>
    public static void Kill()
    {
        foreach (var one in Running)
        {
            one.Kill();
            one.WaitForExit(5000);
        }
    }

    public void Dispose() => Kill();

    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern void mouse_event(int how, int x, int y, int data, nint more);
    [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, int how, nint more);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int which);
    [DllImport("user32.dll")] private static extern nint GetDC(nint window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint window, nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleBitmap(nint dc, int width, int height);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint what);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint what);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(nint to, int x, int y, int width, int height, nint from, int fromX, int fromY, int how);
}
