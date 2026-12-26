using System.Globalization;

namespace AudiobookDownloader.GtkApp;

/// <summary>Modal dialogs for format choice, book details, about, shortcuts, stats, and updates.</summary>
internal static class Dialogs
{
    public static void ShowDownloadFormat(
        Gtk.Window parent,
        string what,
        IReadOnlyList<(string Code, string Text)> options,
        string? preselect,
        Action<string?> onChosen)
    {
        var dialog = Gtk.Window.New();
        dialog.SetTitle(string.Format(Strings.T("DownloadFormat.Title"), what));
        dialog.SetDefaultSize(460, 180);
        dialog.SetModal(true);
        dialog.SetDestroyWithParent(true);
        dialog.SetTransientFor(parent);
        GtkSupport.ApplyDirection(dialog);

        var decided = false;
        void Finish(string? code)
        {
            if (decided)
                return;
            decided = true;
            dialog.Close();
            onChosen(code);
        }

        var root = Gtk.Box.New(Gtk.Orientation.Vertical, 12);
        GtkSupport.SetMargin(root, 16);

        var label = Gtk.Label.NewWithMnemonic(GtkSupport.Mnemonic(Strings.T("DownloadFormat.Label")));
        label.SetXalign(0f);
        root.Append(label);

        var start = Math.Max(0, options.ToList().FindIndex(o =>
            string.Equals(o.Code, preselect, StringComparison.OrdinalIgnoreCase)));
        var dropDown = Gtk.DropDown.New(Gtk.StringList.New([.. options.Select(o => o.Text)]), null);
        dropDown.SetSelected((uint)start);
        dropDown.SetHexpand(true);
        label.SetMnemonicWidget(dropDown);
        GtkSupport.SetAccessibleName(dropDown, Strings.T("DownloadFormat.Label"));
        root.Append(dropDown);

        var buttons = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
        buttons.SetHalign(Gtk.Align.End);
        var cancel = Gtk.Button.NewWithMnemonic(GtkSupport.Mnemonic(Strings.T("Common.Cancel")));
        var confirm = Gtk.Button.NewWithMnemonic(GtkSupport.Mnemonic(Strings.T("DownloadFormat.Now")));
        GtkSupport.SetAccessibleName(cancel, Strings.T("Common.Cancel"));
        GtkSupport.SetAccessibleName(confirm, Strings.T("DownloadFormat.Now"));

        cancel.OnClicked += (_, _) => Finish(null);
        confirm.OnClicked += (_, _) =>
        {
            var idx = (int)dropDown.GetSelected();
            Finish(idx >= 0 && idx < options.Count ? options[idx].Code : options[0].Code);
        };

        var keys = Gtk.EventControllerKey.New();
        keys.OnKeyPressed += (_, args) =>
        {
            if (args.Keyval == GtkSupport.KeyEscape)
            {
                Finish(null);
                return true;
            }
            if (args.Keyval is GtkSupport.KeyReturn or GtkSupport.KeyEnterKp)
            {
                var idx = (int)dropDown.GetSelected();
                Finish(idx >= 0 && idx < options.Count ? options[idx].Code : options[0].Code);
                return true;
            }
            return false;
        };
        dialog.AddController(keys);
        dialog.OnCloseRequest += (_, _) =>
        {
            if (!decided)
            {
                decided = true;
                onChosen(null);
            }
            return false;
        };

        buttons.Append(cancel);
        buttons.Append(confirm);
        root.Append(buttons);

        dialog.SetChild(root);
        dialog.Present();
        dropDown.GrabFocus();
    }

    public static void ShowReadOnlyText(Gtk.Window parent, string title, string content)
    {
        var dialog = Gtk.Window.New();
        dialog.SetTitle(title);
        dialog.SetDefaultSize(660, 460);
        dialog.SetModal(true);
        dialog.SetDestroyWithParent(true);
        dialog.SetTransientFor(parent);
        GtkSupport.ApplyDirection(dialog);

        var root = Gtk.Box.New(Gtk.Orientation.Vertical, 10);
        GtkSupport.SetMargin(root, 12);

        var scroller = Gtk.ScrolledWindow.New();
        scroller.SetVexpand(true);
        scroller.SetHexpand(true);
        scroller.SetPolicy(Gtk.PolicyType.Automatic, Gtk.PolicyType.Automatic);

        var view = Gtk.TextView.New();
        view.SetEditable(false);
        view.SetCursorVisible(true);
        view.SetWrapMode(Gtk.WrapMode.WordChar);
        GtkSupport.SetText(view, content);
        GtkSupport.SetAccessibleName(view, title);
        scroller.SetChild(view);
        root.Append(scroller);

        var close = Gtk.Button.NewWithMnemonic(GtkSupport.Mnemonic(Strings.T("Common.Close")));
        close.SetHalign(Gtk.Align.End);
        GtkSupport.SetAccessibleName(close, Strings.T("Common.Close"));
        close.OnClicked += (_, _) => dialog.Close();
        root.Append(close);

        var keys = Gtk.EventControllerKey.New();
        keys.OnKeyPressed += (_, args) =>
        {
            if (args.Keyval == GtkSupport.KeyEscape)
            {
                dialog.Close();
                return true;
            }
            return false;
        };
        dialog.AddController(keys);

        dialog.SetChild(root);
        dialog.Present();
        view.GrabFocus();
    }

    public static void ShowAbout(Gtk.Window parent)
    {
        var version = typeof(Dialogs).Assembly.GetName().Version?.ToString(3) ?? "2.0.0";
        var lines = new[]
        {
            Strings.T("About.Heading"),
            string.Format(Strings.T("About.Version"), version),
            "",
            Strings.T("About.Summary"),
            "",
            Strings.T("About.Accessibility"),
            "",
            Strings.T("About.Providers"),
            "",
            $"{Strings.T("About.SettingsFolder")} {AppSettings.SettingsFolder}",
            $"Log: {Log.FilePath}",
            "",
            Strings.T("About.Licence"),
        };
        ShowReadOnlyText(parent, Strings.T("About.Title"), string.Join(Environment.NewLine, lines));
    }

    public static void ShowShortcuts(Gtk.Window parent)
    {
        var lines = new[]
        {
            Strings.T("Help.Intro"),
            "",
            "Ctrl+F      Focus search box",
            "Enter       Search (in search box) or download selected book",
            "Ctrl+D      Download selected book",
            "Ctrl+P      Play downloaded book",
            "Ctrl+I      Show book details",
            "Ctrl+R / F5 Reload book list",
            "Ctrl+O      Open download folder",
            "Ctrl+B      Back up finished books",
            "Ctrl+,      Open Settings",
            "F1          Show keyboard shortcuts",
            "Escape      Cancel active download or close dialog",
            "Ctrl+Q      Exit",
            "",
            "Player:",
            "Space       Play / Pause",
            "Left / Right Seek -30s / +30s",
            "Ctrl+B      Add bookmark",
            "Escape      Close player",
        };
        ShowReadOnlyText(parent, Strings.T("Help.Title"), string.Join(Environment.NewLine, lines));
    }

    public static void ShowStats(Gtk.Window parent, AppSettings settings)
    {
        var today = DateTime.Today;
        var todayKey = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var todaySec = settings.ListeningLog.GetValueOrDefault(todayKey);

        var weekSec = 0.0;
        var monthSec = 0.0;
        var totalSec = 0.0;
        foreach (var (dateStr, seconds) in settings.ListeningLog)
        {
            totalSec += seconds;
            if (!DateTime.TryParseExact(dateStr, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                continue;
            if ((today - date).TotalDays is >= 0 and < 7)
                weekSec += seconds;
            if (date.Year == today.Year && date.Month == today.Month)
                monthSec += seconds;
        }

        var streak = 0;
        for (var d = today; ; d = d.AddDays(-1))
        {
            var key = d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (settings.ListeningLog.TryGetValue(key, out var s) && s >= 60)
                streak++;
            else
                break;
        }

        string FormatDuration(double sec)
        {
            var ts = TimeSpan.FromSeconds(Math.Max(0, sec));
            return string.Format(Strings.T("Stats.Duration"), (int)ts.TotalHours, ts.Minutes);
        }

        var monthPrefix = today.ToString("yyyy-MM", CultureInfo.InvariantCulture);
        var finishedThisMonth = settings.FinishedBooks.Values.Count(v => v.StartsWith(monthPrefix, StringComparison.Ordinal));

        var lines = new[]
        {
            $"{Strings.T("Stats.Today")}: {FormatDuration(todaySec)}",
            $"{Strings.T("Stats.Week")}: {FormatDuration(weekSec)}",
            $"{Strings.T("Stats.Month")}: {FormatDuration(monthSec)}",
            $"{Strings.T("Stats.Total")}: {FormatDuration(totalSec)}",
            $"{Strings.T("Stats.Streak")}: {streak}",
            $"{Strings.T("Stats.Finished")}: {settings.FinishedBooks.Count}",
            $"{Strings.T("Stats.FinishedMonth")}: {finishedThisMonth}",
        };
        ShowReadOnlyText(parent, Strings.T("Stats.Title"), string.Join(Environment.NewLine, lines));
    }

    public static void ShowUpdate(Gtk.Window parent, UpdateInfo update, Action? quitApp = null)
    {
        var dialog = Gtk.Window.New();
        dialog.SetTitle(Strings.T("Update.Title"));
        dialog.SetDefaultSize(560, 380);
        dialog.SetModal(true);
        dialog.SetDestroyWithParent(true);
        dialog.SetTransientFor(parent);
        GtkSupport.ApplyDirection(dialog);

        var root = Gtk.Box.New(Gtk.Orientation.Vertical, 10);
        GtkSupport.SetMargin(root, 14);

        var current = typeof(Dialogs).Assembly.GetName().Version?.ToString(3) ?? "2.0.0";
        var isFlatpak = Updater.IsFlatpak;
        var flatpakBundleUrl = isFlatpak && update.InstallerUrl?.EndsWith(".flatpak", StringComparison.OrdinalIgnoreCase) == true
            ? update.InstallerUrl
            : null;
        var currentCommand = Updater.FlatpakUpdateCommand;
        var headingText = isFlatpak
            ? flatpakBundleUrl is not null
                ? $"{string.Format(Strings.T("Update.Available"), update.Latest, current)}\n\nRunning as Flatpak ({Updater.CurrentFlatpakId}). Click Update Flatpak to download and install the new GitHub Release bundle automatically."
                : $"{string.Format(Strings.T("Update.Available"), update.Latest, current)}\n\nRunning as Flatpak ({Updater.CurrentFlatpakId}). You can update automatically below or run:\n{Updater.FlatpakUpdateCommand}"
            : string.Format(Strings.T("Update.Available"), update.Latest, current);
        var heading = Gtk.Label.New(headingText);
        heading.SetXalign(0f);
        heading.SetWrap(true);
        heading.SetSelectable(true);
        root.Append(heading);

        var scroller = Gtk.ScrolledWindow.New();
        scroller.SetVexpand(true);
        scroller.SetPolicy(Gtk.PolicyType.Automatic, Gtk.PolicyType.Automatic);
        var notes = Gtk.TextView.New();
        notes.SetEditable(false);
        notes.SetWrapMode(Gtk.WrapMode.WordChar);
        var plain = Updater.PlainNotes(update.Notes);
        GtkSupport.SetText(notes, string.IsNullOrWhiteSpace(plain) ? Strings.T("Update.NoNotes") : plain);
        GtkSupport.SetAccessibleName(notes, Strings.T("Update.WhatsNew"));
        scroller.SetChild(notes);
        root.Append(scroller);

        var progress = Gtk.ProgressBar.New();
        progress.SetShowText(true);
        progress.SetVisible(false);
        root.Append(progress);

        var status = Gtk.Label.New(string.Empty);
        status.SetXalign(0f);
        status.SetWrap(true);
        root.Append(status);

        var buttons = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
        buttons.SetHalign(Gtk.Align.End);
        var cancel = Gtk.Button.NewWithMnemonic(GtkSupport.Mnemonic(Strings.T("Common.Cancel")));
        var applyBtn = Gtk.Button.NewWithMnemonic(GtkSupport.Mnemonic(
            isFlatpak ? "Update Flatpak" : Strings.T("Update.Update")));
        applyBtn.AddCssClass("suggested-action");

        if (isFlatpak)
        {
            var copyCmd = Gtk.Button.NewWithLabel("Copy command");
            copyCmd.OnClicked += (_, _) =>
            {
                Gdk.Display.GetDefault()?.GetClipboard().SetText(currentCommand);
                status.SetText($"Copied: {currentCommand}");
                GtkSupport.Announce(status, "Update command copied to clipboard.");
            };
            buttons.Append(copyCmd);

            var openRelease = Gtk.Button.NewWithLabel("Open release page");
            openRelease.OnClicked += (_, _) =>
            {
                try { GtkSupport.OpenWithDesktop(update.Url); }
                catch (Exception ex) { status.SetText(ex.Message); }
            };
            buttons.Append(openRelease);
        }

        buttons.Append(cancel);
        buttons.Append(applyBtn);
        root.Append(buttons);

        CancellationTokenSource? cts = null;
        cancel.OnClicked += (_, _) =>
        {
            cts?.Cancel();
            dialog.Close();
        };

        var fileUrl = Updater.FileFor(update, Updater.IsInstalled());
        applyBtn.OnClicked += async (_, _) =>
        {
            if (isFlatpak)
            {
                applyBtn.SetSensitive(false);
                progress.SetVisible(true);
                cts = new CancellationTokenSource();

                if (flatpakBundleUrl is not null)
                {
                    status.SetText(Strings.T("Update.Downloading"));
                    try
                    {
                        var percentProgress = new Progress<int>(p => GtkSupport.OnUi(() =>
                        {
                            progress.SetFraction(p / 100.0);
                            progress.SetText($"{p}%");
                        }));
                        var bundlePath = await Updater.DownloadFlatpakBundleAsync(flatpakBundleUrl, percentProgress, cts.Token);
                        GtkSupport.OnUi(() => status.SetText("Installing Flatpak update…"));
                        var (ok, message, cmd) = await Updater.TryInstallFlatpakBundleAsync(bundlePath, cts.Token);
                        currentCommand = cmd;
                        GtkSupport.OnUi(() =>
                        {
                            progress.SetVisible(false);
                            status.SetText(message);
                            GtkSupport.Announce(status, message, highPriority: true);
                            if (!ok)
                                applyBtn.SetSensitive(true);
                        });
                    }
                    catch (OperationCanceledException)
                    {
                        GtkSupport.OnUi(() =>
                        {
                            progress.SetVisible(false);
                            status.SetText(Strings.T("Update.Cancelled"));
                            applyBtn.SetSensitive(true);
                        });
                    }
                    catch (Exception ex)
                    {
                        GtkSupport.OnUi(() =>
                        {
                            progress.SetVisible(false);
                            status.SetText(string.Format(Strings.T("Update.Failed"), ex.Message));
                            applyBtn.SetSensitive(true);
                        });
                    }
                    return;
                }

                progress.Pulse();
                status.SetText("Checking for Flatpak update…");
                var (updated, updateMsg) = await Updater.TryUpdateFlatpakAsync(cts.Token);
                GtkSupport.OnUi(() =>
                {
                    progress.SetVisible(false);
                    status.SetText(updateMsg);
                    GtkSupport.Announce(status, updateMsg, highPriority: true);
                    if (!updated)
                        applyBtn.SetSensitive(true);
                });
                return;
            }

            if (string.IsNullOrWhiteSpace(fileUrl))
            {
                GtkSupport.OpenWithDesktop(update.Url);
                dialog.Close();
                return;
            }

            applyBtn.SetSensitive(false);
            progress.SetVisible(true);
            status.SetText(Strings.T("Update.Downloading"));
            cts = new CancellationTokenSource();

            try
            {
                var percentProgress = new Progress<int>(p => GtkSupport.OnUi(() =>
                {
                    progress.SetFraction(p / 100.0);
                    progress.SetText($"{p}%");
                }));
                var path = await Updater.DownloadAsync(fileUrl, percentProgress, cts.Token);
                GtkSupport.OnUi(() =>
                {
                    status.SetText(Strings.T("Update.Installing"));
                    try
                    {
                        var isPackage =
                            path.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase) ||
                            path.EndsWith(".deb", StringComparison.OrdinalIgnoreCase) ||
                            path.EndsWith(".rpm", StringComparison.OrdinalIgnoreCase) ||
                            path.EndsWith(".flatpak", StringComparison.OrdinalIgnoreCase) ||
                            path.EndsWith(".AppImage", StringComparison.OrdinalIgnoreCase) ||
                            Updater.IsInstalled();

                        Updater.Apply(path, Updater.IsInstalled());
                        dialog.Close();
                        if (!isPackage)
                            quitApp?.Invoke();
                    }
                    catch (Exception ex)
                    {
                        applyBtn.SetSensitive(true);
                        status.SetText(string.Format(Strings.T("Update.Failed"), ex.Message));
                    }
                });
            }
            catch (OperationCanceledException)
            {
                GtkSupport.OnUi(() =>
                {
                    status.SetText(Strings.T("Update.Cancelled"));
                    applyBtn.SetSensitive(true);
                });
            }
            catch (Exception ex)
            {
                GtkSupport.OnUi(() =>
                {
                    status.SetText(string.Format(Strings.T("Update.Failed"), ex.Message));
                    applyBtn.SetSensitive(true);
                });
            }
        };

        dialog.SetChild(root);
        dialog.Present();
        applyBtn.GrabFocus();
    }
}
