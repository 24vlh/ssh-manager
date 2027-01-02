using System.Globalization;
using System.Text;

namespace SshManager;

/// <summary>What a tunnel is for. ssh calls them local, remote and dynamic.</summary>
public enum TunnelKind
{
    /// <summary>A port here leads to something that the server sees.</summary>
    ToThere,
    /// <summary>A port on the server leads to something here.</summary>
    FromHere,
    /// <summary>A SOCKS proxy for the browser.</summary>
    Browse
}

public enum TunnelState { Stopped, Runs, Tries }

/// <summary>A saved way through a server that stays open for other programs. It runs in a login of a Linux.</summary>
/// <param name="Number">Its number in the list there, or 0 for a new one.</param>
/// <param name="Server">The name with which ssh there finds the server.</param>
/// <param name="Port">Where it begins: here, or on the server with <see cref="TunnelKind.FromHere"/>.</param>
/// <param name="Goal">Where it ends, for example "db.internal:5432". Empty with <see cref="TunnelKind.Browse"/>.</param>
/// <param name="StartsWithLinux">It starts by itself whenever this Linux starts.</param>
public sealed record LinuxTunnel(int Number, string Name, TunnelKind Kind, string Server, int Port, string Goal, bool StartsWithLinux)
{
    public TunnelState State { get; init; }
    public DateTimeOffset? Since { get; init; }
    /// <summary>The last words of ssh while it has no connection.</summary>
    public string Said { get; init; } = "";

    /// <summary>The goal is an address and a port.</summary>
    public static bool IsGoal(string text) => text.LastIndexOf(':') is > 0 and var colon && HostRules.IsAddress(text[..colon].Trim('[', ']')) && int.TryParse(text.AsSpan(colon + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int port) && HostRules.IsPort(port);
}

/// <summary>
/// The tunnels of a login in a Linux. The list is the one of WSL Manager too, so both show the same: one line for each, with tabs, in "~/.ssh/jsy-linux/tunnels". systemd keeps them, as "jsy-tunnel@NUMBER".
/// When WSL Manager is there, its service runs them. Otherwise ours does, and it makes way for the other one.
/// </summary>
public static class LinuxTunnels
{
    private const string End = "SSH_MANAGER_END";

    private const string Begin = """
        main() {
        set -u
        umask 077
        export LC_ALL=C
        export XDG_RUNTIME_DIR="/run/user/$(id -u)"
        ssh="$HOME/.ssh"
        dir="$ssh/
        """ + SshConfigWriter.Folder + """
        "
        list="$ssh/jsy-linux/tunnels"
        units="$HOME/.config/systemd/user"
        unit="$units/jsy-tunnel@.service"
        tab=$(printf '\t')
        no() { printf 'no %s\n' "$1"; echo end; exit 0; }
        in64() { base64 | tr -d '\n'; }
        rows() { [ ! -f "$list" ] || awk -F '\t' 'NF == 7 && $1 ~ /^[0-9]+$/' "$list"; }
        row_of() { rows | awk -F '\t' -v n="$1" '$1 == n'; }
        listens() { cat /proc/net/tcp /proc/net/tcp6 2> /dev/null | awk -v p="$(printf ':%04X' "$1")\$" '$4 == "0A" && $2 ~ p { f = 1 } END { exit !f }'; }
        # Only an ssh that lives and, for a port here, listens has a connection.
        state_of() {
            found=$(systemctl --user show "jsy-tunnel@$1.service" -p ActiveState -p SubState -p ExecMainStartTimestamp 2> /dev/null)
            case $found in
                *SubState=running*) if [ "$2" = remote ] || listens "$3"; then is=runs; else is=tries; fi ;;
                *ActiveState=activating*) is=tries ;;
                *) is=stopped ;;
            esac
            since=$(printf '%s\n' "$found" | sed -n 's/^ExecMainStartTimestamp=//p')
            if [ -n "$since" ]; then since=$(date -d "$since" +%s 2> /dev/null || true); fi
        }
        said_of() { journalctl --user -u "jsy-tunnel@$1.service" -n 6 -o cat --no-pager 2> /dev/null | head -c 4096 | in64; }
        need_session() { systemctl --user show-environment > /dev/null 2>&1 || no NoSystemd; }

        """;

    private const string Finish = "\necho end\n}\nmain\n";

    private const string Runner = """
        #!/bin/sh
        # Written by SSH Manager. It runs one saved tunnel, until it is stopped or the connection breaks.
        tab=$(printf '\t')
        IFS=$tab read -r number name kind server port goal start << LINE
        $(awk -F '\t' -v n="$1" '$1 == n' "$HOME/.ssh/jsy-linux/tunnels")
        LINE
        case $kind in
            local) set -- -L "127.0.0.1:$port:$goal" ;;
            remote) set -- -R "$port:$goal" ;;
            socks) set -- -D "127.0.0.1:$port" ;;
            *) exit 3 ;;
        esac
        exec ssh -N -T -o BatchMode=yes -o StrictHostKeyChecking=yes -o ExitOnForwardFailure=yes -o ConnectTimeout=15 -o ServerAliveInterval=20 -o ServerAliveCountMax=3 -o ControlPath=none "$@" -- "$server"

        """;

    private const string Unit = "# Written by SSH Manager.\n[Unit]\nDescription=SSH tunnel %i\nStartLimitIntervalSec=0\n\n[Service]\nExecStart=/bin/sh %h/.ssh/" + SshConfigWriter.Folder + "/tunnel %i\nRestart=always\nRestartSec=10\n\n[Install]\nWantedBy=default.target\n";

    /// <summary>Our service, unless the one of WSL Manager is there. It stands in the script that turns a Linux on, and in front of every change of a tunnel.</summary>
    internal const string MakeService = """
        if [ ! -f "$unit" ] || grep -q '^# Written by SSH Manager' "$unit"; then
            mkdir -p "$dir"
            for one in .config .config/systemd .config/systemd/user; do
                if [ ! -d "$HOME/$one" ]; then mkdir "$HOME/$one"; echo "$one" >> "$dir/made"; fi
            done
            cat > "$dir/tunnel" << 'SSH_MANAGER_END'

        """ + Runner + "SSH_MANAGER_END\ncat > \"$unit\" << 'SSH_MANAGER_END'\n" + Unit + "SSH_MANAGER_END\nsystemctl --user daemon-reload 2> /dev/null || true\nfi\n";

    /// <summary>WSL stops a Linux that nobody uses after some seconds, and a service of systemd is no use for it. So a program of Windows keeps this script running, see <see cref="Stay"/>. It ends by itself when no tunnel is on any more.</summary>
    private const string MakeStay = """
        mkdir -p "$dir"
        cat > "$dir/stay" << 'SSH_MANAGER_END'
        #!/bin/sh
        # Written by SSH Manager. While it runs, WSL doesn't stop this Linux. It ends after the last tunnel.
        main() {
            export XDG_RUNTIME_DIR="/run/user/$(id -u)"
            # One is enough.
            if command -v flock > /dev/null 2>&1; then exec 9> "${HOME}/.ssh/jsy-ssh-manager/stays"; flock -n 9 || exit 0; fi
            while [ -n "$(systemctl --user list-units --plain --no-legend --state=active,activating 'jsy-tunnel@*' 2> /dev/null)" ]; do sleep "${JSY_PAUSE:-20}"; done
        }
        main
        SSH_MANAGER_END

        """;

    /// <summary>The words for a shell in the home of the login. It goes on for as long as a tunnel is on.</summary>
    public const string Stay = ".ssh/" + SshConfigWriter.Folder + "/stay";

    /// <summary>A Linux that is on again runs the tunnels again that start by themselves. One that runs by itself already is left alone, so a tunnel that the person stopped stays so.</summary>
    internal const string TakeUp = "unit=\"$units/jsy-tunnel@.service\"\nif [ -s \"$ssh/jsy-linux/tunnels\" ]; then\nif [ ! -f \"$unit\" ]; then\n" + MakeService + MakeStay + """
        fi
        awk -F '\t' 'NF == 7 && $7 == "on" && $1 ~ /^[0-9]+$/ { print $1 }' "$ssh/jsy-linux/tunnels" | while read -r number; do
            systemctl --user is-enabled --quiet "jsy-tunnel@$number.service" 2> /dev/null < /dev/null || systemctl --user enable --now "jsy-tunnel@$number.service" > /dev/null 2>&1 < /dev/null || true
        done
        fi

        """;

    /// <summary>Without our lines ssh doesn't find the servers, so the tunnels end. Their list stays, because the person made it. Where WSL Manager runs them, only those end that lead through a server of ours.</summary>
    internal const string LetGo = """
        unit="$units/jsy-tunnel@.service"
        if [ -f "$unit" ] && grep -q '^# Written by SSH Manager' "$unit"; then
            if [ -f "$ssh/jsy-linux/tunnels" ]; then awk -F '\t' '$1 ~ /^[0-9]+$/ { print $1 }' "$ssh/jsy-linux/tunnels" | while read -r number; do systemctl --user disable --now "jsy-tunnel@$number.service" > /dev/null 2>&1 < /dev/null || true; done; fi
            rm -f "$unit"
        elif [ -s "$ssh/jsy-linux/tunnels" ] && [ -f "$dir/config" ]; then
            {
                awk '$1 == "Host" { for (i = 2; i <= NF; i++) print "ours\t" $i }' "$dir/config"
                if [ -f "$ssh/jsy-linux/servers" ]; then awk -F '\t' '{ print "theirs\t" $1 }' "$ssh/jsy-linux/servers"; fi
                cat "$ssh/jsy-linux/tunnels"
            } | awk -F '\t' 'NF == 2 && $1 == "ours" { ours[$2] = 1 } NF == 2 && $1 == "theirs" { delete ours[$2] } NF == 7 && $1 ~ /^[0-9]+$/ && ($4 in ours) { print $1 }' |
                while read -r number; do systemctl --user disable --now "jsy-tunnel@$number.service" > /dev/null 2>&1 < /dev/null || true; done
        fi
        rm -f "$dir/tunnel" "$dir/stay" "$dir/stays"

        """;

    /// <summary>The script that tells which tunnels are saved and what each of them does now.</summary>
    public static string Look() => Begin + """
        rows | while IFS= read -r row; do
            IFS=$tab read -r number name kind server port goal start << LINE
        $row
        LINE
            state_of "$number" "$kind" "$port"
            said=-
            if [ "$is" = tries ]; then said=$(said_of "$number"); fi
            printf 'tunnel %s %s %s %s\n' "$(printf '%s' "$row" | in64)" "$is" "${since:--}" "${said:--}"
        done
        """ + Finish;

    /// <summary>The answer to <see cref="Look"/>.</summary>
    public static IReadOnlyList<LinuxTunnel> Read(string said)
    {
        var found = new List<LinuxTunnel>();
        foreach (string[] line in Lines(said))
        {
            if (line is not ["tunnel", var row, var state, var since, var words]) continue;
            string[] parts = Text(row).Split('\t');
            // A line that somebody wrote by hand and that says nothing we know is left alone.
            if (parts.Length != 7 || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int number) || !int.TryParse(parts[4], NumberStyles.None, CultureInfo.InvariantCulture, out int port)) continue;
            if (parts[2] switch { "local" => TunnelKind.ToThere, "remote" => TunnelKind.FromHere, "socks" => TunnelKind.Browse, _ => (TunnelKind?)null } is not { } kind) continue;
            found.Add(new(number, parts[1], kind, parts[3], port, kind == TunnelKind.Browse ? "" : parts[5], parts[6] == "on")
            {
                State = state switch { "runs" => TunnelState.Runs, "tries" => TunnelState.Tries, _ => TunnelState.Stopped },
                Since = state == "runs" && long.TryParse(since, NumberStyles.None, CultureInfo.InvariantCulture, out long seconds) ? DateTimeOffset.FromUnixTimeSeconds(seconds) : null,
                Said = words == "-" ? "" : Text(words)
            });
        }
        return found;
    }

    /// <summary>The script that saves a tunnel. One that runs ends, because it would go on as it was. With the number 0 it gets the next free one.</summary>
    public static string Save(LinuxTunnel tunnel)
    {
        ArgumentNullException.ThrowIfNull(tunnel);
        if (tunnel.Name.Length is 0 or > 100 || tunnel.Name.Any(char.IsControl) || tunnel.Name == End) throw new Problem(Reason.NameNotAllowed, tunnel.Name);
        if (!HostRules.IsName(tunnel.Server) && !HostRules.IsAddress(tunnel.Server)) throw new Problem(Reason.NameNotAllowed, tunnel.Server);
        if (!HostRules.IsPort(tunnel.Port) || tunnel.Kind != TunnelKind.Browse && !LinuxTunnel.IsGoal(tunnel.Goal)) throw new Problem(Reason.NameNotAllowed, tunnel.Goal);
        string kind = tunnel.Kind switch { TunnelKind.ToThere => "local", TunnelKind.FromHere => "remote", _ => "socks" };
        string rest = string.Join('\t', tunnel.Name, kind, tunnel.Server, tunnel.Port.ToString(CultureInfo.InvariantCulture), tunnel.Kind == TunnelKind.Browse ? "-" : tunnel.Goal, tunnel.StartsWithLinux ? "on" : "off");
        return Begin + "need_session\n" + MakeService + string.Create(CultureInfo.InvariantCulture, $$"""
            number={{tunnel.Number}}
            [ "$number" = 0 ] || [ -n "$(row_of "$number")" ] || no Missing
            rest=$(cat << '{{End}}'
            {{rest}}
            {{End}}
            )
            [ -z "$(rows | awk -F '\t' -v n="$number" -v k={{kind}} -v s='{{tunnel.Server}}' -v p={{tunnel.Port}} '$1 != n && $5 == p && (k == "remote" ? $3 == "remote" && $4 == s : $3 != "remote")')" ] || no PortTaken
            if [ "$number" = 0 ]; then number=$(rows | awk -F '\t' '$1 > m { m = $1 } END { print m + 1 }'); else systemctl --user stop "jsy-tunnel@$number.service" > /dev/null 2>&1; fi
            mkdir -p "$ssh/jsy-linux" || no CannotWrite
            { [ ! -f "$list" ] || awk -F '\t' -v n="$number" '$1 != n' "$list"; printf '%s\t%s\n' "$number" "$rest"; } > "$list.ssh-manager-new" && mv -f "$list.ssh-manager-new" "$list" || no CannotWrite
            systemctl --user {{(tunnel.StartsWithLinux ? "enable" : "disable")}} "jsy-tunnel@$number.service" > /dev/null 2>&1
            printf 'number %s\n' "$number"
            """) + Finish;
    }

    /// <summary>The number that the tunnel has now.</summary>
    public static int ReadNumber(string said) =>
        Lines(said).FirstOrDefault(line => line is ["number", _]) is [_, var number] && int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out int found) ? found : throw new Problem(Reason.CannotRead, "Linux");

    /// <summary>The script that starts it and waits until it has a connection. Without one it ends again, and the answer has the words of ssh. Whether the server lets somebody in is asked before, see <see cref="AccessTest"/>.</summary>
    public static string Start(int number) => Begin + string.Create(CultureInfo.InvariantCulture, $$"""
        need_session
        row=$(row_of {{number}})
        [ -n "$row" ] || no Missing
        IFS=$tab read -r number name kind server port goal start << LINE
        $row
        LINE
        state_of "$number" "$kind" "$port"

        """) + MakeStay + """
        if [ "$is" = stopped ]; then
            [ "$kind" = remote ] || ! listens "$port" || no PortTaken

        """ + MakeService + """
            systemctl --user start "jsy-tunnel@$number.service" > /dev/null 2>&1
            # A port on the server shows nothing here. ssh ends within this time when it can't have it.
            if [ "$kind" = remote ]; then sleep 3; fi
            tries=0
            while state_of "$number" "$kind" "$port"; [ "$is" != runs ] && [ "$tries" -lt 75 ]; do
                case $found in *SubState=auto-restart*) break ;; esac
                tries=$((tries + 1)); sleep 0.2
            done
            if [ "$is" != runs ]; then
                said=$(said_of "$number")
                systemctl --user stop "jsy-tunnel@$number.service" > /dev/null 2>&1
                printf 'failed %s\n' "$said"
            fi
        fi
        """ + Finish;

    /// <summary>Null when it runs, or the words of ssh that say why it doesn't.</summary>
    public static string? WhyNot(string said) => Lines(said).FirstOrDefault(line => line is ["failed", _]) is [_, var words] ? Text(words) : null;

    /// <summary>The script that says whether it starts with this Linux. Nothing is stopped or started now.</summary>
    public static string Mark(int number, bool startsWithLinux) => Begin + string.Create(CultureInfo.InvariantCulture, $$"""
        need_session
        [ -n "$(row_of {{number}})" ] || no Missing

        """) + MakeService + string.Create(CultureInfo.InvariantCulture, $$"""
        awk -F '\t' -v OFS='\t' -v n={{number}} '$1 == n { $7 = "{{(startsWithLinux ? "on" : "off")}}" } { print }' "$list" > "$list.ssh-manager-new" && mv -f "$list.ssh-manager-new" "$list" || no CannotWrite
        systemctl --user {{(startsWithLinux ? "enable" : "disable")}} "jsy-tunnel@{{number}}.service" > /dev/null 2>&1
        """) + Finish;

    /// <summary>The server keeps the port for somebody else, or its rules give none away.</summary>
    public static bool IsRefusedThere(string said) => said.Contains("remote port forwarding failed", StringComparison.OrdinalIgnoreCase);
    public static bool IsTakenHere(string said) => said.Contains("Address already in use", StringComparison.OrdinalIgnoreCase);

    public static string Stop(int number) => Begin + string.Create(CultureInfo.InvariantCulture, $"need_session\nsystemctl --user stop \"jsy-tunnel@{number}.service\" > /dev/null 2>&1\n") + Finish;

    /// <summary>The script that ends a tunnel and takes it out of the list.</summary>
    public static string Remove(int number) => Begin + string.Create(CultureInfo.InvariantCulture, $$"""
        need_session
        systemctl --user disable --now "jsy-tunnel@{{number}}.service" > /dev/null 2>&1
        [ ! -f "$list" ] || { awk -F '\t' -v n={{number}} '$1 != n' "$list" > "$list.ssh-manager-new" && mv -f "$list.ssh-manager-new" "$list"; } || no CannotWrite
        # Nothing of ours stays in the folder of WSL Manager when nothing is saved.
        if [ -f "$list" ] && [ ! -s "$list" ]; then rm -f "$list"; rmdir "$ssh/jsy-linux" 2> /dev/null; fi
        """) + Finish;

    /// <summary>Whatever refused is a <see cref="Problem"/>.</summary>
    public static void Confirm(string said) => _ = Lines(said);

    private static string[][] Lines(string said)
    {
        ArgumentNullException.ThrowIfNull(said);
        string[][] lines = [.. said.Split('\n').Select(line => line.TrimEnd('\r').Split(' '))];
        if (!lines.Any(line => line is ["end"])) throw new Problem(Reason.CannotRead, "Linux");
        if (lines.FirstOrDefault(line => line is ["no", _]) is [_, var why]) throw new Problem(Enum.TryParse(why, out Reason reason) ? reason : Reason.CannotRead, "Linux");
        return lines;
    }

    private static string Text(string word)
    {
        try { return Encoding.UTF8.GetString(Convert.FromBase64String(word)); }
        catch (FormatException error) { throw new Problem(Reason.CannotRead, "Linux", error); }
    }
}
