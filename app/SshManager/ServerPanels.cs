using System.Windows.Controls;
using Jsy.Desktop;

namespace SshManager.Window;

/// <summary>Everything about one server. It is a form, so what the person sees is what they can change.</summary>
internal static class ServerPanels
{
    /// <summary>The way for somebody who looks for it under "Add". The field on the first page takes the same.</summary>
    public static SidePanel New(MainWindow window)
    {
        var where = new TextBox();
        var field = new Field(T("_Address or ssh line"), where, T("For example mira@203.0.113.20, or the whole line that begins with ssh."));
        var form = new Form(field);
        form.Check(field, () => window.Desk.Read(where.Text) is null ? T("This is not the address of a server.") : null);
        var panel = new SidePanel { Title = T("A new server"), HelpSubject = "servers", Body = form };
        panel.SetCommands(new Command(T("Cancel"), window.ClosePanel), form.Submit(T("Connect"), () => window.Servers.Go(window.Desk.Visit(where.Text))));
        return panel;
    }

    /// <summary>So many servers are asked at the same time. A slow one doesn't hold the others up, and nobody's network is flooded.</summary>
    private const int AtOnce = 6;

    /// <summary>Would the logins work? The answers come as the servers give them, and closing the panel ends it.</summary>
    public static SidePanel Test(MainWindow window, IReadOnlyList<Place> places)
    {
        var stop = new CancellationTokenSource();
        var panel = new SidePanel { Title = places is [var one] ? T("Test {0}", one.Name) : T("Test all logins"), HelpSubject = "servers", Previous = window.Panel };
        panel.Closed += (_, _) => stop.Cancel();
        Command again = null!;
        again = new Command(T("Test again"), Begin);
        panel.SetCommands(new Command(T("Close"), window.ClosePanel), again);
        _ = Begin();
        return panel;

        async Task Begin()
        {
            again.Off = T("The test is running.");
            panel.Notices.Clear();
            var lines = places.Select(place => (Place: place, Line: new PanelLine(place.IsGit ? "code" : "server", place.Name, T("Asking it")))).ToArray();
            panel.Body = new Stack([Words.Body(T("We log in with your key and leave again. No terminal opens, and nobody is asked for anything.")), .. lines.Select(line => line.Line)]);
            using var turns = new SemaphoreSlim(AtOnce);
            var good = new List<string>();
            await Task.WhenAll(lines.Select(line => Ask(line.Place, line.Line)));
            again.Off = null;
            if (stop.IsCancellationRequested) return;
            string[] not = [.. places.Select(place => place.Name).Except(good)];
            if (places.Count == 1) return;
            if (not.Length == 0) panel.Notices.Tell(Outcome.Verified, Count("{0} login works.", "All {0} logins work.", good.Count));
            else panel.Notices.Tell(Outcome.Warning, good.Count == 0 ? T("None of them lets you in now.") : T("Everything works except {0}.", Say.Together(not)));

            async Task Ask(Place place, PanelLine line)
            {
                string words;
                bool isGood = false;
                try
                {
                    await turns.WaitAsync(stop.Token);
                    try
                    {
                        var found = await window.Desk.TryLogin(place, stop.Token);
                        (words, isGood) = (found.Words, found.IsGood);
                    }
                    finally { turns.Release(); }
                }
                catch (DeskProblem problem) { words = problem.Message; }
                catch (OperationCanceledException) { return; }
                if (isGood) good.Add(place.Name);
                (line.Detail, line.DetailState) = (words, isGood ? State.Active : State.Caution);
                // What helps stands in the words. This leads there.
                if (!isGood) line.End = place.IsGit ? new Command(T("See it"), () => { window.Open(GitPanels.Site(window, place)); }).Button(Look.Link) : new Command(T("Connect"), () => window.Servers.Go(window.Desk.Visit(place))).Button(Look.Link);
            }
        }
    }

    /// <summary>Where ssh knows a server by its name, and how this one name goes out or comes back. ssh itself says it, each time the panel opens.</summary>
    public static SidePanel Name(MainWindow window, Place place)
    {
        var stop = new CancellationTokenSource();
        var panel = new SidePanel { Title = T("The name {0}", place.Name), HelpSubject = "servers", Previous = window.Panel };
        panel.Closed += (_, _) => stop.Cancel();
        var pc = window.Desk.Now.Pc;
        (string Linux, PanelLine Line)[] lines = [.. pc.Windows ? new[] { ("", new PanelLine("laptop", "Windows", "")) } : [], .. pc.Linux.Where(one => one.IsOn).Select(one => (one.Name, new PanelLine("terminal", one.Shown, "")))];
        if (lines.Length == 0)
        {
            panel.Body = new Notice { Outcome = Outcome.Information, Message = T("Your keys don't work in any terminal yet, so ssh knows none of your servers. Switch Windows or a Linux on in the settings first.") };
            panel.SetCommands(new Command(T("Close"), window.ClosePanel));
            return panel;
        }
        Command again = null!;
        again = new Command(T("Check again"), Check, "refresh");
        panel.Body = new Stack([Words.Body(T("Where it is written, you type {0}. The names of your other servers stay as they are.", place.Command)), Words.Section(T("Where ssh knows this name")), .. lines.Select(one => one.Line),
            Words.Small(T("A name that you take back stays away until you write it again here. The server stays in your vault."))]);
        panel.SetCommands(again);
        _ = Check();
        return panel;

        async Task Check()
        {
            again.Off = T("ssh is being asked.");
            await Task.WhenAll(lines.Select(one => Ask(one.Linux, one.Line)));
            again.Off = null;
        }

        async Task Ask(string linux, PanelLine line)
        {
            (line.Detail, line.DetailState, line.End) = (T("Asking ssh there"), null, null);
            try { Say(linux, line, await window.Desk.LookAtName(place, linux, stop.Token)); }
            catch (DeskProblem problem) { (line.Detail, line.DetailState) = (problem.Message, State.Caution); }
            catch (OperationCanceledException) { }
        }

        void Say(string linux, PanelLine line, NameNow now)
        {
            (line.Detail, line.DetailState) = (now.Words, now.State switch { NameState.Written => State.Active, NameState.TakenBack => State.Inactive, _ => State.Caution });
            bool isThere = now.State is NameState.Written or NameState.Other;
            line.End = new Command(isThere ? T("Take it back") : T("Write it"), async () => Say(linux, line, await window.Desk.SetName(place, linux, !isThere))).Button();
        }
    }

    public static SidePanel Details(MainWindow window, Place place)
    {
        TextBox name = new() { Text = place.Name }, who = new() { Text = place.Who };
        Field nameField = new(T("_Name"), name, T("In a terminal: {0}", place.Command)), whoField = new(T("_Login and address"), who);
        var key = KeyPicker.ForServer(window);
        key.Choose(place.Key);
        var port = new NumberField(T("_Port"), 1, 65535) { Value = place.Port };
        // A server can stand behind another one, which is then the only way to it.
        var through = new Picker<string>(T("Directly")) { Options = [new("", T("Directly")), .. window.Desk.Now.Places.Where(other => !other.IsGit && other.Id != place.Id).Select(other => new Option<string>(other.Name, T("Through {0}", other.Name)) { Glyph = "server", Detail = other.Who })] };
        through.Choose(place.Through);
        var handOn = Choice.Tick(T("Programs on this server may ask for my keys"), T("Needed to go on from there to another server. Every use asks you first."));
        handOn.IsChecked = place.MayHandOn;
        RadioButton itself = Choice.Pick("rule", T("By itself"), T("While the vault is open")), each = Choice.Pick("rule", T("Ask me each time"), T("Only at this server. At the others this key works as before."));
        // Without a rule of its own the server follows the key that is chosen above.
        bool? own = place.AsksEachTime;
        bool follows = false;
        void Follow()
        {
            if (own is not null) return;
            follows = true;
            bool asks = window.Desk.Now.Keys.Any(one => one.Name == (key.Chosen?.Value ?? "") && one.AsksEachTime);
            (itself.IsChecked, each.IsChecked) = (!asks, asks);
            follows = false;
        }
        if (own is { } asked) (itself.IsChecked, each.IsChecked) = (!asked, asked);
        Follow();
        itself.Checked += (_, _) => { if (!follows) own = false; };
        each.Checked += (_, _) => { if (!follows) own = true; };
        key.Changed += _ => Follow();
        var form = new Form(nameField, whoField, new Field(T("_Key"), key), Choice.Group(T("How the key opens here"), itself, each), new Summary(T("The way there"), () => (through.Chosen is { Value.Length: > 0 } first ? handOn.IsChecked == true ? T("Port {0}, through {1}, hands my keys on", port.Value, first.Value) : T("Port {0}, through {1}", port.Value, first.Value) : handOn.IsChecked == true ? T("Port {0}, directly, hands my keys on", port.Value) : T("Port {0}, directly", port.Value)), new Stack(port, new Field(T("Th_rough"), through), handOn)));
        form.Check(nameField, () => name.Text.Trim() is not { Length: > 0 } typed ? T("Give it a name.") : window.Desk.Now.Places.Any(other => other.Id != place.Id && string.Equals(other.Name, typed, StringComparison.OrdinalIgnoreCase)) ? T("Another place has this name.") : null);
        form.Check(whoField, () => who.Text.Split('@') is [{ Length: > 0 }, { Length: > 0 }] ? null : T("Type it like mira@192.168.1.20."));
        var trusted = place.Trusted is { } known ? new Stack(Words.Section(T("Its server key")), new Fingerprint(known.Key.Kind, known.Key.Value) { IsShort = true }, Words.Small(T("You have trusted it since {0}. If the server ever shows another one, we stop before anything is sent.", Lang.Date(known.Since)))) : null;
        var panel = new SidePanel
        {
            Title = place.Name, HelpSubject = "servers",
            Status = place.State switch { PlaceState.Stopped => new StateLabel(T("Another server key"), State.Error), PlaceState.NotTried => new StateLabel(T("Not used yet"), State.Inactive, "neverDone"), _ => new StateLabel(T("Works"), State.Active) },
            Body = new Stack(form, place.Used is { } at ? new Fact(T("Last time"), Lang.When(at)) : null!, trusted!)
        };
        var save = form.Submit(T("Save changes"), () =>
        {
            window.Desk.Change(place with { Name = name.Text.Trim(), Who = who.Text.Trim(), Key = key.Chosen?.Value ?? "", Port = (int)(port.Value ?? 22), Through = through.Chosen?.Value ?? "", MayHandOn = handOn.IsChecked == true, AsksEachTime = own });
            window.ClosePanel();
        });
        void Look() => save.Off = form.IsChanged ? null : T("Nothing was changed.");
        form.Changed += Look;
        Look();
        panel.SetCommands(new Command(place.State == PlaceState.Stopped ? T("See why") : T("Connect"), () => window.Servers.Go(window.Desk.Visit(place))), save);
        return panel;
    }
}
