using System.IO;
using System.Security.Principal;
using System.Windows;
using System.Windows.Media;
using WpfApp = System.Windows.Application;
using WpfFontFamily = System.Windows.Media.FontFamily;

namespace Maqtoop.LocalHost;

public partial class App : WpfApp
{
    Mutex? instanceMutex;
    EventWaitHandle? activateEvent;
    RegisteredWaitHandle? activateWait;
    TrayController? tray;
    MainWindow? mainWindow;
    bool exiting;

    internal static WpfFontFamily ReferenceFont { get; private set; } = new("Segoe UI");

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (!TryAcquireSingleInstance())
        {
            Shutdown(0);
            return;
        }

        ReferenceFont = LoadReferenceFont();

        var coordinator = new LocalHostCoordinator();
        mainWindow = new MainWindow(coordinator, RequestExit);
        MainWindow = mainWindow;

        tray = new TrayController(
            onShow: () => mainWindow.RestoreFromTray(),
            onOpenAdmin: () => _ = mainWindow.LaunchRoleAsync("admin"),
            onOpenMerchant: () => _ = mainWindow.LaunchRoleAsync("merchant"),
            onCheckStatus: () => _ = mainWindow.RefreshNowAsync(),
            onSafeStop: () => _ = mainWindow.SafeStopFromTrayAsync(),
            onExit: RequestExit);

        mainWindow.AttachTray(tray);

        var startMinimized = e.Args.Any(a => string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase));
        if (!startMinimized)
        {
            mainWindow.Show();
        }
        else
        {
            _ = mainWindow.InitializeHeadlessAsync();
        }

        if (e.Args.Any(a => string.Equals(a, "--open-admin", StringComparison.OrdinalIgnoreCase)))
        {
            _ = mainWindow.LaunchRoleAsync("admin");
        }
        else if (e.Args.Any(a => string.Equals(a, "--open-merchant", StringComparison.OrdinalIgnoreCase)))
        {
            _ = mainWindow.LaunchRoleAsync("merchant");
        }
    }

    bool TryAcquireSingleInstance()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var sid = identity.User?.Value ?? "current";
        var prefix = $@"Local\Maqtoop.LocalHost.{sid}";
        activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, prefix + ".Activate");
        instanceMutex = new Mutex(false, prefix + ".Instance");
        bool owns;
        try { owns = instanceMutex.WaitOne(0); }
        catch (AbandonedMutexException) { owns = true; }

        if (!owns)
        {
            activateEvent.Set();
            activateEvent.Dispose();
            activateEvent = null;
            instanceMutex.Dispose();
            instanceMutex = null;
            return false;
        }

        activateWait = ThreadPool.RegisterWaitForSingleObject(activateEvent, (_, _) =>
        {
            if (Dispatcher.HasShutdownStarted) return;
            _ = Dispatcher.BeginInvoke(() => mainWindow?.RestoreFromTray());
        }, null, Timeout.Infinite, executeOnlyOnce: false);

        return true;
    }

    static WpfFontFamily LoadReferenceFont()
    {
        var fontDir = Path.Combine(AppContext.BaseDirectory, "assets", "fonts");
        if (Directory.Exists(fontDir))
        {
            var fontUri = new Uri(fontDir + Path.DirectorySeparatorChar);
            var families = Fonts.GetFontFamilies(fontUri).ToList();
            if (families.Any(f => f.FamilyNames.Values.Contains("Noto Sans Arabic")))
            {
                return new WpfFontFamily(fontUri, "./#Noto Sans Arabic, ./#Noto Sans");
            }
        }
        return new WpfFontFamily("Segoe UI");
    }

    void RequestExit()
    {
        if (exiting) return;
        exiting = true;
        mainWindow?.AllowClose();
        mainWindow?.Close();
        tray?.Dispose();
        tray = null;
        Shutdown(0);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        tray?.Dispose();
        activateWait?.Unregister(null);
        activateEvent?.Dispose();
        if (instanceMutex != null)
        {
            try { instanceMutex.ReleaseMutex(); } catch (ApplicationException) { }
            instanceMutex.Dispose();
        }
        base.OnExit(e);
    }
}
