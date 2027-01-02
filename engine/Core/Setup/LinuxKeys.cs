using System.Buffers.Text;
using System.Globalization;
using System.Text;

namespace SshManager;

/// <summary>Somebody who can sign in to a Linux.</summary>
/// <param name="IsUsual">A terminal opens as this one when nobody says otherwise.</param>
public sealed record LinuxLogin(string Name, int Number, string Home, bool IsUsual);

/// <summary>
/// The key files of one login of a Linux on this PC. The app runs each script as that login and gives it as input, so nothing of it passes a command line. Looking brings no private key out of the Linux: of an OpenSSH
/// file only the beginning leaves it, which holds the public half. A private file comes only when somebody takes in, opens or checks exactly this one.
/// <para>Each script is read to its end before it does anything, and says "end" at last. So half a script does nothing, and half an answer is no answer.</para>
/// </summary>
public static class LinuxKeys
{
    private const string End = "SSH_MANAGER_END";

    private const string Begin = """
        umask 077
        export LC_ALL=C
        ssh="$HOME/.ssh"
        me=$(id -u)
        no() { printf 'no %s\n' "$1"; echo end; exit 0; }
        digest() { sha256sum | cut -d ' ' -f 1; }
        straight() { tr -d '\r\000' | awk '/-----BEGIN /{ if (!p) sub(/^.*-----BEGIN /, "-----BEGIN "); p = 1 } p'; }
        # The file is still the one that somebody saw, and it belongs to this login.
        check() {
            [ -e "$1" ] || [ -L "$1" ] || no Missing
            [ ! -L "$1" ] && [ -f "$1" ] || no IsALink
            [ "$(stat -c %u "$1")" = "$me" ] || no BelongsToOther
            [ -r "$1" ] || no CannotRead
            [ "$(digest < "$1")" = "$2" ] || no FileChanged
        }
        # Nobody else reaches it. A drive of Windows gives every file to everyone, whatever chmod says.
        closed() { case "$(stat -c %a "$1")" in *00) ;; *) return 1 ;; esac; }
        main() {

        """;

    private const string Finish = "\necho end\n}\nmain\n";

    /// <summary>The script that lists the logins. It runs as the usual one.</summary>
    public const string Logins = """
        main() {
        { getent passwd 2> /dev/null || cat /etc/passwd; } | while IFS=: read -r name _ number _ _ home shell; do
            case "$shell" in */nologin | */false | */sync | */halt | */shutdown | '') continue ;; esac
            printf 'login %s %s %s\n' "$number" "$(printf '%s' "$name" | base64 | tr -d '\n')" "$(printf '%s' "$home" | base64 | tr -d '\n')"
        done
        printf 'me %s\n' "$(id -u)"
        echo end
        }
        main

        """;

    /// <summary>The usual login first, then people by name, then root.</summary>
    public static IReadOnlyList<LinuxLogin> ReadLogins(string said)
    {
        var lines = Lines(said);
        if (lines.FirstOrDefault(line => line is ["me", _]) is not { } mine || !int.TryParse(mine[1], NumberStyles.None, CultureInfo.InvariantCulture, out int me)) throw new Problem(Reason.CannotRead, "Linux");
        var logins = new List<LinuxLogin>();
        foreach (string[] line in lines)
            if (line is ["login", var number, var name, var home] && int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out int id) && (id is 0 or (>= 1000 and < 65534) || id == me) && TextOf(name) is { Length: > 0 } login)
                logins.Add(new(login, id, TextOf(home), id == me));
        return [.. logins.DistinctBy(login => login.Name).OrderByDescending(login => login.IsUsual).ThenBy(login => login.Number == 0).ThenBy(login => login.Name, StringComparer.Ordinal)];
    }

    /// <summary>The script that lists the key files in .ssh and changes nothing.</summary>
    public static string Look() => Begin + $$"""
        text() { base64 | tr -d '\n'; }
        body() { straight | sed '/-----/d' | tr -d ' \t' | base64 -d 2> /dev/null; }
        for file in "$ssh"/* "$ssh"/.[!.]*; do
            [ -f "$file" ] || continue
            case "$file" in *.pub) continue ;; esac
            if [ ! -r "$file" ]; then printf 'left %s\n' "$(printf '%s' "$file" | text)"; continue; fi
            size=$(($(wc -c < "$file")))
            [ "$size" -gt 0 ] && [ "$size" -le {{KeyFile.Most}} ] || continue
            kind='' locked=0 bad=0 shown=- line=- half=-
            case "$(straight < "$file" | head -n 1)" in
                *'OPENSSH PRIVATE KEY-----') kind=openssh ;;
                *'ENCRYPTED PRIVATE KEY-----') kind=pem locked=1 ;;
                *'PRIVATE KEY-----') kind=pem; if tr -d '\000' < "$file" | grep -q '4,ENCRYPTED'; then locked=1; fi ;;
                *) if tr -d '\000' < "$file" | head -n 1 | grep -q 'PuTTY-User-Key-File-'; then kind=putty; fi ;;
            esac
            [ -n "$kind" ] || continue
            sum=$(digest < "$file")
            if [ $kind = openssh ]; then
                if [ "$(straight < "$file" | digest)" != "$sum" ]; then bad=1; fi
                # The magic word, three strings, a number, and the public half. What follows is private and stays here.
                if [ "$(body < "$file" | head -c 14 | tr -d '\000')" = openssh-key-v1 ]; then
                    length=$(body < "$file" | head -c 16384 | od -An -v -tu1 | awk '
                        function at(p) { return ((b[p] * 256 + b[p + 1]) * 256 + b[p + 2]) * 256 + b[p + 3] }
                        { for (i = 1; i <= NF; i++) b[n++] = $i }
                        END { p = 15; for (i = 0; i < 3; i++) p += 4 + at(p); p += 4; p += 4 + at(p); print p <= n ? p : 0 }')
                    if [ "$length" -gt 0 ]; then shown=$(body < "$file" | head -c "$length" | text); fi
                    [ "$(body < "$file" | head -c 23 | tail -c 4 | tr -d '\000')" = none ] || locked=1
                fi
            elif [ $kind = putty ]; then shown=$(tr -d '\r' < "$file" | sed '/^Private-Lines:/,$d' | text)
            elif ! grep -q '^-----BEGIN ' "$file" || [ "$(tr -d '\000' < "$file" | digest)" != "$sum" ]; then bad=1; fi
            # Through a pipe, because ssh-keygen refuses a file that others can read.
            if [ $kind != putty ] && [ $locked = 0 ]; then line=$(straight < "$file" | ssh-keygen -y -P '' -f /dev/stdin 2> /dev/null | text); fi
            if [ -f "$file.pub" ] && [ -r "$file.pub" ]; then half=$(head -c 16384 "$file.pub" | text); fi
            link=0; if [ -L "$file" ]; then link=1; fi
            printf 'key %s %s %s %s %s %s %s %s %s %s %s %s\n' "$(printf '%s' "$file" | text)" "$sum" "$size" "$(stat -L -c '%a %u %U' "$file" | tr ' ' /)" $link $bad $kind $locked "${shown:--}" "${line:--}" "${half:--}" .
        done
        printf 'me %s\n' "$me"

        """ + LinuxSetup.LookAtOpen + Finish;

    public static KeysThere Read(string said)
    {
        var lines = Lines(said);
        string me = lines.FirstOrDefault(line => line is ["me", _])?[1] ?? throw new Problem(Reason.CannotRead, "Linux");
        var keys = new List<KeyThere>();
        var left = new List<LeftOut>();
        var open = LinuxSetup.ReadOpen(lines);
        foreach (string[] line in lines)
        {
            if (line is ["left", var closed]) { left.Add(new(TextOf(closed), Reason.CannotRead)); continue; }
            if (line is not ["key", var where, var digest, var size, var rights, var link, var bad, var kind, var locked, var shown, var made, var half, "."] || rights.Split('/') is not [var mode, var owner, var name]) continue;
            string path = TextOf(where), comment = "";
            var format = kind switch { "openssh" => KeyFormat.OpenSsh, "putty" => KeyFormat.Putty, _ => KeyFormat.Pem };
            bool isEncrypted = locked == "1";
            PublicKey? key = null;
            if (format == KeyFormat.OpenSsh && KeyFile.Beginning(BytesOf(shown)) is { } known) key = known;
            else if (format == KeyFormat.Putty && KeyFile.PuttyBeginning(TextOf(shown)) is { } its) (key, comment, isEncrypted) = its;
            if (PublicKey.TryReadLine(TextOf(made).Trim(), out var own, out string said1) && (key is null || key.Equals(own))) (key, comment) = (own, said1);
            // A file that says it is a key and shows none is broken, or it is an old one that hides its public half.
            if (key is null && format != KeyFormat.Pem || key is null && !isEncrypted) { left.Add(new(path, Reason.Damaged)); continue; }
            bool hasHalf = PublicKey.TryReadLine(TextOf(half).TrimStart('\uFEFF').Split('\n')[0].Trim(), out var other, out string beside);
            var state = format == KeyFormat.Putty ? PublicHalf.Fits : !hasHalf ? half == "-" ? PublicHalf.Missing : PublicHalf.OfAnotherKey : key is null ? PublicHalf.NotProven : key.Equals(other) ? PublicHalf.Fits : PublicHalf.OfAnotherKey;
            keys.Add(new(path, digest)
            {
                Format = format, IsEncrypted = isEncrypted, Public = key ?? (hasHalf ? other : null), Half = state, Comment = comment.Length > 0 || state == PublicHalf.OfAnotherKey ? comment : beside,
                Size = long.TryParse(size, NumberStyles.None, CultureInfo.InvariantCulture, out long length) ? length : 0,
                IsOpenToOthers = !mode.EndsWith("00", StringComparison.Ordinal), HasBadLines = bad == "1", IsALink = link == "1", Owner = owner == me ? "" : name,
                Open = (key ?? (hasHalf ? other : null)) is { } its1 && open.TryGetValue(its1.Fingerprint, out var now) ? now : new(false)
            });
        }
        return new([.. keys.OrderBy(key => key.Name, StringComparer.OrdinalIgnoreCase)], left);
    }

    /// <summary>The script that brings what names a key file: the configuration of ssh and two settings of Git. No file with a private key comes with it.</summary>
    public const string Settings = Begin + """
        printf 'home %s\n' "$(printf '%s' "$HOME" | base64 | tr -d '\n')"
        find -L "$ssh" -maxdepth 3 -type f -size -256k 2> /dev/null | head -n 500 | while IFS= read -r file; do
            grep -Iqi -e '^[[:space:]]*Host' -e '^[[:space:]]*Include' -e '^[[:space:]]*IdentityFile' "$file" 2> /dev/null || continue
            if grep -q 'PRIVATE KEY-----' "$file"; then continue; fi
            printf 'config %s %s\n' "$(printf '%s' "$file" | base64 | tr -d '\n')" "$(base64 < "$file" | tr -d '\n')"
        done
        for name in user.signingKey core.sshCommand; do
            value=$(git config --global --get "$name" 2> /dev/null) || continue
            printf 'git %s %s\n' "$name" "$(printf '%s' "$value" | base64 | tr -d '\n')"
        done
        """ + Finish;

    /// <summary>Who names this key file there, from the answer to <see cref="Settings"/>.</summary>
    public static FileUsers UsersOf(KeyThere key, string said)
    {
        ArgumentNullException.ThrowIfNull(key);
        var lines = Lines(said);
        string home = lines.FirstOrDefault(line => line is ["home", _])?[1] ?? throw new Problem(Reason.CannotRead, "Linux");
        var files = lines.Where(line => line is ["config", _, _]).DistinctBy(line => line[1]).ToDictionary(line => TextOf(line[1]), line => TextOf(line[2]));
        return SshConfigReader.UsersOf(key.Path, new ConfigOfLinux(TextOf(home), files), lines.Where(line => line is ["git", _, _]).Select(line => KeyValuePair.Create(line[1], TextOf(line[2]))));
    }

    /// <summary>The script that gives the content of one file.</summary>
    public static string Fetch(KeyThere key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return Begin + $$"""
            path={{Quoted(key.Path)}}
            [ -f "$path" ] || no Missing
            [ -r "$path" ] || no CannotRead
            [ "$(digest < "$path")" = {{Digest(key)}} ] || no FileChanged
            printf 'file %s\n' "$(base64 < "$path" | tr -d '\n')"
            """ + Finish;
    }

    /// <summary>The content of the file, from the answer to <see cref="Fetch"/>.</summary>
    public static Secret Fetched(Secret said, KeyThere key)
    {
        ArgumentNullException.ThrowIfNull(said);
        ArgumentNullException.ThrowIfNull(key);
        ReadOnlySpan<byte> all = said.Bytes, start = "file "u8;
        int at = all.StartsWith(start) ? 0 : all.IndexOf("\nfile "u8) + 1;
        if (!all.EndsWith("\nend\n"u8) || at == 0 && !all.StartsWith(start)) { Confirm(Encoding.UTF8.GetString(all), key.Name); throw new Problem(Reason.CannotRead, key.Name); }
        var text = all[(at + start.Length)..];
        text = text[..text.IndexOf((byte)'\n')];
        using var room = new Secret(Base64.GetMaxDecodedFromUtf8Length(text.Length));
        if (Base64.DecodeFromUtf8(text, room.Bytes, out _, out int length) != System.Buffers.OperationStatus.Done || KeyThere.DigestOf(room.Bytes[..length]) != key.Digest) throw new Problem(Reason.CannotRead, key.Name);
        return new Secret(room.Bytes[..length]);
    }

    /// <summary>The script that puts a key into .ssh. It holds the private file, so it is a secret itself. A file that has the name already is never touched, unless it is the same.</summary>
    /// <param name="line">The public half as one line, or null for a file of PuTTY, which has both halves.</param>
    /// <param name="evenOpen">Also where every account of the PC can read it, because the person said so.</param>
    public static Secret Put(string name, Secret file, string? line, bool evenOpen = false)
    {
        ArgumentNullException.ThrowIfNull(file);
        KeyThere.CheckName(name);
        string shown = OneLine(line ?? "");
        string before = Begin + $$"""
            path="$ssh"/{{Quoted(name)}}
            new="$path.ssh-manager-new"
            trap 'rm -f "$new" "$new.pub"' EXIT
            trap 'exit 1' HUP INT TERM
            mkdir -p "$ssh" 2> /dev/null; [ -d "$ssh" ] && [ -w "$ssh" ] || no CannotWrite
            rm -f "$new" "$new.pub"
            base64 -d > "$new" << '{{End}}'

            """, after = $$"""

            {{End}}
            cat > "$new.pub" << '{{End}}'
            {{shown}}
            {{End}}
            [ "$(digest < "$new")" = {{KeyThere.DigestOf(file.Bytes)}} ] && [ "$(digest < "$new.pub")" = {{KeyThere.DigestOf(Encoding.UTF8.GetBytes(shown + "\n"))}} ] || no NotTheSameAfterWriting
            {{(evenOpen ? "" : "closed \"$new\" || no NoRightsThere")}}
            for end in {{(line is null ? "''" : "'' .pub")}}; do
                if [ -e "$path$end" ] || [ -L "$path$end" ]; then [ -f "$path$end" ] && cmp -s "$new$end" "$path$end" || no AlreadyThere; fi
            done
            chmod 644 "$new.pub"
            made=0
            if [ ! -e "$path" ]; then mv -n "$new" "$path" 2> /dev/null; [ ! -e "$new" ] && [ -e "$path" ] || no CannotWrite; made=1; fi
            if {{(line is null ? "false" : "[ ! -e \"$path.pub\" ]")}}; then mv -n "$new.pub" "$path.pub" 2> /dev/null; if [ -e "$new.pub" ] || [ ! -e "$path.pub" ]; then [ $made = 0 ] || rm -f "$path"; no CannotWrite; fi; fi
            """ + Finish;
        // The script is put together where it is cleared afterwards, and nowhere else.
        byte[] first = Encoding.UTF8.GetBytes(before), last = Encoding.UTF8.GetBytes(after);
        var script = new Secret(first.Length + Base64.GetMaxEncodedToUtf8Length(file.Length) + last.Length);
        first.CopyTo(script.Bytes);
        Base64.EncodeToUtf8(file.Bytes, script.Bytes[first.Length..], out _, out int length);
        last.CopyTo(script.Bytes[(first.Length + length)..]);
        return script;
    }

    /// <summary>The script that gives the file the rights and the lines that ssh wants, and the public half that belongs to it. A public half of another key keeps its content under another name.</summary>
    /// <param name="proven">The public half, when the private file shows it only after somebody opened it.</param>
    public static string Repair(KeyThere key, PublicKey? proven = null)
    {
        ArgumentNullException.ThrowIfNull(key);
        var text = new StringBuilder(Begin).Append(CultureInfo.InvariantCulture, $$"""
            path={{Quoted(key.Path)}}
            new="$path.ssh-manager-new"
            trap 'rm -f "$new" "$new.pub"' EXIT
            trap 'exit 1' HUP INT TERM
            check "$path" {{Digest(key)}}
            # The rights come first. From then on nobody else reads what follows.
            chmod 600 "$path" 2> /dev/null; closed "$path" || no NoRightsThere
            chmod 700 "$ssh" 2> /dev/null

            """);
        if (key.HasBadLines) text.Append("""
            straight < "$path" > "$new" || no CannotWrite
            [ "$(digest < "$new")" = "$(straight < "$path" | digest)" ] && [ -s "$new" ] || no NotTheSameAfterWriting
            mv "$new" "$path" 2> /dev/null || no CannotWrite

            """);
        if (key.Half is PublicHalf.Missing or PublicHalf.OfAnotherKey)
        {
            string line = OneLine((proven ?? key.Public ?? throw new Problem(Reason.KeyNeedsPassphrase, key.Name)).Line(key.Comment));
            text.Append(CultureInfo.InvariantCulture, $$"""
                cat > "$new.pub" << '{{End}}'
                {{line}}
                {{End}}
                [ "$(digest < "$new.pub")" = {{KeyThere.DigestOf(Encoding.UTF8.GetBytes(line + "\n"))}} ] || no NotTheSameAfterWriting
                chmod 644 "$new.pub"
                if [ -e "$path.pub" ] || [ -L "$path.pub" ]; then
                    old="$path.pub.before"; count=1
                    while [ -e "$old" ] || [ -L "$old" ]; do count=$((count + 1)); old="$path.pub.before-$count"; done
                    mv -n "$path.pub" "$old" 2> /dev/null || no CannotWrite
                fi
                mv -n "$new.pub" "$path.pub" 2> /dev/null; [ ! -e "$new.pub" ] || no CannotWrite

                """);
        }
        return text.Append(Finish).ToString();
    }

    /// <summary>The script that deletes the private file and the public half that belongs to it. The private one goes first: whatever stops this in between, no half stays that still opens something.</summary>
    public static string Delete(KeyThere key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return Begin + $$"""
            path={{Quoted(key.Path)}}
            check "$path" {{Digest(key)}}
            rm -f "$path" 2> /dev/null; [ ! -e "$path" ] || no CannotWrite
            rm -f "$ssh/jsy-ssh-manager/open/$(printf '%s' {{Quoted(key.Name)}} | sha256sum | cut -c 1-32)".* 2> /dev/null
            {{(key.HasHalfOfItsOwn ? "rm -f \"$path.pub\" 2> /dev/null; if [ -e \"$path.pub\" ]; then echo kept; fi" : "")}}
            """ + Finish;
    }

    /// <summary>Everything went well, or the reason why not. After a deletion: whether the public half is gone too.</summary>
    public static bool Confirm(string said, string name)
    {
        var lines = Lines(said);
        if (lines.FirstOrDefault(line => line is ["no", _]) is { } no) throw new Problem(Enum.TryParse(no[1], out Reason reason) ? reason : Reason.CannotRead, name);
        return !lines.Any(line => line is ["kept"]);
    }

    private static string[][] Lines(string said)
    {
        ArgumentNullException.ThrowIfNull(said);
        string[][] lines = [.. said.Split('\n').Select(line => line.TrimEnd('\r').Split(' '))];
        return lines.Any(line => line is ["end"]) ? lines : throw new Problem(Reason.CannotRead, "Linux");
    }

    private static byte[] BytesOf(string word)
    {
        byte[] bytes = new byte[word.Length];
        return Convert.TryFromBase64String(word, bytes, out int length) ? bytes[..length] : [];
    }

    private static string TextOf(string word) => Encoding.UTF8.GetString(BytesOf(word));
    private static string Digest(KeyThere key) => key.Digest.Length == 64 && key.Digest.All(char.IsAsciiHexDigitLower) ? key.Digest : throw new Problem(Reason.CannotRead, key.Name);
    private static string OneLine(string line) => line.Any(char.IsControl) || line == End ? throw new Problem(Reason.NameNotAllowed, "comment") : line;
    private static string Quoted(string word) => word.AsSpan().ContainsAny("\0\r\n") ? throw new Problem(Reason.NameNotAllowed, "path") : "'" + word.Replace("'", "'\\''", StringComparison.Ordinal) + "'";
}
