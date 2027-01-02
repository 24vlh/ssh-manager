using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SshManager;

/// <summary>A file kept in the vault, byte for byte.</summary>
public sealed record StoredFile(string Name, string Blob, int Size)
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? More { get; set; }
}

/// <summary>Another private file of a key that is in the vault already, for example the one for PuTTY. It keeps its own passphrase, because two files of one key can have two.</summary>
public sealed record KeyOriginal(StoredFile File)
{
    /// <summary>The folder that it came from. Only for show.</summary>
    public string Folder { get; init; } = "";
    /// <summary>The blob with its passphrase, or null when the vault doesn't know it.</summary>
    public string? Passphrase { get; init; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? More { get; set; }
}

public enum AskWhen { ElsewhereOnly, EveryTime }

/// <summary>An SSH key. Its files and its passphrase are blobs, so this part holds no secret.</summary>
public sealed record KeyEntry
{
    public required string Name { get; init; }
    /// <summary>The public key as SSH writes it, in Base64. Empty while nobody knows it, for example an old encrypted file without its .pub.</summary>
    public string Public { get; init; } = "";
    public string Comment { get; init; } = "";
    /// <summary>Null when the vault has only the public half. Such a key is good for comparing and opens nothing.</summary>
    public StoredFile? PrivateFile { get; init; }
    public StoredFile? PublicFile { get; init; }
    /// <summary>The folder that the private file came from. Only for show, and empty for a key that was made here.</summary>
    public string Folder { get; init; } = "";
    /// <summary>The other private files of this key, each as it was. The key works with <see cref="PrivateFile"/>.</summary>
    public ImmutableArray<KeyOriginal> Others { get => others; init => others = value.IsDefault ? [] : value; }
    // A vault from before has no such list, and nobody who reads it has to think of that.
    private readonly ImmutableArray<KeyOriginal> others = [];
    /// <summary>The blob with the passphrase, or null when the person wants to be asked.</summary>
    public string? Passphrase { get; init; }
    public AskWhen Ask { get; init; }
    /// <summary>The person locked this one by itself. No program gets it until the password of the vault was typed for it, also after the vault was closed and opened.</summary>
    public bool IsLocked { get; init; }
    public DateTimeOffset Added { get; init; }
    public string Note { get; init; } = "";
    [JsonExtensionData] public Dictionary<string, JsonElement>? More { get; set; }

    /// <summary>The vault has the private half, so it can use the key and give it back.</summary>
    [JsonIgnore] public bool IsWhole => PrivateFile is not null;

    /// <summary>All private files, the one that works first.</summary>
    [JsonIgnore] public IEnumerable<KeyOriginal> Originals => PrivateFile is { } own ? [new KeyOriginal(own) { Folder = Folder, Passphrase = Passphrase }, .. Others] : [];

    /// <summary>The key as if it had only this one of its files. Its public half goes beside it, so it gets the same name.</summary>
    public KeyEntry With(KeyOriginal one)
    {
        ArgumentNullException.ThrowIfNull(one);
        return one.File.Blob == PrivateFile?.Blob ? this : this with { PrivateFile = one.File, Passphrase = one.Passphrase, Folder = one.Folder, PublicFile = PublicFile is { } half ? half with { Name = one.File.Name + ".pub" } : null, Others = [] };
    }
}

/// <summary>A key by which a server proves itself.</summary>
public sealed record HostKey(string Public, DateTimeOffset Since)
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? More { get; set; }
}

/// <summary>Who the person is on a Git site: the name and the address that stand in a commit. Both can be empty, then Git's own settings count.</summary>
public sealed record GitAccount(string Name = "", string Address = "")
{
    /// <summary>What the site calls this account, for example "mira-north". Empty when it doesn't say.</summary>
    public string Account { get; init; } = "";
    [JsonExtensionData] public Dictionary<string, JsonElement>? More { get; set; }
}

public sealed record ServerEntry
{
    public required string Name { get; init; }
    public required string Address { get; init; }
    public int Port { get; init; } = 22;
    public required string Login { get; init; }
    /// <summary>The entry of the key that logs in here.</summary>
    public string? Key { get; init; }
    public ImmutableArray<HostKey> HostKeys { get; init; } = [];
    /// <summary>The entry of the server that the connection goes through, or null.</summary>
    public string? Through { get; init; }
    /// <summary>A program on this server may ask for a key to go further on. The person is asked every time.</summary>
    public bool MayForward { get; init; }
    /// <summary>When the key asks at this server. Null follows the key, as long as the person made no rule here.</summary>
    public AskWhen? Ask { get; init; }
    /// <summary>Not null for a site where Git logs in. Nobody opens a terminal there.</summary>
    public GitAccount? Git { get; init; }
    /// <summary>Several entries can have one address, for example two accounts on a Git site. This one counts when only the address is used.</summary>
    public bool IsForAddress { get; init; }
    public DateTimeOffset Added { get; init; }
    public string Note { get; init; } = "";
    [JsonExtensionData] public Dictionary<string, JsonElement>? More { get; set; }

    [JsonIgnore] public bool IsGit => Git is not null || GitSites.Find(Address) is not null;
}

/// <summary>
/// One state of an entry. Its ID is random, and it names every state that it replaces. So two copies of a vault can be put together without clocks and without
/// knowing which PC wrote what: a state goes when another one names it. States that do not know each other both stay until the person has decided.
/// </summary>
public sealed record EntryVersion
{
    /// <summary>So many replaced states are remembered. A copy that is older than that only leads to a question, never to a loss.</summary>
    internal const int Remembered = 256;

    public required string Id { get; init; }
    public ImmutableArray<string> Replaces { get; init; } = [];
    /// <summary>Only for show. The clocks of two PCs can differ, so it never decides.</summary>
    public DateTimeOffset At { get; init; }
    /// <summary>The name of the PC that wrote this state. Only for show, so that a person knows which one is meant.</summary>
    public string Pc { get; init; } = "";
    /// <summary>What the entry was before it was removed, so that somebody can still be told what is gone.</summary>
    public RemovedEntry? Was { get; init; }
    /// <summary>Both are null when the entry was removed.</summary>
    public KeyEntry? Key { get; init; }
    public ServerEntry? Server { get; init; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? More { get; set; }

    [JsonIgnore] public bool IsRemoved => Key is null && Server is null && More is null;

    internal IEnumerable<string> Blobs => Key is null ? [] : new[] { Key.PrivateFile?.Blob, Key.PublicFile?.Blob, Key.Passphrase }.Concat(Key.Others.SelectMany(one => new[] { one.File.Blob, one.Passphrase })).OfType<string>();

    /// <summary>What a person would see, without the ID, the time and the PC.</summary>
    internal string Content => JsonSerializer.Serialize(this with { Id = "", Replaces = [], At = default, Pc = "" }, VaultJson.Default.EntryVersion);

    /// <summary>A state that replaces the ones that the person had in front of them, and no other.</summary>
    internal static EntryVersion After(IEnumerable<EntryVersion> seen, KeyEntry? key, ServerEntry? server, DateTimeOffset at)
    {
        // The nearest states come first, so the limit cuts off the oldest.
        var before = seen.ToArray();
        return new()
        {
            Id = NewId(), At = at, Pc = Environment.MachineName, Key = key, Server = server,
            Was = key is null && server is null ? before.Select(version => version.Was ?? RemovedEntry.Of(version)).FirstOrDefault(was => was is not null) : null,
            Replaces = [.. before.Select(version => version.Id).Concat(before.SelectMany(version => version.Replaces)).Distinct().Take(Remembered)]
        };
    }

    internal static string NewId() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(12));
}

/// <summary>The name of an entry that is gone.</summary>
public sealed record RemovedEntry(string Name, bool IsKey)
{
    internal static RemovedEntry? Of(EntryVersion version) => version.Key is { } key ? new(key.Name, true) : version.Server is { } server ? new(server.Name, false) : null;
}

/// <summary>A key or a server with all its states. Almost always that is one.</summary>
public sealed record Entry
{
    public required string Id { get; init; }
    public required ImmutableArray<EntryVersion> Versions { get; init; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? More { get; set; }

    /// <summary>The state to show. A removal gives way when another PC changed the entry at the same time, so nothing disappears unasked.</summary>
    [JsonIgnore] public EntryVersion Current => Versions.FirstOrDefault(version => !version.IsRemoved) ?? Versions[0];
    [JsonIgnore] public bool IsRemoved => Versions.All(version => version.IsRemoved);

    /// <summary>The states between which the person has to choose, or none.</summary>
    [JsonIgnore] public ImmutableArray<EntryVersion> Choices
    {
        get
        {
            if (Versions.Length < 2) return [];
            var different = Versions.Where(version => !version.IsRemoved).DistinctBy(version => version.Content).ToImmutableArray();
            return different.Length > 1 ? different : [];
        }
    }

    /// <summary>Put two copies of the entry together. The order makes no difference.</summary>
    internal static Entry Join(Entry one, Entry two)
    {
        var all = one.Versions.Concat(two.Versions).DistinctBy(version => version.Id).ToArray();
        var replaced = all.SelectMany(version => version.Replaces).ToHashSet();
        return one with { Versions = [.. all.Where(version => !replaced.Contains(version.Id)).OrderBy(version => version.Id, StringComparer.Ordinal)] };
    }
}

public static class KeysInVault
{
    /// <summary>The entry that has the private half of this key. Only that one counts when a file may go or somebody wants to log in.</summary>
    public static Entry? Whole(this IEnumerable<Entry> entries, PublicKey? shown) => shown is null ? null : entries.FirstOrDefault(entry => entry.Current.Key is { IsWhole: true } key && key.Public == shown.Base64);

    /// <summary>The entry that has only the public half of this key.</summary>
    public static Entry? Half(this IEnumerable<Entry> entries, PublicKey? shown) => shown is null ? null : entries.FirstOrDefault(entry => entry.Current.Key is { IsWhole: false } key && key.Public == shown.Base64);
}

/// <summary>One save, so that an older copy of the vault is recognised.</summary>
public sealed record SaveMark(long Number, string Id);

/// <summary>Everything inside a vault except the blobs. It never changes. A change makes a new one.</summary>
public sealed record VaultData
{
    internal const int RememberedSaves = 256;

    public ImmutableArray<SaveMark> Saves { get; init; } = [];
    public DateTimeOffset SavedAt { get; init; }
    /// <summary>When the person chose the password of now.</summary>
    public DateTimeOffset PasswordSince { get; init; }
    public ImmutableArray<Entry> Entries { get; init; } = [];
    /// <summary>The number of the last recovery code, also when it was ended.</summary>
    public int Codes { get; init; }
    /// <summary>
    /// The blob with the key for the lists of uses, which each PC keeps beside the app. It stays the same when the vault gets a new password. So a PC can still read its list after the
    /// password was changed on another one.
    /// </summary>
    public string? UsesKey { get; init; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? More { get; set; }

    [JsonIgnore] public SaveMark LastSave => Saves.IsEmpty ? new(0, "") : Saves[^1];

    /// <summary>Does this copy know that save? If not, it is an older copy, or both went their own way.</summary>
    public bool Knows(SaveMark save) => save.Number == 0 || Saves.Any(own => own.Id == save.Id) || (Saves.Length == RememberedSaves && save.Number < Saves[0].Number);

    internal IEnumerable<string> Blobs => Entries.SelectMany(entry => entry.Versions).SelectMany(version => version.Blobs).Concat(UsesKey is { } uses ? [uses] : []);

    internal static VaultData Join(VaultData one, VaultData two)
    {
        var entries = one.Entries.ToDictionary(entry => entry.Id);
        foreach (var entry in two.Entries) entries[entry.Id] = entries.TryGetValue(entry.Id, out var own) ? Entry.Join(own, entry) : entry;
        var newer = Later(one.LastSave, two.LastSave) ? one : two;
        return newer with
        {
            Codes = Math.Max(one.Codes, two.Codes),
            Saves = [.. one.Saves.Concat(two.Saves).Distinct().OrderBy(save => save.Number).ThenBy(save => save.Id, StringComparer.Ordinal).TakeLast(RememberedSaves)],
            Entries = [.. entries.Values.OrderBy(entry => entry.Id, StringComparer.Ordinal)]
        };
    }

    private static bool Later(SaveMark one, SaveMark two) => one.Number != two.Number ? one.Number > two.Number : string.CompareOrdinal(one.Id, two.Id) >= 0;

    internal VaultData Saved(DateTimeOffset at) => this with
    {
        SavedAt = at,
        Saves = [.. Saves.Append(new SaveMark(LastSave.Number + 1, EntryVersion.NewId())).TakeLast(RememberedSaves)]
    };
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault, UseStringEnumConverter = true, MaxDepth = 32)]
[JsonSerializable(typeof(VaultData)), JsonSerializable(typeof(EntryVersion))]
internal sealed partial class VaultJson : JsonSerializerContext;
