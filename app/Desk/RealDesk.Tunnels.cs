using System.Collections.Immutable;
using System.Globalization;

namespace SshManager.Window;

/// <summary>The saved ways through a server that stay open. They run in a Linux, and WSL Manager has the same list.</summary>
public sealed partial class RealDesk
{
    // What each Linux said the last time. What is kept about this PC has only the saved ones, without what they do.
    private volatile ImmutableDictionary<string, ImmutableArray<LinuxTunnel>> tunnels = ImmutableDictionary<string, ImmutableArray<LinuxTunnel>>.Empty;
    private int isLookingAtTunnels;

    private ImmutableArray<Tunnel> MakeTunnels()
    {
        var state = State;
        var here = pc.Linuxes;
        return [.. from linux in state.Linux
                   where HereOf(here, linux) is not null
                   from one in tunnels.GetValueOrDefault(linux, state.Tunnels.GetValueOrDefault(linux, []))
                   orderby one.Name, linux
                   select new Tunnel(IdOf(linux, one.Number), one.Name, one.Kind, one.Server, one.Port, one.Goal, linux, one.StartsWithLinux, one.State == TunnelState.Runs ? one.Since?.LocalDateTime ?? DateTime.Now : null)
                   {
                       Trouble = one.State == TunnelState.Tries ? WhyOf(one.Said, one.Server, one.Port, linux) : ""
                   }];
    }

    private static string IdOf(string linux, int number) => string.Create(CultureInfo.InvariantCulture, $"tunnel {number} {linux}");
    private static int NumberOf(Tunnel tunnel) => tunnel.Id.Split(' ') is ["tunnel", var number, ..] ? int.Parse(number, CultureInfo.InvariantCulture) : 0;

    private static string WhyOf(string said, string server, int port, string linux)
    {
        if (LinuxTunnels.IsRefusedThere(said)) return T("{0} doesn't give port {1} away. Another program there uses it, or its rules forbid it.", server, port);
        if (LinuxTunnels.IsTakenHere(said)) return TakenHere(port);
        var result = AccessTest.Read(said);
        return result.Kind is Access.Unclear or Access.Opens ? T("The connection to {0} broke.", server) : WhyNotIn(result, server, linux);
    }

    private static string TakenHere(int port) => T("Port {0} is already in use. Choose another one.", port);

    /// <summary>A tunnel has nobody who could type a passphrase.</summary>
    private static string WhyNotIn(AccessResult result, string server, string linux) => result.Kind == Access.NeedsPassphrase
        ? T("The key for {0} is closed in {1}. Open it there first, on the page “On this PC”.", server, FilePlace.In(linux).Shown)
        : Sentences.Of(result, server, NameIn(result.Key.Replace('\\', '/')), FilePlace.In(linux));

    public async Task LookAtTunnels()
    {
        // The look from before is still on its way, and a Linux can need a minute.
        if (Interlocked.Exchange(ref isLookingAtTunnels, 1) == 1) return;
        try
        {
            var wanted = State.Linux;
            if (wanted.IsEmpty) return;
            var running = await DoInLinux(() => pc.RunningLinuxes(over.Token)).ConfigureAwait(false);
            foreach (string linux in wanted)
            {
                // To ask a Linux that stands still would start it.
                if (!running.Contains(LinuxName.Parts(linux).Linux, StringComparer.OrdinalIgnoreCase)) Note(linux, [.. Known(linux).Select(AtRest)]);
                else await DoInLinux(() => LookAtTunnelsIn(linux)).ConfigureAwait(false);
            }
        }
        finally { Volatile.Write(ref isLookingAtTunnels, 0); }
    }

    /// <summary>Nobody asked for this look. The next one says what this one couldn't.</summary>
    private async Task LookAtTunnelsQuietly()
    {
        try { await LookAtTunnels().ConfigureAwait(false); }
        catch (Exception error) when (error is DeskProblem or OperationCanceledException) { }
    }

    private ImmutableArray<LinuxTunnel> Known(string linux) => tunnels.GetValueOrDefault(linux, State.Tunnels.GetValueOrDefault(linux, []));
    private static LinuxTunnel AtRest(LinuxTunnel one) => one with { State = TunnelState.Stopped, Since = null, Said = "" };

    private async Task LookAtTunnelsIn(string linux)
    {
        ImmutableArray<LinuxTunnel> found = [.. LinuxTunnels.Read(await RunIn(linux, LinuxTunnels.Look()).ConfigureAwait(false))];
        // One that started together with this Linux has nobody yet who keeps it running.
        if (found.Any(one => one.State != TunnelState.Stopped)) pc.Hold(linux, LinuxTunnels.Stay);
        Note(linux, found);
    }

    private void Note(string linux, ImmutableArray<LinuxTunnel> found)
    {
        if (Known(linux).SequenceEqual(found)) return;
        tunnels = tunnels.SetItem(linux, found);
        ImmutableArray<LinuxTunnel> saved = [.. found.Select(AtRest)];
        if (!State.Tunnels.GetValueOrDefault(linux, []).SequenceEqual(saved)) Note(state => state with { Tunnels = saved.IsEmpty ? state.Tunnels.Remove(linux) : state.Tunnels.SetItem(linux, saved) });
        Show();
    }

    public async Task<Tunnel> Save(Tunnel tunnel)
    {
        ArgumentNullException.ThrowIfNull(tunnel);
        var old = Now.Tunnels.FirstOrDefault(one => one.Id == tunnel.Id);
        bool isMoved = old is not null && old.Linux != tunnel.Linux;
        int number = old is null || isMoved ? 0 : NumberOf(old);
        await Do(() => State.Linux.Contains(tunnel.Linux) ? true : throw new DeskProblem(T("Your keys don't work in {0} yet. Switch it on in the settings first.", tunnel.Linux))).ConfigureAwait(false);
        if (Entries.FirstOrDefault(entry => entry.Current.Server?.Name == tunnel.Through) is { } way && Here.HiddenIn(tunnel.Linux).Contains(way.Id))
            throw new DeskProblem(T("You took the name {0} out of {1}. Write it there again first, with “Its name in terminals”.", tunnel.Through, FilePlace.In(tunnel.Linux).Shown));
        await InLinuxOf(tunnel, async () =>
        {
            number = LinuxTunnels.ReadNumber(await RunIn(tunnel.Linux, LinuxTunnels.Save(new(number, tunnel.Name, tunnel.Kind, tunnel.Through, tunnel.Port, tunnel.Goal, tunnel.StartsWithLinux))).ConfigureAwait(false));
            await LookAtTunnelsIn(tunnel.Linux).ConfigureAwait(false);
        }).ConfigureAwait(false);
        // Only now the one in the other Linux may go.
        if (isMoved) await Remove(old!).ConfigureAwait(false);
        return Now.Tunnels.First(one => one.Id == IdOf(tunnel.Linux, number));
    }

    public Task Start(Tunnel tunnel)
    {
        ArgumentNullException.ThrowIfNull(tunnel);
        return InLinuxOf(tunnel, async () =>
        {
            // ssh itself says here which of many things is missing. A service that only tries again and again would say it nowhere.
            var login = AccessTest.ReadLinux(await RunIn(tunnel.Linux, AccessTest.Script(tunnel.Through)).ConfigureAwait(false));
            if (login.Kind != Access.Opens) throw new DeskProblem(WhyNotIn(login, tunnel.Through, tunnel.Linux));
            string? why = LinuxTunnels.WhyNot(await RunIn(tunnel.Linux, LinuxTunnels.Start(NumberOf(tunnel))).ConfigureAwait(false));
            await LookAtTunnelsIn(tunnel.Linux).ConfigureAwait(false);
            if (why is not null) throw new DeskProblem(WhyOf(why, tunnel.Through, tunnel.Port, tunnel.Linux));
        });
    }

    public Task Stop(Tunnel tunnel) => Order(tunnel, LinuxTunnels.Stop(NumberOf(tunnel)));
    public Task StartWithLinux(Tunnel tunnel, bool on) => Order(tunnel, LinuxTunnels.Mark(NumberOf(tunnel), on));
    public Task Remove(Tunnel tunnel) => Order(tunnel, LinuxTunnels.Remove(NumberOf(tunnel)));

    private Task Order(Tunnel tunnel, string script) => InLinuxOf(tunnel, async () =>
    {
        LinuxTunnels.Confirm(await RunIn(tunnel.Linux, script).ConfigureAwait(false));
        await LookAtTunnelsIn(tunnel.Linux).ConfigureAwait(false);
    });

    private Task InLinuxOf(Tunnel tunnel, Func<Task> work) => DoInLinux(async () =>
    {
        try { await work().ConfigureAwait(false); }
        catch (Problem problem) when (problem.Reason == Reason.PortTaken) { throw new DeskProblem(TakenHere(tunnel.Port), problem); }
        catch (Problem problem) when (problem.Reason == Reason.Missing)
        {
            await LookAtTunnelsIn(tunnel.Linux).ConfigureAwait(false);
            throw new DeskProblem(T("{0} isn't there any more. WSL Manager or another program took it out.", tunnel.Name), problem);
        }
    });
}
