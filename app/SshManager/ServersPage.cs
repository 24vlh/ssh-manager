using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Jsy.Desktop;

namespace SshManager.Window;

/// <summary>The first page: is all well, what needs the person, and where they want to go.</summary>
internal sealed class ServersPage
{
    private readonly MainWindow window;
    private readonly RecordList<Place> list = new(T("Servers and Git"), place => place.Id, place => place.Name);
    private readonly SearchField search = new(T("Search, or paste an ssh line"));
    // One of the two stands on top: all is well, or the one thing that needs the person.
    private readonly ResultHeader answer = new() { IsSmall = true };
    private readonly Notice notice = new();
    private readonly Command connect;
    private readonly ListPage page;
    private readonly Button test;
    // While a panel shows the way, its button is the main one.
    private bool isOnTheWay;
    // What the notice above the list is about now.
    private Need shown;
    // A tunnel can lose its connection, or WSL Manager can stop it. Nobody tells this window.
    private readonly DispatcherTimer watch = new() { Interval = TimeSpan.FromSeconds(10) };
    // The panel of a tunnel follows what the tunnel does.
    private (SidePanel Panel, Tunnel Way)? seen;

    public UIElement Content => page;

    public ServersPage(MainWindow window)
    {
        this.window = window;
        connect = new Command(T("Connect"), () => Go(window.Desk.Visit(search.Text)), "arrowRight");
        list.AddColumn(T("Where"), place => new RecordTitle(place.Tunnel is not null ? "connection" : place.IsGit ? "code" : "server", place.Name, place.Who)).SortBy(place => place.Name).Width = 2;
        list.AddText(T("Key"), place => place.Key).HideBelow = 620;
        var last = list.AddColumn(T("Last time"), place => place.Tunnel is { } way ? TunnelPanels.Now(way) : place.State switch
        {
            PlaceState.Stopped => new RowState { Label = T("Another server key"), Detail = T("We stopped the login"), State = State.Error },
            PlaceState.NotTried => new RowState { Label = T("Not used yet"), State = State.Inactive, SymbolName = "neverDone" },
            _ => new RowState { Label = Lang.When(place.Used!.Value), State = State.Active }
        });
        last.Width = 1.3;
        // In a narrow window the name and the address need the room.
        last.StackBelow = 560;
        list.AddStep(place => place.Tunnel is { } way ? new NextStep(way.IsOn ? T("Stop") : T("Start"), () => way.IsOn ? TunnelPanels.Stop(window, way) : TunnelPanels.Start(window, way)) : place.State == PlaceState.Stopped ? new NextStep(T("See why"), () => Go(window.Desk.Visit(place)))
            : place.IsGit ? NextStep.None(T("Git uses it"))
            : new NextStep(T("Connect"), () => Go(window.Desk.Visit(place))), T("Connect"), T("See why"), T("Git uses it"), T("Start"), T("Stop"));
        list.AddMenu(place => T("More for {0}", place.Name), place => place.Tunnel is { } way ? TunnelPanels.Commands(window, way) :
        [
            place.IsGit ? new Command(T("Accounts in folders"), () => { window.Open(GitPanels.Site(window, place)); }, "folder") : new Command(T("Details"), () => { window.Open(ServerPanels.Details(window, place)); }, "server"),
            new Command(T("Test the login"), () => { window.Open(ServerPanels.Test(window, [place])); }, "testAccess"),
            new Command(T("Copy the command"), () => { Clipboard.SetText(place.Command); }, "copy", "Ctrl+C"),
            new Command(T("Its name in terminals…"), () => { window.Open(ServerPanels.Name(window, place)); }, "terminal") { IsHidden = place.IsGit },
            null!,
            new Command(T("Remove"), () => Remove(place), "delete", "Delete") { IsDanger = true }
        ]);
        list.Chosen += place =>
        {
            var before = seen;
            // The arrow keys leave another open panel where it is, and that one goes on following its tunnel.
            if (!window.Show(place.Tunnel is { } way ? Of(way) : place.IsGit ? GitPanels.Site(window, place) : ServerPanels.Details(window, place))) seen = before;
        };
        list.Activated += place => { if (place.Tunnel is { } way) window.Open(Of(way)); else if (place.IsGit) window.Open(GitPanels.Site(window, place)); else new Command(T("Connect"), () => Go(window.Desk.Visit(place))).Run(list); };
        search.TextChanged += (_, _) => Fill();
        // The field finds and goes: Enter takes the only place that fits, or the address that was typed.
        search.PreviewKeyDown += (_, press) =>
        {
            if (press.Key != Key.Enter || search.Text.Length == 0) return;
            press.Handled = true;
            if (list.Items.Count == 1 && list.Items[0] is { IsGit: false, Tunnel: null } only) new Command(T("Connect"), () => Go(window.Desk.Visit(only))).Run(search);
            else if (list.Items.Count == 0 && window.Desk.Read(search.Text) is not null) connect.Run(search);
        };
        var add = new MenuButton(T("Add"), () => new Command[]
        {
            new(T("A server…"), () => { window.Open(ServerPanels.New(window)); }, "server"),
            new(T("GitHub or another Git site…"), () => { window.Open(GitPanels.NewSite(window, null)); }, "code"),
            new(T("A tunnel…"), () => { window.Open(TunnelPanels.New(window, TunnelKind.ToThere)); }, "connection") { Off = TunnelPanels.WhyNot(window.Desk.Now) },
            new(T("Servers from this PC…"), async () => { await window.TakeIn(null); }, "importFile"),
            new(T("Servers from another folder…"), async () => { if (FileChoice.OpenFolder("old settings", T("Choose the folder with your old ssh settings")) is { } folder) await window.TakeIn([folder]); }, "folder")
        }) { Content = T("Add") };
        page = new ListPage(list) { Tools = new Stack(answer, notice, new Ends(search, add)) };
        test = new Command(T("Test all logins"), () => { window.Open(ServerPanels.Test(window, window.Desk.Now.Places)); }).Button();
        watch.Tick += (_, _) => { if (window.Desk.Now.Tunnels.Any(way => way.IsOn)) LookAtTunnels(); };
        page.IsVisibleChanged += (_, _) =>
        {
            watch.IsEnabled = page.IsVisible;
            if (page.IsVisible) LookAtTunnels();
        };
    }

    /// <summary>Nobody asked for it, so a Linux that doesn't answer says nothing here. Starting a tunnel there says it.</summary>
    private async void LookAtTunnels()
    {
        if (!window.Desk.Now.IsOpen) return;
        try { await window.Desk.LookAtTunnels(); }
        catch (Exception error) when (error is DeskProblem or OperationCanceledException) { }
    }

    internal SidePanel Of(Tunnel way)
    {
        var panel = TunnelPanels.Details(window, way);
        seen = (panel, way);
        return panel;
    }

    public void Fill()
    {
        var desk = window.Desk.Now;
        string sentence = desk.WorksIn.IsEmpty ? T("Your keys don't work on this PC yet.") : T("Your keys work in {0}.", Say.Together(desk.WorksIn)), last = desk.Vault?.Backup is { } made ? T("Last backup {0}.", Lang.When(made.At)) : "";
        var need = What(desk);
        answer.Visibility = need is null ? Visibility.Visible : Visibility.Collapsed;
        notice.Visibility = need is null ? Visibility.Collapsed : Visibility.Visible;
        if (need is { } it)
        {
            // The same notice stays as it is, so a button keeps the keyboard while something else on the page changes. What it does follows the desk of now: a key that has got a backup meanwhile needs no second one.
            shown = it;
            if ((notice.Title, notice.Message) != (it.Title, it.Message))
            {
                (notice.Outcome, notice.Title, notice.Message, notice.Action) = (it.Outcome, it.Title, it.Message, new Command(it.Next.Words, () => shown.Next.Run(notice)).Button());
                notice.OtherAction = (it.Hint.Length == 0 ? it.Other : new Command(T("Leave it"), () => window.Desk.Leave(shown.Hint)))?.Button();
            }
        }
        else answer.Show(desk.WorksIn.IsEmpty ? Answer.Unknown : Answer.Yes, sentence);
        // A panel beside the list answers what was typed, so the list shows everything again.
        var found = desk.Places.Concat(desk.Tunnels.Select(way => TunnelPanels.Row(desk, way))).Where(place => isOnTheWay || search.Finds(place.Name, place.Who, place.Key, place.Tunnel is not null ? "tunnel" : place.IsGit ? "git" : "server")).ToArray();
        list.SetItems(found);
        if (seen is { } open && window.Panel != open.Panel) seen = null;
        else if (seen is { } old && desk.Tunnels.FirstOrDefault(way => way.Id == old.Way.Id) is { } now && now != old.Way)
        {
            TunnelPanels.Details(window, now, old.Panel);
            seen = (old.Panel, now);
        }
        if (search.Text.Length == 0) list.Empty = new EmptyPage("server", T("Where do you want to go?"), T("Type the address of a server above, or paste the line that begins with ssh."));
        else if (found.Length == 0 && window.Desk.Read(search.Text) is { } typed)
            list.Empty = new EmptyPage("server", typed.Who, T("This server isn't in your vault yet."), connect.Button(Look.Main));
        else list.Empty = new EmptyPage("search", T("Nothing has this name"), T("For a new server, type its address, for example mira@203.0.113.20."));
        // With one server its own menu has the same.
        page.FootAction = desk.Places.Length > 1 ? test : null;
        page.Foot = (need is null || desk.WorksIn.IsEmpty || desk.Keys.IsEmpty ? last : $"{sentence} {last}").TrimEnd();
    }

    /// <summary>The person goes on typing here.</summary>
    public void Begin(string text)
    {
        window.ShowServers();
        search.Text = text;
        search.Focus();
        search.CaretIndex = text.Length;
    }

    private readonly record struct Need(Outcome Outcome, string Title, string Message, Command Next, Command? Other = null, string Hint = "");

    /// <summary>The one thing that needs the person most. Only what is no fault can be left.</summary>
    private Need? What(Desk desk)
    {
        if (desk.Vault is not { } vault || !desk.IsOpen) return null;
        if (vault.File == VaultFile.GoneWhileOpen)
            return new(Outcome.Failure, T("The file of your vault is gone"), T("It was in {0}. Save it now, and nothing is lost. After you lock it, that is no longer possible.", System.IO.Path.GetDirectoryName(vault.Path)),
                new(T("Save it there again"), () => window.Desk.SaveAgain(vault.Path)), new(T("Save it somewhere else…"), async () => { if (FileChoice.SaveFile("vault", System.IO.Path.GetFileName(vault.Path), MainWindow.Vaults, T("Save your vault")) is { } file) await window.Desk.SaveAgain(file); }));
        if (desk.Trouble.Length > 0) return new(Outcome.Failure, T("Your keys may not work everywhere"), desk.Trouble, new(T("Try again"), () => window.Desk.Change(window.Desk.Now.Pc)), new(T("Settings"), window.ShowSettings));
        if (desk.IsForgetful) return new(Outcome.Warning, T("This PC may forget your last settings"), T("Nothing can be written where SSH Manager keeps them. Your vault and your keys are fine. We try again every few seconds."), new(T("See where"), window.ShowSettings));
        if (vault.IsFromBefore && !desk.Left.Contains(Today)) return new(Outcome.Warning, T("Your last change may be missing"), T("The newest file of your vault was damaged or gone, so we opened the one from before it."), new(T("See the vault"), window.ShowVault), Hint: Today);
        if (vault.Copies.FirstOrDefault(copy => !desk.Left.Contains("copy " + copy.State)) is { } second)
            return new(Outcome.Warning, T("There is a second copy of your vault"), T("{0} lies beside it and has changes that your vault doesn't have. A cloud program makes such a file when two PCs save at the same time.", System.IO.Path.GetFileName(second.Path)),
                new(T("Put both together"), async () =>
                {
                    await window.Desk.PutTogether(second);
                    window.Finish(T("Your vault has the changes of both"), T("You can delete {0}.", System.IO.Path.GetFileName(second.Path)));
                }), Hint: "copy " + second.State);
        if (vault.Conflicts is [var both, ..]) return new(Outcome.Warning, T("{0} was changed twice", both.Name), T("Here and on {0}. Both are still in your vault.", both.OtherPc), new(T("Choose one…"), () => { window.Open(VaultPanels.Two(window, both)); }));
        if (vault.Backup is { Problem.Length: > 0 } backup) return new(Outcome.Failure, T("The last backup didn't work"), backup.Problem, new(T("See the backup"), window.ShowVault));
        // Without this a person who said no by mistake would only see that Git fails, and not why.
        if (desk.Silenced.Length > 0) return new(Outcome.Warning, T("{0} got no key", desk.Silenced), T("You said no. For ten minutes we say it for you."), new(T("Ask me next time"), window.Desk.AskAgain));
        if (desk.IsRaised && !desk.Left.Contains("raised"))
            return new(Outcome.Warning, T("SSH Manager runs as administrator"), T("So Windows lets you drop no files into this window, and a terminal that you open from here has the same rights. Quit it and start it in the usual way."), new(T("Quit"), window.Quit, "close"), Hint: "raised");
        if (desk.Keys.IsEmpty) return new(Outcome.Information, T("There is no key in your vault yet"), T("Take in the key files that you have, or make a new key."), new(T("Make a key…"), () => { window.Open(KeyPanels.New(window)); }), window.Keys.Add);
        if (vault.IsBackup && !desk.Left.Contains(InBackup(vault)))
            return new(Outcome.Warning, vault.Name == System.IO.Path.GetFileNameWithoutExtension(vault.Path) ? T("Your vault lies on a drive that can go away") : T("You work in a backup"), T("It is in {0}. Keep your vault on this PC, and that file stays your backup.", System.IO.Path.GetDirectoryName(vault.Path)), new(T("Keep it here…"), () => window.Walk(StartPages.NewPc(window))), Hint: InBackup(vault));
        if (desk.WorksIn.IsEmpty && !desk.Left.Contains("pc")) return new(Outcome.Warning, T("Your keys don't work on this PC yet"), T("ssh and Git don't ask SSH Manager."), new(T("Use them here…"), () => window.Walk(StartPages.NewPc(window))), Hint: "pc");
        KeyNow[] open = [.. desk.Keys.Where(key => key.LiesAt.Length > 0 && key.Protection == Protection.None)];
        string files = "file " + string.Join(' ', open.Select(key => key.Id));
        if (open.Length > 0 && !desk.Left.Contains(files))
            return open is [var one] ? new(Outcome.Warning, T("The key {0} also lies in a file on this PC", one.Name), T("The file has no passphrase, so every program here can read it."), new(T("Keep it only in the vault…"), () => KeyPanels.PutAway(window, one)), Hint: files)
                : new(Outcome.Warning, T("{0} keys also lie in files on this PC", open.Length), T("{0} have no passphrase there, so every program here can read them.", Say.Together([.. open.Select(key => key.Name)])), new(T("Keep them only in the vault…"), () => KeyPanels.PutAway(window, open)), Hint: files);
        if (vault.Backup is null && !desk.Left.Contains("backup")) return new(Outcome.Warning, T("There is no backup yet"), T("If this drive breaks, your keys are gone."), new(T("Back up…"), () => { window.Open(VaultPanels.Backup(window)); }), Hint: "backup");
        if (vault.Backup is { IsOnDriveOfVault: true } same && !desk.Left.Contains("same drive"))
            return new(Outcome.Warning, T("Your backup lies on the drive of the vault"), T("If this drive breaks, the vault and {0} are gone together.", same.Folder), new(T("Back up somewhere else…"), () => { window.Open(VaultPanels.Backup(window)); }), Hint: "same drive");
        if (vault.Backup is { IsAway: true } && Say.Together([.. desk.Keys.Where(key => !key.IsInBackup).Select(key => key.Name)]) is { Length: > 0 } newer && !desk.Left.Contains("away " + newer))
            return new(Outcome.Warning, T("The key {0} is in no backup yet", newer), T("The drive of the backup isn't connected."), new(T("See the backup"), window.ShowVault), Hint: "away " + newer);
        if (desk.Places.FirstOrDefault(place => place.State == PlaceState.Stopped && !desk.Left.Contains("stopped " + place.Id)) is { } stopped)
            return new(Outcome.Warning, T("{0} shows another server key", stopped.Name), T("We stopped the login before anything was sent."), new(T("See why"), () => Go(window.Desk.Visit(stopped))), Hint: "stopped " + stopped.Id);
        return null;
    }

    private static string Today => $"before {DateTime.Today:yyyy-MM-dd}";

    /// <summary>The name of the hint that the vault itself lies in a backup or on a stick. Another file is another hint.</summary>
    internal static string InBackup(VaultNow vault) => "in backup " + vault.Path;

    private void Remove(Place place)
    {
        var back = window.Desk.Remove(place.Id);
        window.Finish(T("{0} is out of your vault", place.Name), place.IsGit ? T("The site itself still knows your key.") : T("The server itself still knows your key."), new Command(T("Undo"), back, "undo"));
    }

    /// <summary>Go there. A panel comes only when something needs the person.</summary>
    public Task Go(IVisit visit)
    {
        (isOnTheWay, var panel) = (true, new VisitPanel(window, visit, Arrived, () => { isOnTheWay = false; Fill(); }));
        Fill();
        return panel.Begin();
    }

    private void Arrived(Place place)
    {
        search.Clear();
        list.ChosenId = place.Id;
        if (place.IsGit) window.Tell(Outcome.Verified, window.Desk.Now.Pc.Git ? T("Git uses it there by itself.") : T("Git on this PC doesn't ask SSH Manager yet. Settings has a switch for it."), title: place.Who.Length > 0 ? T("{0} knows you as {1}, with the key {2}", place.Name, place.Who, place.Key) : T("{0} knows your key {1}", place.Name, place.Key));
        else window.Tell(Outcome.Verified, T("Its terminal is open. Next time press Connect, or type {0} in a terminal.", place.Command), title: T("You are in {0}, with the key {1}", place.Name, place.Key));
    }
}
