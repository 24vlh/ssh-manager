using System.Windows;
using System.Windows.Controls;
using Jsy.Desktop;

namespace SshManager.Window;

/// <summary>Key files and servers on this PC, each with a tick. What is in the vault already, or is no key, is said and can't be ticked.</summary>
internal sealed class FoundList
{
    private readonly IReadOnlyList<FoundThing> things;
    private readonly Dictionary<string, (CheckBox Tick, SecretField? Passphrase)> lines;

    /// <param name="asksPassphrases">Below a key that has a passphrase stands a field for it. It can stay empty.</param>
    public FoundList(IReadOnlyList<FoundThing> things, bool asksPassphrases)
    {
        (this.things, lines) = (things, Lines(things, asksPassphrases));
        View = new([.. Parts(things, lines)]);
    }

    public Form View { get; }

    /// <summary>For example "3 keys and 4 servers".</summary>
    public string Title
    {
        get
        {
            int keys = things.Count(thing => !thing.IsServer && thing.State != FoundState.NotAKey), servers = things.Count(thing => thing.IsServer);
            return Say.Together([.. new[] { keys > 0 ? Count("{0} key", "{0} keys", keys) : "", servers > 0 ? Count("{0} server", "{0} servers", servers) : "" }.Where(part => part.Length > 0)]);
        }
    }

    public bool HasNew => lines.Count > 0;
    public bool AsksPassphrases => lines.Values.Any(line => line.Passphrase is not null);

    private static Dictionary<string, (CheckBox, SecretField?)> Lines(IReadOnlyList<FoundThing> things, bool asks) => things.Where(thing => thing.State is FoundState.New or FoundState.NeedsPassphrase).ToDictionary(thing => thing.Id, thing =>
    {
        var tick = Choice.Tick(thing.Name, thing.Detail);
        tick.IsChecked = true;
        return (tick, asks && thing.State == FoundState.NeedsPassphrase ? new SecretField(T("_Passphrase of {0}", thing.Name)) { IsOptional = true } : null);
    });

    private static IEnumerable<UIElement> Parts(IReadOnlyList<FoundThing> things, Dictionary<string, (CheckBox Tick, SecretField? Passphrase)> lines)
    {
        foreach (var thing in things.Where(thing => lines.ContainsKey(thing.Id)))
            yield return new PanelLine(lines[thing.Id].Tick, thing.IsServer ? null : thing.IsHalf ? new StateLabel(T("Only the public half"), State.Inactive) : thing.IsOpen ? new StateLabel(T("No passphrase"), State.Caution) : new StateLabel(T("Has a passphrase"), State.Active), lines[thing.Id].Passphrase);
        foreach (var thing in things.Where(thing => thing.State == FoundState.Known)) yield return new PanelLine(thing.IsServer ? "server" : "key", thing.Name, thing.Detail);
        var rest = things.Where(thing => thing.State == FoundState.NotAKey).ToArray();
        if (rest.Length > 0)
            yield return new Disclosure(Count("{0} file was left out", "{0} files were left out", rest.Sum(thing => thing.Files)), T("Hide them"), new Stack([.. rest.Select(thing => new PanelLine("file", thing.Name, thing.Detail))]));
    }

    /// <summary>The main button. It is off while nothing is ticked.</summary>
    /// <param name="take">Null when all is well, otherwise the thing whose passphrase is wrong.</param>
    public Command Command(string words, Func<IReadOnlyList<string>, IReadOnlyDictionary<string, Secret>, Task<string?>> take)
    {
        var command = View.Submit(words, async () =>
        {
            string[] chosen = [.. lines.Where(line => line.Value.Tick.IsChecked == true).Select(line => line.Key)];
            var passphrases = lines.Where(line => chosen.Contains(line.Key) && line.Value.Passphrase is { IsEmpty: false }).ToDictionary(line => line.Key, line => line.Value.Passphrase!.Copied());
            try
            {
                if (await take(chosen, passphrases) is { } wrong) lines[wrong].Passphrase!.Wrong(T("This isn't the passphrase of this key."));
            }
            finally { foreach (var secret in passphrases.Values) secret.Dispose(); }
        });
        void Look() => command.Off = lines.Values.Any(line => line.Tick.IsChecked == true) ? null : T("Tick what you want to take in.");
        foreach (var (tick, _) in lines.Values) Say.Hear(tick, Look);
        Look();
        return command;
    }
}
