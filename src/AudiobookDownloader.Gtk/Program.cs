namespace AudiobookDownloader.GtkApp;

internal static class Program
{
    public static int Main(string[] args)
    {
        if (args.Any(a => a.Equals("--self-test", StringComparison.OrdinalIgnoreCase)))
        {
            var reportPath = args.FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal));
            return SelfTest.Run(reportPath);
        }

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            try { Log.Error($"Unhandled error: {e.ExceptionObject}"); } catch { }
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            try { Log.Error($"Background task failed: {e.Exception}"); } catch { }
            e.SetObserved();
        };

        var app = Gtk.Application.New("io.github.swarup.audiobookdownloader", Gio.ApplicationFlags.FlagsNone);
        app.OnActivate += (_, _) =>
        {
            var window = new MainWindow(app);
            window.Present();
        };

        return app.RunWithSynchronizationContext(args);
    }
}
