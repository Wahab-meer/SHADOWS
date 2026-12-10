using System.Windows;
using System.Windows.Threading;

namespace SHADOW.Desktop;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
        DispatcherUnhandledException += OnDispatcherUnhandledException;

        try
        {
            AppLog.Info("app.startup.begin",
                $"Runtime={Environment.Version}; OS={Environment.OSVersion}; " +
                $"Architecture={System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}");

            var mainWindow = new MainWindow();
            MainWindow = mainWindow;
            mainWindow.Show();

            AppLog.Info("app.main_window.shown");
        }
        catch (Exception exception)
        {
            AppLog.Error("app.startup.failed", exception);
            ShowStartupFailure();
            Shutdown(-1);
        }
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        AppLog.Error("app.ui.unhandled_exception", e.Exception);

        // Do not keep running after an unknown UI-thread failure: the UI may be in an
        // inconsistent state. Log the failure, explain where diagnostics are stored,
        // and exit with a non-zero code.
        e.Handled = true;
        ShowStartupFailure();
        Shutdown(-1);
    }

    private static void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception exception)
            AppLog.Error("app.domain.unhandled_exception", exception);
        else
            AppLog.Warning("app.domain.unhandled_exception.non_exception");
    }

    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        AppLog.Error("app.task.unobserved_exception", e.Exception);
        e.SetObserved();
    }

    private static void ShowStartupFailure()
    {
        try
        {
            MessageBox.Show(
                "SHADOW could not continue because an unexpected startup or application error occurred. " +
                "A diagnostic log was saved, when possible, here:\n\n" +
                AppLog.GetLogDirectoryPath() +
                "\n\nPlease share the latest log file when reporting this problem. Do not share API keys or passwords.",
                "SHADOW — Application Error",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        catch
        {
            // A diagnostic dialog must never cause a second startup failure.
        }
    }
}
