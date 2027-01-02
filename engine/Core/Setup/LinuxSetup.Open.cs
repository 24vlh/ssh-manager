using System.Buffers.Text;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace SshManager;

/// <summary>Whether the ssh of a login in a Linux can use a key file without asking.</summary>
/// <param name="Until">When it closes by itself, or null when it has no such time.</param>
/// <param name="AtStart">It opens by itself whenever this Linux starts.</param>
/// <param name="UpTo">ssh opened it itself, and it stays open at most so many minutes from then. 0 when there is no such limit.</param>
/// <param name="IsOther">WSL Manager opened it, and its time is known only there.</param>
public sealed record KeyOpen(bool IsOpen, DateTimeOffset? Until = null, bool AtStart = false, int UpTo = 0, bool IsOther = false);

/// <summary>
/// Keys that stay open in a Linux. An agent of the login holds them, the same one that keeps what ssh opened once. What the person chose for each key lies in a table beside it, and a passphrase only after the
/// person said so: encrypted, and what opens it beside it. All of it lies in the folder of the app. The agent and the folder of WSL Manager are only read, and a key leaves its agent when the person closes it.
/// </summary>
public static partial class LinuxSetup
{
    private const string Opener = "jsy-ssh-manager-open.service";

    // ssh-add takes longer than any person waits, and no number that an agent of 32 bits would misunderstand.
    private const int Forever = 315360000;

    /// <summary>What both the app and the start of the Linux need. A passphrase goes through a pipe, so no command line has it.</summary>
    private const string OpenWords = """
        umask 077
        export LC_ALL=C
        me=$(id -u)
        ssh="$HOME/.ssh"
        open="$ssh/jsy-ssh-manager/open"
        export XDG_RUNTIME_DIR="/run/user/$me"
        export SSH_AUTH_SOCK="$XDG_RUNTIME_DIR/jsy-ssh-manager-keys.sock"
        unset DISPLAY WAYLAND_DISPLAY SSH_ASKPASS
        tab=$(printf '\t')
        place() { printf '%s' "$1" | sha256sum | cut -c 1-32; }
        answers() { code=0; timeout 5 ssh-add -l > /dev/null 2>&1 < /dev/null || code=$?; [ "$code" -lt 2 ]; }
        ready() { tries=0; until answers; do tries=$((tries + 1)); [ "$tries" -lt 25 ] || return 1; sleep 0.2; done; }
        load() { SSH_ASKPASS_REQUIRE=never timeout 30 setsid -w ssh-add -t "$2" "$ssh/$1" > /dev/null 2>&1; }
        rows() { [ ! -f "$open/table" ] || cat "$open/table"; }
        # The row of this key goes, and another one comes in when there is one.
        row() { mkdir -p "$open"; { rows | awk -F '\t' -v n="$1" '$2 != n'; [ -z "${2-}" ] || printf '%s\n' "$2"; } > "$open/table.new"; mv -f "$open/table.new" "$open/table"; }
        forget() { rm -f "$open/$(place "$1").key" "$open/$(place "$1").enc"; }
        kept() { one="$open/$(place "$1")"; [ -f "$one.key" ] && [ -f "$one.enc" ] && openssl enc -d -aes-256-cbc -pbkdf2 -pass "file:$one.key" -in "$one.enc" 2> /dev/null; }

        """;

    private const string Runner = "#!/bin/sh\n# Written by SSH Manager. It opens the keys that are to be open from every start of this Linux.\n" + OpenWords + """
        ready || exit 0
        rows | while IFS=$tab read -r print name mode until; do
            [ "$mode" = start ] || continue
            # Together with its file goes what opens it.
            if [ ! -f "$ssh/$name" ]; then forget "$name"; row "$name"; continue; fi
            { kept "$name"; echo; } | load "$name" 315360000 || true
        done
        exit 0

        """;

    /// <summary>The agent of this login alone. It ends with the session, and with it every key that it kept open.</summary>
    /// <param name="minutes">So long a key stays open that ssh opened itself, or 0 until the end.</param>
    private static string KeeperUnit(int minutes) =>
        "# Written by SSH Manager.\n[Unit]\nDescription=Keys that ssh opened once\n\n[Service]\nExecStartPre=-/usr/bin/env rm -f %t/jsy-ssh-manager-keys.sock\nExecStart=/usr/bin/env ssh-agent -D" +
        (minutes > 0 ? string.Create(CultureInfo.InvariantCulture, $" -t {minutes * 60}") : "") + " -a %t/jsy-ssh-manager-keys.sock\n\n[Install]\nWantedBy=default.target\n";

    private const string OpenerUnit = "# Written by SSH Manager.\n[Unit]\nDescription=Open the keys that are to be open from every start\nAfter=" + Keeper + "\nWants=" + Keeper + "\nPartOf=" + Keeper +
        "\n\n[Service]\nType=oneshot\nRemainAfterExit=yes\nExecStart=/bin/sh %h/.ssh/" + SshConfigWriter.Folder + "/open/run\n\n[Install]\nWantedBy=default.target\n";

    private const string NoOpener = "systemctl --user disable --now " + Opener + " 2> /dev/null || true\nrm -f \"$units/" + Opener + "\"\n";

    /// <summary>
    /// The last part of every configuration there: when the person opened a key, ssh asks its agent also for servers that the vault doesn't know. Without one everything is as the person has it, and an agent
    /// of their own goes first. The servers of WSL Manager have another agent, and ssh takes the first one that it reads. So its lines are read before this, and ssh passes over them when there are none.
    /// </summary>
    internal static string LeadToOpen(int user) =>
        string.Create(CultureInfo.InvariantCulture, $"\nMatch all\n  Include jsy-linux/config\nMatch exec \"test -s ~/.ssh/{SshConfigWriter.Folder}/open/table && sh ~/.ssh/{SshConfigWriter.Folder}/open/ask\"\n  IdentityAgent /run/user/{user}/jsy-ssh-manager-keys.sock\n");

    private const string Asker = """
        #!/bin/sh
        # Written by SSH Manager. It says yes when a key is open in its agent and this login has no agent of its own.
        ! grep -qi '^[[:space:]]*IdentityAgent' "$HOME/.ssh/config" 2> /dev/null || exit 1
        ! timeout 5 ssh-add -l > /dev/null 2>&1 < /dev/null || exit 1
        SSH_AUTH_SOCK="/run/user/$(id -u)/jsy-ssh-manager-keys.sock" timeout 5 ssh-add -l > /dev/null 2>&1 < /dev/null

        """;

    /// <summary>The lines of a look that say what is open. They stand in the script of <see cref="LinuxKeys.Look"/> and change nothing.</summary>
    internal const string LookAtOpen = """
        for sock in "/run/user/$me/jsy-ssh-manager-keys.sock" "$ssh/jsy-linux/agent.sock"; do
            [ -S "$sock" ] || continue
            SSH_AUTH_SOCK="$sock" timeout 5 ssh-add -E sha256 -l 2> /dev/null < /dev/null | awk -v w="$(case "$sock" in */jsy-linux/*) echo other ;; *) echo own ;; esac)" '{ for (i = 1; i <= NF; i++) if ($i ~ /^SHA256:/) { print "open", $i, w; break } }'
        done
        if [ -f "$ssh/jsy-ssh-manager/open/table" ]; then awk -F '\t' 'NF == 4 { print "opened", $1, $3, $4 }' "$ssh/jsy-ssh-manager/open/table"; fi
        sed -n 's/^ExecStart=.* ssh-agent -D -t \([0-9]*\) .*/limit \1/p' "$HOME/.config/systemd/user/jsy-ssh-manager-keys.service" 2> /dev/null

        """;

    /// <summary>What the lines of <see cref="LookAtOpen"/> say, by the fingerprint.</summary>
    internal static Dictionary<string, KeyOpen> ReadOpen(IEnumerable<string[]> lines)
    {
        string[][] all = [.. lines];
        var own = all.Where(line => line is ["open", _, "own"]).Select(line => line[1]).ToHashSet(StringComparer.Ordinal);
        int upTo = all.FirstOrDefault(line => line is ["limit", _]) is [_, var limit] && int.TryParse(limit, NumberStyles.None, CultureInfo.InvariantCulture, out int most) ? most / 60 : 0;
        var found = new Dictionary<string, KeyOpen>(StringComparer.Ordinal);
        foreach (string[] line in all)
            if (line is ["open", var print, _] && !(found.ContainsKey(print) && own.Contains(print))) found[print] = own.Contains(print) ? new(true, UpTo: upTo) : new(true, IsOther: true);
        foreach (string[] line in all)
            if (line is ["opened", var print, var mode, var until])
            {
                // A time that is over belongs to an opening before this one.
                DateTimeOffset? end = own.Contains(print) && long.TryParse(until, NumberStyles.None, CultureInfo.InvariantCulture, out long seconds) && seconds > 0 && DateTimeOffset.FromUnixTimeSeconds(seconds) is var then && then > DateTimeOffset.UtcNow ? then : null;
                found[print] = own.Contains(print) || !found.TryGetValue(print, out var other) ? new(own.Contains(print), end, mode == "start") : other with { AtStart = mode == "start" };
            }
        return found;
    }

    /// <summary>The script that opens a key file, or changes how long it stays open. It holds the passphrase, so it is a secret itself.</summary>
    /// <param name="passphrase">Null takes the one that is kept there.</param>
    /// <param name="minutes">So long it stays open, or 0 until this Linux stops.</param>
    /// <param name="atStart">It opens at every start from now on. Then its passphrase stays there, encrypted.</param>
    public static Secret OpenKey(KeyThere key, Secret? passphrase, int minutes, bool atStart)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (key.Public is not { } shown) throw new Problem(Reason.CannotRead, key.Name);
        if (key.Name.Any(letter => char.IsControl(letter))) throw new Problem(Reason.NameNotAllowed, key.Name);
        string name = Quoted(key.Name), life = (minutes > 0 ? minutes * 60 : Forever).ToString(CultureInfo.InvariantCulture);
        var text = new StringBuilder("main() {\n").Append(Begin).Append(OpenWords).Append(CultureInfo.InvariantCulture, $$"""
            no() { printf 'no %s\n' "$1"; echo end; exit 0; }
            put() { cat > "$1.ssh-manager-new"; if cmp -s "$1.ssh-manager-new" "$1"; then rm "$1.ssh-manager-new"; else mv "$1.ssh-manager-new" "$1"; fi; }
            name={{name}}
            [ -f "$ssh/$name" ] && [ ! -L "$ssh/$name" ] || no Missing
            [ "$(sha256sum < "$ssh/$name" | cut -d ' ' -f 1)" = {{DigestOf(key)}} ] || no FileChanged
            systemctl --user show-environment > /dev/null 2>&1 || no NoSystemd
            {{(atStart ? "command -v openssl > /dev/null 2>&1 || no NoOpenssl" : ":")}}
            mkdir -p "$open"

            """).Append(MakeUnits);
        Put(text, "$open/ask", Asker);
        text.Append("if [ ! -f \"$units/" + Keeper + "\" ]; then\n");
        Put(text, "$units/" + Keeper, KeeperUnit(0));
        text.Append("systemctl --user daemon-reload\nfi\nsystemctl --user enable --now " + Keeper + " 2> /dev/null || true\nready || no NotReady\n");
        if (atStart)
        {
            Put(text, "$open/run", Runner);
            Put(text, "$units/" + Opener, OpenerUnit);
            text.Append("systemctl --user daemon-reload\nsystemctl --user enable " + Opener + " 2> /dev/null\n");
        }
        string after = string.Create(CultureInfo.InvariantCulture, $$"""
            [ -n "$word" ] || no KeyNeedsPassphrase
            printf '%s\n' "$word" | load "$name" {{life}} || no WrongPassphrase
            {{(atStart ? "one=\"$open/$(place \"$name\")\"\nopenssl rand -hex 32 > \"$one.key.new\"\nprintf '%s' \"$word\" | openssl enc -aes-256-cbc -pbkdf2 -salt -pass \"file:$one.key.new\" -out \"$one.enc.new\" 2> /dev/null || { rm -f \"$one.key.new\" \"$one.enc.new\"; no CannotWrite; }\nmv -f \"$one.key.new\" \"$one.key\"; mv -f \"$one.enc.new\" \"$one.enc\"" : "forget \"$name\"")}}
            until=0
            {{(minutes > 0 && !atStart ? "until=$(($(date +%s) + " + life + "))" : ":")}}
            row "$name" "{{shown.Fingerprint}}${tab}$name${tab}{{(atStart ? "start" : "once")}}${tab}$until"
            echo end
            }
            main

            """);
        byte[] first = Encoding.UTF8.GetBytes(text + (passphrase is null ? "word=$(kept \"$name\") || word=''\n" : "word=$(base64 -d << '" + End + "'\n"));
        byte[] last = Encoding.UTF8.GetBytes((passphrase is null ? "" : "\n" + End + "\n)\n") + after);
        int middle = passphrase is null ? 0 : Base64.GetMaxEncodedToUtf8Length(passphrase.Length);
        // It is put together where it is cleared afterwards, and nowhere else.
        var script = new Secret(first.Length + middle + last.Length);
        first.CopyTo(script.Bytes);
        if (passphrase is not null) Base64.EncodeToUtf8(passphrase.Bytes, script.Bytes[first.Length..], out _, out middle);
        last.CopyTo(script.Bytes[(first.Length + middle)..]);
        return script;
    }

    /// <summary>The script that closes these keys. What opens at every start does that again the next time.</summary>
    public static string CloseKeys(IEnumerable<KeyThere> keys)
    {
        var text = new StringBuilder("main() {\n" + OpenWords + """
            shut() {
                for sock in "$SSH_AUTH_SOCK" "$ssh/jsy-linux/agent.sock"; do
                    [ -S "$sock" ] || continue
                    printf '%s\n' "$2" > "$line"
                    SSH_AUTH_SOCK="$sock" timeout 5 ssh-add -d "$line" > /dev/null 2>&1 < /dev/null || true
                    if SSH_AUTH_SOCK="$sock" timeout 5 ssh-add -E sha256 -l 2> /dev/null < /dev/null | grep -qF " $3 "; then printf 'no CannotWrite\n'; echo end; exit 0; fi
                done
                if rows | awk -F '\t' -v n="$1" '$2 == n && $3 != "start" { f = 1 } END { exit !f }'; then row "$1"; fi
            }
            line=$(mktemp "${TMPDIR:-/tmp}/ssh-manager-key-XXXXXX.pub")
            trap 'rm -f "$line"' EXIT
            trap 'exit 1' HUP INT TERM

            """);
        foreach (var key in keys)
            if (key.Public is { } shown) text.Append(CultureInfo.InvariantCulture, $"shut {Quoted(key.Name)} {Quoted(shown.Line())} {Quoted(shown.Fingerprint)}\n");
        return text.Append("echo end\n}\nmain\n").ToString();
    }

    private static string DigestOf(KeyThere key) => key.Digest.Length == SHA256.HashSizeInBytes * 2 && key.Digest.All(char.IsAsciiHexDigitLower) ? key.Digest : throw new Problem(Reason.CannotRead, key.Name);
}
