using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;

namespace AudiobookDownloader.GtkApp;

/// <summary>
/// Lightweight Linux audio player backed by <c>ffplay</c> (FFmpeg). Supports play/pause,
/// seeking, speed control (0.5x to 3.0x), M4B chapter navigation via <see cref="Mp4Chapters"/>,
/// multi-file chapter folders, LibriVox zip extraction, and resume positions.
/// </summary>
internal sealed class LinuxAudioPlayer : IDisposable
{
    private readonly AppSettings _settings;
    private readonly string _bookKey;
    private readonly List<string> _tracks = [];
    private readonly List<(string Title, TimeSpan Start)> _chapters = [];

    private Process? _process;
    private DateTimeOffset _playStartedAt;
    private double _offsetSeconds;
    private double _unsavedListeningSeconds;
    private double _speed;
    private bool _isPlaying;
    private bool _disposed;

    public int TrackIndex { get; private set; }
    public int TrackCount => _tracks.Count;
    public IReadOnlyList<(string Title, TimeSpan Start)> Chapters => _chapters;
    public bool IsPlaying => _isPlaying;
    public double Speed => _speed;
    public string CurrentTrackPath => TrackIndex >= 0 && TrackIndex < _tracks.Count ? _tracks[TrackIndex] : string.Empty;

    public double PositionSeconds
    {
        get
        {
            if (!_isPlaying)
                return _offsetSeconds;
            var elapsed = (DateTimeOffset.Now - _playStartedAt).TotalSeconds * _speed;
            return Math.Max(0, _offsetSeconds + elapsed);
        }
    }

    public event Action? Ended;
    public event Action<string>? Error;

    public LinuxAudioPlayer(AppSettings settings, string bookKey)
    {
        _settings = settings;
        _bookKey = bookKey;
        _speed = Math.Clamp(settings.PlaybackSpeed, 0.5, 3.0);
    }

    public static bool IsAvailable => GtkSupport.FindOnPath("ffplay") is not null;

    /// <summary>Loads an audio file, folder of tracks, or LibriVox zip archive.</summary>
    public bool Load(string path, out string? errorMessage)
    {
        errorMessage = null;
        _tracks.Clear();
        _chapters.Clear();

        if (!IsAvailable)
        {
            errorMessage = "ffplay (FFmpeg) is not installed.";
            return false;
        }

        if (Directory.Exists(path))
        {
            _tracks.AddRange(AudioFilesIn(path));
        }
        else if (File.Exists(path) && path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            var extracted = ExtractZip(path);
            if (extracted is not null)
                _tracks.AddRange(AudioFilesIn(extracted));
        }
        else if (File.Exists(path))
        {
            _tracks.Add(path);
        }

        if (_tracks.Count == 0)
        {
            errorMessage = Strings.T("Player.NoAudio");
            return false;
        }

        if (_tracks.Count == 1 &&
            (_tracks[0].EndsWith(".m4b", StringComparison.OrdinalIgnoreCase) ||
             _tracks[0].EndsWith(".m4a", StringComparison.OrdinalIgnoreCase) ||
             _tracks[0].EndsWith(".mp4", StringComparison.OrdinalIgnoreCase)))
        {
            _chapters.AddRange(Mp4Chapters.Read(_tracks[0]));
        }

        if (_settings.PlaybackPositions.TryGetValue(_bookKey, out var savedSeconds) && savedSeconds > 0)
            _offsetSeconds = savedSeconds;

        return true;
    }

    public void Play()
    {
        if (_disposed || _tracks.Count == 0)
            return;

        StopProcess();
        var ffplay = GtkSupport.FindOnPath("ffplay");
        if (ffplay is null)
        {
            Error?.Invoke("ffplay (FFmpeg) is not installed.");
            return;
        }

        var psi = new ProcessStartInfo
        {
            FileName = ffplay,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        psi.ArgumentList.Add("-nodisp");
        psi.ArgumentList.Add("-autoexit");
        psi.ArgumentList.Add("-loglevel");
        psi.ArgumentList.Add("error");
        if (_offsetSeconds > 0.5)
        {
            psi.ArgumentList.Add("-ss");
            psi.ArgumentList.Add(_offsetSeconds.ToString("0.00", CultureInfo.InvariantCulture));
        }

        var filter = BuildAudioFilter(_speed, _settings.SkipSilence);
        if (!string.IsNullOrEmpty(filter))
        {
            psi.ArgumentList.Add("-af");
            psi.ArgumentList.Add(filter);
        }

        psi.ArgumentList.Add(_tracks[TrackIndex]);

        try
        {
            var process = Process.Start(psi);
            if (process is null)
            {
                Error?.Invoke("Could not start ffplay.");
                return;
            }

            _process = process;
            _playStartedAt = DateTimeOffset.Now;
            _isPlaying = true;
            process.EnableRaisingEvents = true;
            process.Exited += (_, _) =>
            {
                if (_disposed || !ReferenceEquals(_process, process))
                    return;

                var exitCode = 0;
                try { exitCode = process.ExitCode; } catch { }
                _isPlaying = false;
                _process = null;

                if (exitCode == 0)
                    Ended?.Invoke();
            };
        }
        catch (Exception ex)
        {
            _isPlaying = false;
            Error?.Invoke(ex.Message);
        }
    }

    public void Pause()
    {
        if (!_isPlaying)
            return;
        _offsetSeconds = PositionSeconds;
        StopProcess();
        SavePosition();
    }

    public void Seek(double seconds)
    {
        var wasPlaying = _isPlaying;
        _offsetSeconds = Math.Max(0, seconds);
        if (wasPlaying)
            Play();
        else
            SavePosition();
    }

    public void SetSpeed(double speed)
    {
        speed = Math.Clamp(speed, 0.5, 3.0);
        var wasPlaying = _isPlaying;
        if (wasPlaying)
            _offsetSeconds = PositionSeconds;
        _speed = speed;
        _settings.PlaybackSpeed = speed;
        _settings.Save();
        if (wasPlaying)
            Play();
    }

    public void SelectTrack(int index, double startSeconds = 0)
    {
        if (index < 0 || index >= _tracks.Count)
            return;
        var wasPlaying = _isPlaying;
        TrackIndex = index;
        _offsetSeconds = Math.Max(0, startSeconds);
        if (wasPlaying)
            Play();
    }

    public int CurrentChapterIndex()
    {
        if (_chapters.Count == 0)
            return -1;
        var pos = TimeSpan.FromSeconds(PositionSeconds);
        var idx = 0;
        for (var i = 0; i < _chapters.Count; i++)
        {
            if (_chapters[i].Start <= pos)
                idx = i;
            else
                break;
        }
        return idx;
    }

    public void SavePosition()
    {
        _settings.PlaybackPositions[_bookKey] = PositionSeconds;
        _settings.Save();
    }

    public void RecordListening(double elapsedSeconds, bool flushNow = false)
    {
        if (elapsedSeconds > 0)
            _unsavedListeningSeconds += elapsedSeconds;

        if (!flushNow && _unsavedListeningSeconds < 30)
            return;

        FlushListening();
    }

    public void FlushListening()
    {
        if (_unsavedListeningSeconds <= 0)
            return;

        var today = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        _settings.ListeningLog[today] = _settings.ListeningLog.GetValueOrDefault(today) + _unsavedListeningSeconds;
        _unsavedListeningSeconds = 0;
        _settings.Save();
    }

    public void ResetPosition()
    {
        _offsetSeconds = 0;
        _settings.PlaybackPositions.Remove(_bookKey);
        _settings.Save();
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _offsetSeconds = PositionSeconds;
        StopProcess();
        FlushListening();
        SavePosition();
    }

    private void StopProcess()
    {
        var proc = Interlocked.Exchange(ref _process, null);
        _isPlaying = false;
        if (proc is null)
            return;

        try
        {
            if (!proc.HasExited)
                proc.Kill(entireProcessTree: true);
        }
        catch { }
        finally
        {
            proc.Dispose();
        }
    }

    private static string BuildAudioFilter(double speed, bool skipSilence)
    {
        var filters = new List<string>();
        if (skipSilence)
            filters.Add("silenceremove=stop_periods=-1:stop_duration=0.8:stop_threshold=-40dB");

        // FFmpeg atempo supports 0.5..2.0 per stage; chain two stages above 2.0.
        if (Math.Abs(speed - 1.0) > 0.01)
        {
            if (speed > 2.0)
            {
                filters.Add("atempo=2.0");
                filters.Add($"atempo={(speed / 2.0).ToString("0.00", CultureInfo.InvariantCulture)}");
            }
            else
            {
                filters.Add($"atempo={speed.ToString("0.00", CultureInfo.InvariantCulture)}");
            }
        }

        return string.Join(',', filters);
    }

    private static IEnumerable<string> AudioFilesIn(string folder)
    {
        string[] extensions = [".m4b", ".mp3", ".m4a", ".mp4", ".ogg", ".opus", ".flac", ".wav"];
        return Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Where(f => extensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase);
    }

    private static string? ExtractZip(string zipPath)
    {
        try
        {
            var folder = Path.Combine(Path.GetDirectoryName(zipPath)!, Path.GetFileNameWithoutExtension(zipPath));
            if (!Directory.Exists(folder))
                ZipFile.ExtractToDirectory(zipPath, folder);
            return folder;
        }
        catch (Exception ex)
        {
            Log.Warn($"Could not unzip {zipPath}: {ex.Message}");
            return null;
        }
    }
}
