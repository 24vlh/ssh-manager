using System.Collections.Immutable;
using System.Windows.Controls;
using Jsy.Desktop;

namespace SshManager.Window;

/// <summary>
/// A field for the key that a provider shows. It is compared with the key that the server proved itself with, and only when it is another one the server is asked for the
/// kinds that it also has.
/// </summary>
internal sealed class ServerKeyField
{
    private static string Asking => T("We are asking the server for its other keys.");
    private readonly TextBox typed = new();
    private readonly IVisit visit;
    private readonly CancellationToken stop;
    private readonly string usual;
    private ImmutableArray<ServerKey> keys;
    private bool isComplete, isAsking;

    /// <param name="usual">What stands below the field, for somebody who has such a key and for somebody who doesn't.</param>
    public ServerKeyField(ServerKey first, IVisit visit, string usual, CancellationToken stop)
    {
        (keys, this.visit, this.usual, this.stop) = ([first], visit, usual, stop);
        View = new Field(T("_Server key from your provider"), typed, usual);
        typed.TextChanged += (_, _) => _ = Look();
    }

    public Field View { get; }

    /// <summary>The key of the server that was pasted.</summary>
    public ServerKey? Same { get; private set; }

    /// <summary>Why nobody can go on with what stands in the field, or null.</summary>
    public string? Hold { get; private set; }

    public event Action? Changed;

    private async Task Look()
    {
        var pasted = PastedKey.Compare(typed.Text, keys);
        if (!pasted.IsAnother || isComplete)
        {
            Tell(pasted.Same, pasted.Wrong, pasted.Wrong.Length > 0 ? T("What you pasted is not a key of this server. Correct it or take it out.") : null);
            return;
        }
        // The end of the question looks at what stands in the field then.
        if (isAsking) return;
        isAsking = true;
        Tell(null, "", Asking);
        string? problem = null;
        try { (keys, isComplete) = ([keys[0], .. await visit.OtherKeys(stop)], true); }
        catch (OperationCanceledException) { return; }
        catch (DeskProblem silent) { problem = silent.Message; }
        isAsking = false;
        if (problem is null) await Look();
        else Tell(null, problem, problem);
    }

    private void Tell(ServerKey? same, string wrong, string? hold)
    {
        (Same, Hold) = (same, hold);
        (View.Help, View.Error, View.Good) = (isAsking ? Asking : usual, wrong, same is null ? "" : T("The same as its {0} key", same.Kind));
        Changed?.Invoke();
    }
}
