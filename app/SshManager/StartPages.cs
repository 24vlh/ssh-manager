using System.IO;
using System.Windows;
using System.Windows.Controls;
using Jsy.Desktop;

namespace SshManager.Window;

/// <summary>What stands in the place of the pages while no vault is open, and the steps of the first start.</summary>
internal static class StartPages
{
    internal static string Long => T("At least 12 letters, for example four words.");

    private static Button Back(MainWindow window) => new Command(T("Back"), () => window.Walk(null)).Button(Look.Link);

    /// <summary>The very first start. It explains the vault in a few sentences and makes nothing by itself.</summary>
    public static UIElement Welcome(MainWindow window) => new TaskPage(new Stack(
        new PageTitle(T("Your SSH keys in one safe place"), T("SSH keys open your servers and sign your work.")),
        new PanelLine("vault", T("They live in a vault"), T("One encrypted file. Only you can open it, and nobody can reset your password.")),
        new PanelLine("unlock", T("While it is open, your keys work on this PC"), T("In PowerShell, in Git and in Linux. When it is locked, the keys in it open nothing.")),
        new PanelLine("shield", T("Nothing happens without you"), T("SSH Manager makes no key, password or code by itself, and it sends nothing anywhere.")),
        new Cluster(new Command(T("Create a vault"), () => window.Walk(New(window)), "add").Button(Look.Main), new Command(T("Open a vault or a backup…"), window.ChooseVault, "vaultOpen").Button()),
        OnlyFiles(window))
        { Gap = Gap.Wide });

    /// <summary>Whoever only wants to know what a key file is needs no vault.</summary>
    private static LineButton OnlyFiles(MainWindow window) => Say.Way("file", T("Look at key files on this PC"), T("Open, check, compare, repair or make them, without a vault."), window.ShowFiles);

    /// <summary>
    /// The settings of this PC are there, and another program holds them. Nobody knows which vault is meant, so the page offers no new one. Somebody who made it would believe that the old one is gone.
    /// </summary>
    public static UIElement Unread(MainWindow window) => new TaskPage(new Stack(
        new PageTitle(T("Your settings can't be read yet"), window.Desk.Now.Unread),
        Words.Body(T("Another program is using this file. It says which vault belongs to this PC. We look again every few seconds, and then everything is as before.")),
        Say.Way("vaultOpen", T("Open a vault or a backup…"), T("Your vault has nothing to do with it. If you know where it lies, you don't have to wait."), window.ChooseVault),
        Words.Small(T("If this page stays, restart the PC."))));

    private static CheckBox Ready()
    {
        var tick = Choice.Tick(T("Be ready when I sign in to Windows"), T("SSH Manager then waits beside the clock, and asks for the password when a key is needed."));
        tick.IsChecked = true;
        return tick;
    }

    /// <summary>A file of version 4 was chosen. It opens with its password, and nothing is written yet.</summary>
    public static UIElement OldVault(MainWindow window, string path)
    {
        var password = new SecretField(T("_Password of the old vault"));
        var form = new Form(password);
        var read = form.Submit(T("Read the old vault"), async () =>
        {
            using var typed = password.Taken();
            if (await window.Desk.ReadOldVault(path, typed) is { } found) window.Walk(OldVaultRead(window, path, found), window.Desk.DropOldVault);
            else password.Wrong();
        });
        return new TaskPage(new Stack(
            new PageTitle(T("A vault of version 4"), path),
            Words.Body(T("This version can't work with it directly. It reads the old vault and makes a new one from it. The old file stays as it is.")),
            form,
            new Cluster(read.Button(Look.Main), new Command(T("Cancel"), () => window.Walk(null)).Button(Look.Link))));
    }

    /// <summary>What comes along and what doesn't, before the new vault is made.</summary>
    internal static UIElement OldVaultRead(MainWindow window, string path, OldVaultNow found)
    {
        var desk = window.Desk;
        var place = new PathField(T("_New vault"), PathMode.NewFile, "vault", MainWindow.Vaults) { Value = desk.FreePath(System.IO.Path.GetFileNameWithoutExtension(path)), PickTitle = T("Where should the vault lie?") };
        CheckBox same = Choice.Tick(T("Keep the password of the old vault"), found.KeepsPassword ? T("Without the tick you choose a new one on the next page.") : T("It is too easy to guess, so you choose a new one on the next page."));
        same.IsChecked = same.IsEnabled = found.KeepsPassword;
        var parts = new Stack(
            new PageTitle(T("This comes into your new vault"), T("Nothing is written yet.")),
            new PanelLine("key", Count("{0} key", "{0} keys", found.Keys), found.AsksPassphrases ? T("With their original files. The old vault kept no passphrases, so you are asked for them when a key is needed.") : T("With their original files")),
            new PanelLine("server", Count("{0} server", "{0} servers", found.Servers), found.NoServerFile.Length > 0 ? T("The old vault kept its servers in the file {0} beside it, and there is none.", found.NoServerFile)
                : found.UnreadServerFile.Length > 0 ? T("The file {0} belongs to another vault or is damaged.", found.UnreadServerFile) : T("With their addresses and the key of each one")));
        void Behind(string what, string why) => parts.Children.Add(new PanelLine("warning", T("Stays behind: {0}", what), why));
        if (found.Fingerprints > 0) Behind(T("how your servers prove themselves"), T("The old vault has only fingerprints, and ssh needs more. At the first login to each server you compare its key once."));
        if (found.LeftOut.Length > 3) Behind(Count("{0} file", "{0} files", found.LeftOut.Length), string.Join(", ", found.LeftOut.Select(one => one.Name)));
        else foreach (var (name, why) in found.LeftOut) Behind(name, why);
        var form = new Form(place, same);
        var make = form.Submit(T("Make the new vault"), async () =>
        {
            if (same.IsChecked == true) await Made(window, place.Value, null);
            else window.Walk(New(window, place.Value), desk.DropOldVault);
        });
        parts.Children.Add(form);
        parts.Children.Add(new Cluster(make.Button(Look.Main), new Command(T("Cancel"), () => { desk.DropOldVault(); window.Walk(null); }).Button(Look.Link)));
        return new TaskPage(parts);
    }

    private static async Task Made(MainWindow window, string path, Secret? password)
    {
        if (await window.Desk.MakeFromOld(path, password) is { } code) window.Walk(FirstCode(window, code, () => Next(window)), () => CodeOnPaper.Drop(window, code));
        else await Next(window);
    }

    /// <summary>The password is the person's own choice. The place of the file has a good default.</summary>
    /// <param name="fromOld">Where the vault goes that is made from one of version 4. Null for an empty one.</param>
    public static UIElement New(MainWindow window, string? fromOld = null)
    {
        var password = new SecretField(T("_Password"), SecretMode.New, Long) { Least = 12, CanMake = false };
        var again = new SecretField(T("_Once more"), SecretMode.Repeat) { Of = password };
        var place = new PathField(T("_File"), PathMode.NewFile, "vault", MainWindow.Vaults) { Value = fromOld ?? window.Desk.FreePath(T("My keys")), PickTitle = T("Where should the vault lie?") };
        var form = new Form(password, again, new Summary(T("Where it lies"), () => place.Value, place));
        var make = form.Submit(T("Create the vault"), async () =>
        {
            using var typed = password.Taken();
            if (fromOld is not null)
            {
                await Made(window, place.Value, typed);
                return;
            }
            await window.Desk.Create(place.Value, typed);
            if (await window.Desk.MakeCode(typed) is { } code) window.Walk(FirstCode(window, code, () => Next(window)), () => CodeOnPaper.Drop(window, code));
            else await Next(window);
        });
        return new TaskPage(new Stack(
            new PageTitle(T("Choose your password"), T("It opens your vault. Several words that only you would put together are easy to keep and hard to guess.")),
            form,
            Words.Small(T("Nobody can reset the password, we can't either. That is why a recovery code on paper comes next.")),
            new Cluster(make.Button(Look.Main), fromOld is null ? Back(window) : new Command(T("Cancel"), () => { window.Desk.DropOldVault(); window.Walk(null); }).Button(Look.Link))));
    }

    private static async Task Next(MainWindow window)
    {
            var found = await window.Desk.Look(null);
            if (found.Any(thing => thing.State is FoundState.New or FoundState.NeedsPassphrase)) window.Walk(Found(window, found), window.Desk.DropFound);
            else Empty(window);
    }

    /// <summary>The first code, right after the vault was made. Nobody has to take it.</summary>
    public static UIElement FirstCode(MainWindow window, NewCode code, Func<Task> next)
    {
        var (content, done) = CodeOnPaper.Show(window, code, () => _ = next());
        return new TaskPage(new Stack(
            new PageTitle(T("Write down a recovery code"), T("Your vault is ready. If you ever forget its password, this code on paper opens it. Without one, nobody can.")),
            content,
            new Cluster(done.Button(Look.Main), new Command(T("Not now"), async () => { await next(); CodeOnPaper.Drop(window, code); }).Button()),
            Words.Small(T("You can make one later too: on the page Vault, under “What opens this vault”."))));
    }

    /// <summary>What lies on this PC already. The files stay, so nothing can go wrong here.</summary>
    public static UIElement Found(MainWindow window, IReadOnlyList<FoundThing> things)
    {
        var list = new FoundList(things, asksPassphrases: false);
        var ready = Ready();
        return new TaskPage(new Stack(
            new PageTitle(T("We found {0}", list.Title), T("They lie in the folder .ssh of your account. Take them into the vault, and use them from there.")),
            list.View,
            ready,
            Words.Small(T("The files stay where they are. Once you have a backup, we offer to delete those without a passphrase. ssh and Git each get one line in their settings, so that they find SSH Manager. You can take it out in Settings.")),
            new Cluster(
                list.Command(T("Take them in"), async (chosen, passphrases) =>
                {
                    await window.Desk.TakeIn(chosen, passphrases);
                    var pc = window.Desk.Now.Pc;
                    // The keys are in the vault from here on, also when something of this is refused.
                    window.Walk(null);
                    await SettingsPanel.Begin(window, pc with { Windows = true, Git = pc.HasGit }, ready.IsChecked == true);
                    return null;
                }).Button(Look.Main),
                new Command(T("Start with an empty vault"), () => Empty(window)).Button())));
    }

    /// <summary>Nothing of what was found comes along, so its content goes from the memory too.</summary>
    private static void Empty(MainWindow window)
    {
        window.Desk.DropFound();
        window.Walk(null);
    }

    public static UIElement Locked(MainWindow window)
    {
        var desk = window.Desk;
        var vault = desk.Now.Vault!;
        var password = new SecretField(T("_Password"));
        var form = new Form(password);
        var open = form.Submit(T("Open the vault"), async () =>
        {
            using var typed = password.Taken();
            // The window chooses the page at the moment in which the vault is open. Later a panel that somebody opened meanwhile would go with it.
            window.AsksForPc = true;
            bool isOpen = false;
            try { isOpen = await desk.Open(typed); }
            finally { if (!isOpen) window.AsksForPc = false; }
            if (!isOpen) password.Wrong();
        });
        return new TaskPage(new Stack(new PageTitle(vault.Name, vault.Path), vault.WhyLocked.Length == 0 ? null! : new Notice { Outcome = Outcome.Information, Message = vault.WhyLocked }, form,
            new Cluster(open.Button(Look.Main), new Command(T("Forgot the password?"), () => window.Walk(Forgot(window))).Button(Look.Link)), OnlyFiles(window)));
    }

    /// <summary>A vault that comes from another PC: its keys don't work here yet. Or it is a backup, and what changes from now on would go into that.</summary>
    internal static bool IsNewHere(Desk now) => now is { IsOpen: true, Vault: { } opened } && !now.Left.Contains(OnlyLooks(opened))
        && (now.WorksIn.IsEmpty && !now.Usable.IsEmpty && !now.Left.Contains("pc") || opened.IsBackup && !now.Left.Contains(ServersPage.InBackup(opened)));

    private static string OnlyLooks(VaultNow vault) => "look " + vault.Path;

    public static UIElement Forgot(MainWindow window)
    {
        var vault = window.Desk.Now.Vault!;
        if (vault.Code is not { } printed) return NoWay(window, T("This vault has no recovery code"), T("Without the password nobody can open it, we can't either. A code is made while the vault is open: on the page Vault, under “What opens this vault”."));
        var shape = window.Desk.CodeShape;
        var code = new PaperCodeField(T("_Recovery code"), shape.Groups, shape.Size) { Signs = shape.Signs, IsGroupGood = (place, group) => shape.CanBe(place + 1, group) };
        var password = new SecretField(T("_New password"), SecretMode.New, Long) { Least = 12, CanMake = false };
        var again = new SecretField(T("_Once more"), SecretMode.Repeat) { Of = password };
        var form = new Form(code, password, again);
        var open = form.Submit(T("Open with the new password"), async () =>
        {
            using Secret paper = code.Take().ForEngine(), typed = password.Taken();
            if (await window.Desk.OpenWithCode(paper, typed) is { } next) window.Walk(Code(window, next), () => CodeOnPaper.Drop(window, next));
            else code.Wrong(T("This paper doesn't open the vault. You need the one with number {0}.", printed.Number));
        });
        return new TaskPage(new Stack(
            new PageTitle(T("Open it with the recovery code"), T("You need the paper with code number {0}, from {1}.", printed.Number, Lang.Date(printed.At))),
            form,
            Words.Small(T("A code works once. You get a new one right after this.")),
            new Cluster(open.Button(Look.Main), Back(window)),
            new Command(T("I don't have this paper"), () => window.Walk(NoWay(window, T("No password and no paper"), T("Without one of them nobody can open this vault, we can't either.")))).Button(Look.Link)));
    }

    /// <summary>What is left when nobody can open the vault.</summary>
    private static UIElement NoWay(MainWindow window, string title, string detail) => new TaskPage(new Stack(
        new PageTitle(title, detail),
        Say.Way("backup", T("Open an older backup…"), T("If you changed the password since then, and still know the old one"), window.ChooseVault),
        Say.Way("add", T("Create a new vault…"), T("The old one stays, in case you find the paper. {0}", NewKeys), () => window.Walk(New(window))),
        new Cluster(Back(window))));

    private static string NewKeys => T("You begin again with new keys for your servers and Git sites");

    /// <summary>The next code, after the last one was used.</summary>
    public static UIElement Code(MainWindow window, NewCode code)
    {
        var (content, done) = CodeOnPaper.Show(window, code, () => window.Walk(null));
        return new TaskPage(new Stack(new PageTitle(T("Write down the new code"), T("Your new password works. The old paper opens nothing any more, except backups from before today.")), content, new Cluster(done.Button(Look.Main), new Command(T("Go on without a code"), () => { window.Walk(null); CodeOnPaper.Drop(window, code); }).Button())));
    }

    /// <summary>The vault came from another PC. Each place where its keys should work is a choice of its own.</summary>
    public static UIElement NewPc(MainWindow window)
    {
        var now = window.Desk.Now;
        int servers = now.Places.Count(place => !place.IsGit);
        CheckBox windows = Choice.Tick("Windows", T("ssh in PowerShell and every Windows terminal")), git = Choice.Tick("Git", T("Pull, push and signed commits")), starts = Ready();
        (windows.IsChecked, git.IsChecked) = (true, now.Pc.HasGit);
        var linux = now.Pc.Linux.Select(one => (one.Name, Tick: Choice.Tick(one.Shown, T("ssh and Git in this Linux")))).ToArray();
        // A stick goes away again, and a backup that somebody works with is no backup any more. The vault keeps its name.
        var place = new PathField(T("_File"), PathMode.NewFile, "vault", MainWindow.Vaults) { Value = window.Desk.FreePath(now.Vault!.Name), PickTitle = T("Where should the vault lie?") };
        string drive = Path.GetPathRoot(now.Vault.Path)!.TrimEnd('\\');
        var here = Choice.Tick(T("Keep the vault on this PC"), T("You opened it from {0}. That file stays as your backup, and the next ones go there too.", drive));
        here.IsChecked = now.Vault.IsBackup;
        return new TaskPage(new Stack(
            new PageTitle(T("Use your keys on this PC"), T("Your vault is open: {0} and {1}. Where should they work?", Count("{0} key", "{0} keys", now.Usable.Length), Count("{0} server", "{0} servers", servers))),
            new Stack([windows, .. now.Pc.HasGit ? [git] : Array.Empty<CheckBox>(), .. linux.Select(one => one.Tick), starts]),
            now.Vault.IsBackup ? Choice.With(here, new Summary(T("Where it lies"), () => place.Value, place)) : null!,
            Words.Small(T("ssh and Git get the names of your servers and the public halves of your keys. The secret halves never leave the vault.")),
            new Cluster(
                new Command(T("Use them here"), async () =>
                {
                    if (here.IsChecked == true) await window.Desk.MoveIn(place.Value);
                    string[] wanted = [.. linux.Where(one => one.Tick.IsChecked == true).Select(one => one.Name)];
                    // From here on the vault lies where it should, so this page would only ask for the same again.
                    window.Walk(null);
                    if (here.IsChecked == true) window.Tell(Outcome.Verified, T("It lies in {0}. The file on {1} is your backup.", place.Value, drive), title: T("Your vault is on this PC now"));
                    await SettingsPanel.Begin(window, now.Pc with
                    {
                        Windows = windows.IsChecked == true, Git = git.IsChecked == true, Linux = [.. now.Pc.Linux.Select(one => one with { IsOn = wanted.Contains(one.Name), Way = LinuxWay.App })]
                    }, starts.IsChecked == true);
                    if (window.Desk.Now.Pc.Linux.FirstOrDefault(one => one.Needs != LinuxNeeds.Nothing && wanted.Contains(one.Name)) is { } not) window.Open(LinuxPanels.No(window, not));
                }).Button(Look.Main),
                new Command(T("Only look into the vault"), () => { window.Desk.Leave(OnlyLooks(now.Vault)); window.Walk(null); }).Button())));
    }

    /// <summary>The app runs, and the drive with the vault is away or locked. The desk looks for it, and then the page of the password takes this place.</summary>
    public static UIElement Away(MainWindow window)
    {
        var vault = window.Desk.Now.Vault!;
        return new TaskPage(new Stack(
            new PageTitle(T("Drive {0} isn't there yet", vault.Away), T("Your vault {0} lies on it.", vault.Name)),
            new Notice { IsRunning = true, Message = T("We look every few seconds. When the drive is there, you can type your password.") },
            new PanelLine("usbDrive", T("Is it a stick or an outside drive?"), T("Plug it in.")),
            new PanelLine("lock", T("Is it locked by BitLocker?"), T("Unlock it in Explorer with a press on the drive.")),
            new Cluster(new Command(T("Open a vault or a backup…"), window.ChooseVault, "vaultOpen").Button()),
            Say.Way("help", T("If the drive doesn't come back"), vault.Backup is null ? T("Create a new vault or look at key files") : T("Your backup, a new vault or key files"), () => window.Walk(Instead(window, vault)))));
    }

    private static UIElement Instead(MainWindow window, VaultNow vault) => new TaskPage(new Stack(
        new PageTitle(T("If the drive doesn't come back"), vault.Path),
        vault.Backup is { } backup ? Say.Way("backup", T("Open the backup from {0}", Lang.When(backup.At)), T("In {0}. What you changed after it is missing.", backup.Folder), () => { window.Walk(null); window.Desk.Choose(backup.Folder); }) : null!,
        Say.Way("add", T("Create a new vault…"), NewKeys, () => window.Walk(New(window))),
        OnlyFiles(window),
        new Cluster(Back(window))));

    public static UIElement Lost(MainWindow window)
    {
        var vault = window.Desk.Now.Vault!;
        bool isGone = vault.File == VaultFile.Missing;
        var parts = new Stack(new PageTitle(isGone ? T("Your vault isn't there") : T("Your vault can't be read"), vault.Path),
            Words.Body(isGone ? T("Is its drive connected? As long as the file is on it, nothing is lost.") : T("The file is damaged. We changed nothing on it.")));
        if (vault.Backup is { } backup) parts.Children.Add(Say.Way("backup", T("Open the backup from {0}", Lang.When(backup.At)), T("In {0}. What you changed after it is missing.", backup.Folder), () => window.Desk.Choose(backup.Folder)));
        parts.Children.Add(Say.Way("openFolder", T("Look for it somewhere else…"), isGone ? T("You moved it or gave it another name") : T("You have another copy"), window.ChooseVault));
        parts.Children.Add(Say.Way("add", T("Create a new vault…"), NewKeys, () => window.Walk(New(window))));
        parts.Children.Add(OnlyFiles(window));
        parts.Children.Add(new Cluster(new Command(T("Look again"), () => window.Desk.Choose(vault.Path), "refresh").Button(Look.Main)));
        return new TaskPage(parts);
    }
}
