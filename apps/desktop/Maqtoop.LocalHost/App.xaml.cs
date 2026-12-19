using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text;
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
    CancellationTokenSource? pipeCts;
    TrayController? tray;
    MainWindow? mainWindow;
    bool exiting;

    internal static WpfFontFamily ReferenceFont { get; private set; } = new("Segoe UI");

    internal static string ResolveExternalCommand(string[] args) =>
        args.Any(a => string.Equals(a, "--open-admin", StringComparison.OrdinalIgnoreCase)) ? "open-admin"
        : args.Any(a => string.Equals(a, "--open-merchant", StringComparison.OrdinalIgnoreCase)) ? "open-merchant"
        : "activate";

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var externalCommand = ResolveExternalCommand(e.Args);
        if (!TryAcquireSingleInstance(externalCommand))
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

        if (externalCommand is "open-admin" or "open-merchant")
        {
            _ = mainWindow.HandleExternalCommandAsync(externalCommand);
        }
    }

    bool TryAcquireSingleInstance(string externalCommand)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var sid = identity.User?.Value ?? "current";
        var prefix = $@"Local\Maqtoop.LocalHost.{sid}";
        var pipeName = $"Maqtoop.LocalHost.{sid}.Pipe";
        activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, prefix + ".Activate");
        instanceMutex = new Mutex(false, prefix + ".Instance");
        bool owns;
        try { owns = instanceMutex.WaitOne(0); }
        catch (AbandonedMutexException) { owns = true; }

        if (!owns)
        {
            if (!TryForwardViaPipe(pipeName, externalCommand))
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

        pipeCts = new CancellationTokenSource();
        _ = Task.Run(() => ListenForCommandsAsync(pipeName, pipeCts.Token));

        return true;
    }

    static bool TryForwardViaPipe(string pipeName, string command)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            client.Connect(1200);
            var payload = Encoding.UTF8.GetBytes(command + "\n");
            client.Write(payload, 0, payload.Length);
            client.Flush();
            return true;
        }
        catch
        {
            return false;
        }
    }

    async Task ListenForCommandsAsync(string pipeName, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                using var server = new NamedPipeServerStream(
                    pipeName,
                    PipeDirection.In,
                    1,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await server.WaitForConnectionAsync(token);
                using var reader = new StreamReader(server, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
                var line = (await reader.ReadLineAsync(token))?.Trim();
                if (!string.IsNullOrEmpty(line) && !Dispatcher.HasShutdownStarted)
                {
                    _ = Dispatcher.BeginInvoke(() =>
                    {
                        if (mainWindow != null) _ = mainWindow.HandleExternalCommandAsync(line);
                    });
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                try { await Task.Delay(250, token); }
                catch (OperationCanceledException) { break; }
            }
        }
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
        pipeCts?.Cancel();
        mainWindow?.AllowClose();
        mainWindow?.Close();
        tray?.Dispose();
        tray = null;
        Shutdown(0);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        pipeCts?.Cancel();
        pipeCts?.Dispose();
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
