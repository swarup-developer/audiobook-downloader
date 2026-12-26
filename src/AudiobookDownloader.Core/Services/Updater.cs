using System.Diagnostics;
using System.Net.Http;
using System.Text;

namespace AudiobookDownloader.Core;

/// <summary>
/// Downloads a new version and puts it in place. An installed copy runs the new
/// setup program, which closes the app, installs over it and starts it again. A
/// copy run from a folder (the portable exe) is replaced by the new exe once the app
/// has closed, and started again.
/// </summary>
public static class Updater
{
    public const string FlatpakAppId = "io.github.swarup.audiobookdownloader";

    private static readonly HttpClient Http = CreateClient();

    /// <summary>True when running inside a Flatpak sandbox.</summary>
    public static bool IsFlatpak =>
        File.Exists("/.flatpak-info") ||
        !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("FLATPAK_ID"));

    /// <summary>The Flatpak application ID of the running copy (defaults to <see cref="FlatpakAppId"/>).</summary>
    public static string CurrentFlatpakId =>
        Environment.GetEnvironmentVariable("FLATPAK_ID") is { Length: > 0 } id ? id : FlatpakAppId;

    /// <summary>The exact terminal command a Flatpak user can run to update.</summary>
    public static string FlatpakUpdateCommand => $"flatpak update {CurrentFlatpakId}";

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("AudiobookDownloader-Updater");
        return client;
    }

    /// <summary>The running exe, which a portable update replaces.</summary>
    public static string? RunningExe => Environment.ProcessPath;

    /// <summary>
    /// True when this copy was installed with the setup program (its uninstaller sits
    /// beside it), so an update runs the new setup program.
    /// </summary>
    public static bool IsInstalled(string? folder = null)
    {
        folder ??= AppContext.BaseDirectory;
        try
        {
            if (OperatingSystem.IsLinux())
            {
                if (IsFlatpak)
                    return true;
                var exe = RunningExe ?? folder;
                return exe.StartsWith("/usr/", StringComparison.Ordinal) ||
                       exe.StartsWith("/opt/", StringComparison.Ordinal);
            }
            return Directory.EnumerateFiles(folder, "unins*.exe").Any();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>The file this copy should be updated with, or null when the release has none.</summary>
    public static string? FileFor(UpdateInfo update, bool installed) =>
        installed ? update.InstallerUrl ?? update.PortableUrl : update.PortableUrl ?? update.InstallerUrl;

    /// <summary>Downloads a release file into a fresh temporary folder, reporting percent done.</summary>
    public static async Task<string> DownloadAsync(string url, IProgress<int>? progress, CancellationToken ct)
    {
        var folder = Path.Combine(Path.GetTempPath(), "AudiobookDownloader-update-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(folder);
        var name = Path.GetFileName(new Uri(url).LocalPath);
        if (OperatingSystem.IsWindows())
        {
            if (string.IsNullOrWhiteSpace(name) || !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                name = "AudiobookDownload-update.exe";
        }
        else if (string.IsNullOrWhiteSpace(name))
        {
            name = "AudiobookDownload-linux";
        }
        var path = Path.Combine(folder, name);

        using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        var total = response.Content.Headers.ContentLength;

        await using (var source = await response.Content.ReadAsStreamAsync(ct))
        await using (var target = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true))
        {
            var buffer = new byte[1 << 16];
            long done = 0;
            var last = -1;
            int read;
            while ((read = await source.ReadAsync(buffer, ct)) > 0)
            {
                await target.WriteAsync(buffer.AsMemory(0, read), ct);
                done += read;
                if (total is > 0)
                {
                    var percent = (int)(done * 100 / total.Value);
                    if (percent != last)
                        progress?.Report(last = percent);
                }
            }
        }

        if (total is > 0 && new FileInfo(path).Length != total)
            throw new IOException("The download of the new version was incomplete.");

        Log.Info($"Update downloaded: {path}");
        return path;
    }

    /// <summary>
    /// Starts putting the downloaded file in place. The caller then closes the app:
    /// the setup program (or, for the portable exe, a small script) waits for that,
    /// replaces the app and starts it again.
    /// </summary>
    public static void Apply(string downloaded, bool installed)
    {
        if (OperatingSystem.IsLinux())
        {
            ApplyLinux(downloaded);
            return;
        }

        if (installed || downloaded.Contains("setup", StringComparison.OrdinalIgnoreCase))
        {
            // Inno Setup: progress only, no questions; it closes the app if it is still
            // running and starts it again when it has finished.
            Process.Start(new ProcessStartInfo
            {
                FileName = downloaded,
                Arguments = "/SILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS",
                UseShellExecute = true,
            });
            Log.Info("Update: the setup program was started.");
            return;
        }

        var target = RunningExe ?? throw new InvalidOperationException("The running program could not be found.");
        var script = Path.Combine(Path.GetDirectoryName(downloaded)!, "replace.cmd");
        // UTF-8 without a byte-order mark, read as such after "chcp 65001", so a path
        // with letters outside English (a Hindi user name) still works.
        File.WriteAllText(script, PortableScript(Environment.ProcessId, downloaded, target), new UTF8Encoding(false));
        Process.Start(new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = $"/c \"\"{script}\"\"",
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            UseShellExecute = false,
        });
        Log.Info($"Update: {target} will be replaced once the app has closed.");
    }

    /// <summary>
    /// Downloads a <c>.flatpak</c> release bundle into the user's Downloads folder
    /// (accessible both inside Flatpak via <c>xdg-download</c> and to the host).
    /// </summary>
    public static async Task<string> DownloadFlatpakBundleAsync(string url, IProgress<int>? progress, CancellationToken ct)
    {
        var folder = KnownFolders.Downloads;
        Directory.CreateDirectory(folder);
        var name = Path.GetFileName(new Uri(url).LocalPath);
        if (string.IsNullOrWhiteSpace(name) || !name.EndsWith(".flatpak", StringComparison.OrdinalIgnoreCase))
            name = "audiobook-downloader-update.flatpak";
        var path = Path.Combine(folder, name);

        using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        var total = response.Content.Headers.ContentLength;

        await using (var source = await response.Content.ReadAsStreamAsync(ct))
        await using (var target = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true))
        {
            var buffer = new byte[1 << 16];
            long done = 0;
            var last = -1;
            int read;
            while ((read = await source.ReadAsync(buffer, ct)) > 0)
            {
                await target.WriteAsync(buffer.AsMemory(0, read), ct);
                done += read;
                if (total is > 0)
                {
                    var percent = (int)(done * 100 / total.Value);
                    if (percent != last)
                        progress?.Report(last = percent);
                }
            }
        }

        if (total is > 0 && new FileInfo(path).Length != total)
            throw new IOException("The download of the new Flatpak bundle was incomplete.");

        Log.Info($"Flatpak bundle downloaded: {path}");
        return path;
    }

    /// <summary>
    /// Installs a downloaded <c>.flatpak</c> bundle on the host via <c>flatpak-spawn</c>,
    /// or returns the exact command for the user to run manually if sandboxed.
    /// </summary>
    public static async Task<(bool Ok, string Message, string Command)> TryInstallFlatpakBundleAsync(
        string bundlePath, CancellationToken ct = default)
    {
        var quoted = "'" + bundlePath.Replace("'", "'\"'\"'", StringComparison.Ordinal) + "'";
        var cmd = $"flatpak install --user -y --reinstall {quoted}";

        if (!IsFlatpak)
            return (false, $"Not running inside Flatpak. Run: {cmd}", cmd);

        var spawner = FindOnPath("flatpak-spawn");
        if (spawner is null)
            return (false, $"Downloaded to {bundlePath}. Run: {cmd}", cmd);

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = spawner,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("--host");
            psi.ArgumentList.Add("flatpak");
            psi.ArgumentList.Add("install");
            psi.ArgumentList.Add("--user");
            psi.ArgumentList.Add("-y");
            psi.ArgumentList.Add("--reinstall");
            psi.ArgumentList.Add(bundlePath);

            using var process = Process.Start(psi);
            if (process is null)
                return (false, $"Downloaded to {bundlePath}. Run: {cmd}", cmd);

            var stderrTask = process.StandardError.ReadToEndAsync(ct);
            await process.WaitForExitAsync(ct);
            var stderr = (await stderrTask).Trim();

            if (process.ExitCode == 0)
            {
                Log.Info($"Flatpak bundle installed: {bundlePath}");
                return (true, "Flatpak update installed! Restart Audiobook Downloader to use the new version.", cmd);
            }

            var reason = string.IsNullOrWhiteSpace(stderr) ? $"exit code {process.ExitCode}" : stderr;
            Log.Warn($"Flatpak bundle install failed ({reason}).");
            return (false, $"Downloaded to {bundlePath}, but automatic install failed ({reason}). Run: {cmd}", cmd);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Warn($"Flatpak bundle install failed: {ex.Message}");
            return (false, $"Downloaded to {bundlePath}, but automatic install failed ({ex.Message}). Run: {cmd}", cmd);
        }
    }

    /// <summary>
    /// Attempts to trigger <c>flatpak update</c> on the host from inside a Flatpak sandbox.
    /// Returns <c>(true, message)</c> if the host updater started or succeeded, or
    /// <c>(false, message)</c> with a fallback command when the sandbox disallows host access.
    /// </summary>
    public static async Task<(bool Ok, string Message)> TryUpdateFlatpakAsync(CancellationToken ct = default)
    {
        if (!IsFlatpak)
            return (false, $"Not running inside Flatpak. Run: {FlatpakUpdateCommand}");

        var spawner = FindOnPath("flatpak-spawn");
        if (spawner is null)
            return (false, $"Automatic Flatpak update is unavailable here. Run: {FlatpakUpdateCommand}");

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = spawner,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("--host");
            psi.ArgumentList.Add("flatpak");
            psi.ArgumentList.Add("update");
            psi.ArgumentList.Add("-y");
            psi.ArgumentList.Add(CurrentFlatpakId);

            using var process = Process.Start(psi);
            if (process is null)
                return (false, $"Could not start Flatpak updater. Run: {FlatpakUpdateCommand}");

            var stderrTask = process.StandardError.ReadToEndAsync(ct);
            await process.WaitForExitAsync(ct);
            var stderr = (await stderrTask).Trim();

            if (process.ExitCode == 0)
            {
                Log.Info($"Flatpak updated {CurrentFlatpakId}.");
                return (true, "Flatpak update finished. Restart Audiobook Downloader to use the new version.");
            }

            var reason = string.IsNullOrWhiteSpace(stderr) ? $"exit code {process.ExitCode}" : stderr;
            Log.Warn($"Flatpak host update failed ({reason}).");
            return (false, $"Could not update automatically ({reason}). Run: {FlatpakUpdateCommand}");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Warn($"Flatpak host update failed: {ex.Message}");
            return (false, $"Could not update automatically ({ex.Message}). Run: {FlatpakUpdateCommand}");
        }
    }

    private static string? FindOnPath(string name)
    {
        var pathVar = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrEmpty(pathVar))
            return null;
        return pathVar.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(dir => Path.Combine(dir, name))
            .FirstOrDefault(File.Exists);
    }

    private static void ApplyLinux(string downloaded)
    {
        if (IsFlatpak)
            throw new InvalidOperationException($"Inside Flatpak, update using: {FlatpakUpdateCommand}");

        var isPackageOrArchive =
            downloaded.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase) ||
            downloaded.EndsWith(".deb", StringComparison.OrdinalIgnoreCase) ||
            downloaded.EndsWith(".rpm", StringComparison.OrdinalIgnoreCase) ||
            downloaded.EndsWith(".flatpak", StringComparison.OrdinalIgnoreCase) ||
            downloaded.EndsWith(".AppImage", StringComparison.OrdinalIgnoreCase);

        if (isPackageOrArchive || IsInstalled())
        {
            var dir = Path.GetDirectoryName(downloaded) ?? Path.GetTempPath();
            var psi = new ProcessStartInfo { FileName = "xdg-open", UseShellExecute = false };
            psi.ArgumentList.Add(dir);
            Process.Start(psi);
            Log.Info($"Update: opened {downloaded} for package/manual installation.");
            return;
        }

        var target = RunningExe ?? throw new InvalidOperationException("The running program could not be found.");
        var script = Path.Combine(Path.GetDirectoryName(downloaded)!, "replace.sh");
        File.WriteAllText(script, PortableShellScript(Environment.ProcessId, downloaded, target), new UTF8Encoding(false));
        var sh = new ProcessStartInfo { FileName = "/bin/sh", UseShellExecute = false, CreateNoWindow = true };
        sh.ArgumentList.Add(script);
        Process.Start(sh);
        Log.Info($"Update: {target} will be replaced once the app has closed.");
    }

    /// <summary>
    /// POSIX shell script that waits for the Linux app to exit, replaces the binary
    /// safely, marks it executable, starts it again, and cleans up.
    /// </summary>
    public static string PortableShellScript(int processId, string newBinary, string target)
    {
        static string ShQuote(string s) => "'" + s.Replace("'", "'\"'\"'", StringComparison.Ordinal) + "'";
        var newQ = ShQuote(newBinary);
        var targetQ = ShQuote(target);
        return $"""
            #!/bin/sh
            while kill -0 {processId} 2>/dev/null; do
                sleep 1
            done
            chmod +x {newQ}
            tries=0
            while [ "$tries" -lt 30 ]; do
                if cp -f {newQ} {targetQ} 2>/dev/null; then
                    chmod +x {targetQ}
                    nohup {targetQ} >/dev/null 2>&1 &
                    break
                fi
                tries=$((tries + 1))
                sleep 1
            done
            rm -f {newQ} "$0"
            """.Replace("\r\n", "\n") + "\n";
    }

    /// <summary>
    /// Waits for the app to close, copies the new exe over the old one (trying again
    /// for a while if the file is still in use), starts it, and removes itself.
    /// </summary>
    public static string PortableScript(int processId, string newExe, string target) =>
        $"""
        @echo off
        chcp 65001 >nul
        :wait
        tasklist /fi "PID eq {processId}" | find "{processId}" >nul && (timeout /t 1 /nobreak >nul & goto wait)
        set tries=0
        :copy
        copy /y "{newExe}" "{target}" >nul 2>&1 && goto start
        set /a tries+=1
        if %tries% lss 30 (timeout /t 1 /nobreak >nul & goto copy)
        goto end
        :start
        start "" "{target}"
        :end
        del "{newExe}" >nul 2>&1
        (goto) 2>nul & del "%~f0"
        """.Replace("\n", "\r\n");

    /// <summary>
    /// The release notes as plain text for the "What's new" box: Markdown marks are
    /// dropped, headings and list items kept as lines of their own.
    /// </summary>
    public static string PlainNotes(string notes)
    {
        var lines = new List<string>();
        foreach (var raw in (notes ?? "").Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.TrimEnd();
            if (line.Trim() == "---")
                continue;
            line = line.TrimStart('#', ' ');
            line = line.Replace("**", "").Replace("`", "");
            if (line.StartsWith("- ", StringComparison.Ordinal))
                line = "• " + line[2..];
            lines.Add(line);
        }

        // At most one blank line in a row.
        var text = string.Join("\r\n", lines).Trim();
        while (text.Contains("\r\n\r\n\r\n", StringComparison.Ordinal))
            text = text.Replace("\r\n\r\n\r\n", "\r\n\r\n", StringComparison.Ordinal);
        return text;
    }
}
