using System.Windows;
using System.Windows.Threading;

namespace SHADOW.Desktop;

public partial class App : Application
{
    public App()
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        AppLog.Error("app.dispatcher.unhandled", e.Exception);
        try
        {
            MessageBox.Show(
                "SHADOW encountered an unexpected error and must close.\n\n" +
                "A diagnostic entry was saved in %LOCALAPPDATA%\\SHADOW\\Logs.\n" +
                "Please share the latest log date and error type when requesting help.",
                "SHADOW - Unexpected error",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        catch
        {
            // A secondary UI failure must not hide the original application error.
        }

        e.Handled = true;
        Shutdown(-1);
    }

    private static void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception exception)
            AppLog.Error("app.domain.unhandled", exception);
        else
            AppLog.Warning("app.domain.unhandled", new InvalidOperationException("An unknown non-Exception object caused a fatal error."));
    }
}
