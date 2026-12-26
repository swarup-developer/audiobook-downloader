namespace AudiobookDownloader.GtkApp;

/// <summary>
/// Tabbed GTK 4 Settings dialog covering all sections: General, Downloads,
/// Audible, Language (all 7 interface languages + per-source book languages),
/// and Accessibility.
/// </summary>
internal static class SettingsDialog
{
    public static void Show(
        Gtk.Window parent,
        AppSettings settings,
        AudibleProvider audible,
        Action onSaved)
    {
        var dialog = Gtk.Window.New();
        dialog.SetTitle(Strings.T("Settings.Title"));
        dialog.SetDefaultSize(660, 520);
        dialog.SetModal(true);
        dialog.SetDestroyWithParent(true);
        dialog.SetTransientFor(parent);
        GtkSupport.ApplyDirection(dialog);

        var root = Gtk.Box.New(Gtk.Orientation.Vertical, 10);
        GtkSupport.SetMargin(root, 12);

        var notebook = Gtk.Notebook.New();
        notebook.SetVexpand(true);
        notebook.SetHexpand(true);
        GtkSupport.SetAccessibleName(notebook, Strings.T("Settings.Sections"));
        root.Append(notebook);

        var applyActions = new List<Action>();

        // 1. General
        var generalPage = NewPage();
        var folderRow = NewPathRow(
            Strings.T("Set.OutputFolder"),
            settings.OutputFolder,
            out var outputFolderEntry,
            Strings.T("Set.ChooseFolder"));
        generalPage.Append(folderRow);
        applyActions.Add(() =>
        {
            var val = outputFolderEntry.GetText().Trim();
            if (!string.IsNullOrWhiteSpace(val))
                settings.OutputFolder = val;
        });

        var backupEnabled = NewCheck(Strings.T("Set.Backup"), settings.BackupEnabled);
        var backupRow = NewPathRow(
            Strings.T("Set.BackupFolder"),
            settings.BackupFolder,
            out var backupFolderEntry,
            Strings.T("Set.ChooseBackupFolder"));
        generalPage.Append(backupEnabled);
        generalPage.Append(backupRow);
        applyActions.Add(() =>
        {
            settings.BackupEnabled = backupEnabled.GetActive();
            settings.BackupFolder = backupFolderEntry.GetText().Trim();
        });

        var rememberProvider = NewCheck(Strings.T("Set.RememberProvider"), settings.RememberLastProvider);
        var notifyEach = NewCheck(Strings.T("Set.Notify"), settings.NotifyEachDownload);
        var openWhenDone = NewCheck(Strings.T("Set.OpenWhenDone"), settings.OpenFolderWhenFinished);
        var checkUpdates = NewCheck(Strings.T("Set.CheckUpdates"), settings.CheckForUpdates);
        generalPage.Append(rememberProvider);
        generalPage.Append(notifyEach);
        generalPage.Append(openWhenDone);
        generalPage.Append(checkUpdates);
        applyActions.Add(() =>
        {
            settings.RememberLastProvider = rememberProvider.GetActive();
            settings.NotifyEachDownload = notifyEach.GetActive();
            settings.OpenFolderWhenFinished = openWhenDone.GetActive();
            settings.CheckForUpdates = checkUpdates.GetActive();
        });

        var dataNote = Gtk.Label.New($"{Strings.T("Set.DataFolder")} {AppSettings.SettingsFolder}");
        dataNote.SetXalign(0f);
        dataNote.SetWrap(true);
        dataNote.SetSelectable(true);
        generalPage.Append(dataNote);
        notebook.AppendPage(WrapScroll(generalPage), Gtk.Label.New(Strings.T("Settings.General")));

        // 2. Downloads
        var downloadsPage = NewPage();

        string[] audibleFormats = ["m4b", "mp3", "m4b-chapters", "mp3-chapters"];
        string[] audibleFormatLabels =
        [
            Strings.T("Format.M4b"),
            Strings.T("Format.Mp3"),
            Strings.T("Format.M4bChapters"),
            Strings.T("Format.Mp3Chapters"),
        ];
        var fmtIdx = Math.Max(0, Array.FindIndex(audibleFormats, f =>
            string.Equals(f, settings.OutputFormat, StringComparison.OrdinalIgnoreCase)));
        var fmtDrop = Gtk.DropDown.New(Gtk.StringList.New(audibleFormatLabels), null);
        fmtDrop.SetSelected((uint)fmtIdx);
        downloadsPage.Append(NewLabeledRow("Default Audible format:", fmtDrop));
        applyActions.Add(() =>
        {
            var idx = (int)fmtDrop.GetSelected();
            if (idx >= 0 && idx < audibleFormats.Length)
                settings.OutputFormat = audibleFormats[idx];
        });

        string[] gutenbergFormats = ["epub", "html", "txt", "audio"];
        string[] gutenbergLabels = ["EPUB", "HTML", "Plain text", "Audio"];
        var gIdx = Math.Max(0, Array.FindIndex(gutenbergFormats, f =>
            string.Equals(f, settings.GutenbergFormat, StringComparison.OrdinalIgnoreCase)));
        var gDrop = Gtk.DropDown.New(Gtk.StringList.New(gutenbergLabels), null);
        gDrop.SetSelected((uint)gIdx);
        downloadsPage.Append(NewLabeledRow("Default Gutenberg format:", gDrop));
        applyActions.Add(() =>
        {
            var idx = (int)gDrop.GetSelected();
            if (idx >= 0 && idx < gutenbergFormats.Length)
                settings.GutenbergFormat = gutenbergFormats[idx];
        });

        var parallelSpin = Gtk.SpinButton.NewWithRange(1, 4, 1);
        parallelSpin.SetValue(Math.Clamp(settings.MaxParallelDownloads, 1, 4));
        downloadsPage.Append(NewLabeledRow(Strings.T("Set.Parallel"), parallelSpin));
        applyActions.Add(() => settings.MaxParallelDownloads = parallelSpin.GetValueAsInt());

        var speedSpin = Gtk.SpinButton.NewWithRange(0, 100000, 100);
        speedSpin.SetValue(Math.Max(0, settings.SpeedLimitKBps));
        downloadsPage.Append(NewLabeledRow(Strings.T("Set.SpeedLimit"), speedSpin));
        applyActions.Add(() => settings.SpeedLimitKBps = speedSpin.GetValueAsInt());

        var organizeByAuthor = NewCheck(Strings.T("Set.OrganizeByAuthor"), settings.OrganizeByAuthor);
        var warnDuplicates = NewCheck(Strings.T("Set.WarnDuplicates"), settings.WarnAboutDuplicates);
        var deleteIntermediate = NewCheck(Strings.T("Set.DeleteIntermediate"), settings.DeleteIntermediateFile);
        var saveCover = NewCheck(Strings.T("Set.SaveCover"), settings.SaveCoverImage);
        var embedInfo = NewCheck(Strings.T("Set.EmbedInfo"), settings.EmbedBookInfo);
        downloadsPage.Append(organizeByAuthor);
        downloadsPage.Append(warnDuplicates);
        downloadsPage.Append(deleteIntermediate);
        downloadsPage.Append(saveCover);
        downloadsPage.Append(embedInfo);
        applyActions.Add(() =>
        {
            settings.OrganizeByAuthor = organizeByAuthor.GetActive();
            settings.WarnAboutDuplicates = warnDuplicates.GetActive();
            settings.DeleteIntermediateFile = deleteIntermediate.GetActive();
            settings.SaveCoverImage = saveCover.GetActive();
            settings.EmbedBookInfo = embedInfo.GetActive();
        });
        notebook.AppendPage(WrapScroll(downloadsPage), Gtk.Label.New(Strings.T("Settings.Downloads")));

        // 3. Audible
        var audiblePage = NewPage();
        var countries = Countries.All();
        var countryIdx = Math.Max(0, countries.ToList().FindIndex(c =>
            string.Equals(c.Code, settings.AudibleLocale, StringComparison.OrdinalIgnoreCase)));
        var countryDrop = Gtk.DropDown.New(Gtk.StringList.New([.. countries.Select(c => $"{c.Name} ({c.Code})")]), null);
        countryDrop.SetSelected((uint)countryIdx);
        audiblePage.Append(NewLabeledRow(Strings.T("Set.Country"), countryDrop));
        applyActions.Add(() =>
        {
            var idx = (int)countryDrop.GetSelected();
            if (idx >= 0 && idx < countries.Count)
            {
                settings.AudibleLocale = countries[idx].Code;
                settings.AudibleCountryChosen = true;
            }
        });

        var rememberSignIn = NewCheck(Strings.T("Set.RememberSignIn"), settings.AudibleRememberSignIn);
        var loadLibrary = NewCheck(Strings.T("Set.LoadLibrary"), settings.AudibleLoadLibraryAfterSignIn);
        var includePodcasts = NewCheck(Strings.T("Set.IncludePodcasts"), settings.AudibleIncludePodcasts);
        var autoDownload = NewCheck(Strings.T("Set.AutoDownload"), settings.AudibleAutoDownloadNew);
        audiblePage.Append(rememberSignIn);
        audiblePage.Append(loadLibrary);
        audiblePage.Append(includePodcasts);
        audiblePage.Append(autoDownload);
        applyActions.Add(() =>
        {
            settings.AudibleRememberSignIn = rememberSignIn.GetActive();
            settings.AudibleLoadLibraryAfterSignIn = loadLibrary.GetActive();
            settings.AudibleIncludePodcasts = includePodcasts.GetActive();
            settings.AudibleAutoDownloadNew = autoDownload.GetActive();
        });
        var audibleNote = Gtk.Label.New(Strings.T("Audible.Note"));
        audibleNote.SetWrap(true);
        audibleNote.SetXalign(0f);
        audibleNote.AddCssClass("muted");
        audiblePage.Append(audibleNote);

        var accountStatusText = audible.IsConnected
            ? $"{Strings.T("Audible.SignedIn")} ({Countries.Name(audible.AccountLocale)})"
            : Strings.T("Audible.SignedOutShort");
        var accountStatus = Gtk.Label.New(accountStatusText);
        accountStatus.SetXalign(0f);
        accountStatus.SetWrap(true);
        audiblePage.Append(accountStatus);

        notebook.AppendPage(WrapScroll(audiblePage), Gtk.Label.New(Strings.T("Settings.Audible")));

        // 4. Language (all 7 interface languages + per-source book languages)
        var languagePage = NewPage();
        var uiLanguages = Strings.AvailableLanguages;
        var uiIdx = Math.Max(0, uiLanguages.ToList().FindIndex(l =>
            string.Equals(l.Code, settings.UiLanguage, StringComparison.OrdinalIgnoreCase)));
        var uiLangDrop = Gtk.DropDown.New(
            Gtk.StringList.New([.. uiLanguages.Select(l => $"{l.DisplayName} ({l.Code})")]), null);
        uiLangDrop.SetSelected((uint)uiIdx);
        languagePage.Append(NewLabeledRow(Strings.T("Set.UiLanguage"), uiLangDrop));
        applyActions.Add(() =>
        {
            var idx = (int)uiLangDrop.GetSelected();
            if (idx >= 0 && idx < uiLanguages.Count)
            {
                settings.UiLanguage = uiLanguages[idx].Code;
                Strings.SetLanguage(settings.UiLanguage);
            }
        });

        (string Label, ILanguageFilter Filter)[] sources =
        [
            (Strings.T("Set.LanguageAudible"), audible),
            (Strings.T("Set.LanguageLibriVox"), new LibriVoxProvider(settings)),
            (Strings.T("Set.LanguageGutenberg"), new GutenbergProvider(settings)),
        ];
        foreach (var (label, filter) in sources)
        {
            var options = new List<LanguageOption> { new("", Strings.T("Main.AllLanguages")) };
            options.AddRange(filter.SupportedLanguages.Where(l => !string.IsNullOrWhiteSpace(l.Code)));
            var selectedIdx = Math.Max(0, options.FindIndex(l => l.Code == filter.CurrentLanguage));
            var drop = Gtk.DropDown.New(Gtk.StringList.New([.. options.Select(l => l.DisplayName)]), null);
            drop.SetSelected((uint)selectedIdx);
            languagePage.Append(NewLabeledRow(label, drop));
            var capturedFilter = filter;
            var capturedOptions = options;
            applyActions.Add(() =>
            {
                var idx = (int)drop.GetSelected();
                capturedFilter.CurrentLanguage = idx >= 0 && idx < capturedOptions.Count
                    ? capturedOptions[idx].Code
                    : "";
            });
        }
        notebook.AppendPage(WrapScroll(languagePage), Gtk.Label.New(Strings.T("Settings.Language")));

        // 5. Accessibility
        var a11yPage = NewPage();
        var announceStatus = NewCheck(Strings.T("Set.AnnounceStatus"), settings.AnnounceStatusChanges);
        var announceProgress = NewCheck(Strings.T("Set.AnnounceProgress"), settings.AnnounceProgress);
        var progressBeeps = NewCheck(Strings.T("Set.ProgressBeeps"), settings.ProgressBeeps);
        var announceChapters = NewCheck(Strings.T("Set.AnnounceChapters"), settings.AnnounceChapters);
        a11yPage.Append(announceStatus);
        a11yPage.Append(announceProgress);
        a11yPage.Append(progressBeeps);
        a11yPage.Append(announceChapters);
        applyActions.Add(() =>
        {
            settings.AnnounceStatusChanges = announceStatus.GetActive();
            settings.AnnounceProgress = announceProgress.GetActive();
            settings.ProgressBeeps = progressBeeps.GetActive();
            settings.AnnounceChapters = announceChapters.GetActive();
        });
        var a11yNote = Gtk.Label.New(Strings.T("Set.AccessibilityNote"));
        a11yNote.SetWrap(true);
        a11yNote.SetXalign(0f);
        a11yPage.Append(a11yNote);
        notebook.AppendPage(WrapScroll(a11yPage), Gtk.Label.New(Strings.T("Settings.Accessibility")));

        // Buttons
        var buttons = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
        buttons.SetHalign(Gtk.Align.End);
        var cancel = Gtk.Button.NewWithMnemonic(GtkSupport.Mnemonic(Strings.T("Settings.Cancel")));
        var save = Gtk.Button.NewWithMnemonic(GtkSupport.Mnemonic(Strings.T("Settings.Save")));
        save.AddCssClass("suggested-action");
        GtkSupport.SetAccessibleName(cancel, Strings.T("Settings.Cancel"));
        GtkSupport.SetAccessibleName(save, Strings.T("Settings.Save"));

        cancel.OnClicked += (_, _) => dialog.Close();
        save.OnClicked += (_, _) =>
        {
            foreach (var action in applyActions)
                action();
            settings.Save();
            dialog.Close();
            onSaved();
        };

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

        buttons.Append(cancel);
        buttons.Append(save);
        root.Append(buttons);

        dialog.SetChild(root);
        dialog.Present();
    }

    private static Gtk.Box NewPage()
    {
        var box = Gtk.Box.New(Gtk.Orientation.Vertical, 10);
        GtkSupport.SetMargin(box, 12);
        return box;
    }

    private static Gtk.ScrolledWindow WrapScroll(Gtk.Widget child)
    {
        var scroller = Gtk.ScrolledWindow.New();
        scroller.SetPolicy(Gtk.PolicyType.Never, Gtk.PolicyType.Automatic);
        scroller.SetVexpand(true);
        scroller.SetChild(child);
        return scroller;
    }

    private static Gtk.CheckButton NewCheck(string label, bool value)
    {
        var check = Gtk.CheckButton.NewWithMnemonic(GtkSupport.Mnemonic(label));
        check.SetActive(value);
        GtkSupport.SetAccessibleName(check, label);
        return check;
    }

    private static Gtk.Box NewLabeledRow(string labelText, Gtk.Widget control)
    {
        var row = Gtk.Box.New(Gtk.Orientation.Horizontal, 10);
        var label = Gtk.Label.NewWithMnemonic(GtkSupport.Mnemonic(labelText));
        label.SetXalign(0f);
        label.SetMnemonicWidget(control);
        control.SetHexpand(true);
        GtkSupport.SetAccessibleName(control, labelText);
        row.Append(label);
        row.Append(control);
        return row;
    }

    private static Gtk.Box NewPathRow(string labelText, string initial, out Gtk.Entry entry, string pickerTitle)
    {
        var box = Gtk.Box.New(Gtk.Orientation.Vertical, 4);
        var label = Gtk.Label.NewWithMnemonic(GtkSupport.Mnemonic(labelText));
        label.SetXalign(0f);
        box.Append(label);

        var row = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
        var textEntry = Gtk.Entry.New();
        textEntry.SetText(initial);
        textEntry.SetHexpand(true);
        label.SetMnemonicWidget(textEntry);
        GtkSupport.SetAccessibleName(textEntry, labelText);

        var btn = Gtk.Button.NewWithMnemonic(GtkSupport.Mnemonic(Strings.T("Common.Browse")));
        GtkSupport.SetAccessibleName(btn, Strings.T("Common.Browse"));
        btn.OnClicked += async (_, _) =>
        {
            btn.SetSensitive(false);
            try
            {
                var picked = await GtkSupport.PickFolderAsync(pickerTitle, textEntry.GetText());
                GtkSupport.OnUi(() =>
                {
                    if (!string.IsNullOrWhiteSpace(picked))
                        textEntry.SetText(picked);
                });
            }
            finally
            {
                GtkSupport.OnUi(() => btn.SetSensitive(true));
            }
        };

        row.Append(textEntry);
        row.Append(btn);
        box.Append(row);
        entry = textEntry;
        return box;
    }
}
