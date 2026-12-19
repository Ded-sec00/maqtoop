using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace Maqtoop.LocalHost;

internal sealed class LocalHostCoordinator
{
    internal const string LocalFlag = "--local-demo";
    internal const string ScopeLabel = "هذا الجهاز فقط";
    const long MinimumFreeBytes = 512L * 1024 * 1024; // 512 MB

    static readonly bool IsX86 = RuntimeInformation.ProcessArchitecture == Architecture.X86;
    internal int ApiPort { get; } = IsX86 ? 43653 : 43651;
    internal int ControlPort { get; } = IsX86 ? 43654 : 43652;
    internal string AppVersion { get; }

    readonly string adminDir;
    readonly string merchantDir;
    readonly string runtimeDir;
    readonly string nodePath;
    readonly string scriptPath;
    readonly string dataHome;
    readonly SemaphoreSlim lifecycleGate = new(1, 1);
    readonly HttpClient httpClient;

    DateTimeOffset? lastCheckedAt;
    string? lastErrorRedacted;
    volatile bool startingInProgress;

    internal LocalHostCoordinator(string? baseDirectory = null)
    {
        var baseDir = Path.GetFullPath(baseDirectory ?? AppContext.BaseDirectory);
        var suiteRoot = Path.GetFullPath(Path.Combine(baseDir, ".."));
        adminDir = Path.Combine(suiteRoot, "Admin");
        merchantDir = Path.Combine(suiteRoot, "Merchant");
        runtimeDir = Path.Combine(adminDir, "runtime");
        nodePath = Path.Combine(runtimeDir, "node.exe");
        scriptPath = Path.Combine(runtimeDir, "backend", "local-demo.mjs");

        var envHome = Environment.GetEnvironmentVariable("MAQTOOP_LOCAL_DEMO_HOME");
        if (!string.IsNullOrWhiteSpace(envHome))
        {
            dataHome = Path.GetFullPath(envHome);
        }
        else
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            dataHome = Path.Combine(localAppData, "Maqtoop", IsX86 ? "Demo-x86" : "Demo");
        }

        var ver = Assembly.GetExecutingAssembly().GetName().Version;
        AppVersion = ver != null ? $"{ver.Major}.{ver.Minor}.{Math.Max(0, ver.Build)}" : "0.1.0";

        var handler = new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false };
        httpClient = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(3) };
    }

    internal bool RuntimeExists => File.Exists(nodePath) && File.Exists(scriptPath);
    internal string AdminExecutable => Path.Combine(adminDir, "Maqtoop.Admin.exe");
    internal string MerchantExecutable => Path.Combine(merchantDir, "Maqtoop.Merchant.exe");

    internal async Task<HostSnapshot> ProbeAsync(CancellationToken cancellationToken = default)
    {
        var adminOpen = IsAppWindowOpen(AdminExecutable, "Maqtoop.Admin");
        var merchantOpen = IsAppWindowOpen(MerchantExecutable, "Maqtoop.Merchant");
        var (diskFree, diskLow) = CheckDiskSpace();

        if (!RuntimeExists)
        {
            lastCheckedAt = DateTimeOffset.Now;
            lastErrorRedacted = "RUNTIME_FILES_MISSING";
            return BuildSnapshot(
                HostState.MissingRuntime,
                "ملفات التشغيل غير موجودة",
                "تعذر العثور على محرك التشغيل المحلي داخل مجلد التثبيت. أعد تشغيل المثبّت الموحد.",
                ProbeStatus.Unknown,
                ProbeStatus.Unknown,
                null,
                adminOpen,
                merchantOpen,
                diskFree,
                diskLow);
        }

        var apiPortOpen = await IsLoopbackPortListeningAsync(ApiPort, cancellationToken);
        var controlPortOpen = await IsLoopbackPortListeningAsync(ControlPort, cancellationToken);

        var (exitCode, statusReply) = await InvokeEngineAsync("status", TimeSpan.FromSeconds(7), cancellationToken);
        var now = DateTimeOffset.Now;
        lastCheckedAt = now;

        bool? needsAdmin = null;
        string? errorCode = null;
        if (statusReply is { ValueKind: JsonValueKind.Object } obj)
        {
            if (obj.TryGetProperty("needsAdmin", out var na) && na.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                needsAdmin = na.GetBoolean();
            }
            if (obj.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.String)
            {
                errorCode = SanitizeErrorCode(c.GetString());
            }
        }

        if (exitCode == 0 && needsAdmin.HasValue)
        {
            var apiReady = await ProbeApiReadyAsync(cancellationToken);
            if (!apiReady)
            {
                lastErrorRedacted = "API_NOT_READY";
                return BuildSnapshot(
                    HostState.Error,
                    "تعذر التحقق من خدمة مقطوب",
                    "قاعدة البيانات استجابت، لكن نقطة الجاهزية /readyz لم تؤكد الجاهزية بعد.",
                    ProbeStatus.Unavailable,
                    ProbeStatus.Healthy,
                    needsAdmin,
                    adminOpen,
                    merchantOpen,
                    diskFree,
                    diskLow);
            }

            if (diskLow)
            {
                lastErrorRedacted = "DISK_SPACE_LOW";
                return BuildSnapshot(
                    HostState.DiskSpaceLow,
                    "المساحة المتاحة منخفضة",
                    "الخادم يعمل حاليًا، لكن مساحة التخزين المتاحة أقل من 512 ميجابايت. وفّر مساحة قبل متابعة العمل.",
                    ProbeStatus.Healthy,
                    ProbeStatus.Healthy,
                    needsAdmin,
                    adminOpen,
                    merchantOpen,
                    diskFree,
                    diskLow);
            }

            lastErrorRedacted = null;
            if (needsAdmin.Value)
            {
                return BuildSnapshot(
                    HostState.NeedsAdmin,
                    "بانتظار إنشاء المدير الأول",
                    "الخادم وقاعدة البيانات جاهزان. افتح الإدارة لإنشاء أول حساب مدير ثم أضف التاجر والفرع وحسابه.",
                    ProbeStatus.Healthy,
                    ProbeStatus.Healthy,
                    true,
                    adminOpen,
                    merchantOpen,
                    diskFree,
                    diskLow);
            }

            return BuildSnapshot(
                HostState.Ready,
                "جاهز للعمل",
                "الخدمة المحلية وقاعدة البيانات تعملان بشكل سليم على هذا الجهاز فقط.",
                ProbeStatus.Healthy,
                ProbeStatus.Healthy,
                false,
                adminOpen,
                merchantOpen,
                diskFree,
                diskLow);
        }

        // Neither port open => cleanly stopped
        if (!apiPortOpen && !controlPortOpen)
        {
            if (diskLow)
            {
                lastErrorRedacted = "DISK_SPACE_LOW";
                return BuildSnapshot(
                    HostState.DiskSpaceLow,
                    "المساحة المتاحة منخفضة",
                    "مساحة القرص المتاحة أقل من 512 ميجابايت. حرّر مساحة قبل تشغيل الخادم المحلي.",
                    ProbeStatus.Unavailable,
                    ProbeStatus.Unavailable,
                    null,
                    adminOpen,
                    merchantOpen,
                    diskFree,
                    diskLow);
            }

            lastErrorRedacted = errorCode;
            return BuildSnapshot(
                HostState.Stopped,
                "الخدمة متوقفة",
                "اضغط «تشغيل الخادم» لبدء خدمة مقطوب وقاعدة البيانات المحلية.",
                ProbeStatus.Unavailable,
                ProbeStatus.Unavailable,
                null,
                adminOpen,
                merchantOpen,
                diskFree,
                diskLow);
        }

        if (startingInProgress && errorCode == "NOT_READY")
        {
            lastErrorRedacted = errorCode;
            return BuildSnapshot(
                HostState.Starting,
                "جارٍ تشغيل قاعدة البيانات…",
                "يتم تجهيز قاعدة البيانات وتشغيل خدمة مقطوب المحلية. قد يستغرق ذلك بضع ثوانٍ.",
                apiPortOpen ? ProbeStatus.Healthy : ProbeStatus.Unavailable,
                ProbeStatus.Unavailable,
                null,
                adminOpen,
                merchantOpen,
                diskFree,
                diskLow);
        }

        // One or both ports are listening, yet authenticated status failed => unknown/occupied port or incompatible instance
        lastErrorRedacted = errorCode ?? "PORT_OCCUPIED";
        return BuildSnapshot(
            HostState.PortOccupied,
            "المنفذ مشغول بعملية أخرى",
            $"المنفذ المحلي ({ApiPort} أو {ControlPort}) قيد الاستخدام ولم يستجب كخادم مقطوب مطابق. لا يتم إرسال أي بيانات إليه.",
            apiPortOpen ? ProbeStatus.Conflict : ProbeStatus.Unavailable,
            controlPortOpen ? ProbeStatus.Conflict : ProbeStatus.Unavailable,
            null,
            adminOpen,
            merchantOpen,
            diskFree,
            diskLow);
    }

    internal async Task<HostSnapshot> StartAndWaitAsync(
        Action<HostSnapshot>? onProgress = null,
        CancellationToken cancellationToken = default)
    {
        if (!await lifecycleGate.WaitAsync(TimeSpan.FromSeconds(2), cancellationToken))
        {
            return await ProbeAsync(cancellationToken);
        }

        try
        {
            var current = await ProbeAsync(cancellationToken);
            if (current.State is HostState.Ready or HostState.NeedsAdmin or HostState.MissingRuntime or HostState.PortOccupied)
            {
                return current;
            }

            if (current.DiskLowWarning)
            {
                return current;
            }

            if (current.State == HostState.Error && current.LastErrorRedacted == "API_NOT_READY")
            {
                await InvokeEngineAsync("stop", TimeSpan.FromSeconds(20), cancellationToken);
                current = await ProbeAsync(cancellationToken);
                if (current.State is HostState.Ready or HostState.NeedsAdmin or HostState.MissingRuntime or HostState.PortOccupied or HostState.DiskSpaceLow)
                    return current;
            }

            startingInProgress = true;
            onProgress?.Invoke(current with
            {
                State = HostState.Starting,
                StatusHeadline = "جارٍ تشغيل قاعدة البيانات…",
                StatusDetail = "يتم التحقق من قاعدة البيانات وتشغيل خدمة مقطوب المحلية. قد يستغرق ذلك بضع ثوانٍ.",
                CanStart = false,
                CanRetry = false,
                CanStop = false,
                CanOpenAdmin = false,
                CanOpenMerchant = false,
                MerchantBlockedReason = "انتظر حتى يكتمل تشغيل الخادم."
            });

            var startInfo = BuildCommand("start");
            startInfo.RedirectStandardOutput = true;
            startInfo.RedirectStandardError = true;
            using var startProcess = Process.Start(startInfo);
            if (startProcess == null)
            {
                lastErrorRedacted = "PROCESS_START_FAILED";
                return BuildErrorSnapshot("تعذر بدء عملية الخادم المحلي.", "STARTUP_FAILED", current);
            }
            var stdoutTask = startProcess.StandardOutput.ReadToEndAsync(CancellationToken.None);
            var stderrTask = startProcess.StandardError.ReadToEndAsync(CancellationToken.None);

            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(TimeSpan.FromMinutes(2));

            try
            {
                var attempt = 0;
                while (true)
                {
                    await Task.Delay(TimeSpan.FromSeconds(1), deadline.Token);
                    attempt++;

                    // Check if start process exited unexpectedly before becoming ready
                    if (startProcess.HasExited && startProcess.ExitCode != 0)
                    {
                        startingInProgress = false;
                        var processCode = await ReadStartFailureCodeAsync(stdoutTask);
                        lastCheckedAt = DateTimeOffset.Now;
                        var latest = await ProbeAsync(cancellationToken);
                        if (latest.State is HostState.Ready or HostState.NeedsAdmin or HostState.DiskSpaceLow)
                            return latest;
                        if (processCode == "MIGRATION_FAILED")
                        {
                            lastErrorRedacted = "MIGRATION_FAILED";
                            return BuildSnapshot(
                                HostState.MigrationFailed,
                                "فشل ترحيل قاعدة البيانات المحلية",
                                "تعذر تحديث بنية قاعدة البيانات المحلية. لا تُحذف بياناتك تلقائيًا؛ راجع نسخة التشغيل قبل المتابعة.",
                                ProbeStatus.Unavailable,
                                ProbeStatus.Unavailable,
                                null,
                                latest.AdminWindowOpen,
                                latest.MerchantWindowOpen,
                                latest.DiskFreeBytes,
                                latest.DiskLowWarning);
                        }
                        if (latest.State == HostState.PortOccupied)
                            return latest;

                        lastErrorRedacted = processCode ?? "STARTUP_FAILED";
                        return BuildSnapshot(
                            HostState.Error,
                            "تعذر تشغيل الخادم المحلي",
                            "توقفت عملية بدء الخدمة قبل اكتمال الجاهزية. تحقق من تفاصيل الاتصال وأعد المحاولة.",
                            ProbeStatus.Unavailable,
                            ProbeStatus.Unavailable,
                            null,
                            latest.AdminWindowOpen,
                            latest.MerchantWindowOpen,
                            latest.DiskFreeBytes,
                            latest.DiskLowWarning);
                    }

                    var probe = await ProbeAsync(deadline.Token);
                    if (probe.State is HostState.Ready or HostState.NeedsAdmin or HostState.DiskSpaceLow)
                    {
                        return probe;
                    }

                    if (attempt >= 3 && probe.State == HostState.PortOccupied && startProcess.HasExited)
                    {
                        return probe;
                    }
                }
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                lastCheckedAt = DateTimeOffset.Now;
                lastErrorRedacted = "STARTUP_TIMEOUT";
                return BuildErrorSnapshot(
                    "انتهت مهلة انتظار تشغيل قاعدة البيانات والخدمة المحلية. أعد المحاولة أو افحص تفاصيل الاتصال.",
                    "STARTUP_TIMEOUT",
                    current);
            }
        }
        finally
        {
            startingInProgress = false;
            lifecycleGate.Release();
        }
    }

    internal async Task<HostSnapshot> StopAsync(CancellationToken cancellationToken = default)
    {
        if (!await lifecycleGate.WaitAsync(TimeSpan.FromSeconds(2), cancellationToken))
        {
            return await ProbeAsync(cancellationToken);
        }

        try
        {
            if (!RuntimeExists)
            {
                return await ProbeAsync(cancellationToken);
            }

            var (exitCode, reply) = await InvokeEngineAsync("stop", TimeSpan.FromSeconds(30), cancellationToken);
            lastCheckedAt = DateTimeOffset.Now;
            if (exitCode != 0)
            {
                var code = reply is { ValueKind: JsonValueKind.Object } obj &&
                           obj.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.String
                    ? SanitizeErrorCode(c.GetString())
                    : "STOP_FAILED";
                lastErrorRedacted = code;
                var probed = await ProbeAsync(cancellationToken);
                return probed with
                {
                    State = HostState.Error,
                    StatusHeadline = "تعذر الإيقاف الآمن",
                    StatusDetail = "أغلق نوافذ الإدارة والتاجر وأكمل أي عملية جارية ثم أعد محاولة الإيقاف الآمن.",
                    LastErrorRedacted = code,
                    CanRetry = true
                };
            }

            lastErrorRedacted = null;
            return await ProbeAsync(cancellationToken);
        }
        finally
        {
            lifecycleGate.Release();
        }
    }

    internal async Task<HostSnapshot> RestartAsync(
        Action<HostSnapshot>? onProgress = null,
        CancellationToken cancellationToken = default)
    {
        var current = await ProbeAsync(cancellationToken);
        onProgress?.Invoke(current with
        {
            State = HostState.Stopping,
            StatusHeadline = "جارٍ الإيقاف الآمن…",
            StatusDetail = "يتم إغلاق الخدمة المحلية وقاعدة البيانات بأمان قبل إعادة التشغيل.",
            CanStart = false,
            CanRetry = false,
            CanStop = false,
            CanOpenAdmin = false,
            CanOpenMerchant = false
        });

        var stopped = await StopAsync(cancellationToken);
        if (stopped.State == HostState.Error)
        {
            return stopped;
        }

        return await StartAndWaitAsync(onProgress, cancellationToken);
    }

    internal bool LaunchRole(string role, out string? errorMessage)
    {
        errorMessage = null;
        var exe = role == "admin" ? AdminExecutable : MerchantExecutable;
        var workDir = role == "admin" ? adminDir : merchantDir;
        if (!File.Exists(exe))
        {
            errorMessage = role == "admin"
                ? "تعذر العثور على تطبيق إدارة مقطوب في مجلد التثبيت."
                : "تعذر العثور على تطبيق تاجر مقطوب في مجلد التثبيت.";
            return false;
        }

        try
        {
            var info = new ProcessStartInfo(exe)
            {
                WorkingDirectory = workDir,
                UseShellExecute = false
            };
            info.ArgumentList.Add(LocalFlag);
            Process.Start(info);
            return true;
        }
        catch (Exception)
        {
            errorMessage = "تعذر تشغيل التطبيق. أعد المحاولة.";
            return false;
        }
    }

    internal string BuildDiagnosticReport(HostSnapshot snapshot)
    {
        var sb = new StringBuilder();
        sb.AppendLine("تقرير تشخيصي — مركز اتصال مقطوب");
        sb.AppendLine($"الإصدار: {snapshot.Version}");
        sb.AppendLine($"النطاق: {snapshot.ScopeLabel}");
        sb.AppendLine($"النظام: Windows {Environment.OSVersion.Version} ({RuntimeInformation.ProcessArchitecture})");
        sb.AppendLine($"الحالة العامة: {snapshot.StatusHeadline}");
        sb.AppendLine($"خدمة مقطوب: {FormatProbe(snapshot.ApiStatus)} (منفذ {snapshot.ApiPort})");
        sb.AppendLine($"قاعدة البيانات: {FormatProbe(snapshot.DatabaseStatus)} (تحكم {snapshot.ControlPort})");
        sb.AppendLine($"إنشاء المدير الأول مطلوب: {(snapshot.NeedsAdmin.HasValue ? (snapshot.NeedsAdmin.Value ? "نعم" : "لا") : "غير معروف")}");
        sb.AppendLine($"نافذة الإدارة مفتوحة: {(snapshot.AdminWindowOpen ? "نعم" : "لا")}");
        sb.AppendLine($"نافذة التاجر مفتوحة: {(snapshot.MerchantWindowOpen ? "نعم" : "لا")}");
        sb.AppendLine($"آخر تحقق: {(snapshot.LastCheckedAt.HasValue ? snapshot.LastCheckedAt.Value.ToString("yyyy-MM-dd HH:mm:ss") : "غير معروف")}");
        sb.AppendLine($"المساحة المتاحة: {(snapshot.DiskFreeBytes.HasValue ? $"{snapshot.DiskFreeBytes.Value / (1024 * 1024)} MB" : "غير معروف")}");
        sb.AppendLine($"رمز آخر خطأ: {snapshot.LastErrorRedacted ?? "لا يوجد"}");
        sb.AppendLine("ملاحظة: لا يتضمن هذا التقرير كلمات مرور أو مفاتيح أو مسارات شخصية أو رموز جلسات.");
        return sb.ToString();
    }

    static string FormatProbe(ProbeStatus status) => status switch
    {
        ProbeStatus.Healthy => "سليمة",
        ProbeStatus.Unavailable => "غير متاحة",
        ProbeStatus.Conflict => "تعارض/منفذ مشغول",
        _ => "غير معروف"
    };

    HostSnapshot BuildErrorSnapshot(string detail, string errorCode, HostSnapshot previous) =>
        BuildSnapshot(
            HostState.Error,
            "تعذر الاتصال",
            detail,
            ProbeStatus.Unavailable,
            ProbeStatus.Unavailable,
            null,
            previous.AdminWindowOpen,
            previous.MerchantWindowOpen,
            previous.DiskFreeBytes,
            previous.DiskLowWarning) with
        {
            LastErrorRedacted = errorCode
        };

    HostSnapshot BuildSnapshot(
        HostState state,
        string headline,
        string detail,
        ProbeStatus apiStatus,
        ProbeStatus dbStatus,
        bool? needsAdmin,
        bool adminOpen,
        bool merchantOpen,
        long? diskFree,
        bool diskLow)
    {
        var isUp = state is HostState.Ready or HostState.NeedsAdmin or HostState.DiskSpaceLow &&
                   apiStatus == ProbeStatus.Healthy && dbStatus == ProbeStatus.Healthy;
        var canOpenAdmin = isUp;
        var canOpenMerchant = isUp && needsAdmin == false;
        string? merchantBlocked = null;
        if (!isUp) merchantBlocked = "شغّل الخادم أولًا لفتح التاجر.";
        else if (needsAdmin == true) merchantBlocked = "أكمل إنشاء المدير الأول من الإدارة أولًا.";

        var canStart = state is HostState.Stopped && !diskLow;
        var canRetry = state is HostState.Error or HostState.PortOccupied or HostState.MigrationFailed or HostState.DiskSpaceLow or HostState.Unknown;
        var canStop = isUp;

        return new HostSnapshot(
            State: state,
            StatusHeadline: headline,
            StatusDetail: detail,
            ApiStatus: apiStatus,
            DatabaseStatus: dbStatus,
            NeedsAdmin: needsAdmin,
            LastCheckedAt: lastCheckedAt,
            AdminWindowOpen: adminOpen,
            MerchantWindowOpen: merchantOpen,
            LastErrorRedacted: lastErrorRedacted,
            CanStart: canStart,
            CanRetry: canRetry,
            CanStop: canStop,
            CanOpenAdmin: canOpenAdmin,
            CanOpenMerchant: canOpenMerchant,
            MerchantBlockedReason: merchantBlocked,
            Version: AppVersion,
            ApiPort: ApiPort,
            ControlPort: ControlPort,
            ScopeLabel: ScopeLabel,
            DiskFreeBytes: diskFree,
            DiskLowWarning: diskLow);
    }

    ProcessStartInfo BuildCommand(string action)
    {
        var info = new ProcessStartInfo(nodePath)
        {
            WorkingDirectory = runtimeDir,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        info.Environment.Remove("NODE_OPTIONS");
        info.Environment.Remove("NODE_PATH");
        info.ArgumentList.Add(scriptPath);
        info.ArgumentList.Add(action);
        return info;
    }

    async Task<(int ExitCode, JsonElement? Reply)> InvokeEngineAsync(
        string action,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);

        var info = BuildCommand(action);
        info.RedirectStandardOutput = true;

        using var process = Process.Start(info);
        if (process == null) return (-1, null);

        try
        {
            var outputTask = process.StandardOutput.ReadToEndAsync(deadline.Token);
            await process.WaitForExitAsync(deadline.Token);
            var text = await outputTask;
            try
            {
                using var doc = JsonDocument.Parse(text);
                return (process.ExitCode, doc.RootElement.Clone());
            }
            catch (JsonException)
            {
                return (process.ExitCode, null);
            }
        }
        catch (IOException) { return (-1, null); }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { return (-1, null); }
        finally
        {
            if (!process.HasExited)
            {
                try { process.Kill(); } catch (InvalidOperationException) { }
            }
        }
    }

    async Task<bool> ProbeApiReadyAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var response = await httpClient.GetAsync(
                $"http://127.0.0.1:{ApiPort}/readyz",
                cancellationToken);
            if (!response.IsSuccessStatusCode) return false;
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            using var json = JsonDocument.Parse(body);
            return json.RootElement.ValueKind == JsonValueKind.Object &&
                   json.RootElement.TryGetProperty("ready", out var readyProp) &&
                   readyProp.ValueKind == JsonValueKind.True;
        }
        catch
        {
            return false;
        }
    }

    static async Task<bool> IsLoopbackPortListeningAsync(int port, CancellationToken cancellationToken)
    {
        using var tcp = new TcpClient();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(TimeSpan.FromMilliseconds(350));
        try
        {
            await tcp.ConnectAsync("127.0.0.1", port, cts.Token);
            return tcp.Connected;
        }
        catch
        {
            return false;
        }
    }

    static bool IsAppWindowOpen(string expectedExePath, string processName)
    {
        try
        {
            var normalizedExpected = Path.GetFullPath(expectedExePath);
            foreach (var proc in Process.GetProcessesByName(processName))
            {
                using (proc)
                {
                    try
                    {
                        if (proc.MainWindowHandle == IntPtr.Zero) continue;
                        var path = proc.MainModule?.FileName;
                        if (path != null && string.Equals(Path.GetFullPath(path), normalizedExpected, StringComparison.OrdinalIgnoreCase))
                            return true;
                    }
                    catch
                    {
                        // Ignore inaccessible processes
                    }
                }
            }
        }
        catch
        {
            // Ignore enumeration errors
        }
        return false;
    }

    (long? FreeBytes, bool IsLow) CheckDiskSpace()
    {
        try
        {
            var root = Path.GetPathRoot(dataHome);
            if (string.IsNullOrEmpty(root)) return (null, false);
            var drive = new DriveInfo(root);
            if (!drive.IsReady) return (null, false);
            var free = drive.AvailableFreeSpace;
            return (free, free < MinimumFreeBytes);
        }
        catch
        {
            return (null, false);
        }
    }

    internal static string? ParseProcessErrorCode(string? stdoutText)
    {
        if (string.IsNullOrWhiteSpace(stdoutText)) return null;
        foreach (var line in stdoutText.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).Reverse())
        {
            try
            {
                using var doc = JsonDocument.Parse(line);
                if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                    doc.RootElement.TryGetProperty("code", out var c) &&
                    c.ValueKind == JsonValueKind.String)
                {
                    return SanitizeErrorCode(c.GetString());
                }
            }
            catch (JsonException) { }
        }
        return null;
    }

    static async Task<string?> ReadStartFailureCodeAsync(Task<string> stdoutTask)
    {
        try
        {
            var finished = await Task.WhenAny(stdoutTask, Task.Delay(500));
            return finished == stdoutTask ? ParseProcessErrorCode(await stdoutTask) : null;
        }
        catch
        {
            return null;
        }
    }

    static string SanitizeErrorCode(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "UNKNOWN_ERROR";
        var allowed = new[] { "INVALID_INPUT", "ALREADY_INITIALIZED", "STARTUP_FAILED", "MIGRATION_FAILED", "NOT_READY", "STOP_FAILED", "PORT_OCCUPIED" };
        return allowed.Contains(raw, StringComparer.Ordinal) ? raw : "UNKNOWN_ERROR";
    }
}
