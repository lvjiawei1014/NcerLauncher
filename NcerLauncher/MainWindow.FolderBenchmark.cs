using Microsoft.UI.Xaml.Media;
using System.Diagnostics;
using System.Text.Json;

namespace NcerLauncher;

public sealed partial class MainWindow
{
    private FolderSample? folderSample;
    private sealed class FolderSample
    {
        internal readonly Stopwatch Clock = new();
        internal double GridMs, LayoutMs, MaxFrameGap, LastFrame, Submitted, FirstFrame;
        internal int Layouts, Bounds, NewTiles;
        internal void GridReady() => GridMs = Clock.Elapsed.TotalMilliseconds;
    }

    private void UpdateFolderLayout()
    {
        var sample = folderSample;
        double start = sample?.Clock.Elapsed.TotalMilliseconds ?? 0;
        Root.UpdateLayout();
        if (sample is null) return;
        sample.LayoutMs += sample.Clock.Elapsed.TotalMilliseconds - start;
        sample.Layouts++;
    }

    private async Task RunFolderBenchmarkAsync()
    {
        if (InteractionDataDirectory is not { } directory || !Environment.GetCommandLineArgs().Contains("--benchmark-folders")) return;
        var results = new List<object>();
        try
        {
            await Task.Delay(1200);
            var folders = VM.VisibleOrder.Where(id => VM.Folder(id) is not null).Take(2).ToArray();
            if (!FolderAnimationsEnabled) throw new InvalidOperationException("Enable animations for the folder benchmark.");
            if (folders.Length != 2) throw new InvalidOperationException("Expected two benchmark folders.");
            for (int i = 0; i < 61; i++)
            {
                string id = folders[i <= 30 ? 0 : i % 2];
                var count = VM.OrderedChildren(id).Count;
                var sample = new FolderSample();
                var rendered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                void Frame(object? sender, object args)
                {
                    double now = sample.Clock.Elapsed.TotalMilliseconds;
                    if (sample.FirstFrame == 0) { sample.FirstFrame = now; rendered.TrySetResult(); }
                    else sample.MaxFrameGap = Math.Max(sample.MaxFrameGap, now - sample.LastFrame);
                    sample.LastFrame = now;
                }
                CompositionTarget.Rendering += Frame;
                int decodes = imageDecodeCount;
                try
                {
                    folderSample = sample;
                    sample.Clock.Start();
                    ActivateTile(id);
                    sample.Submitted = sample.Clock.Elapsed.TotalMilliseconds;
                    await Task.WhenAll(folderOpenCompletion.Task, rendered.Task).WaitAsync(TimeSpan.FromSeconds(5));
                }
                finally { CompositionTarget.Rendering -= Frame; folderSample = null; }
                results.Add(new { Scenario = i == 0 ? "first" : i <= 30 ? "repeat" : "alternate", Count = count,
                    sample.GridMs, sample.LayoutMs, PrepareMs = sample.Submitted - sample.GridMs - sample.LayoutMs,
                    ActivationToRenderMs = sample.FirstFrame, SubmitToRenderMs = sample.FirstFrame - sample.Submitted,
                    sample.MaxFrameGap, sample.Layouts, sample.Bounds, sample.NewTiles, Decodes = imageDecodeCount - decodes });
                CloseFolder();
                await folderCloseCompletion.Task.WaitAsync(TimeSpan.FromSeconds(5));
                await Task.Delay(35);
            }
            await VerifyFolderScrollingAsync(folders[0]);
            File.WriteAllText(Path.Combine(directory, "folder-samples.json"), JsonSerializer.Serialize(results));
        }
        catch (Exception ex) { File.WriteAllText(Path.Combine(directory, "folder-error.txt"), ex.ToString()); }
        ExitApp();
    }

    private async Task VerifyFolderScrollingAsync(string id)
    {
        ActivateTile(id);
        await folderOpenCompletion.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var ordered = VM.OrderedChildren(id);
        if (folderTiles.Count < ordered.Count)
        {
            if (!FolderScroll.ChangeView(null, FolderScroll.ScrollableHeight, null, true))
                throw new InvalidOperationException("Could not scroll to the last folder row.");
            for (int attempt = 0; attempt < 100 && !folderTiles.ContainsKey(ordered[^1]); attempt++)
                await Task.Delay(20);
            if (!folderTiles.TryGetValue(ordered[^1], out var last) || last.TabIndex != ordered.Count - 1 ||
                last.TabIndex / FolderGrid.ColumnDefinitions.Count != Microsoft.UI.Xaml.Controls.Grid.GetRow(last) ||
                !last.Focus(Microsoft.UI.Xaml.FocusState.Keyboard))
                throw new InvalidOperationException("Last folder item is missing, misplaced or cannot receive focus.");
        }
        CloseFolder();
        await folderCloseCompletion.Task.WaitAsync(TimeSpan.FromSeconds(5));
        ActivateTile(id);
        await folderOpenCompletion.Task.WaitAsync(TimeSpan.FromSeconds(5));
        if (FolderScroll.VerticalOffset > 1 || !folderTiles.ContainsKey(ordered[0]))
            throw new InvalidOperationException("Reopening a scrolled folder did not restore the first row.");
        CloseFolder();
        await folderCloseCompletion.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }
}
