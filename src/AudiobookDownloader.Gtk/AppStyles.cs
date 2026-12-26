namespace AudiobookDownloader.GtkApp;

/// <summary>
/// Clean, native GTK 4 stylesheet using system semantic colors so the app adapts
/// automatically to Light Mode, Dark Mode, and High Contrast across Debian, Ubuntu,
/// Linux Mint, and Fedora desktops.
/// </summary>
internal static class AppStyles
{
    private const string Css = """
        .app-surface {
            background-color: @window_bg_color;
        }
        .card {
            background-color: @view_bg_color;
            border: 1px solid alpha(@borders, 0.75);
            border-radius: 12px;
        }
        .action-bar {
            background-color: @window_bg_color;
            border-top: 1px solid alpha(@borders, 0.75);
        }
        .app-title {
            font-weight: 700;
            font-size: 14px;
        }
        .app-subtitle {
            font-size: 11px;
            opacity: 0.72;
        }
        .section-heading {
            font-weight: 700;
            font-size: 13px;
        }
        .muted {
            opacity: 0.72;
            font-size: 12px;
        }
        .book-row-title {
            font-weight: 600;
            font-size: 13.5px;
        }
        .book-row-meta {
            opacity: 0.72;
            font-size: 12px;
        }
        .badge {
            font-size: 10.5px;
            font-weight: 600;
            padding: 2px 8px;
            border-radius: 999px;
            background-color: alpha(@accent_bg_color, 0.16);
            color: @accent_color;
        }
        .count-pill {
            font-size: 11px;
            font-weight: 600;
            padding: 2px 9px;
            border-radius: 999px;
            background-color: alpha(@window_fg_color, 0.08);
        }
        .empty-state {
            padding: 36px 24px;
        }
        .empty-title {
            font-weight: 700;
            font-size: 16px;
        }
        .book-list row {
            border-bottom: 1px solid alpha(@borders, 0.38);
            padding: 2px 4px;
        }
        .book-list row:last-child {
            border-bottom: none;
        }
        .popover-menu button {
            padding: 7px 12px;
            border-radius: 6px;
        }
        progressbar trough {
            min-height: 8px;
            border-radius: 999px;
        }
        progressbar progress {
            min-height: 8px;
            border-radius: 999px;
        }
        """;

    private static bool _loaded;

    public static void Install()
    {
        if (_loaded)
            return;
        _loaded = true;

        try
        {
            var display = Gdk.Display.GetDefault();
            if (display is null)
                return;

            var provider = Gtk.CssProvider.New();
            provider.LoadFromString(Css);
            Gtk.StyleContext.AddProviderForDisplay(display, provider, 600);
        }
        catch (Exception ex)
        {
            Log.Warn($"Could not load custom GTK stylesheet: {ex.Message}");
        }
    }
}
