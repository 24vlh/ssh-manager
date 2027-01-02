using System.Collections.Immutable;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using Jsy.Desktop;
using Jsy.Desktop.Testing;
using static Jsy.Desktop.Testing.Checks;

namespace SshManager.Window.Tests;

/// <summary>The page with the key files outside the vault, and the logins of a Linux: its screens and its jobs.</summary>
internal static class FileScreens
{
    private const string Stick = Invented.StickFolder + @"\router.ppk", Colleague = Invented.StickFolder + @"\leo.pub";
    private static readonly FilePlace Ubuntu = new("Ubuntu"), Root = new("Ubuntu", "root");

    private static MainWindow Of(Screen screen) => (MainWindow)screen.Window;
    private static Invented Desk(MainWindow window) => Reached.Behind(window.Desk);

    /// <summary>The page with the files of one place.</summary>
    private static void To(Screen screen, FilePlace place, Desk? desk = null)
    {
        if (desk is not null) Desk(Of(screen)).Show(desk);
        Of(screen).ShowFiles();
        screen.Wait(200);
        if (place != FilePlace.ThisPc) _ = Of(screen).Files.Look(place);
        screen.Wait(200);
    }

    private static void ToOpenKeys(Screen screen)
    {
        Desk(Of(screen)).HasOpenKeys();
        To(screen, Ubuntu);
    }

    private static FileNow File(MainWindow window, string name) => window.Files.Files.First(file => file.Name == name);
    private static void Details(Screen screen, string name) => Of(screen).Open(FilePanels.Details(Of(screen), File(Of(screen), name)));

    /// <summary>Every screen by its name in the review, in the order in which a person meets them.</summary>
    public static IEnumerable<(string Name, Action<Screen> Open)> All() =>
    [
        ("KeyOriginals", screen =>
        {
            screen.Page(T("Keys"));
            Of(screen).Open(KeyPanels.Details(Of(screen), Several(Of(screen))));
            screen.Wait(200);
            screen.To(T("Its original files"));
        }),
        ("KeyOriginalBack", screen => { screen.Page(T("Keys")); var key = Several(Of(screen)); Of(screen).Open(KeyPanels.Details(Of(screen), key)); Of(screen).Open(KeyPanels.GetFile(Of(screen), key, key.Files[2])); }),
        ("KeyVaultMenu", screen => { screen.Page(T("Keys")); screen.Wait(200); screen.Press(T("More for {0}", "Work")); screen.Wait(300); }),
        ("KeyToVault", screen => { screen.Page(T("Keys")); Of(screen).Open(KeyPanels.ToVault(Of(screen), Of(screen).Desk.Now.Keys.First(key => key.Name == "Work"))); }),
        ("ServerRule", screen => { Desk(Of(screen)).Show(Invented.OwnRule); Of(screen).Open(ServerPanels.Details(Of(screen), Of(screen).Desk.Now.Places.First(place => place.Name == "backup"))); }),
        ("KeyRules", screen => { Desk(Of(screen)).Show(Invented.OwnRule); screen.Page(T("Keys")); Of(screen).Open(KeyPanels.Details(Of(screen), Of(screen).Desk.Now.Keys.First(key => key.Name == "Home"))); }),
        ("KeysFolder", screen => { screen.Page(T("Keys")); screen.Wait(200); }),
        ("KeysFolderFound", screen => { screen.Page(T("Keys")); Of(screen).Open(KeyPanels.TakeIn(Of(screen), Invented.Dropped, folder: @"D:\Old PC\keys")); }),
        ("ServerNameMenu", screen => { screen.Press(T("More for {0}", "web-1")); screen.Wait(300); }),
        ("ServerName", screen => { Desk(Of(screen)).Names["Ubuntu"] = NameState.Missing; Of(screen).Open(ServerPanels.Name(Of(screen), Of(screen).Desk.Now.Places.First(place => place.Name == "web-1"))); screen.Wait(200); }),
        ("FilesNoVault", screen => To(screen, FilePlace.ThisPc, Invented.NoVault)),
        ("FilesLocked", screen => To(screen, FilePlace.ThisPc, Invented.Locked)),
        ("Files", screen => To(screen, FilePlace.ThisPc)),
        ("FilesLinux", screen => ToOpenKeys(screen)),
        ("LinuxKeyMenu", screen => { ToOpenKeys(screen); screen.Press(T("More for {0}", "id_ed25519")); screen.Wait(300); }),
        ("LinuxPlaceMenu", screen => { ToOpenKeys(screen); screen.Press(T("More for this place")); screen.Wait(300); }),
        ("LinuxKeyOpen", screen => { ToOpenKeys(screen); Of(screen).Open(LinuxPanels.Open(Of(screen), File(Of(screen), "work"))); }),
        ("LinuxKeyKeep", screen => { ToOpenKeys(screen); Of(screen).Open(LinuxPanels.Keep(File(Of(screen), "work"))); }),
        ("FilesNone", screen => To(screen, Root)),
        ("FilesNoKey", screen => { To(screen, FilePlace.ThisPc); _ = Of(screen).Files.Show([@"F:\keys\notes.txt"]); screen.Wait(300); }),
        ("FilesFailed", screen => { Desk(Of(screen)).Refuses = Sentences.Of(new Problem(Reason.NotReady, "Ubuntu")).Message; To(screen, Ubuntu); }),
        ("FileLeftOut", screen => { To(screen, FilePlace.ThisPc); screen.Press(T("See why")); }),
        ("FileMenu", screen => { To(screen, FilePlace.ThisPc); screen.Press(T("More for {0}", "work_key")); screen.Wait(300); }),
        ("PlaceMenu", screen => { To(screen, FilePlace.ThisPc); screen.Press(T("More for this place")); screen.Wait(300); }),
        ("File", screen => { To(screen, FilePlace.ThisPc); Details(screen, "work_key"); }),
        ("FileInVault", screen => { To(screen, FilePlace.ThisPc); Details(screen, "id_ed25519"); }),
        ("FileTrouble", screen => { To(screen, Ubuntu); Details(screen, "deploy"); }),
        ("FileUnknown", screen => { To(screen, FilePlace.ThisPc); Details(screen, "printer.pem"); }),
        ("FilePublic", screen => { To(screen, FilePlace.ThisPc); _ = Of(screen).Files.Show([Colleague]); screen.Wait(300); }),
        ("FileCheck", screen => { To(screen, FilePlace.ThisPc); _ = FilePanels.Check(Of(screen), File(Of(screen), "work_key")); screen.Wait(200); }),
        ("FileChecked", screen => { To(screen, Ubuntu); _ = FilePanels.Check(Of(screen), File(Of(screen), "deploy")); screen.Wait(300); }),
        ("FileCompare", screen => { To(screen, FilePlace.ThisPc); Compare(screen, "id_ed25519", "Home"); }),
        ("FileCompareTwo", screen => { To(screen, FilePlace.ThisPc); Compare(screen, "work_key", "Home"); }),
        ("FileTakeIn", screen => { To(screen, FilePlace.ThisPc); _ = FilePanels.TakeIn(Of(screen), File(Of(screen), "work_key")); screen.Wait(200); }),
        ("FileMake", screen => { To(screen, FilePlace.ThisPc); screen.Press(T("Make a key…")); }),
        ("FileMakeForm", screen => { To(screen, FilePlace.ThisPc); screen.Press(T("Make a key…")); screen.Wait(200); Parts<Summary>(screen.Window).Where(part => part.IsVisible).Last().IsOpen = true; screen.Wait(100); Parts<System.Windows.Controls.RadioButton>(screen.Window).Last(pick => pick.IsVisible).BringIntoView(); }),
        ("FileRepair", screen => { To(screen, FilePlace.ThisPc); Of(screen).Open(FilePanels.BeforeRepair(File(Of(screen), "id_rsa"))); }),
        ("FileMakeNoVault", screen => { To(screen, FilePlace.ThisPc, Invented.NoVault); screen.Press(T("Make a key…")); }),
        ("FilePut", screen => { To(screen, Ubuntu); Of(screen).Open(FilePanels.Put(Of(screen), Of(screen).Desk.Now.Keys.First(key => key.Name == "Home"), Ubuntu)); }),
        ("FileNoRights", screen => { ToNoRights(screen); }),
        ("FileAccess", screen => ToAccess(screen, Access.Opens)),
        ("FileAccessNo", screen => ToAccess(screen, Access.Refused)),
        ("FileDelete", screen => { To(screen, FilePlace.ThisPc); _ = FilePanels.Delete(Of(screen), File(Of(screen), "id_ed25519")); screen.Wait(300); }),
        ("FileOnlyOne", screen => { To(screen, FilePlace.ThisPc); _ = FilePanels.Delete(Of(screen), File(Of(screen), "work_key")); screen.Wait(300); }),
        ("FileDeleteNoVault", screen => { To(screen, FilePlace.ThisPc, Invented.NoVault); _ = FilePanels.Delete(Of(screen), File(Of(screen), "work_key")); screen.Wait(300); }),
        ("LinuxLogin", screen => { screen.Press(T("Settings")); screen.Wait(300); Of(screen).Open(LinuxPanels.Another(Of(screen))); }),
        ("LinuxWay", screen => { screen.Press(T("Settings")); screen.Wait(300); Of(screen).Open(LinuxPanels.Way(Of(screen), new("root@Ubuntu", false))); }),
        ("LinuxWayOnce", screen => { screen.Press(T("Settings")); screen.Wait(300); Of(screen).Open(LinuxPanels.Way(Of(screen), new("Ubuntu", true) { Way = LinuxWay.UntilItStops, Files = 3 })); }),
        ("LinuxWays", screen => { Desk(Of(screen)).Show(Ways); screen.Press(T("Settings")); screen.Wait(300); screen.To(T("Where your keys work")); })
    ];

    /// <summary>A Linux whose key files ssh opens itself, and a second login of it.</summary>
    /// <summary>A key that came in from three files. The one for PuTTY has a passphrase that the vault keeps.</summary>
    internal static KeyNow Several(MainWindow window) => window.Desk.Now.Keys.First(key => key.Name == "Work") with
    {
        Files = [new("work_key", 419, KeyFormat.OpenSsh) { Id = "a", Folder = @"F:\keys" }, new("id_ed25519_client", 464, KeyFormat.OpenSsh) { Id = "b", Folder = @"D:\Old PC\keys", Protection = Protection.Asked }, new("client.ppk", 412, KeyFormat.Putty) { Id = "c", Folder = @"E:\Backup 2024", Protection = Protection.Kept }]
    };

    private static Desk Ways => Invented.Usual with { Pc = Invented.Usual.Pc with { Linux = [new("Ubuntu", true), new("root@Ubuntu", true) { Way = LinuxWay.EachTime, Files = 1 }, new("shop@Ubuntu", true) { Way = LinuxWay.UntilItStops, Files = 2 }] } };

    private static void Compare(Screen screen, string name, string with)
    {
        var file = File(Of(screen), name);
        Of(screen).Open(FilePanels.Compare(Of(screen), new(file.Name, file.Kind, file.Fingerprint, file.Comment), null));
        screen.Wait(100);
        Choose(screen, Parts<Picker<int>>(screen.Window).First(pick => pick.IsVisible), with);
        screen.Wait(200);
    }

    /// <summary>Choose as a person does: open the list and press the line. What the program chooses itself is silent.</summary>
    internal static void Choose<T>(Screen screen, Picker<T> pick, string words) where T : notnull
    {
        ((IExpandCollapseProvider)UIElementAutomationPeer.CreatePeerForElement(pick).GetPattern(PatternInterface.ExpandCollapse)).Expand();
        screen.Wait(100);
        var row = PresentationSource.CurrentSources.Cast<PresentationSource>().Select(source => source.RootVisual).OfType<DependencyObject>().ToArray().SelectMany(Parts<System.Windows.Controls.ListBoxItem>).First(row => row.IsVisible && System.Windows.Automation.AutomationProperties.GetName(row) == words);
        // An option counts when the button of the pointer is let go on it.
        row.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.PreviewMouseUpEvent });
        screen.Wait(100);
        Equal(words, pick.Chosen?.Title, "The list has not taken what was pressed");
    }

    private static void ToNoRights(Screen screen)
    {
        To(screen, new(Folder: Invented.StickFolder));
        Desk(Of(screen)).HasNoRights = true;
        Of(screen).Open(FilePanels.Make(Of(screen), new(Folder: Invented.StickFolder)));
        screen.Wait(100);
        Fill(screen.Window, T("No passphrase"), true);
        Fill(screen.Window, T("Put it into the vault too"), false);
        screen.Press(T("Make the key"));
        screen.Wait(300);
    }

    private static void ToAccess(Screen screen, Access answer)
    {
        To(screen, Ubuntu);
        Desk(Of(screen)).NextAccess = answer;
        Of(screen).Open(FilePanels.Access(Of(screen), Ubuntu, "home-server"));
        screen.Wait(100);
        screen.Press(T("Test it"));
        screen.Wait(300);
    }

    private static void Fill(System.Windows.Window window, string words, bool isOn) => Parts<System.Windows.Controls.CheckBox>(window).First(box => box.IsVisible && System.Windows.Automation.AutomationProperties.GetName(box) is { } name && name.StartsWith(words, StringComparison.Ordinal) || Parts<System.Windows.Controls.TextBlock>(box).Any(text => text.Text == words)).IsChecked = isOn;

    // ---- Jobs

    private static SidePanel? Panel(TestWindow window) => ((MainWindow)window.Window).Panel;
    private static SecretField Secret(TestWindow window, int at = 0) => Parts<SecretField>(window.Window).Where(field => field.IsVisible).ElementAt(at);
    private static void Type(SecretField field, string words) { foreach (var box in Parts<System.Windows.Controls.PasswordBox>(field)) box.Password = words; }
    private static bool Says(TestWindow window, string title) => Parts<Notice>(window.Window).Any(notice => notice.IsVisible && notice.Title == title);
    private static void Said(TestWindow window, string title) => window.Until(() => Says(window, title), $"Nobody said: {title}");
    private static bool Shows(TestWindow window, string words) => Parts<System.Windows.Controls.TextBlock>(window.Window).Any(text => text.IsVisible && text.Text == words);
    private static void Here(TestWindow window, string file) => window.Until(() => ((MainWindow)window.Window).Files.Files.Any(one => one.Name == file), $"{file} is not in the list.");

    public static (string, Action)[] Jobs(Func<Desk, TimeSpan, MainWindow> make)
    {
        TestWindow Start(Desk desk) => new(make(desk, default));
        (MainWindow Main, Invented Desk) Both(TestWindow window) => ((MainWindow)window.Window, Reached.Behind(((MainWindow)window.Window).Desk));
        return
        [
            ("Key files can be looked at before there is a vault, and the way back is there", () =>
            {
                using var window = Start(Invented.NoVault);
                var (main, desk) = Both(window);
                window.Invoke("Look at key files on this PC");
                Here(window, "work_key");
                Check(main.Front is null, "The first page still stands before the files.");
                Equal(1, main.Pages.Count(page => !page.IsHidden), "A page that needs a vault can be opened");
                main.Open(FilePanels.Details(main, File(main, "work_key")));
                window.Render();
                Check(!Parts<PanelLine>(window.Window).Any(line => line.IsVisible && line.Title == "Not in your vault"), "Without a vault the panel speaks about one.");
                main.ClosePanel();
                window.Invoke("Back to the start");
                window.Until(() => main.Front is not null, "The first page did not come back.");
                Equal(4, main.Pages.Count(page => !page.IsHidden), "A page stays away");
                Equal(0, desk.Done.Count, "Looking has changed something");
            }),
            ("While the vault is locked nothing says what is in it", () =>
            {
                using var window = Start(Invented.Usual);
                var (main, desk) = Both(window);
                main.ShowFiles();
                Here(window, "id_ed25519");
                window.Until(() => Shows(window, "In your vault"), "The page doesn't say that the vault has the key.");
                desk.Lock();
                window.Invoke("Look at key files on this PC");
                Here(window, "id_ed25519");
                window.Render();
                Check(!Shows(window, "In your vault"), "The locked vault still says which key it has.");
                main.Open(FilePanels.Details(main, File(main, "id_ed25519")));
                window.Render();
                Check(!Parts<PanelLine>(window.Window).Any(line => line.IsVisible && line.Title.StartsWith("In your vault", StringComparison.Ordinal)), "The panel says which key the locked vault has.");
                window.Invoke("Open the vault");
                window.Until(() => main.Front is not null, "The way to the vault is missing.");
            }),
            ("A file that was dropped is shown and nothing of it is kept", () =>
            {
                using var window = Start(Invented.Locked);
                var (main, desk) = Both(window);
                main.ShowFiles();
                _ = main.Files.Show([Stick]);
                window.Until(() => Panel(window)?.Title == "router.ppk", "The file did not open.");
                Equal(0, desk.Done.Count, "Opening has changed something");
            }),
            ("The public half in a file goes to the clipboard as the line that a server wants", () =>
            {
                using var window = Start(Invented.Locked);
                var (main, desk) = Both(window);
                main.ShowFiles();
                _ = main.Files.Show([Colleague]);
                window.Until(() => Panel(window)?.Title == "leo.pub", "The file did not open.");
                Clipboard.Clear();
                window.Invoke("Copy it");
                window.Until(() => Clipboard.ContainsText(), "Nothing was copied.");
                Equal(desk.PublicLine(File(main, "leo.pub")), Clipboard.GetText(), "Something else was copied");
                Equal(0, desk.Done.Count, "Copying has changed something");
            }),
            ("A key is checked with its passphrase, and a wrong one says so", () =>
            {
                using var window = Start(Invented.Usual);
                var (main, _) = Both(window);
                main.ShowFiles();
                Here(window, "work_key");
                _ = FilePanels.Check(main, File(main, "work_key"));
                window.Render();
                Type(Secret(window), "wrong one");
                window.Invoke("Check it");
                window.Until(() => Secret(window).Error.Length > 0, "Nobody said that the passphrase is wrong.");
                Check(!File(main, "work_key").IsProven, "A wrong passphrase has proved the key.");
                Type(Secret(window), Invented.Passphrase);
                window.Invoke("Check it");
                window.Until(() => Panel(window)?.Title == "work_key" && Parts<StateLabel>(Panel(window)!).Any(label => label.IsVisible), "The key was not proved.");
                Check(File(main, "work_key").IsProven, "The page forgot what was proved.");
            }),
            ("A new key file wants a passphrase, and for PuTTY it is one file", () =>
            {
                using var window = Start(Invented.Usual);
                var (main, desk) = Both(window);
                main.Open(FilePanels.Make(main, FilePlace.ThisPc));
                window.Render();
                TextBox Box(string label) => Parts<TextBox>(Panel(window)!).First(box => AutomationProperties.GetName(box) == label);
                Box("Name in the vault").Text = "Studio";
                window.Invoke("Make the key");
                window.Steps.Wait(100);
                Equal(0, desk.Done.Count, "A key was made without the passphrase that the form asks for");
                foreach (var part in Parts<Summary>(Panel(window)!)) part.IsOpen = true;
                window.Render();
                RadioButton Pick(string words) => Parts<RadioButton>(Panel(window)!).First(one => AutomationProperties.GetName(one).StartsWith(words, StringComparison.Ordinal));
                Pick("RSA").IsChecked = true;
                Pick("For PuTTY").IsChecked = true;
                var name = Box("File name");
                Equal("id_rsa.ppk", name.Text, "The name does not follow the form");
                Pick("For ssh").IsChecked = true;
                Equal("id_rsa", name.Text, "The name does not go back");
                Pick("For PuTTY").IsChecked = true;
                Parts<CheckBox>(Panel(window)!).First(box => AutomationProperties.GetName(box).StartsWith("No passphrase", StringComparison.Ordinal)).IsChecked = true;
                window.Invoke("Make the key");
                window.Until(() => desk.Done.Count == 1, "The key was not made.");
                Check(desk.Done[0].Contains("id_rsa.ppk Rsa for PuTTY and Studio", StringComparison.Ordinal), "Another key was made: " + desk.Done[0]);
            }),
            ("A key opens in a Linux for the chosen time, and closes again", () =>
            {
                using var window = Start(Invented.Usual);
                var (main, desk) = Both(window);
                desk.HasOpenKeys();
                main.ShowFiles();
                _ = main.Files.Look(Ubuntu);
                window.Until(() => main.Files.Files.Any(file => file.Name == "work"), "The keys of the Linux did not come.");
                KeyReady Now(string name) => File(main, name).Ready!;
                RadioButton Pick(string words) => Parts<RadioButton>(Panel(window)!).First(one => AutomationProperties.GetName(one).StartsWith(words, StringComparison.Ordinal));
                LinuxPanels.ToOpen(main, File(main, "work"));
                window.Render();
                if (Panel(window)?.Title != "Open work")
                {
                    // This Linux isn't connected yet, so the way comes first, with the one that opens keys.
                    Check(Pick("ssh asks once").IsChecked == true, "The way that opens keys isn't chosen.");
                    main.Open(LinuxPanels.Open(main, File(main, "work")));
                    window.Render();
                }
                Pick("1 hour").IsChecked = true;
                Type(Secret(window), "wrong one");
                window.Invoke("Open it");
                window.Until(() => Secret(window).Error.Length > 0, "Nobody said that the passphrase is wrong.");
                Check(!Now("work").IsOpen, "A wrong passphrase has opened the key.");
                Type(Secret(window), Invented.Passphrase);
                window.Invoke("Open it");
                window.Until(() => Now("work").IsOpen, "The key did not open.");
                Check(desk.Done.Contains("open work 60") && Now("work").Until is not null, "It opened for another time.");

                // What opens at every start needs no passphrase for another time.
                main.Open(LinuxPanels.Open(main, File(main, "id_ed25519")));
                window.Render();
                Check(!Parts<SecretField>(Panel(window)!).Any(field => field.IsVisible), "A kept passphrase is asked for.");
                Pick("15 minutes").IsChecked = true;
                window.Invoke("Save");
                window.Until(() => desk.Done.Contains("open id_ed25519 15"), "The time did not change.");
                window.Until(() => !Now("id_ed25519").AtStart, "It still opens at every start.");

                window.Invoke("More for this place");
                window.Render();
                window.Invoke("Close every key of this login");
                window.Until(() => !main.Files.Files.Any(file => file.Ready is { IsOpen: true }), "A key stayed open.");
            }),
            ("Two files with the same key are told from two different ones", () =>
            {
                using var window = Start(Invented.Usual);
                var (main, _) = Both(window);
                main.ShowFiles();
                Here(window, "work_key");
                window.Steps.Wait(50);
                Compare(window.Steps, "id_ed25519", "Home");
                Said(window, "It is the same key");
                main.ClosePanel();
                Compare(window.Steps, "work_key", "Home");
                Said(window, "These are two different keys");
                Check(!Says(window, "It is the same key"), "Both answers stand there.");
            }),
            ("A drive that protects nothing gets a key only after a yes", () =>
            {
                using var window = Start(Invented.Usual);
                var (main, desk) = Both(window);
                ToNoRights(window.Steps);
                window.Until(() => Panel(window) is ConfirmPanel, "Nobody warned.");
                Equal(0, desk.Done.Count, "The key was written before the answer");
                window.Invoke("Choose another place");
                window.Until(() => Panel(window) is { } panel and not ConfirmPanel, "The way back to the panel is missing.");
                Equal(0, desk.Done.Count, "The key was written after a no");
                window.Invoke("Make the key");
                window.Until(() => Panel(window) is ConfirmPanel, "The second time nobody warned.");
                window.Invoke("Write it there all the same");
                window.Until(() => desk.Done.Count == 1, "The key was not written after the yes.");
                window.Until(() => Panel(window) is null, "A panel stayed open.");
            }),
            ("A key of the vault goes into a file only with the password, and a bare drive is named there too", () =>
            {
                using var window = Start(Invented.Usual);
                var (main, desk) = Both(window);
                desk.HasNoRights = true;
                main.ShowKeys();
                main.Open(KeyPanels.GetFiles(main, desk.Now.Keys.First(key => key.Name == "Work")));
                window.Steps.Type("Folder", @"F:\keys");
                Type(Secret(window), "wrong");
                window.Invoke("Save the key there");
                window.Until(() => Secret(window).Error.Length > 0, "A wrong password was no obstacle.");
                Type(Secret(window), Invented.Password);
                window.Invoke("Save the key there");
                window.Until(() => Panel(window) is ConfirmPanel, "Nobody warned about the drive.");
                window.Invoke("Choose another place");
                window.Until(() => Panel(window) is { } panel and not ConfirmPanel, "The way back to the panel is missing.");
                Check(!Says(window, "Work lies in the folder"), "After a no the key counts as written.");
            }),
            ("A key goes into a login of a Linux, and the page shows it there", () =>
            {
                using var window = Start(Invented.Usual);
                var (main, desk) = Both(window);
                main.Open(FilePanels.Put(main, desk.Now.Keys.First(key => key.Name == "Work"), Root));
                window.Render();
                window.Steps.Type("File name", "../work");
                Type(Secret(window), Invented.Password);
                window.Invoke("Put it there");
                window.Render();
                Equal(0, desk.Done.Count, "A name that leaves the folder was taken");
                window.Steps.Type("File name", "work");
                Type(Secret(window), Invented.Password);
                window.Invoke("Put it there");
                window.Until(() => desk.Done is ["put Work into root@Ubuntu/work"], "The key went nowhere, or elsewhere.");
                window.Until(() => main.Files.Place == Root && main.Files.Files.Any(file => file.Name == "work"), "The page doesn't show where the key lies.");
            }),
            ("The only key file asks to be taken in first, and then only the file goes", () =>
            {
                using var window = Start(Invented.Usual);
                var (main, desk) = Both(window);
                main.ShowFiles();
                Here(window, "work_key");
                _ = FilePanels.Delete(main, File(main, "work_key"));
                window.Until(() => Panel(window)?.Title == "Only this file has the key", "Nobody said that this is the only one.");
                Check(Parts<PanelLine>(Panel(window)!).Any(line => line.Title.Contains("client-web", StringComparison.Ordinal)), "Nobody said which servers use it.");
                window.Invoke("Take it in first…");
                window.Until(() => Parts<SecretField>(window.Window).Any(field => field.IsVisible), "There is no way into the vault.");
                Type(Secret(window), Invented.Passphrase);
                window.Invoke("Take it in");
                window.Until(() => Panel(window) is ConfirmPanel, "After taking it in nobody asked about the file.");
                Equal("take in work_key", string.Join(", ", desk.Done), "The file went without the question");
                window.Invoke("Delete the key file");
                window.Until(() => desk.Done is ["take in work_key", "delete work_key"], "The file did not go.");
                Check(desk.Now.Keys.Any(key => key.Comment == "mira@client.example" || key.Name == "mira@client.example"), "The vault doesn't have the key.");
            }),
            ("The last copy of a key goes only after its name was typed, and a no keeps it", () =>
            {
                using var window = Start(Invented.NoVault);
                var (main, desk) = Both(window);
                main.ShowFiles();
                Here(window, "work_key");
                _ = FilePanels.Delete(main, File(main, "work_key"));
                window.Until(() => Panel(window) is ConfirmPanel, "Nobody asked.");
                window.Render();
                var go = Parts<System.Windows.Controls.Button>(window.Window).First(button => button.IsVisible && button.Content as string == "Delete the key file");
                Check(!go.IsEnabled, "It can be deleted without its name.");
                window.Press(Key.Escape);
                window.Until(() => Panel(window) is not ConfirmPanel, "The question stayed.");
                Equal(0, desk.Done.Count, "After a no the file went");
                _ = FilePanels.Delete(main, File(main, "work_key"));
                window.Until(() => Panel(window) is ConfirmPanel, "Nobody asked the second time.");
                Parts<System.Windows.Controls.TextBox>(Panel(window)!).First(box => box.IsVisible).Text = "work_key";
                window.Render();
                window.Invoke("Delete the key file");
                window.Until(() => desk.Done is ["delete work_key"], "The file did not go.");
            }),
            ("A key that ssh refuses is repaired once the window has said how", () =>
            {
                using var window = Start(Invented.Usual);
                var (main, desk) = Both(window);
                main.ShowFiles();
                _ = main.Files.Look(Ubuntu);
                Here(window, "deploy");
                window.Render();
                window.Invoke("Make it private… · deploy");
                Check(desk.Done.Count == 0 && Panel(window)?.Title == "Repair deploy?", "It was repaired before anybody knew how.");
                window.Invoke("Repair it");
                window.Until(() => desk.Done is ["repair deploy"], "Nothing was repaired.");
                Said(window, "deploy is repaired");
                Check(File(main, "deploy").Trouble.IsEmpty, "The page still shows the fault.");
            }),
            ("A test of a server says yes or no, and another address takes the answer away", () =>
            {
                using var window = Start(Invented.Usual);
                ToAccess(window.Steps, Access.Refused);
                Said(window, "You don't get in");
                window.Steps.Type("Server", "web-1");
                window.Render();
                Check(!Says(window, "You don't get in"), "The answer for one server stands beside another one.");
                Reached.Behind(((MainWindow)window.Window).Desk).NextAccess = Access.Opens;
                window.Invoke("Test it");
                Said(window, "You get in");
            }),
            ("Another login of a Linux gets its own way, and the switch of the usual one stays", () =>
            {
                using var window = Start(Invented.Usual);
                var (main, desk) = Both(window);
                main.ShowSettings();
                main.Open(LinuxPanels.Way(main, new("root@Ubuntu", false)));
                window.Render();
                window.Steps.Press("ssh asks each time");
                window.Invoke("Save");
                window.Until(() => desk.Now.Pc.Linux.Any(one => one is { Name: "root@Ubuntu", IsOn: true, Way: LinuxWay.EachTime }), "The way was not kept.");
                Check(desk.Now.Pc.Linux.Any(one => one is { Name: "Ubuntu", IsOn: true, Way: LinuxWay.App }), "The usual login changed too.");
                Said(window, "root in Ubuntu");
            }),
            ("The page asks a Linux for its logins and shows the key files of the one that was chosen", () =>
            {
                using var window = Start(Invented.Usual);
                var main = Both(window).Main;
                main.ShowFiles();
                _ = main.Files.Look(Ubuntu);
                window.Until(() => main.Files.Place == Ubuntu && main.Files.Files.Count > 0, "The page doesn't show the Linux.");
                window.Until(() => Parts<Picker<string>>(window.Window).Any(pick => pick.IsVisible), "The page has no field for the login.");
                var who = Parts<Picker<string>>(window.Window).First(pick => pick.IsVisible);
                Equal(1, who.Options.Count, "It knows logins before the list was opened");
                Choose(window.Steps, who, "root");
                window.Until(() => main.Files.Place == Root, "The page stays with the usual login.");
                Equal("mira, root, shop", string.Join(", ", who.Options.Select(login => login.Title)), "The list names other logins");
            }),
            ("A login that was never set up is chosen in the settings and gets its own way", () =>
            {
                using var window = Start(Invented.Usual);
                var (main, desk) = Both(window);
                main.ShowSettings();
                main.Open(LinuxPanels.Another(main));
                window.Render();
                window.Invoke("Take this one");
                window.Render();
                Check(Panel(window)?.Title == "A login of a Linux", "It went on without a login.");
                var pickers = Parts<Picker<string>>(Panel(window)!).ToArray();
                if (pickers[0].Chosen is null) { Check(!pickers[1].IsEnabled, "A login can be chosen before its Linux."); Choose(window.Steps, pickers[0], "Ubuntu"); }
                Choose(window.Steps, pickers[1], "shop");
                window.Invoke("Take this one");
                window.Until(() => Panel(window)?.Title == "shop in Ubuntu", "The next panel is about somebody else.");
                window.Steps.Press("ssh asks each time");
                window.Invoke("Save");
                window.Until(() => desk.Now.Pc.Linux.Any(one => one is { Name: "shop@Ubuntu", IsOn: true, Way: LinuxWay.EachTime }), "The way was not kept.");
                Check(desk.Now.Pc.Linux.All(one => one.Name != "shop" && one.Name != "root@Ubuntu"), "Another login changed.");
            }),
            ("Ctrl+Shift+L locks, and Ctrl+L alone does nothing", () =>
            {
                using var window = Start(Invented.Usual);
                var (main, desk) = Both(window);
                window.Press(Key.L, with: ModifierKeys.Control);
                window.Wait(TimeSpan.FromMilliseconds(300));
                Check(desk.Now.IsOpen, "The old keys still lock.");
                window.Press(Key.L, with: ModifierKeys.Control | ModifierKeys.Shift);
                window.Until(() => !desk.Now.IsOpen && main.Front is not null, "The vault is still open.");
            })
        ];
    }
}
