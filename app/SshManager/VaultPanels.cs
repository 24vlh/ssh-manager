using System.Windows;
using System.Windows.Controls;
using Jsy.Desktop;

namespace SshManager.Window;

/// <summary>Password, recovery code, backups, and what another copy of the vault has.</summary>
internal static class VaultPanels
{
    public static SidePanel Password(MainWindow window)
    {
        var vault = window.Desk.Now.Vault!;
        SecretField now = new(T("_Current password")), next = new(T("_New password"), SecretMode.New, StartPages.Long) { Least = 12, CanMake = false }, again = new(T("_Once more"), SecretMode.Repeat) { Of = next };
        var code = Choice.Tick(vault.Code is null ? T("Make a recovery code too") : T("Write down a new recovery code"), vault.Code is null ? T("On paper, for the day when you forget the password.") : T("Your old paper no longer opens the vault after this change."));
        code.IsChecked = true;
        var form = new Form(now, next, again, code);
        var panel = new SidePanel
        {
            Title = T("Change the password"), HelpSubject = "vault",
            Body = new Stack(form, new Disclosure(T("Does somebody know the old password?"), T("Hide this"), new Instructions()
                .Add(T("Change it here"))
                .Add(T("Back up, then delete the older backups"), T("They still open with the old password. After the change the page Vault lists them."))
                .Add(T("Had they a copy of the vault too? Then they have your keys"), T("Make new keys, and take the old ones off your servers and Git sites."))))
        };
        panel.SetCommands(new Command(T("Cancel"), window.ClosePanel), form.Submit(T("Change the password"), async () =>
        {
            using Secret old = now.Taken(), fresh = next.Taken();
            var (isRight, made) = await window.Desk.ChangePassword(old, fresh, code.IsChecked == true);
            if (!isRight) now.Wrong();
            else if (made is null) { window.Finish(T("The password is changed"), T("Use it from now on.")); }
            else window.Open(Code(window, made, T("Your new password works"), T("Go on without a code")));
        }));
        return panel;
    }

    /// <summary>A recovery code is made or ended only with the password.</summary>
    public static SidePanel CodeDoor(MainWindow window, bool ends)
    {
        var vault = window.Desk.Now.Vault!;
        var password = new SecretField(T("_Password"));
        var form = new Form(password);
        var panel = new SidePanel
        {
            Title = ends ? T("Remove the recovery code") : vault.Code is null ? T("Make a recovery code") : T("Replace the recovery code"), HelpSubject = "vault",
            Body = new Stack(
                Words.Body(ends ? T("The paper then opens nothing. If you forget the password after that, nobody can open the vault.")
                    : vault.Code is null ? T("A code on paper opens the vault when you forget the password. Whoever finds the paper and has the file can open it as well.") : T("You write down a new code. Once it is on paper, the old one opens only backups from before.")),
                form)
        };
        panel.SetCommands(new Command(T("Cancel"), window.ClosePanel), ends
            ? form.Submit(T("Remove the code"), async () =>
            {
                using var typed = password.Taken();
                if (!await window.Desk.EndCode(typed)) password.Wrong();
                else { window.Finish(T("The recovery code is removed"), T("Only the password opens your vault now.")); }
            })
            : form.Submit(T("Show me the new code"), async () =>
            {
                using var typed = password.Taken();
                if (await window.Desk.MakeCode(typed) is { } made) window.Open(Code(window, made, "", vault.Code is null ? T("Not now") : T("Keep the old paper")));
                else password.Wrong();
            }));
        return panel;
    }

    /// <param name="first">What is done already, or empty.</param>
    /// <param name="without">The words for leaving without this code.</param>
    public static SidePanel Code(MainWindow window, NewCode code, string first, string without)
    {
        bool isKept = false;
        var (content, done) = CodeOnPaper.Show(window, code, () => { isKept = true; window.Finish(T("Your recovery code is ready"), T("Paper number {0} opens your vault when you forget the password.", code.Number)); });
        var panel = new SidePanel { Title = T("Write down the recovery code"), Detail = first, Body = content, HelpSubject = "vault" };
        panel.Closed += (_, _) => { if (!isKept) CodeOnPaper.Drop(window, code); };
        panel.SetCommands(new Command(without, window.ClosePanel), done);
        return panel;
    }

    /// <param name="why">What the person wanted to do and can do only after a backup.</param>
    public static SidePanel Backup(MainWindow window, string why = "")
    {
        var vault = window.Desk.Now.Vault!;
        var folder = new PathField(T("_Folder"), PathMode.Folder, "backup") { IsWritten = true, Help = T("On another drive than the vault, for example a USB stick or a network drive.") };
        if (vault.Backup is { } last) folder.Value = last.Folder;
        var itself = Choice.Tick(T("Do it by itself after each change"), T("Whenever the drive is connected. The last ten of these stay, and one of each month for a year. One that you make yourself is never removed."));
        itself.IsChecked = vault.Backup?.ByItself ?? true;
        var form = new Form(folder, itself);
        var panel = new SidePanel
        {
            Title = T("Back up"), Detail = vault.Name, HelpSubject = "vault",
            Body = new Stack(why.Length == 0 ? null! : Words.Body(why), form, Words.Small(T("A backup is a whole vault with the same password. It opens on every PC with SSH Manager.")))
        };
        panel.SetCommands(new Command(T("Cancel"), window.ClosePanel), form.Submit(T("Back up now"), async () =>
        {
            await window.Desk.BackUp(folder.Value, itself.IsChecked == true);
            window.Finish(T("Backed up to {0}", folder.Value), T("We opened it to check it."));
        }));
        return panel;
    }

    /// <summary>What still opens the older backups.</summary>
    public static string Old(VaultNow vault) => vault.OldBackups.Any(file => file.At < vault.PasswordSince) ? T("your old password") : T("your old recovery code");

    /// <summary>The backups that open with an earlier password or code. They go only when a newer one is there, and the person sees what goes with them.</summary>
    public static async Task DeleteOld(MainWindow window)
    {
        var vault = window.Desk.Now.Vault!;
        if (vault.Backup is not { } last || vault.OldBackups.Any(file => file.At >= last.At))
        {
            window.Open(Backup(window, T("First a new backup. After it the older ones can go.")));
            return;
        }
        var old = vault.OldBackups;
        var panel = new ConfirmPanel(Count("Delete the older backup?", "Delete {0} older backups?", old.Length), old.Length == 1 ? T("Delete the backup") : T("Delete the backups"), old.Length == 1 ? T("Whoever has {0} can open it.", Old(vault)) : T("Whoever has {0} can open them.", Old(vault))) { HelpSubject = "vault" };
        panel.Goes([
            .. old.Length <= 4 ? old.Select(file => T("Backup from {0}", Lang.When(file.At))) : [Count("{0} backup from {1} to {2}, in {3}", "{0} backups from {1} to {2}, in {3}", old.Length, Lang.Date(old[^1].At), Lang.Date(old[0].At), last.Folder)],
            .. vault.OnlyInOldBackups.IsEmpty ? Array.Empty<string>() : [T("Maybe the last copy of {0}", Say.Together([.. vault.OnlyInOldBackups.Select(one => one.IsKey ? T("the key {0}", one.Name) : T("the server {0}", one.Name))]))]]);
        panel.Stays(T("The backup from {0}, with everything that your vault has now", Lang.When(last.At)));
        if (!await window.Ask(panel)) return;
        await window.Desk.DeleteOldBackups();
        window.Tell(Outcome.Verified, T("The backups that are left open only with what opens your vault now."), title: T("The older backups are deleted"));
    }

    /// <summary>What the backups or another vault have and this one doesn't. Nothing comes over without a tick.</summary>
    public static SidePanel BringBack(MainWindow window)
    {
        var desk = window.Desk;
        var panel = OfCopy(window, T("Bring something back"), T("Tick what you want back in your vault"), new("", T("All backups")) { Glyph = "backup", Detail = T("What was removed or changed since") },
            async (path, password) => await desk.Compare(path.Length == 0 ? null : path, password) is { } differences ? Differences(window, differences) : null);
        window.GoesWith(panel, "copies", desk.DropCopies);
        return panel;
    }

    /// <summary>The answer to whether a backup would really help. It is opened as after a loss, and every key in it signs.</summary>
    public static SidePanel TestBackup(MainWindow window) => OfCopy(window, T("Test a backup"), T("Every key in it has to sign. Nothing is changed."), null,
        async (path, password) => await window.Desk.TestBackup(path, password) is { } test ? Tested(window, test) : null);

    private static (UIElement, Command[]) Tested(MainWindow window, BackupTest test)
    {
        var parts = new Stack();
        int keys = test.Good.Length + test.Unsure.Length + test.Halves.Length + test.Broken.Length;
        string has = T("It has {0} and {1}.", Count("{0} key", "{0} keys", keys), Count("{0} server", "{0} servers", test.Servers));
        if (test.Broken.Length > 0) parts.Children.Add(new Notice { Outcome = Outcome.Failure, Title = T("Not every key in it works"), Message = has + " " + T("Make a new backup while your vault is whole.") });
        else if (keys == 0) parts.Children.Add(new Notice { Outcome = Outcome.Warning, Title = T("There is no key in it"), Message = has });
        else parts.Children.Add(new Notice { Outcome = Outcome.Verified, Title = T("This backup works"), Message = has + " " + T("Your password opens it on any PC with this program.") });
        void Section(string title, IEnumerable<PanelLine> lines)
        {
            if (lines.ToArray() is not { Length: > 0 } all) return;
            parts.Children.Add(Words.Section(title));
            foreach (var line in all) parts.Children.Add(line);
        }
        Section(T("Broken in this backup"), test.Broken.Select(one => new PanelLine("warning", one.Key, one.Why) { DetailState = State.Error }));
        Section(T("Newer in your vault"), test.Newer.Select(one => new PanelLine(one.IsKey ? "key" : "server", one.Name, T("This backup doesn't have it as it is now"))));
        Section(T("Signed"), test.Good.Select(name => new PanelLine("key", name, T("Opened, and its signature is right"))));
        Section(T("Whole, but not tried"), test.Unsure.Select(name => new PanelLine("key", name, T("Only you know its passphrase"))));
        Section(T("Public halves"), test.Halves.Select(name => new PanelLine("publicKey", name, T("It opens nothing, here as there"))));
        return (parts, [new Command(T("Close"), window.ClosePanel)]);
    }

    /// <summary>Choose a copy of the vault, open it, with its own password if it needs one, and show what <paramref name="look"/> makes of it.</summary>
    /// <param name="all">A first choice that means more than one file.</param>
    /// <param name="look">Null when the password doesn't open this copy.</param>
    private static SidePanel OfCopy(MainWindow window, string title, string detail, Option<string>? all, Func<string, Secret?, Task<(UIElement Content, Command[] Buttons)?>> look)
    {
        var from = new Picker<string>(T("Choose a backup")) { Options = [.. all is null ? Array.Empty<Option<string>>() : [all], .. window.Desk.Backups.Select(file => new Option<string>(file.Path, T("Backup from {0}", Lang.When(file.At))) { Glyph = "backup", Detail = file.ByItself ? T("Made by itself") : T("You made it") })] };
        from.Other = new Command(T("Another file…"), () =>
        {
            if (FileChoice.OpenFile("compare", MainWindow.Vaults, T("Choose a backup or another vault")) is not { } path) return;
            from.Options = [.. from.Options.Where(option => option.Value != path), new Option<string>(path, System.IO.Path.GetFileName(path)) { Glyph = "vault", Detail = path }];
            from.Choose(path);
        }, "openFolder");
        var found = new ContentControl { Focusable = false };
        var panel = new SidePanel { Title = title, Detail = detail, Body = new Stack(new Field(T("_From"), from), found), HelpSubject = "vault" };
        async void Show()
        {
            string path = from.Chosen!.Value;
            (UIElement Content, Command[] Buttons) shown;
            found.Content = new Notice { IsRunning = true, Message = T("Reading this copy") };
            try { shown = await look(path, null) ?? Own(path); }
            catch (DeskProblem problem) { shown = (new Notice { Outcome = Outcome.Failure, Title = T("This copy can't be read"), Message = problem.Message }, [new Command(T("Close"), window.ClosePanel)]); }
            // The person may have chosen the next one while this one was read.
            if (path != from.Chosen?.Value) return;
            found.Content = shown.Content;
            panel.SetCommands(shown.Buttons);
        }
        // A copy from before the password was changed, or a vault of somebody else.
        (UIElement, Command[]) Own(string path)
        {
            var password = new SecretField(T("_Password of this copy"));
            var form = new Form(password);
            var open = form.Submit(T("Open it"), async () =>
            {
                using var typed = password.Taken();
                if (await look(path, typed) is not { } right) password.Wrong();
                else if (path == from.Chosen?.Value)
                {
                    found.Content = right.Content;
                    panel.SetCommands(right.Buttons);
                }
            });
            return (new Stack(Words.Body(T("Your password of now doesn't open this copy. Which one opened it then?")), form), [new Command(T("Cancel"), window.ClosePanel), open]);
        }
        from.Changed += _ => Show();
        panel.SetCommands(new Command(T("Close"), window.ClosePanel));
        if (from.Options.Any())
        {
            from.Choose(from.Options.First().Value);
            if (found.Content is null) Show();
        }
        else found.Content = Words.Body(T("There is no backup at the place that you chose. Choose a file."));
        return panel;
    }

    private static (UIElement, Command[]) Differences(MainWindow window, IReadOnlyList<Difference> differences)
    {
        var there = differences.Select(one => (one.Id, one.Kind, Tick: Choice.Tick(one.Name, one.From is { } at ? T("{0}, in the backup from {1}", one.Detail, Lang.When(at)) : one.Detail), one.IsKey)).ToArray();
        var parts = new Stack();
        void Section(string title, DifferenceKind kind)
        {
            var lines = there.Where(one => one.Kind == kind).ToArray();
            if (lines.Length == 0) return;
            parts.Children.Add(Words.Section(title));
            foreach (var (_, _, tick, isKey) in lines) parts.Children.Add(new PanelLine(tick, isKey ? T("Key") : T("Server")));
        }
        if (there.Length == 0) parts.Children.Add(new Notice { Outcome = Outcome.Verified, Title = T("Nothing is missing"), Message = T("Your vault has everything that is in it, in the same way.") });
        Section(T("Not in your vault any more"), DifferenceKind.OnlyThere);
        Section(T("Different in your vault"), DifferenceKind.Changed);
        if (there.Length == 0) return (parts, [new Command(T("Close"), window.ClosePanel)]);
        var take = new Command(T("Bring it back"), async () =>
        {
            string[] chosen = [.. there.Where(one => one.Tick.IsChecked == true).Select(one => one.Id)];
            await window.Desk.Take(chosen);
            string names = Say.Together([.. there.Where(one => chosen.Contains(one.Id)).Select(one => differences.First(own => own.Id == one.Id).Name)]);
            window.Finish(chosen.Length == 1 ? T("{0} is in your vault again", names) : T("{0} are in your vault again", names), T("The backup stays as it is."));
        });
        void Look() => take.Off = there.Any(one => one.Tick.IsChecked == true) ? null : T("Tick what you want to have again.");
        foreach (var one in there) Say.Hear(one.Tick, Look);
        Look();
        return (parts, [new Command(T("Cancel"), window.ClosePanel), take]);
    }

    /// <summary>The vault lies on a drive that two PCs use, and both changed the same entry.</summary>
    public static SidePanel Two(MainWindow window, Conflict both)
    {
        // Each choice says what it means. Only what differs matters here.
        string Its(Func<(string What, string Here, string There), string> side) => string.Join(", ", both.Lines.Where(line => line.Here != line.There).Select((line, number) => (number == 0 ? line.What : line.What.ToLowerInvariant()) + " " + side(line)));
        RadioButton mine = Choice.Pick("version", T("The one from here"), T("{0}. Saved {1}", Its(line => line.Here), Lang.When(both.Here))), other = Choice.Pick("version", T("The one from {0}", both.OtherPc), T("{0}. Saved {1}", Its(line => line.There), Lang.When(both.There)));
        (both.There > both.Here ? other : mine).IsChecked = true;
        var panel = new SidePanel
        {
            Title = T("{0} was changed twice", both.Name), HelpSubject = "vault",
            Body = new Stack(Words.Body(T("This PC and another one saved different things into your vault. Nothing is lost, both are still in it.")), Choice.Group(T("Which one counts"), mine, other))
        };
        panel.SetCommands(new Command(T("Decide later"), window.ClosePanel), new Command(T("Use this one"), () =>
        {
            window.Desk.Settle(both, other.IsChecked == true);
            window.ClosePanel();
        }));
        return panel;
    }

    /// <summary>Who used which key. Refused requests stand here too.</summary>
    public static SidePanel Uses(MainWindow window, string key = "")
    {
        var list = new RecordList<(int Number, UseNow Use)>(T("Uses"), one => one.Number.ToString(System.Globalization.CultureInfo.InvariantCulture), one => one.Use.Key);
        list.AddColumn(T("Key and place"), one => new RecordTitle(one.Use.IsSignature ? "signature" : "key", one.Use.Where, T("Key {0}", one.Use.Key))).Width = 1.3;
        list.AddText(T("Who asked"), one => one.Use.By);
        list.AddColumn(T("Answer"), one => one.Use.Refused.Length == 0 ? new RowState { Label = T("Allowed"), State = State.Active } : new RowState { Label = T("Refused"), Detail = one.Use.Refused, State = State.Caution });
        list.AddText(T("When"), one => Lang.When(one.Use.At)).Width = 0.8;
        var search = new SearchField(T("Search"));
        var all = window.Desk.Uses.Select((use, number) => (Number: number, Use: use)).ToArray();
        var refused = new Filter(T("Refused"), () => all.Count(one => one.Use.Refused.Length > 0 && Fits(one.Use)), State.Caution);
        var filters = new FilterBar(refused);
        bool Fits(UseNow use) => search.Finds(use.Key, use.Where, use.By);
        void Fill()
        {
            list.SetItems(all.Where(one => Fits(one.Use) && (!refused.IsOn || one.Use.Refused.Length > 0)));
            filters.Refresh();
        }
        search.TextChanged += (_, _) => Fill();
        filters.Changed += Fill;
        list.Empty = new EmptyPage("runHistory", T("Nothing here"), T("Each use of a key is written down here, only on this PC and encrypted."));
        search.Text = key;
        Fill();
        return new SidePanel { Title = T("Who used your keys"), Detail = T("On this PC, the last 2,000 times"), IsWide = true, ContentWidth = double.PositiveInfinity, FillsHeight = true, HelpSubject = "keys", Body = new ListPage(list) { Tools = search, Filters = filters } };
    }
}
