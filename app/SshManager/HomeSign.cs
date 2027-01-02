using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using Jsy.Desktop;

namespace SshManager.Window;

/// <summary>The sign and the name at the top left are a button that leads to the start. It lies over them, so they look as they always did, and only the keyboard draws a ring. JSY Desktop has no such button yet.</summary>
internal sealed class HomeSign : Button
{
    private readonly AppHeader header;
    private readonly Image mark;
    private readonly TextBlock name;

    private HomeSign(AppHeader header, Image mark, TextBlock name, Action press)
    {
        (this.header, this.mark, this.name) = (header, mark, name);
        Template = (ControlTemplate)XamlReader.Parse("<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Button'><Border Background='Transparent'/></ControlTemplate>");
        SetResourceReference(FocusVisualStyleProperty, "JsyKeyboardFocus");
        (HorizontalAlignment, VerticalAlignment, MinWidth, MinHeight) = (HorizontalAlignment.Left, VerticalAlignment.Top, 0, 0);
        // The first stop of the keyboard, as it is the first thing that a person reads.
        TabIndex = 0;
        string words = T("{0}, to the start", name.Text);
        AutomationProperties.SetName(this, words);
        ToolTip = T("To the start");
        Click += (_, _) => press();
    }

    public static void Put(AppHeader header, Action press)
    {
        var sign = new HomeSign(header, Parts<Image>(header).First(), Parts<TextBlock>(header).First(text => text.Text == header.Title), press);
        // Everything in the title bar moves the window unless the header knows it as something to press. It learns that from what it holds, and keeps it in mind afterwards.
        var open = header.Context;
        header.Context = sign;
        header.Context = open;
        // Again its own look, which the header changes for its buttons.
        sign.ClearValue(StyleProperty);
        sign.ClearValue(MinWidthProperty);
        sign.MinWidth = 0;
        var line = header.Child;
        header.Child = null;
        header.Child = new Grid { Children = { line, sign } };
        header.LayoutUpdated += sign.Follow;
    }

    /// <summary>The name can be cut and the header can get more room. The button lies where both are now.</summary>
    private void Follow(object? sender, EventArgs e)
    {
        if (!mark.IsVisible || header.Child is not Grid ground) return;
        Point from = mark.TranslatePoint(default, ground), to = name.TranslatePoint(new(name.ActualWidth, 0), ground);
        var place = new Thickness(from.X - 6, from.Y - 5, 0, 0);
        double wide = Math.Max(0, to.X - from.X + 14), high = mark.ActualHeight + 10;
        if (Margin == place && Width == wide && Height == high) return;
        (Margin, Width, Height) = (place, wide, high);
    }

    internal static IEnumerable<TKind> Parts<TKind>(DependencyObject from) where TKind : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(from); i++)
        {
            var child = VisualTreeHelper.GetChild(from, i);
            if (child is TKind its) yield return its;
            foreach (var inner in Parts<TKind>(child)) yield return inner;
        }
    }
}

/// <summary>What the person has typed and not saved. Words that the app wrote into a field itself are no loss.</summary>
internal sealed class TypedWords
{
    private readonly ConditionalWeakTable<TextBox, string> before = [];

    public TypedWords(UIElement window) => window.AddHandler(Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_, e) => { if (e.NewFocus is TextBox { IsReadOnly: false } box) before.TryAdd(box, box.Text); }), true);

    public bool In(DependencyObject place) => HomeSign.Parts<TextBox>(place).Any(box => before.TryGetValue(box, out string? was) && was != box.Text) || HomeSign.Parts<PasswordBox>(place).Any(IsFilled);

    /// <summary>A field for a password is always empty at first. Only its length is read.</summary>
    private static bool IsFilled(PasswordBox box)
    {
        using var typed = box.SecurePassword;
        return typed.Length > 0;
    }
}
