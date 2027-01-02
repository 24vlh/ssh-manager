using System.Windows;
using System.Windows.Controls;
using Jsy.Desktop;

namespace SshManager.Window;

/// <summary>The key files outside the vault: of this account, of a login of a Linux, or of any folder. It works before there is a vault, so its words never take one for granted.</summary>
internal sealed class FilesPage
{
    /// <summary>With more files than this a person looks for a name instead of reading them all.</summary>
    private const int Few = 7;

    private readonly MainWindow window;
    private readonly RecordList<FileNow> list = new(T("Key files"), file => file.Path, file => file.Name);
    private readonly SearchField search = new(T("Search key files"));
    // While files are shown that somebody picked, no place is chosen, and the field says so.
    private readonly Picker<FilePlace> where = new(T("The files that you opened"));
    private readonly Picker<string> who = new(T("Its usual login"));
    private readonly Notice alone = new() { Outcome = Outcome.Information };
    private readonly Notice agent = new() { Outcome = Outcome.Warning, Visibility = Visibility.Collapsed };
    private readonly Button leftOut = new() { Content = T("See why") };
    private readonly Command open, make;
    private readonly RecordColumn<FileNow> ready, comment;
    private readonly ListPage page;
    private FilesNow? shown;
    private bool isPicked, wasOpen;
    // Counts the looks. An answer that comes after a newer look is not for this page any more.
    private int round;

    public UIElement Content => page;

    /// <summary>The place that the page shows, or this account while it shows picked files.</summary>
    public FilePlace Place { get; private set; } = FilePlace.ThisPc;

    public IReadOnlyList<FileNow> Files => shown?.Files ?? [];

    public FilesPage(MainWindow window)
    {
        this.window = window;
        list.AddColumn(T("Key file"), _ => new RecordTitle("file"), (cell, file) => (cell.Title, cell.Detail) = (file.Name, file.InVault is { Length: > 0 } name ? T("{0}, in your vault as {1}", file.Kind, name) : file.Kind)).SortBy(file => file.Name).Width = 1.4;
        list.AddColumn(T("State"), State).Width = 1.5;
        ready = list.AddColumn(T("For ssh"), Ready);
        // Beside an open panel a name such as id_ed25519 needs the room more.
        ready.Width = 1.1;
        ready.HideBelow = double.MaxValue;
        ready.StackBelow = 560;
        comment = list.AddText(T("Comment"), file => file.Comment);
        comment.HideBelow = 900;
        list.AddStep(Step, T("Make it private…"), T("Fix its lines…"), T("Write .pub…"), T("Fix .pub…"), T("Take in…"), T("In your vault"), T("Open…"), T("Close"));
        list.AddMenu(file => T("More for {0}", file.Name), file => Commands(window, file));
        list.Chosen += file => { window.Show(FilePanels.Details(window, file)); };
        list.Activated += file => { window.Open(FilePanels.Details(window, file)); };
        list.Hint = file => file.Path;
        System.Windows.Automation.AutomationProperties.SetName(where, T("Where to look"));
        System.Windows.Automation.AutomationProperties.SetName(who, T("Login of this Linux"));
        search.TextChanged += (_, _) => Draw();
        where.Changed += chosen => { if (where.Chosen is { } one) _ = Look(one.Value); };
        where.Other = new Command(T("Another folder…"), () => { if (FileChoice.OpenFolder("key files", T("Choose the folder with your key files")) is { } folder) _ = Look(new(Folder: folder)); }, "openFolder");
        who.Changed += chosen => { if (who.Chosen is { } one) _ = Look(Place with { Login = one.Value }); };
        who.Source = async _ => [.. (await window.Desk.Logins(Place.Linux)).Select(login => new Option<string>(login.IsUsual ? "" : login.Name, login.Name) { Detail = login.IsUsual ? T("Its usual login") : login.Home })];
        open = new Command(T("Open a key file…"), async () => { if (FileChoice.OpenFiles("keys", MainWindow.KeyFiles, T("Choose your key files")) is { Count: > 0 } files) await Show(files); }, "openFolder");
        make = new Command(T("Make a key…"), () => { window.Open(FilePanels.Make(window, Place.IsLinux || !isPicked ? Place : FilePlace.ThisPc)); }, "generateKey");
        var more = new MenuButton(T("More for this place"), () => new Command[]
        {
            new(T("Put a key of the vault here…"), () => { window.Open(FilePanels.Put(window, null, Place)); }, "vault") { Off = !window.Desk.Now.IsOpen ? T("No vault is open") : window.Desk.Now.Keys.IsEmpty ? T("There is no key in your vault yet") : null },
            new(T("Test access…"), () => { window.Open(FilePanels.Access(window, Place)); }, "testAccess") { Off = Place.IsAccount ? null : T("ssh doesn't look into this folder by itself") },
            new(T("Close every key of this login"), CloseAll, "lock") { IsHidden = !Place.IsLinux, Off = Files.Any(file => file.Ready is { IsOpen: true }) ? null : T("None is open") },
            new(T("Look again"), Again, "refresh", "F5")
        });
        leftOut.Click += (_, _) => window.Open(FilePanels.LeftOut(shown!));
        page = new ListPage(list) { Tools = new Stack(alone, Say.NoDrop(window), agent, new Ends(new Cluster(where, who, search), new Cluster(open.Button(), make.Button(Jsy.Desktop.Look.Main), more))) };
    }

    private static RowState State(FileNow file)
    {
        string passphrase = file.IsPublicOnly ? T("It opens nothing") : file.HasPassphrase ? T("It has a passphrase") : T("No passphrase. Whoever gets it can use it");
        if (file.IsPublicOnly) return new() { Label = T("Only a public half"), Detail = passphrase, State = Jsy.Desktop.State.Inactive };
        if (file.Trouble is [FileTrouble.IsLink]) return new() { Label = Sentences.Of(FileTrouble.IsLink), Detail = passphrase, State = Jsy.Desktop.State.Inactive };
        if (!file.Trouble.IsEmpty) return new() { Label = Sentences.Of(file.Trouble[0]), Detail = file.Trouble.Length == 1 ? passphrase : Count("And {0} more", "And {0} more", file.Trouble.Length - 1), State = Jsy.Desktop.State.Caution };
        return file.HasPassphrase ? new() { Label = T("Protected"), Detail = passphrase, State = Jsy.Desktop.State.Active } : new() { Label = T("Unprotected"), Detail = T("Whoever gets it can use it"), State = Jsy.Desktop.State.Caution };
    }

    // A key without a passphrase is never closed, and ssh refuses one that needs a repair.
    private static RowState Ready(FileNow file) => file.Ready switch
    {
        _ when file.CanBeRepaired && !file.Trouble.IsEmpty => new() { Label = T("Not usable"), Detail = T("Repair it first"), State = Jsy.Desktop.State.Inactive },
        null => new() { Label = T("Always"), Detail = T("It has no passphrase"), State = Jsy.Desktop.State.Caution },
        { IsOpen: false, AtStart: true } => new() { Label = T("Closed"), Detail = T("It opens at the next start"), State = Jsy.Desktop.State.Inactive },
        { IsOpen: false } => new() { Label = T("Closed"), Detail = T("ssh asks for its passphrase"), State = Jsy.Desktop.State.Inactive },
        { AtStart: true } => new() { Label = T("Open"), Detail = T("At every start, by itself"), State = Jsy.Desktop.State.Active },
        { IsOther: true } => new() { Label = T("Open"), Detail = T("By WSL Manager"), State = Jsy.Desktop.State.Active },
        { UpTo: > 0 and var most } => new() { Label = T("Open"), Detail = T("For at most {0}", LinuxPanels.TimeOf(most)), State = Jsy.Desktop.State.Active },
        { Until: { } until } => new() { Label = T("Open"), Detail = T("Until {0}", Lang.When(until)), State = Jsy.Desktop.State.Active },
        _ => new() { Label = T("Open"), Detail = T("Until this Linux stops"), State = Jsy.Desktop.State.Active }
    };

    private NextStep? Step(FileNow file) =>
        file is { CanBeRepaired: true, Trouble.IsEmpty: false } ? new NextStep(FilePanels.RepairWords(file), () => FilePanels.Repair(window, file))
        : file.Ready is { IsOpen: true } ? new NextStep(T("Close"), () => Close(window, file)) { Look = Jsy.Desktop.Look.Quiet }
        : file.Ready is { IsOpen: false } ? new NextStep(T("Open…"), () => { LinuxPanels.ToOpen(window, file); return Task.CompletedTask; })
        : !window.Desk.Now.IsOpen || file.IsPublicOnly ? null
        : file.InVault is { Length: > 0 } ? NextStep.None(T("In your vault"))
        : new NextStep(T("Take in…"), () => FilePanels.TakeIn(window, file)) { Look = Jsy.Desktop.Look.Quiet };

    private static async Task Close(MainWindow window, FileNow file)
    {
        window.Files.Put(await window.Desk.CloseThere([file]));
        window.Tell(Outcome.Verified, file.Ready!.AtStart ? T("It opens again at the next start of {0}.", file.Place.Shown) : T("ssh asks for its passphrase again."), title: T("{0} is closed", file.Name));
    }

    private async Task CloseAll()
    {
        FileNow[] open = [.. Files.Where(file => file.Ready is { IsOpen: true })];
        var place = Place;
        Put(await window.Desk.CloseThere(open));
        window.Tell(Outcome.Verified, open.Any(file => file.Ready!.AtStart) ? T("What opens at every start opens again the next time.") : T("ssh asks for its passphrase again."), title: T("The keys of {0} are closed", place.Shown));
    }

    /// <summary>What can be done with a key file, in its row and in its details.</summary>
    internal static IEnumerable<Command> Commands(MainWindow window, FileNow file)
    {
        bool isOpen = window.Desk.Now.IsOpen;
        return
        [
            new Command(T("Open…"), () => LinuxPanels.ToOpen(window, file), "unlock") { IsHidden = file.Ready is not { IsOpen: false } },
            new Command(T("Close"), () => Close(window, file), "lock") { IsHidden = file.Ready is not { IsOpen: true } },
            new Command(T("Change how long it stays open…"), () => { window.Open(LinuxPanels.Open(window, file)); }, "taskDelay") { IsHidden = file.Ready is not { IsOpen: true } },
            new Command(T("Copy the public key"), () => { Clipboard.SetText(window.Desk.PublicLine(file)); }, "copy", "Ctrl+C") { Off = file.Fingerprint.Length == 0 ? T("It shows after its passphrase was typed") : null },
            new Command(T("Compare it…"), () => { window.Open(FilePanels.Compare(window, new(file.Name, file.Kind, file.Fingerprint, file.Comment), window.Panel)); }, "compare") { Off = file.Fingerprint.Length == 0 ? T("First check its passphrase") : null },
            new Command(T("Check it…"), () => FilePanels.Check(window, file), "key") { IsHidden = file.IsPublicOnly },
            new Command(T("Take it into the vault…"), () => FilePanels.TakeIn(window, file), "vault") { IsHidden = file.IsPublicOnly, Off = !isOpen ? T("No vault is open") : file.InVault is { Length: > 0 } name ? T("Your vault has it, as {0}", name) : null },
            .. GitUse.Commands(window, file, isOpen),
            new Command(T("Repair it…"), () => FilePanels.Repair(window, file), "pathRepair") { IsHidden = file.Trouble.IsEmpty || !file.CanBeRepaired },
            null!,
            new Command(T("Delete…"), () => FilePanels.Delete(window, file), "delete", "Delete") { IsDanger = true, IsHidden = file.IsPublicOnly }
        ];
    }

    // ---- Looking

    /// <summary>The page came into view. What it showed before stays, until somebody asks again.</summary>
    public void Opened()
    {
        if (shown is null && !isPicked) _ = Look(Place);
    }

    public Task Again() => isPicked && shown is not null ? Show([.. shown.Files.Select(file => file.Path)]) : Look(Place);

    /// <summary>Look into this place and show it.</summary>
    public Task Look(FilePlace place)
    {
        (Place, isPicked) = (place, false);
        Offer();
        _ = LookIntoAgent();
        return Look(() => window.Desk.LookAt(place), () => Look(place));
    }

    /// <summary>A key in the agent of Windows works for every program and also while the vault is locked. Somebody who thinks that the vault protects it has to know that.</summary>
    private async Task LookIntoAgent()
    {
        agent.Visibility = Visibility.Collapsed;
        if (Place != FilePlace.ThisPc || !window.Desk.Now.IsOpen) return;
        WindowsAgentNow holds;
        // Without an answer there is nothing to say. The page is about files.
        try { holds = await window.Desk.LookIntoWindowsAgent(); }
        catch (DeskProblem) { return; }
        if (Place != FilePlace.ThisPc || !window.Desk.Now.IsOpen || holds.Ours.IsEmpty) return;
        string names = Say.Together(holds.Ours);
        agent.Title = T("The agent of Windows has {0} too", names);
        agent.Message = T("It gives a key to every program, also while your vault is locked.");
        agent.Action = new Command(T("Take them out…"), () => EmptyAgent(holds)) { Off = window.Desk.Now.Pc.Windows ? null : T("First let ssh on this PC use SSH Manager, in the settings") }.Button();
        agent.Visibility = Visibility.Visible;
    }

    private async Task EmptyAgent(WindowsAgentNow holds)
    {
        var panel = new ConfirmPanel(T("Take your keys out of the agent of Windows?"), T("Take them out"), T("ssh and Git go on, because SSH Manager gives them the keys while your vault is open.")) { HelpSubject = "files" };
        panel.Goes([.. holds.Ours.Select(name => T("The copy of {0} in the agent of Windows", name))]);
        panel.Stays([T("Every one of these keys in your vault"), .. holds.Others.Select(name => T("{0} in the agent of Windows. It isn't in your vault", name))]);
        panel.With(Words.Small(T("A program that asks only the agent of Windows finds these keys no longer. The command ssh-add puts a key file back into it.")));
        if (!await window.Ask(panel)) return;
        try { await window.Desk.TakeOutOfWindowsAgent(holds.Ours); }
        // It can stop in the middle, so the page always says what is there then.
        finally { await LookIntoAgent(); }
        window.Tell(Outcome.Verified, T("They work only while your vault is open now."), title: T("The agent of Windows no longer has {0}", Say.Together(holds.Ours)));
    }

    /// <summary>Show files that somebody picked or dropped. One alone opens at once.</summary>
    public async Task Show(IReadOnlyList<string> files)
    {
        (Place, isPicked) = (FilePlace.ThisPc, true);
        Offer();
        await Look(() => window.Desk.LookAt(files), () => Show(files));
        if (isPicked && shown is { Files: [var only] })
        {
            list.ChosenId = only.Path;
            window.Open(FilePanels.Details(window, only));
        }
    }

    private async Task Look(Func<Task<FilesNow>> ask, Func<Task> again)
    {
        int turn = ++round;
        shown = null;
        search.Clear();
        Draw();
        page.Show(ListState.Loading);
        try
        {
            var found = await ask();
            if (turn == round) Put(found);
        }
        catch (DeskProblem problem)
        {
            if (turn == round) page.Show(ListState.Failed, problem.Message, new Command(T("Try again"), again, "refresh"));
        }
    }

    /// <summary>A job changed something there, and this is what lies there now.</summary>
    public void Put(FilesNow found)
    {
        round++;
        if (found.Place != Place || isPicked)
        {
            (Place, isPicked) = (found.Place, isPicked && shown is null);
            Offer();
        }
        shown = found;
        Draw();
        page.Show(ListState.Ready);
    }

    /// <summary>More is known about this file now, for example after its passphrase was typed.</summary>
    public void Put(FileNow file)
    {
        if (shown is null) return;
        shown = shown with { Files = [.. shown.Files.Select(one => one.Path == file.Path ? file : one)] };
        Draw();
    }

    // ---- Drawing

    /// <summary>The desk changed. The names of the keys in the vault are read from it each time, so nothing of a vault stays here after it was locked.</summary>
    public void Fill()
    {
        var now = window.Desk.Now;
        alone.Visibility = now.IsOpen ? Visibility.Collapsed : Visibility.Visible;
        if (wasOpen != now.IsOpen)
        {
            wasOpen = now.IsOpen;
            if (shown is not null) _ = LookIntoAgent();
        }
        if (!now.IsOpen)
        {
            (alone.Message, alone.Action) = now.Vault is null
                ? (T("All of this works without a vault. The files stay where they are."), new Command(T("Back to the start"), window.LeaveFiles).Button())
                : (T("Your vault stays locked meanwhile, so nothing here says what is in it."), new Command(T("Open the vault"), window.LeaveFiles).Button());
        }
        Offer();
        Draw();
    }

    private void Offer()
    {
        var linux = window.Desk.Now.Pc.Linux.Where(one => one.Login.Length == 0);
        where.Options =
        [
            new(FilePlace.ThisPc, T("This PC")) { Glyph = "laptop", Detail = T("Your Windows account") },
            .. linux.Select(one => new Option<FilePlace>(new(one.Linux), one.Linux) { Glyph = "terminal", Detail = T("A Linux on this PC") }),
            .. Place.Folder.Length > 0 ? [new Option<FilePlace>(Place, System.IO.Path.GetFileName(Place.Folder.TrimEnd('\\', '/')) is { Length: > 0 } name ? name : Place.Folder) { Glyph = "folder", Detail = Place.Folder }] : Array.Empty<Option<FilePlace>>()
        ];
        if (isPicked) where.Clear();
        else where.Choose(Place with { Login = "" });
        who.Visibility = Place.IsLinux ? Visibility.Visible : Visibility.Collapsed;
        if (!Place.IsLinux) return;
        if (who.Options.All(one => one.Value != Place.Login) || who.Tag as string != Place.Linux)
            who.Options = [new("", T("Its usual login")), .. Place.Login.Length > 0 ? [new Option<string>(Place.Login, Place.Login)] : Array.Empty<Option<string>>()];
        who.Tag = Place.Linux;
        who.Choose(Place.Login);
    }

    private void Draw()
    {
        var keys = window.Desk.Now.Keys;
        (ready.HideBelow, comment.HideBelow) = Place.IsLinux && !isPicked ? (0d, 1150d) : (double.MaxValue, 900d);
        bool isOpen = window.Desk.Now.IsOpen;
        FileNow[] files = [.. Files.Select(file => file with { InVault = !isOpen || file.Fingerprint.Length == 0 ? null : keys.FirstOrDefault(key => (file.IsPublicOnly || !key.IsPublicOnly) && key.Fingerprint == file.Fingerprint)?.Name ?? "" })];
        search.Visibility = files.Length > Few || search.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        list.Empty = search.Text.Length > 0 ? new EmptyPage("search", T("No key file has this name"))
            : isPicked ? new EmptyPage("file", T("There is no key in what you opened"), shown is { LeftOut: [var (name, why), ..] } ? T("{0}: {1}", name, why) : "", open.Button(Jsy.Desktop.Look.Main))
            : new EmptyPage("key", T("No key file lies here"), T("Make one, or drop a key file from anywhere into this window to see what it is."), make.Button(Jsy.Desktop.Look.Main), open.Button());
        list.SetItems(files, file => search.Finds(file.Name, file.Kind, file.Comment, file.Fingerprint, file.InVault, file.Path));
        int others = shown?.LeftOut.Length ?? 0;
        page.Foot = files.Length == 0 && others == 0 ? "" : string.Join(" ", new[] { Count("{0} key file", "{0} key files", files.Length) + (shown is { Folder.Length: > 0 } ? " " + T("in {0}.", shown.Folder) : "."), Files.Count(file => file.Ready is { IsOpen: true }) is > 0 and var openNow ? Count("{0} is open.", "{0} are open.", openNow) : "", others == 0 ? "" : Count("{0} more file is no key that we can read.", "{0} more files are no keys that we can read.", others) }.Where(part => part.Length > 0));
        page.FootAction = others == 0 ? null : leftOut;
    }
}
