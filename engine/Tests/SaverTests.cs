using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using IO = System.IO.File;

namespace SshManager.Tests;

/// <summary>
/// A second program saves without pause and is ended at random moments, or the whole computer is switched off. Whatever was reported as saved has to be there.
/// </summary>
public class SaverTests : Samples
{
    private const int Ring = 12;
    private static readonly byte[] Known = SHA256.HashData("throwaway key of this test"u8);

    private static byte[] FileOf(int number)
    {
        byte[] bytes = new byte[200 + number * 37 % 3000];
        new Random(number).NextBytes(bytes);
        return bytes;
    }

    private static string Progress(string path) => path + ".progress";

    private static void Prepare(string path)
    {
        using var key = new VaultKey(Known);
        byte[] id = Some(16);
        IO.WriteAllBytes(path, VaultFormat.Write(key, new(id, [], new VaultData().Saved(DateTimeOffset.UtcNow), System.Collections.Immutable.ImmutableDictionary<string, byte[]>.Empty)));
        IO.WriteAllText(Progress(path), "0");
    }

    private static int Check(string path)
    {
        int reported = int.Parse(IO.ReadAllText(Progress(path)), CultureInfo.InvariantCulture);
        using var key = new VaultKey(Known);
        using var vault = Vault.Open(path, key);
        int[] numbers = [.. vault.Entries.Select(entry => int.Parse(entry.Current.Key!.Name, CultureInfo.InvariantCulture)).Order()];
        int last = numbers.LastOrDefault();
        Assert.True(last >= reported, $"{reported} was reported as saved, the vault has {last}");
        Assert.Equal(Enumerable.Range(Math.Max(1, last - Ring + 1), Math.Min(last, Ring)), numbers);
        foreach (var entry in vault.Entries) Assert.Equal(FileOf(int.Parse(entry.Current.Key!.Name, CultureInfo.InvariantCulture)), FileOf(vault, entry.Id));
        return last;
    }

    /// <summary>The second program. SSHM_SAVER names the vaults, one for each drive.</summary>
    [Fact]
    public async Task Save_without_pause()
    {
        if (Environment.GetEnvironmentVariable("SSHM_SAVER") is not { Length: > 0 } paths) return;
        await Task.WhenAll(paths.Split('|').Select(path => Task.Run(() =>
        {
            using var key = new VaultKey(Known);
            using var vault = Vault.Open(path, key);
            int number = vault.Entries.Select(entry => int.Parse(entry.Current.Key!.Name, CultureInfo.InvariantCulture)).DefaultIfEmpty(0).Max();
            using var progress = new FileStream(Progress(path), FileMode.Open, FileAccess.Write, FileShare.ReadWrite, 1, FileOptions.WriteThrough);
            while (true)
            {
                number++;
                vault.Change(draft =>
                {
                    byte[] file = FileOf(number);
                    draft.Add(new KeyEntry { Name = number.ToString(CultureInfo.InvariantCulture), PrivateFile = Stored(draft, "f", file) });
                    foreach (var entry in draft.Entries.Where(entry => int.Parse(entry.Current.Key!.Name, CultureInfo.InvariantCulture) <= number - Ring).ToArray()) draft.Remove(entry);
                });
                progress.Position = 0;
                progress.Write(System.Text.Encoding.ASCII.GetBytes(number.ToString("D8", CultureInfo.InvariantCulture)));
                progress.Flush(true);
            }
        })));
    }

    /// <summary>After the computer was switched off. SSHM_CHECK names the vaults.</summary>
    [Fact]
    public void After_a_power_cut_everything_reported_as_saved_is_there()
    {
        if (Environment.GetEnvironmentVariable("SSHM_CHECK") is not { Length: > 0 } paths) return;
        foreach (string path in paths.Split('|'))
        {
            Assert.True(Check(path) > 0);
            using var key = new VaultKey(Known);
            using var vault = Vault.Open(path, key);
            Console.WriteLine($"{path}: {vault.Entries.Count()} files, opened from {vault.From}, last save {vault.Data.LastSave.Number}");
            // It can go on. The next power cut finds only what the second program saved.
            string id = AddKey(vault, "after the cut");
            vault.Change(draft => draft.Remove(draft.Entries.First(entry => entry.Id == id)));
        }
    }

    /// <summary>For the script of the test computer: vaults for the program that saves.</summary>
    [Fact]
    public void Prepare_vaults()
    {
        if (Environment.GetEnvironmentVariable("SSHM_PREPARE") is { Length: > 0 } paths) foreach (string path in paths.Split('|')) Prepare(path);
    }

    [Fact]
    public void A_program_ended_at_any_moment_loses_nothing_that_was_saved()
    {
        int rounds = int.TryParse(Environment.GetEnvironmentVariable("SSHM_KILLS"), out int wanted) ? wanted : 12;
        var random = new Random(7);
        foreach (string drive in Drives())
        {
            string path = Path.Combine(drive, "saver.sshvault");
            Prepare(path);
            int before = 0;
            for (int round = 0; round < rounds; round++)
            {
                using var program = Child(path);
                var limit = Stopwatch.StartNew();
                // The moments count from the first save of this program.
                while (Read(path) == before && limit.Elapsed < TimeSpan.FromSeconds(20)) Thread.Sleep(1);
                Assert.NotEqual(before, Read(path));
                Thread.Sleep(random.Next(0, 60));
                program.Kill(true);
                program.WaitForExit();
                before = Check(path);
                IO.WriteAllText(Progress(path), before.ToString("D8", CultureInfo.InvariantCulture));
            }
            Assert.True(before >= rounds);
        }
    }

    private static int Read(string path)
    {
        using var file = new StreamReader(new FileStream(Progress(path), FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
        return int.TryParse(file.ReadToEnd(), out int number) ? number : 0;
    }

    /// <summary>The temporary folder, and the drives that SSHM_DRIVES names, for example a USB stick with FAT32.</summary>
    private IEnumerable<string> Drives() => [Folder, .. (Environment.GetEnvironmentVariable("SSHM_DRIVES") ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries).Select(drive => Directory.CreateDirectory(Path.Combine(drive, "sshm-" + Path.GetFileName(Folder))).FullName)];

    private static Process Child(string path)
    {
        string own = Environment.ProcessPath!;
        bool hosted = Path.GetFileNameWithoutExtension(own).Equals("dotnet", StringComparison.OrdinalIgnoreCase);
        var start = new ProcessStartInfo(own, [.. hosted ? [typeof(SaverTests).Assembly.Location] : Array.Empty<string>(), "-noLogo", "-method", $"{typeof(SaverTests).FullName}.{nameof(Save_without_pause)}"]) { RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        start.Environment["SSHM_SAVER"] = path;
        var child = Process.Start(start)!;
        child.BeginOutputReadLine();
        child.BeginErrorReadLine();
        return child;
    }

    [Fact]
    public void Every_drive_keeps_a_vault_and_its_backups()
    {
        foreach (string drive in Drives())
        {
            string path = Path.Combine(drive, "Personal keys.sshvault"), backups = Directory.CreateDirectory(Path.Combine(drive, "Backups")).FullName;
            byte[] file = Some(4096);
            using var vault = Create(path);
            string id = AddKey(vault, "a", file);
            AddKey(vault, "b");
            Assert.True(IO.Exists(path + VaultDisk.Previous));
            Assert.False(IO.Exists(path + VaultDisk.New));
            using var backup = Open(Backups.Make(vault, backups).Path);
            Assert.Equal(file, FileOf(backup, id));
            using var old = Password();
            using var next = Password("another long sentence");
            vault.ChangePassword(old, next, false, Cheap);
            using var again = Open(path, "another long sentence");
            Assert.Equal(["a", "b"], Names(again));
            string files = Directory.CreateDirectory(Path.Combine(drive, "Files")).FullName;
            KeyExport.Write(again, again.Find(id)!.Current.Key!, files, withPublic: false);
            Assert.Equal(file, IO.ReadAllBytes(Path.Combine(files, "id_a")));
        }
    }
}
