using System.Text;

namespace SshManager.Tests;

/// <summary>Writes a vault for another reader into the folder named by SSHM_SAMPLE. Without that it does nothing.</summary>
public class SampleVault : Samples
{
    [Fact]
    public void Write_a_vault_for_another_reader()
    {
        if (Environment.GetEnvironmentVariable("SSHM_SAMPLE") is not { Length: > 0 } folder) return;
        string path = Path.Combine(folder, "Sample.sshvault");
        const string words = "café lantern orbit";
        using var vault = Create(path, words);
        AddKey(vault, "Home server", Encoding.UTF8.GetBytes("first file\r\nwith two lines"), "the passphrase");
        AddKey(vault, "Empty", []);
        AddKey(vault, "Bytes", [.. Enumerable.Range(0, 256).Select(number => (byte)number)]);
        vault.Change(draft => { draft.Add(new ServerEntry { Name = "nas", Address = "nas.example.net", Login = "backup", MayForward = true }); draft.Remove(vault.Entries.Single(entry => entry.Current.Key?.Name == "Empty")); });
        using var password = Password(words);
        System.IO.File.WriteAllText(Path.Combine(folder, "code.txt"), new string(CodeOf(vault, password)));
        System.IO.File.WriteAllText(Path.Combine(folder, "password.txt"), "cafe\u0301 lantern orbit");
    }
}
