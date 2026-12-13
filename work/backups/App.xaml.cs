using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Threading;

namespace Moss.Native;

/// <summary>
/// Application entry point with global exception logging.
/// Every unhandled exception is recorded to data/logs/app-errors.log
/// (full exception type, message and stack trace) instead of being lost
/// in a KERNELBASE/WER bucket. Dispatcher exceptions are shown as a
/// recoverable error when a window exists; nothing is silently swallowed.
/// </summary>
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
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
                "MOSS OCR Studio", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch { /* never throw from the error handler itself */ }
        e.Handled = true;
    }

    static string LogFilePath()
    {
        try { return Path.Combine(MainWindow.ResolveDataDirectory(), "logs", "app-errors.log"); }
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
