using System.Windows.Controls;
using Jsy.Desktop;
using Jsy.Desktop.Testing;
using static Jsy.Desktop.Testing.Checks;

namespace SshManager.Window.Tests;

/// <summary>What a person does with the vault and what is in it, pressed from the first button to the last.</summary>
internal static class VaultChecks
{
    private static SidePanel? Panel(TestWindow window) => ((MainWindow)window.Window).Panel;
    private static IDesk DeskOf(TestWindow window) => ((MainWindow)window.Window).Desk;
    private static bool Says(TestWindow window, string words) => Parts<TextBlock>(window.Window).Any(text => text.IsVisible && text.Text.Contains(words, StringComparison.Ordinal));
    private static CheckBox Tick(TestWindow window, string words) => Parts<CheckBox>(Panel(window)!).First(tick => tick.IsVisible && System.Windows.Automation.AutomationProperties.GetName(tick).StartsWith(words, StringComparison.Ordinal));
    private static Button Press(TestWindow window, string words) => Parts<Button>(Panel(window)!).First(button => button.IsVisible && button.Content as string == words);
    private static TextBox Named(TestWindow window, string label) => Parts<TextBox>(Panel(window)!).First(box => box.IsVisible && System.Windows.Automation.AutomationProperties.GetName(box) == label);

    /// <param name="make">Makes the window with these invented things.</param>
    public static IEnumerable<(string, Action)> Jobs(Func<Desk, TimeSpan, MainWindow> make) =>
    [
        ("A backup goes to the folder that the person chose, and by itself only when they want it", () =>
        {
            using var window = new TestWindow(make(Invented.Usual with { Vault = Invented.Usual.Vault! with { Backup = null } }, default));
            window.Steps.Page("Vault");
            window.Steps.Press("Back up…");
            window.Until(() => Panel(window)?.Title == "Back up", "Nobody asked where the backup goes.");
            Check(Tick(window, "Do it by itself").IsChecked == true, "The first backup doesn't offer to repeat itself.");
            Parts<PathField>(Panel(window)!).First().Value = @"E:\Backups";
            Tick(window, "Do it by itself").IsChecked = false;
            window.Invoke("Back up now");
            window.Until(() => Panel(window) is null, "The panel did not close.");
            Equal((@"E:\Backups", false), (DeskOf(window).Now.Vault!.Backup!.Folder, DeskOf(window).Now.Vault!.Backup!.ByItself), "The backup is not what the person chose");
            Check(Parts<Notice>(window.Window).Any(notice => notice.IsVisible && notice.Title == @"Backed up to E:\Backups"), "Nobody said that it worked.");
        }),
        ("A backup that failed is made again with one press", () =>
        {
            using var window = new TestWindow(make(Invented.NoBackup, default));
            window.Steps.Page("Vault");
            Check(Says(window, "The last backup didn't work"), "Nobody said that the backup failed.");
            window.Invoke("Try again");
            window.Until(() => DeskOf(window).Now.Vault!.Backup is { Problem: "", ByItself: true }, "The backup was not made again.");
            window.Until(() => Says(window, "If this drive breaks, nothing is lost"), "The page still says that it failed.");
        }),
        ("The recovery code goes only with the password", () =>
        {
            using var window = new TestWindow(make(Invented.Usual, default));
            window.Steps.Page("Vault");
            window.Steps.Press("Remove");
            window.Until(() => Panel(window)?.Title == "Remove the recovery code", "Nobody asked before the code goes.");
            void Write(string words) => Parts<PasswordBox>(Parts<SecretField>(Panel(window)!).First()).First().Password = words;
            Write("wrong");
            window.Invoke("Remove the code");
            window.Until(() => Parts<Field>(Panel(window)!).Any(field => field.Error.Length > 0) || Parts<SecretField>(Panel(window)!).Any(field => field.Error.Length > 0), "Nobody said that the password is wrong.");
            Check(DeskOf(window).Now.Vault!.Code is not null, "A wrong password removed the code.");
            Write(Invented.Password);
            window.Invoke("Remove the code");
            window.Until(() => DeskOf(window).Now.Vault!.Code is null && Panel(window) is null, "The code is still there.");
            Check(Says(window, "Only the password opens your vault now."), "Nobody said what opens the vault now.");
        }),
        ("A vault that is gone while it is open is saved there again", () =>
        {
            using var window = new TestWindow(make(Invented.Of(VaultFile.GoneWhileOpen), default));
            string path = DeskOf(window).Now.Vault!.Path;
            Check(Says(window, "The file of your vault is gone"), "Nobody said that the file is gone.");
            window.Invoke("Save it there again");
            window.Until(() => DeskOf(window).Now.Vault!.File == VaultFile.Fine, "The vault was not saved.");
            Equal(path, DeskOf(window).Now.Vault!.Path, "The vault went somewhere else");
            window.Until(() => !Says(window, "The file of your vault is gone"), "The page still says that it is gone.");
        }),
        ("A vault that is missing is looked for again, and its backup can be opened", () =>
        {
            foreach (string way in new[] { "Look again", "Open the backup from" })
            {
                using var window = new TestWindow(make(Invented.Of(VaultFile.Missing), default));
                Check(Says(window, "Your vault isn't there"), "Nobody said that the vault is missing.");
                if (way == "Look again") window.Invoke(way);
                else Parts<LineButton>(window.Window).First(line => line.IsVisible && Parts<TextBlock>(line).Any(text => text.Text.StartsWith(way, StringComparison.Ordinal))).RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                window.Until(() => DeskOf(window).Now.Vault!.File == VaultFile.Fine && !Says(window, "Your vault isn't there"), $"\"{way}\" led nowhere.");
                Check(!DeskOf(window).Now.IsOpen, "A vault opened without its password.");
            }
        }),
        ("Another vault from the menu asks for its password", () =>
        {
            using var window = new TestWindow(make(Invented.Usual, default));
            window.Steps.Press("Vaults");
            window.Wait(TimeSpan.FromMilliseconds(300));
            window.Steps.Item("Studio North");
            window.Until(() => ((MainWindow)window.Window).Front is not null && !DeskOf(window).Now.IsOpen, "The other vault did not ask for its password.");
        }),
        ("Of two versions the later one is offered, and the person decides", () =>
        {
            foreach (bool other in new[] { true, false })
            {
                using var window = new TestWindow(make(Invented.Twice, default));
                window.Invoke("Choose one…");
                window.Until(() => Panel(window)?.Title == "web-1 was changed twice", "Nobody showed the two versions.");
                RadioButton[] versions = [.. Parts<RadioButton>(Panel(window)!).Where(one => one.IsVisible)];
                Equal(2, versions.Length, "Two versions are to choose from");
                Check(versions[0].IsChecked != true && versions[1].IsChecked == true, "The later version is not the one that is offered.");
                window.Invoke("Decide later");
                window.Until(() => Panel(window) is null, "The panel did not close.");
                Check(DeskOf(window).Now.Vault!.Conflicts.Length == 1, "Nothing was decided, and one version is gone.");
                window.Invoke("Choose one…");
                window.Until(() => Panel(window) is not null, "The two versions can't be seen again.");
                if (!other) Parts<RadioButton>(Panel(window)!).First(one => one.IsVisible).IsChecked = true;
                window.Invoke("Use this one");
                window.Until(() => Panel(window) is null, "The panel did not close.");
                Equal(other, Reached.Behind(DeskOf(window)).TookOther, "The other version was taken");
                Check(DeskOf(window).Now.Vault!.Conflicts.IsEmpty && !Says(window, "was changed twice"), "It still asks.");
            }
        }),
        ("A key gets another name, and none that another key has", () =>
        {
            using var window = new TestWindow(make(Invented.Usual, default));
            var main = (MainWindow)window.Window;
            var home = main.Desk.Now.Keys.First(key => key.Name == "Home");
            window.Steps.Page("Keys");
            main.Open(KeyPanels.Details(main, home));
            window.Render();
            Check(!Press(window, "Save changes").IsEnabled, "Nothing was changed, and it can be saved.");
            Named(window, "Name").Text = "Work";
            window.Invoke("Save changes");
            window.Until(() => Parts<Field>(Panel(window)!).Any(field => field.Error == "Another key has this name."), "Two keys can have the same name.");
            Equal("Home", main.Desk.Now.Keys.First(key => key.Id == home.Id).Name, "The key has the name of another one");
            Named(window, "Name").Text = "Desk at home";
            var asks = Tick(window, "Ask me each time");
            bool before = asks.IsChecked == true;
            asks.IsChecked = !before;
            window.Invoke("Save changes");
            window.Until(() => Panel(window) is null, "The panel did not close.");
            var now = main.Desk.Now.Keys.First(key => key.Id == home.Id);
            Equal(("Desk at home", !before, home.Fingerprint), (now.Name, now.AsksEachTime, now.Fingerprint), "The key is not what was saved");
        }),
        ("One key is locked in its menu, and only the password of the vault unlocks it", () =>
        {
            using var window = new TestWindow(make(Invented.Usual, default));
            var main = (MainWindow)window.Window;
            KeyNow Work() => main.Desk.Now.Keys.First(key => key.Name == "Work");
            Command Entry(string label) => KeysPage.Commands(main, Work()).First(one => one?.Words == label);
            window.Steps.Page("Keys");
            _ = Entry("Lock this key").Run();
            window.Until(() => Work().IsLocked && Says(window, "No program gets it"), "The list doesn't say that the key is locked.");
            Check(main.Desk.Now.Keys.Count(key => key.IsLocked) == 1 && main.Desk.Now.IsOpen, "More than this key was locked.");
            _ = Entry("Unlock this key…").Run();
            window.Until(() => Program.Asked is [{ IsVisible: true }], "Nobody asks for the password.");
            var question = Program.Asked[0];
            void Answer(string words)
            {
                Parts<PasswordBox>(question).First().Password = words;
                var button = Parts<Button>(question).First(one => one.Content as string == "Unlock the key");
                // A question ignores a press that comes too early.
                window.Until(() => { if (button.IsEnabled) button.RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); return Program.Asked.Length == 0 || Parts<SecretField>(question).First().Error.Length > 0; }, "The question doesn't answer.");
            }
            Answer("not the password");
            Check(Work().IsLocked && Program.Asked.Length == 1, "A wrong password unlocked the key.");
            Answer(Invented.Password);
            window.Until(() => !Work().IsLocked && Program.Asked.Length == 0 && !Says(window, "No program gets it"), "The key is still locked.");
        }),
        ("A key says who used it, and refused requests can be seen alone", () =>
        {
            using var window = new TestWindow(make(Invented.Stopped, default));
            var main = (MainWindow)window.Window;
            main.Open(KeyPanels.Details(main, main.Desk.Now.Keys.First(key => key.Name == "Home")));
            window.Render();
            window.Invoke("Who used it");
            window.Until(() => Panel(window)?.Title == "Who used your keys", "Nobody said who used it.");
            string[] Rows() => [.. Parts<RecordTitle>(Panel(window)!).Where(row => row.IsVisible).Select(row => row.Title)];
            window.Until(() => Rows().Length > 0, "The list is empty.");
            Equal("203.0.113.77, backup, home-server", string.Join(", ", Rows().Order(StringComparer.Ordinal)), "The uses of this key");
            window.Click(Parts<System.Windows.Controls.Primitives.ButtonBase>(Parts<FilterBar>(Panel(window)!).First()).First(chip => chip.IsVisible));
            window.Until(() => Rows() is ["203.0.113.77"], "The refused requests don't stand alone.");
        }),
        ("A Linux that is asked again says what is still missing, or can be connected", () =>
        {
            using var window = new TestWindow(make(Invented.Usual, default));
            var main = (MainWindow)window.Window;
            var debian = main.Desk.Now.Pc.Linux[1];
            main.ShowSettings();
            window.Render();
            main.Open(LinuxPanels.No(main, debian));
            window.Render();
            window.Invoke("Look again");
            window.Until(() => Says(window, "Not yet"), "Nobody said that something is still missing.");
            Equal("Debian can't be connected yet", Panel(window)?.Title, "The way to it is gone");
            var pc = main.Desk.Now.Pc;
            Reached.Behind(main.Desk).Show(main.Desk.Now with { Pc = pc with { Linux = pc.Linux.SetItem(1, new("Debian", false)) } });
            window.Render();
            window.Invoke("Look again");
            window.Until(() => Panel(window)?.Title == "Settings", "The settings with its switch did not come.");
        })
    ];
}
