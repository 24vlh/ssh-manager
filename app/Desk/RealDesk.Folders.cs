using System.Collections.Immutable;

namespace SshManager.Window;

// How the folders on this PC connect to a Git site. Only the address inside a repository changes, and Git itself writes it.
public sealed partial class RealDesk
{
    private const int MostFolders = 50;

    public async Task<ImmutableArray<FolderWay>> FoldersOf(Place site)
    {
        ArgumentNullException.ThrowIfNull(site);
        if (pc.Git is null || GitSites.Find(site.SiteAddress) is null) return [];
        string its = id;
        // Git has asked for a key from these, and those the person has added or Git has asked from before.
        string[] known = [.. Here.Repositories, .. uses.Lines.Where(line => line is { Place: "Windows", Folder.Length: > 0 } && line.Program.Split(" · ").Contains("git", StringComparer.OrdinalIgnoreCase)).Select(line => line.Folder).Distinct()];
        using var few = new SemaphoreSlim(6);
        var seen = await Task.WhenAll(known.Distinct().Select(async folder =>
        {
            await few.WaitAsync().ConfigureAwait(false);
            // A drive can be away and a repository can be gone. Nobody asked about this one, so nothing is said.
            try { return await WayOf(folder, site).ConfigureAwait(false); }
            catch (Exception error) when (error is DeskProblem or Problem or IOException or UnauthorizedAccessException) { return null; }
            finally { few.Release(); }
        })).ConfigureAwait(false);
        var ways = seen.OfType<FolderWay>().DistinctBy(way => way.Folder, OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal).OrderBy(way => way.Folder, StringComparer.CurrentCultureIgnoreCase).ToImmutableArray();
        Remember(its, ways);
        return ways;
    }

    public async Task<FolderWay> AddFolder(string folder, Place site)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(site);
        string its = id;
        try
        {
            var way = await WayOf(folder, site).ConfigureAwait(false);
            Remember(its, [way]);
            return way;
        }
        catch (Exception error) when (InWords(error) is { } said) { throw said; }
    }

    private void Remember(string vault, ImmutableArray<FolderWay> ways)
    {
        var before = (State.Vaults.GetValueOrDefault(vault) ?? new()).Repositories;
        string[] more = [.. ways.Select(way => way.Folder).Where(folder => !before.Any(own => IsSame(own, folder)))];
        // The newest ones stay.
        if (more.Length > 0) NoteOf(vault, own => own with { Repositories = [.. own.Repositories.Concat(more).TakeLast(MostFolders)] });
    }

    private async Task<string> GitIn(string folder, params string[] words)
    {
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(over.Token);
        patience.CancelAfter(TimeSpan.FromSeconds(20));
        try
        {
            var (code, said) = await pc.AskGit(folder, words, patience.Token).ConfigureAwait(false);
            return code == 0 ? said : throw new DeskProblem(T("Git couldn't do it. It says: {0}", said.Trim() is { Length: > 0 } last ? last.Split('\n')[^1].Trim() : Number(code)));
        }
        catch (OperationCanceledException) when (!over.IsCancellationRequested) { throw new DeskProblem(T("Git didn't answer about {0}.", folder)); }
    }

    /// <summary>What Git says about the repository of this folder.</summary>
    private async Task<FolderWay> WayOf(string folder, Place site)
    {
        if (pc.Git is null) throw new DeskProblem(T("Git isn't installed on this PC"));
        if (!Directory.Exists(folder)) throw new DeskProblem(T("The folder {0} isn't there.", folder));
        string top = folder;
        try { top = Path.GetFullPath((await GitIn(folder, "rev-parse", "--show-toplevel").ConfigureAwait(false)).Trim()); }
        catch (DeskProblem)
        {
            // A repository without files of its own has no such folder.
            try { await GitIn(folder, "rev-parse", "--git-dir").ConfigureAwait(false); }
            catch (DeskProblem problem) { throw new DeskProblem(T("There is no Git repository in {0}, or Git doesn't trust it.", folder) + " " + problem.Message); }
        }
        var found = (await AddressesIn(top, site).ConfigureAwait(false)).ToArray();
        if (found.Length == 0) throw new DeskProblem(T("The repository in {0} doesn't connect to {1}.", top, site.Name));
        // A setting of Git can turn one way into the other. Then Git takes that one, whatever stands in the repository.
        var first = found.FirstOrDefault(one => one.Name == "remote.origin.url") ?? found[0];
        string real = (await GitIn(top, "remote", "get-url", first.Name.Split('.', 2)[1][..^(first.Name.EndsWith(".pushurl", StringComparison.Ordinal) ? 8 : 4)]).ConfigureAwait(false)).Trim().Split('\n')[^1];
        bool isSsh = GitAddress.TryRead(real, out var its) ? its.IsSsh : first.Address.IsSsh;
        string parent = Path.TrimEndingDirectorySeparator(top) + Path.DirectorySeparatorChar;
        var own = site.Folders.Where(account => account.Folder.Length > 0 && parent.StartsWith(Path.TrimEndingDirectorySeparator(account.Folder) + Path.DirectorySeparatorChar, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)).MaxBy(account => account.Folder.Length);
        return new(top, isSsh, own?.Key ?? site.Key, [.. found.Select(one => new FolderAddress(one.Name, one.Address.Shown, one.Address.IsSsh ? one.Address.Shown : one.Address.Ssh, one.Address.IsSsh ? one.Address.Https : one.Address.Shown))])
        {
            LosesLogin = found.Any(one => one.Address.HoldsLogin),
            WhyFixed = own is not null && State.Git ? T("This folder belongs to an account of its own. Git reaches it only with SSH and the key {0}.", own.Key)
                : isSsh != first.Address.IsSsh ? T("One of your own settings of Git changes the address, so Git takes the other way, whatever stands here.") : ""
        };
    }

    private sealed record AddressFound(string Name, string Raw, GitAddress Address);

    private async Task<IEnumerable<AddressFound>> AddressesIn(string folder, Place site)
    {
        var (_, said) = await pc.AskGit(folder, ["config", "--local", "-z", "--get-regexp", @"^remote\..*\.(url|pushurl)$"], over.Token).ConfigureAwait(false);
        return [.. from line in said.Split('\0', StringSplitOptions.RemoveEmptyEntries)
                   let end = line.IndexOf('\n', StringComparison.Ordinal)
                   where end > 0
                   let raw = line[(end + 1)..]
                   where GitAddress.TryRead(raw, out var address) && GitSites.Find(site.SiteAddress)?.Address == address.Site.Address
                   select new AddressFound(line[..end], raw, GitAddress.TryRead(raw, out var its) ? its : null!)];
    }

    public async Task ChangeWay(Place site, FolderWay way, bool isSsh)
    {
        ArgumentNullException.ThrowIfNull(site);
        ArgumentNullException.ThrowIfNull(way);
        if (way.WhyFixed.Length > 0) throw new DeskProblem(way.WhyFixed);
        await Do(async () =>
        {
            var now = (await AddressesIn(way.Folder, site).ConfigureAwait(false)).ToArray();
            if (!now.Select(one => (one.Name, one.Address.Shown)).SequenceEqual(way.Addresses.Select(one => (one.Name, one.Now)))) throw new DeskProblem(T("The address has changed meanwhile. Open this folder again. Nothing was changed."));
            var done = new List<(string Name, string Before, string After)>();
            try
            {
                foreach (var one in now.Where(one => one.Address.IsSsh != isSsh))
                {
                    string next = isSsh ? one.Address.Ssh : one.Address.Https;
                    await GitIn(way.Folder, "config", "--local", "--fixed-value", "--replace-all", one.Name, next, one.Raw).ConfigureAwait(false);
                    done.Add((one.Name, one.Raw, next));
                }
            }
            catch (Exception)
            {
                // All of them or none.
                foreach (var (name, before, after) in done) await pc.AskGit(way.Folder, ["config", "--local", "--fixed-value", "--replace-all", name, before, after], CancellationToken.None).ConfigureAwait(false);
                throw;
            }
            return true;
        }).ConfigureAwait(false);
    }
}
