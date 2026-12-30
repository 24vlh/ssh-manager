using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.Versioning;
using IO = System.IO.File;

namespace SshManager.Tests;

/// <summary>The pipe of Windows with the tools of Windows.</summary>
[SupportedOSPlatform("windows")]
public sealed class PipeTests : Samples, IAgentOwner
{
    private readonly PrivateKey key = PrivateKey.NewEd25519();
    private readonly List<AgentUse> uses = [];
    private readonly Vault? vault;

    public AgentView View => AgentView.Of(vault!.Entries, [vault.Entries.First().Id]);
    Vault? IAgentOwner.Vault => vault;
    public bool IsPaused => false;
    Task<bool> IAgentOwner.Unlock(Judgement what, AgentClient client, CancellationToken stop) => Task.FromResult(false);
    Task<AgentAnswer> IAgentOwner.Ask(Judgement what, AgentClient client, CancellationToken stop) => Task.FromResult(AgentAnswer.Once);
    Task<Secret?> IAgentOwner.AskPassphrase(Judgement what, AgentClient client, bool wasWrong, CancellationToken stop) => Task.FromResult<Secret?>(null);
    void IAgentOwner.Used(AgentUse use) { lock (uses) uses.Add(use); }
    void IAgentOwner.Missed(NoKeyFits what) { }

    public PipeTests()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows has this pipe.");
        vault = Create(VaultPath);
        using var file = KeyFile.Write(key, "", null);
        vault.Change(draft => draft.Add(new KeyEntry { Name = "pipe key", Public = key.Public.Base64, PrivateFile = Stored(draft, "id_pipe", file.Bytes.ToArray()) }));
    }

    private static (int Code, string Said) Run(string tool, string address, params string[] arguments)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "OpenSSH", tool), arguments) { RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        start.Environment["SSH_AUTH_SOCK"] = address.Replace('/', '\\');
        using var run = Process.Start(start)!;
        string said = run.StandardOutput.ReadToEnd() + run.StandardError.ReadToEnd();
        run.WaitForExit();
        return (run.ExitCode, said);
    }

    [Fact]
    public void The_folder_of_another_program_is_known_also_with_letters_of_other_languages()
    {
        string place = Directory.CreateDirectory(File("Proiecte și cod 工作")).FullName;
        using var other = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/d /k") { WorkingDirectory = place, RedirectStandardInput = true, RedirectStandardOutput = true, CreateNoWindow = true })!;
        try
        {
            Assert.Equal(place, ClientProgram.FolderOf((uint)other.Id));
            // A program can go somewhere else while it runs.
            other.StandardInput.WriteLine("cd ..");
            for (int i = 0; i < 50 && ClientProgram.FolderOf((uint)other.Id) == place; i++) Thread.Sleep(50);
            Assert.Equal(Path.GetDirectoryName(place), ClientProgram.FolderOf((uint)other.Id));
        }
        finally { other.Kill(true); other.WaitForExit(); }
        Assert.Equal("", ClientProgram.FolderOf((uint)other.Id));
    }

    [Fact]
    public async Task The_end_of_another_program_is_known_and_one_that_goes_on_has_none()
    {
        var stop = TestContext.Current.CancellationToken;
        using var other = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/d /k") { RedirectStandardInput = true, RedirectStandardOutput = true, CreateNoWindow = true })!;
        using var held = ClientProgram.Hold((uint)other.Id)!;
        Assert.Null(await ClientProgram.EndOf(held, stop));
        other.StandardInput.WriteLine("exit 255");
        Assert.Equal(255, await ClientProgram.EndOf(held, stop));
        other.WaitForExit();
        Assert.Equal(255, await ClientProgram.EndOf(held, stop));
    }

    [Fact]
    public async Task The_tools_of_Windows_find_the_keys_and_sign()
    {
        await using var pipe = new AgentPipe(new Agent(this), AgentPipe.NewName());
        pipe.Start();
        var (code, said) = Run("ssh-add.exe", pipe.Address, "-l");
        Assert.True(code == 0, said);
        Assert.Contains(key.Public.Fingerprint + " pipe key", said);
        IO.WriteAllText(File("k.pub"), key.Public.Line());
        IO.WriteAllText(File("text"), "a commit");
        (code, said) = Run("ssh-keygen.exe", pipe.Address, "-Y", "sign", "-n", "git", "-f", File("k.pub"), File("text"));
        Assert.True(code == 0, said);
        Assert.NotEqual(0, Run("ssh-keygen.exe", pipe.Address, "-Y", "sign", "-n", "file", "-f", File("k.pub"), File("k.pub")).Code);
        lock (uses)
        {
            Assert.True(uses[0].WasSigned);
            Assert.False(uses[^1].WasSigned);
            Assert.Equal("Windows", uses[0].Client.Place);
            // The tool runs where this test runs.
            Assert.Equal(Environment.CurrentDirectory.TrimEnd('\\'), uses[0].Client.Folder);
            Assert.False(uses[0].Client.TellsForwarding);
            Console.WriteLine($"Program at the pipe: {uses[0].Client.Program}");
        }
    }

    /// <summary>Windows can refuse a new instance for a moment. The app then goes on by itself, and not only after its next start.</summary>
    [Fact]
    public async Task The_pipe_goes_on_after_Windows_has_refused_it_once()
    {
        int opened = 0;
        await using var pipe = new AgentPipe(new Agent(this), AgentPipe.NewName()) { Opening = () => { if (Interlocked.Increment(ref opened) is 2 or 3) throw new IOException("no memory"); } };
        pipe.Start();
        for (int time = 0; time < 3; time++)
        {
            var (code, said) = Run("ssh-add.exe", pipe.Address, "-l");
            // While none is there, the tool finds nothing. That is over after a moment.
            for (int tries = 0; code != 0 && tries < 50; tries++) { await Task.Delay(100, TestContext.Current.CancellationToken); (code, said) = Run("ssh-add.exe", pipe.Address, "-l"); }
            Assert.True(code == 0, said);
        }
        Assert.True(opened > 4);
    }

    [Fact]
    public async Task The_name_can_only_be_held_once_and_is_free_again_afterwards()
    {
        string name = AgentPipe.NewName();
        await using (var pipe = new AgentPipe(new Agent(this), name))
        {
            pipe.Start();
            await using var second = new AgentPipe(new Agent(this), name);
            Assert.Equal(Reason.InUse, Fails(second.Start));
            Assert.ThrowsAny<Exception>(() => new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.FirstPipeInstance).Dispose());
        }
        await using var third = new AgentPipe(new Agent(this), name);
        third.Start();
    }

    [Fact]
    public async Task Many_programs_at_once_are_served_and_silent_ones_block_nobody()
    {
        await using var pipe = new AgentPipe(new Agent(this), AgentPipe.NewName());
        pipe.Start();
        string name = pipe.Address["//./pipe/".Length..];
        var silent = Enumerable.Range(0, 20).Select(_ => new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous)).ToArray();
        foreach (var one in silent) await one.ConnectAsync(5000);
        var asked = Enumerable.Range(0, 60).Select(async _ =>
        {
            await using var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
            await client.ConnectAsync(20000);
            await client.WriteAsync(new byte[] { 0, 0, 0, 1, 11 });
            byte[] head = new byte[5];
            await client.ReadExactlyAsync(head);
            return head[4];
        });
        Assert.All(await Task.WhenAll(asked), type => Assert.Equal(12, type));
        foreach (var one in silent) await one.DisposeAsync();
    }

    [Fact]
    public void A_private_file_is_good_for_the_ssh_of_Windows_at_once()
    {
        string folder = Directory.CreateDirectory(File("out")).FullName;
        KeyExport.Write(vault!, vault!.Entries.First().Current.Key!, folder);
        var (code, said) = Run("ssh-keygen.exe", "", "-y", "-P", "", "-f", Path.Combine(folder, "id_pipe"));
        Assert.True(code == 0, said);
        Assert.StartsWith(key.Public.Line(), said);
        var rights = new FileInfo(Path.Combine(folder, "id_pipe")).GetAccessControl().GetAccessRules(true, true, typeof(System.Security.Principal.SecurityIdentifier));
        Assert.Equal(2, rights.Count);
    }
}
