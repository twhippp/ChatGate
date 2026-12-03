using System.Windows;

namespace ChatGate;

public partial class App : Application
{
    // One instance owns the overlay, the tray icon and the settings file.
    private static Mutex? _instanceLock;

    private static void Log(string msg) => Services.TwitchLog.Write("App", msg);

    private void Application_Startup(object sender, StartupEventArgs e)
    {
        _instanceLock = new Mutex(true, @"Local\ChatGate.SingleInstance", out bool isFirst);
        if (!isFirst)
        {
            MessageBox.Show("ChatGate is already running.", "ChatGate",
                MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            Log($"UnhandledException: {args.ExceptionObject}");
        DispatcherUnhandledException += (_, args) =>
        {
            Log($"DispatcherUnhandledException: {args.Exception}");
            args.Handled = true;
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
            Log($"UnobservedTaskException: {args.Exception}");
    }
}
