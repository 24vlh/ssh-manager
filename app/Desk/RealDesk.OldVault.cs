namespace SshManager.Window;

/// <summary>A vault of version 4: read it, and make a new one from it.</summary>
public sealed partial class RealDesk
{
    /// <summary>What was read, with the password that opened it, for as long as the person looks at it.</summary>
    private sealed record ReadOld(OldVault Vault, Secret Password) : IDisposable
    {
        public void Dispose() { Vault.Dispose(); Password.Dispose(); }
    }

    private ReadOld? old;

    public bool IsOldVault(string path) => OldVault.IsOne(path);

    public void DropOldVault() => Drop(ref old);

    public Task<OldVaultNow?> ReadOldVault(string path, Secret password) => Do<OldVaultNow?>(() =>
    {
        OldVault read;
        try { read = OldVault.Open(path, password); }
        catch (Problem problem) when (problem.Reason == Reason.WrongPassword) { return null; }
        Interlocked.Exchange(ref old, new(read, new Secret(password.Bytes)))?.Dispose();
        var keys = read.Keys.Keys;
        // Two files of one key come to one key, and so does a public half whose key is there.
        int own = keys.Where(key => key.Public is not null).DistinctBy(key => key.Public!.Base64).Count() + keys.Count(key => key.Public is null);
        int halves = read.Keys.Halves.Where(half => keys.All(key => !half.Public.Equals(key.Public))).DistinctBy(half => half.Public.Base64).Count();
        char[] letters = Letters(password);
        try
        {
            return new(own + halves, read.Servers.Count, keys.Any(key => key.Key.IsEncrypted), read.Fingerprints, PasswordRules.Refuses(letters) is null,
                [.. read.Keys.LeftOut.Select(one => (one.Path, Sentences.Of(new Problem(one.Reason, one.Path)).Message))])
            {
                NoServerFile = read.HasNoServerFile ? Path.GetFileName(OldVault.ServerFile(path)) : "", UnreadServerFile = read.ServersAreUnreadable ? Path.GetFileName(OldVault.ServerFile(path)) : ""
            };
        }
        finally { Array.Clear(letters); }
    });

    public Task<NewCode?> MakeFromOld(string path, Secret? password) => Do<NewCode?>(() =>
    {
        if (old is not { } from) throw new DeskProblem(T("The old vault isn't open any more. Choose it again."));
        var own = password ?? from.Password;
        Check(own);
        path = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var made = Vault.Create(path, own);
        NewRecoveryCode code;
        try
        {
            var all = from.Vault.Keys;
            made.Change(draft => BringIn(draft, [.. all.Keys.Select(key => (NameFor(key.Path, key.Comment), key))], [.. all.Halves.Select(half => (NameFor(half.Path, half.Comment), half))], from.Vault.Servers, all.Keys, DateTimeOffset.UtcNow));
            code = made.PrepareRecoveryCode(own);
        }
        catch
        {
            // Half of it would look like all of it. This file is a minute old and ours.
            made.Dispose();
            File.Delete(path);
            throw;
        }
        Drop(ref old);
        try { Enter(made); }
        catch { code.Dispose(); throw; }
        return ToNewPaper(made, code);
    });
}
