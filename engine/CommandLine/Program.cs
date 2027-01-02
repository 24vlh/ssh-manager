using System.Text;

namespace SshManager.CommandLine;

/// <summary>The command line. It only calls the engine and says what came back.</summary>
internal static class Program
{
    private static async Task<int> Main(string[] arguments)
    {
        try { if (ProcessGuard.Enter(arguments) is { } ended) return ended; }
        catch (Problem problem) { Console.Error.WriteLine(Words.Of(problem)); return 1; }
        Console.OutputEncoding = new UTF8Encoding(false);
        try
        {
            switch (arguments)
            {
                case ["create", var path]: Create(path); break;
                case ["list", var path]: With(path, List); break;
                case ["add", var path, _, ..]: With(path, vault => Add(vault, arguments[2..])); break;
                case ["config", var path]: With(path, vault => Config(vault, SshFolder)); break;
                case ["config", var path, var folder]: With(path, vault => Config(vault, folder)); break;
                case ["new", var path, var name]: With(path, vault => New(vault, name, "ed25519")); break;
                case ["new", var path, var name, "ed25519" or "rsa" or "ecdsa"]: With(path, vault => New(vault, name, arguments[3])); break;
                case ["server", var path, var name, var address, var key]: With(path, vault => Server(vault, name, address, key)); break;
                case ["passphrase", var path, var name]: With(path, vault => Passphrase(vault, name)); break;
                case ["set", var path, var name, "ask", "always" or "elsewhere"]: With(path, vault => Ask(vault, name, arguments[4] == "always")); break;
                case ["set", var path, var name, "forward", "yes" or "no"]: With(path, vault => Forward(vault, name, arguments[4] == "yes")); break;
                case ["get", var path, var name, var folder]: With(path, vault => Get(vault, name, folder)); break;
                case ["get", var path, var name, var folder, "putty"]: With(path, vault => GetPutty(vault, name, folder)); break;
                case ["remove", var path, var name]: With(path, vault => { var entry = Find(vault.Entries, name); vault.Change(draft => draft.Remove(entry)); Console.WriteLine($"Removed {name}. A backup still has it."); }); break;
                case ["check", var path]: return With(path, Check);
                case ["backup", var path, var folder]: With(path, vault => { var made = Backups.Make(vault, folder); Console.WriteLine($"{made.Path}\nRead back from the drive and opened. Backups in this folder: {Backups.List(vault, folder).Count}."); }); break;
                case ["compare", var path, var other, ..]: With(path, vault => Compare(vault, other, arguments[3..])); break;
                case ["password", var path]: Password(path); break;
                case ["code", var path]: return Code(path);
                case ["recover", var path]: return Recover(path);
                case ["serve", var path]: return await Serving.Run(Open(path), null, SshFolder).ConfigureAwait(false);
                case ["serve", var path, "--git", var key]: return await Serving.Run(Open(path), key, SshFolder).ConfigureAwait(false);
                case ["version" or "--version"]: Console.WriteLine(Words.Version); break;
                case []: case ["help" or "--help" or "-h" or "/?"]: Console.WriteLine(Words.Usage); break;
                default: Console.Error.WriteLine(Words.Usage); return 2;
            }
            return 0;
        }
        catch (Problem problem) { Console.Error.WriteLine(Words.Of(problem)); return 1; }
    }

    /// <summary>The folder of the account. A test names another one, so that it never touches the real one.</summary>
    private static string SshFolder => Environment.GetEnvironmentVariable("SSHM_SSH_FOLDER") is { Length: > 0 } folder ? folder : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh");

    private static Vault Open(string path)
    {
        if (!File.Exists(path)) throw new Problem(Reason.Missing, Path.GetFileName(path));
        using var password = Keyboard.Secret("Password");
        var vault = Vault.Open(path, password);
        if (vault.From == OpenedFrom.Unfinished) Console.Error.WriteLine("The last save was interrupted. Its content is here, and the next change writes it down.");
        if (vault.From == OpenedFrom.Previous) Console.Error.WriteLine("The vault is gone or damaged. This is the copy from before the last save.");
        return vault;
    }

    private static void With(string path, Action<Vault> work) => With(path, vault => { work(vault); return 0; });

    private static int With(string path, Func<Vault, int> work)
    {
        using var vault = Open(path);
        return work(vault);
    }

    // A key and its server often have the same name. A command that is about one kind only looks there.
    internal static Entry FindKey(Vault vault, string name) => Find(vault.Entries.Where(entry => entry.Current.Key is not null), name);
    private static Entry FindServer(Vault vault, string name) => Find(vault.Entries.Where(entry => entry.Current.Server is not null), name);

    private static Entry Find(IEnumerable<Entry> among, string name)
    {
        var found = among.Where(entry => entry.Id == name || string.Equals(NameOf(entry), name, StringComparison.OrdinalIgnoreCase)).ToArray();
        return found.Length switch { 1 => found[0], 0 => throw new Problem(Reason.Missing, name), _ => throw new Problem(Reason.SeveralFound, name) };
    }

    private static string NameOf(Entry entry) => entry.Current.Key?.Name ?? entry.Current.Server?.Name ?? "";

    private static void Create(string path)
    {
        if (File.Exists(path)) throw new Problem(Reason.AlreadyThere, Path.GetFileName(path));
        using var password = Keyboard.NewPassword();
        using var vault = Vault.Create(path, password);
        Console.WriteLine($"{vault.Path}\nWithout the password nobody can open it, not even this app. \"sshm code\" makes a recovery code for paper.");
    }

    private static void List(Vault vault)
    {
        foreach (var entry in vault.Entries.Where(entry => entry.Current.Key is not null).OrderBy(NameOf, StringComparer.CurrentCultureIgnoreCase))
        {
            var key = entry.Current.Key!;
            string kind = PublicKey.TryReadBase64(key.Public, out var known) ? $"{known.Type}{(known.Type == "ssh-rsa" ? " " + known.Bits : "")}  {known.Fingerprint}" : "public key not known yet";
            Console.WriteLine($"key     {entry.Id}  {key.Name}  {kind}  {Protection(vault, key)}{(entry.Choices.Length > 0 ? "  changed on two PCs" : "")}");
        }
        foreach (var entry in vault.Entries.Where(entry => entry.Current.Server is not null).OrderBy(NameOf, StringComparer.CurrentCultureIgnoreCase))
        {
            var server = entry.Current.Server!;
            Console.WriteLine($"server  {entry.Id}  {server.Name}  {server.Login}@{server.Address}:{server.Port}  {(server.Key is { } key && vault.Find(key) is { } own ? NameOf(own) : "no key")}{(server.HostKeys.IsEmpty ? "  not met yet" : "")}{(entry.Choices.Length > 0 ? "  changed on two PCs" : "")}");
        }
    }

    private static void Add(Vault vault, string[] paths)
    {
        using var found = KeyImport.Look(paths, vault);
        foreach (var file in found.LeftOut) Console.Error.WriteLine($"{file.Path}: {Words.Of(new Problem(file.Reason))}");
        var fresh = found.Keys.Where(key => !key.IsInVault).ToArray();
        foreach (var key in found.Keys.Except(fresh)) Console.WriteLine($"{key.Path}: already in the vault");
        foreach (var key in fresh.Where(key => key.NeedsPassphrase))
        {
            // Without the passphrase the file is kept all the same. Then ssh has to ask for it.
            using var typed = Keyboard.Secret($"Passphrase of {Path.GetFileName(key.Path)}, or nothing");
            if (typed.Length > 0 && !key.Unlock(typed)) Console.Error.WriteLine($"{key.Path}: {Words.Of(new Problem(Reason.WrongPassphrase))} The file is kept without it.");
        }
        if (fresh.Length == 0) { Console.WriteLine("No new keys."); return; }
        vault.Change(draft => { 
            // Another file of a key that is there already belongs to that key.
            foreach (var key in fresh)
                if (draft.Entries.Whole(key.Public) is { } own) key.AddFileTo(draft, own.Id);
                else key.AddTo(draft, Path.GetFileNameWithoutExtension(key.Path), draft.Entries.Half(key.Public));
        });
        foreach (var key in fresh) Console.WriteLine($"{key.Path}: added");
    }

    private static void Config(Vault vault, string folder)
    {
        var servers = SshConfigReader.Read(folder, Environment.UserName);
        using var keys = KeyImport.Look(servers.SelectMany(server => server.KeyFiles).Distinct().Where(File.Exists), vault);
        string? KeyOf(FoundServer server) => server.KeyFiles.Select(file => keys.Keys.FirstOrDefault(key => key.Path == file)?.Public?.Base64).OfType<string>()
            .Select(shown => vault.Entries.FirstOrDefault(entry => entry.Current.Key?.Public == shown)?.Id).FirstOrDefault(id => id is not null);
        int added = 0;
        vault.Change(draft =>
        {
            added = 0;
            var places = new Dictionary<string, string>();
            foreach (var server in servers.OrderBy(server => server.Through.Length > 0))
            {
                if (draft.Entries.FirstOrDefault(entry => entry.Current.Server?.Name == server.Name) is { } own) { places[server.Name] = own.Id; continue; }
                places[server.Name] = draft.Add(new ServerEntry
                {
                    Name = server.Name, Address = server.Address, Port = server.Port, Login = server.Login, Key = KeyOf(server), Added = DateTimeOffset.UtcNow,
                    Through = places.GetValueOrDefault(server.Through), HostKeys = [.. server.HostKeys.Select(key => new HostKey(key.Base64, DateTimeOffset.UtcNow))]
                });
                added++;
            }
        });
        foreach (var server in servers.Where(server => server.LeftOut.Count > 0)) Console.Error.WriteLine($"{server.Name}: {string.Join(", ", server.LeftOut)} is not taken over, because it can start programs.");
        Console.WriteLine($"Servers added: {added}.");
    }

    private static void New(Vault vault, string name, string type)
    {
        using var key = type switch { "rsa" => PrivateKey.NewRsa(), "ecdsa" => PrivateKey.NewEcdsa(), _ => PrivateKey.NewEd25519() };
        using var passphrase = Keyboard.NewPassphrase(name);
        bool has = passphrase.Length > 0;
        using var file = KeyFile.Write(key, name, has ? passphrase : null);
        byte[] shown = Encoding.UTF8.GetBytes(key.Public.Line(name) + "\n");
        string of = "id_" + type + "_" + string.Concat(name.Select(letter => char.IsAsciiLetterOrDigit(letter) ? char.ToLowerInvariant(letter) : '_'));
        vault.Change(draft => draft.Add(new KeyEntry
        {
            Name = name, Public = key.Public.Base64, Comment = name, Added = DateTimeOffset.UtcNow,
            PrivateFile = new(of, draft.Store(file.Bytes), file.Length), PublicFile = new(of + ".pub", draft.Store(shown), shown.Length), Passphrase = has ? draft.Store(passphrase.Bytes) : null
        }));
        Console.WriteLine(key.Public.Line(name));
        Console.Error.WriteLine(has
            ? $"Your passphrase is on the key file. The vault keeps it too, so ssh and Git work without asking for it. \"sshm passphrase\" shows it."
            : "The key file has no passphrase. The vault protects it. A copy outside the vault works for everybody who gets it.");
    }

    private static void Passphrase(Vault vault, string name)
    {
        var key = FindKey(vault, name).Current.Key!;
        if (key.Passphrase is not { } kept) { Console.Error.WriteLine($"{key.Name}: {Protection(vault, key)}"); return; }
        using var passphrase = vault.Read(kept);
        char[] letters = Encoding.UTF8.GetChars(passphrase.Bytes.ToArray());
        Console.Out.WriteLine(letters);
        Array.Clear(letters);
    }

    /// <summary>What protects the key file itself, so that no passphrase is there without the person knowing it.</summary>
    private static string Protection(Vault vault, KeyEntry key)
    {
        if (key.Passphrase is not null) return "passphrase kept in the vault";
        if (key.PrivateFile is not { } own) return "public file only";
        using var file = vault.Read(own.Blob);
        return KeyFile.Read(file.Bytes) switch { null => "kind of file not known", { IsEncrypted: true } => "passphrase not in the vault", _ => "no passphrase" };
    }

    private static void Ask(Vault vault, string name, bool always)
    {
        var entry = FindKey(vault, name);
        var key = entry.Current.Key!;
        vault.Change(draft => draft.Change(entry, key with { Ask = always ? AskWhen.EveryTime : AskWhen.ElsewhereOnly }));
        Console.WriteLine(always ? $"{key.Name} asks before every use." : $"{key.Name} works at its own servers without a question. Everywhere else it asks.");
    }

    private static void Forward(Vault vault, string name, bool may)
    {
        var entry = FindServer(vault, name);
        var server = entry.Current.Server!;
        vault.Change(draft => draft.Change(entry, server with { MayForward = may }));
        Console.WriteLine(may ? $"Programs on {server.Name} may ask for your keys. You are asked every time." : $"Programs on {server.Name} can't use your keys.");
    }

    private static void GetPutty(Vault vault, string name, string folder)
    {
        var key = FindKey(vault, name).Current.Key!;
        try { Console.WriteLine(KeyExport.WritePutty(vault, key, folder)); }
        catch (Problem problem) when (problem.Reason == Reason.KeyNeedsPassphrase)
        {
            using var passphrase = Keyboard.Secret("Passphrase of " + key.Name);
            Console.WriteLine(KeyExport.WritePutty(vault, key, folder, passphrase));
        }
        Console.Error.WriteLine($"{key.Name}: a new file for PuTTY. {Protection(vault, key)}");
    }

    private static void Get(Vault vault, string name, string folder)
    {
        var key = FindKey(vault, name).Current.Key!;
        foreach (string file in KeyExport.Write(vault, key, folder)) Console.WriteLine(file);
        Console.Error.WriteLine($"{key.Name}: {Protection(vault, key)}");
    }

    private static void Server(Vault vault, string name, string address, string key)
    {
        var typed = TypedServer.Read(address) ?? throw new Problem(Reason.NameNotAllowed, address);
        if (!typed.NotUsed.IsEmpty) Console.Error.WriteLine("Not used: " + string.Join("  ", typed.NotUsed));
        var server = new ServerEntry
        {
            Name = name, Address = typed.Address, Port = typed.Port, Login = typed.Login, Key = FindKey(vault, key).Id, Added = DateTimeOffset.UtcNow,
            Git = typed.IsGit ? new() : null, HostKeys = [.. (GitSites.Find(typed.Address)?.HostKeys ?? []).Select(known => new HostKey(known, DateTimeOffset.UtcNow))]
        };
        HostRules.Check(server);
        vault.Change(draft => draft.Add(server));
        Console.WriteLine(server.HostKeys.IsEmpty ? $"Added {name}. ssh uses it once its server key is known." : $"Added {name}. The app knows its server key.");
    }

    private static int Check(Vault vault)
    {
        var all = KeyProof.Of(vault);
        foreach (var key in all)
        {
            Console.WriteLine($"{key.Name}: {key.Proof switch
            {
                Proof.Good => "good",
                Proof.PublicOnly => "public file only",
                Proof.NeedsPassphrase => "whole, its passphrase is not in the vault",
                Proof.NotUsable => "kept, can't be used by the app",
                _ => Words.Of(key.Why!)
            }}");
        }
        int bad = all.Count(key => key.Proof == Proof.Broken);
        Console.WriteLine(bad == 0 ? "Everything in the vault is whole." : $"Keys that are not good: {bad}.");
        return bad == 0 ? 0 : 1;
    }

    private static void Compare(Vault vault, string other, string[] take)
    {
        if (!File.Exists(other)) throw new Problem(Reason.Missing, Path.GetFileName(other));
        using var password = Keyboard.Secret("Password of the other one");
        using var there = Vault.Open(other, password);
        var compared = new Comparison(vault, there);
        if (take.Length > 0)
        {
            var wanted = compared.Lines.Where(line => line.There is not null && take.Contains(line.Name, StringComparer.OrdinalIgnoreCase)).ToArray();
            if (wanted.Length == 0) throw new Problem(Reason.Missing, string.Join(", ", take));
            compared.Take(wanted);
            foreach (var line in wanted) Console.WriteLine($"{line.Name}: taken over");
            return;
        }
        foreach (var line in compared.Lines)
            Console.WriteLine($"{line.Kind switch { Difference.OnlyThere => line.WasRemovedHere ? "only there, removed here" : "only there", Difference.OnlyHere => "only here", _ => "different" }}: {line.Name}");
        if (compared.Lines.Count == 0) Console.WriteLine("Both are the same.");
    }

    private static void Password(string path)
    {
        using var now = Keyboard.Secret("Password of now");
        using var vault = Vault.Open(path, now);
        using var next = Keyboard.NewPassword();
        bool had = vault.Recovery is not null;
        vault.ChangePassword(now, next, withCode: false);
        Console.WriteLine("Changed. Backups from before today still open with the old password." + (had ? " The recovery code is dead. \"sshm code\" makes a new one." : ""));
    }

    private static int Code(string path)
    {
        using var password = Keyboard.Secret("Password");
        using var vault = Vault.Open(path, password);
        using var code = vault.PrepareRecoveryCode(password);
        return Paper(vault, code);
    }

    private static int Recover(string path)
    {
        using var typed = Keyboard.Secret("Recovery code");
        char[] letters = Encoding.UTF8.GetChars(typed.Bytes.ToArray());
        try
        {
            using var vault = Vault.OpenWithRecoveryCode(path, letters);
            using var next = Keyboard.NewPassword();
            using var code = vault.ChangePassword(null, next, withCode: true)!;
            Console.WriteLine("The new password works. Now the next recovery code, because the old one is used up.");
            return Paper(vault, code);
        }
        finally { Array.Clear(letters); }
    }

    /// <summary>The code counts only after a group was read back from the paper. Until then nothing in the vault has changed.</summary>
    private static int Paper(Vault vault, NewRecoveryCode code)
    {
        Console.Write("Write this on paper. It is shown once and opens the vault without the password.\n\n");
        Console.Out.WriteLine(code.Letters);
        Console.WriteLine($"\nNumber {code.Number}, {code.At.LocalDateTime:yyyy-MM-dd}, {vault.Name}");
        for (int time = 0; time < 3; time++)
        {
            using var typed = Keyboard.Secret("Third group, read from your paper");
            if (RecoveryCode.IsGroup(code.Letters, 3, Encoding.UTF8.GetString(typed.Bytes)))
            {
                vault.Keep(code);
                Console.WriteLine($"Recovery code number {code.Number} opens the vault from now on.");
                return 0;
            }
            if (typed.Length == 0) break;
            Console.Error.WriteLine("This is another group. Look at the paper again.");
        }
        Console.Error.WriteLine("This code opens nothing. " + (vault.Recovery is { } old ? $"Recovery code number {old.Number} stays good." : "The vault has no recovery code. \"sshm code\" makes one."));
        return 1;
    }
}
