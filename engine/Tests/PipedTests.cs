using System.Diagnostics;
using System.Text;
using IO = System.IO.File;

namespace SshManager.Tests;

/// <summary>Another program sends the password. A letter that is read wrong would lock the person out of a new vault.</summary>
public sealed class PipedTests : Samples
{
    private const string Umlaut = "grüner Leuchtturm im Süden";

    private (int Code, string Said) Create(params byte[][] sent)
    {
        var (code, said, _) = Run(["create", VaultPath], sent);
        return (code, said);
    }

    private static (int Code, string Said, string Shown) Run(string[] words, params byte[][] sent)
    {
        string own = Environment.ProcessPath!, folder = AppContext.BaseDirectory;
        bool hosted = Path.GetFileNameWithoutExtension(own).Equals("dotnet", StringComparison.OrdinalIgnoreCase);
        var start = hosted ? new ProcessStartInfo(own, [Path.Combine(folder, "sshm.dll"), .. words]) : new ProcessStartInfo(Path.Combine(folder, OperatingSystem.IsWindows() ? "sshm.exe" : "sshm"), words);
        (start.RedirectStandardInput, start.RedirectStandardOutput, start.RedirectStandardError, start.CreateNoWindow) = (true, true, true, true);
        using var program = Process.Start(start)!;
        var said = program.StandardError.ReadToEndAsync();
        var shown = program.StandardOutput.ReadToEndAsync();
        foreach (byte[] part in sent) program.StandardInput.BaseStream.Write(part);
        program.StandardInput.Close();
        Assert.True(program.WaitForExit(60_000));
        return (program.ExitCode, said.Result, shown.Result);
    }

    [Fact]
    public void It_says_its_version_and_what_it_can_do()
    {
        var (code, _, version) = Run(["--version"]);
        Assert.Equal(0, code);
        Assert.StartsWith(typeof(Vault).Assembly.GetName().Version!.ToString(3), version);
        var (help, _, usage) = Run([]);
        Assert.Equal(0, help);
        Assert.Contains($"SSH Manager {version.Trim()}, command line", usage);
        Assert.Contains("sshm serve VAULT", usage);
        Assert.Equal(2, Run(["nonsense"]).Code);
    }

    private static byte[] Twice(string words, Encoding encoding) => encoding.GetBytes(words + "\r\n" + words + "\r\n");

    [Fact]
    public void The_mark_of_Windows_PowerShell_is_no_part_of_the_password()
    {
        Assert.Equal((0, ""), Create(Encoding.UTF8.Preamble.ToArray(), Twice(Umlaut, Encoding.UTF8)));
        Open(VaultPath, Umlaut).Dispose();
    }

    [Fact]
    public void Letters_in_another_encoding_make_no_vault()
    {
        var (code, said) = Create(Twice(Umlaut, Encoding.Latin1));
        Assert.Equal(1, code);
        Assert.Contains("UTF-8", said, StringComparison.Ordinal);
        Assert.False(IO.Exists(VaultPath));
    }
}
