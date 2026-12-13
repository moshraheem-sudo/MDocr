using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Threading;
// UseWindowsForms+UseWPF implicit global usings make bare Application/MessageBox
// ambiguous (System.Windows.Forms vs System.Windows); pin the WPF types.
using MessageBox = System.Windows.MessageBox;

namespace Moss.Native;

/// <summary>
/// Application entry point with global exception logging.
/// Every unhandled exception is recorded to data/logs/app-errors.log
/// (full exception type, message and stack trace) instead of being lost
/// in a KERNELBASE/WER bucket. Dispatcher exceptions are shown as a
/// recoverable error when a window exists; nothing is silently swallowed.
/// </summary>
public partial class App : System.Windows.Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        // Startup context goes to the log BEFORE any window is created, so a
        // startup failure (the 0xe0434352 class) always leaves a trace with the
        // process bitness that a P/Invoke variant depends on.
        LogLine($"Startup · process bits={IntPtr.Size * 8} · assembly={typeof(App).Assembly.GetName().Version}");
        base.OnStartup(e);
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex) LogError("AppDomain.UnhandledException", ex);
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            LogError("TaskScheduler.UnobservedTaskException", args.Exception);
            args.SetObserved();
        };
        // The main window is created explicitly (no StartupUri) so any XAML or
        // window-subclass failure during construction is caught here, logged with
        // its full stack trace, and reported instead of dying as an unhandled
        // 0xe0434352 process termination.
        try
        {
            var window = new MainWindow();
            MainWindow = window;
            window.Show();
        }
        catch (Exception ex)
        {
            LogError("Startup.WindowCreation", ex);
            try
            {
                MessageBox.Show(
                    $"MDocr v1.0 could not start.\n\n{ex.GetType().Name}: {ex.Message}\n\nFull details were written to:\n{LogFilePath()}",
                    "MDocr v1.0", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch { /* never throw from the error handler itself */ }
            Shutdown(1);
        }
    }

    internal static void LogLine(string text)
    {
        try
        {
            var path = LogFilePath();
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.AppendAllText(path, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {text}{Environment.NewLine}", new UTF8Encoding(false));
        }
        catch { /* logging must never throw */ }
    }

    void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        LogError("DispatcherUnhandledException", e.Exception);
        // Keep the app alive for recoverable UI errors; a friendly dialog
        // replaces the raw crash. The full stack trace is in the log file.
        try
        {
            MessageBox.Show(
                "An unexpected error occurred and was logged. The application will try to continue.\n\n" +
                $"{e.Exception.GetType().Name}: {e.Exception.Message}\n\n" +
                $"Details: {LogFilePath()}",
                "MDocr v1.0", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch { /* never throw from the error handler itself */ }
        e.Handled = true;
    }

    static string LogFilePath()
    {
        // Fully qualify the type: inside App (derived from Application) the simple
        // name MainWindow binds to the inherited Application.MainWindow instance
        // property, which caused CS0120 for this static call.
        try { return Path.Combine(global::Moss.Native.MainWindow.ResolveDataDirectory(), "logs", "app-errors.log"); }
        catch { return Path.Combine(AppContext.BaseDirectory, "app-errors.log"); }
    }

    internal static void LogError(string source, Exception ex)
    {
        try
        {
            var path = LogFilePath();
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var text = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {source}{Environment.NewLine}{ex}{Environment.NewLine}{Environment.NewLine}";
            File.AppendAllText(path, text, new UTF8Encoding(false));
        }
        catch { /* logging must never throw */ }
    }
}
