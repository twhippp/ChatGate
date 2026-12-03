using System.Windows;

namespace ChatGate;

public partial class App : Application
{
    private static void Log(string msg) => Services.TwitchLog.Write("App", msg);

    private void Application_Startup(object sender, StartupEventArgs e)
    {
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
