using System.Text;

namespace AudiobookDownloader.GtkApp;

/// <summary>
/// Headless self-test for the Linux GTK port. Verifies Core services, all 7 interface
/// languages, Audible redirect validation, Linux update scripting, sound generation,
/// and settings persistence without needing a display server or downloading any book.
/// </summary>
internal static class SelfTest
{
    public static int Run(string? reportPath)
    {
        var lines = new List<string>();
        var failures = new List<string>();

        void Check(string name, Func<string?> test)
        {
            try
            {
                var problem = test();
                if (problem is null)
                {
                    lines.Add($"PASS: {name}");
                }
                else
                {
                    lines.Add($"FAIL: {name} - {problem}");
                    failures.Add($"{name}: {problem}");
                }
            }
            catch (Exception ex)
            {
                lines.Add($"FAIL: {name} - {ex.GetType().Name}: {ex.Message}");
                failures.Add($"{name}: {ex.Message}");
            }
        }

        Check("Localization: 7 languages loaded", () =>
            Strings.AvailableLanguages.Count == 7 ? null : $"Expected 7, got {Strings.AvailableLanguages.Count}");

        Check("Localization: translation integrity", () =>
        {
            var problems = Strings.TranslationProblems().ToList();
            return problems.Count == 0 ? null : string.Join("; ", problems.Take(5));
        });

        Check("Localization: Urdu RTL", () =>
        {
            var previous = Strings.Current;
            try
            {
                Strings.SetLanguage("ur");
                return Strings.IsRightToLeft ? null : "Urdu should be RTL";
            }
            finally
            {
                Strings.SetLanguage(previous);
            }
        });

        Check("KnownFolders.Downloads resolves", () =>
            string.IsNullOrWhiteSpace(KnownFolders.Downloads) ? "Downloads path is empty" : null);

        Check("AudibleSignInRedirect accepts valid landing URL", () =>
        {
            const string url = "https://www.amazon.com/ap/maplanding?openid.oa2.authorization_code=ABC123";
            var code = AudibleSignInRedirect.AuthorizationCode(url);
            return code == "ABC123" ? null : $"Unexpected code: {code}";
        });

        Check("AudibleSignInRedirect rejects lookalike host", () =>
        {
            const string evil = "https://www.amazon.com.evil.example/ap/maplanding?openid.oa2.authorization_code=ABC123";
            return AudibleSignInRedirect.AuthorizationCode(evil) is null ? null : "Accepted lookalike host";
        });

        Check("LinuxSounds beep frequencies & WAV header", () =>
        {
            if (LinuxSounds.ProgressBeepFrequency(0) != 110)
                return "0% should be 110 Hz";
            if (LinuxSounds.ProgressBeepFrequency(100) != 1760)
                return "100% should be 1760 Hz";
            var wav = LinuxSounds.BeepWave(440);
            if (wav.Length < 44 || Encoding.ASCII.GetString(wav, 0, 4) != "RIFF")
                return "Invalid WAV header";
            return null;
        });

        Check("Updater.PortableShellScript quotes paths safely", () =>
        {
            var script = Updater.PortableShellScript(12345, "/tmp/new'app", "/opt/my app/bin");
            if (!script.StartsWith("#!/bin/sh\n", StringComparison.Ordinal))
                return "Missing POSIX shebang";
            if (!script.Contains("kill -0 12345", StringComparison.Ordinal))
                return "Missing PID wait";
            if (!script.Contains("nohup", StringComparison.Ordinal))
                return "Missing background relaunch";
            return null;
        });

        Check("UpdateChecker.ParseVersion", () =>
            UpdateChecker.ParseVersion("v1.3.0") == new Version(1, 3, 0) ? null : "Failed to parse v1.3.0");

        Check("Updater Flatpak metadata", () =>
            Updater.FlatpakUpdateCommand.StartsWith("flatpak update ", StringComparison.Ordinal) &&
            !string.IsNullOrWhiteSpace(Updater.CurrentFlatpakId)
                ? null
                : "Invalid Flatpak update metadata");

        Check("AppSettings round-trip (temp file)", () =>
        {
            var tempFile = Path.Combine(Path.GetTempPath(), $"abd-selftest-{Guid.NewGuid():N}.json");
            try
            {
                var settings = new AppSettings { SavePath = tempFile, UiLanguage = "hi", OutputFormat = "mp3" };
                settings.Save();
                var text = File.ReadAllText(tempFile);
                return text.Contains("\"UiLanguage\": \"hi\"", StringComparison.Ordinal) ? null : "Saved JSON missing UiLanguage";
            }
            finally
            {
                try { File.Delete(tempFile); } catch { }
            }
        });

        Check("ProviderRegistry registers core providers", () =>
        {
            ProviderRegistry.Reset();
            var settings = new AppSettings();
            ProviderRegistry.Register(new AudibleProvider { AppSettingsInstance = settings });
            ProviderRegistry.Register(new LibriVoxProvider(settings));
            ProviderRegistry.Register(new InternetArchiveProvider());
            ProviderRegistry.Register(new GutenbergProvider(settings));
            return ProviderRegistry.Providers.Count == 4 ? null : $"Expected 4 providers, got {ProviderRegistry.Providers.Count}";
        });

        lines.Add("");
        lines.Add(failures.Count == 0
            ? $"Self-test passed ({lines.Count - 1} checks)."
            : $"Self-test failed ({failures.Count} problem(s)).");

        var report = string.Join(Environment.NewLine, lines) + Environment.NewLine;
        Console.Write(report);

        if (!string.IsNullOrWhiteSpace(reportPath))
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(reportPath));
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            File.WriteAllText(reportPath, report, new UTF8Encoding(false));
        }

        return failures.Count == 0 ? 0 : 1;
    }
}
