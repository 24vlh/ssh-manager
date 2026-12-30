using System.Text.Json;
using System.Text.Json.Serialization;

namespace SshManager;

/// <summary>One use as it is kept: names of that day, so the line stays true when an entry is renamed or removed.</summary>
public sealed record UseLine(DateTimeOffset At, string Key, string KeyId, bool IsGit, string Server, string Login, string From, string Program, string Place, bool WasSigned, AgentReason Reason)
{
    public string Folder { get; init; } = "";

    public static UseLine Of(AgentUse use)
    {
        ArgumentNullException.ThrowIfNull(use);
        var what = use.What;
        return new(use.At, what.Key?.Name ?? "", what.Key?.Id ?? "", what.IsGit, what.Server?.Name ?? what.Host?.Fingerprint ?? "", what.Login, what.From?.Name ?? "", use.Client.Program, use.Client.Place, use.WasSigned, what.Reason) { Folder = use.Client.Folder };
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true), JsonSerializable(typeof(List<UseLine>))]
internal sealed partial class UseJson : JsonSerializerContext;

/// <summary>
/// The list of recent uses on this PC, one file for each vault, encrypted under a key that only that vault has. What happens while the vault is locked waits in memory until it is open
/// again. A damaged list is started anew, because it must never stop the vault from opening.
/// </summary>
/// <param name="folder">Where the files lie.</param>
public sealed class UseLog(string folder)
{
    public const int Most = 2000;
    private static readonly TimeSpan Kept = TimeSpan.FromDays(30);
    private readonly Lock gate = new();
    private readonly List<UseLine> lines = [];
    private bool read, changed;
    // The list belongs to the vault with this ID. A save that comes late from another one must not mix the two.
    private string of = "";

    /// <summary>The newest first. Empty while nobody opened the vault.</summary>
    public IReadOnlyList<UseLine> Lines
    {
        get { lock (gate) return [.. lines.OrderByDescending(line => line.At)]; }
    }

    public void Add(AgentUse use)
    {
        lock (gate)
        {
            lines.Add(UseLine.Of(use));
            changed = true;
            // A program that asks without end must not fill the memory.
            if (lines.Count > Most * 2) lines.RemoveRange(0, lines.Count - Most);
        }
    }

    private string PathOf(Vault vault) => Path.Combine(folder, "uses-" + vault.Id);

    // The list of a vault that is locked already, encrypted. It is written as soon as the drive takes it, and before anybody reads the file again.
    private (string Path, byte[] File)? owed;

    /// <summary>Read the list of an opened vault. Uses that came while it was locked stay.</summary>
    public void Open(Vault vault)
    {
        ArgumentNullException.ThrowIfNull(vault);
        lock (gate)
        {
            if (owed is { } last && last.Path != PathOf(vault))
                try { WriteOwed(); }
                // It is the list of another vault, and only one can wait.
                catch (Problem) { owed = null; }
            of = vault.Id;
            Read(vault);
        }
    }

    // Another program can hold the file for a moment. Then the list isn't read yet, and nothing is written over it.
    private void Read(Vault vault)
    {
        if (read) return;
        try
        {
            // What waits for the drive is newer than what lies there.
            if ((owed?.File ?? VaultDisk.Read(PathOf(vault))) is { Length: > 48 } file)
            {
                using var key = vault.OpenUsesKey();
                using var plain = VaultFormat.Open(key, Convert.ToHexString(file.AsSpan(0, VaultFormat.BlobIdSize)), file.AsSpan(VaultFormat.BlobIdSize));
                lines.InsertRange(0, JsonSerializer.Deserialize(plain.Bytes, UseJson.Default.ListUseLine) ?? []);
            }
            read = true;
            changed |= owed is not null;
            owed = null;
        }
        catch (Problem problem) when (problem.Reason == Reason.CannotRead) { }
        catch (Exception error) when (error is Problem or JsonException) { (read, owed) = (true, null); }
    }

    /// <summary>Write the list, for example every minute and before the vault is locked. Nothing is written without a change.</summary>
    public void Save(Vault vault)
    {
        ArgumentNullException.ThrowIfNull(vault);
        lock (gate)
        {
            if (!changed || of != vault.Id) return;
            Seal(vault);
            changed = false;
            try { WriteOwed(); }
            // The list is still here, so the next save has it too.
            catch (Problem) { (changed, owed) = (true, null); throw; }
        }
    }

    // Called with the gate held.
    private void Seal(Vault vault)
    {
        Read(vault);
        if (!read) throw new Problem(Reason.CannotRead, "uses");
        var limit = DateTimeOffset.UtcNow - Kept;
        lines.RemoveAll(line => line.At < limit);
        if (lines.Count > Most) lines.RemoveRange(0, lines.Count - Most);
        using var plain = new Secret(JsonSerializer.SerializeToUtf8Bytes(lines, UseJson.Default.ListUseLine));
        using var key = vault.OpenUsesKey();
        var (id, blob) = VaultFormat.Seal(key, plain.Bytes);
        owed = (PathOf(vault), [.. Convert.FromHexString(id), .. blob]);
    }

    /// <summary>The vault is about to be locked. What isn't on the drive yet is encrypted now and written by <see cref="WriteOwed"/>, so no drive holds up the lock. Names of servers don't stay in memory.</summary>
    public void Close(Vault vault)
    {
        ArgumentNullException.ThrowIfNull(vault);
        lock (gate)
        {
            try { if (changed && of == vault.Id) Seal(vault); }
            // Without the list from before nothing is written over it. The uses since the last minute are lost.
            catch (Problem) { }
            lines.Clear();
            (read, changed, of) = (false, false, "");
        }
    }

    /// <summary>Write the list of a vault that was closed, when it isn't on the drive yet. It needs no vault and no key.</summary>
    public void WriteOwed()
    {
        lock (gate)
        {
            if (owed is not { } list) return;
            try
            {
                Directory.CreateDirectory(folder);
                WholeFile.Write(list.Path, list.File);
                owed = null;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { throw new Problem(Reason.CannotWrite, Path.GetFileName(list.Path), error); }
        }
    }
}
