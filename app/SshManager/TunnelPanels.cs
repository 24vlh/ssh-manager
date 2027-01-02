using System.Windows;
using System.Windows.Controls;
using Jsy.Desktop;

namespace SshManager.Window;

/// <summary>A way through a server that stays open for other programs: a database behind it, a page of this PC shown on it, or the browser.</summary>
internal static class TunnelPanels
{
    public static Place Row(Desk desk, Tunnel way) =>
        new(way.Id, way.Name, way.Kind == TunnelKind.FromHere ? T("{0}, shown on {1}", way.Goal, way.Address) : T("{0} through {1}", way.Address, way.Through), desk.Places.FirstOrDefault(place => place.Name == way.Through)?.Key ?? "", PlaceState.Works, null, "") { Tunnel = way };

    public static RowState Now(Tunnel way) => way.Trouble.Length > 0 ? new RowState { Label = T("No connection"), Detail = way.Trouble, State = State.Error }
        : way.Since is { } since ? new RowState { Label = T("Runs since {0}", Lang.When(since)), State = State.Active }
        : new RowState { Label = T("Off"), State = State.Inactive };

    public static IEnumerable<Command> Commands(MainWindow window, Tunnel way) =>
    [
        new Command(T("Details"), () => { window.Open(window.Servers.Of(way)); }, "connection"),
        new Command(T("Change…"), () => { window.Open(New(window, way.Kind, way)); }, "edit"),
        new Command(T("Copy its address"), () => { Clipboard.SetText(way.Address); }, "copy", "Ctrl+C") { IsHidden = way.Kind == TunnelKind.FromHere },
        null!,
        new Command(T("Remove"), () => Remove(window, way), "delete", "Delete") { IsDanger = true }
    ];

    /// <summary>Why there can't be a tunnel yet, or null.</summary>
    public static string? WhyNot(Desk desk) => !desk.Places.Any(place => !place.IsGit) ? T("It needs a server. Add one first.")
        : !desk.Pc.Linux.Any(one => one.IsOn) ? T("It runs in a Linux. Switch one on in the settings first.") : null;

    public static async Task Start(MainWindow window, Tunnel way)
    {
        await window.Desk.Start(way);
        window.Tell(Outcome.Verified, way.Kind == TunnelKind.FromHere ? T("Programs on {0} reach it at {1}.", way.Through, $"localhost:{way.Port}") : T("Your program reaches it at {0}.", way.Address), title: T("{0} runs", way.Name));
    }

    public static async Task Stop(MainWindow window, Tunnel way)
    {
        await window.Desk.Stop(way);
        window.Tell(Outcome.Verified, way.StartsWithLinux ? T("It starts again together with {0}.", Runs(way)) : T("Nothing goes through it any more."), title: T("{0} is stopped", way.Name));
    }

    private static async Task Remove(MainWindow window, Tunnel way)
    {
        await window.Desk.Remove(way);
        window.Finish(T("{0} is removed", way.Name), T("The server stays in your vault."), new Command(T("Undo"), async () =>
        {
            var back = await window.Desk.Save(way with { Id = "" });
            if (way.IsOn) await window.Desk.Start(back);
        }, "undo"));
    }

    private static string Runs(Tunnel way) => FilePlace.In(way.Linux).Shown;

    /// <summary>A new tunnel, or one that exists.</summary>
    public static SidePanel New(MainWindow window, TunnelKind first, Tunnel? old = null)
    {
        var desk = window.Desk.Now;
        var kind = first;
        var places = desk.Places.Where(place => !place.IsGit).ToArray();
        var linux = desk.Pc.Linux.Where(one => one.IsOn).ToArray();
        // WSL Manager can have one through a server that isn't in the vault.
        bool isForeign = old is not null && places.All(place => place.Name != old.Through);
        var through = new Picker<string>("") { Options = [.. places.Select(place => new Option<string>(place.Name, place.Name) { Glyph = "server", Detail = place.Who }), .. isForeign ? new[] { new Option<string>(old!.Through, old.Through) { Glyph = "server" } } : []] };
        through.Choose(old?.Through ?? places.FirstOrDefault()?.Name ?? "");
        var runs = new Picker<string>("") { Options = [.. linux.Select(one => new Option<string>(one.Name, one.Shown) { Glyph = "terminal" })] };
        runs.Choose(old?.Linux ?? linux.FirstOrDefault()?.Name ?? "");
        TextBox goal = new() { Text = old is { Kind: TunnelKind.ToThere } ? old.Goal : "" }, mine = new() { Text = old is { Kind: TunnelKind.FromHere } ? old.Goal : "localhost:3000" }, name = new() { Text = old?.Name ?? "" };
        var port = new NumberField(T("_Port here"), 1, 65535) { Value = old?.Port ?? (first switch { TunnelKind.FromHere => 8080, TunnelKind.Browse => 1080, _ => 5433 }) };
        var there = new NumberField(T("_Port on the server"), 1, 65535) { Value = old?.Port ?? 8080 };
        Field far = new(T("_To"), goal, T("As the server sees it, for example db.internal:5432.")), near = new(T("_What of mine"), mine, T("The address at which you open it yourself."));
        var called = new Field(T("_Name"), name);
        // Its words name the Linux that is chosen.
        CheckBox with = null!;
        var start = new Border();
        void Name()
        {
            bool on = with?.IsChecked ?? old?.StartsWithLinux ?? false;
            with = Choice.Switch(T("Start it with {0}", runs.Chosen?.Title ?? "Linux"), T("And again when the connection breaks"));
            (with.IsChecked, start.Child) = (on, with);
        }
        Name();
        runs.Changed += _ => Name();
        RadioButton Way(TunnelKind one, string title, string detail)
        {
            var pick = Choice.Pick("tunnel", title, detail);
            pick.IsChecked = one == first;
            pick.Checked += (_, _) => { kind = one; Fit(); };
            return pick;
        }
        var form = new Form(
            Choice.Group(T("What is it for?"),
                Way(TunnelKind.ToThere, T("Reach something behind the server"), T("For example a database")),
                Way(TunnelKind.FromHere, T("Show something of mine on the server"), T("For example a site that you are making")),
                Way(TunnelKind.Browse, T("Browse through the server"), T("A SOCKS proxy for the browser"))),
            new Field(T("_Through"), through), far, near, port, there, called, new Field(T("_Where it runs"), runs), start);
        form.Check(called, () => name.Text.Trim().Length == 0 ? T("Give it a name.") : null);
        form.Check(far, () => kind != TunnelKind.ToThere || LinuxTunnel.IsGoal(goal.Text.Trim()) ? null : T("Type it like db.internal:5432."));
        form.Check(near, () => kind != TunnelKind.FromHere || LinuxTunnel.IsGoal(mine.Text.Trim()) ? null : T("Type it like localhost:3000."));
        void Fit()
        {
            far.Visibility = kind == TunnelKind.ToThere ? Visibility.Visible : Visibility.Collapsed;
            near.Visibility = there.Visibility = kind == TunnelKind.FromHere ? Visibility.Visible : Visibility.Collapsed;
            port.Visibility = kind == TunnelKind.FromHere ? Visibility.Collapsed : Visibility.Visible;
        }
        Fit();
        var panel = new SidePanel { Title = old is null ? T("A new tunnel") : old.Name, HelpSubject = "servers", Body = form };
        panel.SetCommands(new Command(T("Cancel"), window.ClosePanel), form.Submit(old is null ? T("Save and start") : T("Save changes"), async () =>
        {
            string far = kind switch { TunnelKind.ToThere => goal.Text.Trim(), TunnelKind.FromHere => mine.Text.Trim(), _ => "" };
            var saved = await window.Desk.Save(new Tunnel(old?.Id ?? "", name.Text.Trim(), kind, through.Chosen!.Value, (int)((kind == TunnelKind.FromHere ? there : port).Value ?? 0), far, runs.Chosen!.Value, with.IsChecked == true, null));
            // It is saved now, whatever the server says. A second press would save another one.
            window.ClosePanel();
            if (old is { IsOn: false })
            {
                window.Tell(Outcome.Verified, T("It counts from the next start on."), title: T("{0} is saved", saved.Name));
                return;
            }
            try { await Start(window, saved); }
            catch (DeskProblem problem) { window.Tell(Outcome.Warning, problem.Message, new Command(T("Start"), () => Start(window, saved)), T("{0} is saved, and it didn't start", saved.Name)); }
        }));
        return panel;
    }

    /// <param name="open">The panel that shows this tunnel already. It changes where it stands, so it follows also while the person uses the keyboard, and the keyboard stays in it.</param>
    public static SidePanel Details(MainWindow window, Tunnel way, SidePanel? open = null)
    {
        var desk = window.Desk.Now;
        var server = desk.Places.FirstOrDefault(place => place.Name == way.Through && !place.IsGit);
        bool runs = way.IsOn;
        PanelLine mine = way.Kind == TunnelKind.FromHere ? new("terminal", way.Goal, T("In {0}", Runs(way))) : new("terminal", way.Address, T("In {0} and in Windows", Runs(way))),
            far = way.Kind switch
            {
                TunnelKind.FromHere => new("server", way.Address, T("Programs on {0} open it there", way.Through)),
                TunnelKind.Browse => new("globe", T("Every page"), T("As if you were at {0}", way.Through)),
                _ => new("server", way.Goal, T("Seen from {0}", way.Through))
            };
        var route = new Route(mine, far) { State = way.Trouble.Length > 0 ? RouteState.Failed : runs ? RouteState.Connected : RouteState.Ready, Text = T("Through {0}", way.Through) };
        var with = Choice.Switch(T("Start it with {0}", Runs(way)), T("And again when the connection breaks"), () => (window.Desk.Now.Tunnels.FirstOrDefault(one => one.Id == way.Id) ?? way).StartsWithLinux, on => window.Desk.StartWithLinux(way, on));
        var body = new Stack();
        if (way.Trouble.Length > 0) body.Children.Add(new Notice { Outcome = Outcome.Failure, Title = way.Trouble, Message = T("The tunnel tries again every 10 seconds. Nothing goes through it meanwhile."), Action = new Command(T("Test the login"), () => { window.Open(ServerPanels.Test(window, [server!])); }) { IsHidden = server is null }.Button() });
        body.Children.Add(route);
        if (way.Kind != TunnelKind.FromHere) body.Children.Add(new Fact(way.Kind == TunnelKind.Browse ? T("SOCKS proxy for the browser") : T("Address for your program"), way.Address) { CanCopy = true });
        body.Children.Add(with);
        if (server is { Key.Length: > 0 }) body.Children.Add(new PanelLine("key", T("Opens with the key {0}", server.Key), T("It has to be ready in {0} before the tunnel can start", Runs(way))));
        body.Children.Add(new PanelLine("information", T("It keeps {0} running", Runs(way)), T("The tunnel goes on when you close this app. WSL Manager shows the same one.")));
        var panel = open ?? new SidePanel { HelpSubject = "servers" };
        (panel.Title, panel.Body) = (way.Name, body);
        panel.Status = way.Trouble.Length > 0 ? new StateLabel(T("No connection"), State.Error) : runs ? new StateLabel(T("Runs"), State.Active) : new StateLabel(T("Off"), State.Inactive);
        panel.SetCommands(new Command(T("Change…"), () => { window.Open(New(window, way.Kind, way)); }), new Command(runs ? T("Stop") : T("Start"), () => runs ? Stop(window, way) : Start(window, way)));
        return panel;
    }
}
