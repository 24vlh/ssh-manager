using System.Collections.Immutable;

namespace SshManager.Window;

/// <summary>The agent that Windows brings along. Whoever used it before has keys in it that work without the vault.</summary>
public sealed partial class RealDesk
{
    public Task<WindowsAgentNow> LookIntoWindowsAgent() => WithAgent(In);

    public Task<WindowsAgentNow> TakeOutOfWindowsAgent(IReadOnlyList<string> keys) => WithAgent(async agent =>
    {
        IReadOnlyList<Entry> entries = [.. Open().Entries];
        // Only what the vault gives back may go there. The names come from a list that can be old, so all of them are looked at before the first one goes.
        PublicKey[] halves = [.. keys.Select(name => KeyNamed(entries, name).Current.Key is { IsWhole: true } key && PublicKey.TryReadBase64(key.Public, out var half) ? half : throw new DeskProblem(T("The vault has only the public half of {0}. Nothing was taken out.", name)))];
        foreach (var half in halves) await OtherAgent.Remove(agent, half).ConfigureAwait(false);
        var left = await In(agent).ConfigureAwait(false);
        return left.Ours.Intersect(keys).FirstOrDefault() is not { } still ? left : throw new DeskProblem(T("The agent of Windows still has {0}. It took nothing out.", still));
    });

    private Task<WindowsAgentNow> WithAgent(Func<Stream, Task<WindowsAgentNow>> work) => Do(async () =>
    {
        await using var agent = await pc.WindowsAgent(default).ConfigureAwait(false);
        try { return agent is null ? WindowsAgentNow.Empty : await work(agent).ConfigureAwait(false); }
        catch (Problem problem) when (problem.Reason == Reason.NoAnswer) { throw new DeskProblem(T("The agent of Windows doesn't answer. Look again in a moment to see what it still holds.")); }
    });

    private async Task<WindowsAgentNow> In(Stream agent)
    {
        var all = await OtherAgent.Keys(agent).ConfigureAwait(false);
        // While the vault is locked nobody here says which of them it has.
        if (vault is not { } open) return new([], [.. all.Select(one => Named(one.Key, one.Comment))]);
        IReadOnlyList<Entry> entries = [.. open.Entries];
        var ours = all.Select(one => (one, Entry: entries.Whole(one.Key))).ToArray();
        return new([.. ours.Where(one => one.Entry is not null).Select(one => NameOf(entries, one.Entry!.Id)).Distinct()], [.. ours.Where(one => one.Entry is null).Select(one => Named(one.one.Key, one.one.Comment))]);
    }

    private static string Named(PublicKey key, string comment) => comment.Length > 0 ? comment : Sentences.Of(key);
}
