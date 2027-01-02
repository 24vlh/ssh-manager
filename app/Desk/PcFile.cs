using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SshManager.Window;

/// <summary>Where backups go. The keys are the entries that the last good one has.</summary>
internal sealed record BackupPlace(string Folder, DateTime At, bool ByItself, ImmutableArray<string> Keys)
{
    /// <summary>Why the last try didn't work, and with what. The words for it come when somebody reads them, in their language.</summary>
    public Reason? Why { get; init; }
    public string About { get; init; } = "";
    [JsonIgnore] public Problem? Problem => Why is { } why ? new(why, About) : null;
}

/// <summary>In this folder of the PC the account of that entry counts.</summary>
internal sealed record FolderPlace(string Folder, string Site)
{
    /// <summary>Whether Git signs there. Null does what everything else does.</summary>
    public bool? Signs { get; init; }
}

/// <summary>What this PC knows about one vault. None of it is secret, and none of it belongs into the vault, because another PC has other folders and drives.</summary>
internal sealed record VaultHere
{
    public BackupPlace? Backup { get; init; }
    public ImmutableArray<FolderPlace> Folders { get; init; } = [];
    /// <summary>The repositories that the app shows with their Git site.</summary>
    public ImmutableArray<string> Repositories { get; init; } = [];
    /// <summary>When a key or a place was used here the last time, by the ID of the entry.</summary>
    public ImmutableDictionary<string, DateTime> Used { get; init; } = ImmutableDictionary<string, DateTime>.Empty;
    /// <summary>The servers that showed another key than before, by the ID of the entry.</summary>
    public ImmutableHashSet<string> Stopped { get; init; } = [];
    public ImmutableArray<string> Left { get; init; } = [];
    /// <summary>The names of servers that the person took out of one place, see <see cref="NameAway"/>.</summary>
    public ImmutableHashSet<string> NamesAway { get; init; } = [];
    /// <param name="linux">A Linux or a login of it, or empty for Windows.</param>
    public static string NameAway(string entry, string linux) => entry + " " + linux;
    public IReadOnlySet<string> HiddenIn(string linux) => NamesAway.Select(one => one.Split(' ', 2)).Where(one => one[1] == linux).Select(one => one[0]).ToHashSet();
    /// <summary>The entry of the key that signs for Git, or empty.</summary>
    public string SignsWith { get; init; } = "";
    /// <summary>Names and public keys for the time while the vault is locked, see <see cref="PublicPart"/>. Empty while the keys work nowhere here.</summary>
    public string Public { get; init; } = "";
}

/// <summary>What the app keeps about this PC.</summary>
internal sealed record PcState
{
    /// <summary>The path of the vault, or empty at the very first start.</summary>
    public string Vault { get; init; } = "";
    /// <summary>The IDs of this vault and of the others, by their path. With it the backups and the servers of a vault are known also while its file is gone.</summary>
    public ImmutableDictionary<string, string> Ids { get; init; } = ImmutableDictionary<string, string>.Empty;
    public ImmutableArray<string> Others { get; init; } = [];
    public bool Windows { get; init; }
    public bool Git { get; init; }
    /// <summary>The names of the Linux systems that use the keys. A login that isn't the usual one has its own, see <see cref="LinuxName"/>.</summary>
    public ImmutableArray<string> Linux { get; init; } = [];
    /// <summary>How the keys work there, by the same name. Without an entry the app opens them.</summary>
    public ImmutableDictionary<string, LinuxWay> LinuxWays { get; init; } = ImmutableDictionary<string, LinuxWay>.Empty;
    /// <summary>So many minutes a key stays open there after ssh opened it. Without an entry until that Linux stops.</summary>
    public ImmutableDictionary<string, int> LinuxMinutes { get; init; } = ImmutableDictionary<string, int>.Empty;
    /// <summary>The key files that lie in such a login themselves, by the entry of the same key in the vault. Known since the last look, so that nothing starts a Linux only to ask.</summary>
    public ImmutableDictionary<string, ImmutableDictionary<string, string>> LinuxFiles { get; init; } = ImmutableDictionary<string, ImmutableDictionary<string, string>>.Empty;
    /// <summary>The tunnels that are saved in such a login. Known since the last look, as the files are.</summary>
    public ImmutableDictionary<string, ImmutableArray<LinuxTunnel>> Tunnels { get; init; } = ImmutableDictionary<string, ImmutableArray<LinuxTunnel>>.Empty;
    /// <summary>What a Linux lacked the last time, by its name.</summary>
    public ImmutableDictionary<string, LinuxNeeds> LinuxNeeds { get; init; } = ImmutableDictionary<string, LinuxNeeds>.Empty;
    /// <summary>ssh or Git may have something from the app. It is set before the first of it is written, and it goes when all of it is taken back.</summary>
    public bool IsWritten { get; init; }
    /// <summary>What was written into a Linux the last time, as a check value, so that nothing starts it without a need. It goes when that is taken back.</summary>
    public ImmutableDictionary<string, string> LinuxDone { get; init; } = ImmutableDictionary<string, string>.Empty;
    /// <summary>The Linux systems whose ssh says when it hands the agent on to a server.</summary>
    public ImmutableHashSet<string> LinuxTells { get; init; } = [];
    public bool LocksWithWindows { get; init; } = true;
    /// <summary>Minutes, or 0 for no time.</summary>
    public int LockAfter { get; init; } = PcNow.UsualTime;
    public bool StartsWithWindows { get; init; }
    /// <summary>A starter on this PC waits for the drive of the app.</summary>
    public bool WaitsForDrive { get; init; }
    /// <summary>A program that needs a key starts the app when it is closed.</summary>
    public bool StartsWhenNeeded { get; init; } = true;
    /// <summary>By the ID of the vault.</summary>
    public ImmutableDictionary<string, VaultHere> Vaults { get; init; } = ImmutableDictionary<string, VaultHere>.Empty;

    /// <summary>The ID of the vault that lay there the last time, or empty when nobody has opened one there.</summary>
    public string IdOf(string path) => Ids.FirstOrDefault(one => IsSame(one.Key, path)).Value ?? "";
    internal static bool IsSame(string one, string two) => string.Equals(one, two, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    public LinuxWay WayOf(string linux) => LinuxWays.GetValueOrDefault(linux);
    /// <summary>These ask the app for the keys. The others have files of their own.</summary>
    [JsonIgnore] public IEnumerable<string> LinuxWithApp => Linux.Where(name => WayOf(name) == LinuxWay.App);
    /// <summary>The app opens the keys in Windows, in Git or in a Linux.</summary>
    [JsonIgnore] public bool IsOnSomewhere => Windows || Git || LinuxWithApp.Any();
    /// <summary>These still have something from the app and are no longer to have it.</summary>
    [JsonIgnore] public IEnumerable<string> LinuxToLeave => LinuxDone.Keys.Except(Linux);
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true, UseStringEnumConverter = true), JsonSerializable(typeof(PcState))]
internal sealed partial class PcJson : JsonSerializerContext;

/// <summary>
/// The file with <see cref="PcState"/>. The app is portable and can travel on a stick, so each PC has a file of its own. What works where and which drive has the backups is
/// different on each.
/// </summary>
internal sealed class PcFile
{
    private readonly Lock gate = new();
    private readonly string path;
    // What was noted while the file could not be read. It is done again on what the file has.
    private readonly List<Func<PcState, PcState>> waiting = [];

    public PcFile(string folder, string pc)
    {
        path = Path.Combine(folder, $"pc-{string.Concat(pc.Select(letter => char.IsAsciiLetterOrDigit(letter) || letter is '-' or '_' ? letter : '_'))}.json");
        // A scanner or a cloud program can hold a file for a moment.
        for (int tries = 0; tries < 5; tries++)
        {
            if (Read() is { } there) { Now = there; return; }
            Thread.Sleep(40 << tries);
        }
        Unread = path;
    }

    /// <returns>Null when the file is there and can't be read now.</returns>
    private PcState? Read()
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize(File.ReadAllText(path), PcJson.Default.PcState) ?? new() : new(); }
        catch (JsonException)
        {
            // The vault has everything that matters. The damaged file stays for whoever wants to look.
            try { File.Move(path, path + ".damaged", true); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
            return new();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    public PcState Now { get; private set; } = new();

    /// <summary>
    /// The path of the file while it is there and can't be read, otherwise empty. Until then nobody knows which vault this PC has, so nothing is written over the file.
    /// </summary>
    public string Unread { get; private set; } = "";

    /// <summary>Look whether the file can be read now. What was noted in the meantime is added to it.</summary>
    /// <returns>It could be read just now.</returns>
    public bool ReadAgain()
    {
        lock (gate)
        {
            if (Unread.Length == 0 || Read() is not { } there) return false;
            Now = waiting.Aggregate(there, (state, change) => change(state));
            (Unread, IsOwed) = ("", Now != there);
            waiting.Clear();
        }
        WriteOwed();
        return true;
    }

    /// <summary>Something counts that the drive doesn't have. After the end of the app it would be forgotten.</summary>
    public bool IsOwed { get; private set; }

    /// <summary>A choice of the person. It is written down, or this throws and nothing has changed.</summary>
    public void Change(Func<PcState, PcState> change)
    {
        lock (gate)
        {
            var next = change(Now);
            if (next == Now) return;
            Write(next);
            (Now, IsOwed) = (next, false);
        }
    }

    /// <summary>Something that was seen or done already, for example the last use of a key. It counts at once. A drive that can't take it now gets it later, so it never stops a login.</summary>
    public void Note(Func<PcState, PcState> change)
    {
        lock (gate)
        {
            // What changes nothing here can change something in the file.
            if (Unread.Length > 0) waiting.Add(change);
            var next = change(Now);
            if (next == Now) return;
            (Now, IsOwed) = (next, true);
            WriteOwed();
        }
    }

    /// <summary>Try once more to write what the drive didn't take.</summary>
    public void WriteOwed()
    {
        lock (gate)
        {
            if (!IsOwed || Unread.Length > 0) return;
            try
            {
                Write(Now);
                IsOwed = false;
            }
            catch (Problem) { }
        }
    }

    private void Write(PcState next)
    {
        if (Unread.Length > 0) throw new Problem(Reason.CannotWrite, Path.GetFileName(path));
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            WholeFile.Write(path, JsonSerializer.SerializeToUtf8Bytes(next, PcJson.Default.PcState));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { throw new Problem(Reason.CannotWrite, Path.GetFileName(path), error); }
    }
}
