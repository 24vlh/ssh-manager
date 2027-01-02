using System.Windows.Controls;
using Jsy.Desktop;
using Jsy.Desktop.Testing;
using static Jsy.Desktop.Testing.Checks;

namespace SshManager.Window.Tests;

/// <summary>What a person does with one key: check it, get it as a file, keep a public half that opens nothing, and see that Git signs with it.</summary>
internal static class KeyScreens
{
    private static MainWindow Of(Screen screen) => (MainWindow)screen.Window;
    private static KeyNow KeyOf(MainWindow window, string name) => window.Desk.Now.Keys.First(key => key.Name == name);
    private static SidePanel? Panel(TestWindow window) => ((MainWindow)window.Window).Panel;
    private static void Write(TestWindow window, string label, string words) => Parts<TextBox>(Panel(window)!).First(box => box.IsVisible && System.Windows.Automation.AutomationProperties.GetName(box) == label).Text = words;
    private static void Secret(TestWindow window, string words) => Parts<PasswordBox>(Parts<SecretField>(Panel(window)!).First(field => field.IsVisible)).First().Password = words;
    private static bool Says(TestWindow window, string words) => Parts<TextBlock>(window.Window).Any(text => text.IsVisible && text.Text.Contains(words, StringComparison.Ordinal));

    /// <summary>A key whose passphrase only the person knows.</summary>
    private static void Lines(Screen screen, PcNow pc, string name)
    {
        Reached.Behind(Of(screen).Desk).Show(Invented.Usual with { Pc = pc });
        screen.Press(T("Settings"));
        screen.Wait(300);
        Parts<CheckBox>(screen.Window).First(box => System.Windows.Automation.AutomationProperties.GetName(box) == name).IsChecked = true;
        screen.Wait(500);
    }

    private static Desk Asked => Invented.WithHalf with { Keys = Invented.WithHalf.Keys.SetItem(1, Invented.WithHalf.Keys[1] with { Protection = Protection.Asked }) };

    public static IEnumerable<(string Name, Action<Screen> Open)> All() =>
    [
        ("KeyHalf", screen => { Reached.Behind(Of(screen).Desk).Show(Invented.WithHalf); screen.Page(T("Keys")); Of(screen).Open(KeyPanels.Details(Of(screen), KeyOf(Of(screen), "Studio PC"))); }),
        ("KeyCheck", screen => { Reached.Behind(Of(screen).Desk).Show(Asked); screen.Page(T("Keys")); _ = KeyPanels.Check(Of(screen), KeyOf(Of(screen), "Work")); screen.Wait(200); }),
        ("KeyChecked", screen => { screen.Page(T("Keys")); _ = KeyPanels.Check(Of(screen), KeyOf(Of(screen), "Home")); screen.Wait(200); }),
        ("KeyFileNamed", screen =>
        {
            screen.Page(T("Keys"));
            Of(screen).Open(KeyPanels.GetFiles(Of(screen), KeyOf(Of(screen), "GitHub")));
            screen.Wait(200);
            foreach (var part in screen.All<Summary>()) part.IsOpen = true;
            screen.Wait(200);
        }),
        ("BackupTest", screen => { Reached.Behind(Of(screen).Desk).Show(Invented.WithHalf); screen.Page(T("Vault")); Of(screen).Open(VaultPanels.TestBackup(Of(screen))); screen.Wait(300); }),
        ("BackupBroken", screen =>
        {
            var desk = Reached.Behind(Of(screen).Desk);
            desk.Test = new(["Home", "GitHub"], ["Old server"], [], [("Work", Sentences.InBackup(new Problem(Reason.Damaged)))], 4, [("Studio", true), ("printer-room", false)]);
            screen.Page(T("Vault"));
            Of(screen).Open(VaultPanels.TestBackup(Of(screen)));
            screen.Wait(300);
        }),
        ("SignTried", screen => { screen.Press(T("Settings")); screen.Wait(300); screen.Press(T("Try it")); screen.Wait(300); }),
        ("SignNot", screen =>
        {
            Reached.Behind(Of(screen).Desk).Unsigned = T("Git made the commit without a signature. One of your own settings switches it off or signs in another way.");
            screen.Press(T("Settings")); screen.Wait(300); screen.Press(T("Try it")); screen.Wait(300);
        }),
        ("Raised", screen => Reached.Behind(Of(screen).Desk).Show(Invented.Usual with { IsRaised = true })),
        ("AgentOfWindows", screen =>
        {
            Reached.Behind(Of(screen).Desk).InWindows = new([Of(screen).Desk.Now.Keys[0].Name], ["old laptop"]);
            screen.Page(T("On this PC"));
            screen.Wait(500);
        }),
        ("AgentOfWindowsOut", screen =>
        {
            Reached.Behind(Of(screen).Desk).InWindows = new([Of(screen).Desk.Now.Keys[0].Name], ["old laptop"]);
            screen.Page(T("On this PC"));
            screen.Wait(500);
            screen.Press(T("Take them out…"));
            screen.Wait(200);
        }),
        ("LinesGit", screen => Lines(screen, Invented.Usual.Pc with { Git = false }, "Git")),
        ("LinesSsh", screen => Lines(screen, Invented.Usual.Pc with { Windows = false }, "Windows")),
        ("LinesLinux", screen => Lines(screen, Invented.Usual.Pc with { Linux = [.. Invented.Usual.Pc.Linux.Select(one => one with { IsOn = false })] }, "Ubuntu")),
        ("SettingsChanges", screen => { screen.Press(T("Settings")); screen.Wait(300); screen.Press(T("Show…")); screen.Wait(200); })
    ];

    private static CheckBox Tick(TestWindow window, string words) => Parts<CheckBox>(Panel(window)!).First(tick => tick.IsVisible && System.Windows.Automation.AutomationProperties.GetName(tick).StartsWith(words, StringComparison.Ordinal));

    /// <param name="make">Makes the window with these invented things.</param>
    public static IEnumerable<(string, Action)> Jobs(Func<Desk, TimeSpan, MainWindow> make) =>
    [
        ("A key is found by its fingerprint, its comment, its file, its path and its format", () =>
        {
            var hint = Invented.Hint;
            var putty = hint.Keys[2] with { Comment = "mira@studio", Files = [new("office.ppk", 1460, KeyFormat.Putty)] };
            using var window = new TestWindow(make(hint with { Keys = hint.Keys.SetItem(2, putty) }, default));
            window.Steps.Page("Keys");
            window.Render();
            string[] Rows() => [.. Parts<RecordList<KeyNow>>(window.Window).First(list => list.IsVisible).Items.Select(key => key.Name)];
            Equal(hint.Keys.Length, Rows().Length, "Without a word every key is there");
            string print = hint.Keys[1].Fingerprint, name = hint.Keys[1].Name;
            foreach (var (words, found) in new[] { (print, name), (print[7..19], name), ("mira@studio", putty.Name), ("office.ppk", putty.Name), ("putty", putty.Name), ("id_rsa", hint.Keys[3].Name) })
            {
                window.Steps.Type("Search keys", words);
                window.Until(() => Rows() is [var only] && only == found, $"\"{words}\" doesn't lead to {found}.");
            }
            window.Steps.Type("Search keys", "nothing like this");
            window.Until(() => Rows().Length == 0 && Says(window, "No key fits these words"), "An empty list doesn't say why.");
        }),
        ("A public half offers nothing that it can't do", () =>
        {
            using var window = new TestWindow(make(Invented.WithHalf, default));
            var main = (MainWindow)window.Window;
            string Words(string key) => string.Join(", ", KeysPage.Commands(main, KeyOf(main, key)).Where(command => command is { IsHidden: false }).Select(command => command.Words));
            Equal("Copy the public key, Compare it…, Save it as a file…, Remove", Words("Studio PC"), "The menu of a public half");
            Check(Words("Home").Contains("Get it as a file…") && Words("Home").Contains("Check that it works"), "A whole key lost its commands.");
            // Nobody can choose it for a server or for signing.
            main.Open(ServerPanels.Details(main, main.Desk.Now.Places.First(place => place.Name == "web-1")));
            window.Render();
            Check(Parts<Picker<string>>(Panel(window)!).First().Options.All(option => option.Value != "Studio PC"), "A public half can be chosen for a server.");
        }),
        ("The check of a key asks only for a passphrase that nobody has", () =>
        {
            using var window = new TestWindow(make(Asked, default));
            var main = (MainWindow)window.Window;
            _ = KeyPanels.Check(main, KeyOf(main, "Home"));
            window.Until(() => Says(window, "Home works"), "Nobody said that the key works.");
            Check(Panel(window) is null, "The person was asked for something that the vault has.");
            _ = KeyPanels.Check(main, KeyOf(main, "Work"));
            window.Until(() => Panel(window)?.Title == "Check Work", "Nobody asked for the passphrase.");
            Secret(window, "wrong");
            window.Invoke("Check it");
            window.Until(() => Says(window, "This isn't the passphrase of this key."), "A wrong passphrase was taken without a word.");
            Check(!Says(window, "Work works"), "The key counts as proved with a wrong passphrase.");
            Secret(window, Invented.Passphrase);
            window.Invoke("Check it");
            window.Until(() => Panel(window) is null && Says(window, "Work works"), "The right passphrase proved nothing.");
        }),
        ("A key goes out under another name and without its public half", () =>
        {
            using var window = new TestWindow(make(Invented.Usual, default));
            var main = (MainWindow)window.Window;
            var desk = Reached.Behind(main.Desk);
            main.Open(KeyPanels.GetFiles(main, KeyOf(main, "GitHub")));
            window.Render();
            Parts<PathField>(Panel(window)!).First().Value = @"D:\Keys";
            Parts<Summary>(Panel(window)!).First(part => part.IsVisible).IsOpen = true;
            window.Render();
            Write(window, "File name", "a/b");
            window.Toggle("Its public half beside it");
            Secret(window, Invented.Password);
            window.Invoke("Save the key there");
            window.Render();
            Check(desk.Wanted is null, "A name that is a path was taken.");
            Write(window, "File name", "id_client");
            window.Invoke("Save the key there");
            window.Until(() => Panel(window) is null, "The panel did not close.");
            Equal((KeyForm.Original, "id_client", false), (desk.Wanted!.Form, desk.Wanted.Name, desk.Wanted.WithHalf), "Something else was written");
        }),
        ("Each original file of a key comes back by itself, with its own passphrase", () =>
        {
            using var window = new TestWindow(make(Invented.Usual, default));
            var main = (MainWindow)window.Window;
            var desk = Reached.Behind(main.Desk);
            var key = FileScreens.Several(main);
            main.Open(KeyPanels.Details(main, key));
            window.Render();
            Equal(3, Parts<Button>(Panel(window)!).Count(button => button.IsVisible && Equals(button.Content, "Get it back…")), "Files that can come back");
            main.Open(KeyPanels.GetFile(main, key, key.Files[2]));
            window.Render();
            Parts<PathField>(Panel(window)!).First().Value = @"D:\Keys";
            Secret(window, Invented.Password);
            window.Invoke("Save the file there");
            window.Until(() => desk.Wanted is { File: "c", WithHalf: false, Name: "" } && Says(window, "client.ppk is in"), "The file for PuTTY was not written.");
            window.Invoke("Show its passphrase…");
            window.Render();
            Secret(window, Invented.Password);
            window.Invoke("Show the passphrase");
            window.Until(() => desk.ReadOf == "c", "The passphrase of another file was read.");
        }),
        ("A server follows its key until it gets a rule of its own", () =>
        {
            using var window = new TestWindow(make(Invented.Usual, default));
            var main = (MainWindow)window.Window;
            Place At() => main.Desk.Now.Places.First(place => place.Name == "web-1");
            RadioButton Each() => Parts<RadioButton>(Panel(window)!).Single(button => button.IsVisible && Equals(button.Content, "Ask me each time") || Parts<TextBlock>(button).Any(text => text.Text == "Ask me each time"));
            main.Desk.Change(KeyOf(main, "Work") with { AsksEachTime = true });
            main.Open(ServerPanels.Details(main, At()));
            window.Render();
            Check(Each().IsChecked == true, "The server doesn't show what its key does.");
            Write(window, "Name", "web-one");
            window.Invoke("Save changes");
            window.Until(() => Panel(window) is null, "The panel did not close.");
            var saved = main.Desk.Now.Places.First(place => place.Name == "web-one");
            Check(saved.AsksEachTime is null, "Another change made a rule that nobody wanted.");
            main.Desk.Change(KeyOf(main, "Work") with { AsksEachTime = false });
            main.Open(ServerPanels.Details(main, saved));
            window.Render();
            Check(Each().IsChecked == false, "The server doesn't follow its key.");
            Each().IsChecked = true;
            window.Invoke("Save changes");
            window.Until(() => Panel(window) is null, "The panel did not close.");
            Equal(true, main.Desk.Now.Places.First(place => place.Name == "web-one").AsksEachTime, "The rule");
        }),
        ("A whole folder is searched, and nothing enters before a yes", () =>
        {
            using var window = new TestWindow(make(Invented.Usual, default));
            var main = (MainWindow)window.Window;
            var desk = Reached.Behind(main.Desk);
            int before = main.Desk.Now.Keys.Length;
            _ = main.TakeInFrom(@"D:\Old PC\keys");
            window.Until(() => Panel(window) is not null && Says(window, "and in the folders inside it."), "What was found isn't shown.");
            Equal(@"D:\Old PC\keys", desk.LookedInside, "Another folder was searched");
            Equal(before, main.Desk.Now.Keys.Length, "Something entered the vault without a yes");
            window.Invoke("Take them in");
            window.Until(() => main.Desk.Now.Keys.Length > before, "Nothing was taken in.");
        }),
        ("A key goes into another vault only with both passwords", () =>
        {
            using var window = new TestWindow(make(Invented.Usual, default));
            var main = (MainWindow)window.Window;
            var desk = Reached.Behind(main.Desk);
            main.Open(KeyPanels.ToVault(main, KeyOf(main, "Work")));
            window.Render();
            // The field takes only a file that exists.
            const string other = @"D:\Vaults\Studio.sshvault";
            Parts<PathField>(Panel(window)!).First().Value = other;
            void Both(string there, string here) { var boxes = Parts<SecretField>(Panel(window)!).Where(field => field.IsVisible).Select(field => Parts<PasswordBox>(field).First()).ToArray(); (boxes[0].Password, boxes[1].Password) = (there, here); }
            Both(Invented.OtherPassword, "wrong");
            window.Invoke("Copy the key");
            window.Render();
            Check(desk.CopiedTo is null, "A key left the vault without its password.");
            Both("wrong", Invented.Password);
            window.Invoke("Copy the key");
            window.Render();
            Check(desk.CopiedTo is null && Panel(window) is not null, "A wrong password opened the other vault.");
            Both(Invented.OtherPassword, Invented.Password);
            window.Invoke("Copy the key");
            window.Until(() => Panel(window) is null && Says(window, "Work is in the vault Studio too") && Says(window, "With it went web-1"), "Nobody said what was copied.");
            Equal((other, true), desk.CopiedTo!.Value, "Something else was copied");
        }),
        ("The public half goes out without the password of the vault", () =>
        {
            using var window = new TestWindow(make(Invented.Usual, default));
            var main = (MainWindow)window.Window;
            main.Open(KeyPanels.GetFiles(main, KeyOf(main, "GitHub")));
            window.Render();
            Check(Parts<SecretField>(Panel(window)!).Any(field => field.IsVisible), "A private key would go out without a password.");
            Parts<PathField>(Panel(window)!).First().Value = @"D:\Keys";
            Parts<RadioButton>(Panel(window)!).First(choice => choice.IsVisible && System.Windows.Automation.AutomationProperties.GetName(choice).StartsWith("Only the public half", StringComparison.Ordinal)).IsChecked = true;
            window.Render();
            Check(!Parts<SecretField>(Panel(window)!).Any(field => field.IsVisible), "The password is asked for something that is no secret.");
            window.Invoke("Save the key there");
            window.Until(() => Panel(window) is null, "The panel did not close.");
            Equal(KeyForm.Half, Reached.Behind(main.Desk).Wanted!.Form, "Something else was written");
        }),
        ("A folder signs otherwise than everything else only when the person says so", () =>
        {
            using var window = new TestWindow(make(Invented.Usual, default));
            var main = (MainWindow)window.Window;
            // The site knows the key already, so nothing else is asked.
            Reached.Behind(main.Desk).IsKeySaved = true;
            Place Site() => main.Desk.Now.Places.First(place => place.IsGit);
            main.Desk.Change(Site() with { Folders = [new(@"D:\Code\Client", "Mira North", "mira@client.example", "Work")] });
            void Save(bool? press)
            {
                main.Open(GitPanels.Folder(main, Site(), null!, Site().Folders[0]));
                window.Render();
                if (press is { } value) Tick(window, "Sign my commits there").IsChecked = value;
                window.Invoke("Save changes");
                window.Until(() => Panel(window) is null, "The panel did not close.");
            }
            Check(main.Desk.Now.Pc.SignsWith.Length > 0, "The invented person signs nothing, so this shows nothing.");
            Save(null);
            Check(Site().Folders[0].Signs is null, "Nobody chose anything, and the folder no longer follows the rest.");
            Save(false);
            Equal(false, Site().Folders[0].Signs, "The folder signs against the choice");
            Save(null);
            Equal(false, Site().Folders[0].Signs, "Saving something else changed the choice");
        }),
        ("Git shows whether it signs, and the reason when it doesn't", () =>
        {
            using var window = new TestWindow(make(Invented.Usual, default));
            var main = (MainWindow)window.Window;
            var desk = Reached.Behind(main.Desk);
            window.Invoke("Settings");
            window.Render();
            window.Invoke("Try it");
            window.Until(() => Says(window, "Git signs with the key " + desk.Now.Pc.SignsWith), "Nobody said that Git signs.");
            desk.Unsigned = "One of your own settings switches it off.";
            window.Invoke("Try it");
            window.Until(() => Says(window, "One of your own settings switches it off."), "The reason is missing.");
            Check(!Says(window, "Git signs with the key"), "The old good answer still stands there.");
            Equal("|", string.Join('|', desk.Tried), "Another place was tried");
        }),
        ("A folder goes from HTTPS to SSH and back, and only after the new address was seen", () =>
        {
            using var window = new TestWindow(make(Invented.Usual, default));
            var main = (MainWindow)window.Window;
            var desk = Reached.Behind(main.Desk);
            var site = desk.Now.Places.First(place => place.IsGit);
            var panel = GitPanels.Site(main, site);
            main.Open(panel);
            window.Until(() => Says(window, "With HTTPS, so your keys aren't used for pull and push"), "The folders did not come.");
            bool Has(string title, string value) => Parts<Fact>(Panel(window)!).Any(fact => fact.IsVisible && System.Windows.Automation.AutomationProperties.GetName(fact) == title && fact.Value == value);
            void Pick(string words)
            {
                Parts<RadioButton>(Panel(window)!).Single(one => System.Windows.Automation.AutomationProperties.GetName(one).StartsWith(words, StringComparison.Ordinal)).IsChecked = true;
                window.Render();
            }
            window.Invoke(@"D:\Code\notes");
            window.Until(() => Panel(window)?.Title == @"D:\Code\notes", "The folder did not open.");
            Check(Has("The address now", "https://github.com/mira-north/notes.git") && Has("The new address", "git@github.com:mira-north/notes.git"), "The two addresses are missing.");
            Pick("HTTPS");
            Check(!Has("The new address", "git@github.com:mira-north/notes.git"), "The way it already has shows a new address.");
            Pick("SSH");
            window.Invoke("Change the address");
            window.Until(() => Panel(window) == panel && Says(window, " connects with SSH now"), "The change was not told.");
            Check(desk.Ways.Single(way => way.Folder == @"D:\Code\notes").IsSsh, "The address is the old one.");
            window.Invoke(@"D:\Code\notes");
            window.Until(() => Panel(window)?.Title == @"D:\Code\notes", "The folder did not open again.");
            window.Invoke("Change the address");
            window.Until(() => Says(window, " connects with HTTPS now"), "There is no way back.");
            window.Invoke(@"D:\Code\Client\site");
            window.Until(() => Says(window, "This folder belongs to an account of its own"), "Nobody said why this one stays.");
            Check(!Parts<RadioButton>(Panel(window)!).Any(), "A folder with an account of its own offers a choice that does nothing.");
            main.ClosePanel();
            _ = GitPanels.AddFolder(main, site, @"D:\Code\new", panel, () => Task.CompletedTask);
            window.Until(() => Panel(window)?.Title == @"D:\Code\new" && Says(window, "The address now holds a login"), "An address with a password was not named.");
        }),
        ("The app on a removable drive starts with Windows only after the person has chosen how", () =>
        {
            using var window = new TestWindow(make(Invented.Usual with { Pc = Invented.Usual.Pc with { StartsWithWindows = false } }, default));
            var main = (MainWindow)window.Window;
            Reached.Behind(main.Desk).Drive = ("E:", DriveKind.BitLocker);
            window.Invoke("Settings");
            window.Toggle("Be ready when I sign in to Windows");
            window.Until(() => Says(window, "is protected with BitLocker"), "Nothing says that the drive can be missing.");
            main.ClosePanel();
            window.Render();
            Check(!main.Desk.Now.Pc.StartsWithWindows, "It starts with Windows without an answer.");
            if (Panel(window) is null) window.Invoke("Settings");
            window.Toggle("Be ready when I sign in to Windows");
            window.Until(() => Says(window, "is protected with BitLocker"), "The second time nothing asks.");
            window.Invoke("Keep a starter on this PC");
            window.Until(() => main.Desk.Now.Pc is { StartsWithWindows: true, WaitsForDrive: true }, "The starter was not kept.");
            if (Panel(window) is null) window.Invoke("Settings");
            window.Toggle("Be ready when I sign in to Windows");
            window.Until(() => main.Desk.Now.Pc is { StartsWithWindows: false, WaitsForDrive: false }, "The starter stays after the switch.");
        }),
        ("The page for a missing drive goes on by itself", () =>
        {
            using var window = new TestWindow(make(Invented.Locked with { Vault = Invented.Locked.Vault! with { File = VaultFile.Missing, Away = "E:" } }, default));
            var main = (MainWindow)window.Window;
            window.Until(() => Says(window, "isn't there yet"), "Nothing names the drive.");
            Reached.Behind(main.Desk).Show(Invented.Locked);
            window.Until(() => !Says(window, "isn't there yet") && Parts<SecretField>(window.Window).Any(field => field.IsVisible), "The password isn't asked when the drive is there.");
        }),
        ("A switch writes only after the person has seen its lines", () =>
        {
            using var window = new TestWindow(make(Invented.Usual with { Pc = Invented.Usual.Pc with { Git = false } }, default));
            var main = (MainWindow)window.Window;
            var desk = Reached.Behind(main.Desk);
            string title = "Use your keys in Git?";
            CheckBox Git() => Parts<CheckBox>(Panel(window)!).Single(box => System.Windows.Automation.AutomationProperties.GetName(box) == "Git");
            window.Invoke("Settings");
            window.Render();
            foreach (bool closes in new[] { false, true })
            {
                window.Toggle("Git");
                window.Until(() => Panel(window)?.Title == title, "The lines did not come.");
                Check(Parts<OutputText>(Panel(window)!).Single().Text.Contains("commit.gpgSign = true", StringComparison.Ordinal) && Parts<PanelLine>(Panel(window)!).Any(line => line.Title == "commit.gpgSign = false"), "The lines or the own value are missing.");
                if (closes) main.ClosePanel(); else window.Invoke("Cancel");
                window.Until(() => Panel(window)?.Title == "Settings" && Git().IsChecked == false, "The switch stayed on without a yes.");
                Check(!desk.Now.Pc.Git, "It was written without a yes.");
            }
            window.Toggle("Git");
            window.Until(() => Panel(window)?.Title == title, "The lines did not come again.");
            window.Invoke("Write these lines");
            window.Until(() => desk.Now.Pc.Git && Panel(window)?.Title == "Settings" && Git().IsChecked == true, "The yes did not write.");
            window.Toggle("Git");
            window.Until(() => !desk.Now.Pc.Git, "Switching it off asked something.");
            window.Toggle("Ubuntu");
            window.Until(() => !desk.Now.Pc.Linux.Single(one => one.Name == "Ubuntu").IsOn, "The Linux did not go off.");
            window.Toggle("Ubuntu");
            window.Until(() => Panel(window)?.Title == "Use your keys in Ubuntu?", "A Linux doesn't ask.");
            window.Invoke("Write these lines");
            window.Until(() => desk.Now.Pc.Linux.Single(one => one.Name == "Ubuntu").IsOn, "The yes for the Linux did not write.");
            Equal("Git Git Git Ubuntu", string.Join(' ', desk.Shown), "The wrong lines were shown");
        }),
        ("The settings say what they write before anybody presses a switch", () =>
        {
            using var window = new TestWindow(make(Invented.Usual, default));
            window.Invoke("Settings");
            window.Render();
            window.Invoke("Show…");
            window.Until(() => Panel(window)?.Title == "What these switches change", "Nothing opened.");
            var lines = Parts<PanelLine>(Panel(window)!).ToArray();
            Check(lines.Any(line => line.Detail.Contains("commit.gpgSign", StringComparison.Ordinal)) && lines.Any(line => line.Title == Invented.DiskFolder + @"\config") && Says(window, "In a Linux"), "Something of it is missing: " + string.Join(" | ", lines.Select(line => line.Title)));
        }),
        ("A backup is tested with every key in it, and a broken one is named", () =>
        {
            using var window = new TestWindow(make(Invented.WithHalf, default));
            var main = (MainWindow)window.Window;
            var desk = Reached.Behind(main.Desk);
            window.Steps.Page("Vault");
            window.Render();
            window.Invoke("Test a backup");
            window.Until(() => Says(window, "This backup works"), "The newest backup was not tested by itself.");
            Check(Says(window, "Signed") && Says(window, "Public halves"), "The keys are not told apart.");
            Check(desk.Now.Keys.Length == Invented.WithHalf.Keys.Length, "The test changed the vault.");
            main.ClosePanel();
            desk.Test = new(["Home"], [], [], [("Work", Sentences.InBackup(new Problem(Reason.Damaged)))], 3, [("web-2", false)]);
            window.Invoke("Test a backup");
            window.Until(() => Says(window, "Not every key in it works"), "A broken key was not told.");
            Check(Says(window, "Broken in this backup") && Says(window, "Newer in your vault") && Says(window, "web-2") && !Says(window, "This backup works"), "The reason is missing.");
        }),
        ("Whoever runs it as administrator reads why nothing can be dropped, and can leave the hint", () =>
        {
            using (var usual = new TestWindow(make(Invented.Usual, default)))
            {
                usual.Render();
                Check(!Says(usual, "SSH Manager runs as administrator"), "It is said without a reason.");
                usual.Steps.Page("Keys");
                usual.Render();
                Check(!Says(usual, "You can't drop files here, because SSH Manager runs as administrator. Choose them with a button instead."), "The keys say it without a reason.");
            }
            using var window = new TestWindow(make(Invented.Usual with { IsRaised = true }, default));
            window.Render();
            Check(Says(window, "SSH Manager runs as administrator"), "The first page says nothing.");
            foreach (string page in new[] { "Keys", "On this PC" })
            {
                window.Steps.Page(page);
                window.Until(() => Says(window, "You can't drop files here, because SSH Manager runs as administrator. Choose them with a button instead."), page + " says nothing.");
            }
            window.Steps.Page("Servers and Git");
            window.Render();
            window.Invoke("Leave it");
            window.Render();
            Check(!Says(window, "SSH Manager runs as administrator"), "The hint came back.");
        }),
        ("Keys in the agent of Windows are named, and only those of the vault go out of it", () =>
        {
            using var window = new TestWindow(make(Invented.Usual, default));
            var desk = Reached.Behind(((MainWindow)window.Window).Desk);
            window.Steps.Page("On this PC");
            window.Render();
            Check(!Parts<Notice>(window.Window).Any(notice => notice.IsVisible && notice.Title.Contains("agent of Windows", StringComparison.Ordinal)), "It speaks of an agent that holds nothing.");
            string name = desk.Now.Keys[0].Name;
            desk.InWindows = new([name], ["old laptop"]);
            window.Press(System.Windows.Input.Key.F5);
            window.Until(() => Says(window, $"The agent of Windows has {name} too"), "Nobody said it.");
            window.Invoke("Take them out…");
            window.Until(() => Panel(window)?.Title == "Take your keys out of the agent of Windows?", "It didn't ask.");
            Check(desk.InWindows.Ours.Length == 1, "It went before the answer.");
            Check(Says(window, $"The copy of {name} in the agent of Windows") && Says(window, "old laptop in the agent of Windows. It isn't in your vault"), "What goes and what stays is not named.");
            desk.Refuses = "The agent of Windows doesn't answer. Look again in a moment to see what it still holds.";
            window.Invoke("Take them out");
            window.Until(() => Says(window, "The agent of Windows doesn't answer. Look again in a moment to see what it still holds."), "The refusal was not told.");
            Check(desk.InWindows.Ours.Length == 1 && !Says(window, $"The agent of Windows no longer has {name}"), "It claimed what didn't happen.");
            desk.Refuses = "";
            window.Invoke("Take them out…");
            window.Until(() => Panel(window)?.Title == "Take your keys out of the agent of Windows?", "It didn't ask again.");
            window.Invoke("Take them out");
            window.Until(() => Says(window, $"The agent of Windows no longer has {name}"), "The end was not told.");
            window.Until(() => !Says(window, $"The agent of Windows has {name} too"), "The notice stayed.");
            Check(desk.InWindows is { Ours.IsEmpty: true, Others: ["old laptop"] }, "Something else went.");
        }),
        ("The list of other vaults is forgotten after a question, and only then", () =>
        {
            using var window = new TestWindow(make(Invented.Usual, default));
            var main = (MainWindow)window.Window;
            var desk = Reached.Behind(main.Desk);
            window.Render();
            string other = desk.Now.Vault!.Others[0];
            foreach (bool yes in new[] { false, true })
            {
                window.Steps.Press(desk.Now.Vault!.Name).Item("Forget the other vaults…");
                window.Until(() => Panel(window) is ConfirmPanel, "It didn't ask.");
                Check(Parts<System.Windows.Controls.TextBlock>(Panel(window)!).Any(text => text.Text.Contains("The vaults themselves", StringComparison.Ordinal)), "It doesn't say that the files stay.");
                if (yes) window.Invoke("Forget them"); else main.ClosePanel();
                window.Render();
                Check(desk.Now.Vault!.Others.IsEmpty == yes, yes ? "They are still there." : "They went without an answer.");
            }
            window.Until(() => Says(window, "This PC knows only " + desk.Now.Vault!.Name + " now"), "The end was not told.");
        }),
        ("Every field for a file or a folder has the button that opens the choice", () =>
        {
            // The key F4 did the same in 4.0.0. Without it the button is the only way that needs no typing.
            using var window = new TestWindow(make(Invented.Usual, default));
            var main = (MainWindow)window.Window;
            var git = main.Desk.Now.Places.First(place => place.IsGit);
            foreach (var panel in new[] { VaultPanels.Backup(main), KeyPanels.GetFiles(main, main.Desk.Now.Keys[0]), GitPanels.Folder(main, git, null!) })
            {
                main.Open(panel);
                window.Render();
                foreach (var field in Parts<PathField>(Panel(window)!).Where(field => field.IsVisible))
                    Check(Parts<Button>(field).Any(button => button.IsVisible && button.IsEnabled), $"A field in {panel.Title} has no button.");
                Check(Parts<PathField>(Panel(window)!).Any(field => field.IsVisible), $"There is no field in {panel.Title}, so this shows nothing.");
                main.ClosePanel();
            }
        }),
        ("One way leads from a key to Git in Windows and in every Linux that is on", () =>
        {
            using var window = new TestWindow(make(Invented.Usual, default));
            var main = (MainWindow)window.Window;
            var desk = Reached.Behind(main.Desk);
            string[] wanted = [.. main.Desk.Now.Pc.Git ? [""] : Array.Empty<string>(), .. main.Desk.Now.Pc.Linux.Where(one => one.IsOn).Select(one => one.Name)];
            Check(wanted.Length > 1, "The invented PC has no Linux that is on.");
            main.Open(GitUse.Make(main, KeyOf(main, "Work"), true));
            window.Render();
            window.Invoke("Save and try it");
            window.Until(() => Panel(window)?.Title == "Git uses the key Work", "Nobody said that it works.");
            Equal("Work", main.Desk.Now.Pc.SignsWith, "Another key signs");
            Equal(string.Join(",", wanted), string.Join(",", desk.Tried), "Not every Git was tried");
            // One place that can't sign is named, and the others still count.
            desk.UnsignedIn = wanted[1];
            main.Open(GitUse.Make(main, KeyOf(main, "GitHub"), true));
            window.Render();
            window.Invoke("Save and try it");
            window.Until(() => Panel(window)?.Title == "Git uses the key GitHub", "The place that fails hid the others.");
            Check(Says(window, "Git isn't installed in"), "Nobody said where it fails.");
            // When nothing signs, the page stays and says why.
            desk.Unsigned = "Git made the commit without a signature.";
            main.Open(GitUse.Make(main, KeyOf(main, "Work"), true));
            window.Render();
            window.Invoke("Save and try it");
            window.Until(() => Says(window, "Git doesn't use it as you want yet"), "Nobody said that nothing signs.");
            Check(Panel(window)?.Title == "Use the key Work with Git", "The page closed although nothing signs.");
        }),
        ("A new key keeps the comment that was typed", () =>
        {
            using var window = new TestWindow(make(Invented.Usual, default));
            var main = (MainWindow)window.Window;
            main.Open(KeyPanels.New(main));
            window.Render();
            Write(window, "Name", "Studio");
            Parts<Summary>(Panel(window)!).Last(part => part.IsVisible).IsOpen = true;
            window.Render();
            Write(window, "Comment", "mira@studio");
            Parts<System.Windows.Controls.CheckBox>(Panel(window)!).First(box => box.IsVisible && System.Windows.Automation.AutomationProperties.GetName(box) == "No passphrase").IsChecked = true;
            window.Invoke("Make the key");
            window.Until(() => Panel(window) is null, "The panel did not close.");
            Equal("mira@studio", KeyOf(main, "Studio").Comment, "The key has another comment");
        })
    ];
}
