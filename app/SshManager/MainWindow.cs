using System.Windows;
using System.Windows.Media.Imaging;
using Jsy.Desktop;

namespace SshManager.Window;

/// <summary>The window. It has four pages, and one thing in their place while no vault is open. The page with the key files outside the vault works without one.</summary>
public sealed class MainWindow : AppShell
{
    internal static FileKind Vaults => new(T("Vaults"), "sshvault");
    internal static FileKind KeyFiles => new(T("Key files"));

    /// <summary>The tests start the window with the same options and another folder.</summary>
    public static AppOptions Options { get; } = MakeOptions();
    private static AppOptions MakeOptions()
    {
        Romanian.Load();
        return new("SSH Manager") { Accent = Accent.Violet, From = typeof(MainWindow).Assembly,
            // With "rc" and its number, which the short form of .NET leaves out.
            Version = typeof(MainWindow).Assembly.GetCustomAttributes(false).OfType<System.Reflection.AssemblyInformationalVersionAttribute>().First().InformationalVersion };
    }

    // Loaded with the window and not with this class. The program reads the options before WPF has begun, and until then WPF knows no such address.
    private readonly BitmapFrame mark;
    private static BitmapFrame LoadMark() => BitmapFrame.Create(new Uri("pack://application:,,,/SshManager.Window;component/App.ico"));

    internal IDesk Desk { get; }
    internal ServersPage Servers { get; }
    private readonly AppStarted app;
    internal KeysPage Keys { get; }
    internal FilesPage Files { get; }
    private readonly VaultPage vault;
    private readonly Command shut;
    private readonly AppPage serversPage, keysPage, filesPage, vaultPage;
    private UIElement? walked;
    private Action? leaves;
    private readonly TypedWords typed;
    private bool asksToLeave;
    private string front = "";
    // The person looks at key files while no vault is open. The other pages have no place then.
    private bool isAside;
    // The path of the open vault, or empty.
    private string opened = "";
    // The panels that show something the desk keeps open for them, by what it is.
    private readonly Dictionary<string, SidePanel> holders = [];

    public MainWindow(AppStarted app, IDesk desk) : this(app, desk, LoadMark()) { }

    private MainWindow(AppStarted app, IDesk desk, BitmapFrame mark) : base("SSH Manager", mark)
    {
        this.mark = mark;
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(desk);
        (this.app, Desk) = (app, desk);
        Servers = new(this);
        Keys = new(this);
        Files = new(this);
        vault = new(this);
        serversPage = AddPage(T("Servers and Git"), () => Servers.Content);
        keysPage = AddPage(T("Keys"), () => Keys.Content);
        filesPage = AddPage(T("On this PC"), () => Files.Content);
        vaultPage = AddPage(T("Vault"), () => vault.Content);
        (serversPage.HelpSubject, keysPage.HelpSubject, filesPage.HelpSubject, vaultPage.HelpSubject) = ("servers", "keys", "files", "vault");
        filesPage.Opened += Files.Opened;
        filesPage.Refresh = new(T("Look again"), Files.Again, "refresh");
        Help = () => new HelpSubjects(typeof(MainWindow).Assembly);

        shut = new(T("Lock"), desk.Lock, "lock", "Ctrl+Shift+L");
        Command[] general =
        [
            shut,
            new(T("Settings"), ShowSettings, "adjustments", "Ctrl+,"),
            new(T("Help"), () => ShowHelp(), "help", "F1")
        ];
        Header.SetCommands(general);
        typed = new(this);
        HomeSign.Put(Header, () => { _ = new Command(T("To the start"), Home).Run(); });
        foreach (var command in general) Commands.Add(command);
        // Without an open vault, and on the page for them, dropped files are shown. Everywhere else they go into the vault.
        bool IsForLook() => !Desk.Now.IsOpen || Page == filesPage;
        TakeFiles(T("Take key files into the vault"), T("They stay where they are."), files => { _ = new Command(T("Take key files into the vault"), () => TakeIn(files)).Run(); }, _ => !IsForLook() && Front is null);
        TakeFiles(T("See what these files are"), T("Nothing is changed or kept."), files => { _ = new Command(T("See what these files are"), () => { ShowFiles(); return Files.Show(files); }).Run(); }, _ => IsForLook() && walked is null);
        desk.Changed += Fill;
        Closed += (_, _) => desk.Changed -= Fill;
        Fill();
    }

    /// <summary>The keys go on working without the window. Closing it hides it, and the sign beside the clock ends the app.</summary>
    public void StandBesideTheClock()
    {
        Sign = new TraySign("SSH Manager", mark, ClockMenu);
        Fill();
    }

    internal void ShowServers() => Page = serversPage;
    internal void ShowKeys() => Page = keysPage;
    internal void ShowVault() => Page = vaultPage;
    /// <summary>The key files outside the vault, also while no vault is open.</summary>
    internal void ShowFiles()
    {
        if (!Desk.Now.IsOpen)
        {
            (isAside, walked) = (true, null);
            Fill();
        }
        Page = filesPage;
    }

    /// <summary>Back to what stands in the place of the pages.</summary>
    internal void LeaveFiles()
    {
        isAside = false;
        ClosePanels();
        Fill();
    }

    internal void ShowSettings() => Open(SettingsPanel.Make(this, app));

    /// <summary>
    /// A job is done. All its panels close, also the ones that wait behind, because they show how things were before. The page says the result, so the person sees it in a narrow window too.
    /// </summary>
    internal void Finish(string title, string message, Command? action = null, Outcome outcome = Outcome.Verified)
    {
        ClosePanelsHere();
        Tell(outcome, message, action, title);
    }

    /// <summary>Those of the open page. Another page keeps its own.</summary>
    internal void ClosePanelsHere()
    {
        while (Panel is { } open)
        {
            ClosePanel();
            if (Panel == open) break;
        }
    }

    /// <summary>The desk keeps something open for this panel, for example the content of key files. It goes with the panel, unless a newer one has asked for the same since then.</summary>
    internal void GoesWith(SidePanel panel, string what, Action drop)
    {
        holders[what] = panel;
        panel.Closed += (_, _) =>
        {
            if (holders.GetValueOrDefault(what) != panel) return;
            holders.Remove(what);
            drop();
        };
    }

    /// <summary>The person types the password on the first page. Once the vault is open, it may have to ask where its keys should work.</summary>
    internal bool AsksForPc { get; set; }

    /// <summary>A step of the start that the person walked to. Null goes back to what the vault says.</summary>
    /// <param name="aside">What else goes when the person leaves this page by the name of the app, for example a code that nobody has written down.</param>
    internal void Walk(UIElement? page, Action? aside = null)
    {
        (walked, leaves) = (page, aside);
        front = "";
        Fill();
    }

    /// <summary>To the servers while a vault is open, otherwise to the start. Nothing that somebody typed goes without a question.</summary>
    private async Task Home()
    {
        if (asksToLeave) return;
        if (walked is { } page)
        {
            var aside = leaves;
            if (!typed.In(page)) Leave();
            else
            {
                // A panel has no place here. The form waits behind this page with everything in it.
                asksToLeave = true;
                Walk(new TaskPage(new Stack(new PageTitle(T("Leave this form?"), NotSaved(HomeSign.Parts<PageTitle>(page).FirstOrDefault()?.Title ?? "")),
                    new Cluster(new Command(T("Go on typing"), () => { asksToLeave = false; Walk(page, aside); }).Button(Look.Main), new Command(T("Leave the form"), () => { asksToLeave = false; Leave(); }).Button(Look.Danger)))));
            }
            void Leave()
            {
                Walk(null);
                if (Desk.Now.IsOpen) ShowServers();
                aside?.Invoke();
            }
            return;
        }
        if (Front is not null) return;
        // The pages keep their panels, as they do when somebody chooses another tab.
        if (Desk.Now.IsOpen && Page != serversPage)
        {
            ShowServers();
            return;
        }
        for (var panel = Panel; panel is not null; panel = panel.Previous)
            if (typed.In(panel))
            {
                asksToLeave = true;
                try { if (!await Ask(new ConfirmPanel(T("Leave this form?"), T("Leave the form"), NotSaved(panel.Title)) { CancelText = T("Go on typing") })) return; }
                finally { asksToLeave = false; }
                break;
            }
        if (Desk.Now.IsOpen) ClosePanelsHere();
        else LeaveFiles();

        static string NotSaved(string form) => T("What you typed in “{0}” isn't saved.", form);
    }

    /// <summary>Choose a vault file. It is opened with its password afterwards.</summary>
    internal void ChooseVault()
    {
        if (FileChoice.OpenFile("vault", Vaults, T("Choose your vault")) is { } path) Use(path);
    }

    /// <summary>A file of version 4 makes a new vault first.</summary>
    internal void Use(string path)
    {
        if (Desk.IsOldVault(path))
        {
            Walk(StartPages.OldVault(this, path));
            return;
        }
        Walk(null);
        Desk.Choose(path);
    }

    /// <param name="files">Null looks at the usual place of this account.</param>
    internal async Task TakeIn(IReadOnlyList<string>? files) => Open(KeyPanels.TakeIn(this, await Desk.Look(files)));

    /// <summary>Every key in this folder and in those inside it. Nothing enters the vault before the person says so.</summary>
    internal async Task TakeInFrom(string folder) => Open(KeyPanels.TakeIn(this, await Desk.LookInside(folder), folder: folder));

    /// <summary>Git wants to reach a site that knows none of the keys.</summary>
    internal async Task AskAbout(GitSite site, Asker asker)
    {
        if (await Questions.NoKey(site, asker).Ask() != 1) return;
        BringBack();
        Open(GitPanels.NewSite(this, site));
    }

    /// <summary>The menu of the sign beside the clock.</summary>
    internal IEnumerable<Command> ClockMenu() => Desk.Now.IsOpen
        ?
        [
            new(T("Open SSH Manager"), BringBack, "openFolder"),
            null!,
            .. Desk.Now.Places.Where(place => !place.IsGit && place.State == PlaceState.Works).OrderByDescending(place => place.Used).Take(3).Select(place => new Command(T("Connect to {0}", place.Name), () => Servers.Go(Desk.Visit(place)), "server")),
            null!,
            new(T("Lock"), Desk.Lock, "lock"),
            new(T("Quit. Keys stop until you start it again"), Quit, "close")
        ]
        : [new(T("Open the vault…"), BringBack, "vaultOpen"), null!, new(T("Quit"), Quit, "close")];

    private void Fill()
    {
        var now = Desk.Now;
        // A panel can show a passphrase or the names of the keys. Once the vault is locked, nobody reads them here.
        string path = now.IsOpen ? now.Vault!.Path : "";
        if (now.IsOpen && AsksForPc)
        {
            AsksForPc = false;
            if (walked is null && StartPages.IsNewHere(now)) walked = StartPages.NewPc(this);
        }
        if (opened.Length > 0 && opened != path)
        {
            ClosePanels();
            // A page that spoke of the open vault goes with it. After a move or with another vault the person goes on where they are.
            if (!now.IsOpen) (walked, asksToLeave) = (null, false);
        }
        opened = path;
        shut.IsHidden = !now.IsOpen;
        if (Sign is { } sign)
        {
            sign.Words = !now.IsOpen ? T("Locked") : now.WorksIn.IsEmpty ? T("The vault is open") : T("Your keys work");
            sign.State = now.IsOpen ? State.Active : null;
        }
        Header.Context = now.Vault is { } open ? new MenuButton(T("Vaults"), OtherVaults) { Content = open.Name } : null;
        // A page that stays keeps what was typed in it.
        if (now.IsOpen) isAside = false;
        bool isBeside = isAside && walked is null;
        SetPages(isBeside);
        string next = isBeside ? "" : walked is not null ? "walked" : now.Unread.Length > 0 && now.Vault is null ? "unread" : now.Vault is null ? "none" : now.Vault.Away.Length > 0 ? "away " + now.Vault.Path : now.Vault.File is VaultFile.Missing or VaultFile.Damaged ? "lost" : now.IsOpen ? "" : "locked " + now.Vault.Path;
        if (next != front || next.Length == 0)
        {
            front = next;
            Front = walked ?? (next.Length == 0 ? null : next == "unread" ? StartPages.Unread(this) : now.Vault is null ? StartPages.Welcome(this) : now.Vault.Away.Length > 0 ? StartPages.Away(this) : next == "lost" ? StartPages.Lost(this) : StartPages.Locked(this));
        }
        Servers.Fill();
        Keys.Fill();
        Files.Fill();
        vault.Fill();
    }

    private void SetPages(bool isBeside)
    {
        if (vaultPage.IsHidden == isBeside) return;
        AppPage[] others = [serversPage, keysPage, vaultPage];
        if (isBeside) Page = filesPage;
        foreach (var page in others) page.IsHidden = isBeside;
        if (!isBeside) Page = serversPage;
    }

    private IEnumerable<Command> OtherVaults() =>
    [
        .. Desk.Now.Vault?.Others.Select(path => new Command(System.IO.Path.GetFileNameWithoutExtension(path), () => { Walk(null); Desk.Choose(path); }, "vault")) ?? [],
        null!,
        new(T("Open another vault…"), ChooseVault, "vaultOpen"),
        new(T("Create a vault…"), () => Walk(StartPages.New(this)), "add"),
        new(T("Forget the other vaults…"), ForgetVaults, "delete") { IsHidden = Desk.Now.Vault?.Others is not { Length: > 0 } }
    ];

    private async Task ForgetVaults()
    {
        var others = Desk.Now.Vault!.Others;
        var panel = new ConfirmPanel(Count("Forget {0} other vault on this PC?", "Forget {0} other vaults on this PC?", others.Length), T("Forget them"), T("Then nothing here says that they were ever open.")) { HelpSubject = "vault" };
        panel.Goes([.. others.Select(path => T("The place {0} in this list", path)), T("What this PC noted for them: their names, the folders with a Git account of their own, and where their backups lie")]);
        panel.Stays(T("The vaults themselves, with every key in them"), T("Everything about {0}", Desk.Now.Vault.Name));
        if (!await Ask(panel)) return;
        Desk.ForgetOthers();
        Tell(Outcome.Verified, T("This PC knows only {0} now", Desk.Now.Vault!.Name));
    }
}
