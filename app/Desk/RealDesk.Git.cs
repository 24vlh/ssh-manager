using System.Collections.Immutable;
using System.Text;

namespace SshManager.Window;

public sealed partial class RealDesk
{
    // ---- Does Git really sign?

    private const string Trial = "ssh-manager-trial-";

    /// <summary>
    /// The settings can be right and the commit is unsigned all the same, because the person has a setting of their own in between. So the real Git makes a commit in a
    /// small repository, with nothing on its command line that changes how it signs, and then says itself who signed.
    /// </summary>
    public async Task<SignedNow> TrySigning(string folder, CancellationToken stop, string linux = "")
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(linux);
        _ = Open();
        if (linux.Length > 0) return await TrySigningIn(linux, stop).ConfigureAwait(false);
        if (!State.Git || pc.Git is null) throw new DeskProblem(T("Git on this PC doesn't ask SSH Manager yet. Switch it on in the settings."));
        string site = Here.Folders.FirstOrDefault(own => PcState.IsSame(own.Folder, folder))?.Site ?? "";
        string wanted = folder.Length > 0 ? Entries.FirstOrDefault(entry => entry.Id == site)?.Current.Server?.Key ?? "" : Here.SignsWith;
        if (wanted.Length == 0) throw new DeskProblem(folder.Length > 0 ? T("This folder has no account of its own.") : T("Choose a key for your commits first."));
        if (folder.Length > 0 && !Directory.Exists(folder)) throw new DeskProblem(T("The folder {0} isn't there. Make it first.", folder));
        // What was chosen a moment ago may still be on its way into the settings of Git.
        await Settled.ConfigureAwait(false);
        string at = Path.Combine(folder.Length > 0 ? folder : Path.GetTempPath(), Trial + Guid.NewGuid().ToString("N")[..12]);
        try
        {
            return await OnTheWay(async () =>
            {
                Directory.CreateDirectory(at);
                async Task<string> Git(params string[] words)
                {
                    var (code, said) = await pc.AskGit(at, words, stop).ConfigureAwait(false);
                    return code == 0 ? said.Trim() : throw new DeskProblem(T("Git couldn't do it. It says: {0}", said.Trim() is { Length: > 0 } words1 ? words1.Split('\n')[^1].Trim() : Number(code)));
                }
                // Neither a template nor a hook of the person has anything to do here.
                await Git("init", "-q", "--template=").ConfigureAwait(false);
                var (_, who) = await pc.AskGit(at, ["config", "user.email"], stop).ConfigureAwait(false);
                if (who.Trim().Length == 0) throw new DeskProblem(T("Git doesn't know your name and your email address yet. Your own commits would fail too."));
                await Git("-c", "core.hooksPath=.git/none", "commit", "-q", "--allow-empty", "-m", "A trial of SSH Manager").ConfigureAwait(false);
                string[] found = (await Git("log", "-1", "--format=%G?%n%GF%n%an%n%ae").ConfigureAwait(false)).Split('\n');
                return WhoSigned(found, wanted, "Git");
            }).ConfigureAwait(false);
        }
        finally { Drop(at); }
    }

    /// <param name="found">The four lines that Git says about the commit: whether the signature counts, its key, the name and the address.</param>
    private SignedNow WhoSigned(string[] found, string wanted, string where)
    {
        string of = found.Length > 3 ? found[1].Trim() : "";
        var entry = Entries.FirstOrDefault(own => own.Current.Key is { } key && KeyIn(key.Public)?.Fingerprint == of);
        if (found[0].Trim() == "N" || of.Length == 0) throw new DeskProblem(T("Git made the commit without a signature. One of your own settings switches it off or signs in another way."));
        if (entry?.Id != wanted) throw new DeskProblem(T("Git signed with another key: {0}", entry?.Current.Key!.Name ?? of));
        if (found[0].Trim() != "G") throw new DeskProblem(T("Git signed, but it doesn't count the signature as yours."));
        NoteUse(entry, null, where);
        return new SignedNow(found[2].Trim(), found[3].Trim(), entry.Current.Key!.Name);
    }

    /// <summary>The same by the Git of a Linux. It has settings, a name and an address of its own, so what works in Windows proves nothing there.</summary>
    private async Task<SignedNow> TrySigningIn(string linux, CancellationToken stop)
    {
        string shown = new LinuxNow(linux, true).Shown;
        if (!State.Linux.Contains(linux)) throw new DeskProblem(T("{0} doesn't use the keys of SSH Manager yet. Switch it on first.", shown));
        string wanted = Here.SignsWith;
        if (wanted.Length == 0) throw new DeskProblem(T("Choose a key for your commits first."));
        await Settled.ConfigureAwait(false);
        return await OnTheWay(async () =>
        {
            // The person may be asked in the window of the app first, so this waits longer than any other script.
            using var script = new Secret(Encoding.UTF8.GetBytes(LinuxSetup.TrySigning()));
            using var patience = CancellationTokenSource.CreateLinkedTokenSource(stop, over.Token);
            patience.CancelAfter(LinuxPatience * 3);
            string[] found;
            try
            {
                var (code, said) = await pc.InLinux(linux, script, patience.Token).ConfigureAwait(false);
                using (said) found = code == 0 ? Encoding.UTF8.GetString(said.Bytes).Split('\n') : throw new Problem(Reason.CannotRead, linux);
            }
            catch (OperationCanceledException) when (!stop.IsCancellationRequested && !over.IsCancellationRequested) { throw new Problem(Reason.NotReady, linux); }
            return found[0] switch
            {
                "made" => WhoSigned(found[1..], wanted, T("Git in {0}", shown)),
                "none" => throw new DeskProblem(T("Git isn't installed in {0}.", shown)),
                "nobody" => throw new DeskProblem(T("Git in {0} doesn't know your name and your email address yet. Your own commits would fail too.", shown)),
                "old" => throw new DeskProblem(T("Git in {0} can't sign with this key. It takes Git 2.34 and OpenSSH 8.0 or newer.", shown)),
                "failed" => throw new DeskProblem(T("Git couldn't do it. It says: {0}", found.ElementAtOrDefault(1)?.Trim() ?? "")),
                _ => throw new Problem(Reason.CannotRead, linux)
            };
        }).ConfigureAwait(false);
    }

    /// <summary>Only the repository that we made ourselves. Git protects its objects from writing, and Windows deletes no such file.</summary>
    private static void Drop(string at)
    {
        try
        {
            if (!Directory.Exists(at)) return;
            foreach (string file in Directory.EnumerateFiles(at, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(at, true);
        }
        // A scanner can hold a file. It is an empty repository, and its name says whose it is.
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    // ---- What the switches write

    public ImmutableArray<PcChange> WhatChanges
    {
        get
        {
            string ssh = pc.SshFolder, ours = Path.GetDirectoryName(Setup.Servers)!;
            string back = T("Everything else in it stays as it is, and without the switch the line goes again.");
            var all = new List<PcChange>
            {
                new("Windows", Path.Combine(ssh, "config"), T("One line at the top: {0}", SshConfigWriter.IncludeLine) + "\n" + back),
                new("Windows", ours, T("Files of our own: your servers, their keys and the public halves of yours. No private key is among them."))
            };
            if (pc.Git is not null)
                all.Add(new("Git", T("The settings of Git for your account"), T("Our values for {0}. What you had there before comes back without the switch.", string.Join(", ", GitSetup.Names)) + (Here.Folders.IsEmpty ? "" : "\n" + T("One entry for each folder with an account of its own."))));
            if (pc.Linuxes.Count > 0)
            {
                all.Add(new("Linux", "~/.ssh/config", T("One line at the top: {0}", SshConfigWriter.IncludeLine) + "\n" + back));
                all.Add(new("Linux", "~/.ssh/" + SshConfigWriter.Folder, T("The same files as in Windows, for this login alone.")));
                all.Add(new("Linux", "~/.gitconfig", T("One line at its end leads to our settings for Git.") + "\n" + back));
                all.Add(new("Linux", "~/.config/systemd/user", T("Two small files that connect this Linux with SSH Manager. They run only while something asks for a key.")));
            }
            return [.. all];
        }
    }
}
