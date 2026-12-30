using Jsy.Desktop;

namespace SshManager.Window;

/// <summary>Choose one of the own keys, or make a new one on the spot.</summary>
internal static class KeyPicker
{
    /// <summary>For a server. A key that already opens servers comes first, one that signs commits last.</summary>
    public static Picker<string> ForServer(MainWindow window) => Of(window, window.Desk.Now.Usable.OrderBy(own => own.Signs).ThenByDescending(own => own.Opens.Length));

    public static Picker<string> Of(MainWindow window, IEnumerable<KeyNow> keys)
    {
        var picker = new Picker<string>(T("Choose or make a key"));
        KeyNow[] all = [.. keys];
        void Offer() => picker.Options = [.. all.Select(key => new Option<string>(key.Name, key.Name) { Glyph = "key", Detail = key.Opens.IsEmpty ? T("Opens nothing that we know") : T("Opens {0}", Say.Together(key.Opens)) })];
        Offer();
        // The new panel leads back to the one with this field, and the new key is chosen there.
        picker.Other = new Command(T("Make a new key…"), () =>
        {
            var from = window.Panel;
            window.Open(KeyPanels.New(window, from, made => { all = [.. all, made]; Offer(); picker.Choose(made.Name); }));
        }, "generateKey");
        return picker;
    }
}
