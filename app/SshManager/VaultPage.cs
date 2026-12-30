using System.Windows;
using System.Windows.Controls;
using Jsy.Desktop;

namespace SshManager.Window;

/// <summary>The one place for everything that is secret, and what happens when something is lost.</summary>
internal sealed class VaultPage(MainWindow window)
{
    private readonly ContentPage page = new(new Stack());

    public UIElement Content => page;

    private static Button Link(string words, Action go) => new Command(words, go).Button(Look.Link);
    /// <summary>For work that takes a moment. The command waits for it, so a refusal is shown.</summary>
    private static Button Link(string words, Func<Task> go) => new Command(words, go).Button(Look.Link);

    private Command BringBack(BackupNow backup) => new(T("Bring something back…"), () => { window.Open(VaultPanels.BringBack(window)); }, "restore") { Off = backup.IsAway ? T("Its drive isn't connected.") : null };

    public void Fill()
    {
        if (window.Desk.Now.Vault is not { } vault) return;
        var keys = window.Desk.Now.Keys;
        var answer = new ResultHeader();
        void Open(SidePanel panel) => window.Open(panel);
        if (vault.Backup is not { } made) answer.Show(Answer.NeedsYou, T("There is no backup yet"), T("If this drive breaks, your keys are gone. A copy on another drive protects you."), new Command(T("Back up…"), () => Open(VaultPanels.Backup(window)), "backup"));
        else if (made.Problem.Length > 0)
        {
            string[] missing = [.. keys.Where(key => !key.IsInBackup).Select(key => key.Name)];
            answer.Show(Answer.No, T("The last backup didn't work"), made.Problem + " " + (missing.Length == 0 ? T("The backup that you have knows all your keys.") : missing.Length == 1 ? T("The backup that you have doesn't know the key {0}.", missing[0]) : T("The backup that you have doesn't know the keys {0}.", Say.Together(missing))),
                new Command(T("Try again"), () => window.Desk.BackUp(made.Folder, made.ByItself), "refresh"), new Command(T("Another folder…"), () => Open(VaultPanels.Backup(window)), "openFolder"), T("The last good one is from {0}", Lang.When(made.At)));
        }
        else if (made.IsAway && Say.Together([.. keys.Where(key => !key.IsInBackup).Select(key => key.Name)]) is { Length: > 0 } newer)
            answer.Show(Answer.NeedsYou, T("The key {0} is in no backup yet", newer), made.ByItself ? T("The drive of the backup isn't connected. As soon as it is, the key goes there by itself.") : T("The drive of the backup isn't connected. Connect it, and back up again."),
                made.ByItself ? new Command(T("Back up somewhere else…"), () => Open(VaultPanels.Backup(window)), "openFolder") : new Command(T("Back up now"), () => window.Desk.BackUp(made.Folder, made.ByItself), "backup"), made.ByItself ? null : new Command(T("Another folder…"), () => Open(VaultPanels.Backup(window)), "openFolder"), T("Last backup {0}, in {1}", Lang.When(made.At), made.Folder));
        else if (made.IsOnDriveOfVault) answer.Show(Answer.NeedsYou, T("The backup lies on the drive of the vault"), T("If this drive breaks, both are gone. {0} helps only when somebody deletes the vault.", made.Folder), new Command(T("Back up somewhere else…"), () => Open(VaultPanels.Backup(window)), "backup"), BringBack(made), T("Last backup {0}", Lang.When(made.At)));
        else answer.Show(Answer.Yes, T("If this drive breaks, nothing is lost"), T("A backup lies on another drive, in {0}. It was opened to check it.", made.Folder), new Command(T("Back up now"), () => window.Desk.BackUp(made.Folder, made.ByItself), "backup") { Off = made.IsAway ? T("Its drive isn't connected.") : null }, BringBack(made), T("Last backup {0}", Lang.When(made.At)));
        page.Tools = answer;
        page.Show(
            new Stack(
                new PanelLine("vault", vault.Name, vault.Path),
                Words.Section(T("What opens this vault")),
                new PanelLine("lock", T("Password"), T("You chose it on {0}", Lang.Date(vault.PasswordSince)), Link(T("Change"), () => Open(VaultPanels.Password(window)))),
                vault.Code is { } code
                    ? new PanelLine("recovery", T("Recovery code"), T("Number {0}, on paper since {1}", code.Number, Lang.Date(code.At)), new Cluster(Link(T("Replace"), () => Open(VaultPanels.CodeDoor(window, ends: false))), Link(T("Remove"), () => Open(VaultPanels.CodeDoor(window, ends: true)))))
                    : new PanelLine("recovery", T("No recovery code"), T("Without one, a forgotten password can't be replaced"), Link(T("Make one"), () => Open(VaultPanels.CodeDoor(window, ends: false)))),
                vault.OldBackups.IsEmpty ? null! : new PanelLine("backup", Count("{0} older backup", "{0} older backups", vault.OldBackups.Length), vault.OldBackups.Length == 1 ? T("It still opens with {0}", VaultPanels.Old(vault)) : T("They still open with {0}", VaultPanels.Old(vault)), Link(T("Delete…"), () => VaultPanels.DeleteOld(window))),
                Words.Section(T("What it keeps for you")),
                new PanelLine("key", Count("{0} key", "{0} keys", keys.Length), T("Each with what it opens and what protects it"), Link(T("Show keys"), window.ShowKeys)),
                new PanelLine("textField", Count("{0} passphrase", "{0} passphrases", vault.KeptPassphrases.Length), vault.KeptPassphrases.IsEmpty ? T("A passphrase that you type can stay here") : vault.KeptPassphrases.Length == 1 ? T("Of {0}. You typed it. Open the key to see or forget it", vault.KeptPassphrases[0]) : T("Of {0}. You typed them. Open a key to see or forget its passphrase", Say.Together(vault.KeptPassphrases))),
                new PanelLine("runHistory", T("Who used your keys"), T("Every program that asked, and what it got"), Link(T("Show uses"), () => Open(VaultPanels.Uses(window)))),
                Words.Small(T("SSH Manager makes no key, password or code unless you ask for it."))),
            new Stack(
                Words.Section(T("If something gets lost")),
                new PanelLine("laptop", T("This PC is gone"), vault.Backup is null ? T("Without a backup your keys are gone with it.") : T("Open the backup on another PC with the same password. All keys, servers and passphrases are in it.")),
                vault.Backup is null ? null! : new PanelLine("backup", T("You want to be sure"), T("Open a backup as after a loss, and see whether every key in it signs."), Link(T("Test a backup"), () => Open(VaultPanels.TestBackup(window)))),
                new PanelLine("lock", T("You forget the password"), vault.Code is null ? T("Nobody can open the vault, and we can't either. Make a recovery code before that happens.") : T("The recovery code opens the vault, and you choose a new password.")),
                vault.Code is null ? null! : new PanelLine("recovery", T("You lose the paper with the code"), T("Nothing is lost while you know the password. Replace the code. The old paper then opens only backups from before.")),
                vault.Code is null ? null! : new PanelLine("warning", T("You lose both"), T("Nobody can open the vault, and we can't either. You then need new keys on your servers."))));
    }
}
