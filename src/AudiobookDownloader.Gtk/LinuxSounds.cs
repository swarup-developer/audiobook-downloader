using System.Diagnostics;

namespace AudiobookDownloader.GtkApp;

/// <summary>
/// NVDA-pitched progress beeps for Linux: generates the same 40 ms sine wave WAV
/// as the Windows app and plays it using PipeWire (<c>pw-play</c>), PulseAudio
/// (<c>paplay</c>), ALSA (<c>aplay</c>), or <c>ffplay</c>. Silently skips if no
/// audio utility is installed or no audio device is available.
/// </summary>
internal static class LinuxSounds
{
    private const int SampleRate = 44100;
    private static readonly object Gate = new();
    private static readonly Dictionary<int, string> CachedFiles = [];
    private static readonly string CacheDir = Path.Combine(Path.GetTempPath(), "audiobook-downloader-beeps");
    private static string? _player;
    private static bool _playerLookedUp;
    private static Process? _activeBeep;

    /// <summary>NVDA's pitch for a progress bar: 110 Hz at 0%, one octave higher every 25%, 1760 Hz at 100%.</summary>
    public static int ProgressBeepFrequency(int percent) =>
        (int)Math.Round(110 * Math.Pow(2, Math.Clamp(percent, 0, 100) / 25.0));

    /// <summary>Plays a 40 ms beep pitched for <paramref name="percent"/>.</summary>
    public static void ProgressBeep(int percent)
    {
        var player = ResolvePlayer();
        if (player is null)
            return;

        try
        {
            var file = GetOrCreateBeepFile(ProgressBeepFrequency(percent));
            var psi = new ProcessStartInfo
            {
                FileName = player,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };

            if (Path.GetFileName(player) == "ffplay")
            {
                psi.ArgumentList.Add("-nodisp");
                psi.ArgumentList.Add("-autoexit");
                psi.ArgumentList.Add("-loglevel");
                psi.ArgumentList.Add("quiet");
            }
            else if (Path.GetFileName(player) == "aplay")
            {
                psi.ArgumentList.Add("-q");
            }

            psi.ArgumentList.Add(file);
            lock (Gate)
            {
                if (_activeBeep is { } prev)
                {
                    try { if (!prev.HasExited) prev.Kill(); } catch { }
                    prev.Dispose();
                    _activeBeep = null;
                }

                var proc = Process.Start(psi);
                if (proc is not null)
                {
                    _activeBeep = proc;
                    proc.EnableRaisingEvents = true;
                    proc.Exited += (_, _) =>
                    {
                        lock (Gate)
                        {
                            if (ReferenceEquals(_activeBeep, proc))
                                _activeBeep = null;
                        }
                        proc.Dispose();
                    };
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Could not play progress beep: {ex.Message}");
        }
    }

    private static string? ResolvePlayer()
    {
        lock (Gate)
        {
            if (_playerLookedUp)
                return _player;
            _playerLookedUp = true;

            foreach (var candidate in new[] { "pw-play", "paplay", "aplay", "ffplay" })
            {
                var found = GtkSupport.FindOnPath(candidate);
                if (found is not null)
                {
                    _player = found;
                    break;
                }
            }
            return _player;
        }
    }

    private static string GetOrCreateBeepFile(int frequency)
    {
        lock (Gate)
        {
            if (CachedFiles.TryGetValue(frequency, out var existing) && File.Exists(existing))
                return existing;

            Directory.CreateDirectory(CacheDir);
            var path = Path.Combine(CacheDir, $"beep-{frequency}.wav");
            if (!File.Exists(path))
                File.WriteAllBytes(path, BeepWave(frequency));

            CachedFiles[frequency] = path;
            return path;
        }
    }

    internal static byte[] BeepWave(int frequency)
    {
        var samples = new float[SampleRate * 40 / 1000];
        var fade = SampleRate * 4 / 1000;
        for (var i = 0; i < samples.Length; i++)
        {
            var envelope = Math.Min(1.0, Math.Min(i, samples.Length - 1 - i) / (double)fade);
            samples[i] = (float)(0.35 * envelope * Math.Sin(2 * Math.PI * frequency * i / SampleRate));
        }
        return ToWave(samples);
    }

    private static byte[] ToWave(float[] samples)
    {
        using var stream = new MemoryStream(44 + samples.Length * 2);
        using var w = new BinaryWriter(stream);
        w.Write("RIFF"u8);
        w.Write(36 + samples.Length * 2);
        w.Write("WAVE"u8);
        w.Write("fmt "u8);
        w.Write(16);
        w.Write((short)1);
        w.Write((short)1);
        w.Write(SampleRate);
        w.Write(SampleRate * 2);
        w.Write((short)2);
        w.Write((short)16);
        w.Write("data"u8);
        w.Write(samples.Length * 2);
        foreach (var s in samples)
            w.Write((short)Math.Round(Math.Clamp(s, -1f, 1f) * short.MaxValue));
        w.Flush();
        return stream.ToArray();
    }
}
