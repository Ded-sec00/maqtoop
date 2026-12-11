using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace Maqtoop.Desktop;

internal sealed class LocalDemoRuntime(string runtimeDirectory)
{
    internal const string StartupFlag = "--local-demo";
    internal static readonly Uri ServiceUri = RuntimeInformation.ProcessArchitecture == Architecture.X86
        ? new("http://127.0.0.1:43653")
        : new("http://127.0.0.1:43651");

    internal static LocalDemoRuntime ForRole(string role)
    {
        var adminDirectory = role == "admin" ? AppContext.BaseDirectory : Path.GetFullPath(
            Path.Combine(AppContext.BaseDirectory, "..", "Admin"));
        return new LocalDemoRuntime(Path.Combine(adminDirectory, "runtime"));
    }

    internal async Task<bool> EnsureRunningAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(NodePath) || !File.Exists(ScriptPath))
            throw new FileNotFoundException();
        if (await ReadStatusAsync(cancellationToken) is bool runningStatus)
            return runningStatus;

        using var started = Process.Start(BuildCommand("start")) ?? throw new InvalidOperationException();
        using var startupDeadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        startupDeadline.CancelAfter(TimeSpan.FromMinutes(2));
        try
        {
            while (true)
            {
                await Task.Delay(TimeSpan.FromSeconds(1), startupDeadline.Token);
                if (await ReadStatusAsync(startupDeadline.Token) is bool status)
                    return status;
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException();
        }
    }

    internal async Task<string?> CreateAdminAsync(string loginName, string password)
    {
        var (exitCode, reply) = await InvokeAsync("bootstrap", JsonSerializer.Serialize(new { loginName, password }),
            TimeSpan.FromSeconds(25), CancellationToken.None);
        var codeField = GetProperty(reply, "code");
        var code = codeField is { ValueKind: JsonValueKind.String } ? codeField.Value.GetString() : null;
        if (exitCode == 0 || code == "ALREADY_INITIALIZED")
            return null;
        if (await ReadStatusAsync(CancellationToken.None) == false)
            return null;
        return code == "INVALID_INPUT"
            ? "تحقق من اسم الحساب وكلمة المرور ثم أعد المحاولة."
            : "تعذر إنشاء الحساب. أدخل كلمة المرور وأعد المحاولة.";
    }

    async Task<bool?> ReadStatusAsync(CancellationToken cancellationToken)
    {
        var (exitCode, reply) = await InvokeAsync("status", null, TimeSpan.FromSeconds(7), cancellationToken);
        var value = GetProperty(reply, "needsAdmin");
        return exitCode == 0 && value is { ValueKind: JsonValueKind.True or JsonValueKind.False }
            ? value.Value.GetBoolean() : null;
    }

    static JsonElement? GetProperty(JsonElement? reply, string name) =>
        reply is { ValueKind: JsonValueKind.Object } && reply.Value.TryGetProperty(name, out var value) ? value : null;

    string NodePath => Path.Combine(runtimeDirectory, "node.exe");
    string ScriptPath => Path.Combine(runtimeDirectory, "backend", "local-demo.mjs");

    ProcessStartInfo BuildCommand(string action)
    {
        var info = new ProcessStartInfo(NodePath)
        {
            WorkingDirectory = runtimeDirectory,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        info.Environment.Remove("NODE_OPTIONS");
        info.Environment.Remove("NODE_PATH");
        info.ArgumentList.Add(ScriptPath);
        info.ArgumentList.Add(action);
        return info;
    }

    async Task<(int ExitCode, JsonElement? Reply)> InvokeAsync(string action, string? input,
        TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);
        var info = BuildCommand(action);
        info.RedirectStandardOutput = true;
        info.RedirectStandardInput = input != null;
        if (info.RedirectStandardInput) info.StandardInputEncoding = new UTF8Encoding(false);
        using var process = Process.Start(info) ?? throw new InvalidOperationException();
        var output = process.StandardOutput.ReadToEndAsync(deadline.Token);
        try
        {
            if (input != null)
            {
                await process.StandardInput.WriteAsync(input.AsMemory(), deadline.Token);
                process.StandardInput.Close();
            }
            await process.WaitForExitAsync(deadline.Token);
            try
            {
                using var json = JsonDocument.Parse(await output);
                return (process.ExitCode, json.RootElement.Clone());
            }
            catch (JsonException) { return (process.ExitCode, null); }
        }
        catch (IOException) { return (-1, null); }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { return (-1, null); }
        finally
        {
            if (!process.HasExited)
            {
                try { process.Kill(); }
                catch (InvalidOperationException) { }
            }
        }
    }
}
