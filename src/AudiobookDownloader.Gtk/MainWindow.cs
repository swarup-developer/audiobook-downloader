using System.Text;

namespace AudiobookDownloader.GtkApp;

/// <summary>
/// Clean, modern GTK 4 main window inspired by native GNOME / Linux Mint apps.
/// Keeps secondary actions inside a HeaderBar menu popover so the main view
/// stays uncluttered, calm, and effortless for keyboard and Orca users.
/// </summary>
internal sealed class MainWindow : IAudibleSignInWindow
{
    private readonly Gtk.Application _app;
    private readonly Gtk.ApplicationWindow _window;
    private readonly AppSettings _settings;
    private readonly AudibleProvider _audible;
    private readonly DownloadQueue _queue;
    private readonly int _uiThreadId;

    // HeaderBar
    private readonly Gtk.DropDown _providerDrop;
    private readonly Gtk.Label _headerTitle;
    private readonly Gtk.Label _headerSubtitle;
    private readonly Gtk.Button _refreshButton;
    private readonly Gtk.MenuButton _menuButton;
    private readonly Gtk.Popover _menuPopover;
    private Gtk.Button _menuAccountItem = null!;

    // Search & filter bar
    private readonly Gtk.SearchEntry _searchEntry;
    private readonly Gtk.Button _searchButton;
    private readonly Gtk.DropDown _sortDrop;
    private readonly Gtk.CheckButton _hideDownloadedCheck;

    // Library card
    private readonly Gtk.Label _sectionTitle;
    private readonly Gtk.Label _countPill;
    private readonly Gtk.Box _signInBanner;
    private readonly Gtk.Label _signInHeading;
    private readonly Gtk.Label _signInHint;
    private readonly Gtk.Button _signInButton;
    private readonly Gtk.Label _emptyLabel;
    private readonly Gtk.ScrolledWindow _listScroller;
    private readonly Gtk.ListBox _booksList;

    // Bottom action bar
    private readonly Gtk.Button _downloadButton;
    private readonly Gtk.Button _playButton;
    private readonly Gtk.Button _detailsButton;
    private readonly Gtk.Button _cancelButton;
    private readonly Gtk.ProgressBar _progressBar;
    private readonly Gtk.Label _statusLabel;

    // State
    private List<BookInfo> _found = [];
    private List<BookInfo> _books = [];
    private int _loadGeneration;
    private bool _suppressEvents;
    private int _lastProgressMilestone = -1;
    private int _queueChangePending;
    private (Guid Item, int Percent) _lastBeep = (Guid.Empty, -1);
    private readonly HashSet<Guid> _finishedDownloads = [];
    private uint _providerSettleTimer;
    private Gtk.Window? _activePlayer;

    private static readonly string[] SortCodes = ["title", "author", "length", "added", "series"];
    private static readonly string[] SortLabels = ["Title", "Author", "Length", "Date added", "Series"];

    public MainWindow(Gtk.Application app)
    {
        _app = app;
        _uiThreadId = Environment.CurrentManagedThreadId;
        _settings = AppSettings.Load();
        Strings.SetLanguage(_settings.UiLanguage);
        AppStyles.Install();

        _audible = new AudibleProvider { AppSettingsInstance = _settings, SignInWindow = this };
        _audible.ConnectionChanged += (_, _) => GtkSupport.OnUi(() =>
        {
            UpdateAccountUi();
            UpdateEmptyState();
        });

        _queue = new DownloadQueue(new DownloadManager(_settings))
        {
            Parallelism = () => _settings.MaxParallelDownloads,
        };
        _queue.Changed += OnQueueChanged;
        _queue.QueueFinished += OnQueueFinished;

        RegisterProviders();

        _window = Gtk.ApplicationWindow.New(app);
        _window.SetDefaultSize(980, 680);
        _window.AddCssClass("app-surface");
        GtkSupport.ApplyDirection(_window);

        // ---------------- Clean HeaderBar ----------------
        var header = Gtk.HeaderBar.New();

        _providerDrop = Gtk.DropDown.New(
            Gtk.StringList.New([.. ProviderRegistry.Providers.Select(p => p.DisplayName)]), null);
        GtkSupport.SetAccessibleName(_providerDrop, Strings.T("Main.ProviderAccessible"));
        header.PackStart(_providerDrop);

        var titleBox = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
        titleBox.SetValign(Gtk.Align.Center);
        _headerTitle = Gtk.Label.New(Strings.T("App.Title"));
        _headerTitle.AddCssClass("app-title");
        _headerSubtitle = Gtk.Label.New(string.Empty);
        _headerSubtitle.AddCssClass("app-subtitle");
        titleBox.Append(_headerTitle);
        titleBox.Append(_headerSubtitle);
        header.SetTitleWidget(titleBox);

        _refreshButton = Gtk.Button.NewFromIconName("view-refresh-symbolic");
        _refreshButton.AddCssClass("flat");
        GtkSupport.SetAccessibleName(_refreshButton, Strings.T("Menu.Refresh"), "Reload list (F5 / Ctrl+R)");

        _menuPopover = BuildMenuPopover();
        _menuButton = Gtk.MenuButton.New();
        _menuButton.SetIconName("open-menu-symbolic");
        _menuButton.SetPopover(_menuPopover);
        _menuButton.AddCssClass("flat");
        GtkSupport.SetAccessibleName(_menuButton, "Application menu", "Open menu");

        header.PackEnd(_menuButton);
        header.PackEnd(_refreshButton);
        _window.SetTitlebar(header);

        // ---------------- Main Layout ----------------
        var root = Gtk.Box.New(Gtk.Orientation.Vertical, 0);

        // Search & Filter Row (clean, single row, generous padding)
        var filterBar = Gtk.Box.New(Gtk.Orientation.Horizontal, 10);
        GtkSupport.SetMargins(filterBar, 14, 10, 18, 18);

        _searchEntry = Gtk.SearchEntry.New();
        _searchEntry.SetHexpand(true);
        _searchEntry.SetPlaceholderText("Search books, authors, or series…");
        GtkSupport.SetAccessibleName(_searchEntry, Strings.T("Main.SearchAccessible"));

        _searchButton = Gtk.Button.NewWithMnemonic(GtkSupport.Mnemonic(Strings.T("Main.SearchButton")));
        GtkSupport.SetAccessibleName(_searchButton, Strings.T("Main.SearchButton"));

        _sortDrop = Gtk.DropDown.New(Gtk.StringList.New(SortLabels), null);
        _sortDrop.SetSelected((uint)Math.Max(0, Array.IndexOf(SortCodes, _settings.SortOrder)));
        GtkSupport.SetAccessibleName(_sortDrop, "Sort books");

        _hideDownloadedCheck = Gtk.CheckButton.NewWithLabel("Hide downloaded");
        _hideDownloadedCheck.SetActive(_settings.HideDownloaded);
        GtkSupport.SetAccessibleName(_hideDownloadedCheck, "Hide already downloaded books");

        filterBar.Append(_searchEntry);
        filterBar.Append(_searchButton);
        filterBar.Append(_sortDrop);
        filterBar.Append(_hideDownloadedCheck);
        root.Append(filterBar);

        // Main Library Card
        var card = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
        card.AddCssClass("card");
        card.SetVexpand(true);
        card.SetHexpand(true);
        GtkSupport.SetMargins(card, 0, 14, 18, 18);

        var cardHeader = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
        GtkSupport.SetMargins(cardHeader, 12, 10, 16, 16);

        _sectionTitle = Gtk.Label.New(Strings.Plain(Strings.T("Main.Books")));
        _sectionTitle.AddCssClass("section-heading");
        _sectionTitle.SetXalign(0f);
        _sectionTitle.SetHexpand(true);

        _countPill = Gtk.Label.New("0 books");
        _countPill.AddCssClass("count-pill");

        cardHeader.Append(_sectionTitle);
        cardHeader.Append(_countPill);
        card.Append(cardHeader);

        var cardDivider = Gtk.Separator.New(Gtk.Orientation.Horizontal);
        card.Append(cardDivider);

        // Inline Audible sign-in empty state (hidden for public sources / when signed in)
        _signInBanner = Gtk.Box.New(Gtk.Orientation.Vertical, 10);
        _signInBanner.AddCssClass("empty-state");
        _signInBanner.SetValign(Gtk.Align.Center);
        _signInBanner.SetVexpand(true);

        _signInHeading = Gtk.Label.New("Connect your Audible library");
        _signInHeading.AddCssClass("empty-title");
        _signInHint = Gtk.Label.New(Strings.T("Audible.SignedOutHint"));
        _signInHint.AddCssClass("muted");
        _signInHint.SetWrap(true);
        _signInHint.SetMaxWidthChars(52);
        _signInButton = Gtk.Button.NewWithMnemonic(GtkSupport.Mnemonic(Strings.T("Main.SignIn")));
        _signInButton.AddCssClass("suggested-action");
        _signInButton.SetHalign(Gtk.Align.Center);
        GtkSupport.SetAccessibleName(_signInButton, Strings.T("Main.SignIn"));

        _signInBanner.Append(_signInHeading);
        _signInBanner.Append(_signInHint);
        _signInBanner.Append(_signInButton);
        card.Append(_signInBanner);

        // Empty search/results state
        _emptyLabel = Gtk.Label.New(Strings.T("Main.NoBooks"));
        _emptyLabel.AddCssClass("muted");
        _emptyLabel.AddCssClass("empty-state");
        _emptyLabel.SetWrap(true);
        _emptyLabel.SetValign(Gtk.Align.Center);
        _emptyLabel.SetVexpand(true);
        card.Append(_emptyLabel);

        // Books List
        _listScroller = Gtk.ScrolledWindow.New();
        _listScroller.SetVexpand(true);
        _listScroller.SetHexpand(true);
        _listScroller.SetPolicy(Gtk.PolicyType.Never, Gtk.PolicyType.Automatic);

        _booksList = Gtk.ListBox.New();
        _booksList.AddCssClass("book-list");
        _booksList.SetSelectionMode(Gtk.SelectionMode.Single);
        GtkSupport.SetAccessibleName(_booksList, Strings.T("Main.Books"));
        _listScroller.SetChild(_booksList);
        card.Append(_listScroller);

        root.Append(card);

        // ---------------- Clean Bottom Action Bar ----------------
        var actionBar = Gtk.Box.New(Gtk.Orientation.Horizontal, 10);
        actionBar.AddCssClass("action-bar");
        GtkSupport.SetMargins(actionBar, 10, 10, 18, 18);

        _downloadButton = Gtk.Button.NewWithMnemonic(GtkSupport.Mnemonic(Strings.T("Main.Download")));
        _downloadButton.AddCssClass("suggested-action");
        GtkSupport.SetAccessibleName(_downloadButton, Strings.T("Main.Download"), "Download selected book (Ctrl+D)");

        _playButton = Gtk.Button.NewWithLabel("Play");
        _playButton.SetSensitive(false);
        GtkSupport.SetAccessibleName(_playButton, "Play book", "Play downloaded book (Ctrl+P)");

        _detailsButton = Gtk.Button.NewWithLabel("Details");
        _detailsButton.SetSensitive(false);
        GtkSupport.SetAccessibleName(_detailsButton, "Book details", "Show book details (Ctrl+I)");

        _cancelButton = Gtk.Button.NewWithMnemonic(GtkSupport.Mnemonic(Strings.T("Main.Cancel")));
        _cancelButton.AddCssClass("destructive-action");
        _cancelButton.SetVisible(false);
        GtkSupport.SetAccessibleName(_cancelButton, Strings.T("Main.Cancel"), "Cancel active download (Esc)");

        var statusBox = Gtk.Box.New(Gtk.Orientation.Vertical, 4);
        statusBox.SetHexpand(true);
        statusBox.SetValign(Gtk.Align.Center);

        _statusLabel = Gtk.Label.New(string.Empty);
        _statusLabel.AddCssClass("muted");
        _statusLabel.SetXalign(1f);
        _statusLabel.SetEllipsize(Pango.EllipsizeMode.End);
        _statusLabel.SetSelectable(true);
        GtkSupport.SetAccessibleName(_statusLabel, Strings.T("Main.Status"));

        _progressBar = Gtk.ProgressBar.New();
        _progressBar.SetShowText(true);
        _progressBar.SetHexpand(true);
        _progressBar.SetVisible(false);
        GtkSupport.SetAccessibleName(_progressBar, Strings.T("Main.Progress"));

        statusBox.Append(_statusLabel);
        statusBox.Append(_progressBar);

        actionBar.Append(_downloadButton);
        actionBar.Append(_playButton);
        actionBar.Append(_detailsButton);
        actionBar.Append(_cancelButton);
        actionBar.Append(statusBox);
        root.Append(actionBar);

        _window.SetChild(root);

        // ---------------- Wire Events ----------------
        _refreshButton.OnClicked += (_, _) => RunSafely(() => LoadBooksAsync(forceRefresh: true), Strings.T("Main.Tasks.Reload"));

        _providerDrop.OnNotify += (_, args) =>
        {
            if (_suppressEvents || args.Pspec.GetName() != "selected")
                return;
            ScheduleProviderChange();
        };

        _signInButton.OnClicked += (_, _) => RunSafely(ToggleAudibleAccountAsync, Strings.T("Audible.SignInTask"));
        _searchEntry.OnActivate += (_, _) => RunSafely(() => LoadBooksAsync(forceRefresh: false), Strings.T("Main.Tasks.Search"));
        _searchButton.OnClicked += (_, _) => RunSafely(() => LoadBooksAsync(forceRefresh: false), Strings.T("Main.Tasks.Search"));

        _sortDrop.OnNotify += (_, args) =>
        {
            if (_suppressEvents || args.Pspec.GetName() != "selected")
                return;
            var idx = (int)_sortDrop.GetSelected();
            if (idx >= 0 && idx < SortCodes.Length)
            {
                _settings.SortOrder = SortCodes[idx];
                _settings.Save();
                RenderBooks();
            }
        };

        _hideDownloadedCheck.OnToggled += (_, _) =>
        {
            if (_suppressEvents)
                return;
            _settings.HideDownloaded = _hideDownloadedCheck.GetActive();
            _settings.Save();
            RenderBooks();
        };

        _booksList.OnRowSelected += (_, _) => UpdateSelectionButtons();
        _booksList.OnRowActivated += (_, _) => DownloadSelectedBook();

        _downloadButton.OnClicked += (_, _) => DownloadSelectedBook();
        _playButton.OnClicked += (_, _) => PlaySelectedBook();
        _detailsButton.OnClicked += (_, _) => ShowBookDetails();
        _cancelButton.OnClicked += (_, _) => CancelDownloads();

        var keys = Gtk.EventControllerKey.New();
        keys.OnKeyPressed += OnKeyPressed;
        _window.AddController(keys);

        _window.OnCloseRequest += (_, _) =>
        {
            if (_providerSettleTimer != 0)
            {
                GLib.Functions.SourceRemove(_providerSettleTimer);
                _providerSettleTimer = 0;
            }
            if (_activePlayer is not null && !ReferenceEquals(_activePlayer, _window))
            {
                _activePlayer.Close();
                _activePlayer = null;
            }
            _queue.CancelActive();
            return false;
        };

        // Restore last provider
        _suppressEvents = true;
        var saved = _settings.RememberLastProvider
            ? ProviderRegistry.Find(_settings.LastProviderId) ?? ProviderRegistry.Providers[0]
            : ProviderRegistry.Providers[0];
        var savedIdx = ProviderRegistry.Providers.ToList().FindIndex(p => p.Id == saved.Id);
        _providerDrop.SetSelected((uint)Math.Max(0, savedIdx));
        _suppressEvents = false;

        ApplyLocalization();
        UpdateAccountUi();
        UpdateSelectionButtons();
    }

    private Gtk.Popover BuildMenuPopover()
    {
        var popover = Gtk.Popover.New();
        var box = Gtk.Box.New(Gtk.Orientation.Vertical, 2);
        box.AddCssClass("popover-menu");
        GtkSupport.SetMargin(box, 6);

        box.Append(GtkSupport.NewPopoverItem(Strings.T("Menu.Refresh"), () =>
            RunSafely(() => LoadBooksAsync(forceRefresh: true), Strings.T("Main.Tasks.Reload")), popover));
        box.Append(GtkSupport.NewPopoverItem(Strings.T("Menu.Export"), ExportBookList, popover));
        box.Append(GtkSupport.NewPopoverItem(Strings.T("Main.OpenFolder"), OpenDownloadFolder, popover));
        box.Append(GtkSupport.NewPopoverItem("Back up books", () =>
            RunSafely(BackupNowAsync, "backup"), popover));

        box.Append(Gtk.Separator.New(Gtk.Orientation.Horizontal));

        _menuAccountItem = GtkSupport.NewPopoverItem(Strings.T("Main.SignIn"), () =>
            RunSafely(ToggleAudibleAccountAsync, Strings.T("Audible.SignInTask")), popover);
        box.Append(_menuAccountItem);

        box.Append(Gtk.Separator.New(Gtk.Orientation.Horizontal));

        box.Append(GtkSupport.NewPopoverItem(Strings.T("Stats.Title"), () =>
            Dialogs.ShowStats(_window, _settings), popover));
        box.Append(GtkSupport.NewPopoverItem("Check for updates", () =>
            RunSafely(() => CheckForUpdatesAsync(manual: true), "update check"), popover));
        box.Append(GtkSupport.NewPopoverItem(Strings.T("Menu.Settings"), OpenSettings, popover));

        box.Append(Gtk.Separator.New(Gtk.Orientation.Horizontal));

        box.Append(GtkSupport.NewPopoverItem(Strings.T("Menu.Shortcuts"), () =>
            Dialogs.ShowShortcuts(_window), popover));
        box.Append(GtkSupport.NewPopoverItem(Strings.T("Menu.About"), () =>
            Dialogs.ShowAbout(_window), popover));
        box.Append(GtkSupport.NewPopoverItem(Strings.T("Menu.Exit"), () =>
            _app.Quit(), popover));

        popover.SetChild(box);
        return popover;
    }

    public void Present()
    {
        _window.Present();
        RunSafely(InitializeAsync, Strings.T("Main.Tasks.Provider"));
    }

    public string? ShowSignIn(AudibleSignInRequest request)
    {
        if (Environment.CurrentManagedThreadId == _uiThreadId)
            return AudibleSignInDialog.Show(_window, request);

        string? response = null;
        Exception? error = null;
        using var done = new ManualResetEventSlim(false);
        GtkSupport.OnUi(() =>
        {
            try { response = AudibleSignInDialog.Show(_window, request); }
            catch (Exception ex) { error = ex; }
            finally { done.Set(); }
        });
        done.Wait();
        if (error is not null)
            throw error;
        return response;
    }

    private void RegisterProviders()
    {
        ProviderRegistry.Reset();
        ProviderRegistry.Register(_audible);
        ProviderRegistry.Register(new LibriVoxProvider(_settings));
        ProviderRegistry.Register(new InternetArchiveProvider());
        ProviderRegistry.Register(new GutenbergProvider(_settings));
    }

    private IBookProvider CurrentProvider
    {
        get
        {
            var idx = (int)_providerDrop.GetSelected();
            var list = ProviderRegistry.Providers;
            return idx >= 0 && idx < list.Count ? list[idx] : list[0];
        }
    }

    private BookInfo? SelectedBook
    {
        get
        {
            var row = _booksList.GetSelectedRow();
            if (row is null)
                return null;
            var idx = row.GetIndex();
            return idx >= 0 && idx < _books.Count ? _books[idx] : null;
        }
    }

    private async Task InitializeAsync()
    {
        if (_audible.HasSavedSignIn && _settings.AudibleRememberSignIn)
        {
            var resumed = await _audible.TryResumeSessionAsync();
            if (resumed)
                SetStatus(Strings.T("Main.ResumedSignIn"));
        }

        await LoadBooksAsync(forceRefresh: false);

        if (_settings.CheckForUpdates)
            await CheckForUpdatesAsync(manual: false);
    }

    private void ApplyLocalization()
    {
        GtkSupport.ApplyDirection(_window);
        BookInfo.AlreadyDownloadedText = Strings.T("Main.AlreadyDownloaded");
        _window.SetTitle(Strings.T("App.Title"));
        _headerTitle.SetText(Strings.T("App.Title"));
        _searchButton.SetLabel(GtkSupport.Mnemonic(Strings.T("Main.SearchButton")));
        _downloadButton.SetLabel(GtkSupport.Mnemonic(Strings.T("Main.Download")));
        _cancelButton.SetLabel(GtkSupport.Mnemonic(Strings.T("Main.Cancel")));
        _signInButton.SetLabel(GtkSupport.Mnemonic(Strings.T("Main.SignIn")));
        _signInHint.SetText(Strings.T("Audible.SignedOutHint"));
        _emptyLabel.SetText(Strings.T("Main.NoBooks"));
        GtkSupport.SetAccessibleName(_providerDrop, Strings.T("Main.ProviderAccessible"));
        GtkSupport.SetAccessibleName(_searchEntry, Strings.T("Main.SearchAccessible"));
        GtkSupport.SetAccessibleName(_booksList, Strings.T("Main.Books"));
        UpdateSectionTitle();
        UpdateAccountUi();
        RenderBooks();
    }

    private void UpdateSectionTitle()
    {
        var key = CurrentProvider.Id == AudibleProvider.ProviderId ? "Main.BooksAudible" : "Main.Books";
        _sectionTitle.SetText(Strings.Plain(Strings.T(key)).TrimEnd(':'));
    }

    private void UpdateAccountUi()
    {
        var label = Strings.Plain(Strings.T(_audible.IsConnected ? "Main.SignOut" : "Main.SignIn"));
        _menuAccountItem.SetLabel(label);
        GtkSupport.SetAccessibleName(_menuAccountItem, label);

        if (CurrentProvider.Id == AudibleProvider.ProviderId)
        {
            _headerSubtitle.SetText(_audible.IsConnected
                ? $"Signed in · {Countries.Name(_audible.AccountLocale)}"
                : "Not signed in");
        }
        else
        {
            _headerSubtitle.SetText(CurrentProvider.DisplayName);
        }
    }

    private void UpdateSelectionButtons()
    {
        var selected = SelectedBook;
        _detailsButton.SetSensitive(selected is not null);
        _downloadButton.SetSensitive(selected is not null);
        _playButton.SetSensitive(selected is { AlreadyDownloaded: true });
    }

    private void UpdateEmptyState()
    {
        var needsSignIn = CurrentProvider.RequiresLogin && !CurrentProvider.IsConnected;
        var hasBooks = _books.Count > 0;

        _signInBanner.SetVisible(needsSignIn);
        _emptyLabel.SetVisible(!needsSignIn && !hasBooks);
        _listScroller.SetVisible(!needsSignIn && hasBooks);
        _countPill.SetText(_books.Count == 1 ? "1 book" : $"{_books.Count} books");
    }

    private void ScheduleProviderChange()
    {
        if (_providerSettleTimer != 0)
            GLib.Functions.SourceRemove(_providerSettleTimer);

        _providerSettleTimer = GLib.Functions.TimeoutAdd(0, 350, () =>
        {
            _providerSettleTimer = 0;
            _settings.LastProviderId = CurrentProvider.Id;
            _settings.Save();
            UpdateSectionTitle();
            UpdateAccountUi();
            RunSafely(() => LoadBooksAsync(forceRefresh: false), Strings.T("Main.Tasks.Provider"));
            return false;
        });
    }

    private async Task ToggleAudibleAccountAsync()
    {
        if (_audible.IsConnected)
        {
            GtkSupport.Confirm(_window, Strings.T("Audible.SignOutTitle"), Strings.T("Audible.SignOutConfirm"), yes =>
            {
                if (!yes)
                    return;
                _audible.Disconnect();
                _audible.ForgetSavedSignIn();
                _found = [];
                RenderBooks();
                UpdateAccountUi();
                SetStatus(Strings.T("Audible.SignedOutAndForgotten"));
            });
            return;
        }

        SetStatus(Strings.T("Audible.SigningIn"));
        try
        {
            await _audible.ConnectAsync();
            UpdateAccountUi();
            SetStatus(Strings.T("Audible.SignedIn"));
            await LoadBooksAsync(forceRefresh: false);
        }
        catch (OperationCanceledException)
        {
            SetStatus(Strings.T("Audible.SignInCancelled"));
        }
        catch (Exception ex)
        {
            SetStatus(string.Format(Strings.T("Audible.SignInFailed"), ex.Message));
            GtkSupport.ShowMessage(_window, Strings.T("Audible.SignInFailedTitle"), ex.Message);
        }
    }

    private async Task LoadBooksAsync(bool forceRefresh)
    {
        var provider = CurrentProvider;
        var query = _searchEntry.GetText().Trim();
        var generation = Interlocked.Increment(ref _loadGeneration);

        if (provider.RequiresLogin && !provider.IsConnected)
        {
            _found = [];
            RenderBooks();
            SetStatus(Strings.T("Main.NotSignedIn"));
            return;
        }

        if (forceRefresh && provider is LibriVoxProvider)
            provider.Disconnect();

        SetStatus(Strings.T("Main.Loading"));
        try
        {
            var results = await provider.GetBooksAsync(query);
            if (generation != _loadGeneration)
                return;

            if (!string.IsNullOrWhiteSpace(query))
                _settings.AddSearch(provider.Id, query);

            _found = [.. results];
            RenderBooks();

            SetStatus(_books.Count == 0
                ? Strings.T("Main.NoBooks")
                : string.Format(Strings.T("Main.BooksFound"), _books.Count));
        }
        catch (Exception ex)
        {
            if (generation != _loadGeneration)
                return;
            Log.Error($"LoadBooksAsync failed: {ex}");
            SetStatus(string.Format(Strings.T("Main.ListFailedStatus"), ex.Message));
        }
    }

    private void RenderBooks()
    {
        var withDownloaded = _found.Select(b => b with
        {
            AlreadyDownloaded = DownloadManager.FindExistingDownload(_settings, b) is not null,
        });

        IEnumerable<BookInfo> filtered = _settings.HideDownloaded
            ? withDownloaded.Where(b => !b.AlreadyDownloaded)
            : withDownloaded;

        _books = [.. (_settings.SortOrder switch
        {
            "author" => filtered.OrderBy(b => b.Author, StringComparer.OrdinalIgnoreCase).ThenBy(b => b.Title, StringComparer.OrdinalIgnoreCase),
            "length" => filtered.OrderByDescending(b => b.LengthMinutes).ThenBy(b => b.Title, StringComparer.OrdinalIgnoreCase),
            "added" => filtered.OrderByDescending(b => b.DateAdded ?? DateTimeOffset.MinValue).ThenBy(b => b.Title, StringComparer.OrdinalIgnoreCase),
            "series" => filtered.OrderBy(b => b.SeriesName ?? "~~~~", StringComparer.OrdinalIgnoreCase).ThenBy(b => b.SeriesPosition).ThenBy(b => b.Title, StringComparer.OrdinalIgnoreCase),
            _ => filtered.OrderBy(b => b.Title, StringComparer.OrdinalIgnoreCase),
        })];

        GtkSupport.ClearListBox(_booksList);
        foreach (var book in _books)
        {
            var row = Gtk.ListBoxRow.New();
            var rowBox = Gtk.Box.New(Gtk.Orientation.Vertical, 3);
            GtkSupport.SetMargins(rowBox, 8, 8, 12, 12);

            var topLine = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
            var title = Gtk.Label.New(DisplayText.FirstReal(BookInfo.UnknownTitle, book.Title, book.BookId));
            title.AddCssClass("book-row-title");
            title.SetXalign(0f);
            title.SetHexpand(true);
            title.SetEllipsize(Pango.EllipsizeMode.End);
            topLine.Append(title);

            if (book.AlreadyDownloaded)
            {
                var badge = Gtk.Label.New("Downloaded");
                badge.AddCssClass("badge");
                topLine.Append(badge);
            }

            var metaParts = new List<string>
            {
                DisplayText.FirstReal(BookInfo.UnknownAuthor, book.Author),
            };
            if (!string.IsNullOrWhiteSpace(book.Narrator))
                metaParts.Add(book.Narrator);
            if (book.LengthMinutes > 0)
                metaParts.Add($"{book.LengthMinutes / 60}h {book.LengthMinutes % 60}m");
            if (!string.IsNullOrWhiteSpace(book.Series))
                metaParts.Add(book.Series);

            var meta = Gtk.Label.New(string.Join(" · ", metaParts));
            meta.AddCssClass("book-row-meta");
            meta.SetXalign(0f);
            meta.SetEllipsize(Pango.EllipsizeMode.End);

            rowBox.Append(topLine);
            rowBox.Append(meta);
            row.SetChild(rowBox);
            GtkSupport.SetAccessibleName(row, book.ToString());
            _booksList.Append(row);
        }

        UpdateEmptyState();
        UpdateSelectionButtons();
    }

    private void DownloadSelectedBook()
    {
        var book = SelectedBook;
        if (book is null)
        {
            SetStatus(Strings.T("Main.SelectFirst"));
            return;
        }

        var provider = CurrentProvider;
        if (provider.RequiresLogin && !provider.IsConnected)
        {
            SetStatus(Strings.T("Audible.SignInBeforeDownload"));
            return;
        }

        void ContinueAfterDuplicateCheck(BookInfo chosen)
        {
            if (chosen.AlreadyDownloaded && _settings.WarnAboutDuplicates)
            {
                GtkSupport.Confirm(
                    _window,
                    Strings.T("Main.DuplicateTitle"),
                    string.Format(Strings.T("Main.DuplicateOne"), chosen.Title),
                    yes =>
                    {
                        if (yes)
                            EnqueueBook(provider, chosen);
                    });
            }
            else
            {
                EnqueueBook(provider, chosen);
            }
        }

        void ContinueAfterPlusCheck(BookInfo chosen)
        {
            if (chosen.Purchased == false)
            {
                GtkSupport.Confirm(
                    _window,
                    Strings.T("Drm.NotPurchasedTitle"),
                    string.Format(Strings.T("Drm.NotPurchased"), chosen.Title),
                    yes =>
                    {
                        if (yes)
                            ContinueAfterDuplicateCheck(chosen);
                    });
            }
            else
            {
                ContinueAfterDuplicateCheck(chosen);
            }
        }

        var formatOptions = FormatOptionsFor(provider, book);
        if (formatOptions.Count > 1)
        {
            var preselect = provider.Id == GutenbergProvider.ProviderId
                ? _settings.GutenbergFormat
                : _settings.OutputFormat;
            Dialogs.ShowDownloadFormat(_window, book.Title, formatOptions, preselect, chosenFormat =>
            {
                if (chosenFormat is null)
                    return;
                if (provider.Id == GutenbergProvider.ProviderId)
                    _settings.GutenbergFormat = chosenFormat;
                else if (provider.Id == AudibleProvider.ProviderId)
                    _settings.OutputFormat = chosenFormat;
                _settings.Save();
                ContinueAfterPlusCheck(book with { Format = chosenFormat });
            });
        }
        else
        {
            ContinueAfterPlusCheck(book);
        }
    }

    private static IReadOnlyList<(string Code, string Text)> FormatOptionsFor(IBookProvider provider, BookInfo book)
    {
        if (provider.Id == AudibleProvider.ProviderId)
        {
            return
            [
                ("m4b", Strings.T("Format.M4b")),
                ("mp3", Strings.T("Format.Mp3")),
                ("m4b-chapters", Strings.T("Format.M4bChapters")),
                ("mp3-chapters", Strings.T("Format.Mp3Chapters")),
            ];
        }

        if (provider.Id == GutenbergProvider.ProviderId && book.Formats is { Count: > 0 } formats)
        {
            return [.. formats.Keys.Select(k => (k, k.ToUpperInvariant()))];
        }

        return [];
    }

    private void EnqueueBook(IBookProvider provider, BookInfo book)
    {
        _lastProgressMilestone = -1;
        _queue.Enqueue(provider, book);
        _queue.Start();
        _cancelButton.SetVisible(true);
        _progressBar.SetVisible(true);
        _progressBar.SetFraction(0);
        _progressBar.SetText("0%");
        SetStatus(string.Format(Strings.T("Main.DownloadStarted"), book.Title));
    }

    private void CancelDownloads()
    {
        _queue.CancelActive();
        SetStatus(Strings.T("Main.Cancelling"));
    }

    private void OnQueueChanged()
    {
        if (Interlocked.Exchange(ref _queueChangePending, 1) != 0)
            return;

        GtkSupport.OnUi(() =>
        {
            Interlocked.Exchange(ref _queueChangePending, 0);
            var items = _queue.Items;
            var running = _queue.IsRunning;
            _cancelButton.SetVisible(running);

            var anyRefresh = false;
            foreach (var item in items)
            {
                if (item.Status == QueueStatus.Completed && _finishedDownloads.Add(item.Id))
                {
                    var msg = string.Format(Strings.T("Main.BookDownloaded"), item.Book.Title);
                    SetStatus(msg);
                    if (_settings.NotifyEachDownload)
                        GtkSupport.Notify(Strings.T("Notify.Title"), msg);
                    anyRefresh = true;
                }
                else if (item.Status == QueueStatus.Failed && _finishedDownloads.Add(item.Id))
                {
                    SetStatus(string.Format(Strings.T("Main.BookFailed"), item.Book.Title, item.Error ?? "Error"));
                }
            }

            if (anyRefresh)
                RenderBooks();

            var active = items.FirstOrDefault(i => i.Status == QueueStatus.Active);
            if (active is null)
                return;

            _progressBar.SetVisible(true);
            var percent = (int)Math.Clamp(Math.Round(active.Percent), 0, 100);
            _progressBar.SetFraction(percent / 100.0);
            _progressBar.SetText($"{percent}%");

            if (_settings.ProgressBeeps && _lastBeep != (active.Id, percent) && percent > 0)
            {
                _lastBeep = (active.Id, percent);
                LinuxSounds.ProgressBeep(percent);
            }

            if (_settings.AnnounceProgress)
            {
                var milestone = percent / 10 * 10;
                if (milestone > 0 && milestone != _lastProgressMilestone)
                {
                    _lastProgressMilestone = milestone;
                    SetStatus(string.Format(Strings.T("Main.ProgressAnnouncement"), active.Book.Title, milestone));
                }
            }
        });
    }

    private void OnQueueFinished(QueueFinishedSummary summary)
    {
        GtkSupport.OnUi(() =>
        {
            _cancelButton.SetVisible(false);
            if (summary.Failed == 0 && summary.Cancelled == 0 && summary.Completed > 0)
            {
                _progressBar.SetFraction(1.0);
                _progressBar.SetText("100%");
                SetStatus(string.Format(Strings.T("Main.AllFinishedOk"), summary.Completed));
                if (_settings.OpenFolderWhenFinished)
                    OpenDownloadFolder();
            }
            else
            {
                _progressBar.SetVisible(false);
                SetStatus(string.Format(Strings.T("Main.AllFinishedMixed"),
                    summary.Completed, summary.Failed, summary.Cancelled));
            }
            RenderBooks();
        });
    }

    private void PlaySelectedBook()
    {
        var book = SelectedBook;
        if (book is null)
        {
            SetStatus(Strings.T("Main.SelectFirst"));
            return;
        }

        var path = DownloadManager.FindExistingDownload(_settings, book);
        if (path is null)
        {
            SetStatus(Strings.T("Main.NotDownloadedYet"));
            return;
        }

        _activePlayer = PlayerDialog.Show(_window, _settings, book, path);
    }

    private void ShowBookDetails()
    {
        var book = SelectedBook;
        if (book is null)
        {
            SetStatus(Strings.T("Main.SelectFirst"));
            return;
        }

        var lines = new List<string>
        {
            $"{Strings.T("Details.Title")}: {DisplayText.FirstReal(BookInfo.UnknownTitle, book.Title, book.BookId)}",
            $"{Strings.T("Details.Author")}: {DisplayText.FirstReal(BookInfo.UnknownAuthor, book.Author)}",
        };
        if (!string.IsNullOrWhiteSpace(book.Narrator))
            lines.Add($"{Strings.T("Details.Narrator")}: {book.Narrator}");
        if (book.LengthMinutes > 0)
            lines.Add($"{Strings.T("Details.Length")}: {string.Format(Strings.T("Details.LengthValue"), book.LengthMinutes / 60, book.LengthMinutes % 60)}");
        if (!string.IsNullOrWhiteSpace(book.Series))
            lines.Add($"{Strings.T("Details.Series")}: {book.Series}");
        if (!string.IsNullOrWhiteSpace(book.Language))
            lines.Add($"{Strings.T("Details.Language")}: {book.Language}");
        if (book.DateAdded is { } added)
            lines.Add($"{Strings.T("Details.Added")}: {added.LocalDateTime:d}");
        if (ProviderRegistry.Find(book.ProviderId) is { } src)
            lines.Add($"{Strings.T("Details.Source")}: {src.DisplayName}");
        lines.Add($"{Strings.T("Details.Id")}: {book.BookId}");
        if (DownloadManager.FindExistingDownload(_settings, book) is { } file)
            lines.Add($"{Strings.T("Details.File")}: {file}");
        if (!string.IsNullOrWhiteSpace(book.Description))
            lines.Add($"{Strings.T("Details.Description")}: {book.Description}");

        Dialogs.ShowReadOnlyText(_window, $"{Strings.T("Details.Title")}: {book.Title}", string.Join(Environment.NewLine, lines));
    }

    private void OpenDownloadFolder()
    {
        try
        {
            Directory.CreateDirectory(_settings.OutputFolder);
            GtkSupport.OpenWithDesktop(_settings.OutputFolder);
        }
        catch (Exception ex)
        {
            SetStatus(string.Format(Strings.T("Main.OpenFolderFailed"), ex.Message));
        }
    }

    private void OpenSettings()
    {
        SettingsDialog.Show(_window, _settings, _audible, () =>
        {
            ApplyLocalization();
            SetStatus(string.Format(Strings.T("Main.SettingsSaved"), _settings.OutputFolder));
        });
    }

    private async void ExportBookList()
    {
        if (_books.Count == 0)
        {
            SetStatus(Strings.T("Main.NothingToExport"));
            return;
        }

        var defaultPath = Path.Combine(KnownFolders.Downloads, "audiobooks.csv");
        var (pickerRan, chosenPath) = await GtkSupport.PickSaveFileAsync(
            Strings.Plain(Strings.T("Menu.Export")), defaultPath);

        if (pickerRan && string.IsNullOrWhiteSpace(chosenPath))
            return; // User cancelled save dialog — never silently overwrite defaultPath.

        var path = chosenPath ?? defaultPath;
        try
        {
            static string Csv(string? value) => "\"" + (value ?? "").Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
            var sb = new StringBuilder();
            sb.AppendLine("Title,Author,Narrator,LengthMinutes,Series,Language,Source,BookId");
            foreach (var b in _books)
                sb.AppendLine($"{Csv(b.Title)},{Csv(b.Author)},{Csv(b.Narrator)},{b.LengthMinutes},{Csv(b.Series)},{Csv(b.Language)},{Csv(b.ProviderId)},{Csv(b.BookId)}");
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
            SetStatus(string.Format(Strings.T("Main.Exported"), _books.Count, path));
        }
        catch (Exception ex)
        {
            SetStatus(string.Format(Strings.T("Main.ExportFailed"), ex.Message));
        }
    }

    private async Task BackupNowAsync()
    {
        if (string.IsNullOrWhiteSpace(_settings.BackupFolder))
        {
            SetStatus(Strings.T("Backup.NoFolder"));
            return;
        }

        SetStatus(Strings.T("Backup.Running"));
        var downloader = new DownloadManager(_settings);
        var count = await downloader.BackupEverythingAsync(new Progress<string>(SetStatus));
        SetStatus(string.Format(Strings.T("Backup.Done"), count, _settings.BackupFolder));
    }

    private async Task CheckForUpdatesAsync(bool manual)
    {
        try
        {
            var version = typeof(MainWindow).Assembly.GetName().Version ?? new Version(1, 3, 0);
            var update = await UpdateChecker.CheckAsync(version);
            if (update is null)
            {
                if (manual)
                    SetStatus(Strings.T("Main.UpToDate"));
                return;
            }
            GtkSupport.OnUi(() => Dialogs.ShowUpdate(_window, update, () => _app.Quit()));
        }
        catch (Exception ex)
        {
            Log.Warn($"Update check failed: {ex.Message}");
            if (manual)
                SetStatus(string.Format(Strings.T("Main.UpdateFailed"), ex.Message));
        }
    }

    private bool OnKeyPressed(Gtk.EventControllerKey sender, Gtk.EventControllerKey.KeyPressedSignalArgs args)
    {
        if (args.Keyval == GtkSupport.KeyF1)
        {
            Dialogs.ShowShortcuts(_window);
            return true;
        }
        if (args.Keyval == GtkSupport.KeyF5)
        {
            RunSafely(() => LoadBooksAsync(forceRefresh: true), Strings.T("Main.Tasks.Reload"));
            return true;
        }
        if (args.Keyval == GtkSupport.KeyEscape && _queue.IsRunning)
        {
            CancelDownloads();
            return true;
        }

        if (!GtkSupport.HasCtrl(args.State))
            return false;

        switch (args.Keyval)
        {
            case GtkSupport.KeyF or GtkSupport.KeyFUpper:
                _searchEntry.GrabFocus();
                return true;
            case GtkSupport.KeyD or GtkSupport.KeyDUpper:
                DownloadSelectedBook();
                return true;
            case GtkSupport.KeyP or GtkSupport.KeyPUpper:
                PlaySelectedBook();
                return true;
            case GtkSupport.KeyI or GtkSupport.KeyIUpper:
                ShowBookDetails();
                return true;
            case GtkSupport.KeyR or GtkSupport.KeyRUpper:
                RunSafely(() => LoadBooksAsync(forceRefresh: true), Strings.T("Main.Tasks.Reload"));
                return true;
            case GtkSupport.KeyO or GtkSupport.KeyOUpper:
                OpenDownloadFolder();
                return true;
            case GtkSupport.KeyB or GtkSupport.KeyBUpper:
                RunSafely(BackupNowAsync, "backup");
                return true;
            case GtkSupport.KeyComma:
                OpenSettings();
                return true;
            case GtkSupport.KeyQ or GtkSupport.KeyQUpper:
                _app.Quit();
                return true;
            default:
                return false;
        }
    }

    private void SetStatus(string message)
    {
        GtkSupport.OnUi(() =>
        {
            _statusLabel.SetText(message);
            if (_settings.AnnounceStatusChanges)
                GtkSupport.Announce(_statusLabel, message);
        });
    }

    private async void RunSafely(Func<Task> action, string taskName)
    {
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            Log.Error($"Task '{taskName}' failed: {ex}");
            SetStatus(string.Format(Strings.T("Main.UnexpectedErrorDetail"), taskName, ex.Message, Log.FilePath));
        }
    }
}
