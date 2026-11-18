using System.Diagnostics;
using System.Security.Cryptography;

namespace NcerLauncher.Services;

internal sealed class TaskbarEntryService : IDisposable
{
    private Process? host;
    private int generation;
    private readonly SemaphoreSlim lifecycle = new(1, 1);
    public string Status { get; private set; } = "未启用";
    public event Action? Changed;
    public event Action? DisabledByButton;
    private readonly Action<Action> dispatch;
    public TaskbarEntryService(Action<Action> dispatch) => this.dispatch = dispatch;
    private void SetStatus(string status) { Status = status; Changed?.Invoke(); }

    public async Task SetEnabledAsync(bool enabled)
    {
        int current = ++generation;
        await lifecycle.WaitAsync();
        try
        {
            if (current == generation) await ApplyEnabledAsync(enabled, current);
        }
        finally { lifecycle.Release(); }
    }
    private async Task ApplyEnabledAsync(bool enabled, int current)
    {
        await StopAsync();
        if (current != generation) return;
        if (!enabled) { SetStatus("未启用"); return; }
        try
        {
            string directory = Path.Combine(AppContext.BaseDirectory, "TaskbarEntry");
            string executable = Path.Combine(directory, "NcerTaskbarHost.exe");
            string source = Path.Combine(directory, "NcerTaskbarEntry.dll");
            if (!File.Exists(executable) || !File.Exists(source)) { SetStatus("不可用：缺少任务栏扩展组件"); return; }
            // Explorer retains an inert DLL until exit. Copy by hash so upgrades never
            // overwrite a mapped DLL or lock the installation directory during uninstall.
            string hash = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(source)));
            if (current != generation) return;
            string cache = Path.Combine(Core.StateStore.DataDirectory, "taskbar-modules", hash);
            Directory.CreateDirectory(cache);
            string dll = Path.Combine(cache, "NcerTaskbarEntry.dll");
            if (!File.Exists(dll)) File.Copy(source, dll);
            else if (Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(dll))) != hash) throw new IOException("任务栏组件校验失败");
            if (current != generation) return;
            var info = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (string argument in new[] { Environment.ProcessId.ToString(), ActivationServer.PipeName, dll, new Uri(Path.Combine(AppContext.BaseDirectory, "Assets", "Square44x44Logo.targetsize-24_altform-unplated.png")).AbsoluteUri, Environment.ProcessPath! }) info.ArgumentList.Add(argument);
            if (MainWindow.InteractionDataDirectory is { } validation && Environment.GetCommandLineArgs().Contains("--validate-taskbar")) info.ArgumentList.Add(validation);
            var process = new Process { StartInfo = info, EnableRaisingEvents = true };
            process.OutputDataReceived += (_, e) =>
            {
                if (e.Data is not { } line) return;
                dispatch(() =>
                {
                    if (current != generation) return;
                    if (line == "STATE Disabled") { DisabledByButton?.Invoke(); return; }
                    string? status = line switch
                    {
                        "STATE Starting" => "正在连接任务栏…", "STATE Enabled" => "已启用（实验性）",
                        "STATE Incompatible" => "不兼容：仅支持已验证版本的原生底部任务栏",
                        "STATE Fault" => "故障：任务栏入口已停用，可关闭后重试", _ => null
                    };
                    if ((line == "STATE Starting" || line == "STATE Enabled") && process.HasExited) status = "故障：任务栏扩展已退出";
                    if (status is not null) SetStatus(status);
                    if (line.StartsWith("DIAGNOSTIC ")) Log(line);
                });
            };
            process.ErrorDataReceived += (_, e) => { if (e.Data is { } line) Log(line); };
            process.Exited += (_, _) => dispatch(() =>
            {
                if (current == generation && (Status.StartsWith("已启用") || Status.StartsWith("正在"))) SetStatus("故障：任务栏扩展已退出");
            });
            host = process;
            SetStatus("正在连接任务栏…");
            if (!process.Start()) throw new IOException("无法启动任务栏管理进程");
            process.BeginOutputReadLine(); process.BeginErrorReadLine();
        }
        catch (Exception ex) { if (current == generation) SetStatus("故障：" + ex.Message); Log(ex.ToString()); }
    }
    private static void Log(string text)
    {
        try { Directory.CreateDirectory(Core.StateStore.DataDirectory); File.AppendAllText(Path.Combine(Core.StateStore.DataDirectory, "taskbar-diagnostics.log"), $"{DateTimeOffset.Now:O} {text}\n"); } catch { }
    }
    private static void SignalStop(Process process)
    {
        try { using var stop = EventWaitHandle.OpenExisting($"Local\\NcerLauncher.Taskbar.1.{process.Id}.stop"); stop.Set(); } catch (WaitHandleCannotBeOpenedException) { }
    }
    private async Task StopAsync()
    {
        var previous = host; host = null;
        if (previous is null) return;
        try
        {
            if (!previous.HasExited)
            {
                // The host may still be creating its stop event immediately after Start.
                for (int i = 0; i < 20 && !previous.HasExited; ++i) { SignalStop(previous); await Task.Delay(50); }
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
                try { await previous.WaitForExitAsync(timeout.Token); }
                catch (OperationCanceledException) { previous.Kill(); await previous.WaitForExitAsync(); }
            }
        }
        catch (InvalidOperationException) { }
        finally { previous.Dispose(); }
    }
    public void Dispose()
    {
        ++generation;
        if (host is { } process) { try { SignalStop(process); } catch (InvalidOperationException) { } }
        // Parent-process monitoring is a second cleanup path when the launcher exits.
    }
    internal void TerminateHostForValidation()
    {
        if (MainWindow.InteractionDataDirectory is null || !Environment.GetCommandLineArgs().Contains("--validate-taskbar")) throw new InvalidOperationException("Validation requires an isolated profile.");
        if (host is { HasExited: false } process) process.Kill();
    }
}
