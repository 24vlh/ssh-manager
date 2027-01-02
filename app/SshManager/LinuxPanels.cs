using System.Windows;
using System.Windows.Controls;
using Jsy.Desktop;

namespace SshManager.Window;

/// <summary>How the keys work in a Linux, for its usual login or another one.</summary>
internal static class LinuxPanels
{
    /// <summary>In a few words, for a line in the settings.</summary>
    public static string Words(LinuxNow linux) => !linux.IsOn ? T("Your keys don't work there") : linux.Way switch
    {
        LinuxWay.EachTime => T("Key files there. ssh asks for the passphrase each time"),
        LinuxWay.UntilItStops => T("Key files there. ssh asks once, and the key stays open"),
        _ => T("SSH Manager opens the keys while the vault is open")
    };

    /// <summary>Choose a login of a Linux.</summary>
    /// <param name="chosen">What happens with it in the panel before.</param>
    public static SidePanel Login(MainWindow window, SidePanel? from, Action<FilePlace> chosen)
    {
        string[] names = [.. window.Desk.Now.Pc.Linux.Select(one => one.Linux).Distinct()];
        var linux = new Picker<string>(T("Choose a Linux")) { Options = [.. names.Select(name => new Option<string>(name, name) { Glyph = "terminal" })] };
        var login = new Picker<string>(T("Choose a login")) { IsEnabled = false };
        login.Source = async _ => linux.Chosen is not { } one ? [] : [.. (await window.Desk.Logins(one.Value)).Select(who => new Option<string>(who.IsUsual ? "" : who.Name, who.Name) { Detail = who.IsUsual ? T("Its usual login") : who.Home })];
        void Take() { login.Clear(); login.Options = []; login.IsEnabled = linux.Chosen is not null; }
        linux.Changed += _ => Take();
        if (names.Length == 1) { linux.Choose(names[0]); Take(); }
        Field linuxField = new("_Linux", linux), loginField = new(T("Lo_gin"), login, T("Looking for its logins starts this Linux."));
        var form = new Form(linuxField, loginField);
        form.Check(linuxField, () => linux.Chosen is null ? T("Choose a Linux.") : null);
        form.Check(loginField, () => login.Chosen is null ? T("Choose a login.") : null);
        var panel = new SidePanel { Title = T("A login of a Linux"), HelpSubject = "linux", Previous = from, Body = form };
        panel.SetCommands(new Command(T("Cancel"), window.ClosePanel), form.Submit(T("Take this one"), () =>
        {
            var place = new FilePlace(linux.Chosen!.Value, login.Chosen!.Value);
            window.ClosePanel();
            chosen(place);
        }));
        return panel;
    }

    /// <summary>Another login than those that Settings lists already.</summary>
    public static SidePanel Another(MainWindow window) => Login(window, window.Panel, place => window.Open(Way(window, window.Desk.Now.Pc.Linux.FirstOrDefault(one => one.Name == place.Name) ?? new(place.Name, false))));

    /// <summary>Who opens the keys there. The first way is the one for nearly everybody. The others put key files into the Linux, and say what that means.</summary>
    public static SidePanel Way(MainWindow window, LinuxNow linux, bool opensKeys = false)
    {
        RadioButton app = Choice.Pick("way", T("SSH Manager opens them"), T("Recommended. No key lies in this Linux. Your keys work there while the vault is open, and stop when it locks.")),
            each = Choice.Pick("way", T("ssh asks each time"), T("The keys lie there as files, and you type the passphrase at every login. It works without SSH Manager.")),
            once = Choice.Pick("way", T("ssh asks once"), T("The keys lie there as files. After the first time a key stays open for every program of this login, also while your vault is locked.")),
            none = Choice.Pick("way", T("Not at all"), T("SSH Manager takes its lines out of ssh and Git there. Key files and saved tunnels stay, and no tunnel runs."));
        var time = new Picker<int>(T("Choose a time")) { Options = Times() };
        time.Choose(Times().Any(one => one.Value == linux.Minutes) ? linux.Minutes : 0);
        var timed = Choice.With(once, new Field(T("A key stays _open"), time, T("A key can have a time of its own, on the page On this PC.")));
        (linux switch { _ when opensKeys => once, { IsOn: false } => app, { Way: LinuxWay.EachTime } => each, { Way: LinuxWay.UntilItStops } => once, _ => app }).IsChecked = true;
        var place = FilePlace.In(linux.Name);
        var form = new Form(Choice.Group(T("How ssh and Git get your keys there"), linux.IsOn ? [app, each, timed, none] : [app, each, timed]));
        var files = Say.Way("file", T("Key files of this login"), linux.Files > 0 ? Count("{0} key of your vault lies there as a file", "{0} keys of your vault lie there as files", linux.Files) : T("See what lies there, put a key there or make one"), () => { window.ClosePanelsHere(); window.ShowFiles(); _ = window.Files.Look(place); });
        var panel = new SidePanel { Title = linux.Shown, Detail = T("Your keys in this Linux"), HelpSubject = "linux", Previous = window.Panel, Body = new Stack(form, files, Jsy.Desktop.Words.Small(T("In each of these ways ssh there knows your servers by the names that they have in your vault."))) };
        panel.SetCommands(new Command(T("Cancel"), window.ClosePanel), form.Submit(T("Save"), async () =>
        {
            bool isOn = none.IsChecked != true;
            var next = linux with { IsOn = isOn, Way = each.IsChecked == true ? LinuxWay.EachTime : once.IsChecked == true ? LinuxWay.UntilItStops : LinuxWay.App, Minutes = once.IsChecked == true ? time.Chosen?.Value ?? 0 : 0 };
            var pc = window.Desk.Now.Pc;
            await window.Desk.Change(pc with { Linux = [.. pc.Linux.Where(one => one.Name != linux.Name), next] });
            var now = window.Desk.Now.Pc.Linux.FirstOrDefault(one => one.Name == linux.Name);
            if (isOn && now is { Needs: not LinuxNeeds.Nothing })
            {
                window.Open(No(window, now));
                return;
            }
            if (window.Desk.Now.Trouble is { Length: > 0 } trouble) throw new DeskProblem(trouble);
            window.ShowSettings();
            bool isEmpty = isOn && next.Way != LinuxWay.App && now is { Files: 0 };
            window.Panel?.Notices.Tell(isEmpty ? Outcome.Warning : Outcome.Verified, isEmpty ? T("No key of your vault lies there as a file yet. Put one there on the page On this PC.") : isOn ? Words(next) + "." : T("SSH Manager has taken its lines out there."), title: linux.Shown);
        }));
        return panel;
    }

    /// <summary>A time in words, also one that the list has no longer.</summary>
    public static string TimeOf(int minutes) => Times().FirstOrDefault(one => one.Value == minutes)?.Title ?? Count("{0} minute", "{0} minutes", minutes);

    private static Option<int>[] Times() => [new(0, T("Until this Linux stops")), new(15, T("15 minutes")), new(60, T("1 hour")), new(240, T("4 hours"))];

    /// <summary>A Linux that doesn't use the keys yet has no agent for them, so the person first says how they work there.</summary>
    public static void ToOpen(MainWindow window, FileNow file)
    {
        string name = file.Place.Name;
        var linux = window.Desk.Now.Pc.Linux.FirstOrDefault(one => one.Name == name);
        window.Open(linux is { IsOn: true } ? Open(window, file) : Way(window, linux ?? new(name, false), opensKeys: true));
    }

    /// <summary>Open a key file of a Linux, and say for how long. At every start only after a question of its own, because its passphrase then stays there.</summary>
    public static SidePanel Open(MainWindow window, FileNow file)
    {
        bool isOpen = file.Ready is { IsOpen: true };
        // ssh-add takes no other time for an open key without reading its file again. A kept passphrase is there already.
        bool isKept = file.Ready is { AtStart: true };
        var passphrase = new SecretField(T("_Passphrase"), help: isOpen ? T("To change the time, ssh needs the passphrase again.") : "");
        RadioButton[] times = [.. Times().Select(one => Choice.Pick("open", one.Title, one.Value == 0 ? T("For example until you shut down the PC") : ""))];
        var always = Choice.Pick("open", T("Always, from every start"), T("It opens by itself when {0} starts, also while SSH Manager is closed.", file.Place.Linux));
        (file.Ready switch { { AtStart: true } => always, { Until: not null } => times[2], _ => times[0] }).IsChecked = true;
        var form = new Form([.. isKept ? Array.Empty<UIElement>() : [passphrase], Choice.Group(T("How long it stays open"), [.. times, always])]);
        var panel = new SidePanel
        {
            Title = isOpen ? T("How long {0} stays open", file.Name) : T("Open {0}", file.Name), Detail = file.Place.Shown, HelpSubject = "linux", Previous = window.Panel,
            Body = new Stack(Jsy.Desktop.Words.Body(T("While it is open, ssh and Git of this login use it without asking.")), form)
        };
        panel.SetCommands(new Command(T("Cancel"), window.ClosePanel), form.Submit(isOpen ? T("Save") : T("Open it"), async () =>
        {
            bool atStart = always.IsChecked == true;
            if (atStart && !isKept && !await window.Ask(Keep(file))) return;
            int chosen = Array.FindIndex(times, one => one.IsChecked == true);
            using var typed = isKept ? null : passphrase.Taken();
            if (await window.Desk.OpenThere(file, typed, chosen > 0 ? Times()[chosen].Value : 0, atStart) is not { } found)
            {
                passphrase.Wrong();
                return;
            }
            window.ClosePanel();
            window.Files.Put(found);
            window.Tell(Outcome.Verified, atStart ? T("It opens by itself whenever {0} starts.", file.Place.Linux) : T("ssh and Git there use it without asking."), title: T("{0} is open", file.Name));
        }));
        return panel;
    }

    /// <summary>The clear question before a passphrase stays in a Linux.</summary>
    public static ConfirmPanel Keep(FileNow file)
    {
        var panel = new ConfirmPanel(T("Keep the passphrase of {0} in {1}?", file.Name, file.Place.Linux), T("Keep it there"), T("Whoever can read the files of this login can then use the key. Its passphrase lies there encrypted, and what opens it lies there too."), danger: false) { HelpSubject = "linux" };
        panel.Stays([T("The key file with its passphrase"), T("Your vault and its password. Nothing of them goes there"), T("The way back: choose another time, and the passphrase is deleted there")]);
        return panel;
    }

    /// <summary>Why a Linux can't use the keys yet, and what the person can do about it there.</summary>
    public static SidePanel No(MainWindow window, LinuxNow linux)
    {
        string line = T("Line for the terminal"), again = T("This Linux starts again the next time you open it."), end = $"wsl --terminate {linux.Linux}";
        Instructions steps = linux.Needs switch
        {
            LinuxNeeds.Systemd => new Instructions()
                .Add(T("Open {0} and type this line", linux.Linux), T("It asks for your password of this Linux."), "printf '[boot]\\nsystemd=true\\n' | sudo tee -a /etc/wsl.conf", line)
                .Add(T("Close everything that you have open in this Linux"))
                .Add(T("Type this in a Windows terminal"), again, end, line),
            LinuxNeeds.Ssh => new Instructions()
                .Add(T("Open {0} and type this line", linux.Linux), T("On Ubuntu and Debian. Others call the package openssh-clients or openssh."), "sudo apt install openssh-client", line),
            LinuxNeeds.Way => new Instructions()
                .Add(T("Open {0} and look into its settings", linux.Linux), T("Under [interop] and [automount] nothing may say enabled=false."), "sudo nano /etc/wsl.conf", line)
                .Add(T("Close everything that you have open in this Linux"))
                .Add(T("Type this in a Windows terminal"), again, end, line),
            _ => new Instructions().Add(T("Open {0}", linux.Linux), T("Wait until you can type there. The first start of a Linux can take a minute."))
        };
        var parts = new Stack(Jsy.Desktop.Words.Body(linux.WhyNot), Jsy.Desktop.Words.Section(T("What you can do there")), steps.Add(T("Press “Look again” below"), T("Then Settings has a switch for {0}.", linux.Shown)));
        if (linux.Needs is LinuxNeeds.Systemd or LinuxNeeds.Way or LinuxNeeds.Ssh)
        {
            parts.Children.Add(Jsy.Desktop.Words.Section(T("Without that")));
            // This way needs neither systemd nor an ssh of its own.
            if (linux.Needs is LinuxNeeds.Systemd or LinuxNeeds.Ssh) parts.Children.Add(Jsy.Desktop.Words.Body(T("Type ssh.exe in place of ssh there. That is the ssh of Windows, and it knows your keys already.")));
            // Key files in the Linux itself ask nothing of Windows.
            if (linux.Needs is LinuxNeeds.Systemd or LinuxNeeds.Way) parts.Children.Add(Say.Way("file", T("Use key files there…"), T("ssh then asks for their passphrase"), () => { window.Open(Way(window, linux)); }));
        }
        var panel = new SidePanel { Title = T("{0} can't be connected yet", linux.Shown), Previous = window.Panel, HelpSubject = "linux", Body = parts };
        panel.SetCommands(new Command(T("Look again"), async () =>
        {
            await window.Desk.LookAt(linux.Name);
            if (window.Desk.Now.Pc.Linux.FirstOrDefault(one => one.Name == linux.Name) is { Needs: not LinuxNeeds.Nothing } still)
            {
                window.Open(No(window, still));
                window.Panel?.Notices.Tell(Outcome.Warning, still.WhyNot, title: T("Not yet"));
            }
            else window.ShowSettings();
        }, "refresh"));
        return panel;
    }
}
