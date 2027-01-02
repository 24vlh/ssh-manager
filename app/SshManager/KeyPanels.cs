using System.IO;
using System.Windows;
using System.Windows.Controls;
using Jsy.Desktop;

namespace SshManager.Window;

/// <summary>One key: what it is, how it comes into the vault, and how it leaves.</summary>
internal static class KeyPanels
{
    public static SidePanel Details(MainWindow window, KeyNow key)
    {
        var name = new TextBox { Text = key.Name };
        var field = new Field(T("_Name"), name);
        var comment = new TextBox { Text = key.Comment };
        var asks = Choice.Tick(T("Ask me each time"), T("Otherwise it works by itself at its own servers, while the vault is open. A server can have a rule of its own."));
        asks.IsChecked = key.AsksEachTime;
        var form = new Form(field, CommentOf(comment, key.Name), key.IsPublicOnly ? null! : asks);
        form.Check(field, () => name.Text.Trim() is not { Length: > 0 } typed ? T("Give it a name.") : window.Desk.Now.Keys.Any(other => other.Id != key.Id && other.Name == typed) ? T("Another key has this name.") : null);
        var parts = new Stack(form);
        if (key.IsPublicOnly) parts.Children.Add(new Notice { Outcome = Outcome.Information, Title = T("Only the public half"), Message = T("It opens nothing. With it you know the key again, for example one that lies on another PC or in a hardware key. Take in its private half, and it comes here.") });
        else Uses(window, key, parts);
        parts.Children.Add(Words.Section(T("The key")));
        parts.Children.Add(new Fact(T("Kind"), key.Kind));
        parts.Children.Add(new Fingerprint(T("Fingerprint"), key.Fingerprint));
        parts.Children.Add(new Fact(T("In the vault since"), Lang.Date(key.Added)));
        KeptFile[] whole = [.. key.Files.Where(file => file.Format is not null)];
        if (whole.Length > 1)
        {
            parts.Children.Add(Words.Section(T("Its original files")));
            parts.Children.Add(Words.Small(T("This key came in from several files. Each one is kept as it was.")));
            foreach (var file in whole)
            {
                string its = FilePanels.FormOf(file.Format!.Value, file.Size);
                parts.Children.Add(new PanelLine("privateKey", file.Name, file.Folder.Length > 0 ? T("{0}. From {1}", its, file.Folder) : its, new Command(T("Get it back…"), () => { window.Open(GetFile(window, key, file)); }).Button(Look.Link)));
            }
        }
        else foreach (var file in key.Files) parts.Children.Add(new PanelLine(file.Format is null ? "publicKey" : "privateKey", file.Name, file.Format is { } kind ? FilePanels.FormOf(kind, file.Size) : T("Its public half, {0} bytes", file.Size)));
        var panel = new SidePanel { Title = key.Name, HelpSubject = "keys", Body = parts, Menu = new MenuButton(T("More for {0}", key.Name), () => KeysPage.Commands(window, key)) };
        var save = form.Submit(T("Save changes"), () => { window.Desk.Change(key with { Name = name.Text.Trim(), Comment = comment.Text.Trim(), AsksEachTime = asks.IsChecked == true }); window.ClosePanel(); });
        void See() => save.Off = form.IsChanged ? null : T("Nothing was changed.");
        form.Changed += See;
        See();
        if (key.IsPublicOnly) panel.SetCommands(save);
        else panel.SetCommands(new Command(T("Who used it"), () => { window.Open(VaultPanels.Uses(window, key.Name)); }), save);
        return panel;
    }

    /// <summary>What the key opens and what protects it.</summary>
    private static void Uses(MainWindow window, KeyNow key, Stack parts)
    {
        parts.Children.Add(Words.Section(T("Opens")));
        foreach (string one in key.Opens) parts.Children.Add(new PanelLine(window.Desk.Now.Places.Any(place => place.IsGit && (one == place.Name || one.StartsWith(place.Name + " ", StringComparison.Ordinal))) ? "code" : "server", one, RuleAt(one)));
        // Only a rule that differs is worth a line.
        string RuleAt(string server) => window.Desk.Now.Places.FirstOrDefault(place => !place.IsGit && place.Name == server)?.AsksEachTime is { } rule && rule != key.AsksEachTime ? rule ? T("Asks you each time") : T("Works by itself there") : "";
        if (key.Signs) parts.Children.Add(new PanelLine("signature", T("Your commits"), T("Whoever sees them can check that they come from you")));
        if (key.Opens.IsEmpty && !key.Signs) parts.Children.Add(Words.Body(T("Nothing that we know. Another PC or a server that isn't in your list may still use it.")));
        parts.Children.Add(Words.Section(T("Protection")));
        parts.Children.Add(new PanelLine("vault", T("The vault"), key.Protection switch { Protection.None => T("It has no passphrase of its own"), _ => T("Nobody reads the key while it is locked") }));
        if (key.Protection == Protection.Kept) parts.Children.Add(new PanelLine("textField", T("A passphrase"), T("The vault keeps it, so nobody asks you"), new Command(T("Show…"), () => { window.Open(Passphrase(window, key)); }).Button(Look.Link)));
        if (key.Protection == Protection.Asked) parts.Children.Add(new PanelLine("textField", T("A passphrase"), T("You type it when you use the key")));
        if (key.LiesAt.Length > 0) parts.Children.Add(new PanelLine("file", key.LiesAt, key.Protection == Protection.None ? T("Every program on this PC can read this file") : T("The same key as a file, with its passphrase"), new Command(T("Delete…"), () => PutAway(window, key)).Button(Look.Link)) { DetailState = key.Protection == Protection.None ? State.Caution : null });
    }

    /// <summary>What stands behind the public half. Few people ever change it, so it is one line until somebody does.</summary>
    private static Summary CommentOf(TextBox comment, string name) => new(T("Comment"), () => comment.Text.Trim() is { Length: > 0 } typed ? typed : name.Length > 0 ? name : T("The name of the key"),
        new Field(T("_Comment"), comment, T("It stands behind the public half. Servers and Git sites show it, so you know there which key it is.")));

    /// <summary>Open the key once and sign with it, so nobody has to wait for a bad day to learn that it is broken.</summary>
    public static async Task Check(MainWindow window, KeyNow key)
    {
        if (key.Protection != Protection.Asked)
        {
            if (await window.Desk.Try(key, null)) Works();
            return;
        }
        var passphrase = new SecretField(T("_Passphrase of {0}", key.Name));
        var form = new Form(passphrase);
        var panel = new SidePanel { Title = T("Check {0}", key.Name), HelpSubject = "keys", Previous = window.Panel, Body = new Stack(Words.Body(T("We open the key and sign with it once. Nothing leaves this PC, and the vault doesn't keep the passphrase.")), form) };
        panel.SetCommands(new Command(T("Cancel"), window.ClosePanel), form.Submit(T("Check it"), async () =>
        {
            using var typed = passphrase.Taken();
            if (await window.Desk.Try(key, typed)) { window.ClosePanel(); Works(); }
            else passphrase.Wrong(T("This isn't the passphrase of this key."));
        }));
        window.Open(panel);

        void Works() => window.Tell(Outcome.Verified, T("The vault gave it back whole, it signed, and both halves belong together."), null, T("{0} works", key.Name));
    }

    /// <param name="from">The panel that needs the key.</param>
    /// <param name="made">What happens with it there.</param>
    public static SidePanel New(MainWindow window, SidePanel? from = null, Action<KeyNow>? made = null)
    {
        var name = new TextBox();
        var field = new Field(T("_Name"), name, T("For example Home, or Client North."));
        var kind = new KindChoice();
        var passphrase = new SecretField(T("_Passphrase"), SecretMode.New, T("The vault keeps it for you. It protects the key when you take it out as a file.")) { CanMake = false };
        var again = new SecretField(T("_Once more"), SecretMode.Repeat) { Of = passphrase };
        var comment = new TextBox();
        var (protection, none) = KindChoice.Passphrase(passphrase, again, T("Only the vault protects the key then. As a file it is open to whoever gets it."));
        var form = new Form(field, protection, new Summary(T("Kind"), () => kind.Words, kind.Element), CommentOf(comment, ""));
        form.Check(field, () => name.Text.Trim() is not { Length: > 0 } typed ? T("Give it a name.") : window.Desk.Now.Keys.Any(other => other.Name == typed) ? T("Another key has this name.") : null);
        var panel = new SidePanel { Title = T("New key"), Detail = T("It lies only in your vault, in no file on this PC"), Body = form, HelpSubject = "keys", Previous = from };
        panel.SetCommands(new Command(T("Cancel"), window.ClosePanel), form.Submit(T("Make the key"), async () =>
        {
            using var typed = none.IsChecked == true ? null : passphrase.Taken();
            var key = await window.Desk.MakeKey(name.Text.Trim(), kind.Kind, typed, comment.Text.Trim() is { Length: > 0 } said ? said : null);
            window.ClosePanel();
            if (made is not null) made(key);
            else window.Tell(Outcome.Verified, T("Type the address of a server on the first page, and the key can go there."), new Command(T("To the servers"), window.ShowServers), T("The key {0} is in your vault", key.Name));
        }));
        return panel;
    }

    /// <param name="from">The panel that needs a key.</param>
    /// <param name="taken">What happens there afterwards.</param>
    public static SidePanel TakeIn(MainWindow window, IReadOnlyList<FoundThing> things, SidePanel? from = null, Action? taken = null, string folder = "")
    {
        var list = new FoundList(things, asksPassphrases: true);
        var panel = new SidePanel { Title = list.HasNew ? T("Take them into the vault") : T("Nothing new here"), Detail = T("The files stay where they are"), HelpSubject = "keys", Previous = from, Body = new Stack(folder.Length > 0 ? Words.Body(T("This lies in {0} and in the folders inside it.", folder)) : null!, list.View, list.AsksPassphrases ? Words.Small(T("You can leave a passphrase out. Then we ask for it when the key is used.")) : null!) };
        window.GoesWith(panel, "files", window.Desk.DropFound);
        if (!list.HasNew)
        {
            panel.SetCommands(new Command(T("Close"), window.ClosePanel));
            return panel;
        }
        // A public half that got its private one counts as new, although its entry was there.
        var before = Seen(window.Desk.Now);
        panel.SetCommands(new Command(T("Cancel"), window.ClosePanel), list.Command(T("Take them in"), async (chosen, passphrases) =>
        {
            if (await window.Desk.TakeIn(chosen, passphrases) is { } wrong) return wrong;
            if (from is null) window.Finish(Seen(window.Desk.Now).Except(before).Count() is > 0 and var fresh ? T("{0} new in your vault", fresh) : T("The files are kept with their keys"), T("A passphrase that you left out is asked for when the key is used."));
            else
            {
                // The way goes on in the panel that needs a key.
                window.ClosePanel();
                taken?.Invoke();
            }
            return null;
        }));
        return panel;

        static HashSet<(string, bool)> Seen(Desk now) => [.. now.Keys.Select(key => (key.Id, key.IsPublicOnly)), .. now.Places.Select(place => (place.Id, false))];
    }

    public static SidePanel GetFiles(MainWindow window, KeyNow key)
    {
        bool isOpen = key.Protection == Protection.None, isAsked = key.Protection == Protection.Asked;
        string original = key.Files.FirstOrDefault(file => file.Format is not null)?.Name ?? "";
        RadioButton usual = Choice.Pick("form", T("For ssh, Git and most programs"), isOpen ? T("The original file. It has no passphrase, so whoever gets it can use the key") : T("The original file, protected by its passphrase")),
            putty = Choice.Pick("form", T("For PuTTY, WinSCP and FileZilla"), isOpen ? T("A file that ends with .ppk") : T("A file that ends with .ppk, protected by the same passphrase")),
            half = Choice.Pick("form", T("Only the public half"), T("For a server or a Git site. It is no secret, so it needs no password"));
        usual.IsChecked = true;
        var passphrase = new SecretField(T("_Passphrase for this file"), SecretMode.New) { CanMake = false, IsOptional = true };
        var again = new SecretField(T("_Once more"), SecretMode.Repeat) { Of = passphrase };
        // The vault doesn't have this one. The key has to be opened for a file in another form.
        var own = new SecretField(T("_Passphrase of {0}", key.Name));
        FrameworkElement? more = isOpen ? new Stack(passphrase, again) : isAsked ? own : null;
        var folder = new PathField(T("_Folder"), PathMode.Folder, T("key files")) { IsWritten = true };
        var password = new SecretField(T("_Password of the vault {0}", window.Desk.Now.Vault!.Name));
        // The name that the file had is right nearly always.
        var name = new TextBox { Text = original };
        var nameField = new Field(T("_File name"), name, T("Leave it as it is, or give the file another name."));
        var both = Choice.Tick(T("Its public half beside it"), T("Some programs want both files."));
        both.IsChecked = true;
        KeyForm Which() => half.IsChecked == true ? KeyForm.Half : putty.IsChecked == true ? KeyForm.Putty : KeyForm.Original;
        string File() => Which() switch { KeyForm.Half => name.Text.Trim() + ".pub", KeyForm.Putty => Path.GetFileNameWithoutExtension(name.Text.Trim()) + ".ppk", _ => name.Text.Trim() };
        var shown = new Shown();
        var called = new Summary(T("File name"), File, new Stack(nameField, shown.When(both, () => Which() == KeyForm.Original)));
        var form = new Form(folder, Choice.Group(T("Which file"), usual, more is null ? putty : Choice.With(putty, more), half), called, shown.When(password, () => Which() != KeyForm.Half));
        shown.Follows(usual, putty, half);
        form.Changed += called.Refresh;
        form.Check(nameField, () => FilePanels.WrongName(name.Text.Trim()));
        var panel = new SidePanel { Title = T("Get a key as a file"), Detail = key.Name, Body = new Stack(form, Words.Small(T("The key stays in the vault as well."))), HelpSubject = "keys" };
        panel.SetCommands(new Command(T("Cancel"), window.ClosePanel), form.Submit(T("Save the key there"), async () =>
        {
            var wanted = new KeyFilesWanted(folder.Value, Which(), name.Text.Trim() == original ? "" : Which() == KeyForm.Putty ? File() : name.Text.Trim(), both.IsChecked == true);
            using var known = wanted.Form == KeyForm.Half ? null : password.Taken();
            // The entries for the file stay until the password was right.
            using var typed = putty.IsChecked != true ? null : isAsked ? own.Copied() : isOpen && !passphrase.IsEmpty ? passphrase.Copied() : null;
            bool isWrong = false;
            var made = await FilePanels.Written<object>(window, async evenOpen =>
            {
                var written = await window.Desk.WriteFiles(key, wanted, typed, known, evenOpen);
                isWrong = written is null;
                return written;
            });
            if (isWrong) password.Wrong();
            if (made is not System.Collections.Immutable.ImmutableArray<string> files) return;
            if (wanted.Form == KeyForm.Half) window.Finish(T("{0} is in {1}", files[0], wanted.Folder), T("Give it to anybody. It only lets a server or a site recognise you."));
            else window.Finish(files.Length == 1 ? T("{0} is in {1}", files[0], folder.Value) : T("{0} are in {1}", Say.Together(files), folder.Value), isOpen && typed is null ? T("Nothing protects {0}. Delete it when you no longer need it.", files[0]) : T("They are the same as in the vault."), outcome: isOpen && typed is null ? Outcome.Warning : Outcome.Verified);
        }));
        return panel;
    }

    /// <summary>One of several files that this key came in from, exactly as it was.</summary>
    public static SidePanel GetFile(MainWindow window, KeyNow key, KeptFile file)
    {
        var folder = new PathField(T("_Folder"), PathMode.Folder, T("key files")) { IsWritten = true };
        var name = new TextBox { Text = file.Name };
        var nameField = new Field(T("_File name"), name, T("Leave it as it is, or give the file another name."));
        var password = new SecretField(T("_Password of the vault {0}", window.Desk.Now.Vault!.Name));
        var form = new Form(folder, new Summary(T("File name"), () => name.Text.Trim(), nameField), password);
        form.Check(nameField, () => FilePanels.WrongName(name.Text.Trim()));
        var panel = new SidePanel { Title = T("Get {0} back", file.Name), Detail = key.Name, Previous = window.Panel, HelpSubject = "keys", Body = new Stack(form, Words.Small(T("The key stays in the vault as well."))) };
        panel.SetCommands(new Command(T("Cancel"), window.ClosePanel), form.Submit(T("Save the file there"), async () =>
        {
            using var known = password.Taken();
            var wanted = new KeyFilesWanted(folder.Value, Name: name.Text.Trim() == file.Name ? "" : name.Text.Trim(), WithHalf: false) { File = file.Id };
            bool isWrong = false;
            var made = await FilePanels.Written<object>(window, async evenOpen =>
            {
                var written = await window.Desk.WriteFiles(key, wanted, null, known, evenOpen);
                isWrong = written is null;
                return written;
            });
            if (isWrong) password.Wrong();
            if (made is not System.Collections.Immutable.ImmutableArray<string> files) return;
            bool isOpen = file.Protection == Protection.None;
            // Each file can have a passphrase of its own, and without it the file is worth nothing.
            window.Finish(T("{0} is in {1}", files[0], folder.Value), isOpen ? T("Nothing protects {0}. Delete it when you no longer need it.", files[0]) : T("It is the same as it was. Its passphrase protects it."),
                file.Protection == Protection.Kept ? new Command(T("Show its passphrase…"), () => { window.Open(Passphrase(window, key, file)); }) : null, isOpen ? Outcome.Warning : Outcome.Verified);
        }));
        return panel;
    }

    /// <summary>A copy of one key for another vault, for example for a second person or for the work.</summary>
    public static SidePanel ToVault(MainWindow window, KeyNow key)
    {
        var vault = new PathField(T("The other _vault"), PathMode.File, T("vaults"), MainWindow.Vaults);
        var its = new SecretField(T("_Password of that vault"));
        var servers = Choice.Tick(T("Its servers too"), Say.Together(key.Opens));
        servers.IsChecked = !key.Opens.IsEmpty;
        var own = new SecretField(T("_Password of the vault {0}", window.Desk.Now.Vault!.Name));
        var form = new Form(vault, its, key.Opens.IsEmpty ? null! : servers, own);
        var panel = new SidePanel { Title = T("Copy a key to another vault"), Detail = key.Name, Body = new Stack(form, Words.Small(T("The key stays in this vault as well. Its passphrase and its original files go along."))), HelpSubject = "keys" };
        panel.SetCommands(new Command(T("Cancel"), window.ClosePanel), form.Submit(T("Copy the key"), async () =>
        {
            using Secret there = its.Copied(), here = own.Copied();
            var answer = await window.Desk.CopyToVault(key, vault.Value, there, here, servers.IsChecked == true);
            if (answer.IsPasswordWrong) own.Wrong();
            else if (answer.IsItsPasswordWrong) its.Wrong();
            if (answer.Copied is not { } done) return;
            string[] said =
            [
                done.WasThere ? T("The key was there already, with the name {0}. Files that were missing there are added.", done.Name) : done.Name != key.Name ? T("It is called {0} there.", done.Name) : "",
                done.Servers.Count > 0 ? T("With it went {0}.", Say.Together([.. done.Servers])) : "",
                done.Known.Count > 0 ? T("That vault knows {0} already, and nothing was changed there.", Say.Together([.. done.Known])) : ""
            ];
            window.Finish(T("{0} is in the vault {1} too", key.Name, answer.Vault), string.Join(" ", said.Where(one => one.Length > 0)) is { Length: > 0 } words ? words : T("The password of that vault opens it there."));
        }));
        return panel;
    }

    /// <summary>The vault has nothing else of this key, so there is nothing to choose except the place.</summary>
    public static async Task SaveHalf(MainWindow window, KeyNow key)
    {
        if (FileChoice.OpenFolder("key files", T("Choose a folder for the public half of {0}", key.Name)) is not { } folder) return;
        if (await window.Desk.WriteFiles(key, new(folder, KeyForm.Half), null, null) is [var file, ..]) window.Finish(T("{0} is in {1}", file, folder), T("Give it to anybody. It only lets a server or a site recognise you."));
    }

    /// <summary>The passphrase that the vault keeps. Once the person has seen it, the vault can forget it. Before that nobody could be sure that anyone still knows it.</summary>
    /// <param name="file">One of its original files. Null for the one that the key works with.</param>
    public static SidePanel Passphrase(MainWindow window, KeyNow key, KeptFile? file = null)
    {
        var password = new SecretField(T("_Password of the vault {0}", window.Desk.Now.Vault!.Name));
        var form = new Form(password);
        var panel = new SidePanel { Title = T("Passphrase of {0}", key.Name), HelpSubject = "keys", Body = new Stack(Words.Body(T("It protects the key when it lies outside the vault as a file. Your password shows it.")), form) };
        panel.SetCommands(new Command(T("Cancel"), window.ClosePanel), form.Submit(T("Show the passphrase"), async () =>
        {
            using var typed = password.Taken();
            if (await window.Desk.ReadPassphrase(key.Id, typed, file?.Id ?? "") is not { } kept) password.Wrong();
            else
                using (var shown = kept.ForWindow()) window.Open(Passphrase(window, key, shown.ToText(), file));
        }));
        return panel;
    }

    /// <param name="words">The passphrase, for the time that this panel is open.</param>
    public static SidePanel Passphrase(MainWindow window, KeyNow key, string words, KeptFile? file = null)
    {
        var fact = new Fact(T("Passphrase"), words) { IsSecret = true, CanCopy = true };
        // The password was typed for exactly this, so it shows without another press.
        fact.Show();
        var panel = new SidePanel
        {
            Title = T("Passphrase of {0}", key.Name), HelpSubject = "keys",
            Body = new Stack(fact, Words.Small(T("The vault keeps it, so ssh and Git work without asking you. If the vault forgets it, you type it yourself each time after you opened the vault. Write it down before, because without it nobody can use the key.")))
        };
        panel.SetCommands(new Command(T("Let the vault forget it"), () =>
        {
            var back = window.Desk.ForgetPassphrase(key.Id, file?.Id ?? "");
            window.Finish(T("The vault has forgotten the passphrase of {0}", key.Name), T("Without it nobody can use the key, and we can't show it any more."), new Command(T("Undo"), back, "undo"));
        }), new Command(T("Close"), window.ClosePanel));
        return panel;
    }

    /// <summary>Delete the files of these keys on the PC. Only a key that a backup has goes this way.</summary>
    public static async Task PutAway(MainWindow window, params KeyNow[] keys)
    {
        bool isOne = keys.Length == 1;
        string names = Say.Together([.. keys.Select(key => key.Name)]);
        if (keys.Any(key => !key.IsInBackup) || window.Desk.Now.Vault?.Backup is not { } backup)
        {
            // Without a backup the vault would be the only place, and one broken drive would end it.
            window.Open(VaultPanels.Backup(window, isOne ? T("First a backup. The key {0} would then lie only in your vault, and one broken drive would take it.", names) : T("First a backup. The keys {0} would then lie only in your vault, and one broken drive would take them.", names)));
            return;
        }
        var panel = new ConfirmPanel(isOne ? T("Keep {0} only in the vault?", names) : Count("Keep {0} key only in the vault?", "Keep {0} keys only in the vault?", keys.Length), isOne ? T("Delete the file") : T("Delete the files"), isOne ? T("ssh and Git go on as before. They get the key from the vault.") : T("ssh and Git go on as before. They get the keys from the vault.")) { HelpSubject = "keys" };
        panel.Goes([.. keys.Select(key => key.LiesAt)]);
        panel.Stays(isOne ? T("The key {0} in your vault", names) : T("The keys {0} in your vault", names), isOne ? T("{0}, its public half", keys[0].LiesAt + ".pub") : T("The public halves, in the files that end with .pub"));
        panel.Backup(isOne ? T("{0}, and it has this key", Lang.When(backup.At)) : T("{0}, and it has these keys", Lang.When(backup.At)));
        panel.With(Words.Small(keys.Any(key => key.Protection == Protection.None)
            ? (isOne ? T("The file had no passphrase. If somebody made a copy before, they still have the key. Then make a new one and take the old one off your servers.") : T("These files had no passphrase. If somebody made a copy before, they still have the keys. Then make new ones and take the old ones off your servers."))
            : T("A program that reads the file itself no longer finds it, for example the ssh of Git Bash.")));
        if (!await window.Ask(panel)) return;
        foreach (var key in keys) await window.Desk.PutAway(key);
        window.Finish(isOne ? T("{0} lies only in your vault", names) : T("{0} lie only in your vault", names), isOne ? T("Nothing on this PC can read it while the vault is locked.") : T("Nothing on this PC can read them while the vault is locked."));
    }

    /// <summary>A key that a backup has can come back, so it goes at once. Any other one is gone for good and asks first.</summary>
    public static async Task Remove(MainWindow window, KeyNow key)
    {
        if (!key.IsInBackup)
        {
            var panel = new ConfirmPanel(T("Remove {0} for good?", key.Name), T("Remove the key"), T("No backup has it, so nobody can bring it back.")) { HelpSubject = "keys" };
            panel.Goes([T("The key {0}, made on {1}", key.Name, Lang.Date(key.Added)), .. key.Opens.IsEmpty ? Array.Empty<string>() : [T("Your way to {0} with this key", Say.Together(key.Opens))]]);
            panel.Stays(T("The public half on your servers, until somebody takes it out there"));
            panel.Type(key.Name);
            if (!await window.Ask(panel)) return;
            window.Desk.Remove(key.Id);
            window.Finish(T("{0} is gone", key.Name), "");
            return;
        }
        var back = window.Desk.Remove(key.Id);
        window.Finish(T("{0} is out of your vault", key.Name), key.Opens.IsEmpty ? T("Your backup still has it.") : key.Opens.Length == 1 ? T("{0} needs another key now. Your backup still has this one.", key.Opens[0]) : T("{0} need another key now. Your backup still has this one.", Say.Together(key.Opens)), new Command(T("Undo"), back, "undo"));
    }
}
