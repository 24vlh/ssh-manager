using System.Collections.Immutable;

namespace SshManager.Window;

public sealed partial class RealDesk
{
    /// <summary>One way to one server. It keeps what it learned until it is disposed, and writes nothing into the vault before the person agreed.</summary>
    private sealed class RealVisit : IVisit
    {
        private readonly RealDesk desk;
        private readonly TypedServer? typed;
        private Entry? place;
        private readonly string address, user;
        private readonly int port;
        private readonly bool isGit;
        private ServerLogin? login;
        // The keys of the server that the person looked at, by their fingerprint.
        private readonly Dictionary<string, PublicKey> seen = [];
        private PublicKey? trusted;
        // The entries of the keys that the server saw, in their order.
        private readonly List<string> shown = [];
        private (Secret Password, string Key, string Name)? waiting;
        // What the person typed for keys whose passphrase the vault doesn't keep. Each is asked once on this way and forgotten at its end.
        private readonly Dictionary<string, Secret> phrases = [];

        public RealVisit(RealDesk desk, Entry place)
        {
            var server = place.Current.Server!;
            (this.desk, this.place, address, user, port, isGit) = (desk, place, server.Address, server.Login, server.Port, server.IsGit);
        }

        public RealVisit(RealDesk desk, TypedServer typed)
        {
            // Without a login ssh takes the name of the account, and so do we.
            (this.desk, this.typed, address, user, port, isGit) = (desk, typed, typed.Address, typed.Login.Length > 0 ? typed.Login : desk.pc.User, typed.Port, IsGitPlace(typed));
        }

        public string Address => place?.Current.Server!.Name ?? address;

        /// <summary>The connection, with the servers in front of it. Each of those is trusted already, or nobody gets through it.</summary>
        private ServerLogin Way() => login ??= new(address, port, user) { Through = Front() };

        private Passage? Front()
        {
            var entries = desk.Entries;
            if (place is not null) return Front(entries, place.Current.Server!.Through, []);
            if (typed!.Through.Length == 0) return null;
            var first = TypedServer.Read(typed.Through);
            var found = entries.FirstOrDefault(entry => entry.Current.Server is { IsGit: false } own && (string.Equals(own.Name, typed.Through, StringComparison.OrdinalIgnoreCase)
                || first is not null && string.Equals(own.Address, first.Address, StringComparison.OrdinalIgnoreCase) && (first.Login.Length == 0 || first.Login == own.Login)));
            return found is null ? throw new DeskProblem(T("The way goes through {0}, which isn't in your list. Connect to that one first.", typed.Through)) : Front(entries, found.Id, []);
        }

        private Passage? Front(IReadOnlyList<Entry> entries, string? id, HashSet<string> before)
        {
            if (id is null) return null;
            if (!before.Add(id) || entries.FirstOrDefault(entry => entry.Id == id)?.Current.Server is not { } server) throw new DeskProblem(T("A server on the way isn't in your vault any more. Choose another way in the details."));
            if (server.HostKeys.Select(host => KeyIn(host.Public)).OfType<PublicKey>().FirstOrDefault() is not { } known) throw new DeskProblem(T("The way goes through {0}, and nobody has compared its server key yet. Connect to {0} first.", server.Name));
            if (entries.FirstOrDefault(entry => entry.Id == server.Key) is not { } key) throw new DeskProblem(T("The way goes through {0}, which has no key. Choose one in its details.", server.Name));
            return new(new(server.Address, server.Port, server.Login) { Through = Front(entries, server.Through, before) }, known, key, Open);
        }

        public Task<VisitStep> Go(CancellationToken stop) => Step(async () =>
        {
            // Another try begins anew, also after a server in front was away.
            login?.Dispose();
            login = null;
            if (place is not null && place.Current.Server!.HostKeys.Select(host => KeyIn(host.Public)).OfType<PublicKey>().ToArray() is { Length: > 0 } known) return await GoKnown(known, stop).ConfigureAwait(false);
            // The big sites publish their keys, and the app brings them along.
            if (GitSites.Find(address) is { } site)
            {
                trusted = site.HostKeys.Select(KeyIn).OfType<PublicKey>().First();
                return await TryKeys(stop).ConfigureAwait(false);
            }
            var shown = (await Asking(() => Way().Look(stop), stop).ConfigureAwait(false)).Key;
            seen[shown.Fingerprint] = shown;
            return new FirstTime(address, Shown(shown), typed?.NotUsed ?? []);
        });

        private async Task<VisitStep> GoKnown(PublicKey[] known, CancellationToken stop)
        {
            var server = place!.Current.Server!;
            // The connection asks for the kind that is trusted. So a server that only has more kinds than before is no stranger.
            trusted = known.OrderByDescending(key => key.Type == PublicKey.Ed25519).First();
            try { return await TryKeys(stop).ConfigureAwait(false); }
            catch (Problem problem) when (problem.Reason == Reason.OtherServerKey && problem.Detail == address)
            {
                desk.NoteHere(here => here with { Stopped = here.Stopped.Add(place.Id) });
                desk.Show();
                var now = (await Asking(() => Way().Look(stop), stop).ConfigureAwait(false)).Key;
                seen[now.Fingerprint] = now;
                var before = trusted;
                trusted = null;
                var shown = desk.Now.Places.FirstOrDefault(own => own.Id == place.Id) ?? new Place(place.Id, server.Name, Who(server), "", PlaceState.Stopped, null, "");
                return new OtherServerKey(shown, Shown(before), server.HostKeys.First(host => host.Public == before.Base64).Since.LocalDateTime, Shown(now));
            }
        }

        /// <summary>The server is who it says. Which of the keys does it take?</summary>
        private async Task<VisitStep> TryKeys(CancellationToken stop)
        {
            var entries = desk.Entries;
            // A server that was kept before it answered has no key yet, so it is asked like one that was typed.
            return await TryKeys(entries, place?.Current.Server!.Key is { } own ? [.. entries.Where(entry => entry.Id == own)]
                : [.. KeyOffer.For(entries, desk.SigningKeys(entries), address, await Named(entries, stop).ConfigureAwait(false)).Keys], stop).ConfigureAwait(false);
        }

        public Task<VisitStep> TryKey(string key, CancellationToken stop) => Step(() => TryKeys(desk.Entries, [KeyNamed(desk.Entries, key)], stop));

        private async Task<VisitStep> TryKeys(IReadOnlyList<Entry> entries, Entry[] offer, CancellationToken stop)
        {
            foreach (var one in offer) if (!shown.Contains(one.Id)) shown.Add(one.Id);
            var answer = await Try(offer, stop).ConfigureAwait(false);
            if (answer.Found == LoginFound.Works && answer.Key is { } key)
            {
                // A site for Git says whose key it is.
                string account = isGit ? await Asking(() => Way().Greet(trusted!, key, Open, stop), stop).ConfigureAwait(false) ?? "" : "";
                return await Arrive(key, place?.Current.Server!.Name ?? desk.FreePlaceName(address), stop, account).ConfigureAwait(false);
            }
            return new NoKeyFits(address, user, [.. shown.Select(id => NameOf(entries, id))], answer.TakesPassword && !isGit, place?.Current.Server!.Name ?? desk.FreePlaceName(address));
        }

        /// <summary>Log in with one of these keys. The server says first which one it takes, so nobody is asked for a passphrase that isn't needed.</summary>
        private Task<LoginAnswer> Try(Entry[] offer, CancellationToken stop) => Asking(async () =>
        {
            var answer = await Way().Try(trusted!, offer, Open, stop).ConfigureAwait(false);
            return answer.Found == LoginFound.NeedsPassphrase ? throw new Problem(Reason.KeyNeedsPassphrase, answer.Key!.Current.Key!.Name) : answer;
        }, stop);

        private PrivateKey Open(Entry key) => desk.OpenKey(key, phrases.GetValueOrDefault(key.Id));

        /// <summary>Do one step on the way. When a key needs its passphrase there, for this server or for one in front of it, the person is asked and the step begins again.</summary>
        private async Task<TMade> Asking<TMade>(Func<Task<TMade>> step, CancellationToken stop)
        {
            while (true)
            {
                try { return await step().ConfigureAwait(false); }
                catch (Problem problem) when (problem.Reason == Reason.KeyNeedsPassphrase && Closed(problem) is { } key)
                {
                    phrases[key.Id] = await desk.AskFor(key, new(Own, ""), Address, stop).ConfigureAwait(false) ?? throw new OperationCanceledException(stop);
                }
            }
            Entry? Closed(Problem problem) => desk.Entries.FirstOrDefault(entry => entry.Current.Key?.Name == problem.Detail && !phrases.ContainsKey(entry.Id));
        }

        // "ssh -i key.pem …": the key of that file, when the vault has it.
        private Task<PublicKey?> Named(IReadOnlyList<Entry> entries, CancellationToken stop) => Task.Run(() =>
        {
            if (typed is not { KeyFile.Length: > 0 }) return null;
            string path = typed.KeyFile.StartsWith('~') ? Path.Combine(Path.GetDirectoryName(desk.pc.SshFolder)!, typed.KeyFile[1..].TrimStart('/', '\\')) : typed.KeyFile;
            if (Path.IsPathFullyQualified(path) && File.Exists(path))
                using (var there = KeyImport.Look([path]))
                    if (there.Keys is [{ Public: { } its }, ..]) return entries.Whole(its) is not null ? its : throw new DeskProblem(T("The key in {0} isn't in your vault yet. Take it in on the page Keys, then connect again.", typed.KeyFile));
            // The file isn't there, or only a terminal knows its folder. The vault has the names of the files, and whoever names a key wants that one and no other.
            string name = Path.GetFileName(typed.KeyFile);
            return entries.Where(entry => entry.Current.Key?.PrivateFile?.Name == name).ToArray() switch
            {
                [{ Current.Key: { } same }] => KeyIn(same.Public) ?? throw new DeskProblem(T("The public half of {0} isn't known yet. Leave out “-i {1}” and choose the key here.", same.Name, typed.KeyFile)),
                [] => throw new DeskProblem(T("Your vault has no key from a file {0}. Take it in on the page Keys, or leave out “-i {1}” and choose another key here.", name, typed.KeyFile)),
                _ => throw new DeskProblem(T("Your vault has several keys from files with the name {0}. Leave out “-i {1}” and choose the key here.", name, typed.KeyFile))
            };
        }, stop);

        public Task<ImmutableArray<ServerKey>> OtherKeys(CancellationToken stop) => OnTheWay<ImmutableArray<ServerKey>>(async () =>
        {
            var others = await Asking(() => Way().LookAtOthers(seen.Values.First(), stop), stop).ConfigureAwait(false);
            foreach (var key in others) seen[key.Fingerprint] = key;
            return [.. others.Select(Shown)];
        });

        public Task<VisitStep> Trust(ServerKey key, CancellationToken stop) => Step(async () =>
        {
            trusted = seen[key.Value];
            if (isGit) desk.sitesSeen[address] = (port, trusted);
            return await TryKeys(stop).ConfigureAwait(false);
        });

        public Task<VisitStep?> PutKey(Secret password, string key, string name, CancellationToken stop) => OnTheWay<VisitStep?>(async () =>
        {
            if (place is null || place.Current.Server!.Name != name) desk.CheckPlaceName(name, place?.Id);
            waiting?.Password.Dispose();
            waiting = (new Secret(password.Bytes), key, name);
            try { return await Put(false, stop).ConfigureAwait(false); }
            catch (Problem problem) when (problem.Reason == Reason.LoginRefused) { return null; }
            catch (Problem problem) when (problem.Reason == Reason.OpensAllAdministrators) { return new OpensMore(address, user, key); }
        });

        public Task<VisitStep> PutKeyForAll(CancellationToken stop) => OnTheWay(() => Put(true, stop));

        private async Task<VisitStep> Put(bool forAll, CancellationToken stop)
        {
            var (password, key, name) = waiting!.Value;
            var entry = KeyNamed(desk.Entries, key);
            var shown = KeyIn(entry.Current.Key!.Public) ?? throw new DeskProblem(T("The public half of {0} isn't known yet.", key));
            await Asking(() => Way().PutKey(trusted!, password, shown, entry.Current.Key.Comment.Length > 0 ? entry.Current.Key.Comment : key, forAll, stop), stop).ConfigureAwait(false);
            // Only a login proves that the server takes it.
            var answer = await Try([entry], stop).ConfigureAwait(false);
            if (answer.Found != LoginFound.Works) throw new DeskProblem(T("The key is on the server now, but the server doesn't take it. Ask whoever looks after {0} whether keys are allowed there.", address));
            return await Arrive(entry, name, stop).ConfigureAwait(false);
        }

        public string NewName => place is null && !isGit ? desk.FreePlaceName(address) : "";

        public void KeepForLater(string key, string name) => desk.DoNow(() =>
        {
            if (place is null || place.Current.Server!.Name != name) desk.CheckPlaceName(name, place?.Id);
            Write(key.Length > 0 ? KeyNamed(desk.Entries, key) : null, name);
        });

        /// <summary>Would the login work now? Nobody is asked, nothing opens, and only the key that the person compared proves the server.</summary>
        public Task<LoginNow> Test(CancellationToken stop) => OnTheWay(async () =>
        {
            var server = place!.Current.Server!;
            if (desk.Entries.FirstOrDefault(entry => entry.Id == server.Key) is not { Current.Key: { } own } key || !own.IsWhole) return new LoginNow(LoginTest.NoKey, Sentences.Of(LoginTest.NoKey, server.Name, "", isGit));
            LoginNow Is(LoginTest kind, string account = "") => new(kind, Sentences.Of(kind, server.Name, own.Name, isGit, account));
            if (server.HostKeys.Select(host => KeyIn(host.Public)).OfType<PublicKey>().OrderByDescending(host => host.Type == PublicKey.Ed25519).FirstOrDefault() is not { } known) return Is(LoginTest.NotCompared);
            string? account = "";
            try
            {
                if (isGit) account = await Way().Greet(known, key, Open, stop).ConfigureAwait(false);
                else if (await Way().Try(known, [key], Open, stop).ConfigureAwait(false) is var answer && answer.Found != LoginFound.Works) return Is(answer.Found == LoginFound.NeedsPassphrase ? LoginTest.KnowsKey : LoginTest.TakesNoKey);
            }
            // A site says that it knows the key before the key has to sign. The key of a server in front is another matter, and only a visit asks for its passphrase.
            catch (Problem problem) when (problem.Reason == Reason.KeyNeedsPassphrase && isGit && problem.Detail == own.Name) { return Is(LoginTest.KnowsKey); }
            catch (Problem problem) when (problem.Reason == Reason.KeyNeedsPassphrase) { throw new DeskProblem(T("The server on the way needs {0}, and we don't have its passphrase. Press Connect and type it.", problem.Detail), problem); }
            // The same from a server in front goes on as a problem that names it.
            catch (Problem problem) when (problem.Detail == address && problem.Reason is Reason.NoAnswer or Reason.ClosedAtOnce) { return Is(problem.Reason == Reason.NoAnswer ? LoginTest.NoAnswer : LoginTest.ClosedAtOnce); }
            catch (Problem problem) when (problem.Detail == address && problem.Reason == Reason.OtherServerKey)
            {
                desk.NoteHere(here => here with { Stopped = here.Stopped.Add(place.Id) });
                desk.Show();
                return Is(LoginTest.OtherServerKey);
            }
            if (account is null) return Is(LoginTest.TakesNoKey);
            desk.NoteUse(key, place, server.Name);
            desk.Mark(place.Id, key.Id);
            return Is(LoginTest.Works, account);
        });

        /// <summary>The key opens the server. Now it goes into the vault, and the terminal opens.</summary>
        private async Task<Arrived> Arrive(Entry key, string name, CancellationToken stop, string account = "")
        {
            string id = Write(key, name, account);
            desk.NoteUse(key, place, name);
            desk.Mark(id, key.Id);
            // A lock can come while the terminal opens. The person has arrived all the same.
            var there = desk.Now.Places.FirstOrDefault(own => own.Id == id) ?? throw new LockedProblem();
            if (!isGit) await desk.OpenTerminal(desk.Here.HiddenIn("").Contains(id) ? ServerName.Hidden(id) : name, stop).ConfigureAwait(false);
            return new(there);
        }

        private string Write(Entry? key, string name, string account = "")
        {
            var open = desk.Open();
            var at = DateTimeOffset.UtcNow;
            var before = place is null ? null : Find(open, place.Id);
            // A key that the person trusts anew takes the place of all from before. A server that never answered has shown none, and the first connection asks as always.
            ImmutableArray<HostKey> hosts = trusted is null ? before?.Current.Server!.HostKeys ?? [] : before?.Current.Server!.HostKeys is { IsEmpty: false } own && own.Any(host => host.Public == trusted.Base64) ? own
                : GitSites.Find(address) is { } site ? Trusted(site, at) : [new(trusted.Base64, at)];
            var server = (before?.Current.Server ?? new ServerEntry { Name = name, Address = address, Port = port, Login = user, Added = at, Git = isGit ? new() : null, IsForAddress = isGit, Through = Way().Through is null ? null : ThroughOf(open) })
                with { Name = name, Key = key?.Id, HostKeys = hosts };
            if (account.Length > 0) server = server with { Git = server.Git! with { Account = account } };
            HostRules.Check(server);
            string id = before?.Id ?? "";
            if (before is null) open.Change(draft => id = draft.Add(server));
            else if (before.Current.Server != server) open.Change(draft => draft.Change(before, server));
            place = Find(open, id);
            return id;
        }

        private string? ThroughOf(Vault open)
        {
            var first = TypedServer.Read(typed!.Through);
            return open.Entries.FirstOrDefault(entry => entry.Current.Server is { IsGit: false } own && (string.Equals(own.Name, typed.Through, StringComparison.OrdinalIgnoreCase)
                || first is not null && string.Equals(own.Address, first.Address, StringComparison.OrdinalIgnoreCase) && (first.Login.Length == 0 || first.Login == own.Login)))?.Id;
        }

        /// <summary>A server that says nothing is a step of its own, because the person can try again there.</summary>
        private Task<VisitStep> Step(Func<Task<VisitStep>> work) => OnTheWay(async () =>
        {
            try { return await work().ConfigureAwait(false); }
            catch (Problem problem) when (problem.Reason == Reason.NoAnswer) { return new NoAnswer(problem.Detail, T("No answer."), Said(problem)); }
            catch (Problem problem) when (problem.Reason == Reason.ClosedAtOnce) { return new ClosedAtOnce(problem.Detail, Said(problem)); }
        });

        private static string Said(Problem problem) => problem.InnerException?.Message ?? problem.Message;

        public void Dispose()
        {
            login?.Dispose();
            waiting?.Password.Dispose();
            foreach (var phrase in phrases.Values) phrase.Dispose();
        }
    }

    /// <summary>Behind the login "git" waits no terminal, only repositories. That holds also when somebody types only "git@code.example".</summary>
    private static bool IsGitPlace(TypedServer typed) => typed.IsGit || typed.Login == "git";

    /// <summary>A terminal in which ssh goes to a server of the list.</summary>
    /// <param name="name">What ssh knows it by.</param>
    private async Task OpenTerminal(string name, CancellationToken stop)
    {
        // The server is new in the list, and what ssh reads follows a moment later. The terminal asks right away. A Linux that is still busy has nothing to do with it.
        await Written.WaitAsync(stop).ConfigureAwait(false);
        if (State.Windows && settingsTrouble is null)
        {
            pc.Terminal([name]);
            return;
        }
        // The keys don't work in the terminals of this PC. This one gets the way by name, and the person's own configuration stays untouched.
        await Do(() =>
        {
            // Locked meanwhile, it would get an empty list.
            var (_, open, entries) = Held();
            if (open is null || entries is null) throw new LockedProblem();
            Keep(state => state with { IsWritten = true });
            isLent = true;
            door ??= pc.Open(agent, Setup.LinkCopy);
            Setup.Update(entries, HereOf(open).Folders.Select(folder => folder.Site), HereOf(open).HiddenIn(""));
        }).ConfigureAwait(false);
        pc.Terminal(["-F", Setup.Servers, name]);
    }
}
