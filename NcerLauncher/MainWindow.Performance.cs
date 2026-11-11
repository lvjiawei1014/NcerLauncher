using System.Diagnostics;
using System.Text.Json;
using Microsoft.UI.Xaml.Media;
using NcerLauncher.Core;

namespace NcerLauncher;
public sealed partial class MainWindow
{
    private int renderRebuildCount, iconCreateCount, imageDecodeCount, wallpaperLookupCount;
    private bool benchmarkStarted;
    private async Task RunReopenBenchmarkAsync()
    {
        if (benchmarkStarted || !Environment.GetCommandLineArgs().Contains("--benchmark-reopen")) return;
        benchmarkStarted = true;
        await Task.Delay(2000);
        var results = new List<object>();
        for (int i = 0; i < 10; i++)
        {
            HideLauncher(); await Task.Delay(220);
            int rebuilds = renderRebuildCount, icons = iconCreateCount, decodes = imageDecodeCount, lookups = wallpaperLookupCount;
            var nextFrame = new TaskCompletionSource<double>();
            var timer = Stopwatch.StartNew();
            EventHandler<object>? handler = null;
            handler = (_, _) => { CompositionTarget.Rendering -= handler; nextFrame.TrySetResult(timer.Elapsed.TotalMilliseconds); };
            CompositionTarget.Rendering += handler;
            ShowLauncher(); double showCallMs = timer.Elapsed.TotalMilliseconds;
            await Task.WhenAny(nextFrame.Task, Task.Delay(1200));
            CompositionTarget.Rendering -= handler;
            await Task.Delay(350);
            results.Add(new { Iteration = i + 1, ShowCallMs = showCallMs, NextRenderingCallbackMs = nextFrame.Task.IsCompletedSuccessfully ? nextFrame.Task.Result : (double?)null,
                GridRebuilds = renderRebuildCount - rebuilds, IconsCreated = iconCreateCount - icons, ImageDecodes = imageDecodeCount - decodes, WallpaperLookups = wallpaperLookupCount - lookups });
        }
        var argument = Environment.GetCommandLineArgs().FirstOrDefault(a => a.StartsWith("--benchmark-output="));
        string output = argument is null ? Path.Combine(StateStore.DataDirectory, "reopen-benchmark.json") : argument["--benchmark-output=".Length..];
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
        await File.WriteAllTextAsync(output, JsonSerializer.Serialize(new { Note = "Warm reopen, 10 runs. Rendering callback is not a measurement of physical display latency.", Results = results }, new JsonSerializerOptions { WriteIndented = true }));
    }
}
