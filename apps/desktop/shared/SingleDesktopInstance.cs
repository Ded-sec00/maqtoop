using System.Security.Principal;
using System.Threading;
using System.Windows;

namespace Maqtoop.Desktop;

internal static class SingleDesktopInstance
{
    internal static bool TryStart(Application application, string role)
    {
        using var identity = WindowsIdentity.GetCurrent();
        // Local is the Windows logon session. The SID separates accounts in that session.
        var prefix = $@"Local\Maqtoop.Desktop.{identity.User!.Value}.{role}";
        var activate = new EventWaitHandle(false, EventResetMode.AutoReset, prefix + ".Activate");
        var mutex = new Mutex(false, prefix + ".Instance");
        bool owns;
        try { owns = mutex.WaitOne(0); }
        catch (AbandonedMutexException) { owns = true; }
        if (!owns)
        {
            activate.Set();
            activate.Dispose();
            mutex.Dispose();
            return false;
        }

        var wait = ThreadPool.RegisterWaitForSingleObject(activate, (_, _) =>
        {
            if (application.Dispatcher.HasShutdownStarted) return;
            _ = application.Dispatcher.BeginInvoke(() =>
            {
                var window = application.Windows.OfType<Window>().LastOrDefault(candidate => candidate.IsVisible);
                if (window == null) return;
                if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
                window.Activate();
            });
        }, null, Timeout.Infinite, executeOnlyOnce: false);
        application.Exit += (_, _) =>
        {
            wait.Unregister(null);
            activate.Dispose();
            mutex.ReleaseMutex();
            mutex.Dispose();
        };
        return true;
    }
}
