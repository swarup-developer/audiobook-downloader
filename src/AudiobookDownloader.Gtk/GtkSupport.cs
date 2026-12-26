using System.Diagnostics;
using System.Runtime.InteropServices;

namespace AudiobookDownloader.GtkApp;

/// <summary>
/// Helpers for GTK 4 UI marshaling, AT-SPI / Orca accessibility announcements,
/// keyboard mnemonics, RTL direction, and Linux desktop integration.
/// </summary>
internal static class GtkSupport
{
    // X11 / GDK keysyms (stable across GTK 4 and GirCore versions).
    public const uint KeyReturn = 0xFF0D;
    public const uint KeyEnterKp = 0xFF8D;
    public const uint KeyEscape = 0xFF1B;
    public const uint KeySpace = 0x0020;
    public const uint KeyLeft = 0xFF51;
    public const uint KeyRight = 0xFF53;
    public const uint KeyF1 = 0xFFBE;
    public const uint KeyF5 = 0xFFC2;
    public const uint KeyComma = 0x002C;
    public const uint KeyD = 0x0064;
    public const uint KeyDUpper = 0x0044;
    public const uint KeyF = 0x0066;
    public const uint KeyFUpper = 0x0046;
    public const uint KeyI = 0x0069;
    public const uint KeyIUpper = 0x0049;
    public const uint KeyO = 0x006F;
    public const uint KeyOUpper = 0x004F;
    public const uint KeyP = 0x0070;
    public const uint KeyPUpper = 0x0050;
    public const uint KeyR = 0x0072;
    public const uint KeyRUpper = 0x0052;
    public const uint KeyB = 0x0062;
    public const uint KeyBUpper = 0x0042;
    public const uint KeyQ = 0x0071;
    public const uint KeyQUpper = 0x0051;

    private const int GtkAccessibleAnnouncementPriorityMedium = 1;
    private const int GtkAccessibleAnnouncementPriorityHigh = 2;

    // Exact enum values from Gtk-4.0.gir (GtkAccessibleProperty).
    private const int GtkAccessiblePropertyDescription = 1;
    private const int GtkAccessiblePropertyLabel = 4;

    // GLib G_TYPE_STRING fundamental type id (16 << 2).
    private static readonly nuint GTypeString = 64;

    [StructLayout(LayoutKind.Sequential)]
    private struct GValue
    {
        public nuint GType;
        public ulong Data0;
        public ulong Data1;
    }

    private static bool _announceAvailable = true;
    private static bool _propertyAvailable = true;

    /// <summary>Converts WinForms-style "&amp;Search" mnemonics to GTK-style "_Search".</summary>
    public static string Mnemonic(string? text) =>
        (text ?? string.Empty).Replace("_", "__", StringComparison.Ordinal).Replace("&", "_", StringComparison.Ordinal);

    /// <summary>Plain text without mnemonic markers, trimmed of trailing colons and ellipses.</summary>
    public static string AccessibleText(string? text) =>
        Strings.Plain(text).TrimEnd(':', '…', '.');

    /// <summary>Runs <paramref name="action"/> once on the GTK main thread.</summary>
    public static void OnUi(Action action)
    {
        GLib.Functions.IdleAdd(0, () =>
        {
            action();
            return false;
        });
    }

    /// <summary>Sets the widget text direction to match the selected interface language (RTL for Urdu).</summary>
    public static void ApplyDirection(Gtk.Widget widget)
    {
        widget.SetDirection(Strings.IsRightToLeft ? Gtk.TextDirection.Rtl : Gtk.TextDirection.Ltr);
    }

    /// <summary>Sets margins on all four sides of a widget.</summary>
    public static void SetMargins(Gtk.Widget widget, int top, int bottom, int start, int end)
    {
        widget.SetMarginTop(top);
        widget.SetMarginBottom(bottom);
        widget.SetMarginStart(start);
        widget.SetMarginEnd(end);
    }

    /// <summary>Sets uniform margins on all four sides of a widget.</summary>
    public static void SetMargin(Gtk.Widget widget, int all) => SetMargins(widget, all, all, all, all);

    /// <summary>True when Control (and not Super/Alt) is pressed on a key event.</summary>
    public static bool HasCtrl(Gdk.ModifierType state) =>
        (state & Gdk.ModifierType.ControlMask) != 0 &&
        (state & Gdk.ModifierType.AltMask) == 0;

    /// <summary>
    /// Attaches an AT-SPI accessible label (and optional description) using the
    /// non-variadic <c>gtk_accessible_update_property_value</c> ABI so it is safe
    /// on both x86_64 and ARM64 and read accurately by Orca.
    /// </summary>
    public static void SetAccessibleName(Gtk.Widget widget, string? name, string? description = null)
    {
        var cleanName = AccessibleText(name);
        if (!string.IsNullOrEmpty(description))
            widget.SetTooltipText(description);

        if (!_propertyAvailable || widget.Handle is null || widget.Handle.IsInvalid)
            return;

        try
        {
            var handle = widget.Handle.DangerousGetHandle();
            if (!string.IsNullOrEmpty(cleanName))
                UpdateAccessibleStringProperty(handle, GtkAccessiblePropertyLabel, cleanName);

            if (!string.IsNullOrEmpty(description))
                UpdateAccessibleStringProperty(handle, GtkAccessiblePropertyDescription, description);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            _propertyAvailable = false;
            Log.Warn($"GTK accessible property helper unavailable: {ex.Message}");
        }
    }

    private static void UpdateAccessibleStringProperty(IntPtr accessible, int property, string text)
    {
        var prop = new[] { property };
        var val = default(GValue);
        g_value_init(ref val, GTypeString);
        try
        {
            g_value_set_string(ref val, text);
            var vals = new[] { val };
            gtk_accessible_update_property_value(accessible, 1, prop, vals);
        }
        finally
        {
            g_value_unset(ref val);
        }
    }

    /// <summary>
    /// Announces a live status update to Orca via GTK 4.14's <c>gtk_accessible_announce</c>.
    /// Silently no-ops on older GTK 4 runtimes without speaking with a built-in voice.
    /// </summary>
    public static void Announce(Gtk.Widget widget, string message, bool highPriority = false)
    {
        if (string.IsNullOrWhiteSpace(message) || !_announceAvailable || widget.Handle is null || widget.Handle.IsInvalid)
            return;

        try
        {
            gtk_accessible_announce(
                widget.Handle.DangerousGetHandle(),
                message,
                highPriority ? GtkAccessibleAnnouncementPriorityHigh : GtkAccessibleAnnouncementPriorityMedium);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            _announceAvailable = false;
            Log.Warn($"GTK accessible announce unavailable (requires GTK 4.14+): {ex.Message}");
        }
    }

    /// <summary>Opens a folder, file, or URL with <c>xdg-open</c>.</summary>
    public static void OpenWithDesktop(string target)
    {
        var opener = FindOnPath("xdg-open")
                     ?? throw new InvalidOperationException("xdg-open is not installed on this system.");
        var psi = new ProcessStartInfo { FileName = opener, UseShellExecute = false };
        psi.ArgumentList.Add(target);
        using var proc = Process.Start(psi);
    }

    /// <summary>Shows a desktop notification via <c>notify-send</c> when available.</summary>
    public static void Notify(string title, string body)
    {
        try
        {
            var notifier = FindOnPath("notify-send");
            if (notifier is null)
                return;

            var psi = new ProcessStartInfo
            {
                FileName = notifier,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("--app-name=Audiobook Downloader");
            psi.ArgumentList.Add(title);
            psi.ArgumentList.Add(body);
            using var proc = Process.Start(psi);
        }
        catch (Exception ex)
        {
            Log.Warn($"Desktop notification failed: {ex.Message}");
        }
    }

    /// <summary>Runs the folder picker off the UI thread so GTK and Orca stay responsive.</summary>
    public static Task<string?> PickFolderAsync(string title, string? initialFolder) =>
        Task.Run(() => PickFolder(title, initialFolder));

    /// <summary>Asks the user to choose a folder using <c>zenity</c> when available.</summary>
    public static string? PickFolder(string title, string? initialFolder)
    {
        var zenity = FindOnPath("zenity");
        if (zenity is null)
            return null;

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = zenity,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("--file-selection");
            psi.ArgumentList.Add("--directory");
            psi.ArgumentList.Add($"--title={title}");
            if (!string.IsNullOrWhiteSpace(initialFolder))
                psi.ArgumentList.Add($"--filename={Path.TrimEndingDirectorySeparator(initialFolder)}/");

            using var process = Process.Start(psi);
            if (process is null)
                return null;

            var selected = process.StandardOutput.ReadToEnd().Trim();
            process.WaitForExit();
            return process.ExitCode == 0 && !string.IsNullOrWhiteSpace(selected) ? selected : null;
        }
        catch (Exception ex)
        {
            Log.Warn($"Folder picker failed: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// Asks the user where to save a file using <c>zenity</c> when available.
    /// Returns <c>PickerRan = false</c> when <c>zenity</c> is missing so callers can
    /// fall back cleanly, and <c>PickerRan = true, Path = null</c> when cancelled.
    /// </summary>
    public static Task<(bool PickerRan, string? Path)> PickSaveFileAsync(string title, string defaultFileName) =>
        Task.Run(() =>
        {
            var zenity = FindOnPath("zenity");
            if (zenity is null)
                return (false, (string?)null);

            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = zenity,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    CreateNoWindow = true,
                };
                psi.ArgumentList.Add("--file-selection");
                psi.ArgumentList.Add("--save");
                psi.ArgumentList.Add("--confirm-overwrite");
                psi.ArgumentList.Add($"--title={title}");
                psi.ArgumentList.Add($"--filename={defaultFileName}");

                using var process = Process.Start(psi);
                if (process is null)
                    return (false, (string?)null);

                var selected = process.StandardOutput.ReadToEnd().Trim();
                process.WaitForExit();
                return process.ExitCode == 0 && !string.IsNullOrWhiteSpace(selected)
                    ? (true, selected)
                    : (true, (string?)null);
            }
            catch (Exception ex)
            {
                Log.Warn($"Save file picker failed: {ex.Message}");
                return (false, (string?)null);
            }
        });

    /// <summary>Builds a clean flat left-aligned action button for popover menus.</summary>
    public static Gtk.Button NewPopoverItem(string text, Action onClick, Gtk.Popover popover)
    {
        var btn = Gtk.Button.NewWithMnemonic(Mnemonic(text));
        btn.AddCssClass("flat");
        var child = btn.GetChild();
        if (child is Gtk.Label lbl)
            lbl.SetXalign(0f);
        btn.SetHexpand(true);
        SetAccessibleName(btn, text);
        btn.OnClicked += (_, _) =>
        {
            popover.Popdown();
            onClick();
        };
        return btn;
    }

    /// <summary>Shows a simple modal message dialog with one OK button.</summary>
    public static void ShowMessage(Gtk.Window? parent, string title, string message)
    {
        var dialog = Gtk.Window.New();
        dialog.SetTitle(title);
        dialog.SetDefaultSize(460, 180);
        dialog.SetModal(true);
        dialog.SetDestroyWithParent(true);
        if (parent is not null)
            dialog.SetTransientFor(parent);
        ApplyDirection(dialog);

        var box = Gtk.Box.New(Gtk.Orientation.Vertical, 12);
        SetMargin(box, 16);

        var label = Gtk.Label.New(message);
        label.SetWrap(true);
        label.SetXalign(0f);
        label.SetSelectable(true);
        label.SetVexpand(true);
        SetAccessibleName(label, message);
        box.Append(label);

        var ok = Gtk.Button.NewWithMnemonic(Mnemonic(Strings.T("Common.OK")));
        ok.SetHalign(Gtk.Align.End);
        SetAccessibleName(ok, Strings.T("Common.OK"));
        ok.OnClicked += (_, _) => dialog.Close();
        box.Append(ok);

        var keys = Gtk.EventControllerKey.New();
        keys.OnKeyPressed += (_, args) =>
        {
            if (args.Keyval is KeyEscape or KeyReturn or KeyEnterKp)
            {
                dialog.Close();
                return true;
            }
            return false;
        };
        dialog.AddController(keys);

        dialog.SetChild(box);
        dialog.Present();
        ok.GrabFocus();
    }

    /// <summary>Shows a modal Yes/No confirmation dialog and invokes <paramref name="onResult"/>.</summary>
    public static void Confirm(Gtk.Window parent, string title, string message, Action<bool> onResult)
    {
        var dialog = Gtk.Window.New();
        dialog.SetTitle(title);
        dialog.SetDefaultSize(460, 190);
        dialog.SetModal(true);
        dialog.SetDestroyWithParent(true);
        dialog.SetTransientFor(parent);
        ApplyDirection(dialog);

        var decided = false;
        void Finish(bool answer)
        {
            if (decided)
                return;
            decided = true;
            dialog.Close();
            onResult(answer);
        }

        var box = Gtk.Box.New(Gtk.Orientation.Vertical, 12);
        SetMargin(box, 16);

        var label = Gtk.Label.New(message);
        label.SetWrap(true);
        label.SetXalign(0f);
        label.SetSelectable(true);
        label.SetVexpand(true);
        SetAccessibleName(label, message);
        box.Append(label);

        var buttons = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
        buttons.SetHalign(Gtk.Align.End);

        var cancel = Gtk.Button.NewWithMnemonic(Mnemonic(Strings.T("Common.Cancel")));
        SetAccessibleName(cancel, Strings.T("Common.Cancel"));
        cancel.OnClicked += (_, _) => Finish(false);

        var ok = Gtk.Button.NewWithMnemonic(Mnemonic(Strings.T("Common.OK")));
        SetAccessibleName(ok, Strings.T("Common.OK"));
        ok.OnClicked += (_, _) => Finish(true);

        buttons.Append(cancel);
        buttons.Append(ok);
        box.Append(buttons);

        var keys = Gtk.EventControllerKey.New();
        keys.OnKeyPressed += (_, args) =>
        {
            if (args.Keyval == KeyEscape)
            {
                Finish(false);
                return true;
            }
            if (args.Keyval is KeyReturn or KeyEnterKp)
            {
                Finish(true);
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
                onResult(false);
            }
            return false;
        };

        dialog.SetChild(box);
        dialog.Present();
        ok.GrabFocus();
    }

    /// <summary>Finds an executable on <c>PATH</c>, or returns null.</summary>
    public static string? FindOnPath(string executable)
    {
        var pathVar = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrEmpty(pathVar))
            return null;

        foreach (var dir in pathVar.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(dir, executable);
            if (File.Exists(candidate))
                return candidate;
        }
        return null;
    }

    /// <summary>Removes every child row from a <see cref="Gtk.ListBox"/> (compatible with all GTK 4 versions).</summary>
    public static void ClearListBox(Gtk.ListBox listBox)
    {
        while (listBox.GetFirstChild() is { } child)
            listBox.Remove(child);
    }

    /// <summary>Reads the currently selected text from a <see cref="Gtk.DropDown"/> backed by a <see cref="Gtk.StringList"/>.</summary>
    public static string SelectedString(Gtk.DropDown dropDown) =>
        dropDown.GetSelectedItem() is Gtk.StringObject obj ? obj.GetString() : string.Empty;

    /// <summary>Replaces all items in a <see cref="Gtk.DropDown"/> with <paramref name="items"/>.</summary>
    public static void SetDropDownItems(Gtk.DropDown dropDown, IReadOnlyList<string> items, int selectedIndex = 0)
    {
        var list = Gtk.StringList.New([.. items]);
        dropDown.SetModel(list);
        if (items.Count > 0)
            dropDown.SetSelected((uint)Math.Clamp(selectedIndex, 0, items.Count - 1));
    }

    /// <summary>Gets the text inside a <see cref="Gtk.TextView"/>.</summary>
    public static string GetText(Gtk.TextView view)
    {
        var buffer = view.GetBuffer();
        buffer.GetStartIter(out var start);
        buffer.GetEndIter(out var end);
        return buffer.GetText(start, end, includeHiddenChars: false);
    }

    /// <summary>Sets the text inside a <see cref="Gtk.TextView"/>.</summary>
    public static void SetText(Gtk.TextView view, string text)
    {
        view.GetBuffer().SetText(text, -1);
    }

    [DllImport("libgtk-4.so.1", EntryPoint = "gtk_accessible_announce", CallingConvention = CallingConvention.Cdecl)]
    private static extern void gtk_accessible_announce(
        IntPtr accessible,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string message,
        int priority);

    [DllImport("libgtk-4.so.1", EntryPoint = "gtk_accessible_update_property_value", CallingConvention = CallingConvention.Cdecl)]
    private static extern void gtk_accessible_update_property_value(
        IntPtr accessible,
        int nProperties,
        int[] properties,
        GValue[] values);

    [DllImport("libgobject-2.0.so.0", EntryPoint = "g_value_init", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr g_value_init(ref GValue value, nuint gType);

    [DllImport("libgobject-2.0.so.0", EntryPoint = "g_value_set_string", CallingConvention = CallingConvention.Cdecl)]
    private static extern void g_value_set_string(
        ref GValue value,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string text);

    [DllImport("libgobject-2.0.so.0", EntryPoint = "g_value_unset", CallingConvention = CallingConvention.Cdecl)]
    private static extern void g_value_unset(ref GValue value);
}
