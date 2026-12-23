using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using Maqtoop.Admin;
using Maqtoop.Desktop.Core;
using Maqtoop.LocalHost;
using static Maqtoop.Desktop.Tests.Program;

namespace Maqtoop.Desktop.Tests;

internal static class CompletionTests
{
    internal static async Task Run()
    {
        await Test("operator-errors-hide-internal-details", "state", () =>
        {
            const string privateText = @"C:\private\connection POSTGRES apiKey";
            foreach(var error in new Exception[]{new System.IO.IOException(privateText),new InvalidOperationException(privateText),
                new ApiException(409,"UNRECOGNIZED",privateText),new ApiException(403,"HIDDEN",privateText)})
            {
                var message=OperatorMessage.For(error);
                Check(!message.Contains("private") && !message.Contains("POSTGRES") && !message.Contains("apiKey") && message.Length>10);
            }
            Check(OperatorMessage.For(new ApiException(409,"STOCK_CHANGED",privateText)).Contains("المخزون"));
            return Task.CompletedTask;
        });
        await Test("localhost-error-code-parser", "state", () =>
        {
            Check(LocalHostCoordinator.ParseProcessErrorCode("starting\n{\"code\":\"MIGRATION_FAILED\"}\n") == "MIGRATION_FAILED");
            Check(LocalHostCoordinator.ParseProcessErrorCode("{\"code\":\"PORT_OCCUPIED\"}") == "PORT_OCCUPIED");
            Check(LocalHostCoordinator.ParseProcessErrorCode("not-json\n") == null);
            Check(LocalHostCoordinator.ParseProcessErrorCode("") == null);
        });

        await Test("localhost-autostart-value-matching", "state", () =>
        {
            var exe = Environment.ProcessPath ?? Path.ChangeExtension(typeof(CompletionTests).Assembly.Location, ".exe");
            Check(File.Exists(exe));
            Check(SettingsWindow.IsAutoStartValueMatching($"\"{exe}\" --minimized", exe));
            Check(SettingsWindow.IsAutoStartValueMatching(exe, exe));
            Check(!SettingsWindow.IsAutoStartValueMatching($"\"{exe}.other.exe\"", exe));
            Check(!SettingsWindow.IsAutoStartValueMatching(@"C:\nonexistent\Maqtoop.LocalHost.exe", exe));
            Check(!SettingsWindow.IsAutoStartValueMatching(null, exe));
        });

        await Test("localhost-external-command-routing", "state", () =>
        {
            Check(Maqtoop.LocalHost.App.ResolveExternalCommand(["--open-admin"]) == "open-admin");
            Check(Maqtoop.LocalHost.App.ResolveExternalCommand(["--OPEN-MERCHANT"]) == "open-merchant");
            Check(Maqtoop.LocalHost.App.ResolveExternalCommand([]) == "activate");
            Check(Maqtoop.LocalHost.App.ResolveExternalCommand(["--minimized"]) == "activate");
        });

        await Test("local-demo-disk-space-guard", "state", () =>
        {
            var runtimeType = typeof(Maqtoop.Admin.App).Assembly.GetType("Maqtoop.Desktop.LocalDemoRuntime", throwOnError: true)!;
            var checkMethod = runtimeType.GetMethod("HasSufficientDiskSpace", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;
            var driveRoot = Path.GetPathRoot(AppContext.BaseDirectory) ?? "C:\\";
            var drive = new DriveInfo(driveRoot);
            var expected = !drive.IsReady || drive.AvailableFreeSpace >= 512L * 1024L * 1024L;
            var actual = (bool)checkMethod.Invoke(null, [Path.Combine(driveRoot, "MaqtoopTestProbe")])!;
            Check(actual == expected);
        });

        await Test("session-heartbeat-transient-vs-repeated-failure", "state", async () =>
        {
            var calls = 0;
            using var api = new FakeApi();
            using var guard = new SessionGuard(api, "merchant", TimeSpan.FromHours(1));
            Step = "login";
            var loggedIn = await guard.LoginAsync("merchant", "secret");
            Check(loggedIn && guard.IsActive && !guard.IsSuspended);

            api.Me = _ =>
            {
                calls++;
                if (calls is 1 or 2) return Task.FromException<Identity>(new ApiException(null, "CONNECTION_FAILED", "offline"));
                if (calls == 3) return Task.FromResult(new Identity("merchant", "merchant", "merchant"));
                return Task.FromException<Identity>(new ApiException(null, "TIMEOUT", "timeout"));
            };

            Step = "transient-1-2";
            await guard.HeartbeatOnceAsync();
            Check(guard.IsActive && !guard.IsSuspended);
            await guard.HeartbeatOnceAsync();
            Check(guard.IsActive && !guard.IsSuspended);

            // Successful heartbeat resets the failure streak back to zero.
            Step = "recover-reset";
            await guard.HeartbeatOnceAsync();
            Check(guard.IsActive && !guard.IsSuspended);

            Step = "fail-1-2-after-reset";
            await guard.HeartbeatOnceAsync();
            await guard.HeartbeatOnceAsync();
            Check(guard.IsActive && !guard.IsSuspended);

            // Third consecutive failure suspends the session.
            Step = "fail-3-suspend";
            await guard.HeartbeatOnceAsync();
            Check(guard.IsSuspended && !guard.IsActive && guard.Current != null);

            // Resuming with 401 immediately invalidates and clears the session.
            Step = "resume-401-clears";
            api.Me = _ => Task.FromException<Identity>(new ApiException(401, "INVALID_SESSION", "expired"));
            Check(!await guard.ResumeAsync() && guard.Current == null);
        });

        await Test("desk-preview-commit-stale-snapshot-guard", "state", () =>
        {
            var winType = typeof(Maqtoop.Admin.App).Assembly.GetType("Maqtoop.Desktop.InterfaceWindow", throwOnError: true)!;
            var hashMethod = winType.GetMethod("ComputeDeskFieldsHash", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;
            var canCommitMethod = winType.GetMethod("CanCommitDeskPreview", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;

            var h1 = (string)hashMethod.Invoke(null, [new Dictionary<string, string> { ["b"] = " 10 ", ["a"] = "x", ["empty"] = "  " }])!;
            var h2 = (string)hashMethod.Invoke(null, [new Dictionary<string, string> { ["a"] = "x", ["b"] = "10" }])!;
            var h3 = (string)hashMethod.Invoke(null, [new Dictionary<string, string> { ["a"] = "y", ["b"] = "10" }])!;
            Check(h1 == h2 && h1 != h3);

            var snapType = canCommitMethod.GetParameters()[2].ParameterType;
            object MakeNullableTuple(int rev, string hash) =>
                Activator.CreateInstance(Nullable.GetUnderlyingType(snapType)!, rev, hash)!;

            var saved = MakeNullableTuple(2, h1);
            var previewed = MakeNullableTuple(2, h1);
            Check((bool)canCommitMethod.Invoke(null, [1, 2, saved, previewed, h1])!);
            Check(!(bool)canCommitMethod.Invoke(null, [0, 2, saved, previewed, h1])!);
            Check(!(bool)canCommitMethod.Invoke(null, [1, 2, saved, previewed, h3])!);
            Check(!(bool)canCommitMethod.Invoke(null, [1, 3, saved, previewed, h1])!);
            Check(!(bool)canCommitMethod.Invoke(null, [1, 2, null, previewed, h1])!);
        });

        await Test("merchant-serial-label-short-and-null-safe", "state", () =>
        {
            var winType = typeof(Maqtoop.Merchant.App).Assembly.GetType("Maqtoop.Desktop.InterfaceWindow", throwOnError: true)!;
            var labelMethod = winType.GetMethod("SerialLabel", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;
            Check((string)labelMethod.Invoke(null, [null])! == "—");
            Check((string)labelMethod.Invoke(null, ["   "])! == "—");
            Check((string)labelMethod.Invoke(null, ["A12"])! == "•••• A12");
            Check((string)labelMethod.Invoke(null, ["1234"])! == "•••• 1234");
            Check((string)labelMethod.Invoke(null, ["SN-998877"])! == "•••• 8877");
        });

        await Test("ui-rtl-focus-and-password-direction", "state", () =>
        {
            Step = "desk-theme";
            var dict = new ResourceDictionary { Source = new Uri("/Maqtoop.Admin;component/Workspace/DeskTheme.xaml", UriKind.Relative) };
            var style = (Style)dict["DeskAction"];
            var template = style.Setters.OfType<Setter>().Single(s => s.Property == Control.TemplateProperty).Value as ControlTemplate
                ?? throw new InvalidOperationException("Missing template");
            var focusTrigger = template.Triggers.OfType<Trigger>().Single(t => t.Property == UIElement.IsKeyboardFocusedProperty);
            var borderSetter = focusTrigger.Setters.OfType<Setter>().Single(s => s.Property == Border.BorderBrushProperty);
            Check(string.Equals(borderSetter.Value?.ToString(), "#FFAB142A", StringComparison.OrdinalIgnoreCase));

            Step = "admin-password-direction";
            var endpoint = new Uri("http://127.0.0.1:1");
            using var adminProbe = new AdminInterfaceProbe(endpoint);
            adminProbe.Window.Show();
            adminProbe.Window.UpdateLayout();
            var signInView = FindVisual<FrameworkElement>(adminProbe.Window).FirstOrDefault(e => e.FindName("Password") is PasswordBox)
                ?? throw new InvalidOperationException("Missing SignInView");
            var pw = (PasswordBox)signInView.FindName("Password");
            Check(pw.FlowDirection == FlowDirection.LeftToRight);
            Check(pw.HorizontalContentAlignment == HorizontalAlignment.Right);
        });

        await Test("catalog-api-ops-query-and-conflict-codes", "http", async () =>
        {
            var codes = new[]
            {
                "SELF_LOCKOUT", "FEATURE_LOCKED", "TARGET_NOT_ADMIN", "ACCOUNT_INACTIVE",
                "REVISION_CHANGED", "DUPLICATE_DOCUMENT", "STALE_DOCUMENT", "STALE_DRAFT",
                "INSUFFICIENT_CASH", "MISSING_CONTROL"
            };
            string? capturedQuery = null;
            string? capturedAuth = null;
            var codeIndex = 0;

            await WithLoopbackServer(async (ctx, path) =>
            {
                if (path == "/v1/admin/ops/reports" && ctx.Request.HttpMethod == "GET")
                {
                    capturedQuery = ctx.Request.Url!.Query;
                    capturedAuth = ctx.Request.Headers["Authorization"];
                    return (200, "{\"reportType\":\"trial_balance\",\"totals\":{\"balanced\":true},\"rows\":[]}");
                }
                if (path == "/v1/admin/ops/permissions" && ctx.Request.HttpMethod == "POST")
                {
                    var key = ctx.Request.Headers["Idempotency-Key"] ?? "";
                    Check(Regex.IsMatch(key, "^[A-Za-z0-9:._-]{1,200}$"));
                    var code = codes[codeIndex++];
                    return (409, JsonSerializerExtensions.Conflict(code));
                }
                return (404, "{\"code\":\"NOT_FOUND\"}");
            }, async baseUri =>
            {
                using var api = new CatalogApi(baseUri, useProxy: false);
                var rep = await api.GetJsonAsync("tok-123", ["v1", "admin", "ops", "reports"], new Dictionary<string, string?>
                {
                    ["reportType"] = "account_statement",
                    ["account"] = "cash_yer",
                    ["currency"] = "YER",
                    ["from"] = "2026-01-01",
                    ["to"] = null
                });
                Check(rep["reportType"]?.GetValue<string>() == "trial_balance");
                Check(capturedAuth == "Bearer tok-123");
                Check(capturedQuery is not null &&
                      capturedQuery.Contains("reportType=account_statement", StringComparison.Ordinal) &&
                      capturedQuery.Contains("account=cash_yer", StringComparison.Ordinal) &&
                      capturedQuery.Contains("currency=YER", StringComparison.Ordinal) &&
                      capturedQuery.Contains("from=2026-01-01", StringComparison.Ordinal) &&
                      !capturedQuery.Contains("to=", StringComparison.Ordinal));

                foreach (var expected in codes)
                {
                    var threw = false;
                    try
                    {
                        var intent = WriteIntent.New("POST", ["v1", "admin", "ops", "permissions"], new JsonObject { ["action"] = "grant" });
                        await api.SendJsonAsync("tok-123", intent);
                    }
                    catch (ApiException ex)
                    {
                        threw = true;
                        Check(ex.Status == 409 && ex.Code == expected);
                    }
                    Check(threw);
                }
            });
        });

        await Test("admin-ops-live-endpoints-roundtrip", "http", async () =>
        {
            var seen = new List<string>();
            await WithLoopbackServer(async (ctx, path) =>
            {
                seen.Add($"{ctx.Request.HttpMethod} {path}");
                if (ctx.Request.HttpMethod == "POST")
                {
                    Check(ctx.Request.ContentType?.StartsWith("application/json", StringComparison.OrdinalIgnoreCase) == true);
                    Check(Regex.IsMatch(ctx.Request.Headers["Idempotency-Key"] ?? "", "^[A-Za-z0-9:._-]{1,200}$"));
                    using var reader = new StreamReader(ctx.Request.InputStream, Encoding.UTF8);
                    _ = await reader.ReadToEndAsync();
                }
                return path switch
                {
                    "/v1/admin/ops/preferences" when ctx.Request.HttpMethod == "GET" => (200, "{\"fontSize\":16,\"pageSize\":25,\"revision\":2,\"updatedAt\":\"2026-12-19T10:00:00Z\"}"),
                    "/v1/admin/ops/preferences" when ctx.Request.HttpMethod == "POST" => (200, "{\"fontSize\":18,\"pageSize\":20,\"revision\":3,\"updatedAt\":\"2026-12-19T10:01:00Z\"}"),
                    "/v1/admin/ops/sku-mappings" => (200, "{\"items\":[],\"skus\":[],\"branches\":[]}"),
                    "/v1/admin/ops/tickets" => (200, "{\"externalMessagingEnabled\":false,\"lockedReason\":\"locked\",\"items\":[],\"warrantyClaims\":[],\"agents\":[]}"),
                    "/v1/admin/ops/withdrawals" => (200, "{\"externalPayoutEnabled\":false,\"lockedReason\":\"locked\",\"items\":[]}"),
                    "/v1/admin/ops/restore-drills" => (200, "{\"liveRestoreDisabled\":true,\"lockedReason\":\"locked\",\"drills\":[],\"backupHealth\":{\"configured\":false,\"healthy\":null,\"alerts\":[]}}"),
                    "/v1/admin/ops/screens/A64" => (200, "{\"screen\":\"A64\",\"mode\":\"partial_acceptance\",\"executable\":false,\"branches\":[],\"verifiedDistances\":[]}"),
                    _ => (404, "{\"code\":\"NOT_FOUND\"}")
                };
            }, async baseUri =>
            {
                using var api = new CatalogApi(baseUri, useProxy: false);
                var prefs = await api.GetJsonAsync("tok", ["v1", "admin", "ops", "preferences"]);
                Check(prefs["fontSize"]!.GetValue<int>() == 16 && prefs["pageSize"]!.GetValue<int>() == 25);

                var saved = await api.SendJsonAsync("tok", WriteIntent.New("POST", ["v1", "admin", "ops", "preferences"],
                    new JsonObject { ["fontSize"] = 18, ["pageSize"] = 20, ["expectedRevision"] = 2 }));
                Check(saved["revision"]!.GetValue<int>() == 3);

                var maps = await api.GetJsonAsync("tok", ["v1", "admin", "ops", "sku-mappings"], new() { ["merchantId"] = "1" });
                Check(maps["items"] is JsonArray);

                var tickets = await api.GetJsonAsync("tok", ["v1", "admin", "ops", "tickets"], new() { ["status"] = "open" });
                Check(tickets["externalMessagingEnabled"]!.GetValue<bool>() == false);

                var withdrawals = await api.GetJsonAsync("tok", ["v1", "admin", "ops", "withdrawals"], new() { ["status"] = "pending" });
                Check(withdrawals["externalPayoutEnabled"]!.GetValue<bool>() == false);

                var drills = await api.GetJsonAsync("tok", ["v1", "admin", "ops", "restore-drills"]);
                Check(drills["liveRestoreDisabled"]!.GetValue<bool>() == true);

                var a64 = await api.GetJsonAsync("tok", ["v1", "admin", "ops", "screens", "A64"]);
                Check(a64["mode"]!.GetValue<string>() == "partial_acceptance");
            });
            Check(seen.Count == 7);
        });
    }

    static IEnumerable<T> FindVisual<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in FindVisual<T>(child)) yield return nested;
        }
    }

    static async Task WithLoopbackServer(Func<HttpListenerContext, string, Task<(int Status, string Body)>> handler, Func<Uri, Task> body)
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();

        var prefix = $"http://127.0.0.1:{port.ToString(CultureInfo.InvariantCulture)}/";
        using var server = new HttpListener();
        server.Prefixes.Add(prefix);
        server.Start();

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var loop = Task.Run(async () =>
        {
            while (!cts.IsCancellationRequested && server.IsListening)
            {
                HttpListenerContext ctx;
                try { ctx = await server.GetContextAsync(); }
                catch (HttpListenerException) { break; }
                catch (ObjectDisposedException) { break; }

                var (status, payload) = await handler(ctx, ctx.Request.Url!.AbsolutePath);
                var bytes = Encoding.UTF8.GetBytes(payload);
                ctx.Response.StatusCode = status;
                ctx.Response.ContentType = "application/json; charset=utf-8";
                ctx.Response.ContentLength64 = bytes.Length;
                await ctx.Response.OutputStream.WriteAsync(bytes);
                ctx.Response.OutputStream.Close();
            }
        });

        try { await body(new Uri(prefix)); }
        finally
        {
            cts.Cancel();
            server.Stop();
            try { await loop; } catch (OperationCanceledException) { }
        }
    }

    static class JsonSerializerExtensions
    {
        internal static string Conflict(string code) => $"{{\"code\":\"{code}\",\"message\":\"locked\"}}";
    }
}
