using System.Windows;
using System.Windows.Controls;
using Jsy.Desktop;

namespace SshManager.Window;

/// <summary>What two keys are compared by. Nothing of it is secret.</summary>
internal sealed record Compared(string Name, string Kind, string Fingerprint, string Comment);

/// <summary>One key file outside the vault: what it is, whether it is sound, and how it comes and goes.</summary>
internal static class FilePanels
{
    internal static string FormOf(KeyFormat format, long size) => format switch { KeyFormat.Putty => T("PuTTY, {0} bytes", size), KeyFormat.Pem => T("PEM, as older programs write it, {0} bytes", size), _ => T("OpenSSH, {0} bytes", size) };

    private static string Both(FileNow file) => file.IsPublicOnly || file.Trouble.Contains(FileTrouble.NoHalf) ? file.Path : T("{0} and {1}", file.Path, file.Name + ".pub");

    public static SidePanel Details(MainWindow window, FileNow file)
    {
        bool isOpen = window.Desk.Now.IsOpen;
        // The page may have been drawn before the vault was locked or opened.
        string? inVault = !isOpen || file.Fingerprint.Length == 0 ? null : (file.IsPublicOnly ? window.Desk.Now.Keys : window.Desk.Now.Usable).FirstOrDefault(key => key.Fingerprint == file.Fingerprint)?.Name ?? "";
        file = file with { InVault = inVault };
        var parts = new Stack();
        foreach (var trouble in file.Trouble)
            parts.Children.Add(new Notice { Outcome = trouble is FileTrouble.IsLink or FileTrouble.OtherOwner ? Outcome.Information : Outcome.Warning, Title = Sentences.Of(trouble), Message = What(trouble, file.CanBeRepaired) });
        if (file is { HasPassphrase: false, IsPublicOnly: false }) parts.Children.Add(new Notice { Outcome = Outcome.Warning, Title = T("Nothing protects this file"), Message = inVault is { Length: > 0 } ? T("Whoever gets it can use the key. Your vault has the key, so this file can go.") : T("Whoever gets it can use the key. In the vault it is protected.") });
        parts.Children.Add(new PanelLine("file", file.Name, file.Path));
        if (inVault is { Length: > 0 } name) parts.Children.Add(new PanelLine("vault", T("In your vault as {0}", name), T("It is the same key")) { DetailState = State.Active });
        else if (inVault is not null) parts.Children.Add(new PanelLine("vault", T("Not in your vault"), file.IsPublicOnly ? "" : T("Only this file has it, as far as we know")));
        parts.Children.Add(Words.Section(T("The key")));
        parts.Children.Add(new Fact(T("Kind"), file.Kind));
        if (file.Fingerprint.Length > 0) parts.Children.Add(new Fingerprint(T("Fingerprint"), file.Fingerprint));
        parts.Children.Add(new Fact(T("Comment"), file.Comment.Length > 0 ? file.Comment : T("None")) { CanCopy = file.Comment.Length > 0 });
        if (!file.IsPublicOnly) parts.Children.Add(new Fact(T("Passphrase"), file.HasPassphrase ? T("Yes. Without it nobody can use the key") : T("None")));
        parts.Children.Add(new Fact(T("Form"), file.IsPublicOnly ? T("A public half, as a server and a Git site take it") : FormOf(file.Format, file.Size)));
        if (file.IsPublicOnly) parts.Children.Add(Words.Small(T("Give it to anybody. It only lets a server or a site recognise you. To log in you need its private half.")));
        else if (file.IsProven) parts.Children.Add(new StateLabel(T("Checked. The private half works, and it belongs to this fingerprint"), State.Active));
        var panel = new SidePanel { Title = file.Name, Detail = file.Place.Shown, HelpSubject = "files", Body = parts, Menu = new MenuButton(T("More for {0}", file.Name), () => FilesPage.Commands(window, file)) };
        Command compare = new(T("Compare it…"), () => { window.Open(Compare(window, new(file.Name, file.Kind, file.Fingerprint, file.Comment), panel)); }) { Off = file.Fingerprint.Length == 0 ? T("First check its passphrase") : null },
            check = new(T("Check it…"), () => Check(window, file)) { IsHidden = file.IsProven };
        if (file.IsPublicOnly) panel.SetCommands(new Command(T("Copy it"), () => { Clipboard.SetText(window.Desk.PublicLine(file)); }), compare);
        else if (file is { CanBeRepaired: true, Trouble.IsEmpty: false }) panel.SetCommands(check, new Command(RepairWords(file), () => Repair(window, file)));
        else if (inVault is { Length: 0 }) panel.SetCommands(check, new Command(T("Take it into the vault…"), () => TakeIn(window, file)));
        else panel.SetCommands(check, compare);
        return panel;
    }

    private static string What(FileTrouble trouble, bool canBeRepaired) => trouble switch
    {
        FileTrouble.OpenToOthers => T("Repair it, and only this account can read it."),
        FileTrouble.BadLines => T("Repair it, and the lines are as ssh wants them. The key stays the same."),
        FileTrouble.NoHalf => canBeRepaired ? T("Repair it, and the public half is written again beside it.") : T("Check the key first. Its passphrase shows the public half, and then it can be written again."),
        FileTrouble.OtherHalf => T("ssh then offers the wrong key. Repair it: the public file gets another name, and the right one is written."),
        FileTrouble.OtherOwner => T("ssh of this login can't use it. Look at it as the login that it belongs to."),
        _ => T("Open the file there to change it. We leave the link as it is.")
    };

    /// <summary>Files that look like keys and can't be read as one.</summary>
    public static SidePanel LeftOut(FilesNow there)
    {
        var parts = new Stack();
        foreach (var (name, why) in there.LeftOut) parts.Children.Add(new PanelLine("file", name, why));
        return new() { Title = T("Not in the list"), Detail = there.Folder, HelpSubject = "files", Body = parts };
    }

    // ---- Checking and comparing

    /// <summary>Open the key once. That shows whether the passphrase is right and whether both halves belong together.</summary>
    public static async Task Check(MainWindow window, FileNow file)
    {
        void Said(FileNow known)
        {
            window.Files.Put(known);
            window.Open(Details(window, known));
            bool isOther = known.Trouble.Contains(FileTrouble.OtherHalf);
            window.Panel?.Notices.Tell(isOther ? Outcome.Warning : Outcome.Verified, isOther ? T("The public file beside it belongs to another key.") : known.HasPassphrase ? T("The passphrase is right, and the key works.") : T("The key works."));
        }
        if (!file.HasPassphrase)
        {
            Said(await window.Desk.Try(file, null) ?? file);
            return;
        }
        var passphrase = new SecretField(T("_Passphrase"));
        var form = new Form(passphrase);
        var panel = new SidePanel { Title = T("Check {0}", file.Name), Detail = file.Place.Shown, HelpSubject = "files", Previous = window.Panel, Body = new Stack(Words.Body(T("Its passphrase opens the key once, here on this PC. We keep nothing of it.")), form) };
        panel.SetCommands(new Command(T("Cancel"), window.ClosePanel), form.Submit(T("Check it"), async () =>
        {
            using var typed = passphrase.Taken();
            if (await window.Desk.Try(file, typed) is not { } known) passphrase.Wrong();
            else
            {
                window.ClosePanel();
                Said(known);
            }
        }));
        window.Open(panel);
    }

    /// <summary>Two keys beside each other. The other one is a file or a key of the vault.</summary>
    public static SidePanel Compare(MainWindow window, Compared first, SidePanel? from)
    {
        var others = new List<(string Glyph, string Detail, Compared Key)>();
        others.AddRange(window.Desk.Now.IsOpen ? window.Desk.Now.Keys.Select(key => ("vault", T("In your vault, {0}", key.Kind), new Compared(key.Name, key.Kind, key.Fingerprint, key.Comment))) : []);
        others.AddRange(window.Files.Files.Where(file => file.Fingerprint.Length > 0).Select(file => ("file", file.Path, new Compared(file.Name, file.Kind, file.Fingerprint, file.Comment))));
        others.RemoveAll(other => other.Key == first);
        var pick = new Picker<int>(T("Choose the other one"));
        void Offer() => pick.Options = [.. others.Select((other, i) => new Option<int>(i, other.Key.Name) { Glyph = other.Glyph, Detail = other.Detail })];
        Offer();
        Compared? second = null;
        var shown = new Shown();
        var result = shown.Place(() => second?.Fingerprint ?? "", _ => second is { } it ? Beside(first, it) : new Stack());
        pick.Changed += chosen => { second = chosen is null ? null : others[chosen.Value].Key; shown.Refresh(); };
        pick.Other = new Command(T("Another file…"), async () =>
        {
            if (FileChoice.OpenFile("keys", MainWindow.KeyFiles, T("Choose the other key file")) is not { } path) return;
            var there = await window.Desk.LookAt([path]);
            if (there.Files is not [var file, ..]) throw new DeskProblem(there.LeftOut is [var (name, why), ..] ? T("{0}: {1}", name, why) : T("There is no key in this file."));
            if (file.Fingerprint.Length == 0) throw new DeskProblem(T("{0} shows what it is only with its passphrase. Open it on the page On this PC and check it there.", file.Name));
            others.Add(("file", file.Path, new(file.Name, file.Kind, file.Fingerprint, file.Comment)));
            Offer();
            pick.Choose(others.Count - 1);
            second = others[^1].Key;
            shown.Refresh();
        }, "openFolder");
        return new() { Title = T("Compare {0}", first.Name), Detail = T("Two files with other names can hold the same key"), HelpSubject = "files", Previous = from, Body = new Stack(new Field(T("_With"), pick), result) };
    }

    private static Stack Beside(Compared first, Compared second)
    {
        bool isSame = first.Fingerprint == second.Fingerprint;
        var table = new ValueComparison(first.Name, second.Name, T("What"));
        void Add(string what, string one, string two) => table.Add(what, one.Length > 0 ? one : T("None"), two.Length > 0 ? two : T("None"), one == two ? T("Equal") : T("Different"), one == two ? State.Active : State.Inactive);
        Add(T("Kind"), first.Kind, second.Kind);
        Add(T("Comment"), first.Comment, second.Comment);
        return new(
            new Notice { Outcome = isSame ? Outcome.Verified : Outcome.Information, Title = isSame ? T("It is the same key") : T("These are two different keys"), Message = isSame ? T("Whatever one of them opens, the other one opens too.") : T("A server that knows one of them doesn't know the other one because of that.") },
            new FingerprintComparison(first.Name, first.Fingerprint, second.Name, second.Fingerprint), table);
    }

    // ---- Into the vault, and out of it

    public static async Task TakeIn(MainWindow window, FileNow file, Func<KeyNow, Task>? taken = null)
    {
        async Task Said(KeyNow key)
        {
            if (taken is not null) await taken(key);
            else window.Finish(T("{0} is in your vault", key.Name), file.HasPassphrase && key.Protection == Protection.Asked ? T("The file stays where it is. You are asked for its passphrase when the key is used.") : T("The file stays where it is."), new Command(T("See your keys"), window.ShowKeys));
        }
        if (!file.HasPassphrase)
        {
            if (await window.Desk.TakeIn(file, null) is { } key) await Said(key);
            return;
        }
        var passphrase = new SecretField(T("_Passphrase"), help: T("The vault keeps it and types it for you. Leave it empty, and you are asked each time.")) { IsOptional = true };
        var form = new Form(passphrase);
        var panel = new SidePanel { Title = T("Take {0} into the vault", file.Name), Detail = T("The file stays where it is"), HelpSubject = "files", Previous = window.Panel, Body = form };
        panel.SetCommands(new Command(T("Cancel"), window.ClosePanel), form.Submit(T("Take it in"), async () =>
        {
            using var typed = passphrase.IsEmpty ? null : passphrase.Taken();
            if (await window.Desk.TakeIn(file, typed) is not { } key) passphrase.Wrong();
            else await Said(key);
        }));
        window.Open(panel);
    }

    /// <summary>Write a private key. Where nothing can protect the file, the person decides that first.</summary>
    /// <returns>Null when the person left it, or when the work says so itself.</returns>
    internal static async Task<TMade?> Written<TMade>(MainWindow window, Func<bool, Task<TMade?>> write)
    {
        try { return await write(false); }
        catch (NoRightsProblem problem)
        {
            var question = new ConfirmPanel(T("Write the key there without protection?"), T("Write it there all the same"), problem.Message) { HelpSubject = "files", CancelText = T("Choose another place") };
            question.With(Words.Small(T("A passphrase protects the key wherever the file goes.")));
            return await window.Ask(question) ? await write(true) : default;
        }
    }

    /// <summary>Where a key file can go: this account or a login of a Linux.</summary>
    private static (Picker<FilePlace> Pick, Command Login) Places(MainWindow window, FilePlace first)
    {
        var pick = new Picker<FilePlace>(T("Choose the account"));
        var more = new List<FilePlace> { FilePlace.ThisPc };
        more.AddRange(window.Desk.Now.Pc.Linux.Select(one => FilePlace.In(one.Name)));
        if (!more.Contains(first)) more.Add(first);
        void Offer() => pick.Options = [.. more.Select(place => new Option<FilePlace>(place, place.Shown) { Glyph = place.IsLinux ? "terminal" : place.IsAccount ? "laptop" : "folder", Detail = place.IsLinux ? place.Login.Length == 0 ? T("Its usual login") : T("A login of this Linux") : place.IsAccount ? T("Your Windows account") : "" })];
        Offer();
        pick.Choose(first);
        var login = new Command(T("Another login of a Linux…"), () =>
        {
            var from = window.Panel;
            window.Open(LinuxPanels.Login(window, from, place => { if (!more.Contains(place)) more.Add(place); Offer(); pick.Choose(place); }));
        }, "terminal") { IsHidden = window.Desk.Now.Pc.Linux.IsEmpty };
        return (pick, login);
    }

    /// <summary>A name for a file that is still free there, as far as the page knows.</summary>
    private static string FreeName(MainWindow window, FilePlace place, string name)
    {
        if (window.Files.Place != place) return name;
        string free = name;
        for (int i = 2; window.Files.Files.Any(file => string.Equals(file.Name, free, StringComparison.OrdinalIgnoreCase)); i++) free = $"{name}_{i}";
        return free;
    }

    internal static string? WrongName(string name)
    {
        if (name.Length == 0) return T("Give the file a name.");
        try { KeyThere.CheckName(name); }
        catch (Problem) { return T("Letters, digits, dots, hyphens and underscores work everywhere. It can't end with .pub."); }
        return null;
    }

    /// <param name="key">The key, or null when the person chooses one.</param>
    public static SidePanel Put(MainWindow window, KeyNow? key, FilePlace place)
    {
        var which = new Picker<string>(T("Choose a key")) { Options = [.. window.Desk.Now.Usable.Select(one => new Option<string>(one.Id, one.Name) { Glyph = "key", Detail = one.Kind })] };
        if (key is not null) which.Choose(key.Id);
        KeyNow? Chosen() => window.Desk.Now.Keys.FirstOrDefault(one => one.Id == which.Chosen?.Value);
        var (where, login) = Places(window, place);
        where.Other = login.IsHidden ? null : login;
        var name = new TextBox { Text = FreeName(window, place, "id_ed25519") };
        var nameField = new Field(T("_File name"), name, T("ssh tries id_ed25519, id_rsa and id_ecdsa by itself. For another name you tell it where the file is."));
        var passphrase = new SecretField(T("_Passphrase for this file"), SecretMode.New) { CanMake = false, IsOptional = true };
        var again = new SecretField(T("_Once more"), SecretMode.Repeat) { Of = passphrase };
        var own = new SecretField(T("_Passphrase of the key"));
        var password = new SecretField(T("_Password of the vault {0}", window.Desk.Now.Vault!.Name));
        var shown = new Shown();
        var keyField = new Field(T("_Key"), which);
        // A key without a passphrase can get one for this file. One whose passphrase the vault doesn't have only needs it when it has to be written in another form.
        var protect = shown.When(new Stack(Words.Small(T("The key has no passphrase. Give the file one, and only you can use it there.")), passphrase, again), () => Chosen()?.Protection == Protection.None);
        var form = new Form(key is null ? keyField : null!, new Field(T("_Where"), where), nameField, protect, password);
        which.Changed += _ => shown.Refresh();
        form.Check(keyField, () => key is null && which.Chosen is null ? T("Choose a key.") : null);
        form.Check(nameField, () => WrongName(name.Text.Trim()));
        var panel = new SidePanel
        {
            Title = T("Put a key into an account"), Detail = key?.Name ?? "", HelpSubject = "files", Previous = window.Panel,
            Body = new Stack(new Notice { Outcome = Outcome.Information, Message = T("You rarely need this. While the vault is open, your keys work there without a file. As a file the key also works without SSH Manager, and every program of that account can take it.") }, form)
        };
        panel.SetCommands(new Command(T("Cancel"), window.ClosePanel), form.Submit(T("Put it there"), async () =>
        {
            var one = Chosen()!;
            var there = where.Chosen!.Value;
            using var known = password.Taken();
            using var typed = one.Protection == Protection.None && !passphrase.IsEmpty ? passphrase.Copied() : null;
            bool isWrong = false;
            var found = await Written(window, async evenOpen =>
            {
                var made = await window.Desk.PutThere(one, there, name.Text.Trim(), typed, known, evenOpen);
                isWrong = made is null;
                return made;
            });
            if (isWrong) password.Wrong();
            if (found is null) return;
            Done(window, found, T("{0} lies in {1}", name.Text.Trim(), there.Shown), one.Protection == Protection.None && typed is null ? T("Nothing protects the file. Whoever gets it can use the key.") : T("It has its passphrase."), one.Protection == Protection.None && typed is null);
        }));
        return panel;
    }

    public static SidePanel Make(MainWindow window, FilePlace place)
    {
        bool isOpen = window.Desk.Now.IsOpen;
        var (where, login) = Places(window, place);
        where.Other = login.IsHidden ? null : login;
        var kind = new KindChoice();
        RadioButton forSsh = Choice.Pick("form", T("For ssh, Git and most programs"), T("Two files: the key and its public half")), putty = Choice.Pick("form", T("For PuTTY, WinSCP and FileZilla"), T("One file that ends with .ppk"));
        forSsh.IsChecked = true;
        string Usual() => kind.Kind switch { KeyKind.Rsa or KeyKind.Rsa3072 => "id_rsa", KeyKind.Ecdsa or KeyKind.Ecdsa384 or KeyKind.Ecdsa521 => "id_ecdsa", _ => "id_ed25519" } + (putty.IsChecked == true ? ".ppk" : "");
        TextBox name = new() { Text = FreeName(window, place, "id_ed25519") }, comment = new();
        string proposed = name.Text;
        // The name goes along with the kind until the person writes another one.
        void Propose() { if (name.Text == proposed) name.Text = proposed = FreeName(window, where.Chosen?.Value ?? place, Usual()); }
        kind.Changed += Propose;
        where.Changed += _ => Propose();
        putty.Checked += (_, _) => { Propose(); if (!name.Text.EndsWith(".ppk", StringComparison.OrdinalIgnoreCase)) name.Text += ".ppk"; };
        putty.Unchecked += (_, _) => { Propose(); if (name.Text.EndsWith(".ppk", StringComparison.OrdinalIgnoreCase)) name.Text = name.Text[..^4]; };
        var nameField = new Field(T("_File name"), name, T("ssh tries id_ed25519, id_rsa and id_ecdsa by itself. For another name you tell it where the file is."));
        var passphrase = new SecretField(T("_Passphrase"), SecretMode.New) { CanMake = false };
        var again = new SecretField(T("_Once more"), SecretMode.Repeat) { Of = passphrase };
        var (protection, none) = KindChoice.Passphrase(passphrase, again, T("Whoever gets the file can then use the key."));
        TextBox inVault = new();
        var vaultField = new Field(T("_Name in the vault"), inVault, T("For example Home, or Client North."));
        var also = Choice.Tick(T("Put it into the vault too"), T("Then you have it when this file or this Linux is gone."));
        also.IsChecked = isOpen;
        var form = new Form(new Field(T("_Where"), where), nameField,
            new Summary(T("Kind and comment"), () => comment.Text.Trim() is { Length: > 0 } words ? T("{0}, {1}", kind.Words, words) : kind.Words, new Stack(kind.Element, new Field(T("_Comment"), comment, T("It stands behind the public key, for example what the key is for.")))),
            protection, new Summary(T("Form of the file"), () => putty.IsChecked == true ? T("For PuTTY, WinSCP and FileZilla") : T("For ssh, Git and most programs"), Choice.Group(T("Which programs open it"), forSsh, putty)), isOpen ? Choice.With(also, vaultField) : null!);
        form.Check(nameField, () => WrongName(name.Text.Trim()) ?? (FreeName(window, where.Chosen?.Value ?? place, name.Text.Trim()) != name.Text.Trim() ? T("A file with this name lies there already.") : null));
        form.Check(vaultField, () => also.IsChecked != true ? null : inVault.Text.Trim() is not { Length: > 0 } typed ? T("Give it a name.") : window.Desk.Now.Keys.Any(other => other.Name == typed) ? T("Another key has this name.") : null);
        var panel = new SidePanel { Title = T("Make a key as a file"), HelpSubject = "files", Previous = window.Panel, Body = isOpen ? new Stack(Words.Small(T("For most people the vault alone is better: New key, on the page Keys.")), form) : form };
        panel.SetCommands(new Command(T("Cancel"), window.ClosePanel), form.Submit(T("Make the key"), async () =>
        {
            var there = where.Chosen!.Value;
            using var typed = none.IsChecked == true ? null : passphrase.Taken();
            string? kept = isOpen && also.IsChecked == true ? inVault.Text.Trim() : null;
            if (await Written(window, async evenOpen => (FilesNow?)await window.Desk.MakeThere(there, name.Text.Trim(), kind.Kind, comment.Text.Trim(), typed, kept, evenOpen, putty.IsChecked == true)) is not { } found) return;
            Done(window, found, T("The key {0} lies in {1}", name.Text.Trim(), there.Shown), typed is null ? T("Nothing protects the file. Whoever gets it can use the key.") : kept is null ? T("Keep its passphrase well. Nobody can bring it back.") : T("Your vault has it too, with its passphrase."), typed is null);
        }));
        return panel;
    }

    /// <summary>A key file was made. The page shows it, and the result stands above.</summary>
    private static void Done(MainWindow window, FilesNow found, string title, string message, bool isOpen)
    {
        window.ShowFiles();
        window.Files.Put(found);
        window.Finish(title, found.Word.Length > 0 ? found.Word : message, outcome: isOpen || found.Word.Length > 0 ? Outcome.Warning : Outcome.Verified);
    }

    // ---- Repairing and deleting

    public static async Task Repair(MainWindow window, FileNow file)
    {
        if (!await window.Ask(BeforeRepair(file))) return;
        var found = await window.Desk.Repair(file);
        window.Files.Put(found);
        var now = found.Files.FirstOrDefault(one => one.Path == file.Path);
        window.Finish(T("{0} is repaired", file.Name), found.Word.Length > 0 ? found.Word : now is { Trouble: [var left, ..] } ? T("One thing is left: {0}.", Sentences.Of(left)) : T("ssh takes it now. The key is the same as before."), outcome: now is { Trouble.IsEmpty: false } ? Outcome.Warning : Outcome.Verified);
    }

    /// <summary>What the button of a repair says, by what is wrong first.</summary>
    public static string RepairWords(FileNow file) => file.Trouble[0] switch
    {
        FileTrouble.OpenToOthers => T("Make it private…"),
        FileTrouble.BadLines => T("Fix its lines…"),
        FileTrouble.NoHalf => T("Write .pub…"),
        _ => T("Fix .pub…")
    };

    /// <summary>What a repair changes and what stays, before anything happens.</summary>
    public static ConfirmPanel BeforeRepair(FileNow file)
    {
        var panel = new ConfirmPanel(T("Repair {0}?", file.Name), T("Repair it"), file.Path, danger: false) { HelpSubject = "files" };
        var changes = new Stack(Words.Section(T("What changes")));
        foreach (var trouble in file.Trouble)
            if (trouble switch
            {
                FileTrouble.OpenToOthers => T("Only this account can read the file. Now others can, and ssh refuses it."),
                FileTrouble.BadLines => T("The lines of the file are written as ssh wants them."),
                FileTrouble.NoHalf => T("The public half is written beside it, as {0}.", file.Name + ".pub"),
                FileTrouble.OtherHalf => T("The public file beside it belongs to another key. It gets another name, and the right one is written."),
                _ => ""
            } is { Length: > 0 } words) changes.Children.Add(new PanelLine("edit", words));
        panel.With(changes);
        panel.Stays([T("The key itself. Every server and Git site still knows it"), file.HasPassphrase ? T("Its passphrase") : T("It still has no passphrase")]);
        return panel;
    }

    /// <summary>A private key goes for good. So the person sees first whether the vault has it, what opens with it, and how to take it in.</summary>
    public static async Task Delete(MainWindow window, FileNow file)
    {
        var use = await window.Desk.WhoUses(file);
        bool isOpen = window.Desk.Now.IsOpen;
        if (!use.IsLast || !isOpen)
        {
            await Delete(window, file, use);
            return;
        }
        var panel = new SidePanel
        {
            Title = T("Only this file has the key"), Detail = file.Path, HelpSubject = "files", Previous = window.Panel,
            Body = new Stack(Words.Body(T("Your vault doesn't have {0}. Once the file is deleted, nobody can bring the key back.", file.Name)), Uses(use), Words.Small(T("Take it in first, and only the file goes.")))
        };
        panel.SetCommands(new Command(T("Cancel"), window.ClosePanel), new Command(T("Delete it all the same…"), () => Delete(window, file, use)), new Command(T("Take it in first…"), () => TakeIn(window, file, async _ =>
        {
            window.ClosePanelsHere();
            await Delete(window, file, await window.Desk.WhoUses(file));
        })));
        window.Open(panel);
    }

    private static async Task Delete(MainWindow window, FileNow file, FileUse use)
    {
        bool isKnown = use.InVault is not null;
        var question = new ConfirmPanel(T("Delete {0}?", file.Name), T("Delete the key file"),
            use.InVault is { Length: > 0 } ? T("Your vault has the same key, so nothing is lost.")
            : !use.Others.IsEmpty ? T("The same key also lies in {0}.", Say.Together(use.Others))
            : isKnown ? T("Nobody can bring it back.") : T("No vault is open, so we can't say whether you have this key anywhere else. Nobody can bring it back.")) { HelpSubject = "files" };
        question.Goes(Both(file));
        string[] stays = [.. use.InVault is { Length: > 0 } name ? [T("The key {0} in your vault", name)] : Array.Empty<string>(), .. use.Others.Select(other => T("{0}, with the same key", other)), T("The public half on your servers, until somebody takes it out there")];
        question.Stays(stays);
        if (use.InVault is { Length: > 0 }) question.Backup(use.IsInBackup ? T("Your last backup has this key") : T("No backup has this key yet"), use.IsInBackup ? State.Active : State.Caution);
        question.With(Uses(use));
        if (use.IsLast) question.Type(file.Name);
        if (!await window.Ask(question)) return;
        var found = await window.Desk.Delete(file);
        window.Files.Put(found);
        window.Finish(T("{0} is deleted", file.Name), found.Word.Length > 0 ? found.Word : use.InVault is { Length: > 0 } own ? T("Your vault still has the key, as {0}.", own) : "", outcome: found.Word.Length > 0 ? Outcome.Warning : Outcome.Verified);
    }

    /// <summary>What stops working when the file goes.</summary>
    private static Stack Uses(FileUse use)
    {
        var parts = new Stack();
        void Line(string glyph, string title, string detail, bool isRisk = false) => parts.Children.Add(new PanelLine(glyph, title, detail) { DetailState = isRisk ? State.Caution : null });
        if (!use.Places.IsEmpty) Line("server", Say.Together(use.Places), T("Opens with this key, as your vault says"));
        if (!use.Hosts.IsEmpty) Line("server", Say.Together([.. use.Hosts.Select(host => host == "*" ? T("Every server") : host)]), T("The settings of ssh there name this file"), true);
        if (!use.Git.IsEmpty) Line("code", Say.Together(use.Git), T("These settings of Git there name this file"), true);
        if (use.IsUsual) Line("key", T("Perhaps others too"), T("ssh tries a file with this name at every server, and nobody keeps a list of that"), true);
        if (parts.Children.Count > 0) parts.Children.Insert(0, Words.Section(T("Who uses it")));
        else parts.Children.Add(Words.Small(T("No server in your vault and no setting of ssh or Git names it.")));
        return parts;
    }

    // ---- Trying a login

    /// <summary>Log in as ssh would do it there, without a terminal and without changing anything.</summary>
    /// <param name="first">The server to begin with, by its name.</param>
    public static SidePanel Access(MainWindow window, FilePlace place, string first = "")
    {
        var address = new TextBox { Text = first };
        var names = window.Desk.Now.IsOpen ? window.Desk.Now.Places.Where(one => !one.IsGit).Select(one => one.Name).ToArray() : [];
        var field = new Field(T("_Server"), address, T("What you type after ssh, for example mira@203.0.113.20."));
        var pick = new Picker<string>(T("Choose one of your servers")) { Options = [.. names.Select(name => new Option<string>(name, name) { Glyph = "server" })] };
        if (first.Length > 0) pick.Choose(first);
        pick.Changed += chosen => { if (chosen is not null) address.Text = chosen.Value; };
        var form = new Form(names.Length > 0 ? new Field(T("_From your vault"), pick) : null!, field);
        form.Check(field, () => address.Text.Trim().Length == 0 ? T("Type the server.") : null);
        AccessNow? answer = null;
        int round = 0;
        var shown = new Shown();
        var result = shown.Place(() => round, _ => answer is { } it ? new Stack(new Notice { Outcome = it.IsIn ? Outcome.Verified : Outcome.Warning, Title = it.IsIn ? T("You get in") : T("You don't get in"), Message = it.Words, Details = it.Said }) : new Stack());
        address.TextChanged += (_, _) => { if (answer is null) return; answer = null; round++; shown.Refresh(); };
        var panel = new SidePanel
        {
            Title = T("Test access"), Detail = T("From {0}", place.Shown), HelpSubject = "access", Previous = window.Panel,
            Body = new Stack(form, result, Words.Small(T("It logs in once and leaves again. Nothing is changed, no server key is trusted and no password is asked.")))
        };
        panel.SetCommands(new Command(T("Close"), window.ClosePanel), form.Submit(T("Test it"), async () =>
        {
            answer = await window.Desk.TryAccess(place, address.Text.Trim());
            round++;
            shown.Refresh();
        }));
        return panel;
    }
}
