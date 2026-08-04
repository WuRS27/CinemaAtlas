using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace CinemaAtlas.App;

public partial class App : System.Windows.Application
{
    public static string DataRoot { get; private set; } = "";

    protected override void OnStartup(StartupEventArgs e)
    {
        DataRoot = ResolveDataRoot();
        Directory.CreateDirectory(DataRoot);
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
        base.OnStartup(e);
        var window = new MainWindow();
        MainWindow = window;
        window.Show();
    }

    public static void LogError(Exception exception)
    {
        try
        {
            Directory.CreateDirectory(DataRoot);
            File.AppendAllText(Path.Combine(DataRoot, "startup-error.txt"), $"[{DateTime.Now:O}] {exception}\r\n\r\n");
        }
        catch
        {
            // Logging must not become a second startup failure.
        }
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        LogError(e.Exception);
        System.Windows.MessageBox.Show(e.Exception.Message, "CinemaAtlas \u64CD\u4F5C\u5931\u8D25", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }

    private static void OnUnhandledException(object? sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception exception) LogError(exception);
    }

    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        LogError(e.Exception);
        e.SetObserved();
    }

    private static string ResolveDataRoot()
    {
        var configured = Environment.GetEnvironmentVariable("CINEMAATLAS_DATA_ROOT");
        if (!string.IsNullOrWhiteSpace(configured)) return configured;
        var preferred = Path.Combine(@"D:\", "CinemaAtlas", "Data");
        return Directory.Exists(Path.Combine(@"D:\", "CinemaAtlas"))
            ? preferred
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CinemaAtlas", "Data");
    }
}
