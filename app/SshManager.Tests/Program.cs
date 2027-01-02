using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Input;
using Jsy.Desktop;
using Jsy.Desktop.Testing;
using SshManager.Window;
using SshManager.Window.Tests;
using static Jsy.Desktop.Testing.Checks;
using TunnelKind = SshManager.TunnelKind;

/// <summary>
/// Does the jobs as a person does them, or photographs the screens: pictures FOLDER [1/3 [Light,Narrow]], tour FILE [1/2], widths [1/3].
/// With "open [en|ro] [SCREEN]" a person can look around in it. Every key, server and file in there is invented, and nothing of the computer is read or changed.
/// With "real FOLDER SERVERS JOB…" it uses the delivered program in a test VM.
/// </summary>
internal static class Program
{
    private const string Pasted = "ssh -p 22 -L 8080:localhost:80 mira@203.0.113.20";

    [STAThread]
    private static int Main(string[] arguments)
    {
        // The delivered program with everything real around it.
        if (arguments is ["real", var around, var servers, .. var jobs]) return new RealJobs(around, servers).Do(jobs);
        // A person chooses something and ends the program in the same moment.
        if (arguments is ["leaves", var kept])
        {
            Invented.Ground();
            return AppStart.Run(MainWindow.Options with { DataFolder = kept, LanguageCode = "en", ShowError = Unexpected }, [], app =>
            {
                var window = new MainWindow(app, Reached.By(new Invented(Invented.Usual)));
                window.ContentRendered += (_, _) =>
                {
                    (app.Look, app.LanguageCode) = (Appearance.Dark, "ro");
                    Application.Current.Shutdown();
                };
                return window;
            });
        }
        var place = Directory.CreateTempSubdirectory();
        try
        {
            // In the order of the program: its options come first, and WPF begins after that. What needs WPF too early fails here too.
            Invented.Ground();
            var options = MainWindow.Options with { DataFolder = place.FullName, LanguageCode = "en", ShowError = Unexpected };
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var started = AppStart.Begin(app, options, [])!;
            MainWindow Window(Desk desk, TimeSpan pace = default) => new(started, Reached.By(new Invented(desk) { Pace = pace }));
            string? places = arguments is ["pictures", var there, ..] ? Path.Combine(Directory.CreateDirectory(there).FullName, "buttons.txt") : null;
            void Look(Appearance look, double text) => (started.Look, started.TextSize) = (look, text);
            var all = All((name, screen) => { if (places is not null) Buttons(places, name, screen, started.Look, started.TextSize); });
            // Names of screens in ONLY_SCREENS, with commas, take only those.
            string[] only = [.. (Environment.GetEnvironmentVariable("ONLY_SCREENS") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)];
            Pictures Screens()
            {
                var pictures = new Pictures(() => Window(Invented.Usual), Look);
                foreach (var (name, open) in all.Where(one => only.Length == 0 || only.Contains(one.Name))) pictures.Add(name, open, inEveryColour: InEveryColour.Contains(name));
                return pictures;
            }

            if (arguments is ["open", .. var wanted])
            {
                started.LanguageCode = wanted.FirstOrDefault(Lang.Known.Contains) ?? "en";
                string first = wanted.LastOrDefault(word => !Lang.Known.Contains(word)) ?? "";
                Action<Screen>? open = first.Length == 0 ? null : all.Where(one => one.Name == first).Select(one => one.Open).FirstOrDefault() ?? throw new ArgumentException($"There is no screen {first}. There are {string.Join(", ", all.Select(one => one.Name))}.");
                var window = new MainWindow(started, Reached.By(new Invented(Invented.Usual) { Pace = TimeSpan.FromSeconds(0.6) }));
                app.ShutdownMode = ShutdownMode.OnMainWindowClose;
                window.ContentRendered += (_, _) => open?.Invoke(StepsOf(window));
                return app.Run(window);
            }
            if (arguments is ["pictures", var folder, .. var how]) return Screens().Run(folder, how is [var part, ..] ? part : "1/1", how is [_, var looks, ..] ? Enum.Parse<Looks>(looks) : Looks.All, how is [_, _, var sizes] ? Enum.Parse<Sizes>(sizes) : Sizes.Usual);
            if (arguments is ["review", var to, ..])
            {
                string share = arguments.ElementAtOrDefault(2) ?? "1/1";
                int[] own = [.. share.Split('/').Select(int.Parse)];
                return Review.Take(to, share, started, all.Where(one => only.Length == 0 || only.Contains(one.Name)).Where((_, at) => at % own[1] == own[0] - 1).Select(one => (one.Name, (Func<Pictures>)(() => new Pictures(() => Window(Invented.Usual), Look)), one.Open)));
            }
#if IN_WINE
            // Wine is ready for the checks once this window has stood there with its letters.
            if (arguments is ["ready"])
            {
                var window = Window(Invented.Usual);
                window.ContentRendered += (_, _) => app.Shutdown();
                return app.Run(window);
            }
            // Every screen as a picture, without the screen of a Windows.
            if (arguments is ["drawn", var drawn, var portion])
            {
                string[] share = portion.Split('/');
                return Drawn.Run(drawn, all.Where(one => only.Length == 0 || only.Contains(one.Name)).Where((_, at) => at % int.Parse(share[1]) == int.Parse(share[0]) - 1).Select(one => (one.Name, (Func<System.Windows.Window>)(() => Window(Invented.Usual)), one.Open)), Look);
            }
#endif
            if (arguments is ["tour", var file, .. var piece1]) return Screens().Tour(file, piece1 is [var some] ? some : "1/1");
            // Romanian needs more room for most words, so a line that fits in English proves nothing for it.
            if (arguments is ["widths", .. var piece]) return Lang.Known.Sum(language =>
            {
                Console.WriteLine($"Widths in the language {started.LanguageCode = language}:");
                return Screens().Widths(piece is [var own] ? own : "1/1");
            });
            // The screens in Romanian open without a press, so they prove no way.
            int failed = Run(arguments, before: null, [.. Jobs(Window), .. VaultChecks.Jobs(Window), .. KeyScreens.Jobs(Window), .. FileScreens.Jobs(Window), .. TunnelChecks.Jobs(Window), .. Spoken.Jobs(all, () => new(started, new Invented(Invented.Usual))),
                .. Spoken.Menus(all.Where(one => Review.Menus.Contains(one.Name)), () => new(started, new Invented(Invented.Usual)))]);
            return failed + Reached.Report(arguments);
        }
        finally
        {
            // The last setting can still be on its way to the drive. An error here would also cover what the checks found, so what stays is only named.
            for (int i = 0; ; i++)
            {
                try { place.Delete(true); break; }
                catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
                {
                    if (i == 50) { Console.WriteLine($"{place.FullName} stays behind: {problem.Message}"); break; }
                    Thread.Sleep(100);
                }
            }
        }
    }

    /// <summary>The steps of a person in a window that stands already.</summary>
    internal static Screen StepsOf(System.Windows.Window window) => (Screen)Activator.CreateInstance(typeof(Screen), BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, null, [window], null)!;

    private static bool Reads(TestWindow window, string words) => Parts<System.Windows.Controls.TextBlock>(window.Window).Any(text => text.IsVisible && text.Text.Contains(words, StringComparison.Ordinal));

    private static MainWindow Of(Screen screen) => (MainWindow)screen.Window;
    private static void Show(Screen screen, Desk desk) => Reached.Behind(Of(screen).Desk).Show(desk);

    /// <summary>The name of a field. The sentence marks its letter for the keyboard, which nobody sees or hears in the name.</summary>
    internal static string Label(string text, params object?[] values) => T(text, values).Replace("_", "", StringComparison.Ordinal);

    private static void Search(Screen screen, string words)
    {
        Parts<SearchField>(screen.Window).First(field => field.IsVisible).Text = words;
        screen.Wait(100);
    }

    /// <summary>The page of the keys, where one of them lies in a file too.</summary>
    private static void ToKeys(Screen screen)
    {
        Show(screen, Invented.Hint);
        screen.Page(T("Keys"));
    }

    /// <summary>A second account for a folder, whose key GitHub doesn't know yet.</summary>
    private static void ToFolderKey(Screen screen)
    {
        var site = PlaceOf(screen, "GitHub");
        Of(screen).Open(GitPanels.Folder(Of(screen), site, GitPanels.Site(Of(screen), site), new(@"D:\Code\studio", "Mira North", "", "Home")));
        screen.Type(Label("_Email in your commits"), "mira@studio.example");
        screen.Press(T("Save changes"));
        screen.Wait(300);
    }

    private static void ToNewServer(Screen screen)
    {
        Search(screen, Pasted);
        screen.Press(T("Connect"));
        screen.Wait(300);
    }

    private static GitSite Codeberg(Screen screen) => Of(screen).Desk.Sites[^1];

    /// <summary>A question stands in the middle of the desktop, so the window goes there too.</summary>
    private static void Asks(Screen screen, Func<Task> ask)
    {
        var room = SystemParameters.WorkArea;
        (screen.Window.Left, screen.Window.Top) = (room.Left + (room.Width - screen.Window.ActualWidth) / 2, room.Top + (room.Height - screen.Window.ActualHeight) / 2);
        // Questions stand in a line and each waits a minute for its answer. One that a check left behind would hide this one now, and come to the front in the middle of a later check.
        Check(Asked.Length == 0, "A question from before is still there.");
        _ = ask();
        screen.Wait(500);
        Check(Asked is [{ IsVisible: true }], "The question doesn't show.");
    }

    /// <summary>The same question, from the menu of the key or because a program wants it.</summary>
    private static void AsksForKey(Screen screen, Asker? asker)
    {
        Show(screen, Invented.Usual);
        Of(screen).Desk.LockKey(KeyOf(screen, "Work").Id);
        screen.Page(T("Keys"));
        Asks(screen, () => Questions.Unlock(Of(screen).Desk, asker, asker is null ? "" : "web-1", "Work", KeyOf(screen, "Work").Id).Ask());
    }

    internal static System.Windows.Window[] Asked => [.. Application.Current.Windows.Cast<System.Windows.Window>().Where(window => window.GetType().Name == "QuestionWindow")];

    /// <summary>Take the question away that a screen has asked. It ignores a press that comes too early, also this one, so it is tried until it is gone.</summary>
    internal static void Unasked(Action<TimeSpan> wait)
    {
        for (int i = 0; i < 10 && Asked is [var first, ..]; i++)
        {
            wait(TimeSpan.FromMilliseconds(700));
            first.Close();
        }
        Check(Asked.Length == 0, "A question stays open.");
    }

    private static readonly Asker Shop = new("Git", @"D:\Code\shop"), Terminal = new("ssh", "Windows Terminal");
    /// <summary>The page says the result of a job, and no panel of it is open any more.</summary>
    private static void Said(TestWindow window, string title)
    {
        window.Until(() => Panel(window) is null, "A panel stayed open.");
        window.Until(() => Parts<Notice>(window.Window).Any(notice => notice.IsVisible && notice.Title == title), $"Nobody said: {title}");
    }

    private static Place PlaceOf(Screen screen, string name) => Of(screen).Desk.Now.Places.First(place => place.Name == name);
    private static KeyNow KeyOf(Screen screen, string name) => Of(screen).Desk.Now.Keys.First(key => key.Name == name);

    private static void Walk(Screen screen, Desk desk, Func<MainWindow, UIElement> page)
    {
        Show(screen, desk);
        Of(screen).Walk(page(Of(screen)));
        screen.Wait(100);
    }

    /// <summary>The first page, the page with the most controls, and the settings where the colour is chosen. They show every colour that a person can choose.</summary>
    private static readonly string[] InEveryColour = ["Servers", "Vault", "Settings"];

    /// <summary>Every screen by its name in the review, in the order in which a person meets them.</summary>
    private static List<(string Name, Action<Screen> Open)> All(Action<string, Screen> seen)
    {
        var all = new List<(string, Action<Screen>)>();
        void Add(string name, Action<Screen> open) => all.Add((name, screen =>
        {
            open(screen);
            screen.Wait(100);
            // A command that failed says so in the window. A picture of that would look like a screen of its own.
            string[] about = Lang.Say("command.failed", "\n").Split('\n');
            if (Parts<Notice>(screen.Window).FirstOrDefault(notice => notice.IsVisible && notice.Title.StartsWith(about[0], StringComparison.Ordinal) && notice.Title.EndsWith(about[1], StringComparison.Ordinal)) is { } failed) throw new InvalidOperationException(failed.Title + " " + failed.Message);
            seen(name, screen);
        }));

        // Start
        Add("Welcome", screen => Show(screen, Desk.Empty));
        Add("HomeSign", screen =>
        {
            Show(screen, Invented.NoVault);
            screen.Press(T("Look at key files on this PC"));
            screen.Wait(300);
            Keyboard.Focus(Parts<HomeSign>(Of(screen).Header).Single());
            screen.Wait(200);
        });
        Add("HomeLeave", screen =>
        {
            Show(screen, Invented.Usual);
            Of(screen).Open(ServerPanels.New(Of(screen)));
            screen.Wait(300);
            TypeHere(Of(screen).Panel!, "web-2");
            Home(screen);
        });
        Add("HomeLeaveStart", screen =>
        {
            Walk(screen, Desk.Empty, window => StartPages.New(window));
            screen.Wait(300);
            Type(Parts<SecretField>(screen.Window).First(field => field.IsVisible), "blue kettle on the roof");
            Home(screen);
        });
        Add("NewVault", screen => Walk(screen, Desk.Empty, window => StartPages.New(window)));
        Add("OldVault", screen => Walk(screen, Desk.Empty, window => StartPages.OldVault(window, @"D:\Old PC\keys.sshvault")));
        Add("OldVaultRead", screen => Walk(screen, Desk.Empty, window => StartPages.OldVaultRead(window, @"D:\Old PC\keys.sshvault", Invented.OldOne)));
        Add("FirstCode", screen => Walk(screen, Invented.Fresh, window => StartPages.FirstCode(window, Invented.CodeNumber(1), () => Task.CompletedTask)));
        Add("FoundHere", screen => Walk(screen, Invented.Fresh, window => StartPages.Found(window, Invented.OnThisPc)));
        Add("Locked", screen => Show(screen, Invented.Locked));
        Add("Forgot", screen => Walk(screen, Invented.Locked, StartPages.Forgot));
        Add("NextCode", screen => Walk(screen, Invented.Usual, window => StartPages.Code(window, Invented.CodeNumber(3))));
        Add("NeverCode", screen => Walk(screen, Invented.Locked with { Vault = Invented.Locked.Vault! with { Code = null } }, StartPages.Forgot));
        Add("NoCode", screen => { Walk(screen, Invented.Locked, StartPages.Forgot); screen.Press(T("I don't have this paper")); });
        Add("LockedWhy", screen => Show(screen, Invented.PasswordChanged));
        Add("NewPc", screen => Walk(screen, Invented.OtherPc with { IsOpen = true }, StartPages.NewPc));
        Add("VaultHere", screen => { Walk(screen, Invented.OtherPc with { IsOpen = true }, StartPages.NewPc); screen.Press(T("Use them here")); screen.Wait(300); });
        Add("DriveAway", screen => Show(screen, Invented.Locked with { Vault = Invented.Locked.Vault! with { File = VaultFile.Missing, Away = "E:", Path = @"E:\Keys\Mira's keys.jsyvault" } }));
        Add("DriveGone", screen =>
        {
            Show(screen, Invented.Locked with { Vault = Invented.Locked.Vault! with { File = VaultFile.Missing, Away = "E:", Path = @"E:\Keys\Mira's keys.jsyvault" } });
            screen.Press(T("If the drive doesn't come back"));
            screen.Wait(300);
        });
        Add("DriveStarter", screen =>
        {
            Show(screen, Invented.Usual with { Pc = Invented.Usual.Pc with { StartsWithWindows = false } });
            Reached.Behind(Of(screen).Desk).Drive = ("E:", DriveKind.Removable);
            screen.Press(T("Settings"));
            screen.Wait(300);
            Parts<System.Windows.Controls.CheckBox>(screen.Window).First(box => System.Windows.Automation.AutomationProperties.GetName(box) == T("Be ready when I sign in to Windows")).IsChecked = true;
            screen.Wait(300);
        });
        Add("VaultLost", screen => Show(screen, Invented.Of(VaultFile.Missing)));
        Add("VaultDamaged", screen => Show(screen, Invented.Of(VaultFile.Damaged)));

        // Servers and Git
        Add("Servers", _ => { });
        Add("KeyOnThisPc", screen => Show(screen, Invented.Hint));
        Add("ServersEmpty", screen => Show(screen, Invented.Fresh));
        Add("NotEverywhere", screen => Show(screen, Invented.Trouble));
        Add("NotSaved", screen => Show(screen, Invented.Forgetful));
        Add("Unread", screen => Show(screen, Invented.Unread));
        Add("LastChange", screen => Show(screen, Invented.FromBefore));
        Add("InBackup", screen => Show(screen, Invented.InBackup));
        Add("SameDrive", screen => Show(screen, Invented.SameDrive));
        Add("SecondCopy", screen => Show(screen, Invented.SecondCopy));
        Add("SaidNo", screen => Show(screen, Invented.SaidNo));
        Add("ServersMany", screen => Show(screen, Invented.Many));
        Add("NewServer", screen => Of(screen).Open(ServerPanels.New(Of(screen))));
        Add("FirstTime", ToNewServer);
        Add("NoKeyFits", screen => { ToNewServer(screen); screen.Press(T("This is my server")); screen.Wait(300); });
        Add("NoKeyYet", screen => { Show(screen, Invented.Fresh); ToNewServer(screen); screen.Press(T("This is my server")); screen.Wait(300); });
        Add("WhichKey", screen => { Search(screen, "mira@203.0.113.50"); screen.Press(T("Connect")); screen.Wait(300); screen.Press(T("This is my server")); screen.Wait(300); });
        Add("KeyByHand", screen => { ToNewServer(screen); screen.Press(T("This is my server")); screen.Wait(300); screen.Press(T("I have no password for it")); });
        Add("Connecting", screen => { Of(screen).Servers.Go(new Slow(Of(screen).Desk.Visit("mira@203.0.113.20"))); screen.Wait(900); });
        Add("ServerWorks", screen =>
        {
            ToNewServer(screen);
            screen.Press(T("This is my server"));
            screen.Wait(300);
            screen.Type(Label("_Password of {0} on this server", "mira"), Invented.Password);
            screen.Press(T("Put the key there and connect"));
            screen.Wait(500);
        });
        Add("OpensMore", screen =>
        {
            Search(screen, "anna@203.0.113.30");
            screen.Press(T("Connect"));
            screen.Wait(300);
            screen.Press(T("This is my server"));
            screen.Wait(300);
            screen.Type(Label("_Password of {0} on this server", "anna"), Invented.Password);
            screen.Press(T("Put the key there and connect"));
            screen.Wait(500);
        });
        Add("NoAnswer", screen => { Search(screen, "mira@198.51.100.99"); screen.Press(T("Connect")); screen.Wait(300); });
        Add("HungUp", screen => { Search(screen, "mira@198.51.100.98"); screen.Press(T("Connect")); screen.Wait(300); });
        Add("LoginTests", screen => { Show(screen, Invented.Stopped); Of(screen).Open(ServerPanels.Test(Of(screen), Of(screen).Desk.Now.Places)); screen.Wait(400); });
        Add("LoginTest", screen => { Of(screen).Open(ServerPanels.Test(Of(screen), [PlaceOf(screen, "web-1")])); screen.Wait(300); });
        Add("NotConnected", screen => { Search(screen, "mira@198.51.100.97"); screen.Press(T("Connect")); screen.Wait(300); });
        Add("ServerChanged", screen => { Show(screen, Invented.Stopped); screen.Press(T("See why")); screen.Wait(300); });
        Add("Server", screen => Of(screen).Open(ServerPanels.Details(Of(screen), PlaceOf(screen, "web-1"))));
        Add("GitSite", screen => { screen.Window.Activate(); Of(screen).Open(GitPanels.Site(Of(screen), PlaceOf(screen, "GitHub"))); });
        Add("SiteFolders", screen => { Of(screen).Open(GitPanels.Site(Of(screen), PlaceOf(screen, "GitHub"))); screen.Wait(300); });
        Add("SiteFolderWay", screen => { Of(screen).Open(GitPanels.Site(Of(screen), PlaceOf(screen, "GitHub"))); screen.Wait(300); screen.Press(@"D:\Code\notes"); screen.Wait(300); });
        Add("GitFolder", screen => { Of(screen).Open(GitPanels.Site(Of(screen), PlaceOf(screen, "GitHub"))); screen.Press(T("Add a folder")); });
        Add("GitFolderKey", ToFolderKey);
        Add("GitFolderWorks", screen =>
        {
            ToFolderKey(screen);
            Reached.Behind(Of(screen).Desk).IsKeySaved = true;
            screen.Press(T("Copy the key and open {0}", "GitHub"));
            screen.Wait(100);
            screen.Press(T("Look again"));
            screen.Wait(300);
        });
        Add("KeyPassphrase", screen => { ToKeys(screen); Of(screen).Open(KeyPanels.Passphrase(Of(screen), KeyOf(screen, "Work"), Invented.Passphrase)); });
        Add("AddMenu", screen => { screen.Press(T("Add")); screen.Wait(300); });
        Add("ServerMenu", screen => { screen.Press(T("More for {0}", "web-1")); screen.Wait(300); });
        Add("GitAdd", screen => Of(screen).Open(GitPanels.NewSite(Of(screen), null)));
        Add("SiteKeyForMe", screen => { Show(screen, Invented.Usual); Reached.Behind(Of(screen).Desk).IsRegistered = true; Of(screen).Open(GitPanels.NewSite(Of(screen), Reached.Behind(Of(screen).Desk).Sites[0])); });
        Add("SiteSignIn", screen => Of(screen).Open(GitPanels.SignIn(Of(screen), "GitHub", null, null, Reached.Behind(Of(screen).Desk).Sites[0])));
        Add("SiteKeyThere", screen => Of(screen).Open(GitPanels.KeyThere(Of(screen), "GitHub", "mira-north", true)));
        Add("GitNew", screen => Of(screen).Open(GitPanels.NewSite(Of(screen), Codeberg(screen))));

        // Keys
        Add("Keys", ToKeys);
        Add("KeysEmpty", screen => { Show(screen, Invented.Fresh); screen.Page(T("Keys")); });
        Add("Key", screen => { ToKeys(screen); Of(screen).Open(KeyPanels.Details(Of(screen), KeyOf(screen, "Home"))); });
        Add("NewKey", screen => { ToKeys(screen); screen.Press(T("New key")); });
        Add("NewKeyKinds", screen =>
        {
            ToKeys(screen);
            screen.Press(T("New key"));
            screen.Wait(200);
            Parts<Summary>(screen.Window).First(part => part.IsVisible).IsOpen = true;
            screen.Wait(100);
            Parts<System.Windows.Controls.RadioButton>(screen.Window).First(pick => System.Windows.Automation.AutomationProperties.GetName(pick) == "ECDSA").IsChecked = true;
            screen.Wait(100);
            Parts<Picker<int>>(screen.Window).Last(pick => pick.IsVisible).BringIntoView();
        });
        Add("NewKeyOpen", screen => { ToKeys(screen); screen.Press(T("New key")); screen.Wait(200); Parts<System.Windows.Controls.CheckBox>(screen.Window).First(box => box.IsVisible && System.Windows.Automation.AutomationProperties.GetName(box) == T("No passphrase")).IsChecked = true; });
        Add("TakeIn", screen => { ToKeys(screen); Of(screen).Open(KeyPanels.TakeIn(Of(screen), Invented.Dropped)); });
        Add("KeyMenu", screen => { ToKeys(screen); screen.Press(T("More for {0}", "Work")); screen.Wait(300); });
        Add("ServersTunnels", screen => Show(screen, Invented.WithTunnels));
        Add("TunnelNew", screen => { Show(screen, Invented.WithTunnels); Of(screen).Open(TunnelPanels.New(Of(screen), TunnelKind.ToThere)); });
        Add("TunnelNewMine", screen => { Show(screen, Invented.WithTunnels); Of(screen).Open(TunnelPanels.New(Of(screen), TunnelKind.FromHere)); });
        Add("TunnelRuns", screen => { Show(screen, Invented.WithTunnels); Of(screen).Open(TunnelPanels.Details(Of(screen), Invented.WithTunnels.Tunnels[0])); });
        Add("TunnelStopped", screen => { Show(screen, Invented.WithTunnels); Of(screen).Open(TunnelPanels.Details(Of(screen), Invented.WithTunnels.Tunnels[2])); });
        Add("TunnelMenu", screen => { Show(screen, Invented.WithTunnels); screen.Wait(300); screen.Press(T("More for {0}", "Shop database")); screen.Wait(300); });
        Add("KeyForGit", screen => { ToKeys(screen); Of(screen).Open(GitUse.Make(Of(screen), KeyOf(screen, "Work"), true)); });
        Add("KeyForGitOff", screen => { Show(screen, Invented.GitOff); screen.Page(T("Keys")); Of(screen).Open(GitUse.Make(Of(screen), KeyOf(screen, "Work"), true)); });
        Add("KeyForGitWorks", screen => { ToKeys(screen); Of(screen).Open(GitUse.Make(Of(screen), KeyOf(screen, "GitHub"), true)); screen.Press(T("Save and try it")); screen.Wait(600); });
        Add("KeyRemoved", screen => { ToKeys(screen); _ = KeyPanels.Remove(Of(screen), KeyOf(screen, "Work")); screen.Wait(300); });
        Add("GetFiles", screen => { ToKeys(screen); Of(screen).Open(KeyPanels.GetFiles(Of(screen), KeyOf(screen, "Work"))); });
        Add("KeyLocked", screen => { Show(screen, Invented.Usual); Of(screen).Desk.LockKey(KeyOf(screen, "Work").Id); screen.Page(T("Keys")); screen.Wait(200); screen.Press(T("More for {0}", "Work")); screen.Wait(300); });
        Add("KeyUnlock", screen => AsksForKey(screen, null));
        Add("KeyWritten", screen =>
        {
            ToKeys(screen);
            Of(screen).Open(KeyPanels.GetFiles(Of(screen), KeyOf(screen, "Work")));
            screen.Type(Label("_Folder"), @"D:\Keys");
            screen.Type(Label("_Password of the vault {0}", "Mira's keys"), Invented.Password);
            screen.Press(T("Save the key there"));
            screen.Wait(300);
        });
        Add("FilesGone", screen => { Show(screen, Invented.Hint); screen.Press(T("Keep them only in the vault…")); screen.Wait(100); screen.Press(T("Delete the files")); screen.Wait(300); });
        Add("PutAway", screen => { Show(screen, Invented.Hint); screen.Press(T("Keep them only in the vault…")); });
        Add("RemoveKey", screen => { Show(screen, Invented.NoBackup); screen.Page(T("Keys")); _ = KeyPanels.Remove(Of(screen), KeyOf(screen, "Work")); });

        // Small windows
        // No window of the app comes, only the question.
        Add("AskClosed", screen => { Show(screen, Invented.Locked); ((UIElement)Of(screen).Content).Opacity = 0; Asks(screen, () => Questions.Locked(Of(screen).Desk, new(null, "Ubuntu"), "web-1", "Work", wasClosed: true).Ask()); });
        Add("AskClosedSign", screen => { Show(screen, Invented.Locked); ((UIElement)Of(screen).Content).Opacity = 0; Asks(screen, () => Questions.Locked(Of(screen).Desk, Shop, "", "Work", wasClosed: true).Ask()); });
        Add("SettingsStarts", screen => { screen.Press(T("Settings")); screen.Wait(300); Parts<System.Windows.Controls.CheckBox>(screen.Window).First(box => System.Windows.Automation.AutomationProperties.GetName(box) == T("Start when a key is needed")).BringIntoView(new Rect(0, 0, 10, 160)); screen.Wait(200); });
        Add("AskLocked", screen => { Show(screen, Invented.Locked); Asks(screen, () => Questions.Locked(Of(screen).Desk, Shop, "GitHub", "GitHub").Ask()); });
        Add("AskKeyLocked", screen => AsksForKey(screen, Terminal));
        Add("AskNoKey", screen => Asks(screen, () => Of(screen).AskAbout(Codeberg(screen), Shop)));
        Add("AskPassphrase", screen => Asks(screen, () => Questions.Passphrase("Work", Terminal, "web-1", (_, _) => Task.FromResult(false)).Ask()));
        Add("AskProof", screen => Asks(screen, () => Questions.Passphrase("Work", new("SSH Manager", ""), null, (_, _) => Task.FromResult(false)).Ask()));
        Add("AskOther", screen => Asks(screen, () => Questions.Use("Home", new(null, "Ubuntu"), T("a server that isn't in your list"), Invented.PasteOfRsa, WhyAsked.NotInList, mayStay: true).Question.Ask()));
        Add("AskEachTime", screen => Asks(screen, () => Questions.Use("Home", Terminal, "home-server", "", WhyAsked.EachTime, mayStay: true).Question.Ask()));
        Add("AskHandedOn", screen => Asks(screen, () => Questions.Use("Work", Terminal, "web-1", "", WhyAsked.HandedOn, mayStay: false).Question.Ask()));
        Add("AskSign", screen => Asks(screen, () => Questions.Sign("GitHub", Shop, "Mira North", WhyAsked.FirstSignature).Ask()));
        Add("AskSignEachTime", screen => Asks(screen, () => Questions.Sign("Work", Shop, "Mira North", WhyAsked.EachTime).Ask()));
        Add("ClockMenu", ClockMenu);

        // Key files outside the vault, and the logins of a Linux
        foreach (var (name, open) in KeyScreens.All().Concat(FileScreens.All())) Add(name, open);

        // The vault
        Add("VaultsMenu", screen => { screen.Press(T("Vaults")); screen.Wait(300); });
        Add("Vault", screen => screen.Page(T("Vault")));
        Add("NewPassword", screen => { screen.Page(T("Vault")); screen.Press(T("Change")); });
        Add("MakeCode", screen => { screen.Page(T("Vault")); screen.Press(T("Replace")); });
        Add("Code", screen => { screen.Page(T("Vault")); Of(screen).Open(VaultPanels.Code(Of(screen), Invented.CodeNumber(3), T("Your new password works"), T("Go on without a code"))); screen.Press(Lang.Say("paper.show")); });
        Add("OldBackups", screen => { Show(screen, Invented.NewWords); screen.Page(T("Vault")); screen.Press(T("Delete…")); screen.Wait(300); });
        Add("EndCode", screen => { screen.Page(T("Vault")); screen.Press(T("Remove")); });
        Add("Backup", screen => { Show(screen, Invented.Usual with { Vault = Invented.Usual.Vault! with { Backup = null } }); screen.Page(T("Vault")); screen.Press(T("Back up…")); });
        Add("BackupFailed", screen => { Show(screen, Invented.NoBackup); screen.Page(T("Vault")); });
        Add("BackupWaits", screen => { Show(screen, Invented.Away); screen.Page(T("Vault")); });
        Add("BringBack", screen => { screen.Page(T("Vault")); screen.Press(T("Bring something back…")); screen.Wait(300); });
        Add("BringBackOld", screen =>
        {
            Show(screen, Invented.NewWords);
            screen.Page(T("Vault"));
            screen.Press(T("Bring something back…"));
            screen.Wait(300);
            Parts<Picker<string>>(screen.Window).First(field => field.IsVisible).Choose(Of(screen).Desk.Now.Vault!.OldBackups[0].Path);
            screen.Wait(300);
        });
        Add("BackupSameDrive", screen => { Show(screen, Invented.SameDrive); screen.Page(T("Vault")); });
        Add("TwoVersions", screen => { Show(screen, Invented.Twice); screen.Press(T("Choose one…")); });
        Add("VaultGone", screen => Show(screen, Invented.Of(VaultFile.GoneWhileOpen)));
        Add("Uses", screen => { Show(screen, Invented.Stopped); screen.Page(T("Vault")); Of(screen).Open(VaultPanels.Uses(Of(screen))); });

        // Settings and help
        Add("Settings", screen => { screen.Press(T("Settings")); screen.Wait(300); });
        Add("LinuxNo", screen => { screen.Press(T("Settings")); screen.Wait(300); Of(screen).Open(LinuxPanels.No(Of(screen), Of(screen).Desk.Now.Pc.Linux[1])); });
        foreach (var needs in new[] { LinuxNeeds.Ssh, LinuxNeeds.Way, LinuxNeeds.Answer }) Add("LinuxNo" + needs, screen => { screen.Press(T("Settings")); screen.Wait(300); Of(screen).Open(LinuxPanels.No(Of(screen), Invented.Not(needs))); });
        Add("Help", screen => { Of(screen).ShowHelp("start"); screen.Wait(300); });
        return all;
    }

    /// <summary>The menu that the sign beside the clock opens, at its place on the desktop. The sign itself belongs to Windows. A picture reaches 30 below the window, so it ends above the taskbar.</summary>
    private static void ClockMenu(Screen screen)
    {
        var room = SystemParameters.WorkArea;
        (screen.Window.Left, screen.Window.Top) = (room.Right - screen.Window.ActualWidth - 20, room.Bottom - screen.Window.ActualHeight - 30);
        var menu = new System.Windows.Controls.ContextMenu { PlacementTarget = screen.Window, Placement = System.Windows.Controls.Primitives.PlacementMode.AbsolutePoint, HorizontalOffset = room.Right - 30, VerticalOffset = room.Bottom - 330 };
        foreach (var item in MenuButton.Items(Of(screen).ClockMenu(), screen.Window)) menu.Items.Add(item);
        menu.IsOpen = true;
        screen.Wait(300);
    }

    /// <summary>A way whose first step takes longer than anybody waits for a picture.</summary>
    private sealed class Slow(IVisit visit) : IVisit
    {
        public string Address => visit.Address;
        public string NewName => visit.NewName;
        public async Task<VisitStep> Go(CancellationToken stop) { await Task.Delay(Timeout.Infinite, stop); return await visit.Go(stop); }
        public Task<System.Collections.Immutable.ImmutableArray<ServerKey>> OtherKeys(CancellationToken stop) => visit.OtherKeys(stop);
        public Task<VisitStep> Trust(ServerKey key, CancellationToken stop) => visit.Trust(key, stop);
        public Task<VisitStep> TryKey(string key, CancellationToken stop) => visit.TryKey(key, stop);
        public Task<VisitStep?> PutKey(SshManager.Secret password, string key, string name, CancellationToken stop) => visit.PutKey(password, key, name, stop);
        public Task<VisitStep> PutKeyForAll(CancellationToken stop) => visit.PutKeyForAll(stop);
        public void KeepForLater(string key, string name) => visit.KeepForLater(key, name);
        public void Dispose() => visit.Dispose();
    }

    /// <summary>Where each button stands in its picture, for the links of the review. The picture begins 20 left of the window and above it.</summary>
    private static void Buttons(string file, string name, Screen screen, Appearance look, double text)
    {
        var corner = screen.Window.PointToScreen(new Point(-20, -20));
        double left = Math.Max(0, corner.X), top = Math.Max(0, corner.Y);
        var end = screen.Window.PointToScreen(new Point(screen.Window.ActualWidth + 20, screen.Window.ActualHeight + 30));
        // An open menu or question lies above the window, so only what stands in it can be pressed.
        var menu = PresentationSource.CurrentSources.OfType<System.Windows.Interop.HwndSource>().Where(source => source.RootVisual is not System.Windows.Window).SelectMany(source => Parts<System.Windows.Controls.MenuItem>(source.RootVisual)).Where(item => item.IsVisible).ToArray();
        var windows = Application.Current.Windows.Cast<System.Windows.Window>().Where(window => window.IsVisible).ToArray();
        System.Windows.Window[] inFront = windows.Length > 1 ? [.. windows.Where(window => window != screen.Window)] : windows;
        // The tabs lead to pages, and the name in a row leads to its details.
        FrameworkElement[] places = menu.Length > 0 ? menu : [.. inFront.SelectMany(Parts<System.Windows.Controls.Primitives.ButtonBase>), .. inFront.SelectMany(Parts<System.Windows.Controls.TabItem>), .. inFront.SelectMany(Parts<System.Windows.Controls.ListBoxItem>).Where(item => item.GetType() == typeof(System.Windows.Controls.ListBoxItem)), .. inFront.SelectMany(Parts<RecordTitle>)];
        foreach (var part in places.Where(part => part.IsVisible && part.IsEnabled && part.ActualWidth > 0))
        {
            object? content = part switch { RecordTitle row => "row:" + row.Title, System.Windows.Controls.HeaderedItemsControl item => item.Header, System.Windows.Controls.HeaderedContentControl tab => tab.Header, System.Windows.Controls.ContentControl other => other.Content, _ => null };
            string words = part is not RecordTitle && System.Windows.Automation.AutomationProperties.GetName(part) is { Length: > 0 } said ? said : content as string ?? Parts<System.Windows.Controls.TextBlock>(part).Select(own => own.Text).FirstOrDefault(own => own.Length > 0) ?? "";
            if (words.Length == 0) continue;
            Point from = part.PointToScreen(new(0, 0)), to = part.PointToScreen(new(part.ActualWidth, part.ActualHeight));
            double Share(double value, double begin, double whole) => Math.Round(100 * (value - begin) / whole, 2);
            double width = end.X - left, height = end.Y - top;
            File.AppendAllText(file, string.Join('\t', name, look, text.ToString(System.Globalization.CultureInfo.InvariantCulture), (int)width, (int)height, words.Replace('\n', ' '), Share(from.X, left, width), Share(from.Y, top, height), Share(to.X, from.X, width), Share(to.Y, from.Y, height)) + "\n");
        }
    }

    private static (string, Action)[] Jobs(Func<Desk, TimeSpan, MainWindow> make) =>
    [
        ("A choice right before the end of the program is on the drive", () =>
        {
            var folder = Directory.CreateTempSubdirectory();
            try
            {
                using var other = System.Diagnostics.Process.Start(Environment.ProcessPath!, ["leaves", folder.FullName]);
                if (!other.WaitForExit(TimeSpan.FromSeconds(60))) { other.Kill(); Check(false, "The program did not end within a minute."); }
                Equal(0, other.ExitCode, "The program ended badly");
                string file = Path.Combine(folder.FullName, "settings.json");
                Check(File.Exists(file), "No setting was written.");
                using var there = System.Text.Json.JsonDocument.Parse(File.ReadAllText(file));
                Equal(("Dark", "ro"), (there.RootElement.GetProperty("look").GetString(), there.RootElement.GetProperty("language").GetString()), "The last choice is lost");
            }
            finally { folder.Delete(true); }
        }),
        ("A pasted line leads to a new server, and the next time one press is enough", () =>
        {
            using var window = new TestWindow(make(Invented.Usual, default));
            var desk = ((MainWindow)window.Window).Desk;
            var search = Parts<SearchField>(window.Window).First(field => field.IsVisible);
            window.Click(search);
            search.Text = Pasted;
            window.Press(Key.Enter);
            window.Until(() => Panel(window)?.Title == "Is this your server?", "Nobody asked about the new server.");
            window.Invoke("This is my server");
            window.Until(() => WantsKey(window), "The way did not go on after the server was accepted.");
            Check(!desk.Now.Places.Any(known => known.Name == "web-2"), "The server was kept before the person agreed.");
            Write(window, "wrong");
            window.Invoke("Put the key there and connect");
            Check(WantsKey(window), "A wrong password must leave the person where they are.");
            Write(window, Invented.Password);
            window.Invoke("Put the key there and connect");
            window.Until(() => Panel(window) is null, "The panel did not close.");
            Equal("Home", desk.Now.Places.Single(known => known.Name == "web-2").Key, "The server has another key than the chosen one");
        }),
        ("The server knows one of the keys, and it sees only the chosen one", () =>
        {
            using var window = new TestWindow(make(Invented.Usual, default));
            var desk = ((MainWindow)window.Window).Desk;
            var search = Parts<SearchField>(window.Window).First(field => field.IsVisible);
            window.Click(search);
            search.Text = "mira@203.0.113.50";
            window.Press(Key.Enter);
            window.Until(() => Panel(window)?.Title == "Is this your server?", "Nobody asked about the new server.");
            window.Invoke("This is my server");
            window.Until(() => Panel(window)?.Title == "Which key opens it?", "The person can't choose a key that the server knows.");
            void Take(string key) => Parts<Picker<string>>(Panel(window)!).First(field => field.IsVisible).Choose(key);
            Take("Home");
            window.Invoke("Try this key");
            window.Until(() => WantsKey(window), "A key that the server refused was taken.");
            Check(!desk.Now.Places.Any(known => known.Who == "mira@203.0.113.50"), "The server is in the list before a key opened it.");
            window.Invoke("It knows another one of my keys");
            Take("Work");
            window.Invoke("Try this key");
            window.Until(() => Panel(window) is null, "The panel did not close.");
            Equal("Work", desk.Now.Places.Single(known => known.Who == "mira@203.0.113.50").Key, "The server has another key than the chosen one");
        }),
        ("A second copy of the vault is put together, or left alone", () =>
        {
            using var window = new TestWindow(make(Invented.SecondCopy, default));
            var desk = ((MainWindow)window.Window).Desk;
            bool Asks() => Parts<Notice>(window.Window).Any(notice => notice.IsVisible && notice.Title == "There is a second copy of your vault");
            Check(Asks(), "Nobody says that there is a second copy.");
            window.Invoke("Put both together");
            window.Until(() => desk.Now.Vault!.Copies.IsEmpty && !Asks(), "The copy was not taken in.");
            Reached.Behind(desk).Show(Invented.SecondCopy);
            window.Until(Asks, "The next copy is not named.");
            window.Invoke("Leave it");
            window.Until(() => !Asks(), "The notice stays although the person left it.");
            Check(!desk.Now.Vault!.Copies.IsEmpty, "Leaving the copy took it in.");
        }),
        ("Add leads to a new server too, and a known one is no new one", () =>
        {
            using var window = new TestWindow(make(Invented.Usual, default));
            var main = (MainWindow)window.Window;
            void Go(string address)
            {
                main.Open(ServerPanels.New(main));
                window.Render();
                ((System.Windows.Controls.TextBox)Parts<Field>(Panel(window)!).First(field => field.IsVisible).Input).Text = address;
                Parts<System.Windows.Controls.Button>(Panel(window)!).First(button => button.IsVisible && button.Content as string == "Connect").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            }
            Go("two words");
            window.Wait(TimeSpan.FromMilliseconds(100));
            Equal("A new server", Panel(window)?.Title, "Something that is no address was taken");
            Go(Pasted);
            window.Until(() => Panel(window)?.Title == "Is this your server?", "Nobody asked about the new server.");
            window.Press(Key.Escape);
            Go("mira@192.168.1.20");
            window.Until(() => Panel(window) is null, "The known server was asked about.");
            Equal(Invented.Usual.Places.Length, main.Desk.Now.Places.Length, "The known server is in the list twice");
        }),
        ("A server that was installed again gets the key once more", () =>
        {
            using var window = new TestWindow(make(Invented.Stopped, default));
            var main = (MainWindow)window.Window;
            window.Invoke("See why");
            window.Until(() => Panel(window)?.Title == "Another server key", "The other server key was not shown.");
            window.Toggle("I installed this server again myself");
            window.Invoke("Trust the new key");
            window.Until(() => WantsKey(window), "Nobody said that the new server doesn't know the key.");
            Write(window, Invented.Password);
            window.Invoke("Put the key there and connect");
            window.Until(() => Panel(window) is null, "The panel did not close.");
            Check(main.Desk.Now.Places.Single(place => place.Name == "backup") is { State: PlaceState.Works, Id: "backup" }, "The server is not the one from before.");
        }),
        ("Old backups go only when a newer one is there", () =>
        {
            using var window = new TestWindow(make(Invented.NewWords with { Vault = Invented.NewWords.Vault! with { Backup = Invented.Usual.Vault!.Backup } }, default));
            var main = (MainWindow)window.Window;
            main.ShowVault();
            window.Render();
            window.Invoke("Delete…");
            window.Until(() => Panel(window)?.Title == "Back up", "The old backups could go although no other one is there.");
            window.Press(Key.Escape);
            Reached.Behind(main.Desk).Show(Invented.NewWords);
            window.Render();
            window.Invoke("Delete…");
            window.Until(() => Panel(window) is ConfirmPanel, "Nobody asked before the backups go.");
            Check(Parts<System.Windows.Controls.TextBlock>(Panel(window)!).Any(text => text.Text.Contains("Studio", StringComparison.Ordinal)), "Nobody said what goes with them.");
            window.Invoke("Delete the backups");
            window.Until(() => main.Desk.Now.Vault!.OldBackups.IsEmpty, "The old backups are still there.");
        }),
        ("A vault from a stick gets a place on the PC, and the stick stays the backup", () =>
        {
            using var window = new TestWindow(make(Invented.OtherPc, default));
            var main = (MainWindow)window.Window;
            Write(window, Invented.Password);
            window.Invoke("Open the vault");
            window.Until(() => Parts<System.Windows.Controls.CheckBox>(window.Window).Any(tick => tick.IsVisible && System.Windows.Automation.AutomationProperties.GetName(tick) == "Keep the vault on this PC"), "Nobody said where the vault lies.");
            window.Invoke("Use them here");
            window.Until(() => main.Front is null, "The first page did not open.");
            Check(Parts<Notice>(window.Window).Any(notice => notice.IsVisible && notice.Title == "Your vault is on this PC now"), "Nobody said that the vault lies here now.");
            Equal(@"D:\Vaults\Mira's keys.sshvault", main.Desk.Now.Vault!.Path, "The vault still lies on the stick, or it lost its name");
            Equal(@"E:\Backups", main.Desk.Now.Vault.Backup?.Folder, "The stick is not the backup");
        }),
        ("The page for a new PC comes with the open vault and closes nothing later", () =>
        {
            using var window = new TestWindow(make(Invented.NotHere, default));
            var main = (MainWindow)window.Window;
            var end = new TaskCompletionSource();
            Reached.Behind(main.Desk).StillLooks = end;
            Write(window, Invented.Password);
            window.Invoke("Open the vault");
            window.Until(() => main.Desk.Now.IsOpen, "The vault did not open.");
            window.Until(() => Reads(window, "Use your keys on this PC"), "The page waits until the desk has looked at everything.");
            main.ShowSettings();
            window.Until(() => Panel(window)?.Title == "Settings", "The settings did not open.");
            end.SetResult();
            window.Wait(TimeSpan.FromMilliseconds(300));
            Check(Panel(window)?.Title == "Settings", "The panel was closed when the desk had looked at everything.");
        }),
        ("Only look into the vault counts at the next opening too", () =>
        {
            using var window = new TestWindow(make(Invented.NotHere, default));
            var main = (MainWindow)window.Window;
            Write(window, Invented.Password);
            window.Invoke("Open the vault");
            window.Until(() => Reads(window, "Use your keys on this PC"), "Nobody asked where the keys should work.");
            window.Invoke("Only look into the vault");
            window.Until(() => main.Front is null, "The first page did not open.");
            Check(Reads(window, "Your keys don't work on this PC yet"), "Nothing shows the way back.");
            main.Desk.Lock();
            window.Until(() => main.Front is not null, "The vault was not locked.");
            Write(window, Invented.Password);
            window.Invoke("Open the vault");
            window.Until(() => main.Desk.Now.IsOpen, "The vault did not open again.");
            window.Wait(TimeSpan.FromMilliseconds(300));
            Check(main.Front is null, "The same page came again.");
        }),
        ("Stopping on the way keeps nothing", () =>
        {
            using var window = new TestWindow(make(Invented.Usual, TimeSpan.FromSeconds(30)));
            var desk = ((MainWindow)window.Window).Desk;
            Parts<SearchField>(window.Window).First(field => field.IsVisible).Text = "mira@203.0.113.20";
            window.Invoke("Connect");
            window.Until(() => Panel(window) is not null, "Nothing shows that it is connecting.");
            window.Invoke("Stop");
            window.Until(() => Panel(window) is null, "The panel did not close.");
            Equal(Invented.Usual.Places.Length, desk.Now.Places.Length, "Something was kept");
        }),
        ("A key that opens every administrator goes to a Windows server only after a yes", () =>
        {
            using var window = new TestWindow(make(Invented.Usual, default));
            var desk = ((MainWindow)window.Window).Desk;
            Parts<SearchField>(window.Window).First(field => field.IsVisible).Text = "anna@203.0.113.30";
            window.Invoke("Connect");
            window.Until(() => Panel(window)?.Title == "Is this your server?", "Nobody asked about the new server.");
            window.Invoke("This is my server");
            window.Until(() => WantsKey(window), "The way did not go on after the server was accepted.");
            Write(window, Invented.Password);
            window.Invoke("Put the key there and connect");
            window.Until(() => Panel(window)?.Title == "This key would open more", "Nobody said what the key would open.");
            Check(desk.Now.Places.Length == Invented.Usual.Places.Length, "The server was kept before the person agreed.");
            window.Invoke("Put the key there anyway");
            window.Until(() => Panel(window) is null, "The panel did not close.");
            Check(desk.Now.Places.Any(known => known.Who == "anna@203.0.113.30"), "The server is not in the list.");
        }),
        ("A server that ends the connection at once is no silent one", () =>
        {
            using var window = new TestWindow(make(Invented.Usual, default));
            Parts<SearchField>(window.Window).First(field => field.IsVisible).Text = "mira@198.51.100.98";
            window.Invoke("Connect");
            window.Until(() => Panel(window)?.Title == "198.51.100.98 ended the connection", "Nobody said what happened.");
            Check(Parts<System.Windows.Controls.TextBlock>(Panel(window)!).Any(text => text.IsVisible && text.Text.Contains("works again by itself", StringComparison.Ordinal)), "Nobody said that it passes.");
        }),
        ("A server that doesn't answer yet can wait in the list", () =>
        {
            using var window = new TestWindow(make(Invented.Usual, default));
            var desk = ((MainWindow)window.Window).Desk;
            Parts<SearchField>(window.Window).First(field => field.IsVisible).Text = "mira@198.51.100.99";
            window.Invoke("Connect");
            window.Until(() => Panel(window)?.Title == "198.51.100.99 doesn't answer", "Nobody said that it is silent.");
            Check(desk.Now.Places.Length == Invented.Usual.Places.Length, "The server was kept before the person agreed.");
            window.Invoke("Keep it in my list");
            window.Until(() => Panel(window) is null, "The panel did not close.");
            var kept = desk.Now.Places.Single(place => place.Name == "web-3");
            Equal((PlaceState.NotTried, ""), (kept.State, kept.Key), "The list says more about it than anybody knows");
        }),
        ("All logins are tested without a question, and closing the panel ends it", () =>
        {
            var slow = Invented.Stopped with { Places = [.. Invented.Stopped.Places, .. Enumerable.Range(1, 9).Select(i => new Place("x" + i, "rack-" + i, "ops@rack" + i, i == 3 ? "" : "Work", PlaceState.NotTried, null, "ssh rack-" + i))] };
            using var window = new TestWindow(make(slow, TimeSpan.FromMilliseconds(250)));
            var desk = Reached.Behind(((MainWindow)window.Window).Desk);
            window.Invoke("Test all logins");
            PanelLine[] Lines() => [.. Parts<PanelLine>(Panel(window)!).Where(line => line.IsVisible)];
            window.Until(() => Lines().Length == 13 && Lines().All(line => line.DetailState is not null), "Not every server got an answer.");
            Check(desk.TriedAtOnce is > 1 and <= 6, $"{desk.TriedAtOnce} logins were tried at the same time.");
            Equal("backup, rack-3", string.Join(", ", Lines().Where(line => line.DetailState == State.Caution).Select(line => line.Title).Order()), "Another server needs the person");
            Check(Parts<System.Windows.Controls.TextBlock>(Panel(window)!).Any(text => text.IsVisible && text.Text == "Everything works except backup and rack-3."), "Nobody said what doesn't work.");
            // No answer comes before the panel closes, also on a busy PC.
            desk.Pace = TimeSpan.FromMinutes(5);
            window.Invoke("Test again");
            window.Until(() => Lines().Any(line => line.DetailState is null), "Nothing began again.");
            window.Invoke("Close");
            window.Until(() => desk.EndedTrying, "The logins went on without anybody who waits for them.");
        }),
        ("A way that can't be gone says why, and the page is free again", () =>
        {
            using var window = new TestWindow(make(Invented.Usual, default));
            var search = Parts<SearchField>(window.Window).First(field => field.IsVisible);
            search.Text = "mira@198.51.100.97";
            window.Until(() => Parts<System.Windows.Controls.Button>(window.Window).Any(button => button.IsVisible && button.Content as string == "Connect"), "There is no way to connect.");
            search.Focus();
            window.Press(Key.Enter);
            window.Until(() => Panel(window)?.Title == "You are not connected to 198.51.100.97", "Nobody said that the way ended.");
            Check(Parts<System.Windows.Controls.TextBlock>(Panel(window)!).Any(text => text.IsVisible && text.Text.Contains("Connect to nas first", StringComparison.Ordinal)), "Nobody said why.");
            window.Invoke("Close");
            window.Until(() => Panel(window) is null, "The panel stayed.");
            search.Text = "web";
            window.Until(() => Parts<RecordTitle>(window.Window).Count(row => row.IsVisible) == 1, "The search finds nothing any more.");
        }),
        ("Another server key leads nowhere without a comparison", () =>
        {
            using var window = new TestWindow(make(Invented.Stopped, default));
            window.Invoke("See why");
            window.Until(() => Panel(window)?.Title == "Another server key", "The other server key was not shown.");
            var trust = Parts<System.Windows.Controls.Button>(window.Window).First(button => button.Content as string == "Trust the new key");
            Check(!trust.IsEnabled, "The new key could be trusted without any reason.");
        }),
        ("A key of another kind from the provider fits too, and a wrong one stops", () =>
        {
            using var window = new TestWindow(make(Invented.Usual, default));
            Parts<SearchField>(window.Window).First(field => field.IsVisible).Text = "mira@203.0.113.20";
            window.Invoke("Connect");
            window.Until(() => Panel(window)?.Title == "Is this your server?", "Nobody asked about the new server.");
            var field = Parts<Field>(Panel(window)!).First(field => field.Input is System.Windows.Controls.TextBox && field.IsVisible);
            var typed = (System.Windows.Controls.TextBox)field.Input;
            window.Click(typed);
            // A server that doesn't tell its other keys is no sign of an attack.
            var desk = Reached.Behind(((MainWindow)window.Window).Desk);
            desk.IsShy = true;
            typed.Text = Invented.PasteOfRsa;
            window.Until(() => field.Error.Length > 0, "Nobody said that the server didn't answer.");
            Check(!field.Error.Contains("Don't go on", StringComparison.Ordinal) && !Button(window, "This is my server").IsEnabled, "Half an answer became a verdict: " + field.Error);
            desk.IsShy = false;
            typed.Text = Invented.PasteOfRsa[..^3] + "abc";
            window.Until(() => field.Error.Contains("Don't go on", StringComparison.Ordinal), "A wrong key was no warning.");
            Check(field.Error.Length > 0 && !Button(window, "This is my server").IsEnabled, "A wrong key could be trusted.");
            typed.Text = Invented.PasteOfRsa;
            window.Until(() => field.Good.Length > 0, "The other kind was not recognised.");
            Equal("The same as its RSA key", field.Good, "The other kind was not recognised");
        }),
        ("Enter trusts no server and puts no key where it opens more", () =>
        {
            void Stays(TestWindow window, string title, string button)
            {
                window.Until(() => Panel(window)?.Title == title, $"The panel \"{title}\" did not come.");
                window.Press(Key.Enter);
                foreach (var typed in Parts<System.Windows.Controls.TextBox>(Panel(window)!).Where(box => box.IsVisible && !box.IsReadOnly).ToArray())
                {
                    window.Click(typed);
                    window.Press(Key.Enter);
                }
                window.Wait(TimeSpan.FromMilliseconds(300));
                Equal(title, Panel(window)?.Title, $"Enter has pressed \"{button}\"");
            }
            using (var window = new TestWindow(make(Invented.Usual, default)))
            {
                Parts<SearchField>(window.Window).First(field => field.IsVisible).Text = "anna@203.0.113.30";
                window.Invoke("Connect");
                Stays(window, "Is this your server?", "This is my server");
                window.Invoke("This is my server");
                window.Until(() => WantsKey(window), "The way did not go on after the server was accepted.");
                Write(window, Invented.Password);
                window.Invoke("Put the key there and connect");
                Stays(window, "This key would open more", "Put the key there anyway");
            }
            using (var window = new TestWindow(make(Invented.Stopped, default)))
            {
                window.Invoke("See why");
                window.Until(() => Panel(window) is not null, "Nobody said why the server is stopped.");
                window.Click(Parts<System.Windows.Controls.CheckBox>(Panel(window)!).First());
                Stays(window, "Another server key", "Trust the new key");
            }
        }),
        ("Only a whole key that is another one is a warning", () =>
        {
            byte[] blob = [.. "invented server key, long enough to look like a real one"u8];
            string key = Convert.ToBase64String([0, 0, 0, 11, .. blob]), print = Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(Convert.FromBase64String(key))).TrimEnd('=');
            System.Collections.Immutable.ImmutableArray<ServerKey> keys = [new("Ed25519", "SHA256:" + print), new("RSA", Invented.PasteOfRsa)];
            string Said(string text) => PastedKey.Compare(text, keys) is { Same: { } same } ? same.Kind : PastedKey.Compare(text, keys).Wrong;
            Equal("Ed25519", Said(print), "The bare value");
            Equal("Ed25519", Said($"256 SHA256:{print} root@web-2 (ED25519)"), "The line of ssh-keygen");
            Equal("Ed25519", Said($"ssh-ed25519 {key} root@web-2"), "The public key");
            Equal("RSA", Said($"  {Invented.PasteOfRsa}\n"), "The other kind");
            Equal("", Said("  "), "Nothing");
            Check(Said("SHA256:" + print.Replace(print[5], print[5] == 'x' ? 'y' : 'x')).Contains("Don't go on", StringComparison.Ordinal), "Another key was no warning.");
            Check(!Said("SHA256:" + print[..20]).Contains("Don't", StringComparison.Ordinal), "Half a key looked like an attack.");
            Check(Said("2b:3c:4d:5e:6f:70:81:92:a3:b4:c5:d6:e7:f8:09:1a").Contains("older", StringComparison.Ordinal), "The older form was not recognised.");
        }),
        ("With an empty vault the first server leads to the first key", () =>
        {
            using var window = new TestWindow(make(Invented.Fresh, default));
            var main = (MainWindow)window.Window;
            Parts<SearchField>(window.Window).First(field => field.IsVisible).Text = "mira@203.0.113.20";
            window.Invoke("Connect");
            window.Until(() => Panel(window)?.Title == "Is this your server?", "Nobody asked about the new server.");
            window.Invoke("This is my server");
            window.Until(() => Panel(window)?.Title == "You have no key yet", "The way ended without a key.");
            window.Invoke("Make a key");
            window.Until(() => Panel(window)?.Title == "New key", "No key could be made.");
            ((System.Windows.Controls.TextBox)Parts<Field>(Panel(window)!).First(field => field.IsVisible).Input).Text = "Home";
            Parts<System.Windows.Controls.CheckBox>(Panel(window)!).First(box => box.IsVisible && System.Windows.Automation.AutomationProperties.GetName(box) == "No passphrase").IsChecked = true;
            window.Invoke("Make the key");
            window.Until(() => WantsKey(window), "The way did not go on after the key was made.");
            Write(window, Invented.Password);
            window.Invoke("Put the key there and connect");
            window.Until(() => main.Desk.Now.Places.Any(place => place.Name == "web-2" && place.Key == "Home"), "The server did not get the key.");
        }),
        ("The first start leads from a password to the servers", () =>
        {
            using var window = new TestWindow(make(Desk.Empty, default));
            var main = (MainWindow)window.Window;
            window.Invoke("Create a vault");
            Check(main.Desk.Now.Vault is null, "A vault was made before the person chose a password.");
            var fields = Parts<SecretField>(window.Window).Where(field => field.IsVisible).ToArray();
            Type(fields[0], "short");
            Type(fields[1], "short");
            window.Invoke("Create the vault");
            Check(main.Desk.Now.Vault is null, "A short password was taken.");
            Type(fields[0], Invented.Password);
            Type(fields[1], Invented.Password);
            window.Invoke("Create the vault");
            window.Until(() => main.Desk.Now.Vault is not null, "No vault was made.");
            window.Until(() => Reads(window, "Write down a recovery code"), "Nobody offered a code.");
            window.Invoke("Not now");
            window.Until(() => main.Desk.Now.Vault is { Code: null }, "A code that nobody wrote down opens the vault.");
            window.Until(() => Parts<System.Windows.Controls.Button>(window.Window).Any(button => button.IsVisible && button.Content as string == "Take them in"), "Nobody showed what lies on this PC.");
            window.Invoke("Take them in");
            window.Until(() => main.Front is null, "The first page did not open.");
            Equal(3, main.Desk.Now.Keys.Length, "Not all keys came in");
            Equal(2, main.Desk.Now.Places.Length, "Not all servers came in");
        }),
        ("The recovery code gives a new password and the next code", () =>
        {
            using var window = new TestWindow(make(Invented.Locked, default));
            var main = (MainWindow)window.Window;
            window.Invoke("Forgot the password?");
            var code = Parts<PaperCodeField>(window.Window).First(field => field.IsVisible);
            var boxes = Parts<System.Windows.Controls.TextBox>(code).ToArray();
            var fields = Parts<SecretField>(window.Window).Where(field => field.IsVisible).ToArray();
            void Fill(string typed) { foreach (var (box, group) in boxes.Zip(typed.Split('-'))) box.Text = group; Type(fields[0], "another river on paper"); Type(fields[1], "another river on paper"); window.Invoke("Open with the new password"); window.Wait(TimeSpan.FromMilliseconds(200)); }
            Fill(Invented.NextCode);
            Check(!main.Desk.Now.IsOpen && code.Error.Contains("number 2", StringComparison.Ordinal), "Nobody said which paper is the right one.");
            Fill(Invented.OldCode.Replace("X76N1", "X67N1", StringComparison.Ordinal));
            Check(!main.Desk.Now.IsOpen && code.Error.Length > 0 && !code.IsComplete, "Two letters in the wrong order were not noticed.");
            Fill(Invented.OldCode);
            window.Until(() => main.Desk.Now.IsOpen, "The code did not open the vault.");
            Check(!Button(window, "I have it on paper").IsEnabled, "The code could count before anybody has seen it.");
            window.Invoke("Show the code");
            window.Invoke("I have it on paper");
            Check(main.Front is not null, "The page left although nobody read the paper.");
            ((System.Windows.Controls.TextBox)Parts<Field>(window.Window).First(field => field.IsVisible).Input).Text = Invented.NextCode.ToLowerInvariant().Split('-')[2];
            window.Invoke("I have it on paper");
            window.Until(() => main.Front is null, "The first page did not open.");
            Equal(3, main.Desk.Now.Vault!.Code?.Number, "The vault has another code than the one on paper");
        }),
        ("Without the paper the old code stays good, and nobody has to guess it", () =>
        {
            using var window = new TestWindow(make(Invented.Usual, default));
            var main = (MainWindow)window.Window;
            main.ShowVault();
            main.Open(VaultPanels.CodeDoor(main, ends: false));
            window.Render();
            Write(window, Invented.Password);
            window.Invoke("Show me the new code");
            window.Until(() => Panel(window)?.Title == "Write down the recovery code", "The code did not show.");
            Equal(2, main.Desk.Now.Vault!.Code?.Number, "The new code counts before it is on paper");
            window.Press(Key.Escape);
            window.Until(() => Parts<Notice>(window.Window).Any(notice => notice.IsVisible && notice.Title == "Code number 3 opens nothing"), "Nobody said which paper is good.");
            Equal(2, main.Desk.Now.Vault!.Code?.Number, "The old code is gone");
        }),
        ("A wrong passphrase keeps the files out, an empty one is asked for later", () =>
        {
            using var window = new TestWindow(make(Invented.Usual, default));
            var main = (MainWindow)window.Window;
            int before = main.Desk.Now.Keys.Length;
            main.Open(KeyPanels.TakeIn(main, Invented.Dropped));
            var field = Parts<SecretField>(window.Window).First(field => field.IsVisible);
            Type(field, "wrong one");
            window.Invoke("Take them in");
            window.Until(() => field.Error.Length > 0, "Nobody said that the passphrase is wrong.");
            Equal(before, main.Desk.Now.Keys.Length, "Something came in");
            field.Clear();
            window.Invoke("Take them in");
            window.Until(() => Panel(window) is null, "The panel did not close.");
            Equal(Protection.Asked, main.Desk.Now.Keys.Single(key => key.Name == "studio").Protection, "The key is protected in another way");
        }),
        ("A file goes only with a backup, a removed key comes back with Undo", () =>
        {
            using var window = new TestWindow(make(Invented.Hint with { Vault = Invented.Usual.Vault! with { Backup = null } }, default));
            var main = (MainWindow)window.Window;
            window.Invoke("Keep them only in the vault…");
            Equal("Back up", Panel(window)?.Title, "The file could go without a backup");
            window.Press(Key.Escape);
            Reached.Behind(main.Desk).Show(Invented.Hint);
            window.Invoke("Keep them only in the vault…");
            window.Until(() => Panel(window) is ConfirmPanel, "Nobody asked before the files go.");
            window.Invoke("Delete the files");
            window.Until(() => main.Desk.Now.Keys.All(key => key.Protection != Protection.None || key.LiesAt.Length == 0), "A file without a passphrase is still there.");
            Check(main.Desk.Now.Keys.Any(key => key.LiesAt.Length > 0), "A file that nobody named went too.");
            _ = KeyPanels.Remove(main, main.Desk.Now.Keys.First(key => key.Name == "Work"));
            Check(main.Desk.Now.Keys.All(key => key.Name != "Work"), "The key is still there.");
            window.Invoke("Undo");
            Check(main.Desk.Now.Keys.Any(key => key.Name == "Work"), "Undo did not bring the key back.");
        }),
        ("After the backup that the notice asked for, the same button goes on", () =>
        {
            var none = Invented.Hint;
            using var window = new TestWindow(make(none with { Keys = [.. none.Keys.Select(key => key with { IsInBackup = false })], Vault = none.Vault! with { Backup = null } }, default));
            var main = (MainWindow)window.Window;
            window.Invoke("Keep them only in the vault…");
            window.Until(() => Panel(window)?.Title == "Back up", "Without a backup nobody asks for one.");
            Parts<PathField>(window.Window).Single(field => field.IsVisible).Value = @"E:\Backups";
            window.Invoke("Back up now");
            window.Until(() => Panel(window) is null && main.Desk.Now.Keys.All(key => key.IsInBackup), "The backup was not made.");
            window.Invoke("Keep them only in the vault…");
            window.Until(() => Panel(window) is ConfirmPanel, "The notice asks for a backup again.");
        }),
        ("A hint that is no fault can be left, and Keys still shows it", () =>
        {
            using var window = new TestWindow(make(Invented.Hint, default));
            var main = (MainWindow)window.Window;
            window.Invoke("Leave it");
            window.Render();
            Check(!Parts<System.Windows.Controls.Button>(window.Window).Any(button => button.IsVisible && button.Content as string == "Keep them only in the vault…"), "The hint is still there.");
            Check(main.Desk.Now.Keys.Any(key => key.LiesAt.Length > 0), "The file went away.");
        }),
        ("A passphrase shows only with the password, and once seen the vault can forget it", () =>
        {
            using var window = new TestWindow(make(Invented.Usual, default));
            var main = (MainWindow)window.Window;
            KeyNow Work() => main.Desk.Now.Keys.First(key => key.Name == "Work");
            main.ShowKeys();
            main.Open(KeyPanels.Passphrase(main, Work()));
            window.Render();
            Check(!Parts<System.Windows.Controls.Button>(window.Window).Any(button => button.IsVisible && button.Content as string == "Let the vault forget it"), "It could be forgotten before anybody has seen it.");
            Write(window, "wrong");
            window.Invoke("Show the passphrase");
            window.Until(() => Panel(window) is { } panel && !Parts<Fact>(panel).Any(), "A wrong password has shown it.");
            Write(window, Invented.Password);
            window.Invoke("Show the passphrase");
            window.Until(() => Panel(window) is { } panel && Parts<Fact>(panel).Any(fact => fact.Value == Invented.Passphrase), "The passphrase did not show.");
            window.Invoke("Let the vault forget it");
            Equal(Protection.Asked, Work().Protection, "The vault still keeps it");
            window.Invoke("Undo");
            Equal(Protection.Kept, Work().Protection, "Undo did not bring it back");
        }),
        ("After a no the first page says why Git fails, and one press asks again", () =>
        {
            using var window = new TestWindow(make(Invented.SaidNo, default));
            window.Invoke("Ask me next time");
            Equal("", ((MainWindow)window.Window).Desk.Now.Silenced, "Git still gets no question");
        }),
        ("A Git site with its own address gets the key on its page", () =>
        {
            using var window = new TestWindow(make(Invented.Usual, default));
            var main = (MainWindow)window.Window;
            var desk = Reached.Behind(main.Desk);
            main.Servers.Begin("git@");
            window.Render();
            Parts<SearchField>(window.Window).First(field => field.IsVisible).Text += "git.client.example";
            window.Press(Key.Enter);
            window.Until(() => Panel(window)?.Title == "Is this your server?", "Nobody asked about the new site.");
            window.Invoke("This is my server");
            window.Until(() => Panel(window)?.Title == "Let git.client.example know your key", "The way did not lead to the page of the site.");
            desk.IsKeySaved = true;
            window.Invoke("Copy the key and open git.client.example");
            window.Invoke("Look again");
            window.Until(() => desk.Now.Places.Any(place => place.IsGit && place.Name == "git.client.example"), "The site was not kept.");
        }),
        ("Another account in a folder waits until the site knows its key", () =>
        {
            using var window = new TestWindow(make(Invented.Usual, default));
            var main = (MainWindow)window.Window;
            var desk = Reached.Behind(main.Desk);
            var site = desk.Now.Places.First(place => place.IsGit);
            main.Open(GitPanels.Folder(main, site, GitPanels.Site(main, site), new(@"D:\Code\Client", "Mira North", "mira@client.example", "Work")));
            window.Render();
            ((System.Windows.Controls.TextBox)Parts<Field>(Panel(window)!).First(field => field.IsVisible && field.Input is System.Windows.Controls.TextBox { Text: "Mira North" }).Input).Text = "Mira N.";
            window.Invoke("Save changes");
            window.Until(() => Panel(window)?.Title == "Let GitHub know your key", "Nobody said that the site doesn't know the key.");
            Check(desk.Now.Places.First(place => place.IsGit).Folders.All(folder => folder.Name != "Mira N."), "The account counts before the site knows it.");
            desk.IsKeySaved = true;
            window.Invoke("Copy the key and open GitHub");
            window.Invoke("Look again");
            window.Until(() => desk.Now.Places.First(place => place.IsGit).Folders.Any(folder => folder.Name == "Mira N."), "The account was not kept.");
            Equal("mira-north", desk.Now.Places.First(place => place.IsGit).Who, "The usual account was changed");
            Said(window, @"In D:\Code\Client you are Mira N.");
        }),
        ("A job that begins in the details ends on the page, and nothing old stays open", () =>
        {
            using var window = new TestWindow(make(Invented.Hint, default));
            var main = (MainWindow)window.Window;
            main.ShowKeys();
            main.Open(KeyPanels.Details(main, main.Desk.Now.Keys.First(key => key.Name == "Old laptop")));
            window.Render();
            window.Invoke("Delete…");
            window.Until(() => Panel(window) is ConfirmPanel, "Nobody asked before the file goes.");
            window.Press(Key.Escape);
            window.Until(() => Panel(window)?.Title == "Old laptop", "After a no the details did not come back.");
            window.Invoke("Delete…");
            window.Until(() => Panel(window) is ConfirmPanel, "Nobody asked a second time.");
            window.Invoke("Delete the file");
            window.Until(() => main.Desk.Now.Keys.First(key => key.Name == "Old laptop").LiesAt.Length == 0, "The file is still there.");
            Said(window, "Old laptop lies only in your vault");
            var site = main.Desk.Now.Places.First(place => place.IsGit);
            var before = GitPanels.Site(main, site);
            main.Open(before);
            main.Open(GitPanels.Folder(main, site, before, site.Folders[0]));
            window.Render();
            window.Invoke("Remove");
            Said(window, @"D:\Code\Client has no account of its own now");
        }),
        ("A new password needs the old one and shows the next code", () =>
        {
            using var window = new TestWindow(make(Invented.Usual, default));
            var main = (MainWindow)window.Window;
            main.ShowVault();
            window.Render();
            window.Invoke("Change");
            var fields = Parts<SecretField>(window.Window).Where(field => field.IsVisible).ToArray();
            void Fill(string now) { Type(fields[0], now); Type(fields[1], "another river on paper"); Type(fields[2], "another river on paper"); window.Invoke("Change the password"); }
            Fill("not this one");
            window.Until(() => fields[0].Error.Length > 0, "Nobody said that the password is wrong.");
            Fill(Invented.Password);
            window.Until(() => Panel(window)?.Title == "Write down the recovery code", "The next code did not show.");
            Check(main.Desk.Now.Vault!.Code is null, "The old paper must not count under the new password.");
            window.Press(Key.Escape);
            window.Until(() => Parts<System.Windows.Controls.Button>(window.Window).Any(button => button.IsVisible && button.Content as string == "Make a code…"), "Nobody said that the vault has no code now.");
        }),
        ("Nothing comes over from a backup without a tick", () =>
        {
            using var window = new TestWindow(make(Invented.Usual, default));
            var main = (MainWindow)window.Window;
            main.ShowVault();
            window.Render();
            window.Invoke("Bring something back…");
            window.Until(() => Panel(window)?.Title == "Bring something back" && Parts<System.Windows.Controls.CheckBox>(Panel(window)!).Any(), "The backups were not compared.");
            Check(!Button(window, "Bring it back").IsEnabled, "Something could be taken without a tick.");
            window.Click(Parts<System.Windows.Controls.CheckBox>(Panel(window)!).First());
            window.Invoke("Bring it back");
            window.Until(() => Panel(window) is null, "The panel did not close.");
            Equal("d1", string.Join(",", Reached.Behind(main.Desk).Taken), "Something else came over");
        }),
        ("A Git site gets the key, and coming back is enough", () =>
        {
            using var window = new TestWindow(make(Invented.Usual, default));
            var main = (MainWindow)window.Window;
            var desk = Reached.Behind(main.Desk);
            main.Open(GitPanels.NewSite(main, desk.Sites[^1]));
            window.Invoke("Copy the key and open Codeberg");
            Equal(1, desk.PagesOpened, "The page of the site did not open");
            window.Invoke("Look again");
            window.Until(() => Parts<Notice>(window.Window).Any(notice => notice.IsVisible && notice.Title.StartsWith("Codeberg doesn't know", StringComparison.Ordinal)), "Nobody said that the key is not there yet.");
            desk.IsKeySaved = true;
            window.Invoke("Look again");
            window.Until(() => Panel(window) is null, "The panel did not close.");
            Check(desk.Now.Places.Any(known => known.Name == "Codeberg"), "The site is not in the list.");
        }),
        ("F4 opens the choice in every kind of field for a path", () =>
        {
            using var window = new TestWindow(make(Invented.Usual, default));
            var main = (MainWindow)window.Window;
            var key = main.Desk.Now.Keys[0];
            void Opens(string what)
            {
                window.Until(() => Parts<PathField>(window.Window).Any(field => field.IsVisible), "There is no field for " + what + ".");
                var field = Parts<PathField>(window.Window).First(field => field.IsVisible);
                field.Editor.Focus();
                Check(TestWindow.OpensDialog(() => window.Press(Key.F4)), "F4 opens nothing for " + what + ".");
                Check(System.Windows.Automation.AutomationProperties.GetAcceleratorKey(field.Browse) == "F4", "The button doesn't say F4 for " + what + ".");
            }
            main.Open(KeyPanels.GetFiles(main, key));
            Opens("a folder");
            main.Open(KeyPanels.ToVault(main, key));
            Opens("a file");
            main.Open(VaultPanels.Backup(main));
            Opens("the folder of the backups");
            main.Walk(StartPages.New(main));
            window.Click(Parts<System.Windows.Controls.Button>(main.Front!).First(button => button.IsVisible && button.Content as string == "Change"));
            Opens("a new file");
        }),
        ("A person signs in to GitHub, and the key is put there", () =>
        {
            using var window = new TestWindow(make(Invented.Usual, default));
            var main = (MainWindow)window.Window;
            var desk = Reached.Behind(main.Desk);
            const string way = "Let SSH Manager do it…";
            bool Offers() => Parts<LineButton>(window.Window).Any(line => line.IsVisible && line.Title == way);
            main.Open(GitPanels.NewSite(main, desk.Sites[0]));
            window.Render();
            Check(!Offers(), "It is offered without the registration.");
            desk.IsRegistered = true;
            main.Open(GitPanels.NewSite(main, desk.Sites[^1]));
            window.Render();
            Check(!Offers(), "It is offered for another site.");
            main.Open(GitPanels.NewSite(main, desk.Sites[0]));
            window.Until(Offers, "It isn't offered for GitHub.");
            window.Click(Parts<LineButton>(window.Window).First(line => line.IsVisible && line.Title == way));
            window.Until(() => desk.SignedInFor == "login sign", "No code was asked for.");

            // Another permission needs another code, and the sign-in before it ends.
            window.Toggle("For signed commits");
            window.Until(() => desk.SignedInFor == "login " && desk.SignIns == 1, "The code still asks for both.");
            int before = desk.PagesOpened;
            window.Invoke("Copy the code and open GitHub");
            Equal("7F3K-92QD", System.Windows.Clipboard.GetText(), "The code isn't copied");
            Equal(before + 1, desk.PagesOpened, "GitHub didn't open");
            desk.AtGitHub.SetException(new DeskProblem("The code has ended. Get a new one."));
            window.Until(() => Parts<Notice>(window.Window).Any(notice => notice.IsVisible && notice.Title == "The key isn't at GitHub yet"), "Nobody said that the code has ended.");
            Equal(0, desk.SignIns, "The sign-in stays open");
            desk.AtGitHub = new();
            window.Invoke("Get a new code");
            window.Until(() => desk.SignIns == 1, "No new code came.");
            desk.AtGitHub.SetResult("mira-north");
            window.Until(() => Panel(window)?.Title == "GitHub has your key now", "Nobody said that the key is there.");
            Equal(0, desk.SignIns, "The sign-in is kept");
            before = desk.PagesOpened;
            window.Invoke("See your keys on GitHub");
            Equal(before + 1, desk.PagesOpened, "The keys at GitHub didn't open");
            Check(desk.Now.Places.Any(place => place.Name == "GitHub" && place.Who == "mira-north"), "GitHub isn't in the list.");

            // Whoever leaves ends the sign-in.
            desk.AtGitHub = new();
            main.Open(GitPanels.SignIn(main, "Home", null, null, desk.Sites[0]));
            window.Until(() => desk.SignIns == 1, "No sign-in began.");
            window.Invoke("Cancel");
            window.Until(() => desk.SignIns == 0, "The sign-in goes on without its panel.");
        }),
        ("A refusal is seen also where no button waits for it", () =>
        {
            const string why = "The vault was locked in the meantime. Nothing was changed.";
            bool Says(TestWindow window) => Parts<System.Windows.Controls.TextBlock>(window.Window).Any(text => text.IsVisible && text.Text.Contains(why, StringComparison.Ordinal));
            using (var window = new TestWindow(make(Invented.Usual, default)))
            {
                var main = (MainWindow)window.Window;
                Reached.Behind(main.Desk).Refuses = why;
                // The area for files shows itself only while they are held over the window.
                var field = Parts<SearchField>(window.Window).First(field => field.IsVisible);
                window.Drag(field, field, field, Path.Combine(Path.GetTempPath(), "id_new"));
                window.Until(() => Says(window), "Nobody said that the files were refused.");
            }
            using (var window = new TestWindow(make(Invented.NewWords, default)))
            {
                var main = (MainWindow)window.Window;
                main.ShowVault();
                window.Render();
                Reached.Behind(main.Desk).Refuses = why;
                window.Invoke("Delete…");
                window.Until(() => Panel(window) is ConfirmPanel, "Nobody asked before the backups go.");
                window.Invoke("Delete the backups");
                window.Until(() => Says(window), "Nobody said that the backups are still there.");
            }
            using (var window = new TestWindow(make(Invented.Usual, default)))
            {
                var main = (MainWindow)window.Window;
                var desk = Reached.Behind(main.Desk);
                main.Open(GitPanels.NewSite(main, desk.Sites[^1]));
                window.Invoke("Copy the key and open Codeberg");
                desk.Refuses = why;
                window.Invoke("Look again");
                window.Until(() => Says(window), "Nobody said that the site could not be asked.");
                Check(Parts<Notice>(window.Window).All(notice => !notice.IsRunning), "It still looks as if somebody asked.");
            }
        }),
        ("Settings that can't be read yet offer no new vault", () =>
        {
            using var window = new TestWindow(make(Invented.Unread, default));
            var main = (MainWindow)window.Window;
            window.Render();
            Check(Parts<Jsy.Desktop.PageTitle>(window.Window).Any(title => title.IsVisible), "The page has no title.");
            Check(!Parts<System.Windows.Controls.Button>(window.Window).Any(button => button.IsVisible && button.Content is string words && words.StartsWith("Create", StringComparison.Ordinal)), "Somebody could make a second vault here.");
            // The file can be read now. The page goes by itself.
            Reached.Behind(main.Desk).Show(Invented.Locked);
            window.Until(() => Parts<SecretField>(window.Window).Any(field => field.IsVisible), "The vault is known, and nobody asks for its password.");
        }),
        ("A lock closes what stands open on every page", () =>
        {
            using var window = new TestWindow(make(Invented.Usual, default));
            var main = (MainWindow)window.Window;
            main.ShowKeys();
            main.Open(KeyPanels.Passphrase(main, main.Desk.Now.Keys.First(key => key.Name == "Work"), Invented.Passphrase));
            main.ShowVault();
            window.Press(Key.L, with: ModifierKeys.Control | ModifierKeys.Shift);
            window.Until(() => main.Front is not null, "The pages are still there.");
            Write(window, Invented.Password);
            window.Invoke("Open the vault");
            window.Until(() => main.Desk.Now.IsOpen && main.Front is null, "The vault didn't open again.");
            Check(main.Page?.Name == "Vault", "Another page came to the front.");
            main.ShowKeys();
            Check(Panel(window) is null, "The passphrase still stands on the page Keys.");
        }),
        ("The name of the app leads to the start, and a form with entries asks first", () =>
        {
            using var window = new TestWindow(make(Invented.Usual, default));
            var main = (MainWindow)window.Window;
            main.ShowKeys();
            window.Render();
            PressHome(main);
            window.Until(() => main.Page?.Name == "Servers and Git", "The name doesn't lead to the servers.");
            // Nothing was typed, so the panel only goes. What the app wrote into a field itself is no entry.
            main.Open(ServerPanels.New(main));
            window.Render();
            PressHome(main);
            window.Until(() => Panel(window) is null, "A form without an entry stays or asks.");
            var form = ServerPanels.New(main);
            main.Open(form);
            window.Render();
            TypeHere(form, "web-2");
            PressHome(main);
            window.Until(() => Panel(window) is ConfirmPanel { Title: "Leave this form?" }, "Nothing asks before the entry is lost.");
            PressHome(main);
            window.Render();
            Check(Panel(window)?.Previous == form, "The second press asks once more.");
            window.Invoke("Go on typing");
            window.Until(() => Panel(window) == form, "The form didn't come back.");
            PressHome(main);
            window.Until(() => Panel(window) is ConfirmPanel, "The second time nothing asks.");
            window.Invoke("Leave the form");
            window.Until(() => Panel(window) is null, "The form stays after the answer.");
        }),
        ("The name leads to the start without a vault too, and a typed password waits behind the question", () =>
        {
            using var window = new TestWindow(make(Desk.Empty, default));
            var main = (MainWindow)window.Window;
            UIElement start = main.Front!;
            main.ShowFiles();
            window.Render();
            Check(main.Front is null, "The key files don't show.");
            PressHome(main);
            window.Until(() => main.Front is not null, "The name doesn't lead from the key files to the start.");
            var form = StartPages.New(main);
            main.Walk(form);
            window.Render();
            PressHome(main);
            window.Until(() => main.Front is not null && main.Front != form, "A form without an entry stays.");
            main.Walk(form = StartPages.New(main));
            window.Render();
            Write(window, "blue kettle on the roof");
            PressHome(main);
            window.Until(() => Parts<PageTitle>(main.Front!).Any(title => title.Title == "Leave this form?"), "A typed password goes without a question.");
            window.Invoke("Go on typing");
            window.Until(() => main.Front == form, "The form didn't come back.");
            Check(Parts<System.Windows.Controls.PasswordBox>(form).First().Password.Length > 0, "The password has to be typed again.");
            PressHome(main);
            window.Until(() => main.Front != form, "The second time nothing asks.");
            window.Invoke("Leave the form");
            window.Until(() => Parts<PageTitle>(main.Front!).All(title => title.Title != "Leave this form?"), "The question stays.");
        }),
        ("A vault of version 4 is read first, and a new one comes from it with its password or another one", () =>
        {
            using var window = new TestWindow(make(Desk.Empty, default));
            var main = (MainWindow)window.Window;
            var own = (Invented)Reached.Behind(main.Desk);
            void Read()
            {
                main.Use(@"D:\Old PC\keys.sshvault");
                window.Render();
                Write(window, Invented.Password);
                window.Invoke("Read the old vault");
                window.Until(() => Parts<PageTitle>(main.Front!).Any(title => title.Title == "This comes into your new vault"), "What comes along isn't shown.");
            }
            main.Use(@"D:\Old PC\keys.sshvault");
            window.Render();
            Write(window, "another password");
            window.Invoke("Read the old vault");
            window.Until(() => Parts<SecretField>(main.Front!).Single() is { IsEnabled: true } field && Parts<System.Windows.Controls.PasswordBox>(field).First().IsEnabled, "A wrong password ends the page.");
            Check(own.Old is null, "A wrong password opens it.");
            Read();
            Check(Parts<PathField>(main.Front!).Single().Value == @"D:\Vaults\keys.sshvault", "The new vault has no place.");
            window.Invoke("Cancel");
            Check(own.Old is null, "The old vault stays in the memory.");
            Read();
            PressHome(main);
            window.Until(() => own.Old is null, "The old vault stays in the memory after the name was pressed.");
            Read();
            window.Toggle("Keep the password of the old vault");
            window.Invoke("Make the new vault");
            window.Until(() => Parts<PageTitle>(main.Front!).Any(title => title.Title == "Choose your password"), "No other password can be chosen.");
            Check(own.Old is not null, "The old vault is gone before the new one is made.");
            window.Invoke("Cancel");
            Check(own.Old is null, "The old vault stays in the memory after the password page.");
            Read();
            window.Invoke("Make the new vault");
            window.Until(() => Parts<PageTitle>(main.Front!).Any(title => title.Title == "Write down a recovery code"), "No new vault was made.");
            Check(main.Desk.Now.Vault!.Name == "keys" && own.Old is null, "It has another name, or the old one stays open.");
        }),
        ("What was found goes with its panel", () =>
        {
            using var window = new TestWindow(make(Invented.Usual, default));
            var main = (MainWindow)window.Window;
            var own = Reached.Behind(main.Desk);
            _ = main.TakeIn(["id_new"]);
            window.Until(() => Panel(window) is not null && own.HoldsFound, "Nothing was found.");
            var first = Panel(window);
            _ = main.TakeIn(["id_new"]);
            window.Until(() => Panel(window) is { } second && second != first, "The second look changed nothing.");
            Check(own.HoldsFound, "The older panel took away what the newer one needs.");
            main.ClosePanel();
            Check(!own.HoldsFound, "The key files stay open after their panel.");
        }),
        ("Locking takes the pages away", () =>
        {
            using var window = new TestWindow(make(Invented.Usual, default));
            window.Press(Key.L, with: ModifierKeys.Control | ModifierKeys.Shift);
            window.Until(() => ((MainWindow)window.Window).Front is not null, "The pages are still there.");
            Check(!((MainWindow)window.Window).Desk.Now.IsOpen, "The vault is still open.");
        })
    ];

    private static bool WantsKey(TestWindow window) => Panel(window)?.Title is "The server doesn't know your key yet" or "The server doesn't know these keys yet";
    private static SidePanel? Panel(TestWindow window) => ((MainWindow)window.Window).Panel;
    private static System.Windows.Controls.Button Button(TestWindow window, string words) => Parts<System.Windows.Controls.Button>(window.Window).First(button => button.IsVisible && button.Content as string == words);
    private static void Type(SecretField field, string words) => Parts<System.Windows.Controls.PasswordBox>(field).First().Password = words;
    /// <summary>As a person does it: first the field gets the keyboard, and then the words change.</summary>
    private static void TypeHere(DependencyObject place, string words)
    {
        var box = Parts<System.Windows.Controls.TextBox>(place).First(one => one.IsVisible && !one.IsReadOnly);
        Keyboard.Focus(box);
        box.Text = words;
    }
    private static void Home(Screen screen)
    {
        screen.Wait(200);
        PressHome(Of(screen));
        screen.Wait(400);
    }
    private static void PressHome(MainWindow main) => Parts<HomeSign>(main.Header).Single().RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
    private static void Write(TestWindow window, string words) => Type(Parts<SecretField>(window.Window).First(field => field.IsVisible), words);
}
