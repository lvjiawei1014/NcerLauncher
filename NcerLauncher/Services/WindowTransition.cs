using System.Diagnostics;
using Microsoft.UI.Dispatching;

namespace NcerLauncher.Services;

internal enum LauncherVisibility { Hidden, Opening, Visible, Closing }

// UI-thread owned. Interruption samples the running curve before reversing its target.
internal sealed class WindowTransition
{
    private readonly DispatcherQueueTimer timer;
    private readonly Action<double> apply;
    private readonly Stopwatch clock = new();
    private double start, target, duration;
    private TaskCompletionSource completion = new();
    public double Progress { get; private set; }
    public LauncherVisibility State { get; private set; } = LauncherVisibility.Hidden;
    public Task Completion => completion.Task;
    public WindowTransition(DispatcherQueue dispatcher, Action<double> apply)
    {
        this.apply = apply;
        completion.SetResult();
        timer = dispatcher.CreateTimer(); timer.Interval = TimeSpan.FromMilliseconds(16);
        timer.Tick += (_, _) => Sample();
    }
    public Task MoveTo(bool visible, bool animate)
    {
        Sample(); timer.Stop(); completion.TrySetResult();
        completion = new(); start = Progress; target = visible ? 1 : 0;
        State = visible ? LauncherVisibility.Opening : LauncherVisibility.Closing;
        duration = (visible ? 300 : 180) * Math.Abs(target - start);
        clock.Restart();
        if (!animate || duration < 1) Finish();
        else { apply(Progress); timer.Start(); }
        return completion.Task;
    }
    public void Stop() { timer.Stop(); completion.TrySetResult(); }
    private void Sample()
    {
        if (!timer.IsRunning) return;
        double t = Math.Clamp(clock.Elapsed.TotalMilliseconds / duration, 0, 1);
        Progress = start + (target - start) * (1 - Math.Pow(1 - t, 3));
        apply(Progress);
        if (t >= 1) Finish();
    }
    private void Finish()
    {
        timer.Stop(); Progress = target; apply(Progress);
        State = target == 1 ? LauncherVisibility.Visible : LauncherVisibility.Hidden;
        completion.TrySetResult();
    }
}
