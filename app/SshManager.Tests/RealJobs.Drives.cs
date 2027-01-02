using System.Diagnostics;
using System.IO;

namespace SshManager.Window.Tests;

/// <summary>The way home from the title bar, a vault of version 4, and a drive that BitLocker locks. Somebody with the rights of an administrator does to the drive what the file “drive.wants” says.</summary>
internal sealed partial class RealJobs
{
    private static readonly string StarterFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "JSY SSH Manager");

    private void Home()
    {
        NewVault("Home");
        UseHere();
        app.Press("Keys");
        Must(!RealProgram.Says(Search), "the page of the keys is there");
        var place = RealProgram.Place;
        app.Click("SSH Manager, to the start");
        app.Reads(Search);
        app.Picture("home");
        Must(RealProgram.Place == place, "a press on the name leads to the start, and the window stays where it is");
        Lock();
        app.Click("SSH Manager, to the start");
        app.Reads("Forgot the password?");
    }

    private void OldVersion()
    {
        string old = Path.Combine(Work, "old.sshvault");
        foreach (var (sample, to) in new[] { ("second.bin", old), ("servers.bin", OldVault.ServerFile(old)) })
        {
            using var from = typeof(RealJobs).Assembly.GetManifestResourceStream(sample)!;
            using var file = File.Create(to);
            from.CopyTo(file);
        }
        byte[] before = File.ReadAllBytes(old);
        app.Start();
        app.Press("Open a vault or a backup…");
        app.Picture("choice");
        app.File(old);
        app.Reads("A vault of version 4");
        app.Type("Password of the old vault", "not the password");
        app.Press("Read the old vault");
        Thread.Sleep(3000);
        Must(!RealProgram.Says("This comes into your new vault"), "a wrong password reads nothing");
        app.Type("Password of the old vault", "gentle river on paper");
        app.Press("Read the old vault");
        app.Reads("This comes into your new vault");
        app.Picture("comes-along");
        app.Press("Make the new vault");
        app.Reads("Write down a recovery code");
        app.Press("Not now");
        LookInside();
        app.Press("Keys");
        app.Reads("id_ed25519");
        app.Picture("keys");
        app.Press("Servers and Git");
        app.Reads("studio");
        app.Picture("servers");
        Must(File.ReadAllBytes(old).SequenceEqual(before), "the old vault is as it was, byte for byte");
        RealProgram.Kill();
        app.Start();
        app.Reads("Forgot the password?");
        Unlock("gentle river on paper");
    }

    /// <summary>After the first start the app can ask where the keys should work.</summary>
    private void LookInside()
    {
        app.Reads("Only look into the vault", Search);
        if (RealProgram.Says("Only look into the vault")) app.Press("Only look into the vault");
        app.Reads(Search);
    }

    /// <summary>“lock”, “unlock”, “Q” or “Z” for another letter.</summary>
    private void Drive(string wants)
    {
        string asks = Path.Combine(folder, "drive.wants"), answer = Path.Combine(folder, "drive.is");
        if (!File.Exists(answer)) throw new InvalidOperationException("There is no drive with BitLocker here, so this job tested nothing.");
        File.Delete(answer);
        File.WriteAllText(asks, wants);
        RealProgram.Until(() => File.Exists(answer), $"The drive doesn't do “{wants}”.", TimeSpan.FromSeconds(60));
        Thread.Sleep(300);
        string said = File.ReadAllText(answer).Trim();
        Say($"drive: {wants} -> {said}");
        if (!said.StartsWith("done", StringComparison.Ordinal)) throw new InvalidOperationException("The drive says: " + said);
    }

    private static void CopyFolder(string from, string to)
    {
        foreach (string file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            string goal = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(goal)!);
            File.Copy(file, goal, true);
        }
    }

    /// <summary>The app lies on a drive that is still locked when somebody signs in, and that then has another letter.</summary>
    private void StarterWaits()
    {
        string old = place, onDrive = @"Z:\SSH Manager";
        CopyFolder(old, onDrive);
        try
        {
            place = onDrive;
            app = new RealProgram(Path.Combine(onDrive, "SSH Manager.exe"), Path.Combine(folder, "real", job), Say);
            NewVault("Home");
            app.Press("Servers and Git");
            app.Press("Use them here…");
            app.Press("Use them here");
            app.Reads("The drive may be missing at sign-in");
            Must(RealProgram.Says("Z: is protected with BitLocker"), "the app knows that BitLocker guards its drive");
            app.Picture("question");
            app.Press("Keep a starter on this PC");
            Works();
            RealProgram.Until(() => Starts()?.Contains(StarterFolder, StringComparison.OrdinalIgnoreCase) == true, "Windows doesn't start the starter.");
            RealProgram.Kill();
            End();

            Drive("lock");
            string starter = Starts()!.Trim('"');
            using var waits = Process.Start(new ProcessStartInfo(starter) { UseShellExecute = true })!;
            Thread.Sleep(5000);
            Must(!waits.HasExited && RealProgram.Running.Length == 0, "while the drive is locked the starter waits, and no message comes");
            app.Picture("waits");
            Drive("Q");
            Drive("unlock");
            RealProgram.Until(() => RealProgram.Running.Length > 0, "The drive is open, and the starter doesn't start the app.", TimeSpan.FromSeconds(30));
            string runs = RealProgram.Running[0].MainModule!.FileName;
            Must(runs.StartsWith(@"Q:\", StringComparison.OrdinalIgnoreCase), $"it is the app on the same drive under its new letter: {runs}");
            Must(waits.WaitForExit(10000), "the starter ends after that");
            place = @"Q:\SSH Manager";
            app = new RealProgram(Path.Combine(place, "SSH Manager.exe"), Path.Combine(folder, "real", job + "-2"), Say);
            app.Start();
            Unlock();
            app.Press("Settings");
            app.Picture("settings");
            app.Tick("Be ready when I sign in to Windows", false);
            RealProgram.Until(() => Starts() is null && !Directory.Exists(StarterFolder), "Switched off, and something of the starter is still on this PC.");
            app.Escape();
        }
        finally
        {
            RealProgram.Kill();
            End();
            place = old;
            if (Directory.Exists(@"Q:\")) Drive("Z");
        }
    }

    /// <summary>The app is there and the vault lies on the drive that is still locked.</summary>
    private void VaultAway()
    {
        string there = @"Z:\My keys.sshvault";
        NewVault("Home");
        RealProgram.Kill();
        File.Copy(Vault, there, true);
        File.Delete(Vault);
        Directory.Delete(Path.Combine(place, "Data"), true);
        app.Start();
        app.Press("Open a vault or a backup…");
        app.File(there);
        app.Reads("Forgot the password?");
        Unlock();
        LookInside();
        RealProgram.Kill();
        Drive("lock");
        try
        {
            app.Start();
            app.Reads("Drive Z: isn't there yet");
            app.Picture("away");
        }
        finally { Drive("unlock"); }
        app.Reads("Forgot the password?");
        app.Picture("there");
        Unlock();
        LookInside();
        app.Press("Keys");
        app.Reads("Home");
    }
}
