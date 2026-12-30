using System.Windows;
using System.Windows.Controls;
using Jsy.Desktop;

namespace SshManager.Window;

/// <summary>
/// The recovery code on its way to paper. It counts once a group of it was read back, so nobody is left with an old paper that opens nothing and a new code that nobody has.
/// </summary>
internal static class CodeOnPaper
{
    private const int Third = 3;

    /// <param name="finished">The code is on paper and counts.</param>
    /// <returns>What stands on the page, and its main button. That one works once a group was read back from the paper.</returns>
    public static (UIElement Content, Command Done) Show(MainWindow window, NewCode code, Action finished)
    {
        string vault = window.Desk.Now.Vault!.Name;
        var paper = new PaperCode(new PaperSheet(T("SSH Manager, recovery code number {0}", code.Number))
        {
            Detail = T("Vault {0}, {1}", vault, Lang.Date(DateTime.Today)),
            Lines = [T("With this code you open the vault {0} when you forgot its password.", vault), T("It works once. You get the next code right after it."), T("Keep this paper away from the PC and from the vault file.")]
        }, () => code.Letters().ForWindow(), window.Desk.CodeShape.Groups, window.Desk.CodeShape.Size) { CanCopy = false };
        var typed = new TextBox();
        var field = new Field(T("_Third group, read from your paper"), typed, T("The code counts only after this."));
        var form = new Form(field);
        form.Check(field, () => typed.Text.Trim().Length == 0 ? T("Print the code or write it down. Then type its third group here.") : code.IsGroup(Third, typed.Text) ? null : T("The third group of the code is another one. Look at the paper again."));
        var done = form.Submit(T("I have it on paper"), async () => { await window.Desk.KeepCode(code); finished(); });
        // First the code, then the question about it. Before that the field would only be in the way.
        (form.Visibility, done.Off) = (Visibility.Collapsed, T("Show the code or print it first."));
        paper.Used += () => (form.Visibility, done.Off) = (Visibility.Visible, null);
        return (new Stack(
            Words.Section(T("Recovery code number {0}", code.Number)), paper,
            Words.Small(T("It opens the vault when you forget the password. You can see it only now. Keep the paper away from this PC.")),
            form), done);
    }

    /// <summary>The person went away without the paper.</summary>
    public static void Drop(MainWindow window, NewCode code)
    {
        window.Desk.DropCode(code);
        if (window.Desk.Now is not { IsOpen: true, Vault: { } vault }) return;
        if (vault.Code is { } old) window.Tell(Outcome.Information, T("The paper with number {0} stays good.", old.Number), title: T("Code number {0} opens nothing", code.Number));
        else window.Tell(Outcome.Warning, T("If you forget the password, nobody can open the vault."), new Command(T("Make a code…"), () => { window.ShowVault(); window.Open(VaultPanels.CodeDoor(window, ends: false)); }), T("Your vault has no recovery code"));
    }
}
