using System.Windows;
using System.Windows.Threading;
using BlindBop.Services;
using Application = System.Windows.Application;
using MessageBox = System.Windows.MessageBox;

namespace BlindBop;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        LogService.LogMessage("BlindBop starting.");

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex)
            {
                LogService.Log(ex);
            }
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            LogService.Log(args.Exception);
            args.SetObserved();
        };
    }

    protected override void OnExit(ExitEventArgs e)
    {
        LogService.LogMessage($"BlindBop exiting with code {e.ApplicationExitCode}.");
        base.OnExit(e);
    }

    private static void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        LogService.Log(e.Exception);
        MessageBox.Show(
            $"BlindBop hit an unexpected error.\n\n{e.Exception.Message}\n\nLog: {LogService.LogPath}",
            "BlindBop Error",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        e.Handled = true;
    }
}
