using Jsy.Desktop;

namespace SshManager.Window;

/// <summary>Where the keys work, when they stop, and how the app looks.</summary>
internal static class SettingsPanel
{
    /// <summary>Minutes. Whoever chooses 0 ends the vault by hand or with the end of the app.</summary>
    private static readonly int[] Times = [5, 10, 15, 30, 60, 0];

    /// <summary>What the switches write, for whoever wants to know it before. Nobody has to press through it.</summary>
    public static SidePanel Changes(MainWindow window)
    {
        var parts = new Stack(Words.Body(T("Nothing of yours is replaced. Every switch takes back what it wrote.")));
        foreach (var group in window.Desk.WhatChanges.GroupBy(one => one.For))
        {
            parts.Children.Add(Words.Section(group.Key == "Linux" ? T("In a Linux") : group.Key));
            foreach (var one in group) parts.Children.Add(new PanelLine("file", one.File, one.Words));
        }
        return new SidePanel { Title = T("What these switches change"), Body = parts, HelpSubject = "settings", Previous = window.Panel };
    }

    /// <summary>Show the lines of one switch, and wait for the person.</summary>
    /// <returns>Whether they may be written.</returns>
    /// <summary>The app is to start with Windows, and its drive may not be there yet.</summary>
    /// <returns>Whether a starter waits on this PC, or null without an answer.</returns>
    private static async Task<bool?> KeepsStarter(MainWindow window, (string Name, DriveKind Kind) drive)
    {
        var panel = new SidePanel
        {
            Title = T("Be ready when I sign in to Windows"), Detail = T("SSH Manager lies on drive {0}", drive.Name), HelpSubject = "settings", Previous = window.Panel,
            Body = new Stack(
                new Notice
                {
                    Outcome = Outcome.Warning, Title = T("The drive may be missing at sign-in"),
                    Message = drive.Kind switch
                    {
                        DriveKind.BitLocker => T("{0} is protected with BitLocker. While it's locked, Windows can't start SSH Manager, and it doesn't tell you.", drive.Name),
                        DriveKind.Network => T("{0} is in the network. Without it, Windows can't start SSH Manager, and it doesn't tell you.", drive.Name),
                        _ => T("{0} is a removable drive. Without it, Windows can't start SSH Manager, and it doesn't tell you.", drive.Name)
                    }
                },
                Words.Section(T("A small starter on this PC solves it")),
                new PanelLine("activity", T("It starts with Windows"), T("It shows a sign beside the clock and waits for the drive.")),
                new PanelLine("unlock", T("When the drive is there, SSH Manager starts"), T("Then it asks for the password of your vault as usual.")),
                new PanelLine("shield", T("It holds no keys and no password"), T("It lies in your account and goes away when you switch this off.")),
                drive.Kind == DriveKind.BitLocker ? null! : Words.Small(T("The same helps with a drive that BitLocker still keeps locked after you sign in.")))
        };
        var answer = new TaskCompletionSource<bool?>();
        panel.Closed += (_, _) => answer.TrySetResult(null);
        Command With(string words, bool waits) => new(words, () => { answer.TrySetResult(waits); window.ClosePanel(); });
        panel.SetCommands(With(T("Start without it"), false), With(T("Keep a starter on this PC"), true));
        return window.Open(panel) ? await answer.Task : null;
    }

    /// <summary>The same choice on a page of the first start. There the app goes on without the sign-in when nobody answers.</summary>
    /// <param name="pc">Everything else that was chosen there.</param>
    public static async Task Begin(MainWindow window, PcNow pc, bool startsWithWindows)
    {
        var drive = startsWithWindows ? await window.Desk.DriveAtSignIn() : null;
        await window.Desk.Change(pc with { StartsWithWindows = startsWithWindows && drive is null, WaitsForDrive = false });
        if (drive is { } its && await KeepsStarter(window, its) is { } waits) await window.Desk.Change(window.Desk.Now.Pc with { StartsWithWindows = true, WaitsForDrive = waits });
    }

    private static async Task<bool> MayWrite(MainWindow window, string question, PcLines lines)
    {
        var parts = new Stack();
        foreach (var file in lines.Files)
        {
            parts.Children.Add(Words.Section(file.File));
            if (file.Lines.IsEmpty)
            {
                parts.Children.Add(file.Files.Length > 0 ? new PanelLine("file", file.Files, file.Where) : new PanelLine("folder", T("A folder of our own"), file.Where));
                continue;
            }
            if (file.Where.Length > 0) parts.Children.Add(Words.Small(file.Where));
            var text = new OutputText { Text = string.Join("\n", file.Lines), TextWrapping = System.Windows.TextWrapping.Wrap };
            System.Windows.Automation.AutomationProperties.SetName(text, file.File);
            parts.Children.Add(text);
        }
        if (!lines.IsWhole) parts.Children.Add(Words.Small(T("The lines for your signature and for folders with an account of their own come when you open the vault.")));
        if (!lines.Replaced.IsEmpty) parts.Children.Add(Words.Section(T("What these lines replace")));
        foreach (var (name, value) in lines.Replaced) parts.Children.Add(new PanelLine("edit", $"{name} = {value}", T("Your own value. It comes back when you switch this off.")));
        parts.Children.Add(Words.Small(T("Everything else in the file stays as it is.")));
        var panel = new SidePanel { Title = question, Detail = T("These lines are written only after your yes"), HelpSubject = "settings", Previous = window.Panel, Body = parts };
        var answer = new TaskCompletionSource<bool>();
        panel.Closed += (_, _) => answer.TrySetResult(false);
        panel.SetCommands(new Command(T("Cancel"), window.ClosePanel), new Command(T("Write these lines"), () => { answer.TrySetResult(true); window.ClosePanel(); }));
        return window.Open(panel) && await answer.Task;
    }

    public static SidePanel Make(MainWindow window, AppStarted app)
    {
        var desk = window.Desk;
        // A switch shows what the person chose while ssh, Git or a Linux is still being told.
        var wanted = desk.Now.Pc;
        void Set(Func<PcNow, PcNow> change)
        {
            wanted = change(wanted);
            See();
            _ = Tell(wanted);
        }
        // The desk makes one change after the other, and the last one has them all. What was refused shows here, and the switches go back to what is true.
        async Task Tell(PcNow next)
        {
            string problem = "", title = T("This was not changed");
            try { await desk.Change(next); }
            catch (DeskProblem refused) { problem = refused.Message; }
            if (next != wanted) return;
            wanted = desk.Now.Pc;
            See();
            if (problem.Length == 0 && desk.Now.Trouble.Length > 0) (problem, title) = (desk.Now.Trouble, T("Your choice counts, but it isn't written everywhere yet"));
            if (problem.Length > 0)
            {
                window.ShowSettings();
                window.Panel?.Notices.Tell(Outcome.Failure, problem, title: title);
            }
            else if (wanted.Linux.FirstOrDefault(one => one.Needs != LinuxNeeds.Nothing && next.Linux.Any(own => own.Name == one.Name && own.IsOn)) is { } not) window.Open(LinuxPanels.No(window, not));
        }
        // What goes on writes into files of the person, so they see the lines first. What goes off takes them back.
        async Task Ask(string place, string question, bool isOn, Func<PcNow, PcNow> change)
        {
            // The switch goes back without a word.
            if (isOn && !await MayWrite(window, question, await desk.LinesFor(place))) throw new OperationCanceledException();
            Set(change);
        }
        var trial = new Command(T("Try it"), () => GitPanels.TrySigning(window, ""));
        void See() => trial.Off = !wanted.Git ? T("Switch on Git first.") : wanted.SignsWith.Length == 0 ? T("Choose a key for your commits first.") : null;
        See();
        SettingLine Linux(LinuxNow one) => one.Needs != LinuxNeeds.Nothing
            ? new SettingLine("terminal", one.Shown, T("Can't be connected yet"), new Command(T("See why"), () => { window.Open(LinuxPanels.No(window, one)); }).Button())
            // The usual way is one switch. Another one says what it is and opens where it was chosen.
            : one is { IsOn: true, Way: not LinuxWay.App } ? new SettingLine("terminal", one.Shown, LinuxPanels.Words(one), new Command(T("Change…"), () => { window.Open(LinuxPanels.Way(window, one)); }).Button())
            : SettingLine.Switch("terminal", one.Shown, T("ssh and Git in this Linux"), () => wanted.Linux.Any(now => now.Name == one.Name && now.IsOn),
                value => Ask(one.Name, T("Use your keys in {0}?", one.Shown), value, pc => pc with { Linux = [.. pc.Linux.Select(now => now.Name == one.Name ? now with { IsOn = value, Way = LinuxWay.App } : now)] }));
        return new SidePanel
        {
            Title = T("Settings"), HelpSubject = "settings",
            Body = new SettingsPage(app)
                .Add(T("Where your keys work"),
                [
                    SettingLine.Switch("laptop", "Windows", T("ssh in PowerShell and every Windows terminal"), () => wanted.Windows, value => Ask("Windows", T("Use your keys in Windows?"), value, pc => pc with { Windows = value }), true),
                    SettingLine.Switch("code", "Git", desk.Now.Pc.HasGit ? T("Pull and push") : T("Git isn't installed on this PC"), () => wanted.Git, value => Ask("Git", T("Use your keys in Git?"), value, pc => pc with { Git = value }), desk.Now.Pc.HasGit),
                    SettingLine.Choose("signature", T("Sign my commits"), T("So that others see they come from you"), () => wanted.SignsWith, value => Set(pc => pc with { SignsWith = value }), "", [("", T("No")), .. desk.Now.Usable.Select(key => (key.Name, T("With the key {0}", key.Name)))]),
                    new SettingLine("signature", T("See whether Git signs"), T("It makes a commit in a small repository that goes away again"), trial.Button()),
                    .. desk.Now.Pc.Linux.Select(Linux),
                    .. desk.Now.Pc.Linux.IsEmpty ? Array.Empty<SettingLine>() : [new SettingLine("adjustments", T("Another way or login of a Linux"), T("Key files in the Linux itself, or a login such as root"), new Command(T("Choose…"), () => { window.Open(LinuxPanels.Another(window)); }).Button())],
                    new SettingLine("file", T("What these switches change"), T("In which files of ssh and Git, and how it goes back"), new Command(T("Show…"), () => { window.Open(Changes(window)); }).Button())
                ])
                .Add(T("When the vault locks"),
                    SettingLine.Switch("lock", T("Together with Windows"), T("Also when the PC goes to sleep"), () => wanted.LocksWithWindows, value => Set(pc => pc with { LocksWithWindows = value }), true),
                    SettingLine.Choose("runHistory", T("After a time without me"), T("Nobody has touched the keyboard or the mouse"), () => wanted.LockAfter, value => Set(pc => pc with { LockAfter = value }), PcNow.UsualTime,
                        [.. Times.Append(wanted.LockAfter).Distinct().Order().OrderBy(time => time <= 0).Select(time => (time, time <= 0 ? T("Never") : time == 60 ? T("1 hour") : Count("{0} minute", "{0} minutes", time)))]),
                    SettingLine.Switch("activity", T("Be ready when I sign in to Windows"), T("It waits beside the clock and asks for the password when a key is needed"), () => wanted.StartsWithWindows, async value =>
                    {
                        var drive = value ? await desk.DriveAtSignIn() : null;
                        // Closed without an answer, the switch goes back.
                        bool waits = drive is { } its && (await KeepsStarter(window, its) ?? throw new OperationCanceledException());
                        Set(pc => pc with { StartsWithWindows = value, WaitsForDrive = waits });
                    }, true),
                    SettingLine.Switch("key", T("Start when a key is needed"), T("When Git or a Linux asks while SSH Manager is closed"), () => wanted.StartsWhenNeeded, value => Set(pc => pc with { StartsWhenNeeded = value }), true))
                .AddAppearance(SettingsPage.Compact(app))
                .Add(T("This app"), SettingsPage.Kept(app), SettingsPage.About(app))
        };
    }
}
