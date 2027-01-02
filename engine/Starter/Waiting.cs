#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace SshManager.Starter
{
    /// <summary>What the app wrote down for the starter in the file "start" beside it: one thing in each line.</summary>
    public sealed class Waiting
    {
        /// <summary>The full path of the app, as it was the last time.</summary>
        public string Program { get; private set; }
        /// <summary>The number that Windows gave the drive when it was formatted. Another stick can get the same letter, and nothing on it may start by itself.</summary>
        public uint Drive { get; private set; }
        /// <summary>What the sign beside the clock says.</summary>
        public string Words { get; private set; }
        public string Stop { get; private set; }
        public string Remove { get; private set; }

        /// <returns>Null when this is no such file.</returns>
        public static Waiting Read(string[] lines)
        {
            if (lines == null || lines.Length < 5 || !uint.TryParse(lines[1], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint drive)) return null;
            for (int i = 0; i < 5; i++) if (lines[i].Trim().Length == 0) return null;
            return RootOf(lines[0]) == null ? null : new Waiting { Program = lines[0], Drive = drive, Words = lines[2], Stop = lines[3], Remove = lines[4] };
        }

        /// <summary>The app, when its drive is there. Under another letter it is found too.</summary>
        /// <param name="roots">The drives of now, such as "E:\".</param>
        /// <param name="numberOf">The number of a drive, or null while it is away or locked.</param>
        public string Find(IEnumerable<string> roots, Func<string, uint?> numberOf, Func<string, bool> exists)
        {
            string own = RootOf(Program), rest = Program.Substring(own.Length);
            if (numberOf(own) == Drive && exists(Program)) return Program;
            foreach (string root in roots)
                if (!string.Equals(root, own, StringComparison.OrdinalIgnoreCase) && numberOf(root) == Drive && exists(root + rest)) return root + rest;
            return null;
        }

        /// <returns>For example "E:\" or "\\server\share\", and null for anything that is no full path of Windows.</returns>
        public static string RootOf(string path)
        {
            if (path.Length > 3 && path[1] == ':' && path[2] == '\\' && (path[0] >= 'A' && path[0] <= 'Z' || path[0] >= 'a' && path[0] <= 'z')) return path.Substring(0, 3);
            if (!path.StartsWith(@"\\", StringComparison.Ordinal)) return null;
            int server = path.IndexOf('\\', 2), share = server < 3 ? -1 : path.IndexOf('\\', server + 1);
            return share <= server + 1 || share == path.Length - 1 ? null : path.Substring(0, share + 1);
        }
    }
}
