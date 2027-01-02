using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Jsy.Desktop;
using Jsy.Desktop.Testing;
using static Jsy.Desktop.Testing.Checks;

namespace SshManager.Window.Tests;

/// <summary>A tunnel from the list of the servers: made, started, watched, changed, removed and brought back.</summary>
internal static class TunnelChecks
{
    private static SidePanel? Panel(TestWindow window) => ((MainWindow)window.Window).Panel;
    private static TextBox Box(TestWindow window, string field) => Parts<TextBox>(Parts<Field>(Panel(window)!).First(one => one.IsVisible && AutomationProperties.GetName(one.Input) == field)).First();

    public static (string, Action)[] Jobs(Func<Desk, TimeSpan, MainWindow> make)
    {
        TestWindow Start(Desk desk) => new(make(desk, default));
        (MainWindow Main, Invented Desk) Both(TestWindow window) => ((MainWindow)window.Window, Reached.Behind(((MainWindow)window.Window).Desk));
        return
        [
            ("A tunnel is made, runs, stops, goes and comes back", () =>
            {
                using var window = Start(Invented.Usual);
                var (main, desk) = Both(window);
                main.Open(TunnelPanels.New(main, TunnelKind.ToThere));
                window.Render();
                // Nothing is saved while something is missing.
                window.Invoke("Save and start");
                Check(!desk.Done.Any(one => one.StartsWith("save", StringComparison.Ordinal)), "A tunnel without a name and a goal was saved.");
                Box(window, "To").Text = "db.internal";
                Box(window, "Name").Text = "Shop database";
                window.Invoke("Save and start");
                Check(!desk.Done.Any(one => one.StartsWith("save", StringComparison.Ordinal)), "A goal without a port was saved.");
                Box(window, "To").Text = "db.internal:5432";
                window.Invoke("Save and start");
                window.Until(() => desk.Now.Tunnels is [{ IsOn: true }], "The tunnel does not run.");
                Check(desk.Done.Contains("save tunnel Shop database ToThere home-server 5433 db.internal:5432 Ubuntu False") || desk.Done.Any(one => one.StartsWith("save tunnel Shop database ToThere ", StringComparison.Ordinal) && one.EndsWith(" 5433 db.internal:5432 Ubuntu False", StringComparison.Ordinal)), "Something else was saved: " + string.Join(", ", desk.Done));
                Check(Panel(window) is null, "The form stayed open.");

                // The panel follows what the tunnel does, also when nobody here did it.
                main.Open(main.Servers.Of(desk.Now.Tunnels[0]));
                window.Render();
                // The keyboard was used last, and a panel that wanted to take the place of this one would stay away.
                window.Press(Key.LeftCtrl);
                desk.Breaks(desk.Now.Tunnels[0], "web-1 doesn't answer.");
                window.Until(() => Parts<Notice>(Panel(window)!).Any(one => one.Title == "web-1 doesn't answer."), "The panel doesn't say that the connection is gone.");
                window.Invoke("Stop");
                window.Until(() => desk.Now.Tunnels is [{ IsOn: false }], "The tunnel goes on.");

                // A switch counts at once.
                window.Toggle("Start it with Ubuntu");
                window.Until(() => desk.Now.Tunnels[0].StartsWithLinux, "The switch does nothing.");

                _ = TunnelPanels.Commands(main, desk.Now.Tunnels[0]).Last().Run();
                window.Until(() => desk.Now.Tunnels.IsEmpty, "It was not removed.");
                window.Invoke("Undo");
                window.Until(() => desk.Now.Tunnels is [{ Name: "Shop database", StartsWithLinux: true }], "It did not come back.");
            }),
            ("One name goes out of one place and comes back, and the others stay", () =>
            {
                using var window = Start(Invented.Usual);
                var (main, desk) = Both(window);
                desk.Names["Ubuntu"] = NameState.Missing;
                main.Open(ServerPanels.Name(main, desk.Now.Places.First(place => place.Name == "web-1")));
                window.Render();
                bool Says(string words) => Parts<TextBlock>(Panel(window)!).Any(text => text.IsVisible && text.Text.Contains(words, StringComparison.Ordinal));
                window.Until(() => Says("ssh finds deploy@web-1.example") && Says("Missing. Another program"), "The panel doesn't say where the name is.");
                window.Invoke("Take it back");
                window.Until(() => Says("You took it back here"), "The name is still there.");
                Equal("name web-1  False", desk.Done[^1], "What was taken back");
                // Two places want it now. The first one is Windows.
                window.Invoke("Write it");
                window.Until(() => Says("ssh finds deploy@web-1.example"), "The name did not come back.");
                window.Invoke("Write it");
                window.Until(() => !Says("Missing. Another program"), "The name is still missing in the Linux.");
                Check(desk.Done.Contains("name web-1 Ubuntu True") && desk.Now.Places.Length == 4, "Something else was written: " + string.Join(", ", desk.Done));
                desk.Names["Ubuntu"] = NameState.Missing;
                window.Invoke("Check again");
                window.Until(() => Says("Missing. Another program"), "Nobody asked again.");
            }),
            ("A tunnel that does not start is saved once, and says why", () =>
            {
                using var window = Start(Invented.Usual);
                var (main, desk) = Both(window);
                desk.NoTunnel = "web-1 doesn't answer.";
                main.Open(TunnelPanels.New(main, TunnelKind.FromHere));
                window.Render();
                Box(window, "Name").Text = "My site";
                window.Invoke("Save and start");
                window.Until(() => desk.Now.Tunnels.Length == 1 && Panel(window) is null, "It was not saved.");
                window.Until(() => Parts<TextBlock>(window.Window).Any(text => text.IsVisible && text.Text.Contains("web-1 doesn't answer.", StringComparison.Ordinal)), "Nobody said why it did not start.");
                desk.NoTunnel = "";
                window.Invoke("Start");
                window.Until(() => desk.Now.Tunnels is [{ IsOn: true }], "The second start does nothing.");
                Equal(1, desk.Done.Count(one => one.StartsWith("save tunnel", StringComparison.Ordinal)), "How often it was saved");

                // Without a Linux nobody can make one, and the way there says it.
                desk.Show(Invented.Usual with { Pc = Invented.Usual.Pc with { Linux = [] } });
                Check(TunnelPanels.WhyNot(desk.Now) is not null, "A tunnel can be made without a Linux.");
                Check(desk.LooksAtTunnels > 0, "The list never looked what the tunnels do.");
            })
        ];
    }
}
