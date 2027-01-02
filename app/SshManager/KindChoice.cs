using System.Windows;
using System.Windows.Controls;
using Jsy.Desktop;

namespace SshManager.Window;

/// <summary>The kind of a new key: one that fits nearly always, and two others with their sizes.</summary>
internal sealed class KindChoice
{
    private readonly RadioButton usual = Choice.Pick("kind", "Ed25519", T("Short, strong and good for nearly every server")), rsa = Choice.Pick("kind", "RSA", T("For old devices that know nothing newer")), ecdsa = Choice.Pick("kind", "ECDSA", T("Where a rule asks for it"));
    private readonly Picker<int> rsaSize = Sizes(4096, 3072), ecdsaSize = Sizes(256, 384, 521);

    public KindChoice()
    {
        usual.IsChecked = true;
        Element = Choice.Group(T("Kind of the key"), usual, Choice.With(rsa, new Field(T("Si_ze of RSA"), rsaSize)), Choice.With(ecdsa, new Field(T("Siz_e of ECDSA"), ecdsaSize)));
        foreach (var one in new[] { usual, rsa, ecdsa }) one.Checked += (_, _) => Changed?.Invoke();
    }

    public event Action? Changed;
    public UIElement Element { get; }
    public KeyKind Kind => rsa.IsChecked == true ? (rsaSize.Chosen!.Value == 3072 ? KeyKind.Rsa3072 : KeyKind.Rsa)
        : ecdsa.IsChecked == true ? ecdsaSize.Chosen!.Value switch { 384 => KeyKind.Ecdsa384, 521 => KeyKind.Ecdsa521, _ => KeyKind.Ecdsa } : KeyKind.Usual;
    public string Words => WordsOf(Kind);
    public static string WordsOf(KeyKind kind) => kind switch { KeyKind.Rsa => "RSA 4096", KeyKind.Rsa3072 => "RSA 3072", KeyKind.Ecdsa => "ECDSA 256", KeyKind.Ecdsa384 => "ECDSA 384", KeyKind.Ecdsa521 => "ECDSA 521", _ => "Ed25519" };
    public void ChooseRsa() => rsa.IsChecked = true;

    /// <summary>The fields for a passphrase are there from the beginning. The switch takes them away.</summary>
    public static (UIElement Element, CheckBox None) Passphrase(SecretField passphrase, SecretField again, string without)
    {
        var fields = new Stack(passphrase, again);
        var none = Choice.Switch(T("No passphrase"), without);
        none.Checked += (_, _) => fields.Visibility = Visibility.Collapsed;
        none.Unchecked += (_, _) => fields.Visibility = Visibility.Visible;
        return (new Stack(fields, none), none);
    }

    private static Picker<int> Sizes(params int[] sizes)
    {
        var pick = new Picker<int>(T("Choose a size")) { Options = [.. sizes.Select(size => new Option<int>(size, T("{0} bits", size)))] };
        pick.Choose(sizes[0]);
        return pick;
    }
}
