using System.Windows;
using System.Windows.Controls;
using Jsy.Desktop;

namespace SshManager.Window;

/// <summary>Which key opens what, and what protects it.</summary>
internal sealed class KeysPage
{
    private readonly MainWindow window;
    private readonly RecordList<KeyNow> list = new(T("Keys"), key => key.Id, key => key.Name);
    private readonly SearchField search = new(T("Search keys"));
    private readonly ListPage page;
    private readonly Command make, folder;
    private readonly UIElement tools;

    public Command Add { get; }

    public UIElement Content => page;

    public KeysPage(MainWindow window)
    {
        this.window = window;
        list.AddColumn(T("Key"), _ => new RecordTitle("key"), (cell, key) => (cell.Title, cell.Detail) = (key.Name, key.Kind)).SortBy(key => key.Name).Width = 1.2;
        list.AddText(T("Opens"), Opens).Width = 1.3;
        list.AddColumn(T("Protection"), key => key.IsPublicOnly ? new RowState { Label = T("Only the public half"), Detail = T("It opens nothing"), State = State.Inactive } : key.IsLocked ? Locked(key) : (key.Protection, key.LiesAt.Length > 0) switch
        {
            (Protection.None, true) => new RowState { Label = T("Unprotected file here"), Detail = T("Every program can read it"), State = State.Caution },
            (_, true) => new RowState { Label = T("The vault and a passphrase"), Detail = T("Its file here is protected too"), State = State.Active },
            (Protection.None, _) => new RowState { Label = T("The vault"), Detail = T("No passphrase of its own"), State = State.Active },
            (Protection.Kept, _) => new RowState { Label = T("The vault and a passphrase"), Detail = T("The vault types it for you"), State = State.Active },
            _ => new RowState { Label = T("The vault and a passphrase"), Detail = T("You type it when you use it"), State = State.Active }
        }).Width = 1.4;
        list.AddText(T("Last used"), key => key.Used is { } at ? Lang.When(at) : T("Never")).HideBelow = 860;
        list.AddMenu(key => T("More for {0}", key.Name), key => Commands(window, key));
        list.Chosen += key => { window.Show(KeyPanels.Details(window, key)); };
        list.Activated += key => { window.Open(KeyPanels.Details(window, key)); };
        search.TextChanged += (_, _) => Fill();
        Add = new Command(T("Add key files…"), async () => { if (FileChoice.OpenFiles("keys", MainWindow.KeyFiles, T("Choose your key files")) is { Count: > 0 } files) await window.TakeIn(files); }, "importFile");
        folder = new Command(T("From a folder…"), async () => { if (FileChoice.OpenFolder("key files", T("Choose the folder with your key files")) is { } chosen) await window.TakeInFrom(chosen); }, "folder");
        make = new Command(T("New key"), () => { window.Open(KeyPanels.New(window)); }, "generateKey");
        page = new ListPage(list);
        tools = new Ends(search, new Cluster(Add.Button(), folder.Button(), make.Button(Look.Main)));
        page.Tools = new Stack(Say.NoDrop(window), tools);
    }

    /// <summary>The lock holds for the key in the vault. An open file of it on this PC goes past that, so the row says so.</summary>
    private static RowState Locked(KeyNow key) => key.LiesAt.Length > 0 && key.Protection == Protection.None
        ? new() { Label = T("Locked, but its file lies here"), Detail = T("Every program can read it"), State = State.Caution }
        : new() { Label = T("Key locked"), Detail = T("No program gets it"), State = State.Inactive };

    private static string Opens(KeyNow key) => (key.Opens.IsEmpty, key.Signs) switch
    {
        (true, true) => T("Signs your commits"),
        (true, false) => key.IsPublicOnly ? T("Nothing") : T("Nothing that we know"),
        (false, true) => T("{0}, and signs your commits", Say.Together(key.Opens)),
        _ => Say.Together(key.Opens)
    };

    public void Fill()
    {
        list.Empty = search.Text.Length > 0 ? new EmptyPage("search", T("No key fits these words")) : new EmptyPage("key", T("No key yet"), T("Take in the key files that you have, or make a new key. You can also drop files into this window."), make.Button(Look.Main), Add.Button());
        // An empty page has the same buttons in its middle.
        tools.Visibility = window.Desk.Now.Keys.IsEmpty ? Visibility.Collapsed : Visibility.Visible;
        list.SetItems(window.Desk.Now.Keys.Where(key => search.Finds([key.Name, key.Kind, Opens(key), key.Fingerprint, key.Comment, key.LiesAt, .. key.Files.Select(file => file.Format is { } its ? file.Name + " " + FilePanels.FormOf(its, file.Size) : file.Name)])));
        page.Foot = window.Desk.Now.Keys.IsEmpty ? "" : Count("{0} key", "{0} keys", window.Desk.Now.Keys.Length);
    }

    /// <summary>What can be done with a key, in its row and in its details.</summary>
    internal static IEnumerable<Command> Commands(MainWindow window, KeyNow key) =>
    [
        new Command(T("Copy the public key"), () => { Clipboard.SetText(window.Desk.PublicLine(key.Name)); }, "copy", "Ctrl+C"),
        new Command(T("Compare it…"), () => { window.Open(FilePanels.Compare(window, new(key.Name, key.Kind, key.Fingerprint, key.Comment), window.Panel)); }, "compare") { IsHidden = key.Fingerprint.Length == 0 },
        new Command(T("Check that it works"), () => KeyPanels.Check(window, key), "signature") { IsHidden = key.IsPublicOnly },
        key.IsLocked ? new Command(T("Unlock this key…"), () => { _ = Questions.Unlock(window.Desk, null, "", key.Name, key.Id).Ask(); }, "lock") { IsHidden = key.IsPublicOnly }
            : new Command(T("Lock this key"), () => window.Desk.LockKey(key.Id), "lock") { IsHidden = key.IsPublicOnly },
        .. GitUse.Commands(window, key),
        new Command(T("Get it as a file…"), () => { window.Open(KeyPanels.GetFiles(window, key)); }, "exportFile") { IsHidden = key.IsPublicOnly },
        new Command(T("Copy it to another vault…"), () => { window.Open(KeyPanels.ToVault(window, key)); }, "vault") { IsHidden = key.IsPublicOnly },
        new Command(T("Save it as a file…"), () => KeyPanels.SaveHalf(window, key), "exportFile") { IsHidden = !key.IsPublicOnly },
        new Command(T("Put it into an account…"), () => { window.Open(FilePanels.Put(window, key, FilePlace.ThisPc)); }, "terminal") { IsHidden = key.IsPublicOnly },
        .. key.Protection == Protection.Kept ? new[] { new Command(T("See its passphrase…"), () => { window.Open(KeyPanels.Passphrase(window, key)); }, "textField") } : [],
        .. key.LiesAt.Length > 0 ? new[] { new Command(T("Keep it only in the vault…"), () => KeyPanels.PutAway(window, key), "vault") } : [],
        null!,
        new Command(key.IsInBackup ? T("Remove") : T("Remove…"), () => KeyPanels.Remove(window, key), "delete", "Delete") { IsDanger = true }
    ];
}
