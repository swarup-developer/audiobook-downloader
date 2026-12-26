using System.Globalization;

namespace AudiobookDownloader.GtkApp;

/// <summary>
/// Built-in GTK 4 audiobook player dialog powered by <see cref="LinuxAudioPlayer"/>.
/// Supports play/pause, ±30s seek, chapter navigation, speed control, sleep timer,
/// bookmarks, skip-silence toggle, listening stats, and Orca announcements.
/// </summary>
internal static class PlayerDialog
{
    private static readonly double[] Speeds = [0.5, 0.75, 1.0, 1.25, 1.5, 1.75, 2.0, 2.5, 3.0];

    public static Gtk.Window Show(Gtk.Window parent, AppSettings settings, BookInfo book, string path)
    {
        var bookKey = $"{book.ProviderId}:{book.BookId}";
        var player = new LinuxAudioPlayer(settings, bookKey);
        if (!player.Load(path, out var errorMessage))
        {
            player.Dispose();
            GtkSupport.ShowMessage(parent, Strings.T("Player.Title"), errorMessage ?? Strings.T("Player.NoAudio"));
            return parent;
        }

        var dialog = Gtk.Window.New();
        dialog.SetTitle($"{Strings.T("Player.BookTitle")}: {book.Title}");
        dialog.SetDefaultSize(560, 420);
        dialog.SetModal(true);
        dialog.SetDestroyWithParent(true);
        dialog.SetTransientFor(parent);
        GtkSupport.ApplyDirection(dialog);

        var root = Gtk.Box.New(Gtk.Orientation.Vertical, 10);
        GtkSupport.SetMargin(root, 14);

        var title = Gtk.Label.New($"{book.Title} — {book.Author}");
        title.SetWrap(true);
        title.SetXalign(0f);
        root.Append(title);

        var status = Gtk.Label.New(Strings.T("Player.Opening"));
        status.SetWrap(true);
        status.SetXalign(0f);
        GtkSupport.SetAccessibleName(status, Strings.T("Player.Status"));
        root.Append(status);

        var positionLabel = Gtk.Label.New("00:00:00");
        positionLabel.SetXalign(0f);
        GtkSupport.SetAccessibleName(positionLabel, Strings.T("Player.Position"));
        root.Append(positionLabel);

        // Transport controls
        var controls = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
        var back30 = Gtk.Button.NewWithLabel("-30s");
        var playPause = Gtk.Button.NewWithLabel("Play");
        var fwd30 = Gtk.Button.NewWithLabel("+30s");
        var prevCh = Gtk.Button.NewWithLabel("Prev chapter");
        var nextCh = Gtk.Button.NewWithLabel("Next chapter");
        controls.Append(prevCh);
        controls.Append(back30);
        controls.Append(playPause);
        controls.Append(fwd30);
        controls.Append(nextCh);
        root.Append(controls);

        // Speed and skip silence
        var speedRow = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
        var speedLabel = Gtk.Label.New(Strings.T("Player.Speed"));
        var speedIdx = Array.FindIndex(Speeds, s => Math.Abs(s - player.Speed) < 0.05);
        var speedDrop = Gtk.DropDown.New(
            Gtk.StringList.New([.. Speeds.Select(s => $"{s:0.##}x")]), null);
        speedDrop.SetSelected((uint)Math.Max(0, speedIdx));
        GtkSupport.SetAccessibleName(speedDrop, Strings.T("Player.Speed"));
        var skipSilence = Gtk.CheckButton.NewWithMnemonic(GtkSupport.Mnemonic(Strings.T("Player.SkipSilence")));
        skipSilence.SetActive(settings.SkipSilence);
        GtkSupport.SetAccessibleName(skipSilence, Strings.T("Player.SkipSilence"));
        speedRow.Append(speedLabel);
        speedRow.Append(speedDrop);
        speedRow.Append(skipSilence);
        root.Append(speedRow);

        // Sleep timer
        var sleepRow = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
        var sleepLabel = Gtk.Label.New(Strings.T("Player.Sleep"));
        var sleepOptions = new[] { 0, 5, 10, 15, 30, 45, 60, 90 };
        var sleepDrop = Gtk.DropDown.New(
            Gtk.StringList.New([.. sleepOptions.Select(m =>
                m == 0 ? Strings.T("Player.SleepOff") : string.Format(Strings.T("Player.SleepMinutes"), m))]), null);
        sleepRow.Append(sleepLabel);
        sleepRow.Append(sleepDrop);
        root.Append(sleepRow);

        // Bookmarks
        var bookmarkRow = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
        var bookmarkNote = Gtk.Entry.New();
        bookmarkNote.SetPlaceholderText(Strings.T("Bookmark.NoteLabel"));
        bookmarkNote.SetHexpand(true);
        var addBookmark = Gtk.Button.NewWithLabel("Add");
        var delBookmark = Gtk.Button.NewWithMnemonic(GtkSupport.Mnemonic(Strings.T("Bookmark.Delete")));
        bookmarkRow.Append(bookmarkNote);
        bookmarkRow.Append(addBookmark);
        bookmarkRow.Append(delBookmark);
        root.Append(bookmarkRow);

        var scroller = Gtk.ScrolledWindow.New();
        scroller.SetVexpand(true);
        scroller.SetPolicy(Gtk.PolicyType.Never, Gtk.PolicyType.Automatic);
        var bookmarksList = Gtk.ListBox.New();
        bookmarksList.SetSelectionMode(Gtk.SelectionMode.Single);
        scroller.SetChild(bookmarksList);
        root.Append(scroller);

        var hint = Gtk.Label.New(Strings.T("Player.KeysHint"));
        hint.SetWrap(true);
        hint.SetXalign(0f);
        root.Append(hint);

        var close = Gtk.Button.NewWithMnemonic(GtkSupport.Mnemonic(Strings.T("Common.Close")));
        close.SetHalign(Gtk.Align.End);
        root.Append(close);

        var lastChapter = -1;
        DateTimeOffset? sleepUntil = null;
        var lastTick = DateTimeOffset.Now;
        var disposed = false;

        void AnnounceStatus(string msg)
        {
            status.SetText(msg);
            if (settings.AnnounceStatusChanges)
                GtkSupport.Announce(status, msg);
        }

        void RefreshBookmarks()
        {
            GtkSupport.ClearListBox(bookmarksList);
            if (!settings.Bookmarks.TryGetValue(bookKey, out var list) || list.Count == 0)
            {
                bookmarksList.Append(Gtk.Label.New(Strings.T("Bookmark.None")));
                return;
            }

            foreach (var bm in list)
            {
                var time = TimeSpan.FromSeconds(bm.Seconds).ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture);
                var text = string.IsNullOrWhiteSpace(bm.Note)
                    ? $"{time} (Track {bm.Track + 1})"
                    : $"{time} — {bm.Note} (Track {bm.Track + 1})";
                var row = Gtk.ListBoxRow.New();
                var lbl = Gtk.Label.New(text);
                lbl.SetXalign(0f);
                GtkSupport.SetMargin(lbl, 4);
                row.SetChild(lbl);
                bookmarksList.Append(row);
            }
        }

        void UpdatePlayLabel() => playPause.SetLabel(player.IsPlaying ? "Pause" : "Play");

        void TogglePlay()
        {
            if (player.IsPlaying)
            {
                player.Pause();
                player.FlushListening();
                var time = TimeSpan.FromSeconds(player.PositionSeconds).ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture);
                AnnounceStatus(string.Format(Strings.T("Player.PausedAt"), time));
            }
            else
            {
                player.Play();
                AnnounceStatus(Strings.T("Player.Playing"));
            }
            UpdatePlayLabel();
        }

        void AddBookmark()
        {
            if (!settings.Bookmarks.TryGetValue(bookKey, out var list))
                settings.Bookmarks[bookKey] = list = [];
            list.Add(new Bookmark
            {
                Track = player.TrackIndex,
                Seconds = player.PositionSeconds,
                Note = bookmarkNote.GetText().Trim(),
            });
            settings.Save();
            bookmarkNote.SetText(string.Empty);
            RefreshBookmarks();
            AnnounceStatus(Strings.T("Bookmark.Added"));
        }

        playPause.OnClicked += (_, _) => TogglePlay();
        back30.OnClicked += (_, _) => player.Seek(player.PositionSeconds - 30);
        fwd30.OnClicked += (_, _) => player.Seek(player.PositionSeconds + 30);
        prevCh.OnClicked += (_, _) =>
        {
            if (player.Chapters.Count > 0)
            {
                var idx = Math.Max(0, player.CurrentChapterIndex() - 1);
                player.Seek(player.Chapters[idx].Start.TotalSeconds);
                AnnounceStatus(player.Chapters[idx].Title);
            }
            else if (player.TrackIndex > 0)
            {
                player.SelectTrack(player.TrackIndex - 1);
            }
        };
        nextCh.OnClicked += (_, _) =>
        {
            if (player.Chapters.Count > 0)
            {
                var idx = Math.Min(player.Chapters.Count - 1, player.CurrentChapterIndex() + 1);
                player.Seek(player.Chapters[idx].Start.TotalSeconds);
                AnnounceStatus(player.Chapters[idx].Title);
            }
            else if (player.TrackIndex + 1 < player.TrackCount)
            {
                player.SelectTrack(player.TrackIndex + 1);
            }
        };

        speedDrop.OnNotify += (_, args) =>
        {
            if (args.Pspec.GetName() != "selected")
                return;
            var idx = (int)speedDrop.GetSelected();
            if (idx >= 0 && idx < Speeds.Length)
            {
                player.SetSpeed(Speeds[idx]);
                AnnounceStatus(string.Format(Strings.T("Player.SpeedNow"), Speeds[idx]));
            }
        };

        skipSilence.OnToggled += (_, _) =>
        {
            settings.SkipSilence = skipSilence.GetActive();
            settings.Save();
            if (player.IsPlaying)
                player.Seek(player.PositionSeconds);
        };

        sleepDrop.OnNotify += (_, args) =>
        {
            if (args.Pspec.GetName() != "selected")
                return;
            var idx = (int)sleepDrop.GetSelected();
            var minutes = idx >= 0 && idx < sleepOptions.Length ? sleepOptions[idx] : 0;
            if (minutes <= 0)
            {
                sleepUntil = null;
                AnnounceStatus(Strings.T("Player.SleepCancelled"));
            }
            else
            {
                sleepUntil = DateTimeOffset.Now.AddMinutes(minutes);
                AnnounceStatus(string.Format(Strings.T("Player.SleepSet"), minutes, sleepUntil.Value.ToString("t")));
            }
        };

        addBookmark.OnClicked += (_, _) => AddBookmark();
        delBookmark.OnClicked += (_, _) =>
        {
            var row = bookmarksList.GetSelectedRow();
            if (row is null)
                return;
            var idx = row.GetIndex();
            if (settings.Bookmarks.TryGetValue(bookKey, out var list) && idx >= 0 && idx < list.Count)
            {
                list.RemoveAt(idx);
                settings.Save();
                RefreshBookmarks();
            }
        };
        bookmarksList.OnRowActivated += (_, args) =>
        {
            var idx = args.Row.GetIndex();
            if (settings.Bookmarks.TryGetValue(bookKey, out var list) && idx >= 0 && idx < list.Count)
            {
                var bm = list[idx];
                player.SelectTrack(bm.Track, bm.Seconds);
                AnnounceStatus(Strings.T("Bookmark.Went"));
            }
        };

        player.Ended += () => GtkSupport.OnUi(() =>
        {
            if (disposed)
                return;
            if (player.TrackIndex + 1 < player.TrackCount)
            {
                player.SelectTrack(player.TrackIndex + 1, 0);
                player.Play();
            }
            else
            {
                player.ResetPosition();
                player.FlushListening();
                settings.FinishedBooks[bookKey] = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                settings.Save();
                UpdatePlayLabel();
                AnnounceStatus(Strings.T("Player.Ended"));
            }
        });
        player.Error += msg => GtkSupport.OnUi(() =>
        {
            if (!disposed)
                AnnounceStatus(string.Format(Strings.T("Player.Failed"), msg));
        });

        var timerId = GLib.Functions.TimeoutAdd(0, 1000, () =>
        {
            if (disposed)
                return false;

            var now = DateTimeOffset.Now;
            if (player.IsPlaying)
            {
                player.RecordListening((now - lastTick).TotalSeconds);
                if (sleepUntil is { } target && now >= target)
                {
                    sleepUntil = null;
                    player.Pause();
                    UpdatePlayLabel();
                    AnnounceStatus(Strings.T("Player.SleepDone"));
                }
            }
            lastTick = now;

            var pos = TimeSpan.FromSeconds(player.PositionSeconds).ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture);
            var chIdx = player.CurrentChapterIndex();
            var labelText = chIdx >= 0 && chIdx < player.Chapters.Count
                ? $"{pos} — {player.Chapters[chIdx].Title}"
                : $"{pos} — {player.TrackIndex + 1}/{player.TrackCount}";
            positionLabel.SetText(labelText);

            if (settings.AnnounceChapters && chIdx >= 0 && chIdx != lastChapter)
            {
                lastChapter = chIdx;
                AnnounceStatus($"{Strings.T("Player.Chapter")}: {player.Chapters[chIdx].Title}");
            }

            return true;
        });

        var keys = Gtk.EventControllerKey.New();
        keys.OnKeyPressed += (_, args) =>
        {
            if (args.Keyval == GtkSupport.KeyEscape)
            {
                dialog.Close();
                return true;
            }
            var focusInText = dialog.GetFocus() is Gtk.Entry;
            if (args.Keyval == GtkSupport.KeySpace && !focusInText)
            {
                TogglePlay();
                return true;
            }
            if (args.Keyval == GtkSupport.KeyLeft && !focusInText)
            {
                player.Seek(player.PositionSeconds - 30);
                return true;
            }
            if (args.Keyval == GtkSupport.KeyRight && !focusInText)
            {
                player.Seek(player.PositionSeconds + 30);
                return true;
            }
            if (GtkSupport.HasCtrl(args.State) && args.Keyval is GtkSupport.KeyB or GtkSupport.KeyBUpper)
            {
                AddBookmark();
                return true;
            }
            return false;
        };
        dialog.AddController(keys);

        close.OnClicked += (_, _) => dialog.Close();
        dialog.OnCloseRequest += (_, _) =>
        {
            disposed = true;
            GLib.Functions.SourceRemove(timerId);
            player.Dispose();
            return false;
        };

        RefreshBookmarks();
        dialog.SetChild(root);
        dialog.Present();
        playPause.GrabFocus();

        player.Play();
        UpdatePlayLabel();
        AnnounceStatus(Strings.T("Player.Playing"));
        return dialog;
    }
}
