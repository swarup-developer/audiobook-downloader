namespace AudiobookDownloader.GtkApp;

/// <summary>
/// Linux implementation of <see cref="IAudibleSignInWindow"/>.
/// Opens the Amazon sign-in page in the user's default browser via <c>xdg-open</c>
/// (avoiding a hard runtime dependency on WebKitGTK) and lets the user paste the
/// redirected landing address. The URL is strictly validated with the shared
/// <see cref="AudibleSignInRedirect"/> rules before it is handed back to AudibleApi.
/// </summary>
internal sealed class AudibleSignInDialog
{
    public static string? Show(Gtk.Window parent, AudibleSignInRequest request)
    {
        string? result = null;
        var done = false;

        var dialog = Gtk.Window.New();
        dialog.SetTitle(Strings.T("Login.Title"));
        dialog.SetDefaultSize(640, 320);
        dialog.SetModal(true);
        dialog.SetDestroyWithParent(true);
        dialog.SetTransientFor(parent);
        GtkSupport.ApplyDirection(dialog);

        var root = Gtk.Box.New(Gtk.Orientation.Vertical, 12);
        GtkSupport.SetMargin(root, 16);

        var info = Gtk.Label.New(
            "Sign in using your web browser, then copy the final address Amazon redirects to " +
            "(containing openid.oa2.authorization_code) and paste it below.");
        info.SetWrap(true);
        info.SetXalign(0f);
        GtkSupport.SetAccessibleName(info, "Audible sign-in instructions");
        root.Append(info);

        var status = Gtk.Label.New(string.Empty);
        status.SetWrap(true);
        status.SetXalign(0f);

        var actions = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
        var openBrowser = Gtk.Button.NewWithLabel("Open sign-in page");
        openBrowser.AddCssClass("suggested-action");
        GtkSupport.SetAccessibleName(openBrowser, "Open sign-in page in browser");
        openBrowser.OnClicked += (_, _) =>
        {
            try
            {
                GtkSupport.OpenWithDesktop(request.LoginUrl);
                status.SetText("Browser opened. Complete sign-in and paste the redirected address below.");
            }
            catch (Exception ex)
            {
                GtkSupport.ShowMessage(dialog, Strings.T("Audible.SignInFailedTitle"), ex.Message);
            }
        };

        var copyUrl = Gtk.Button.NewWithLabel("Copy sign-in link");
        GtkSupport.SetAccessibleName(copyUrl, "Copy sign-in link");
        copyUrl.OnClicked += (_, _) =>
        {
            var display = Gdk.Display.GetDefault();
            display?.GetClipboard().SetText(request.LoginUrl);
            status.SetText("Sign-in link copied to clipboard.");
            GtkSupport.Announce(status, "Sign-in link copied to clipboard.");
        };

        actions.Append(openBrowser);
        actions.Append(copyUrl);
        root.Append(actions);

        var entryLabel = Gtk.Label.New("Redirected URL:");
        entryLabel.SetXalign(0f);
        var urlEntry = Gtk.Entry.New();
        urlEntry.SetPlaceholderText("https://www.amazon.com/ap/maplanding?openid.oa2.authorization_code=...");
        urlEntry.SetHexpand(true);
        entryLabel.SetMnemonicWidget(urlEntry);
        GtkSupport.SetAccessibleName(urlEntry, "Redirected URL");
        root.Append(entryLabel);
        root.Append(urlEntry);
        root.Append(status);

        var buttons = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
        buttons.SetHalign(Gtk.Align.End);
        var cancel = Gtk.Button.NewWithMnemonic(GtkSupport.Mnemonic(Strings.T("Common.Cancel")));
        var submit = Gtk.Button.NewWithMnemonic(GtkSupport.Mnemonic(Strings.T("Common.OK")));
        GtkSupport.SetAccessibleName(cancel, Strings.T("Common.Cancel"));
        GtkSupport.SetAccessibleName(submit, Strings.T("Common.OK"));

        var loop = GLib.MainLoop.New(null, false);

        void TrySubmit()
        {
            if (done)
                return;
            var pasted = urlEntry.GetText().Trim();
            var code = AudibleSignInRedirect.AuthorizationCode(pasted);
            if (code is null)
            {
                const string err = "That URL does not contain a valid Amazon/Audible authorization code.";
                status.SetText(err);
                GtkSupport.Announce(status, err, highPriority: true);
                return;
            }

            result = AudibleSignInRedirect.ResponseUrl(pasted, code);
            done = true;
            dialog.Close();
            loop.Quit();
        }

        void Cancel()
        {
            if (done)
                return;
            done = true;
            result = null;
            dialog.Close();
            loop.Quit();
        }

        submit.OnClicked += (_, _) => TrySubmit();
        urlEntry.OnActivate += (_, _) => TrySubmit();
        cancel.OnClicked += (_, _) => Cancel();
        dialog.OnCloseRequest += (_, _) =>
        {
            if (!done)
            {
                done = true;
                loop.Quit();
            }
            return false;
        };

        var keys = Gtk.EventControllerKey.New();
        keys.OnKeyPressed += (_, args) =>
        {
            if (args.Keyval == GtkSupport.KeyEscape)
            {
                Cancel();
                return true;
            }
            return false;
        };
        dialog.AddController(keys);

        buttons.Append(cancel);
        buttons.Append(submit);
        root.Append(buttons);

        dialog.SetChild(root);
        dialog.Present();
        openBrowser.GrabFocus();

        loop.Run();
        return result;
    }
}
