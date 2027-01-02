using System.Windows;
using System.Windows.Controls;
using Jsy.Desktop;

namespace SshManager.Window;

/// <summary>One way from a key to Git: the site that knows it, the signature, where it counts, and a real try.</summary>
internal static class GitUse
{
    /// <summary>The two entries in the menu of a key. Both lead here.</summary>
    public static IEnumerable<Command> Commands(MainWindow window, KeyNow key) =>
    [
        new Command(T("Push and pull with it…"), () => { window.Open(Make(window, key, false)); }, "code") { IsHidden = key.IsPublicOnly },
        new Command(T("Sign my commits with it…"), () => { window.Open(Make(window, key, true)); }, "signature") { IsHidden = key.IsPublicOnly }
    ];

    /// <summary>The same for a key file. One that the vault doesn't have goes in first.</summary>
    public static IEnumerable<Command> Commands(MainWindow window, FileNow file, bool isOpen)
    {
        return [One(T("Push and pull with it…"), "code", false), One(T("Sign my commits with it…"), "signature", true)];

        Command One(string title, string glyph, bool signs) => new(title, async () =>
        {
            if (window.Desk.Now.Keys.FirstOrDefault(key => key.Name == file.InVault) is { } own) window.Open(Make(window, own, signs));
            else await FilePanels.TakeIn(window, file, key => { window.Open(Make(window, key, signs)); return Task.CompletedTask; });
        }, glyph) { IsHidden = file.IsPublicOnly, Off = isOpen ? null : T("No vault is open") };
    }

    /// <param name="signs">The person came to sign with it, so that is ticked.</param>
    public static SidePanel Make(MainWindow window, KeyNow key, bool signs)
    {
        var desk = window.Desk;
        var pc = desk.Now.Pc;
        var panel = new SidePanel { Title = T("Use the key {0} with Git", key.Name), HelpSubject = "git" };
        var parts = new Stack(Words.Section(T("Push and pull")));
        void Again() => window.Open(Make(window, key, signs));
        foreach (var site in desk.Now.Places.Where(place => place.IsGit))
        {
            bool isIts = site.Key == key.Name;
            var change = new Command(T("Use this key…"), () => { window.Open(GitPanels.NewSite(window, desk.Sites.First(known => known.Name == site.Name), use: (key.Name, panel, Again))); });
            parts.Children.Add(isIts ? new PanelLine("check", site.Name, T("Knows this key. You are {0} there.", site.Who)) 
                : new PanelLine("code", site.Name, site.Folders.FirstOrDefault(own => own.Key == key.Name) is { Folder.Length: > 0 } only ? T("Uses the key {0}, and this one in {1}", site.Key, only.Folder) : T("Uses the key {0}", site.Key), change.Button(Look.Link)));
        }
        parts.Children.Add(Say.Way("add", T("Another site…"), T("Copy the key there, and we look whether it knows you"), () => window.Open(GitPanels.NewSite(window, null, use: (key.Name, panel, Again)))));

        var sign = Choice.Tick(T("Sign my commits with it"), pc.SignsWith.Length == 0 ? T("Now nothing signs them.") : pc.SignsWith == key.Name ? T("It signs them already.") : T("Now the key {0} signs them. One key signs everywhere.", pc.SignsWith));
        sign.IsChecked = signs || pc.SignsWith == key.Name;
        parts.Children.Add(Words.Section(T("Signature")));
        parts.Children.Add(sign);

        // A place that is off comes on for all keys. Turning one off would stop them all, so that stays in the settings.
        parts.Children.Add(Words.Section(T("Where it counts")));
        var git = pc.Git || !pc.HasGit ? null : Choice.Tick(T("Git in Windows"), T("Switch it on"));
        if (git is not null) { git.IsChecked = true; parts.Children.Add(git); }
        else parts.Children.Add(pc.HasGit ? new PanelLine("check", T("Git in Windows"), T("It is on")) : new PanelLine("code", T("Git in Windows"), T("Git isn't installed on this PC")));
        var linux = new List<(LinuxNow One, CheckBox Tick)>();
        foreach (var one in pc.Linux)
        {
            if (one.IsOn) parts.Children.Add(new PanelLine("check", one.Shown, T("It is on")));
            else if (one.Needs != LinuxNeeds.Nothing) parts.Children.Add(new PanelLine("terminal", one.Shown, T("Can't be connected yet"), new Command(T("See why"), () => { window.Open(LinuxPanels.No(window, one)); }).Button(Look.Link)));
            else
            {
                var tick = Choice.Tick(one.Shown, T("Switch it on"));
                linux.Add((one, tick));
                parts.Children.Add(tick);
            }
        }
        parts.Children.Add(Words.Small(T("All your keys work where it is on. You switch it off in the settings.")));
        panel.Body = parts;
        panel.SetCommands(new Command(T("Cancel"), window.ClosePanel), new Command(T("Save and try it"), async () =>
        {
            var next = pc with
            {
                Git = pc.Git || git?.IsChecked == true,
                SignsWith = sign.IsChecked == true ? key.Name : pc.SignsWith == key.Name ? "" : pc.SignsWith,
                Linux = [.. pc.Linux.Select(one => linux.Any(its => its.One.Name == one.Name && its.Tick.IsChecked == true) ? one with { IsOn = true, Way = LinuxWay.App } : one)]
            };
            using var stop = new CancellationTokenSource();
            void Leave(object? sender, EventArgs e) => stop.Cancel();
            panel.Closed += Leave;
            panel.Notices.Clear();
            try
            {
                bool isOn = next.Git && next.HasGit || next.Linux.Any(one => one.IsOn);
                if (!isOn) throw new DeskProblem(T("Choose where it counts first."));
                await desk.Change(next);
                if (desk.Now.Trouble.Length > 0) throw new DeskProblem(desk.Now.Trouble);
                // Windows and every Linux have a Git and settings of their own, so each one signs for itself.
                var signed = new List<Trial>();
                if (next.SignsWith == key.Name)
                {
                    if (next.Git && next.HasGit) signed.Add(await Try("", T("Git in Windows")));
                    foreach (var one in next.Linux.Where(one => one.IsOn)) signed.Add(await Try(one.Name, one.Shown));
                    if (signed.All(one => one.Signed is null)) throw new DeskProblem(string.Join("\n", signed.Select(one => one.Why).Distinct()));
                }
                // A real question to every site that is to know it, as git push would put it.
                var known = new List<(string Site, string? Account)>();
                foreach (var site in desk.Now.Places.Where(place => place.IsGit && place.Key == key.Name)) known.Add((site.Name, await desk.AskSite(desk.Sites.First(own => own.Name == site.Name), key.Name, stop.Token)));
                window.Open(Done(window, key, signed, known));
            }
            catch (OperationCanceledException) { }
            catch (DeskProblem problem) { panel.Notices.Tell(Outcome.Failure, problem.Message, title: T("Git doesn't use it as you want yet")); }
            finally { panel.Closed -= Leave; }

            async Task<Trial> Try(string linux, string shown)
            {
                try { return new(linux, shown, await desk.TrySigning("", stop.Token, linux), ""); }
                catch (DeskProblem problem) { return new(linux, shown, null, problem.Message); }
            }
        }));
        return panel;
    }

    /// <param name="Linux">Empty for Windows.</param>
    /// <param name="Signed">Null when Git there doesn't sign as wanted.</param>
    private sealed record Trial(string Linux, string Shown, SignedNow? Signed, string Why);

    /// <summary>What was tried, and the one thing that only the person can do.</summary>
    private static SidePanel Done(MainWindow window, KeyNow key, List<Trial> trials, List<(string Site, string? Account)> known)
    {
        var desk = window.Desk;
        var sites = desk.Now.Places.Where(place => place.IsGit).ToArray();
        var parts = new Stack();
        var signed = trials.FirstOrDefault(one => one.Signed is not null)?.Signed;
        if (signed is not null) parts.Children.Add(new Notice { Outcome = Outcome.Verified, Title = T("Git signs with the key {0}", signed.Key), Message = T("As {0}, {1}. The small repository is gone again.", signed.Name, signed.Address) });
        parts.Children.Add(Words.Section(T("Push and pull")));
        foreach (var site in sites)
        {
            var asked = known.FirstOrDefault(one => one.Site == site.Name);
            parts.Children.Add(site.Key != key.Name ? new PanelLine("code", site.Name, T("Uses the key {0}", site.Key))
                : asked.Account is null ? new PanelLine("warning", site.Name, T("{0} doesn't know this key yet", site.Name))
                : new PanelLine("check", site.Name, asked.Account.Length > 0 ? T("{0} knows you as {1}", site.Name, asked.Account) : T("{0} knows your key", site.Name)));
        }
        parts.Children.Add(Words.Section(T("Where it counts")));
        foreach (var one in trials) parts.Children.Add(one.Signed is { } own ? new PanelLine("check", one.Shown, T("It signs as {0}, {1}", own.Name, own.Address)) : new PanelLine("warning", one.Shown, one.Why));
        if (trials.Count == 0) foreach (string place in desk.Now.Pc.WorksIn.Where(place => place != "Windows")) parts.Children.Add(new PanelLine("check", place == "Git" ? T("Git in Windows") : place, T("It is on")));
        if (signed is not null && desk.Sites.FirstOrDefault(site => site.Name == "GitHub" && sites.Any(own => own.Name == site.Name)) is { } hub)
        {
            parts.Children.Add(Words.Section(T("One step is left for you")));
            parts.Children.Add(Words.Body(T("GitHub shows “Verified” beside your commits once you add the key there a second time, as a “Signing Key”.")));
            parts.Children.Add(new Command(T("Copy the key and open {0}", hub.Name), () => { Clipboard.SetText(desk.PublicLine(key.Name)); desk.OpenKeysPage(hub); }).Button());
        }
        var panel = new SidePanel { Title = T("Git uses the key {0}", key.Name), HelpSubject = "git", Body = parts };
        panel.SetCommands(new Command(T("Close"), window.ClosePanel));
        return panel;
    }
}
