namespace SshManager;

/// <summary>For small files that nobody may find half written. After a power cut the old content is there or the new one.</summary>
public static class WholeFile
{
    public static void Write(string path, ReadOnlySpan<byte> bytes)
    {
        string fresh = path + ".new";
        VaultDisk.Write(fresh, bytes, replace: true);
        File.Move(fresh, path, true);
    }
}
