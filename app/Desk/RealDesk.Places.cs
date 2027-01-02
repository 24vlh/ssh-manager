using System.Collections.Immutable;

namespace SshManager.Window;

using Site = SshManager.GitSite;

/// <summary>Servers and sites for Git.</summary>
public sealed partial class RealDesk
{
    private static string Who(ServerEntry server) => $"{server.Login}@{server.Address}";
    private static bool IsSameAddress(ServerEntry one, ServerEntry two) => string.Equals(one.Address, two.Address, StringComparison.OrdinalIgnoreCase);
    private static string SiteName(string address) => GitSites.Find(address)?.Name ?? address;
    private static ImmutableArray<HostKey> Trusted(Site site, DateTimeOffset at) => [.. site.HostKeys.Select(known => new HostKey(known, at))];

    /// <summary>The account that counts at this address, when the vault has several. The others count in single folders.</summary>
    private static bool IsUsual(IReadOnlyList<Entry> entries, Entry entry)
    {
        var server = entry.Current.Server!;
        if (!server.IsGit || server.IsForAddress) return true;
        return entries.Where(other => other.Current.Server is { IsGit: true } own && IsSameAddress(own, server)).All(other => other.Id == entry.Id);
    }

    private ImmutableArray<Place> MakePlaces(IReadOnlyList<Entry> entries)
    {
        var here = Here;
        var all = new List<Place>();
        foreach (var entry in entries)
        {
            if (entry.Current.Server is not { } server || !IsUsual(entries, entry)) continue;
            DateTime? used = here.Used.TryGetValue(entry.Id, out var at) ? at : null;
            var state = here.Stopped.Contains(entry.Id) ? PlaceState.Stopped : used is null ? PlaceState.NotTried : PlaceState.Works;
            string account = server.Git?.Account ?? "";
            all.Add(server.IsGit
                ? new(entry.Id, server.Name, account, NameOf(entries, server.Key), state, used, $"git clone git@{server.Address}:{(account.Length > 0 ? account : "NAME")}/PROJECT.git", IsGit: true)
                {
                    Port = server.Port, Trusted = First(server), SiteAddress = server.Address,
                    Folders = [.. from other in entries
                                  where other.Id != entry.Id && other.Current.Server is { IsGit: true } own && IsSameAddress(own, server)
                                  let its = other.Current.Server!
                                  let folder = here.Folders.FirstOrDefault(folder => folder.Site == other.Id)
                                  select new FolderAccount(folder?.Folder ?? "", its.Git?.Name ?? "", its.Git?.Address ?? "", NameOf(entries, its.Key)) { Signs = folder?.Signs }]
                }
                : new(entry.Id, server.Name, Who(server), NameOf(entries, server.Key), state, used, "ssh " + server.Name) { Port = server.Port, Through = NameOf(entries, server.Through), MayHandOn = server.MayForward, AsksEachTime = server.Ask is { } rule ? rule == AskWhen.EveryTime : null, Trusted = First(server) });
        }
        return [.. all.OrderBy(place => place.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    // The one that ssh would use stands first. A person compares one, and the rest is trusted together with it.
    private static (ServerKey Key, DateTime Since)? First(ServerEntry server) =>
        server.HostKeys.Select(host => (Known: PublicKey.TryReadBase64(host.Public, out var key) ? key : null, host.Since)).Where(host => host.Known is not null).OrderByDescending(host => host.Known!.Type == PublicKey.Ed25519).Select(host => ((ServerKey, DateTime)?)(Shown(host.Known!), host.Since.LocalDateTime)).FirstOrDefault();

    internal static ServerKey Shown(PublicKey key) => new(key.Type == PublicKey.Rsa ? "RSA" : key.Type.StartsWith("ecdsa-", StringComparison.Ordinal) ? "ECDSA" : Sentences.Of(key), key.Fingerprint);

    // ---- Change

    private void CheckPlaceName(string name, string? own = null)
    {
        if (!HostRules.IsName(name)) throw new Problem(Reason.NameNotAllowed, "name");
        if (Entries.FirstOrDefault(entry => entry.Id != own && string.Equals(entry.Current.Server?.Name, name, StringComparison.OrdinalIgnoreCase)) is { } other) throw new DeskProblem(T("Another place has the name {0}.", other.Current.Server!.Name));
    }

    /// <summary>A name for a new server that is still free. An address of a network stays as it is, because its first part alone says nothing.</summary>
    internal string FreePlaceName(string address)
    {
        string wanted = System.Net.IPAddress.TryParse(address, out _) ? address.Replace(':', '-') : address.Split('.')[0];
        if (!HostRules.IsName(wanted)) wanted = "server";
        return FreeName(wanted, Entries.Select(entry => entry.Current.Server?.Name).OfType<string>(), "-");
    }

    public void Change(Place place) => DoNow(() =>
    {
        var open = Open();
        var entry = Find(open, place.Id);
        var server = entry.Current.Server!;
        if (place.IsGit)
        {
            ChangeFolders(open, entry, place.Folders);
            return;
        }
        var entries = Entries;
        CheckPlaceName(place.Name, place.Id);
        var next = server with
        {
            Name = place.Name, Login = place.Login, Address = place.Address, Port = place.Port, MayForward = place.MayHandOn, Ask = place.AsksEachTime is { } asks ? asks ? AskWhen.EveryTime : AskWhen.ElsewhereOnly : null,
            Key = place.Key.Length == 0 ? null : KeyNamed(entries, place.Key).Id,
            Through = place.Through.Length == 0 ? null : entries.FirstOrDefault(other => other.Id != place.Id && other.Current.Server?.Name == place.Through)?.Id ?? throw new DeskProblem(T("The server {0} isn't in your vault any more.", place.Through)),
        };
        HostRules.Check(next);
        for (string? way = next.Through; way is not null; way = entries.FirstOrDefault(other => other.Id == way)?.Current.Server?.Through)
            if (way == place.Id) throw new DeskProblem(T("{0} is itself reached through {1}, so nobody would get there.", place.Through, place.Name));
        // Another machine has another key. The person looks at it at the next connection, as with every new server.
        bool isOther = !IsSameAddress(next, server) || next.Port != server.Port;
        if (isOther) next = next with { HostKeys = [] };
        if (isOther || next.Login != server.Login || next.Key != server.Key) NoteOf(open.Id, here => here with { Stopped = here.Stopped.Remove(place.Id), Used = here.Used.Remove(place.Id) });
        open.Change(draft => draft.Change(entry, next));
    });

    /// <summary>The accounts of a site that count only in single folders. In the vault each is an entry, and this PC knows its folder.</summary>
    private void ChangeFolders(Vault open, Entry site, ImmutableArray<FolderAccount> wanted)
    {
        // The person saw no folders, so whatever they want now would delete the accounts that are there.
        if (file.Unread.Length > 0) throw new DeskProblem(T("Your settings on this PC can't be read yet, so we don't know its folders. Try again in a moment. Nothing was changed."));
        var entries = Entries;
        var server = site.Current.Server!;
        var here = HereOf(open);
        var now = entries.Where(other => other.Id != site.Id && other.Current.Server is { IsGit: true } own && IsSameAddress(own, server)).ToList();
        var names = entries.Select(entry => entry.Current.Server?.Name).OfType<string>().ToList();
        // First everything is looked at, so that one wrong entry changes nothing.
        var next = new List<(Entry? Before, ServerEntry Account, FolderAccount Wanted)>();
        foreach (var account in wanted)
        {
            var before = now.FirstOrDefault(other => account.Folder.Length > 0 && here.Folders.Any(folder => folder.Site == other.Id && IsSame(folder.Folder, account.Folder)))
                ?? now.FirstOrDefault(other => other.Current.Server!.Git is { } git && git.Name == account.Name && git.Address == account.Address && NameOf(entries, other.Current.Server.Key) == account.Key);
            if (before is not null) now.Remove(before);
            if (!HostRules.IsPerson(account.Name)) throw new DeskProblem(T("Git can't write this name into a commit. Leave out < and >."));
            if (!HostRules.IsMail(account.Address)) throw new DeskProblem(T("Git can't write this email address into a commit."));
            string name = before?.Current.Server!.Name ?? FreeName(server.Name + "-" + string.Concat(Path.GetFileName(Path.TrimEndingDirectorySeparator(account.Folder)).Where(letter => char.IsAsciiLetterOrDigit(letter))).ToLowerInvariant(), names, "-");
            names.Add(name);
            var its = (before?.Current.Server ?? new ServerEntry { Name = name, Address = server.Address, Port = server.Port, Login = server.Login, HostKeys = server.HostKeys, Added = DateTimeOffset.UtcNow }) with
            {
                Key = KeyNamed(entries, account.Key).Id, Git = new GitAccount(account.Name, account.Address) { Account = before?.Current.Server!.Git?.Account ?? "" }
            };
            HostRules.Check(its);
            next.Add((before, its, account));
        }
        var ofSite = entries.Where(entry => entry.Current.Server is { IsGit: true } own && IsSameAddress(own, server)).Select(entry => entry.Id).ToHashSet();
        var folders = new List<FolderPlace>();
        open.Change(draft =>
        {
            foreach (var gone in now) draft.Remove(gone);
            // With several entries for one address somebody has to say which one counts outside of the folders.
            if (!server.IsForAddress) draft.Change(site, server with { IsForAddress = true });
            foreach (var (before, account, its) in next)
            {
                string made = before?.Id ?? "";
                if (before is null) made = draft.Add(account);
                else if (before.Current.Server != account) draft.Change(before, account);
                if (its.Folder.Length > 0) folders.Add(new(its.Folder, made) { Signs = its.Signs });
            }
        });
        NoteOf(open.Id, own => own with { Folders = [.. own.Folders.Where(folder => !ofSite.Contains(folder.Site)), .. folders] });
        Follow();
    }

    // ---- Sites for Git

    public ImmutableArray<GitSite> Sites => [.. GitSites.All.Select(site => new GitSite(site.Name, site.Address)), .. from entry in Entries
        where entry.Current.Server is { IsGit: true } own && GitSites.Find(own.Address) is null && IsUsual(Entries, entry)
        let server = entry.Current.Server!
        select new GitSite(server.Name, server.Address) { Trusted = First(server)?.Key }];

    public void OpenKeysPage(GitSite site) => pc.Browse(GitSites.Find(site.Address)?.KeysPage ?? $"https://{site.Address}/user/settings/keys");

    public string GitName => ReadGit("user.name") ?? "";

    private string? ReadGit(string name)
    {
        try { return pc.Git is { } git ? new GitSetup(git, Memory).Get(name) : null; }
        catch (Problem) { return null; }
    }

    // The port and the server key that were compared when the person went to a site of their own.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (int Port, PublicKey Key)> sitesSeen = new(StringComparer.OrdinalIgnoreCase);

    private (int Port, ImmutableArray<PublicKey> Keys) DoorOf(GitSite site)
    {
        if (GitSites.Find(site.Address) is { } known) return (22, [.. known.HostKeys.Select(KeyIn).OfType<PublicKey>()]);
        if (sitesSeen.TryGetValue(site.Address, out var seen)) return (seen.Port, [seen.Key]);
        var server = Entries.Select(entry => entry.Current.Server).FirstOrDefault(own => own is { IsGit: true, HostKeys.IsEmpty: false } && string.Equals(own.Address, site.Address, StringComparison.OrdinalIgnoreCase));
        return server is null ? (22, []) : (server.Port, [.. server.HostKeys.Select(host => KeyIn(host.Public)).OfType<PublicKey>()]);
    }

    private static PublicKey? KeyIn(string text) => PublicKey.TryReadBase64(text, out var key) ? key : null;

    public Task<string?> AskSite(GitSite site, string key, CancellationToken stop) => OnTheWay(async () =>
    {
        var entry = KeyNamed(Entries, key);
        var (port, keys) = DoorOf(site);
        if (keys is not [var trusted, ..]) throw new DeskProblem(T("Nobody has compared the server key of {0} yet. Type its address on the first page.", site.Name));
        using var login = new ServerLogin(site.Address, port, "git");
        string? account = await WithPassphrase(entry, site.Name, open => login.Greet(trusted, entry, open, stop), stop).ConfigureAwait(false);
        if (account is not null) NoteUse(entry, null, site.Name);
        return account;
    });

    public void Use(GitSite site, string key, string account) => DoNow(() =>
    {
        var open = Open();
        var entries = Entries;
        var at = DateTimeOffset.UtcNow;
        var (port, keys) = DoorOf(site);
        string its = KeyNamed(entries, key).Id;
        var before = entries.FirstOrDefault(entry => entry.Current.Server is { IsGit: true } own && string.Equals(own.Address, site.Address, StringComparison.OrdinalIgnoreCase) && IsUsual(entries, entry));
        string made = before?.Id ?? "";
        open.Change(draft =>
        {
            if (before is { Current.Server: { } server }) draft.Change(before, server with { Key = its, Git = (server.Git ?? new()) with { Account = account }, IsForAddress = true, HostKeys = GitSites.Find(site.Address) is null && !keys.IsEmpty ? [.. keys.Select(known => new HostKey(known.Base64, at))] : server.HostKeys });
            else made = draft.Add(new ServerEntry
            {
                Name = FreeName(HostRules.IsName(site.Name) ? site.Name : FreePlaceName(site.Address), entries.Select(entry => entry.Current.Server?.Name).OfType<string>(), "-"), Address = site.Address, Port = port, Login = "git", Key = its,
                Git = new GitAccount { Account = account }, IsForAddress = true, Added = at, HostKeys = [.. keys.Select(known => new HostKey(known.Base64, at))]
            });
        });
        Mark(made, its);
    });

    /// <summary>It worked just now, so the page says so.</summary>
    private void Mark(string place, string? key)
    {
        NoteHere(here =>
        {
            var used = here.Used;
            if (place.Length > 0) used = used.SetItem(place, DateTime.Now);
            if (key is not null) used = used.SetItem(key, DateTime.Now);
            return here with { Used = used, Stopped = here.Stopped.Remove(place) };
        });
        Show();
    }

    // ---- On the way to a server

    public Typed? Read(string text) => TypedServer.Read(text) is { } typed ? new Typed((typed.Login.Length > 0 ? typed.Login + "@" : "") + typed.Address + (typed.Port == 22 ? "" : ":" + Number(typed.Port)), typed.Address, typed.NotUsed) : null;

    public IVisit Visit(string text)
    {
        string name = text.Trim();
        var entries = Entries;
        // A name from the list is meant before an address.
        if (entries.FirstOrDefault(entry => entry.Current.Server is { IsGit: false } own && string.Equals(own.Name, name, StringComparison.OrdinalIgnoreCase)) is { } named) return new RealVisit(this, named);
        var typed = TypedServer.Read(text) ?? throw new DeskProblem(T("This is not the address of a server."));
        var there = entries.Where(entry => entry.Current.Server is { } own && own.IsGit == IsGitPlace(typed) && string.Equals(own.Address, typed.Address, StringComparison.OrdinalIgnoreCase) && own.Port == typed.Port && IsUsual(entries, entry)).ToArray();
        // Without a login ssh takes the one of this account. When the address is in the list only once, that entry is meant.
        var meant = there.FirstOrDefault(entry => entry.Current.Server!.Login == (typed.Login.Length > 0 ? typed.Login : pc.User)) ?? (typed.Login.Length == 0 && there is [var only] ? only : null);
        return meant is not null && typed.KeyFile.Length == 0 && typed.Through.Length == 0 ? new RealVisit(this, meant) : new RealVisit(this, typed);
    }

    public IVisit Visit(Place place) => new RealVisit(this, Find(Open(), place.Id));

    public async Task<LoginNow> TryLogin(Place place, CancellationToken stop)
    {
        using var visit = new RealVisit(this, Find(Open(), place.Id));
        return await visit.Test(stop).ConfigureAwait(false);
    }

    /// <summary>A way through the network. It holds nothing up, because a server can take long.</summary>
    private static async Task<TMade> OnTheWay<TMade>(Func<Task<TMade>> work)
    {
        try { return await Task.Run(work).ConfigureAwait(false); }
        catch (Exception error) when (error is ObjectDisposedException or LockedProblem) { throw new DeskProblem(T("The vault was locked in the meantime. We stopped."), error); }
        catch (Exception error) when (InWords(error) is { } said) { throw said; }
    }

    /// <summary>Do something with a key, and ask for its passphrase when the vault doesn't have it.</summary>
    private async Task<TMade> WithPassphrase<TMade>(Entry entry, string where, Func<Func<Entry, PrivateKey>, Task<TMade>> work, CancellationToken stop)
    {
        try { return await work(key => OpenKey(key)).ConfigureAwait(false); }
        catch (Problem problem) when (problem.Reason == Reason.KeyNeedsPassphrase) { }
        using var typed = await AskFor(entry, new(Own, ""), where, stop).ConfigureAwait(false) ?? throw new OperationCanceledException(stop);
        return await work(key => OpenKey(key, key.Id == entry.Id ? typed : null)).ConfigureAwait(false);
    }
}
