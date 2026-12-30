using System.Diagnostics;
using System.Text;
using IO = System.IO.File;

namespace SshManager.Tests;

/// <summary>Key files, compared with ssh-keygen and openssl. A tool that this computer doesn't have skips its test.</summary>
public class KeyTests : Samples
{
    private static readonly byte[] Text = "what a server sends"u8.ToArray();
    private const string Pass = "copper lantern";

    private static string Run(string tool, params string[] arguments) => Run(tool, null, arguments);

    private static string Run(string tool, byte[]? input, params string[] arguments)
    {
        var start = new ProcessStartInfo(tool) { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true };
        foreach (string argument in arguments) start.ArgumentList.Add(argument);
        start.Environment.Remove("SSH_AUTH_SOCK");
        try
        {
            using var run = Process.Start(start)!;
            if (input is not null) run.StandardInput.BaseStream.Write(input);
            run.StandardInput.Close();
            string said = run.StandardOutput.ReadToEnd(), error = run.StandardError.ReadToEnd();
            run.WaitForExit();
            Assert.True(run.ExitCode == 0, $"{tool} {string.Join(' ', arguments)}: {error}{said}");
            return said;
        }
        catch (System.ComponentModel.Win32Exception) { Assert.Skip(tool + " is not on this computer"); return ""; }
    }

    private static Secret Phrase(string text = Pass) => Secret.FromText(text);

    private static void Works(byte[] file, string? passphrase, string publicLine)
    {
        Assert.True(PublicKey.TryReadLine(publicLine, out var expected, out _));
        var read = KeyFile.Read(file)!;
        Assert.Equal(passphrase is not null, read.IsEncrypted);
        if (read.Public is not null) Assert.Equal(expected, read.Public);
        if (passphrase is not null)
        {
            Assert.Equal(Reason.KeyNeedsPassphrase, Fails(() => read.Open()));
            using var wrong = Phrase("copper lanterm");
            Assert.Equal(Reason.WrongPassphrase, Fails(() => read.Open(wrong)));
        }
        using var phrase = passphrase is null ? null : Phrase(passphrase);
        using var key = read.Open(phrase);
        Assert.Equal(expected, key.Public);
        Assert.True(expected.Verify(Text, key.Sign(Text)));
        Assert.True(expected.Verify(Text, key.Sign(Text, sha256: true)));
        Assert.False(expected.Verify("something else"u8, key.Sign(Text)));
    }

    public static TheoryData<string, string, string> Kinds()
    {
        var data = new TheoryData<string, string, string>();
        foreach (var (type, bits) in new[] { ("ed25519", "256"), ("rsa", "2048"), ("rsa", "3073"), ("ecdsa", "256"), ("ecdsa", "384"), ("ecdsa", "521") })
            foreach (string way in new[] { "plain", "aes256-ctr", "aes128-ctr", "aes256-gcm@openssh.com", "aes192-cbc", "3des-cbc", "chacha20-poly1305@openssh.com" }) data.Add(type, bits, way);
        return data;
    }

    [Theory, MemberData(nameof(Kinds))]
    public void Files_of_ssh_keygen_open_and_sign(string type, string bits, string way)
    {
        string path = File("key");
        Run("ssh-keygen", ["-q", "-t", type, "-b", bits, "-f", path, "-C", "a comment", "-N", way == "plain" ? "" : Pass, .. way == "plain" ? Array.Empty<string>() : ["-Z", way]]);
        Works(IO.ReadAllBytes(path), way == "plain" ? null : Pass, IO.ReadAllText(path + ".pub"));
        using var phrase = Phrase();
        using var key = KeyFile.Read(IO.ReadAllBytes(path))!.Open(phrase);
        Assert.Equal("a comment", key.Comment);
        IO.WriteAllBytes(path, Encoding.Latin1.GetBytes(IO.ReadAllText(path).Replace("\n", "\r\n")));
        Works(IO.ReadAllBytes(path), way == "plain" ? null : Pass, IO.ReadAllText(path + ".pub"));
    }

    [Theory]
    [InlineData("rsa", "PEM", "")]
    [InlineData("rsa", "PEM", Pass)]
    [InlineData("rsa", "PKCS8", "")]
    [InlineData("rsa", "PKCS8", Pass)]
    [InlineData("ecdsa", "PEM", "")]
    [InlineData("ecdsa", "PEM", Pass)]
    [InlineData("ecdsa", "PKCS8", "")]
    [InlineData("ecdsa", "PKCS8", Pass)]
    public void Older_files_of_ssh_keygen_open_and_sign(string type, string form, string passphrase)
    {
        string path = File("key");
        Run("ssh-keygen", "-q", "-t", type, "-m", form, "-f", path, "-N", passphrase);
        Works(IO.ReadAllBytes(path), passphrase.Length > 0 ? passphrase : null, IO.ReadAllText(path + ".pub"));
    }

    [Theory]
    [InlineData("-aes-128-cbc")]
    [InlineData("-aes-256-cbc")]
    [InlineData("-des3")]
    public void Old_files_of_openssl_open(string cipher)
    {
        string plain = File("plain"), locked = File("locked"), pub = File("pub");
        Run("openssl", "genrsa", "-out", plain, "2048");
        Run("openssl", "rsa", "-in", plain, "-traditional", cipher, "-passout", "pass:" + Pass, "-out", locked);
        if (!OperatingSystem.IsWindows()) IO.SetUnixFileMode(plain, UnixFileMode.UserRead);
        IO.WriteAllText(pub, Run("ssh-keygen", "-y", "-f", plain));
        Works(IO.ReadAllBytes(locked), Pass, IO.ReadAllText(pub));
    }

    [Theory]
    [InlineData("ED25519", "-aes-256-cbc")]
    [InlineData("RSA", "-des3")]
    [InlineData("EC", "-aes-128-cbc")]
    public void Boxes_of_openssl_open(string type, string cipher)
    {
        string plain = File("plain"), locked = File("locked");
        Run("openssl", ["genpkey", "-algorithm", type, "-out", plain, .. type == "EC" ? new[] { "-pkeyopt", "ec_paramgen_curve:P-384" } : []]);
        Run("openssl", "pkcs8", "-topk8", "-in", plain, "-v2", cipher[1..], "-passout", "pass:" + Pass, "-out", locked);
        using var open = KeyFile.Read(IO.ReadAllBytes(plain))!.Open();
        Works(IO.ReadAllBytes(plain), null, open.Public.Line());
        Works(IO.ReadAllBytes(locked), Pass, open.Public.Line());
        Run("openssl", "pkcs8", "-topk8", "-in", plain, "-scrypt", "-passout", "pass:" + Pass, "-out", locked);
        using var phrase = Phrase();
        Assert.Equal(Reason.KeyNotSupported, Fails(() => KeyFile.Read(IO.ReadAllBytes(locked))!.Open(phrase)));
    }

    [Theory]
    [InlineData("ed25519")]
    [InlineData("rsa")]
    [InlineData("ecdsa")]
    public void New_keys_are_good_for_OpenSSH(string type)
    {
        using var key = type switch { "ed25519" => PrivateKey.NewEd25519(), "rsa" => Made.Rsa(3072), _ => Made.Ecdsa(521) };
        foreach (string passphrase in new[] { "", Pass })
        {
            string path = File("made" + passphrase.Length);
            using var phrase = Phrase(passphrase);
            using (var file = KeyFile.Write(key, "made here ü", phrase)) IO.WriteAllBytes(path, file.Bytes.ToArray());
            if (!OperatingSystem.IsWindows()) IO.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            Assert.Equal(key.Public.Line("made here ü"), Run("ssh-keygen", "-y", "-P", passphrase, "-f", path).Trim());
            Assert.Equal(key.Public.Fingerprint, Run("ssh-keygen", "-lf", path).Split(' ')[1]);
            Works(IO.ReadAllBytes(path), passphrase.Length > 0 ? passphrase : null, key.Public.Line());
        }
    }

    /// <summary>
    /// Files of PuTTY that this app didn't write. SSHM_PUTTYGEN names the puttygen of PuTTY for a terminal, and it makes one of every kind. SSHM_PPK names a folder with more of them, where the word
    /// Encrypted in a name stands for the passphrase 12345. Without both there is nothing to compare with.
    /// </summary>
    private (string Path, string? Passphrase)[] FilesOfPutty()
    {
        string tool = Environment.GetEnvironmentVariable("SSHM_PUTTYGEN") ?? "", folder = Environment.GetEnvironmentVariable("SSHM_PPK") ?? "";
        Assert.SkipWhen(tool.Length + folder.Length == 0, "SSHM_PUTTYGEN names no program and SSHM_PPK no folder");
        var files = new List<(string, string?)>();
        if (folder.Length > 0)
        {
            files.AddRange(Directory.GetFiles(folder, "*.ppk").Select(path => (path, path.Contains("Encrypted") ? "12345" : null)));
            Assert.NotEmpty(files);
        }
        if (tool.Length == 0) return [.. files];
        IO.WriteAllText(File("phrase"), "copper lantern");
        IO.WriteAllText(File("none"), "");
        foreach (string[] kind in new string[][] { ["ed25519"], ["rsa", "-b", "2048"], ["ecdsa", "-b", "256"], ["ecdsa", "-b", "384"], ["ecdsa", "-b", "521"] })
            foreach (string form in new[] { "2", "2 closed", "3", "3 closed argon2id", "3 closed argon2i", "3 closed argon2d" })
            {
                string path = File($"{kind[0]}{kind[^1]} {form}.ppk"), cost = form.Split(' ') is [_, _, var kdf] ? $",kdf={kdf},passes=2" : "";
                string? phrase = form.Contains("closed") ? "copper lantern" : null;
                Run(tool, ["-q", "-t", .. kind, "-C", "Key", "-o", path, "--new-passphrase", File(phrase is null ? "none" : "phrase"), "--ppk-param", "version=" + form[0] + cost]);
                files.Add((path, phrase));
            }
        return [.. files];
    }

    [Fact]
    public void Files_of_PuTTYgen_open_and_sign()
    {
        foreach (var (path, passphrase) in FilesOfPutty())
        {
            byte[] file = IO.ReadAllBytes(path);
            var key = KeyFile.Read(file)!;
            Assert.Equal((KeyFormat.Putty, passphrase is not null), (key.Format, key.IsEncrypted));
            Works(file, passphrase, key.Public!.Line());
            // The file has a check over everything, so another comment has to be noticed.
            byte[] other = Encoding.ASCII.GetBytes(Encoding.ASCII.GetString(file).Replace("Comment: Key", "Comment: Kez"));
            using var phrase = Phrase(passphrase ?? "copper lantern");
            if (!other.AsSpan().SequenceEqual(file)) Assert.Throws<Problem>(() => KeyFile.Read(other)!.Open(phrase));
        }
    }

    /// <summary>With the same salt and cost the file has to be the one that PuTTYgen made, byte for byte. So PuTTY, WinSCP and FileZilla can't tell them apart.</summary>
    [Fact]
    public void A_file_for_PuTTY_is_the_one_that_PuTTYgen_makes()
    {
        int same = 0;
        foreach (var (path, passphrase) in FilesOfPutty())
        {
            byte[] file = IO.ReadAllBytes(path);
            string text = Encoding.ASCII.GetString(file);
            string Field(string name) => text.Split('\n').First(line => line.StartsWith(name + ": ", StringComparison.Ordinal))[(name.Length + 2)..].Trim();
            int Number(string name) => int.Parse(Field(name), System.Globalization.CultureInfo.InvariantCulture);
            // The app writes version 3 with Argon2id. The other kinds are only read.
            if (!text.StartsWith("PuTTY-User-Key-File-3", StringComparison.Ordinal) || (passphrase is not null && Field("Key-Derivation") != "Argon2id")) continue;
            using var phrase = passphrase is null ? null : Phrase(passphrase);
            using var key = KeyFile.Read(file)!.Open(phrase);
            var cost = passphrase is null ? null : new KeyFile.PuttyCost(Number("Argon2-Memory"), Number("Argon2-Passes"), Number("Argon2-Parallelism"));
            using var made = KeyFile.WritePutty(key, key.Comment, phrase, cost, passphrase is null ? null : Convert.FromHexString(Field("Argon2-Salt")), text.Contains('\r') ? "\r\n" : "\n");
            Assert.Equal(text, Encoding.ASCII.GetString(made.Bytes));
            same++;
        }
        // Of each of the five kinds one with a passphrase and one without.
        Assert.InRange(same, Environment.GetEnvironmentVariable("SSHM_PUTTYGEN") is { Length: > 0 } ? 10 : 7, int.MaxValue);
    }

    [Fact]
    public void A_new_file_for_PuTTY_opens_again_and_keeps_its_passphrase()
    {
        foreach (var key in new[] { PrivateKey.NewEd25519(), Made.Rsa(3072), PrivateKey.NewEcdsa(), Made.Ecdsa(384), Made.Ecdsa(521) })
            using (key)
            {
                using Secret phrase = Phrase("copper lantern"), wrong = Phrase("copper lanterm");
                using var file = KeyFile.WritePutty(key, "notebook ü\r\nEncryption: none", phrase, new(8192, 1));
                Assert.DoesNotContain("\nEncryption: none", Encoding.UTF8.GetString(file.Bytes));
                var read = KeyFile.Read(file.Bytes)!;
                Assert.True(read.IsEncrypted);
                using (var open = read.Open(phrase)) Assert.Equal((key.Public, "notebook üEncryption: none"), (open.Public, open.Comment));
                Assert.Equal(Reason.WrongPassphrase, Fails(() => read.Open(wrong).Dispose()));
                Assert.Equal(Reason.KeyNeedsPassphrase, Fails(() => read.Open().Dispose()));
            }
    }

    /// <summary>SSHM_PUTTYGEN names the puttygen of PuTTY for a terminal. It has to open every kind of key that the app writes.</summary>
    [Fact]
    public void The_puttygen_of_PuTTY_opens_every_file_for_it()
    {
        if (Environment.GetEnvironmentVariable("SSHM_PUTTYGEN") is not { Length: > 0 } tool) { Assert.Skip("SSHM_PUTTYGEN names no program"); return; }
        IO.WriteAllText(File("phrase"), "copper lantern ü");
        IO.WriteAllText(File("wrong"), "copper lanterm");
        foreach (var key in new[] { PrivateKey.NewEd25519(), Made.Rsa(3072), PrivateKey.NewRsa(), PrivateKey.NewEcdsa(), Made.Ecdsa(384), Made.Ecdsa(521) })
            using (key)
            {
                using var phrase = Phrase("copper lantern ü");
                using Secret closed = KeyFile.WritePutty(key, "notebook", phrase), open = KeyFile.WritePutty(key, "notebook", null);
                IO.WriteAllBytes(File("closed.ppk"), closed.Bytes);
                IO.WriteAllBytes(File("open.ppk"), open.Bytes);
                Assert.Equal(key.Public.Line("notebook"), Run(tool, File("open.ppk"), "-L").Trim());
                Assert.Equal(key.Public.Line("notebook"), Run(tool, File("closed.ppk"), "-L").Trim());
                // It has to decrypt the private half for this one.
                Run(tool, File("closed.ppk"), "-O", "private-openssh-new", "-o", File("back"), "--old-passphrase", File("phrase"), "--new-passphrase", "/dev/null");
                using (var back = KeyFile.Read(IO.ReadAllBytes(File("back")))!.Open()) Assert.Equal(key.Public, back.Public);
                IO.Delete(File("back"));
            }
    }

    [Fact]
    public void A_signature_of_the_app_is_good_for_ssh_keygen()
    {
        foreach (var key in new[] { PrivateKey.NewEd25519(), Made.Rsa(3072), PrivateKey.NewEcdsa(), Made.Ecdsa(384), Made.Ecdsa(521) })
            using (key)
            {
                byte[] signature = GitSignature.Make(Text, "git", key.Public, data => key.Sign(data));
                IO.WriteAllBytes(File("text.sig"), signature);
                IO.WriteAllText(File("allowed"), $"me@example.net namespaces=\"git\" {key.Public.Line()}\n");
                Assert.Contains("Good \"git\" signature", Run("ssh-keygen", Text, "-Y", "verify", "-f", File("allowed"), "-I", "me@example.net", "-n", "git", "-s", File("text.sig")));
            }
    }

    [Fact]
    public void Broken_and_other_files_are_told_apart()
    {
        Assert.Null(KeyFile.Read("just text"u8));
        Assert.Null(KeyFile.Read(default));
        Assert.Null(KeyFile.Read("-----BEGIN CERTIFICATE-----\nAAAA\n-----END CERTIFICATE-----"u8));
        using var key = PrivateKey.NewEd25519();
        using var phrase = Phrase();
        using var file = KeyFile.Write(key, "", phrase);
        string text = Encoding.ASCII.GetString(file.Bytes);
        Assert.Equal(Reason.Damaged, Fails(() => KeyFile.Read(Encoding.ASCII.GetBytes(text[..200]))));
        Assert.Equal(Reason.Damaged, Fails(() => KeyFile.Read(Encoding.ASCII.GetBytes(text.Replace("b3BlbnNza", "!!!")))));
        Works([.. "\uFEFF"u8, .. file.Bytes], Pass, key.Public.Line());
        Works([0xFF, 0xFE, .. Encoding.Unicode.GetBytes(text)], Pass, key.Public.Line());
    }

    [Fact]
    public void Random_changes_never_crash_the_reader()
    {
        var random = new Random(1);
        using var phrase = Phrase();
        using var ed = PrivateKey.NewEd25519();
        using var ec = PrivateKey.NewEcdsa();
        using Secret one = KeyFile.Write(ed, "c", null), two = KeyFile.Write(ec, "c", null);
        foreach (byte[] good in new[] { one.Bytes.ToArray(), two.Bytes.ToArray() })
            for (int i = 0; i < 3000; i++)
            {
                byte[] bad = [.. good];
                for (int change = random.Next(1, 4); change > 0; change--) bad[random.Next(36, bad.Length - 34)] = (byte)random.Next(33, 127);
                try { using var key = KeyFile.Read(bad)?.Open(phrase); }
                catch (Problem) { }
            }
        for (int i = 0; i < 20000; i++)
        {
            byte[] bytes = Some(random.Next(0, 200));
            PublicKey.TryRead(bytes, out _);
            Assert.False(ed.Public.Verify(Text, bytes));
        }
    }

    [Fact]
    public void A_type_that_the_app_does_not_know_is_kept_but_not_used()
    {
        using var blob = new WireWriter().Text("sk-ssh-ed25519@openssh.com").Bytes(new byte[32]).Text("ssh:");
        Assert.True(PublicKey.TryRead(blob.ToArray(), out var key));
        Assert.False(key.IsKnown);
        Assert.False(key.Verify(Text, Some(80)));
    }
}
