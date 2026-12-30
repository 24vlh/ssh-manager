using System.Text.Json;

namespace SshManager;

/// <summary>
/// The names, addresses and public keys of a vault, for the time while it is locked. ssh asks the app then too, and the app writes the configuration again at each start, because
/// its pipe has a new name. The same stands readable in the files for ssh. No file, passphrase or note is in it.
/// </summary>
public static class PublicPart
{
    public static string Write(IEnumerable<Entry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        return JsonSerializer.Serialize(new VaultData { Entries = [.. entries.Select(Of).OfType<Entry>()] }, VaultJson.Default.VaultData);
    }

    /// <returns>
    /// Entries that can go into the configuration and into <see cref="AgentView"/>. Null when the text is empty or damaged. Then nobody knows them until the vault is open, and that is something else than a vault without entries.
    /// </returns>
    public static IReadOnlyList<Entry>? Read(string text)
    {
        try { return text.Length > 0 && JsonSerializer.Deserialize(text, VaultJson.Default.VaultData)?.Entries is { IsDefault: false } entries ? entries : null; }
        catch (JsonException) { return null; }
    }

    private static Entry? Of(Entry entry)
    {
        var now = entry.Current;
        // The name of the file tells the agent that there is a private half. Where it lies stays out.
        var key = now.Key is not { Public.Length: > 0, PrivateFile: not null } own ? null : new KeyEntry { Name = own.Name, Public = own.Public, Ask = own.Ask, PrivateFile = new("", "", 0) };
        var server = now.Server is not { } there ? null : there with { Note = "", Added = default, More = null, HostKeys = [.. there.HostKeys.Select(host => new HostKey(host.Public, default))] };
        return key is null && server is null ? null : new Entry { Id = entry.Id, Versions = [new EntryVersion { Id = now.Id, Key = key, Server = server }] };
    }
}
