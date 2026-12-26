using System.Runtime.InteropServices;

namespace AudiobookDownloader.Core;

/// <summary>Windows folders that have no <see cref="Environment.SpecialFolder"/> of their own.</summary>
public static class KnownFolders
{
    private static readonly Guid DownloadsId = new("374DE290-123F-4565-9164-39C4925E467B");

    /// <summary>
    /// The Downloads folder, wherever Windows keeps it (it can be moved to another
    /// drive), or "Downloads" in the user's profile when it cannot be asked.
    /// </summary>
    public static string Downloads
    {
        get
        {
            if (OperatingSystem.IsWindows())
            {
                try
                {
                    if (SHGetKnownFolderPath(DownloadsId, 0, IntPtr.Zero, out var pointer) == 0)
                    {
                        try
                        {
                            if (Marshal.PtrToStringUni(pointer) is { Length: > 0 } path)
                                return path;
                        }
                        finally
                        {
                            Marshal.FreeCoTaskMem(pointer);
                        }
                    }
                }
                catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
                {
                    // Fall through to the profile folder.
                }
            }

            if (OperatingSystem.IsLinux())
            {
                var xdg = ReadLinuxDownloadsDir();
                if (!string.IsNullOrWhiteSpace(xdg))
                    return xdg;
            }

            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        }
    }

    private static string? ReadLinuxDownloadsDir()
    {
        var env = Environment.GetEnvironmentVariable("XDG_DOWNLOAD_DIR");
        if (!string.IsNullOrWhiteSpace(env) && Path.IsPathRooted(env))
            return env;

        try
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var configHome = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
            if (string.IsNullOrWhiteSpace(configHome))
                configHome = Path.Combine(home, ".config");

            var userDirs = Path.Combine(configHome, "user-dirs.dirs");
            if (!File.Exists(userDirs))
                return null;

            foreach (var raw in File.ReadLines(userDirs))
            {
                var line = raw.Trim();
                if (!line.StartsWith("XDG_DOWNLOAD_DIR=", StringComparison.Ordinal))
                    continue;

                var value = line["XDG_DOWNLOAD_DIR=".Length..].Trim().Trim('"');
                value = value.Replace("$HOME", home, StringComparison.Ordinal);
                if (Path.IsPathRooted(value))
                    return value;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Fall through to ~/Downloads.
        }

        return null;
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);
}
