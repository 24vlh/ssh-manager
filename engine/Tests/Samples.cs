using System.Security.Cryptography;
using System.Text;

namespace SshManager.Tests;

/// <summary>Throwaway data. Every test gets a folder of its own in the temporary folder and takes it away again.</summary>
public abstract class Samples : IDisposable
{
    protected static readonly PasswordCost Cheap = PasswordCost.Least;
    protected const string Words = "copper lantern orbit";

    protected string Folder { get; } = Directory.CreateTempSubdirectory("sshm-test-").FullName;
    protected string File(string name) => Path.Combine(Folder, name);
    protected string VaultPath => File("Personal keys.sshvault");

    protected static Secret Password(string text = Words) => Secret.FromText(text);
    protected static byte[] Some(int size) => RandomNumberGenerator.GetBytes(size);

    /// <summary>A recovery code that the person has on paper.</summary>
    protected static char[] CodeOf(Vault vault, Secret password)
    {
        using var code = vault.PrepareRecoveryCode(password);
        char[] letters = code.Letters.ToArray();
        vault.Keep(code);
        return letters;
    }

    protected static Vault Create(string path, string password = Words)
    {
        using var secret = Password(password);
        return Vault.Create(path, secret, Cheap);
    }

    protected static Vault Open(string path, string password = Words)
    {
        using var secret = Password(password);
        return Vault.Open(path, secret);
    }

    /// <summary>The same vault as another program or PC sees it, without waiting a second for the password.</summary>
    protected static Vault Again(Vault vault, string? path = null) => Vault.Open(path ?? vault.Path, vault.Inside.Key);

    protected static string AddKey(Vault vault, string name, byte[]? file = null, string passphrase = "")
    {
        string id = "";
        vault.Change(draft => id = draft.Add(new KeyEntry
        {
            Name = name, Public = "AAAA" + name, Added = DateTimeOffset.UtcNow,
            PrivateFile = Stored(draft, "id_" + name, file ?? Encoding.UTF8.GetBytes("private file of " + name)),
            Passphrase = passphrase.Length > 0 ? draft.Store(Encoding.UTF8.GetBytes(passphrase)) : null
        }));
        return id;
    }

    protected static StoredFile Stored(Draft draft, string name, byte[] bytes) => new(name, draft.Store(bytes), bytes.Length);
    protected static string[] Names(Vault vault) => [.. vault.Entries.Select(entry => entry.Current.Key?.Name ?? entry.Current.Server!.Name).Order()];
    protected static byte[] FileOf(Vault vault, string id)
    {
        using var secret = vault.Read(vault.Find(id)!.Current.Key!.PrivateFile!.Blob);
        return secret.Bytes.ToArray();
    }

    /// <summary>
    /// sshm as a program of its own. SSHM_PROGRAM names the delivered one. In Windows a program is an EXE, and the guarded one begins itself once more, so nobody starts it through dotnet there.
    /// </summary>
    protected static System.Diagnostics.ProcessStartInfo Sshm(params string[] words)
    {
        string own = Environment.ProcessPath!, folder = AppContext.BaseDirectory;
        if (Environment.GetEnvironmentVariable("SSHM_PROGRAM") is { Length: > 0 } delivered) return new(delivered, words);
        if (OperatingSystem.IsWindows()) return new(Path.Combine(folder, "sshm.exe"), words);
        return Path.GetFileNameWithoutExtension(own) == "dotnet" ? new(own, [Path.Combine(folder, "sshm.dll"), .. words]) : new(Path.Combine(folder, "sshm"), words);
    }

    protected static Reason Fails(Action action) => Assert.Throws<Problem>(action).Reason;

    /// <summary>What a test started ends here, before its folder goes.</summary>
    protected virtual void End() { }

    public void Dispose()
    {
        End();
        Directory.Delete(Folder, true);
        GC.SuppressFinalize(this);
    }
}
