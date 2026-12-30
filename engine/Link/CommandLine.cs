namespace SshManager.Link
{
    internal static class CommandLine
    {
        /// <summary>
        /// Everything after the name of the program, exactly as it was given. Taking the words apart and putting them together again could change a path with quotes or a
        /// backslash at its end.
        /// </summary>
        public static string AfterProgram(string line)
        {
            int at = 0;
            // Windows ends the first word at the next quote or space and knows no backslash there.
            for (bool quoted = false; at < line.Length && (quoted || (line[at] != ' ' && line[at] != '\t')); at++) if (line[at] == '"') quoted = !quoted;
            return line.Substring(at).TrimStart(' ', '\t');
        }
    }
}
