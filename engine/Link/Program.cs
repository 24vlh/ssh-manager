using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading.Tasks;

namespace SshManager.Link
{
    /// <summary>
    /// Leads programs that can't use a Windows pipe to the app. It lies beside the files that the app writes for ssh and holds no secret.
    /// <code>ssh-link.exe linux NAME</code> carries bytes between a program in that Linux and the pipe. It starts at each login from Linux, so it has to be quick.
    /// <code>ssh-link.exe -Y …</code> is what Git calls to sign or to check a signature. ssh-keygen does the work and gets the pipe as its agent.
    /// </summary>
    internal static class Program
    {
        private const int Mistyped = 2, NobodyThere = 3, OtherAccount = 4, Refused = 5;

        private static int Main(string[] words)
        {
            string name = PipeName();
            if (words.Length > 0 && words[0] == "-Y") return Sign(name);
            if (words.Length != 2 || words[0] != "linux") return Mistyped;
            return name == null ? NobodyThere : Bridge(name, words[1]);
        }

        // The app writes the address anew at each start. A name of another kind isn't ours.
        private static string PipeName()
        {
            const string start = "//./pipe/jsy-ssh-manager-";
            try
            {
                string address = File.ReadAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "agent")).Trim();
                return address.StartsWith(start, StringComparison.Ordinal) && address.Length <= 100 && address.IndexOf('/', start.Length) < 0 ? address.Substring("//./pipe/".Length) : null;
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { return null; }
        }

        private static int Sign(string name)
        {
            string tool = Path.Combine(Environment.SystemDirectory, "OpenSSH", "ssh-keygen.exe");
            if (!File.Exists(tool)) { Console.Error.WriteLine("SSH Manager: the OpenSSH client of Windows is not installed."); return Mistyped; }
            // Input, output and the console stay the ones that Git gave.
            var start = new ProcessStartInfo(tool, CommandLine.AfterProgram(Environment.CommandLine)) { UseShellExecute = false };
            // Without the app ssh-keygen says that it finds no agent. The agent of Windows must not sign in its place.
            start.EnvironmentVariables["SSH_AUTH_SOCK"] = @"\\.\pipe\" + (name ?? "jsy-ssh-manager-off");
            using (var run = Process.Start(start))
            {
                run.WaitForExit();
                return run.ExitCode;
            }
        }

        private static int Bridge(string name, string linux)
        {
            // Whoever answers learns nothing about this account and can't act in its name.
            using (var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Anonymous))
            {
                try { pipe.Connect(2000); }
                catch (Exception error) when (error is TimeoutException || error is IOException || error is UnauthorizedAccessException) { return NobodyThere; }
                // Every account can open a pipe with a name that it saw in the list. The owner of the pipe can't be made up.
                using (var me = WindowsIdentity.GetCurrent())
                    if (!me.User.Equals(pipe.GetAccessControl().GetOwner(typeof(SecurityIdentifier)))) return OtherAccount;
                if (!SaysWho(pipe, linux)) return Refused;
                // ssh closes its side when it has all answers. The app closes the pipe when it ends. Either one is the end.
                Task.WhenAny(Carry(Console.OpenStandardInput(), pipe), Carry(pipe, Console.OpenStandardOutput())).GetAwaiter().GetResult();
                return 0;
            }
        }

        // The first message names the Linux. The app answers with one byte: 6 means that this Linux is connected.
        private static bool SaysWho(Stream pipe, string linux)
        {
            byte[] kind = Encoding.ASCII.GetBytes("linux@jsy-ssh-manager"), name = Encoding.UTF8.GetBytes(linux);
            using (var message = new MemoryStream())
            {
                Number(message, 1 + 4 + kind.Length + 4 + name.Length);
                message.WriteByte(27);
                Number(message, kind.Length); message.Write(kind, 0, kind.Length);
                Number(message, name.Length); message.Write(name, 0, name.Length);
                byte[] answer = new byte[5];
                try
                {
                    pipe.Write(message.ToArray(), 0, (int)message.Length);
                    pipe.Flush();
                    for (int have = 0, more; have < answer.Length; have += more)
                        if ((more = pipe.Read(answer, have, answer.Length - have)) == 0) return false;
                }
                catch (IOException) { return false; }
                return answer[3] == 1 && answer[4] == 6;
            }
        }

        private static void Number(Stream to, int value)
        {
            for (int shift = 24; shift >= 0; shift -= 8) to.WriteByte((byte)(value >> shift));
        }

        private static async Task Carry(Stream from, Stream to)
        {
            // Reading from a console or a Linux program can't be done without holding a thread.
            await Task.Yield();
            var bytes = new byte[32 * 1024];
            try
            {
                for (int count; (count = await from.ReadAsync(bytes, 0, bytes.Length).ConfigureAwait(false)) > 0;)
                {
                    await to.WriteAsync(bytes, 0, count).ConfigureAwait(false);
                    await to.FlushAsync().ConfigureAwait(false);
                }
            }
            catch (Exception error) when (error is IOException || error is ObjectDisposedException) { }
        }
    }
}
