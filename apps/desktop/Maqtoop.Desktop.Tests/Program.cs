using System.Text.Json;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;

namespace Maqtoop.Desktop.Tests;

internal static class Program
{
    static readonly List<object> results = [];
    internal static readonly Dictionary<string, bool> Evidence = [];
    static int failures;
    internal static string? Step;
    [STAThread]
    static int Main(string[] args)
    {
        if(args.Length>0 && (args.Length!=1 || args[0] is not ("--sign-in-ui" or "--state-only" or "--native-only" or "--handover-phase1" or "--handover-phase2" or "--local-demo-bootstrap" or "--admin-posting-ui" or "--installed-host-cycle")))return 2;
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source=new Uri("/Maqtoop.Desktop.UI;component/Theme.xaml",UriKind.Relative) });
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        app.Dispatcher.InvokeAsync(async () => {
            try {
                if (args is ["--sign-in-ui"]) await SignInWindowTests.Run();
                else if (args is ["--native-only"]) await LiveTests.RunNative();
                else if (args is ["--handover-phase1"]) await HandoverCycleTests.RunPhase1();
                else if (args is ["--admin-posting-ui"]) await HandoverCycleTests.RunPostingUi();
                else if (args is ["--handover-phase2"]) await HandoverCycleTests.RunPhase2();
                else if (args is ["--installed-host-cycle"]) await HandoverCycleTests.RunHostCycle();
                else if (args is ["--local-demo-bootstrap"]) await HandoverCycleTests.RunLocalDemoBootstrap();
                else {
                    await StateTests.Run();
                    await MerchantWarrantyTests.Run();
                    await AdminWarrantyTests.Run();
                    await CompletionTests.Run();
                    if (args.Length == 0) await LiveTests.Run();
                }
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error.StackTrace);
                await Test("runner-completed", "harness", () => Task.FromException(error));
            }
            const string configuration =
#if DEBUG
                "Debug";
#else
                "Release";
#endif
            Console.WriteLine(JsonSerializer.Serialize(new { schema = 1, completed = true,
                runtime = RuntimeInformation.FrameworkDescription, targetFramework = AppContext.TargetFrameworkName, configuration, tests = results,
                count = results.Count, failed = failures, skipped = 0, evidence = Evidence }));
            app.Shutdown();
        });
        app.Run();
        return failures == 0 && results.Count > 0 ? 0 : 1;
    }
    internal static async Task Test(string id, string category, Func<Task> run)
    {
        Step=null;
        try { await run().WaitAsync(TimeSpan.FromMinutes(2)); results.Add(new { id, category, passed = true }); }
        catch(Exception e) {
            if (Environment.GetEnvironmentVariable("MAQTOOP_HANDOVER_CONFIG") != null)
                Console.Error.WriteLine(e.StackTrace);
            failures++;
            results.Add(new { id, category, passed = false, errorType=e.GetType().Name, step=Step });
        }
    }
    internal static Task Test(string id, string category, Action run) => Test(id, category, () => { run(); return Task.CompletedTask; });
    internal static void Check(bool ok) { if (!ok) throw new InvalidOperationException("Acceptance assertion failed"); }
}
