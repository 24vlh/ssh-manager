using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows;
using Microsoft.Win32;

namespace SshManager.Window.Tests;

/// <summary>
/// Whole jobs with the delivered program, real Git, the real ssh of Windows and real servers. Each job begins with an empty account, so one that fails keeps nothing from the others. They change the settings
/// of this account, so they run only in a test VM.
/// </summary>
/// <param name="folder">Has "SSH Manager" with the program and "git" with a Git, and gets the results.</param>
/// <param name="servers">The folder of the servers: "listed" and "authorized_keys" name who may come in, "words" has the accounts with their passwords.</param>
internal sealed partial class RealJobs(string folder, string servers)
{
    private const string Words = "copper lantern orbit", Next = "silver meadow train", Search = "Search, or paste an ssh line", Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const int Usual = 2222, Twin = 2223, KeysOnly = 2224;
    private static readonly string Person = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), SshFolder = Path.Combine(Person, ".ssh"), GitFile = Path.Combine(Person, ".gitconfig"), Documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        Ssh = Path.Combine(Environment.SystemDirectory, "OpenSSH", "ssh.exe"), Keygen = Path.Combine(Environment.SystemDirectory, "OpenSSH", "ssh-keygen.exe"), Vault = Path.Combine(Documents, "My keys.sshvault");

    private readonly Stopwatch watch = Stopwatch.StartNew();
    private readonly List<string> wrong = [];
    private RealProgram app = null!;
    private string job = "", place = Path.Combine(folder, "SSH Manager");
    private string Work => Directory.CreateDirectory(Path.Combine(folder, "work", job)).FullName;
    private string Git => Path.Combine(folder, "git", "cmd", "git.exe");
    private string Listed => Path.Combine(servers, "listed");

    /// <summary>Do these jobs, or all but the last. Every failure is written down, and the next job begins anyway.</summary>
    public int Do(params string[] names)
    {
        // It changes the settings of this account and makes a vault in its documents.
        if (Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\BIOS", "SystemProductName", null) is not "Virtual Machine")
        {
            Console.WriteLine("Only for a test VM.");
            return 2;
        }
        (string Name, Action Job)[] all =
        [
            ("first", First), ("found", Found), ("servers", Servers), ("otherkey", OtherKey), ("through", Through), ("otherpc", OtherPc), ("paper", Paper), ("files", Files), ("folders", Folders), ("settings", Settings), ("moved", Moved), ("speed", Speed), ("loose", Loose), ("agent", AgentOfWindows), ("language", Language), ("closed", Closed), ("raised", Raised),
            ("linux", Linux), ("linuxagain", LinuxAgain), ("linuxkeys", LinuxKeys), ("nosystemd", WithoutSystemd), ("opens", Opens), ("tunnel", TunnelInLinux), ("home", Home), ("old", OldVersion), ("starter", StarterWaits), ("away", VaultAway), ("idle", Idle), ("windows", WindowsLocks)
        ];
        int failed = 0;
        foreach (var (name, what) in all.Where(one => names.Contains(one.Name)))
        {
            job = name;
            wrong.Clear();
            Say("==== " + name);
            using (app = new RealProgram(Path.Combine(place, "SSH Manager.exe"), Path.Combine(folder, "real", name), Say))
            {
                try
                {
                    Empty();
                    what();
                }
                catch (Exception error)
                {
                    wrong.Add(error.Message);
                    Say("STOPPED: " + error);
                }
                if (wrong.Count > 0) try { app.Picture("wrong"); } catch (Exception error) when (error is ExternalException or IOException) { }
            }
            End();
            Say(wrong.Count == 0 ? "PASSED " + name : $"FAILED {name}: {wrong.Count}");
            foreach (string line in wrong) File.AppendAllText(Path.Combine(folder, "wrong.txt"), $"{name}: {line}\n");
            if (wrong.Count > 0) failed++;
        }
        return failed == 0 ? 0 : 1;
    }

    private void Say(string words)
    {
        string line = $"{watch.Elapsed:mm\\:ss\\.f} {words}";
        File.AppendAllText(Path.Combine(folder, "real.txt"), line + "\n");
        Console.WriteLine(line);
    }

    /// <summary>What a person would notice. The job goes on, because the rest can still say something.</summary>
    private void Must(bool right, string what)
    {
        Say((right ? "RIGHT: " : "WRONG: ") + what);
        if (!right) wrong.Add(what);
    }

    /// <summary>An account in which nobody has ever used the program, ssh or Git.</summary>
    private void Empty()
    {
        RealProgram.Kill();
        End();
        // What a run before has left here would stop this one before it comes to what it looks for.
        foreach (string gone in new[] { Path.Combine(place, "Data"), SshFolder, Work }) if (Directory.Exists(gone)) Directory.Delete(gone, true);
        foreach (string file in Directory.GetFiles(Documents, "*.sshvault*").Append(GitFile)) File.Delete(file);
        using (var run = Registry.CurrentUser.CreateSubKey(Run)) run.DeleteValue("SSH Manager", false);
        foreach (string list in new[] { "listed", "authorized_keys" }) File.WriteAllText(Path.Combine(servers, list), "");
        Directory.CreateDirectory(SshFolder);
    }

    // ---- Programs around it

    private static Process Begin(string program, string where, params string[] words)
    {
        var start = new ProcessStartInfo(program, words) { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = where };
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        var run = Process.Start(start)!;
        run.StandardInput.Close();
        return run;
    }

    /// <param name="onlyAnswer">What goes to the error stream stands in the log and not in the answer.</param>
    private (int Code, string Said) End(Process run, string what, bool onlyAnswer = false)
    {
        using (run)
        {
            Task<string> said = run.StandardOutput.ReadToEndAsync(), aside = run.StandardError.ReadToEndAsync();
            // Whoever waits this long may wait for an answer in the app, or for something that never comes. What the windows say tells them apart.
            if (!run.WaitForExit(15000))
            {
                Say($"{what} -> still waits. The windows say: {RealProgram.Text()}");
                try { app.Picture("waits"); } catch (Exception error) when (error is ExternalException or IOException) { }
            }
            if (!run.WaitForExit(45000)) { run.Kill(true); Say(what + " -> it took too long"); return (-1, "It took too long."); }
            static string InOneLine(string text) => text.Trim().ReplaceLineEndings(" / ");
            string all = InOneLine(said.Result + aside.Result);
            Say($"{what} -> {run.ExitCode} {all}");
            return (run.ExitCode, onlyAnswer ? InOneLine(said.Result) : all);
        }
    }

    private (int Code, string Said) Runs(string program, string where, params string[] words) => End(Begin(program, where, words), Path.GetFileNameWithoutExtension(program) + " " + string.Join(' ', words));
    private (int Code, string Said) InTerminal(params string[] words) => Runs(Ssh, Work, ["-o", "ConnectTimeout=10", .. words, "echo", "HERE"]);

    /// <summary>The terminals that the program opened. Each is a window of its own with an ssh in it.</summary>
    private static Process[] Terminals => [.. Process.GetProcessesByName("ssh")];

    private static void End()
    {
        foreach (var ssh in Terminals.Concat(Process.GetProcessesByName("cmd").Where(one => one.MainWindowHandle != 0)))
            try { ssh.Kill(); }
            catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }

    private void HasTerminal(string what)
    {
        bool isThere = false;
        for (int i = 0; i < 50 && !isThere; i++) { Thread.Sleep(100); isThere = Terminals.Length > 0; }
        // One that is refused ends right away.
        Thread.Sleep(2500);
        Must(isThere && Terminals.Length > 0, what);
        End();
    }

    // ---- Steps that many jobs have

    private void NewVault(string? key = null)
    {
        app.Start();
        app.Press("Create a vault");
        app.Type("Password", Words);
        app.Type("Once more", Words);
        app.Press("Create the vault");
        app.Reads("Write down a recovery code");
        app.Press("Not now");
        app.Reads("There is no key in your vault yet");
        if (key is not null) MakeKey(key);
    }

    private void MakeKey(string name)
    {
        app.Press("Keys");
        app.Press("New key");
        app.Type("Name", name);
        app.Tick("No passphrase", true);
        app.Press("Make the key");
        app.Reads($"The key {name} is in your vault");
    }

    private void UseHere()
    {
        app.Press("Servers and Git");
        app.Press("Use them here…");
        app.Press("Use them here");
        Works();
    }

    /// <summary>ssh asks the program, and the page says so.</summary>
    private void Works()
    {
        RealProgram.Until(() => File.Exists(Path.Combine(SshFolder, "config")) && File.ReadAllText(Path.Combine(SshFolder, "config")).StartsWith("Include jsy-ssh-manager/config", StringComparison.Ordinal), "ssh doesn't read the servers of the app.");
        app.Reads("Your keys work in");
    }

    private void Connect(string line)
    {
        app.Press("Servers and Git");
        app.Type(Search, line);
        app.Press("Connect");
    }

    private void Lock()
    {
        app.Press("Lock");
        app.Reads("Forgot the password?");
    }

    private void Unlock(string words = Words)
    {
        app.Type("Password", words);
        app.Press("Open the vault");
        RealProgram.Until(() => RealProgram.Says(Search) || RealProgram.Says("Use your keys on this PC"), "The vault didn't open.");
    }

    /// <summary>When the keys of the vault work nowhere on this PC, the app asks where they should. That page comes some seconds after the vault is open, and closes a panel that somebody opened in between.</summary>
    private void UnlockAndLook()
    {
        Unlock();
        app.Reads("Only look into the vault");
        app.Press("Only look into the vault");
        app.Reads(Search);
    }

    /// <summary>The app is closed, and somebody needs a key. It starts by itself, asks for the password, and whoever asked goes on.</summary>
    private void StartsItself(Func<Process> needs, string who)
    {
        var asks = needs();
        RealProgram.Until(() => RealProgram.Running.Length > 0, $"{who} needs a key, and the app doesn't start.", TimeSpan.FromSeconds(40));
        app.Reads("Your vault is locked");
        app.Picture("starts-itself");
        app.Type("Password of the vault My keys", Words);
        app.PressInQuestion("Open the vault");
        Must(End(asks, who).Code == 0, $"{who} starts the app, waits for the password and goes on by itself");
        Must(RealProgram.Running.Length == 1, "one app is there afterwards");
    }

    /// <summary>Switch off that a needed key starts the app, and end it.</summary>
    private void StartsNoMore()
    {
        app.Start();
        app.Press("Settings");
        app.Tick("Start when a key is needed", false);
        Thread.Sleep(1500);
        app.Escape();
        RealProgram.Kill();
    }

    /// <summary>A switch shows the lines first when it can write them.</summary>
    private void Allow(string where)
    {
        app.Reads($"Use your keys in {where}?", $"{where} can't be connected yet");
        if (RealProgram.Says($"Use your keys in {where}?")) app.Press("Write these lines");
    }

    private static string Clip()
    {
        for (int i = 0; ; i++)
            try { return Clipboard.GetText(); }
            catch (COMException) when (i < 20) { Thread.Sleep(100); }
    }

    /// <summary>Copy the public half of a key from its menu.</summary>
    private string PublicOf(string key)
    {
        app.Press("Keys");
        app.Press("More for " + key);
        app.Press("Copy the public key");
        string line = "";
        RealProgram.Until(() => (line = Clip()).StartsWith("ssh-", StringComparison.Ordinal), "The public key isn't on the clipboard.");
        return line.Trim();
    }

    private (string Name, string Word, string Admin, string AdminWord) Accounts => File.ReadAllText(Path.Combine(servers, "words")).Trim().Split('|') is [var one, var two, var three, var four] ? (one, two, three, four) : throw new InvalidDataException("words");

    // ---- The jobs

    /// <summary>The most important one: a vault, a key, Git signs in with it, and after the lock nothing gets a key any more.</summary>
    private void First()
    {
        app.Start();
        app.Reads("Your SSH keys in one safe place");
        app.Picture("welcome");
        app.Press("Create a vault");
        app.Type("Password", Words);
        app.Type("Once more", Words);
        app.Picture("new-vault");
        app.Press("Create the vault");
        app.Reads("Write down a recovery code");
        app.Press("Not now");
        app.Reads("There is no key in your vault yet");
        Must(File.Exists(Vault), "the vault lies in Documents");
        app.Press("Make a key…");
        app.Type("Name", "My site");
        app.Tick("No passphrase", true);
        app.Press("Make the key");
        app.Reads("The key My site is in your vault");
        app.Picture("key-made");
        UseHere();
        app.Press("Settings");
        app.Choose("Sign my commits", "With the key My site");
        app.Picture("settings");
        RealProgram.Until(() => Runs(Git, Work, "config", "--global", "--get", "commit.gpgSign").Said == "true", "Git doesn't sign commits.");
        app.Escape();

        // Somebody's own site for Git.
        Connect("git@127.0.0.1");
        app.Reads("Is this your server?");
        app.Picture("server-key");
        app.Press("This is my server");
        app.Reads("Let 127.0.0.1 know your key");
        app.Press("Copy the key and open 127.0.0.1");
        string line = "";
        RealProgram.Until(() => (line = Clip()).StartsWith("ssh-ed25519 ", StringComparison.Ordinal), "The public key isn't on the clipboard.");
        File.AppendAllText(Path.Combine(servers, "authorized_keys"), line.Trim() + "\n");
        RealProgram.ToFront();
        if (!RealProgram.Says("knows you as mira")) app.Press("Look again");
        app.Reads("127.0.0.1 knows you as mira");
        app.Picture("site-knows");

        string shop = Path.Combine(Work, "shop");
        Runs(Git, Work, "config", "--global", "user.name", "Mira North");
        Runs(Git, Work, "config", "--global", "user.email", "mira@example.com");
        Must(Runs(Git, Work, "clone", "git@127.0.0.1:shop.git").Code == 0, "Git gets the project with the key of the vault, without a question");
        File.WriteAllText(Path.Combine(shop, "a.txt"), DateTime.Now.ToString("O"));
        Runs(Git, shop, "add", ".");
        var commit = Begin(Git, shop, "commit", "-m", "one");
        app.Reads("Git wants to sign as Mira North");
        app.Picture("ask-sign");
        app.Press("Allow until I lock");
        Must(End(commit, "git commit").Code == 0, "the commit is made and signed after a yes");
        Must(Runs(Git, shop, "log", "--show-signature", "-1").Said.Contains("Good \"git\" signature", StringComparison.Ordinal), "Git shows the signature as good");
        Must(Runs(Git, shop, "push", "origin", "HEAD").Code == 0, "Git sends the commit");

        // Nothing gets a key any more.
        Lock();
        var fetch = Begin(Git, shop, "fetch");
        app.Reads("Your vault is locked");
        app.Picture("ask-locked");
        app.Press("Not now");
        Must(End(fetch, "git fetch").Code != 0, "with the vault locked Git gets no key");
        Must(Runs(Git, shop, "fetch").Code != 0 && !RealProgram.Says("wants to reach"), "the next try gets none either, and nobody is asked again");
        app.Picture("locked");

        // Its password brings everything back.
        Unlock();
        app.Picture("open-again");
        Must(Runs(Git, shop, "fetch").Code == 0, "after the password Git works again");
        app.Press("Vault");
        app.Press("Show uses");
        app.Reads("Who used your keys");
        app.Picture("uses");

        // The program ends hard, and another start gives the pipe another name.
        RealProgram.Kill();
        StartsItself(() => Begin(Git, shop, "fetch"), "git fetch");
        StartsNoMore();
        Must(Runs(Git, shop, "fetch").Code != 0 && RealProgram.Running.Length == 0, "switched off, Git gets no key and starts nothing");
        app.Start();
        app.Reads("Forgot the password?");
        fetch = Begin(Git, shop, "fetch");
        app.Reads("Your vault is locked");
        app.Type("Password of the vault My keys", Words);
        // The page behind the question has a button with the same name.
        app.PressInQuestion("Open the vault");
        Must(End(fetch, "git fetch").Code == 0, "Git waits for the password and goes on by itself");
        app.Picture("end");
        Thread.Sleep(5000);
        Say("memory after the work " + RealProgram.Memory());
    }

    /// <summary>Keys and a server that lie on the PC already come in, and the open file goes once a backup has the key.</summary>
    private void Found()
    {
        string open = Path.Combine(SshFolder, "id_ed25519"), closed = Path.Combine(SshFolder, "work_key"), config = Path.Combine(SshFolder, "config");
        Runs(Keygen, Work, "-q", "-t", "ed25519", "-N", "", "-C", "mira@pc", "-f", open);
        Runs(Keygen, Work, "-q", "-t", "rsa", "-b", "3072", "-N", "blue kettle", "-C", "Work", "-f", closed);
        File.WriteAllText(config, $"Host nas\n  HostName 127.0.0.1\n  Port {KeysOnly}\n  User {Accounts.Name}\n  IdentityFile ~/.ssh/id_ed25519\n");
        File.AppendAllText(Listed, File.ReadAllText(open + ".pub"));
        byte[] before = File.ReadAllBytes(open), own = File.ReadAllBytes(config);
        app.Start();
        app.Press("Create a vault");
        app.Type("Password", Words);
        app.Type("Once more", Words);
        app.Press("Create the vault");
        app.Reads("Write down a recovery code");
        app.Press("Not now");
        app.Reads("We found 2 keys and 1 server");
        app.Picture("found");
        app.Press("Take them in");
        app.Reads("nas");
        app.Reads("also lies in a file on this PC");
        app.Picture("taken-in");
        Must(File.ReadAllBytes(open).SequenceEqual(before), "the file of the key stays as it was");
        RealProgram.Until(() => File.ReadAllText(config).StartsWith("Include", StringComparison.Ordinal), "ssh doesn't read the servers of the app.");
        Must(File.ReadAllBytes(config).AsSpan().EndsWith(own), "what stood in the configuration of ssh is still there");
        Connect("nas");
        app.Reads("Is this your server?");
        app.Press("This is my server");
        HasTerminal("the terminal is open and logged in");
        Must(InTerminal("nas").Code == 0, "ssh in a terminal goes there with the key of the vault");

        // The file goes only when a backup has the key.
        app.Press("Keep it only in the vault…");
        app.Reads("First a backup.");
        app.Type("Folder", Directory.CreateDirectory(Path.Combine(Work, "stick")).FullName);
        app.Press("Back up now");
        app.Reads("Backed up to");
        app.Picture("backed-up");
        app.Press("Keep it only in the vault…");
        app.Press("Delete the file");
        app.Reads("lies only in your vault");
        Must(!File.Exists(open) && File.Exists(open + ".pub") && File.Exists(closed), "only the open file is gone");
        Must(InTerminal("nas").Code == 0, "ssh still goes there");
        app.Picture("file-gone");
        // The key with a passphrase that nobody typed yet. Its file lies there as before.
        app.Press("Keys");
        app.Reads("Its file here is protected too");
    }

    /// <summary>A server that takes a password gets the key. A wrong password changes nothing, and an administrator is asked first.</summary>
    private void Servers()
    {
        var (name, word, admin, adminWord) = Accounts;
        NewVault();
        Connect($"ssh {name}@127.0.0.1 -p {Usual}");
        app.Reads("Is this your server?");
        app.Press("This is my server");
        app.Reads("You have no key yet");
        app.Picture("no-key-yet");
        app.Press("Make a key");
        app.Type("Name", "Home");
        app.Tick("No passphrase", true);
        app.Press("Make the key");
        app.Type($"Password of {name} on this server", "not the password");
        app.Press("Put the key there and connect");
        app.Reads("The server refused this password");
        app.Picture("wrong-password");
        app.Type("Name", "nas");
        app.Type($"Password of {name} on this server", word);
        app.Press("Put the key there and connect");
        HasTerminal("the key is on the server, and the terminal is open");
        Must(!File.Exists(Path.Combine(SshFolder, "config")), "the configuration of ssh stays untouched while the keys don't work in Windows");
        app.Picture("server-works");
        // The next time one press is enough.
        Connect("nas");
        HasTerminal("the second time no password is needed");

        Connect($"{admin}@127.0.0.1:{Usual}");
        app.Reads("Is this your server?");
        app.Press("This is my server");
        app.Type($"Password of {admin} on this server", adminWord);
        app.Press("Put the key there and connect");
        app.Reads("This key would open more");
        app.Picture("opens-more");
        app.Press("Put the key there anyway");
        HasTerminal("the administrator gets in after a yes");

        // A server without passwords. Somebody else puts the key there.
        Connect($"{name}@127.0.0.1:{KeysOnly}");
        app.Reads("Is this your server?");
        app.Press("This is my server");
        app.Reads("This server takes no passwords.");
        app.Picture("by-hand");
        app.Press("Keep it in my list");
        app.Reads("is in your list");
        string line = PublicOf("Home");
        Connect(name + "@127.0.0.1:" + KeysOnly);
        app.Reads("The server doesn't know your key yet", "Let somebody else put it there");
        app.Escape();
        File.AppendAllText(Listed, line + "\n");
        Connect(name + "@127.0.0.1:" + KeysOnly);
        HasTerminal("once the key is there, one press is enough");

        // Nobody answers there.
        Connect("mira@127.0.0.1:9");
        app.Reads("doesn't answer");
        app.Picture("no-answer");
        app.Press("Close");
    }

    /// <summary>Another machine answers under the same address. Nothing goes there before the person says so.</summary>
    private void OtherKey()
    {
        var (name, word, _, _) = Accounts;
        using var road = new Relay(Usual);
        NewVault("Home");
        UseHere();
        Connect($"{name}@127.0.0.1:{road.Port}");
        app.Reads("Is this your server?");
        app.Press("This is my server");
        app.Type("Name", "nas");
        app.Type($"Password of {name} on this server", word);
        app.Press("Put the key there and connect");
        HasTerminal("the terminal is open");
        Must(InTerminal("nas").Code == 0, "ssh goes there");
        road.LeadsTo = Twin;
        var refused = InTerminal("nas");
        Must(refused.Code != 0 && refused.Said.Contains("HOST IDENTIFICATION HAS CHANGED", StringComparison.Ordinal), "ssh in a terminal refuses the other machine");
        Connect("nas");
        app.Reads("This one shows another key than before");
        app.Picture("other-key");
        app.Press("Don't connect");
        app.Reads("shows another server key");
        // It stays stopped after a restart.
        RealProgram.Kill();
        app.Start();
        Unlock();
        app.Reads("shows another server key");
        app.Press("See why");
        app.Reads("This one shows another key than before");
        app.Tick("I installed this server again myself", true);
        app.Press("Trust the new key");
        HasTerminal("after a yes the new machine is trusted");
        Must(InTerminal("nas").Code == 0, "ssh trusts it too");
    }

    /// <summary>One server is reached only through another one, and each has its own key.</summary>
    private void Through()
    {
        var (name, word, _, _) = Accounts;
        NewVault("Gate");
        File.AppendAllText(Listed, PublicOf("Gate") + "\n");
        UseHere();
        Connect($"{name}@127.0.0.1:{KeysOnly}");
        app.Reads("Is this your server?");
        app.Press("This is my server");
        HasTerminal("the only key was tried by itself");
        Connect($"ssh -J 127.0.0.1 {name}@localhost -p {Usual}");
        app.Reads("Is this your server?");
        app.Press("This is my server");
        app.Reads("The server doesn't know your key yet");
        app.Type("Name", "inside");
        app.Type($"Password of {name} on this server", word);
        app.Press("Put the key there and connect");
        HasTerminal("the terminal goes through the first server");
        Must(InTerminal("inside").Code == 0, "ssh goes through the first server too");
        app.Picture("through");
    }

    /// <summary>The PC is gone. The backup opens on another one and becomes the vault there.</summary>
    private void OtherPc()
    {
        NewVault("Home");
        string stick = Directory.CreateDirectory(Path.Combine(Work, "stick")).FullName;
        app.Press("Vault");
        app.Press("Back up…");
        app.Type("Folder", stick);
        app.Press("Back up now");
        app.Reads("Backed up to");
        MakeKey("Work");
        RealProgram.Until(() => Directory.GetFiles(stick, "*.sshvault").Length == 2, "The change went into no backup by itself.");
        // A key that is removed comes back from the backup.
        app.Press("Keys");
        app.Press("More for Work");
        app.Press("Remove");
        app.Reads("Work is out of your vault");
        app.Press("Vault");
        app.Press("Bring something back…");
        app.Tick("Work", true);
        app.Picture("bring-back");
        app.Press("Bring it back");
        app.Reads("Work is in your vault again");

        RealProgram.Kill();
        foreach (string file in Directory.GetFiles(Documents, "*.sshvault*")) File.Delete(file);
        app.Start();
        app.Reads("Your vault isn't there");
        app.Picture("lost");
        // As on a PC that has never seen the program.
        RealProgram.Kill();
        Directory.Delete(Path.Combine(place, "Data"), true);
        string backup = Directory.GetFiles(stick, "*.sshvault").Order().Last();
        byte[] digest = SHA256.HashData(File.ReadAllBytes(backup));
        app.Start();
        app.Press("Open a vault or a backup…");
        app.File(backup);
        app.Reads("Forgot the password?");
        app.Type("Password", "wrong words here");
        app.Press("Open the vault");
        Thread.Sleep(3000);
        Must(!RealProgram.Says("Use your keys on this PC"), "a wrong password opens nothing");
        app.Type("Password", Words);
        app.Press("Open the vault");
        app.Reads("Use your keys on this PC");
        app.Picture("other-pc");
        app.Press("Use them here");
        app.Reads("Your vault is on this PC now");
        Must(File.Exists(Vault), "the vault lies in Documents again");
        Must(SHA256.HashData(File.ReadAllBytes(backup)).SequenceEqual(digest), "the backup is still the same file");
        app.Press("Keys");
        app.Reads("Home");
        Must(RealProgram.Says("Work"), "both keys are there");
    }

    /// <summary>The password is forgotten. The paper opens the vault once, and the next paper replaces it.</summary>
    private void Paper()
    {
        NewVault("Home");
        app.Press("Vault");
        app.Press("Make one");
        app.Type("Password", "not the password");
        app.Press("Show me the new code");
        Thread.Sleep(3000);
        Must(!RealProgram.Says("Show the code"), "a wrong password shows no code");
        app.Type("Password", Words);
        app.Press("Show me the new code");
        string[] groups = OnPaper();
        app.Reads("Your recovery code is ready");
        app.Picture("code-ready");
        Lock();
        app.Press("Forgot the password?");
        app.Reads("Open it with the recovery code");
        for (int i = 0; i < groups.Length; i++) app.Type($"Recovery code, group {i + 1} of {groups.Length}", groups[i].ToLowerInvariant());
        app.Type("New password", Next);
        app.Type("Once more", Next);
        app.Picture("with-paper");
        app.Press("Open with the new password");
        app.Reads("Write down the new code");
        string[] fresh = OnPaper();
        Must(!fresh.SequenceEqual(groups), "the next code is another one");
        app.Reads(Search);
        Lock();
        app.Type("Password", Words);
        app.Press("Open the vault");
        Thread.Sleep(3000);
        Must(RealProgram.Says("Forgot the password?"), "the forgotten password opens nothing any more");
        Unlock(Next);

        app.Press("Vault");
        app.Press("Change");
        app.Type("Current password", "not the password");
        app.Type("New password", Words);
        app.Type("Once more", Words);
        app.Tick("Write down a new recovery code", false);
        app.Press("Change the password");
        Thread.Sleep(3000);
        Must(!RealProgram.Says("The password is changed"), "a wrong password changes nothing");
        app.Type("Current password", Next);
        app.Press("Change the password");
        app.Reads("The password is changed");
        Lock();
        Unlock();
    }

    /// <summary>Show the code, read it as somebody does who writes it down, and type its third group.</summary>
    private string[] OnPaper()
    {
        app.Press("Show the code");
        string[] groups = [];
        RealProgram.Until(() => (groups = [.. RealProgram.Names().Where(name => name.StartsWith("Group ", StringComparison.Ordinal) && name.Contains(": ", StringComparison.Ordinal) && !name.Contains("idden", StringComparison.Ordinal)).Distinct().Select(name => name[(name.IndexOf(": ", StringComparison.Ordinal) + 2)..].Replace(" ", ""))]).Length == 7, "The code doesn't show its groups.");
        app.Type("Third group, read from your paper", groups[2]);
        app.Press("I have it on paper");
        return groups;
    }

    /// <summary>A key leaves the vault as a file, only with the password, and a removed one is asked about.</summary>
    private void Files()
    {
        NewVault();
        app.Press("Keys");
        app.Press("New key");
        app.Type("Name", "Router");
        app.Type("Passphrase", "blue kettle");
        app.Type("Once more", "blue kettle");
        app.Press("Make the key");
        app.Reads("The key Router is in your vault");
        string line = PublicOf("Router"), to = Directory.CreateDirectory(Path.Combine(Work, "out")).FullName;
        void Get(string words, bool putty)
        {
            app.Press("More for Router");
            app.Press("Get it as a file…");
            if (putty) app.Pick("For PuTTY, WinSCP and FileZilla");
            app.Type("Folder", to);
            app.Type("Password of the vault My keys", words);
            app.Press("Save the key there");
        }
        Get("not the password", false);
        Thread.Sleep(3000);
        Must(Directory.GetFiles(to).Length == 0, "without the password no key leaves the vault");
        app.Type("Password of the vault My keys", Words);
        app.Press("Save the key there");
        RealProgram.Until(() => Directory.GetFiles(to).Length == 2, "The files are missing.");
        app.Picture("file-written");
        string file = Directory.GetFiles(to).Single(path => !path.EndsWith(".pub", StringComparison.Ordinal));
        Must(Runs(Keygen, Work, "-y", "-P", "blue kettle", "-f", file).Said.StartsWith(string.Join(' ', line.Split(' ')[..2]), StringComparison.Ordinal), "ssh opens the file with its passphrase, and it is the same key");
        Get(Words, true);
        RealProgram.Until(() => Directory.GetFiles(to, "*.ppk").Length == 1, "The file for PuTTY is missing.");
        // A stick with FAT32 protects no file. The person hears that first, and a no writes nothing.
        if (Directory.Exists(@"X:\"))
        {
            to = Directory.CreateDirectory(@"X:\keys").FullName;
            foreach (string old in Directory.GetFiles(to)) File.Delete(old);
            Get(Words, false);
            app.Reads("Write the key there without protection?");
            app.Picture("no-protection");
            app.Press("Choose another place");
            Thread.Sleep(1000);
            Must(Directory.GetFiles(to).Length == 0, "after a no nothing lies on the stick");
            // The panel has forgotten the password meanwhile, and it says so.
            app.Type("Password of the vault My keys", Words);
            app.Press("Save the key there");
            app.Press("Write it there all the same");
            RealProgram.Until(() => Directory.GetFiles(to).Length == 2, "After a yes the files are missing on the stick.");
        }
        else Must(false, "the drive X with FAT32 is missing, so nobody tried a stick");

        app.Press("More for Router");
        app.Press("See its passphrase…");
        app.Type("Password of the vault My keys", Words);
        app.Press("Show the passphrase");
        app.Reads("blue kettle");
        app.Picture("passphrase");
        app.Press("Let the vault forget it");
        app.Reads("The vault has forgotten the passphrase of Router");
        app.Press("Undo");
        Thread.Sleep(500);
        Must(RealProgram.Says("The vault types it for you"), "Undo gives the passphrase back to the vault");
        // No backup has this key, so it goes only when the person types its name.
        app.Press("More for Router");
        app.Press("Remove…");
        app.Reads("No backup has it");
        app.Picture("remove");
        app.Escape();
        Must(RealProgram.Says("Router"), "leaving the question removes nothing");
    }

    /// <summary>In one folder Git is somebody else, with another key at the same site.</summary>
    private void Folders()
    {
        NewVault("Private");
        MakeKey("Client");
        File.WriteAllText(Path.Combine(servers, "authorized_keys"), PublicOf("Private") + "\n" + PublicOf("Client") + "\n");
        UseHere();
        Runs(Git, Work, "config", "--global", "user.name", "Mira North");
        Runs(Git, Work, "config", "--global", "user.email", "mira@example.com");
        Connect("git@127.0.0.1");
        app.Reads("Is this your server?");
        app.Press("This is my server");
        app.Reads("Let 127.0.0.1 know your key");
        app.Choose("Key", "Private");
        app.Press("Copy the key and open 127.0.0.1");
        RealProgram.ToFront();
        if (!RealProgram.Says("knows you as mira")) app.Press("Look again");
        app.Reads("127.0.0.1 knows you as mira");
        string client = Path.Combine(Work, "client"), own = Path.Combine(Work, "own");
        app.Press("More for 127.0.0.1");
        app.Press("Accounts in folders");
        app.Press("Add a folder");
        app.Type("Folder", client);
        app.Type("Name in your commits", "Mira at Client");
        app.Type("Email in your commits", "mira@client.example");
        app.Choose("Key", "Client");
        app.Picture("folder");
        app.Press("Use this account there");
        app.Reads("you are Mira at Client");
        app.Picture("folder-works");
        foreach (var (where, mail, key) in new[] { (client, "mira@client.example", "Client"), (own, "mira@example.com", "Private") })
        {
            Directory.CreateDirectory(where);
            Must(Runs(Git, where, "clone", "git@127.0.0.1:shop.git").Code == 0, $"Git works in the folder {Path.GetFileName(where)}");
            Must(Runs(Git, Path.Combine(where, "shop"), "config", "user.email").Said == mail, $"commits there carry {mail}");
        }
        app.Press("Vault");
        app.Press("Show uses");
        app.Reads("Who used your keys");
        app.Picture("uses");
    }

    /// <summary>Everything that the program wrote outside of its folder goes back with the switches.</summary>
    private void Settings()
    {
        string config = Path.Combine(SshFolder, "config");
        File.WriteAllText(config, "# mine\r\nHost old\r\n  User me\r\n");
        Runs(Git, Work, "config", "--global", "user.name", "Mira North");
        Runs(Git, Work, "config", "--global", "core.autocrlf", "input");
        byte[] ssh = File.ReadAllBytes(config), git = File.ReadAllBytes(GitFile);
        NewVault("Home");
        UseHere();
        Must(Starts() is { } line && line.Contains("SSH Manager.exe\" -signin", StringComparison.Ordinal), "it starts with Windows");
        app.Press("Settings");
        app.Choose("Sign my commits", "With the key Home");
        RealProgram.Until(() => File.ReadAllText(GitFile).Contains("allowed", StringComparison.OrdinalIgnoreCase), "Git doesn't sign.");
        app.Choose("Sign my commits", "No");
        foreach (string where in new[] { "Windows", "Git", "Be ready when I sign in to Windows" }) app.Tick(where, false);
        app.Picture("all-off");
        RealProgram.Until(() => !Directory.Exists(Path.Combine(SshFolder, "jsy-ssh-manager")), "The files for ssh are still there.");
        Thread.Sleep(1000);
        Must(File.ReadAllBytes(config).SequenceEqual(ssh), "the configuration of ssh is as it was, byte for byte");
        Must(File.ReadAllBytes(GitFile).SequenceEqual(git), "the settings of Git are as they were, byte for byte");
        Must(Starts() is null, "it no longer starts with Windows");
        // Back on only after a look at the lines.
        app.Tick("Windows", true);
        app.Reads("Use your keys in Windows?");
        app.Picture("lines");
        Must(File.ReadAllBytes(config).SequenceEqual(ssh), "the lines are shown, and nothing is written yet");
        app.Press("Cancel");
        Thread.Sleep(1500);
        Must(File.ReadAllBytes(config).SequenceEqual(ssh) && !RealProgram.IsTicked("Windows"), "without a yes nothing is written, and the switch is off again");
        app.Choose("After a time without me", "5 minutes");
        app.Escape();
        RealProgram.Kill();
        app.Start();
        // The page that comes has a box for Windows too, so it has to go before the settings are read.
        UnlockAndLook();
        app.Press("Settings");
        Must(!RealProgram.IsTicked("Windows") && RealProgram.Chosen("After a time without me") == "5 minutes", "the settings are the same after a restart");
        app.Escape();
    }

    private static string? Starts()
    {
        using var run = Registry.CurrentUser.OpenSubKey(Run);
        return run?.GetValue("SSH Manager") as string;
    }

    /// <summary>A second start shows the first one. Then the folder of the program lies somewhere else, and everything goes on.</summary>
    private void Moved()
    {
        var (name, _, _, _) = Accounts;
        NewVault("Home");
        File.AppendAllText(Listed, PublicOf("Home") + "\n");
        UseHere();
        Connect($"{name}@127.0.0.1:{KeysOnly}");
        app.Reads("Is this your server?");
        app.Press("This is my server");
        HasTerminal("the terminal is open");
        int before = RealProgram.Running.Length;
        app.Start();
        Thread.Sleep(3000);
        Must(RealProgram.Running.Length == before, "a second start leaves one program");
        RealProgram.Kill();
        string old = place, now = Path.Combine(folder, "Tools", "SSH Manager");
        Directory.CreateDirectory(Path.GetDirectoryName(now)!);
        RealProgram.Until(() => { try { Directory.Move(old, now); return true; } catch (IOException) { return false; } }, "The folder can't be moved.");
        try
        {
            place = now;
            app = new RealProgram(Path.Combine(now, "SSH Manager.exe"), Path.Combine(folder, "real", job + "-2"), Say);
            app.Start();
            app.Reads("Forgot the password?");
            Unlock();
            Must(InTerminal("127.0.0.1").Code == 0, "after the move ssh works again");
            RealProgram.Until(() => Starts()?.Contains(now, StringComparison.OrdinalIgnoreCase) == true, "Windows still starts the program at its old place.", TimeSpan.FromSeconds(5));
        }
        finally
        {
            RealProgram.Kill();
            Thread.Sleep(500);
            Directory.Move(now, old);
            place = old;
        }
    }

    // ---- Key files, without a vault and beside it

    private (int Code, string Said) With(string file, int port, string login) => InTerminal("-F", "none", "-i", file, "-p", port.ToString(System.Globalization.CultureInfo.InvariantCulture), "-o", "BatchMode=yes", "-o", "IdentitiesOnly=yes", "-o", "IdentityAgent=none", "-o", "StrictHostKeyChecking=no", "-o", $"UserKnownHostsFile={Path.Combine(Work, "known")}", login + "@127.0.0.1");

    /// <summary>Nobody made a vault. Key files are made, opened, checked, compared, repaired and deleted, and the real ssh says whether they are good.</summary>
    private void Loose()
    {
        string login = Accounts.Name, usual = Path.Combine(SshFolder, "id_ed25519"), nas = Path.Combine(SshFolder, "nas"), other = Path.Combine(Work, "other"), twin = Path.Combine(Work, "twin");
        app.Start();
        app.Press("Look at key files on this PC");
        app.Reads("No key file lies here");
        app.Picture("empty");
        // One with a passphrase, as the panel proposes it.
        app.Press("Make a key…");
        app.Type("Passphrase", "green kettle");
        app.Type("Once more", "green kettle");
        app.Picture("make");
        app.Press("Make the key");
        app.Reads("The key id_ed25519 lies in This PC");
        app.Picture("made");
        string line = File.ReadAllText(usual + ".pub").Trim();
        Must(Runs(Keygen, Work, "-y", "-P", "green kettle", "-f", usual).Said.StartsWith(string.Join(' ', line.Split(' ')[..2]), StringComparison.Ordinal), "ssh-keygen opens the file with its passphrase, and the public half fits");
        Must(Runs(Keygen, Work, "-y", "-P", "", "-f", usual).Code != 0, "without the passphrase nothing opens it");
        // One without a passphrase, that the server knows.
        app.Press("Make a key…");
        app.Type("File name", "nas");
        app.Tick("No passphrase", true);
        app.Press("Make the key");
        app.Reads("The key nas lies in This PC");
        File.AppendAllText(Listed, File.ReadAllText(nas + ".pub"));
        Must(With(nas, KeysOnly, login).Code == 0, "ssh takes the file and goes to the server");
        Must(!File.Exists(Vault) && Directory.GetFiles(Documents, "*.sshvault*").Length == 0, "nobody made a vault for this");

        // Its passphrase, wrong and right.
        app.Press("More for id_ed25519");
        app.Press("Check it…");
        app.Type("Passphrase", "not this one");
        app.Press("Check it");
        Thread.Sleep(2000);
        Must(!RealProgram.Says("The passphrase is right"), "a wrong passphrase isn't taken for a right one");
        app.Type("Passphrase", "green kettle");
        app.Press("Check it");
        app.Reads("The passphrase is right, and the key works.");
        app.Picture("checked");
        app.Escape();

        // ssh refuses the file, the app says why and puts it right.
        byte[] good = File.ReadAllBytes(nas);
        Runs("icacls.exe", Work, nas, "/grant", "*S-1-1-0:R");
        File.WriteAllText(nas, File.ReadAllText(nas).Replace("\n", "\r\n", StringComparison.Ordinal));
        File.Delete(nas + ".pub");
        Must(With(nas, KeysOnly, login).Code != 0, "ssh refuses the broken file");
        app.Press("More for this place");
        app.Press("Look again");
        app.Reads("Others can read it, so ssh refuses it");
        app.Picture("broken");
        app.Press("Repair · nas");
        app.Reads("nas is repaired");
        Must(File.ReadAllBytes(nas).SequenceEqual(good), "the repaired file is the one from before, byte for byte");
        Must(File.Exists(nas + ".pub") && With(nas, KeysOnly, login).Code == 0, "ssh takes it again, and its public half is back");
        app.Picture("repaired");

        // Two files with other names, the same key and another one.
        File.Copy(nas, twin);
        Runs(Keygen, Work, "-q", "-t", "ed25519", "-N", "", "-C", "another", "-f", other);
        app.Press("Open a key file…");
        app.File(twin);
        app.Reads("twin");
        // The panel of a file with a fault offers the repair. The rest lies in its menu.
        app.Press("More for twin");
        app.Press("Compare it…");
        app.Open("With");
        app.Press("Another file…");
        app.File(nas);
        app.Reads("It is the same key");
        app.Picture("same");
        app.Open("With");
        app.Press("Another file…");
        app.File(other);
        app.Reads("These are two different keys");
        app.Escape();
        app.Escape();

        // Nobody else has this key, so it goes only when the person types its name.
        app.Choose("Where to look", "This PC");
        app.Press("More for nas");
        app.Press("Delete…");
        app.Reads("Delete nas?");
        app.Picture("delete");
        app.Escape();
        Must(File.Exists(nas), "leaving the question deletes nothing");
        app.Press("More for nas");
        app.Press("Delete…");
        app.Type("Type nas to go on", "nas");
        app.Press("Delete the key file");
        app.Reads("nas is deleted");
        Must(!File.Exists(nas) && !File.Exists(nas + ".pub") && File.Exists(usual) && File.Exists(twin), "only this key is gone, with its public half");
        app.Picture("deleted");
    }

    /// <summary>The agent of Windows keeps a key for good and gives it to everybody. The app says so and takes only its own keys out.</summary>
    private void AgentOfWindows()
    {
        string add = Path.Combine(Path.GetDirectoryName(Ssh)!, "ssh-add.exe"), mine = Path.Combine(SshFolder, "id_ed25519"), foreign = Path.Combine(Work, "foreign");
        Runs(add, Work, "-D");
        Runs(Keygen, Work, "-q", "-t", "ed25519", "-N", "", "-C", "mine", "-f", mine);
        Runs(Keygen, Work, "-q", "-t", "ed25519", "-N", "", "-C", "foreign", "-f", foreign);
        Must(Runs(add, Work, mine).Code == 0 && Runs(add, Work, foreign).Code == 0, "the agent of Windows has two keys");
        app.Start();
        app.Press("Create a vault");
        app.Type("Password", Words);
        app.Type("Once more", Words);
        app.Press("Create the vault");
        app.Reads("Write down a recovery code");
        app.Press("Not now");
        app.Reads("We found 1 key");
        app.Press("Take them in");
        app.Reads("also lies in a file on this PC");
        // Who takes the found keys in uses them from the vault at once. The page of the found keys says that.
        Works();
        app.Press("On this PC");
        app.Reads("It gives a key to every program, also while your vault is locked.");
        app.Picture("agent");
        app.Press("Take them out…");
        app.Press("Take them out");
        app.Reads("They work only while your vault is open now.");
        var left = Runs(add, Work, "-l");
        Must(!left.Said.Contains("mine", StringComparison.Ordinal) && left.Said.Contains("foreign", StringComparison.Ordinal), "only the key of the vault left the agent of Windows");
        Runs(add, Work, "-D");
    }

    /// <summary>The whole window in Romanian, while the vault stays open and the keys go on working.</summary>
    private void Language()
    {
        string login = Accounts.Name;
        NewVault("Home");
        File.AppendAllText(Listed, PublicOf("Home") + "\n");
        UseHere();
        Connect($"{login}@127.0.0.1:{KeysOnly}");
        app.Reads("Is this your server?");
        app.Press("This is my server");
        HasTerminal("the terminal is open");
        app.Press("Settings");
        app.Choose("Language", "Română");
        // The window is made again and begins on its first page. The vault stays open meanwhile.
        app.Reads("Caută sau lipește un rând ssh");
        app.Press("Setări");
        app.Reads("Unde merg cheile tale");
        app.Picture("romanian");
        Must(InTerminal("127.0.0.1").Code == 0, "the keys work on while the window changes its language");
        app.Escape();
        app.Press("Chei");
        app.Reads("Home");
        RealProgram.Kill();
        app.Start();
        app.Reads("Ai uitat parola?");
        app.Picture("romanian-locked");
        app.Type("Parolă", Words);
        app.Press("Deschide seiful");
        RealProgram.Until(() => InTerminal("127.0.0.1").Code == 0, "After a start in Romanian ssh gets no key.");
    }

    /// <summary>The cross hides the window. The keys go on working, and another start shows it again.</summary>
    private void Closed()
    {
        string login = Accounts.Name;
        NewVault("Home");
        File.AppendAllText(Listed, PublicOf("Home") + "\n");
        UseHere();
        Connect($"{login}@127.0.0.1:{KeysOnly}");
        app.Reads("Is this your server?");
        app.Press("This is my server");
        HasTerminal("the terminal is open");
        RealProgram.Close();
        RealProgram.Until(() => !RealProgram.IsShown, "The window doesn't close.");
        Must(RealProgram.Running.Length == 1, "the program is still there without its window");
        Must(InTerminal("127.0.0.1").Code == 0, "the keys work without the window");
        app.Picture("closed");
        app.Start();
        app.Reads(Search);
        Must(RealProgram.Running.Length == 1, "another start shows the window of the first one, and the vault is still open");
    }

    /// <summary>Started as administrator, the app says what doesn't work then. A program with fewer rights can't press anything there, so the test needs these rights too.</summary>
    private void Raised()
    {
        app.Start();
        app.Press("Look at key files on this PC");
        app.Reads("You can't drop files here, because SSH Manager runs as administrator");
        app.Picture("raised");
        app.Press("Back to the start");
        app.Press("Create a vault");
        app.Type("Password", Words);
        app.Type("Once more", Words);
        app.Press("Create the vault");
        app.Reads("Write down a recovery code");
        app.Press("Not now");
        // One notice at a time. The next one comes when the person leaves this one.
        app.Reads("SSH Manager runs as administrator");
        app.Press("Leave it");
        app.Reads("There is no key in your vault yet");
        Must(File.Exists(Vault), "everything else works as usual");
    }

    // ---- In a Linux. It runs only where these two are: "Ubuntu" with systemd and Git, "CentOS" without systemd and Git.

    private static Process InLinux(string linux, string script)
    {
        var start = new ProcessStartInfo("wsl.exe", ["-d", linux, "--exec", "bash", "-c", script]) { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, UseShellExecute = false, CreateNoWindow = true };
        start.Environment["WSL_UTF8"] = "1";
        var run = Process.Start(start)!;
        run.StandardInput.Close();
        return run;
    }

    /// <remarks>wsl.exe puts its own warnings into the error stream.</remarks>
    private (int Code, string Said) In(string linux, string script) => End(InLinux(linux, script), $"{linux}: {script}", onlyAnswer: true);

    /// <summary>The address of this PC as a Linux on it sees it.</summary>
    private static string AddressForLinux => NetworkInterface.GetAllNetworkInterfaces().Where(one => one.Name.Contains("WSL", StringComparison.Ordinal)).SelectMany(one => one.GetIPProperties().UnicastAddresses).First(one => one.Address.AddressFamily == AddressFamily.InterNetwork).Address.ToString();

    /// <summary>Without it every step that follows would fail for a reason that has nothing to do with the app.</summary>
    private void HasLinux(string name)
    {
        if (In(name, "id -un").Said.Trim() != "mira") throw new InvalidOperationException($"There is no {name} with the user mira here, so this job tested nothing.");
    }

    private string OwnFiles(string linux) => In(linux, "cat ~/.ssh/config ~/.gitconfig 2>&1 | sha256sum; find ~/.ssh ~/.config/systemd/user -type f ! -name config.before-ssh-manager 2>/dev/null | sort").Said;

    private void Linux()
    {
        HasLinux("Ubuntu");
        In("Ubuntu", "rm -rf ~/.ssh ~/.gitconfig ~/shop ~/.config/systemd; mkdir -m 700 ~/.ssh; printf '# mine\\nHost old\\n  User me\\n' > ~/.ssh/config; git config --global user.name 'Mira North'; git config --global user.email mira@example.com; ssh -V; git --version; systemctl --user is-system-running");
        string before = OwnFiles("Ubuntu"), at = AddressForLinux, login = Accounts.Name;
        Runs(Git, Work, "config", "--global", "user.name", "Mira North");
        NewVault("Home");
        string line = PublicOf("Home") + "\n";
        File.WriteAllText(Listed, line);
        File.WriteAllText(Path.Combine(servers, "authorized_keys"), line);
        app.Press("Servers and Git");
        app.Press("Use them here…");
        app.Tick("Ubuntu", true);
        app.Picture("where");
        app.Press("Use them here");
        app.Reads("Your keys work in");
        Connect($"{login}@{at}:{KeysOnly}");
        app.Reads("Is this your server?");
        app.Press("This is my server");
        HasTerminal("the terminal of Windows is open");
        Connect("git@" + at);
        app.Reads("Is this your server?");
        app.Press("This is my server");
        // The site has the key already, so nobody has to bring it there.
        app.Reads("knows you as mira");
        app.Press("Settings");
        app.Choose("Sign my commits", "With the key Home");
        app.Picture("settings");
        app.Escape();
        RealProgram.Until(() => In("Ubuntu", "head -1 ~/.ssh/config; grep -q ssh-manager ~/.gitconfig && echo AND GIT").Said is var said && said.StartsWith("Include", StringComparison.Ordinal) && said.Contains("AND GIT", StringComparison.Ordinal), "ssh and Git in Ubuntu don't read what the app wrote.", TimeSpan.FromSeconds(60));

        string go = $"ssh -o BatchMode=yes -o ConnectTimeout=10 {login}@{at} -p {KeysOnly} echo HERE";
        Must(In("Ubuntu", go) is { Code: 0 } first && first.Said.Contains("HERE", StringComparison.Ordinal), "ssh in Ubuntu goes to the server with the key of the vault, without a question");
        for (int i = 0; i < 3; i++)
        {
            var time = Stopwatch.StartNew();
            In("Ubuntu", go);
            Say($"one login from Ubuntu took {time.ElapsedMilliseconds} ms");
        }
        Must(In("Ubuntu", "ls ~/.ssh | grep -c id_; find / -xdev -name 'id_ed25519' 2>/dev/null | wc -l").Said is "0 / 0", "no key lies in Ubuntu");
        // The server and the site have the same address on two ports. The address alone means the first of them, so the app has given the site a name of its own.
        Must(In("Ubuntu", $"cd && git clone git@{at}-2:shop.git").Code == 0, "Git in Ubuntu gets the project");
        var start = new ProcessStartInfo("wsl.exe", ["-d", "Ubuntu", "--exec", "bash", "-c", "cd ~/shop && date > l.txt && git add . && git commit -m linux && git push origin HEAD && git log --show-signature -1"]) { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, UseShellExecute = false, CreateNoWindow = true };
        var commit = Process.Start(start)!;
        commit.StandardInput.Close();
        app.Reads("wants to sign as Mira North");
        app.Picture("ask-sign");
        app.Press("Allow until I lock");
        var made = End(commit, "commit and push in Ubuntu");
        Must(made.Code == 0 && made.Said.Contains("Good \"git\" signature", StringComparison.Ordinal), "a commit in Ubuntu is signed after a yes, and its signature is good");

        Lock();
        var locked = Process.Start(new ProcessStartInfo("wsl.exe", ["-d", "Ubuntu", "--exec", "bash", "-c", go]) { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, UseShellExecute = false, CreateNoWindow = true })!;
        locked.StandardInput.Close();
        app.Reads("Your vault is locked");
        app.Picture("ask-locked");
        app.Press("Not now");
        Must(End(locked, "ssh in Ubuntu, vault locked").Code != 0, "with the vault locked Ubuntu gets no key");
        // The app ends, and the next start has another pipe.
        RealProgram.Kill();
        StartsItself(() => InLinux("Ubuntu", go), "ssh in Ubuntu");
        StartsNoMore();
        Must(In("Ubuntu", go).Code != 0 && RealProgram.Running.Length == 0, "switched off, Ubuntu gets no key and starts nothing");
        app.Start();
        Unlock();
        Must(In("Ubuntu", go).Code == 0, "after another start of the app ssh in Ubuntu works again");
        // Ubuntu itself starts again.
        Runs("wsl.exe", Work, "--terminate", "Ubuntu");
        var watch = Stopwatch.StartNew();
        int tries = 1;
        while (In("Ubuntu", go).Code != 0 && tries < 10) { tries++; Thread.Sleep(1000); }
        Say($"after a restart of Ubuntu: try {tries}, {watch.ElapsedMilliseconds} ms");
        Must(tries == 1, "after a restart of Ubuntu the first login works");

        app.Press("Settings");
        app.Tick("Ubuntu", false);
        RealProgram.Until(() => !In("Ubuntu", "head -1 ~/.ssh/config").Said.StartsWith("Include", StringComparison.Ordinal), "Turned off, but ssh in Ubuntu still reads the servers of the app.", TimeSpan.FromSeconds(60));
        Thread.Sleep(2000);
        string after = OwnFiles("Ubuntu");
        Must(after == before, $"turned off, everything in Ubuntu is as it was: {before} | {after}");
        // The first change kept the configuration of the person beside it. This copy stays.
        Must(In("Ubuntu", "cmp ~/.ssh/config ~/.ssh/config.before-ssh-manager && echo SAME").Said == "SAME", "the copy of the configuration from before is the same, too");
        Must(In("Ubuntu", go).Code != 0, "turned off, Ubuntu gets no key");
    }

    /// <summary>The app ends and starts again while Ubuntu goes on. The first ssh comes at once, a little later, or while the vault is still locked.</summary>
    private void LinuxAgain()
    {
        HasLinux("Ubuntu");
        In("Ubuntu", "rm -rf ~/.ssh ~/.config/systemd; mkdir -m 700 ~/.ssh");
        string at = AddressForLinux, go = $"ssh -o BatchMode=yes -o ConnectTimeout=10 {Accounts.Name}@{at} -p {KeysOnly} echo HERE";
        NewVault("Home");
        File.WriteAllText(Listed, PublicOf("Home") + "\n");
        app.Press("Servers and Git");
        app.Press("Use them here…");
        app.Tick("Ubuntu", true);
        app.Press("Use them here");
        app.Reads("Your keys work in");
        Connect($"{Accounts.Name}@{at}:{KeysOnly}");
        app.Reads("Is this your server?");
        app.Press("This is my server");
        HasTerminal("the terminal of Windows is open");
        RealProgram.Until(() => In("Ubuntu", go).Code == 0, "ssh in Ubuntu doesn't reach the server.", TimeSpan.FromSeconds(60));
        StartsNoMore();
        foreach (int wait in new[] { 0, 0, 0, 3000, 0, 0 })
        {
            RealProgram.Kill();
            In("Ubuntu", go);
            app.Start();
            Unlock();
            Thread.Sleep(wait);
            Must(In("Ubuntu", go).Code == 0, $"{wait} ms after another start of the app ssh in Ubuntu works again");
        }
    }

    /// <summary>What lies in the ssh folder of a login: rights, owner, name.</summary>
    private string Lies(string linux, string login) => As(linux, login, "cd ~/.ssh 2>/dev/null && stat -c '%a %U %n' * 2>/dev/null").Said;

    private (int Code, string Said) As(string linux, string login, string script)
    {
        var start = new ProcessStartInfo("wsl.exe", ["-d", linux, "-u", login, "--cd", "~", "--exec", "bash", "-c", script]) { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, UseShellExecute = false, CreateNoWindow = true };
        start.Environment["WSL_UTF8"] = "1";
        var run = Process.Start(start)!;
        run.StandardInput.Close();
        return End(run, $"{login}@{linux}: {script}", onlyAnswer: true);
    }

    /// <summary>Put the key Home as a file into the place that the page shows.</summary>
    private void PutHome(string password = Words)
    {
        app.Press("More for this place");
        app.Press("Put a key of the vault here…");
        app.Choose("Key", "Home");
        app.Type("Passphrase for this file", "green kettle");
        app.Type("Once more", "green kettle");
        app.Type("Password of the vault My keys", password);
        app.Press("Put it there");
    }

    /// <summary>Settings: another way or login of a Linux.</summary>
    private void Way(string linux, string login, string way)
    {
        app.Press("Settings");
        app.Press("Choose…");
        app.Choose("Linux", linux);
        app.Choose("Login", login);
        app.Press("Take this one");
        app.Reads("Your keys in this Linux");
        app.Pick(way);
        app.Picture("way");
        app.Press("Save");
    }

    /// <summary>
    /// Keys as files inside a Linux, for its usual login, for root and in a second Linux: put there, made there, repaired, used in both ways of ssh, and deleted. What one login has never touches another one.
    /// </summary>
    private void LinuxKeys()
    {
        HasLinux("Ubuntu");
        HasLinux("CentOS");
        string at = AddressForLinux, login = Accounts.Name, clean = "rm -rf ~/.ssh ~/.gitconfig ~/.config/systemd ~/ask", ask = "printf '#!/bin/sh\necho x >> ~/asked\necho green kettle\n' > ~/ask; chmod 700 ~/ask; rm -f ~/asked; ";
        foreach (string linux in new[] { "Ubuntu", "CentOS" }) foreach (string who in new[] { "mira", "root" }) As(linux, who, clean);
        // One that nobody of us made. It stays as it is until the end.
        As("CentOS", "root", "mkdir -m 700 -p ~/.ssh; ssh-keygen -q -t ed25519 -N '' -C stranger -f ~/.ssh/id_ed25519");
        string stranger = As("CentOS", "root", "sha256sum ~/.ssh/*").Said;
        NewVault("Home");
        File.AppendAllText(Listed, PublicOf("Home") + "\n");
        Connect($"{login}@{at}:{KeysOnly}");
        app.Reads("Is this your server?");
        app.Press("This is my server");
        HasTerminal("the terminal of Windows is open");

        // Into the usual login of Ubuntu. Without the password of the vault nothing is written.
        app.Press("On this PC");
        app.Choose("Where to look", "Ubuntu");
        app.Reads("No key file lies here");
        PutHome("not the password");
        Thread.Sleep(3000);
        Must(Lies("Ubuntu", "mira").Length == 0, "without the password no key goes into the Linux");
        app.Type("Password of the vault My keys", Words);
        app.Press("Put it there");
        app.Reads("id_ed25519 lies in Ubuntu");
        app.Picture("put");
        Must(Lies("Ubuntu", "mira") is var lies && lies.Contains("600 mira id_ed25519", StringComparison.Ordinal) && lies.Contains("mira id_ed25519.pub", StringComparison.Ordinal), "the files belong to mira, and only she can read the private one");
        Must(As("Ubuntu", "mira", "ssh-keygen -y -P 'green kettle' -f ~/.ssh/id_ed25519 | cut -d' ' -f2; cut -d' ' -f2 ~/.ssh/id_ed25519.pub").Said.Split(" / ") is [var one, var two] && one == two, "the ssh of Ubuntu opens the file with its passphrase");

        // Made there for root, and kept in the vault too.
        app.Choose("Login of this Linux", "root");
        app.Reads("No key file lies here");
        app.Press("Make a key…");
        app.Tick("No passphrase", true);
        app.Type("Name in the vault", "Root key");
        app.Picture("make-root");
        app.Press("Make the key");
        app.Reads("The key id_ed25519 lies in root in Ubuntu");
        Must(Lies("Ubuntu", "root").Contains("600 root id_ed25519", StringComparison.Ordinal), "the key of root belongs to root");
        File.AppendAllText(Listed, PublicOf("Root key") + "\n");

        // Broken there, and put right.
        string before = As("Ubuntu", "root", "sha256sum < ~/.ssh/id_ed25519").Said;
        As("Ubuntu", "root", "sed -i 's/$/\\r/' ~/.ssh/id_ed25519; chmod 644 ~/.ssh/id_ed25519; rm ~/.ssh/id_ed25519.pub");
        string plain = $"ssh -o BatchMode=yes -o ConnectTimeout=10 -o StrictHostKeyChecking=no -p {KeysOnly} {login}@{at} echo HERE";
        Must(As("Ubuntu", "root", plain).Code != 0, "ssh there refuses the broken file");
        app.Press("On this PC");
        app.Press("More for this place");
        app.Press("Look again");
        app.Press("Repair · id_ed25519");
        app.Reads("id_ed25519 is repaired");
        app.Picture("repaired");
        Must(As("Ubuntu", "root", "sha256sum < ~/.ssh/id_ed25519").Said == before && Lies("Ubuntu", "root").Contains("600 root id_ed25519", StringComparison.Ordinal), "it is the same key as before, and only root can read it");
        Must(As("Ubuntu", "root", plain).Code == 0, "ssh of root goes to the server again");

        // ssh asks each time.
        Way("Ubuntu", "mira", "ssh asks each time");
        app.Reads("Key files there. ssh asks for the passphrase each time");
        app.Picture("each-time");
        app.Escape();
        string named = $"-o ConnectTimeout=10 {at} echo HERE", asks = "SSH_ASKPASS=~/ask SSH_ASKPASS_REQUIRE=force DISPLAY=:9 setsid ", said = "; echo asked $(cat ~/asked 2>/dev/null | wc -l)";
        string Twice() => As("Ubuntu", "mira", ask + asks + "ssh " + named + "; " + asks + "ssh " + named + said).Said;
        Must(Twice() is var each && each.Contains("HERE / HERE", StringComparison.Ordinal) && each.EndsWith("asked 2", StringComparison.Ordinal), "ssh knows the server by its name in the vault, and asks each time");
        RealProgram.Kill();
        Must(Twice().EndsWith("asked 2", StringComparison.Ordinal), "this way works without the app");
        app.Start();
        UnlockAndLook();

        // ssh asks once, until this Linux stops.
        Way("Ubuntu", "mira", "ssh asks once");
        app.Reads("Key files there. ssh asks once, and the key stays open");
        app.Escape();
        Must(Twice() is var once && once.Contains("HERE / HERE", StringComparison.Ordinal) && once.EndsWith("asked 1", StringComparison.Ordinal), "ssh asks once");
        Lock();
        Must(As("Ubuntu", "mira", "ssh -o BatchMode=yes " + named).Code == 0, "it goes on while the vault is locked, as the app says");
        Runs("wsl.exe", Work, "--terminate", "Ubuntu");
        Must(As("Ubuntu", "mira", "ssh -o BatchMode=yes " + named).Code != 0, "after a restart of this Linux the key is closed again");
        Must(Twice().EndsWith("asked 1", StringComparison.Ordinal), "and ssh asks once more");
        UnlockAndLook();

        // Does it get in? One that does and one that doesn't.
        app.Press("On this PC");
        app.Choose("Where to look", "Ubuntu");
        app.Choose("Login of this Linux", "root");
        app.Press("More for this place");
        app.Press("Test access…");
        app.Type("Server", $"{login}@{at}:{KeysOnly}");
        app.Press("Test it");
        app.Reads("You get in", "You don't get in");
        Must(RealProgram.Says("You get in"), "the test says that root gets in");
        app.Picture("access");
        app.Type("Server", $"{login}@{at}:9");
        app.Press("Test it");
        app.Reads("You don't get in");
        app.Picture("no-access");
        app.Escape();

        // A second Linux, without systemd.
        app.Choose("Where to look", "CentOS");
        app.Reads("No key file lies here");
        PutHome();
        app.Reads("id_ed25519 lies in CentOS");
        string centos = As("CentOS", "mira", "sha256sum ~/.ssh/*").Said, root = As("Ubuntu", "root", "sha256sum ~/.ssh/id_ed25519*").Said;

        // Deleting. The vault has the key, so nothing is lost. The settings that name the file are said before.
        As("Ubuntu", "mira", "printf 'Host old\\n  IdentityFile ~/.ssh/id_ed25519\\n' >> ~/.ssh/config");
        app.Choose("Where to look", "Ubuntu");
        app.Press("More for id_ed25519");
        app.Press("Delete…");
        app.Reads("Your vault has the same key, so nothing is lost.");
        Must(RealProgram.Says("old") && RealProgram.Says("Who uses it"), "the question names who uses the file");
        app.Picture("delete");
        app.Escape();
        Must(Lies("Ubuntu", "mira").Contains("id_ed25519", StringComparison.Ordinal), "leaving the question deletes nothing");
        app.Press("More for id_ed25519");
        app.Press("Delete…");
        app.Press("Delete the key file");
        app.Reads("id_ed25519 is deleted");
        app.Picture("deleted");
        Must(!Lies("Ubuntu", "mira").Contains("id_ed25519", StringComparison.Ordinal), "the key is gone there, with its public half");
        Must(As("Ubuntu", "root", "sha256sum ~/.ssh/id_ed25519*").Said == root && As("CentOS", "mira", "sha256sum ~/.ssh/*").Said == centos && As("CentOS", "root", "sha256sum ~/.ssh/*").Said == stranger, "every other login of both Linux systems has its keys as before");

        // Only this file has the key. The app offers to keep it first, and somebody who leaves has lost nothing.
        app.Choose("Where to look", "CentOS");
        app.Choose("Login of this Linux", "root");
        app.Press("More for id_ed25519");
        app.Press("Delete…");
        app.Reads("Only this file has the key");
        app.Picture("only-one");
        app.Press("Take it in first…");
        app.Reads("Delete id_ed25519?");
        Must(RealProgram.Says("Your vault has the same key, so nothing is lost."), "the key is in the vault before the file goes");
        // The app ends in the middle. The key lies there whole, or it is gone. Half a key there would be the only fault.
        app.Press("Delete the key file");
        RealProgram.Kill();
        Thread.Sleep(3000);
        string rest = As("CentOS", "root", "sha256sum ~/.ssh/id_ed25519* 2>/dev/null").Said;
        Must(rest.Length == 0 || rest == stranger || !rest.Contains(" /root/.ssh/id_ed25519 ", StringComparison.Ordinal), $"after the end in the middle no half key lies there: {rest}");
        app.Start();
        UnlockAndLook();
        app.Press("Keys");
        Must(RealProgram.Says("Root key") && RealProgram.Says("Home"), "every key is still in the vault");
        foreach (string linux in new[] { "Ubuntu", "CentOS" }) foreach (string who in new[] { "mira", "root" }) As(linux, who, clean);
    }

    /// <summary>A Linux that can't be connected says why, and after the steps that the app names it can.</summary>
    private void WithoutSystemd()
    {
        HasLinux("CentOS");
        In("CentOS", "rm -rf ~/.ssh ~/.config/systemd; ssh -V; command -v git; ps -p 1 -o comm=");
        string at = AddressForLinux, login = Accounts.Name;
        NewVault("Home");
        File.WriteAllText(Listed, PublicOf("Home") + "\n");
        UseHere();
        Connect($"{login}@{at}:{KeysOnly}");
        app.Reads("Is this your server?");
        app.Press("This is my server");
        HasTerminal("the terminal of Windows is open");
        app.Press("Settings");
        app.Tick("CentOS", true);
        Allow("CentOS");
        app.Reads("CentOS can't be connected yet");
        app.Reads("runs without systemd");
        app.Picture("without-systemd");
        // What the first step says, as root in place of sudo.
        Runs("wsl.exe", Work, "-d", "CentOS", "-u", "root", "--exec", "bash", "-c", "printf '[boot]\\nsystemd=true\\n' | tee -a /etc/wsl.conf");
        app.Press("Look again");
        app.Reads("Not yet");
        Runs("wsl.exe", Work, "--terminate", "CentOS");
        app.Press("Look again");
        app.Reads("ssh and Git in this Linux");
        app.Tick("CentOS", true);
        Allow("CentOS");
        RealProgram.Until(() => In("CentOS", "head -1 ~/.ssh/config").Said.StartsWith("Include", StringComparison.Ordinal), "ssh in CentOS doesn't read the servers of the app.", TimeSpan.FromSeconds(60));
        Must(In("CentOS", $"ssh -o BatchMode=yes {login}@{at} -p {KeysOnly} echo HERE").Code == 0, "ssh in CentOS goes to the server, also without a Git there");
        app.Picture("connected");
    }

    /// <summary>How long somebody waits for the window, and how much memory it holds when nothing happens.</summary>
    private void Speed()
    {
        NewVault("Home");
        UseHere();
        var times = new List<long>();
        for (int i = 0; i < 7; i++)
        {
            RealProgram.Kill();
            Thread.Sleep(1500);
            times.Add(app.Start());
        }
        long usual = times.Order().ElementAt(3);
        Must(usual <= 1000, $"the window is there within a second, usually after {usual} ms");
        Unlock();
        Thread.Sleep(15000);
        long memory = RealProgram.Running.Sum(one => one.PrivateMemorySize64) / 1048576;
        Must(memory <= 250, $"it holds {memory} MB of its own when nothing happens");
        Must(RealProgram.Running.Length == 1, "it is one program");
        var busy = RealProgram.Running[0].TotalProcessorTime;
        Thread.Sleep(20000);
        double share = (RealProgram.Running[0].TotalProcessorTime - busy).TotalMilliseconds / 20000 * 100;
        Must(share < 1, $"it rests while nothing happens, {share:0.00} percent of one processor");
    }

    /// <summary>Somebody goes away and leaves Windows open. After five minutes without a key or the mouse the vault locks by itself. The test only looks in this time, because its own presses would count.</summary>
    private void Idle()
    {
        string login = Accounts.Name;
        NewVault("Home");
        File.AppendAllText(Listed, PublicOf("Home") + "\n");
        UseHere();
        Connect($"{login}@127.0.0.1:{KeysOnly}");
        app.Reads("Is this your server?");
        app.Press("This is my server");
        HasTerminal("the terminal is open");
        app.Press("Settings");
        Must(RealProgram.Chosen("After a time without me") == "30 minutes", "30 minutes are chosen from the start");
        app.Choose("After a time without me", "5 minutes");
        app.Escape();
        var gone = Stopwatch.StartNew();
        Thread.Sleep(TimeSpan.FromMinutes(4));
        Must(InTerminal("127.0.0.1").Code == 0, "after four minutes the keys still work");
        RealProgram.Until(() => RealProgram.Says("Forgot the password?"), "The vault didn't lock by itself.", TimeSpan.FromMinutes(3));
        Say($"locked after {gone.Elapsed.TotalSeconds:0} seconds");
        Must(gone.Elapsed.TotalSeconds is > 290 and < 345, "it locked after five minutes");
        Must(InTerminal("127.0.0.1").Code != 0, "then nothing gets a key");
    }

    /// <summary>Somebody leaves and locks Windows. While it is locked nobody can be asked, so nothing is given. It is the last job, because the desktop stays locked.</summary>
    private void WindowsLocks()
    {
        var (name, _, _, _) = Accounts;
        NewVault("Home");
        File.AppendAllText(Listed, PublicOf("Home") + "\n");
        UseHere();
        Connect($"{name}@127.0.0.1:{KeysOnly}");
        app.Reads("Is this your server?");
        app.Press("This is my server");
        HasTerminal("the terminal is open");
        // Nobody chose anything: this is how the app is from the start.
        Must(InTerminal("127.0.0.1").Code == 0, "ssh works while somebody is there");
        LockWorkStation();
        Thread.Sleep(4000);
        Must(InTerminal("127.0.0.1").Code != 0, "with Windows locked nothing gets a key");
        Must(RealProgram.Says("Forgot the password?"), "the vault is locked");
    }

    [DllImport("user32.dll")] private static extern bool LockWorkStation();

    /// <summary>A road on this PC that leads to one server and later to another one, as an address does when a machine is replaced.</summary>
    private sealed class Relay : IDisposable
    {
        private readonly TcpListener door = new(IPAddress.Loopback, 0);
        public int Port { get; }
        public int LeadsTo { get; set; }

        public Relay(int first)
        {
            LeadsTo = first;
            door.Start();
            Port = ((IPEndPoint)door.LocalEndpoint).Port;
            _ = Task.Run(async () =>
            {
                while (true)
                {
                    var near = await door.AcceptTcpClientAsync();
                    _ = Task.Run(async () =>
                    {
                        using (near)
                        using (var far = new TcpClient())
                        {
                            await far.ConnectAsync(IPAddress.Loopback, LeadsTo);
                            NetworkStream one = near.GetStream(), two = far.GetStream();
                            await Task.WhenAny(one.CopyToAsync(two), two.CopyToAsync(one));
                        }
                    });
                }
            });
        }

        public void Dispose() => door.Dispose();
    }
}
