namespace SshManager.Window;

/// <summary>The name of one server in the ssh of one place. Every other name there stays as it is.</summary>
public sealed partial class RealDesk
{
    private ServerEntry ServerOf(Place place) => Entries.FirstOrDefault(entry => entry.Id == place.Id)?.Current.Server ?? throw new DeskProblem(T("{0} isn't in your vault any more.", place.Name));

    public async Task<NameNow> LookAtName(Place place, string linux, CancellationToken stop)
    {
        ArgumentNullException.ThrowIfNull(place);
        var server = ServerOf(place);
        if (Here.HiddenIn(linux).Contains(place.Id)) return new(linux, NameState.TakenBack, T("You took it back here"));
        string said;
        // What is still on its way into the files would look as if it were missing.
        if (linux.Length > 0) said = await DoInLinux(() => RunIn(linux, ServerName.Script(server.Name))).WaitAsync(stop).ConfigureAwait(false);
        else
        {
            await Written.WaitAsync(stop).ConfigureAwait(false);
            using var patience = CancellationTokenSource.CreateLinkedTokenSource(over.Token, stop);
            patience.CancelAfter(SshPatience);
            try { said = pc.Ssh is null ? throw new Problem(Reason.Missing, Sentences.SshOfWindows) : await pc.AskSsh(ServerName.Words(server.Name), patience.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (!over.IsCancellationRequested && !stop.IsCancellationRequested) { throw Sentences.Of(new Problem(Reason.NotReady, "ssh")); }
            catch (Exception error) when (InWords(error) is { } words) { throw words; }
        }
        var there = ServerName.Read(said, server);
        return there.Found switch
        {
            NameFound.Written => new(linux, NameState.Written, T("Written, and ssh finds {0} with it", there.Said)),
            NameFound.Missing => new(linux, NameState.Missing, T("Missing. Another program has changed the settings of ssh there")),
            NameFound.Other => new(linux, NameState.Other, T("Other settings of ssh there lead it to {0}", there.Said)),
            _ => throw new DeskProblem(T("The ssh there doesn't say what it knows: {0}", there.Said))
        };
    }

    public async Task<NameNow> SetName(Place place, string linux, bool isThere)
    {
        ArgumentNullException.ThrowIfNull(place);
        string vault = id, one = VaultHere.NameAway(place.Id, linux), name = ServerOf(place).Name;
        void Choose() => Keep(OfVault(vault, here => here with { NamesAway = isThere ? here.NamesAway.Remove(one) : here.NamesAway.Add(one) }));
        if (linux.Length == 0) await Do(async () =>
        {
            Choose();
            await Apply().ConfigureAwait(false);
            return true;
        }).ConfigureAwait(false);
        else await DoInLinux(async () =>
        {
            // ssh finds the server of a tunnel by this name.
            if (!isThere && Known(linux).FirstOrDefault(tunnel => tunnel.Server == name) is { } way) throw new DeskProblem(T("The tunnel {0} goes through this name. Remove the tunnel first.", way.Name));
            Choose();
            // Our line can be gone there although nothing changed in the vault.
            Note(state => state.LinuxDone.ContainsKey(linux) ? state with { LinuxDone = state.LinuxDone.SetItem(linux, "") } : state);
            if (WhatIsWanted() is { } wanted && HereOf(pc.Linuxes, linux) is { } there) await BringTo(linux, there.Id, wanted).ConfigureAwait(false);
        }).ConfigureAwait(false);
        return await LookAtName(place, linux, CancellationToken.None).ConfigureAwait(false);
    }
}
