using System.Windows;
using System.Windows.Controls;
using Jsy.Desktop;

namespace SshManager.Window;

/// <summary>Who the person is on a Git site: one account everywhere, and others in single folders.</summary>
internal static class GitPanels
{
    public static SidePanel Site(MainWindow window, Place site)
    {
        var parts = new Stack(
            new PanelLine("globe", site.Who.Length > 0 ? T("Everywhere: {0}", site.Who) : T("Everywhere"), T("Key {0}, for logins and commits", site.Key)) { IsBoxed = true },
            Words.Section(T("Another account in a folder")));
        foreach (var folder in site.Folders) parts.Children.Add(Say.Way("folder", folder.Folder.Length > 0 ? folder.Folder : T("No folder on this PC yet"), T("{0}, {1}, key {2}", folder.Name, folder.Address, folder.Key), () => window.Open(Folder(window, site, window.Panel!, folder))));
        parts.Children.Add(Words.Small(site.Folders.IsEmpty ? T("Do you work under two names? In a folder of your choice Git can know you by the other one.") : T("In such a folder Git never uses the account from above.")));
        var panel = new SidePanel { Title = site.Name, Detail = T("Git uses it by itself"), Body = parts, HelpSubject = "git" };
        panel.SetCommands(new Command(T("Add a folder"), () => { window.Open(Folder(window, site, panel)); }, "newFolder"));
        // Somebody's own site has its repositories under addresses that nobody else knows.
        if (!window.Desk.Now.Pc.HasGit || GitSites.Find(site.SiteAddress) is null) return panel;
        var folders = new ContentControl { Focusable = false };
        async Task Fill()
        {
            var ways = await window.Desk.FoldersOf(site);
            var lines = new Stack();
            foreach (var way in ways)
                lines.Children.Add(Say.Way("folder", way.Folder, way.IsSsh ? T("With SSH and the key {0}", way.Key) : T("With HTTPS, so your keys aren't used for pull and push"), () => window.Open(Way(window, site, way, panel, Fill))));
            folders.Content = lines;
        }
        parts.Children.Add(Words.Section(T("How your folders connect")));
        parts.Children.Add(folders);
        parts.Children.Add(Say.Way("add", T("Another folder…"), T("Choose a folder with a Git repository"), () => _ = new Command(T("Another folder…"), async () =>
        {
            if (FileChoice.OpenFolder("repository", T("Choose a folder with a Git repository")) is { } chosen) await AddFolder(window, site, chosen, panel, Fill);
        }).Run()));
        folders.Content = new Notice { IsRunning = true, Message = T("Asking Git about your folders") };
        _ = new Command(T("How your folders connect"), Fill).Run();
        return panel;
    }

    /// <summary>The folder joins the list, and what the person most likely wants with it opens.</summary>
    internal static async Task AddFolder(MainWindow window, Place site, string folder, SidePanel from, Func<Task> again)
    {
        var way = await window.Desk.AddFolder(folder, site);
        await again();
        window.Open(Way(window, site, way, from, again));
    }

    /// <summary>SSH or HTTPS for one folder, with the address before and after.</summary>
    private static SidePanel Way(MainWindow window, Place site, FolderWay way, SidePanel from, Func<Task> again)
    {
        var panel = new SidePanel { Title = way.Folder, Detail = site.Name, HelpSubject = "git", Previous = from };
        if (way.WhyFixed.Length > 0)
        {
            panel.Body = new Stack([new PanelLine("key", way.IsSsh ? T("With SSH and the key {0}", way.Key) : T("With HTTPS, so your keys aren't used for pull and push"), way.WhyFixed) { IsBoxed = true }, .. way.Addresses.Select(one => new Fact(T("The address now"), one.Now))]);
            return panel;
        }
        RadioButton ssh = Choice.Pick("way", "SSH", T("With the key {0} from your vault", way.Key)), https = Choice.Pick("way", "HTTPS", T("Git asks for a login or a token of {0}", site.Name));
        // Whoever opens this wants the other way. Here they see what it means first.
        (way.IsSsh ? https : ssh).IsChecked = true;
        var facts = new ContentControl { Focusable = false };
        var change = new Command(T("Change the address"), async () =>
        {
            bool isSsh = ssh.IsChecked == true;
            await window.Desk.ChangeWay(site, way, isSsh);
            window.ClosePanel();
            await again();
            string now = isSsh ? T("{0} connects with SSH now", way.Folder) : T("{0} connects with HTTPS now", way.Folder);
            bool isLost = isSsh && !window.Desk.Now.Pc.Git;
            from.Notices.Tell(isLost ? Outcome.Warning : Outcome.Verified, isLost ? T("Git on this PC doesn't ask SSH Manager yet. Switch it on in the settings.") : isSsh ? T("Pull and push use the key {0} there.", way.Key) : T("Pull and push use your login of {0} there, and no key.", site.Name), title: now);
        });
        void Show()
        {
            bool isSsh = ssh.IsChecked == true;
            var lines = new Stack();
            var other = way.Addresses.Where(one => one.Now != (isSsh ? one.Ssh : one.Https)).ToArray();
            foreach (var one in other.Length > 0 ? other : [.. way.Addresses])
            {
                lines.Children.Add(new Fact(T("The address now"), one.Now));
                if (other.Length > 0) lines.Children.Add(new Fact(T("The new address"), isSsh ? one.Ssh : one.Https));
            }
            if (way.LosesLogin && isSsh) lines.Children.Add(new PanelLine("warning", T("The address now holds a login"), T("It goes with this change. If you choose HTTPS again, Git asks you for it.")) { State = State.Caution });
            facts.Content = lines;
            change.Off = other.Length == 0 ? T("It connects this way already.") : null;
        }
        Say.Hear(ssh, Show);
        Say.Hear(https, Show);
        Show();
        panel.Body = new Stack(Choice.Group(T("Connect with"), ssh, https), facts, Words.Small(T("Only the address of this folder changes. Your files and commits stay as they are. Here you can choose the other way again at any time.")));
        panel.SetCommands(new Command(T("Cancel"), window.ClosePanel), change);
        return panel;
    }

    /// <summary>Make a site know one of the keys. The person does the part in the browser, and the app looks when they come back.</summary>
    /// <param name="site">Null when the person still has to choose it.</param>
    /// <param name="folder">The account of a single folder whose key the site has to know, with the panel that needs it and what happens then. Null for the usual account.</param>
    public static SidePanel NewSite(MainWindow window, GitSite? site, (string Folder, string Key, SidePanel From, Action<string> Known)? folder = null, (string Key, SidePanel From, Action Known)? use = null)
    {
        var desk = window.Desk;
        var where = new Picker<GitSite>(T("Choose a site")) { Options = [.. desk.Sites.Select(known => new Option<GitSite>(known, known.Name) { Glyph = "code" })] };
        if (site is not null && !desk.Sites.Contains(site)) where.Options = [new(site, site.Name)];
        // The first one that doesn't know the person yet.
        where.Choose(site ?? desk.Sites.FirstOrDefault(known => desk.Now.Places.All(place => place.Name != known.Name)) ?? desk.Sites[0]);
        // Somebody's own site has a server key that nobody knows yet, so it takes the same way as a server.
        where.Other = new Command(T("Another address…"), () => { window.ClosePanel(); window.Servers.Begin("git@"); }, "globe");
        var key = KeyPicker.Of(window, desk.Now.Usable);
        // One key can stand for the person everywhere in Git.
        key.Choose(folder?.Key ?? use?.Key ?? (desk.Now.Usable.FirstOrDefault(own => own.Signs) ?? desk.Now.Usable.FirstOrDefault())?.Name ?? "");
        var said = new Notice { Visibility = Visibility.Collapsed };
        var steps = new ContentControl { Focusable = false };
        var panel = new SidePanel { HelpSubject = "git", Previous = folder?.From ?? use?.From, Body = new Stack(folder is null ? null! : Words.Body(T("It doesn't know the key {0} yet. Sign in there with the account that you use in {1}.", folder.Value.Key, folder.Value.Folder)), site is null ? new Field(T("_Site"), where) : null!, folder is null ? new Field(T("_Key"), key, T("Only its public half goes there. One key can serve several sites.")) : null!, steps, said) };
        var stop = new CancellationTokenSource();
        bool isThere = false, isLooking = false;

        async Task Look()
        {
            if (isLooking || !isThere) return;
            isLooking = true;
            var chosen = where.Chosen!.Value;
            (said.IsRunning, said.Outcome, said.Title, said.Message, said.Visibility) = (true, Outcome.Information, "", T("Asking {0}", chosen.Name), Visibility.Visible);
            try
            {
                string? account = await desk.AskSite(chosen, key.Chosen!.Value, stop.Token);
                if (account is null) (said.IsRunning, said.Outcome, said.Title, said.Message) = (false, Outcome.Warning, T("{0} doesn't know this key yet", chosen.Name), T("Did you save it there? Some sites need a moment."));
                else
                {
                    if (folder is { } own) { own.Known(account); return; }
                    desk.Use(chosen, key.Chosen!.Value, account);
                    if (use is { } way) { way.Known(); return; }
                    // Some sites know the key and name nobody.
                    string knows = account.Length > 0 ? T("{0} knows you as {1}", chosen.Name, account) : T("{0} knows your key", chosen.Name);
                    if (desk.Now.Pc.Git) window.Finish(knows, site is null ? T("From now on Git works there by itself.") : T("Run the Git command again. From now on it works by itself."));
                    else window.Finish(knows, T("Git on this PC doesn't ask SSH Manager yet."), new Command(T("Use your keys here…"), () => window.Walk(StartPages.NewPc(window))), Outcome.Warning);
                }
            }
            catch (OperationCanceledException) { }
            // Coming back to the window asks too, and there is no button that could show it.
            catch (DeskProblem problem) { (said.IsRunning, said.Outcome, said.Title, said.Message) = (false, Outcome.Failure, T("We couldn't ask {0}", chosen.Name), problem.Message); }
            finally { isLooking = false; }
        }

        void Show()
        {
            string name = where.Chosen!.Value.Name;
            panel.Title = T("Let {0} know your key", name);
            steps.Content = new Instructions().Add(T("Copy the key and open {0}", name)).Add(T("Paste it there and save")).Add(T("Come back here"), folder is null && site is not null ? T("We look by ourselves whether {0} knows it. Then you start your Git command again.", name) : T("We look by ourselves whether {0} knows it.", name));
            var open = new Command(T("Copy the key and open {0}", name), () =>
            {
                Clipboard.SetText(desk.PublicLine(key.Chosen!.Value));
                desk.OpenKeysPage(where.Chosen!.Value);
                isThere = true;
                Show();
            });
            if (isThere) panel.SetCommands(open, new Command(T("Look again"), Look));
            else panel.SetCommands(new Command(T("Cancel"), window.ClosePanel), open);
        }

        void Back(object? sender, EventArgs e) => _ = Look();
        window.Activated += Back;
        panel.Closed += (_, _) => { window.Activated -= Back; stop.Cancel(); };
        where.Changed += _ => { isThere = false; said.Visibility = Visibility.Collapsed; Show(); };
        Show();
        return panel;
    }

    /// <summary>The settings can look right while the commits go out unsigned. Here Git itself says it, before anything is pushed.</summary>
    public static async Task TrySigning(MainWindow window, string folder)
    {
        if (window.Panel is not { } panel) return;
        using var stop = new CancellationTokenSource();
        void Leave(object? sender, EventArgs e) => stop.Cancel();
        panel.Closed += Leave;
        panel.Notices.Clear();
        var wait = new Notice { IsRunning = true, Message = T("Git makes a commit and looks who signed it") };
        panel.Notices.Add(wait);
        try
        {
            var signed = await window.Desk.TrySigning(folder, stop.Token);
            panel.Notices.Tell(Outcome.Verified, T("As {0}, {1}. The small repository is gone again.", signed.Name, signed.Address), title: T("Git signs with the key {0}", signed.Key));
        }
        catch (OperationCanceledException) { }
        catch (DeskProblem problem) { panel.Notices.Tell(Outcome.Failure, problem.Message, title: T("The commit wasn't signed as you want it")); }
        finally { wait.Visibility = Visibility.Collapsed; panel.Closed -= Leave; }
    }

    /// <param name="known">The account to change, or null for a new one.</param>
    public static SidePanel Folder(MainWindow window, Place site, SidePanel from, FolderAccount? known = null)
    {
        var folder = new PathField(T("_Folder"), PathMode.Folder, "git") { Help = T("Everything in it belongs to this account.") };
        if (known is not null) folder.Value = known.Folder;
        // Most people have one name and several addresses.
        TextBox name = new() { Text = known?.Name ?? window.Desk.GitName }, address = new() { Text = known?.Address ?? "" };
        Field nameField = new(T("_Name in your commits"), name, T("What others read beside your changes. It is not your login.")), addressField = new(T("_Email in your commits"), address, T("Everyone who can see the code sees it too."));
        var key = KeyPicker.Of(window, window.Desk.Now.Usable.Where(own => own.Name != site.Key));
        if (known is not null) key.Choose(known.Key);
        // Without a word of its own the folder does what everything else does.
        var signs = Choice.Tick(T("Sign my commits there"), T("With the key of this account. It counts for this folder alone."));
        bool usually = known?.Signs ?? window.Desk.Now.Pc.SignsWith.Length > 0;
        signs.IsChecked = usually;
        var form = new Form(folder, nameField, addressField, new Field(T("_Key"), key, T("Each account needs a key of its own, because {0} knows you by it. Next we show you where to paste it.", site.Name)), window.Desk.Now.Pc.HasGit ? signs : null!);
        form.Check(nameField, () => name.Text.Trim().Length == 0 ? T("Which name should stand in your commits there?") : null);
        form.Check(addressField, () => address.Text.Contains('@', StringComparison.Ordinal) ? null : T("This is not an email address."));
        var panel = new SidePanel { Title = known is not { Folder.Length: > 0 } ? T("Another account in a folder") : known.Folder, Detail = site.Name, Body = new Stack(form, known is { Folder.Length: > 0 } && usually && window.Desk.Now.Pc.Git ? Say.Way("signature", T("Try a signed commit"), T("Git makes it in a small repository that goes away again."), () => { _ = TrySigning(window, known.Folder); }) : null!), Previous = from, HelpSubject = "git" };
        void Keep(FolderAccount? next) => window.Desk.Change(site with { Folders = [.. site.Folders.Where(own => own != known), .. next is null ? Array.Empty<FolderAccount>() : [next]] });
        var where = window.Desk.Sites.First(own => own.Address == site.SiteAddress);
        var stop = new CancellationTokenSource();
        panel.Closed += (_, _) => stop.Cancel();
        // The site has to know the key of this account too. Otherwise the first pull would fail, and Git doesn't say why.
        var use = form.Submit(known is null ? T("Use this account there") : T("Save changes"), async () =>
        {
            FolderAccount made = new(folder.Value, name.Text.Trim(), address.Text.Trim(), key.Chosen!.Value) { Signs = signs.IsChecked == usually ? known?.Signs : signs.IsChecked };
            void Done(string account)
            {
                Keep(made);
                window.Finish(T("In {0} you are {1}", made.Folder, made.Name), account.Length > 0 ? T("Git uses your {0} account {1} there, for logins and commits.", site.Name, account) : T("Git uses the key {0} there, for logins and commits.", made.Key));
            }
            if (await window.Desk.AskSite(where, made.Key, stop.Token) is { } account) Done(account);
            else window.Open(NewSite(window, where, (made.Folder, made.Key, panel, Done)));
        });
        panel.SetCommands(known is null ? new Command(T("Cancel"), window.ClosePanel) : new Command(T("Remove"), () =>
        {
            Keep(null);
            window.Finish(known.Folder.Length > 0 ? T("{0} has no account of its own now", known.Folder) : T("The account of {0} is out of your vault", known.Name), site.Who.Length > 0 ? T("Git uses {0} there again.", site.Who) : T("Git uses the key {0} there again.", site.Key), new Command(T("Undo"), () => window.Desk.Change(site), "undo"));
        }), use);
        return panel;
    }
}
