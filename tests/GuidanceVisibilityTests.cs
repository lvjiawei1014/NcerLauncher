using NcerLauncher.Core;

internal static class GuidanceVisibilityTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 11, 15, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }
    public static void Run(Action<bool, string> check)
    {
        var state = new LauncherState { Order = ["folder", "c"], Folders = [new() { Id = "folder", Name = "Tools", Children = ["a", "b"] }], Hidden = ["folder", "b"] };
        AppEntry[] apps = [new("a", "Alpha", "a"), new("b", "Beta", "b"), new("c", "Gamma", "c")];
        bool Exists(string id) => apps.Any(a => a.Id == id);
        check(!VisibilityService.IsVisible(state, "folder", Exists) && !VisibilityService.IsVisible(state, "a", Exists), "Hidden folder and children have no browsing entry");
        var search = new SearchService(); search.Rebuild(apps, state);
        check(search.Search("alpha").Single().Id == "a" && search.Search("beta").Single().Id == "b", "Both hidden folder children and individually hidden apps remain searchable");
        state.Hidden.Remove("folder");
        check(VisibilityService.IsVisible(state, "folder", Exists) && VisibilityService.IsVisible(state, "a", Exists) && !VisibilityService.IsVisible(state, "b", Exists), "Restoring folder preserves independent app hiding");
        state.Hidden.Add("folder"); state.Folders[0].Children.Add("c");
        check(!VisibilityService.IsVisible(state, "c", Exists) && state.Hidden.SetEquals(["folder", "b"]), "New folder contents inherit entry hiding without bulk hidden markers");
        var clock = new Clock(); var progress = new GuidanceState(); var guide = new GuidanceService(progress, clock);
        guide.BeginOpen();
        check(guide.Candidate(false, true) is null, "Guidance waits while interaction is busy");
        var first = guide.Candidate(false, false)!;
        check(first.Id == "search", "First eligible open explains search");
        guide.Shown(first);
        clock.Now += TimeSpan.FromDays(2);
        check(guide.Candidate(false, false) is null, "Only one topic is shown per open even after cooldown");
        guide.BeginOpen(); guide.MarkUsed("hidden"); guide.RecordLaunch(); guide.RecordLaunch(); guide.RecordLaunch();
        var hidden = guide.Candidate(false, false)!;
        check(hidden.Id == "hidden", "Hidden recovery takes priority over other tips");
        guide.Shown(hidden); guide.BeginOpen(); clock.Now += TimeSpan.FromHours(23);
        check(guide.Candidate(false, false) is null, "Tips respect the 24 hour cooldown");
        clock.Now += TimeSpan.FromHours(1);
        check(guide.Candidate(false, false)?.Id == "startup", "Startup tip becomes eligible on the third open at cooldown boundary");
        check(guide.Candidate(true, false)?.Id == "organize", "Enabled startup is skipped in favor of organizing");
        guide.MarkUsed("organize"); guide.BeginOpen(); guide.BeginOpen();
        check(guide.Candidate(true, false)?.Id == "quick", "Quick settings is explained after five opens");
        guide.MarkUsed("quick");
        check(guide.Candidate(true, false) is null, "Already mastered topics are skipped");
        progress.Enabled = false; guide.Reset(); guide.BeginOpen();
        check(guide.Candidate(false, false) is null && !progress.Enabled, "Reset preserves the disabled preference");
        progress.Enabled = true;
        check(guide.Candidate(false, false)?.Id == "startup", "Reset allows eligible topics again");
        string path = Path.Combine(Path.GetTempPath(), "NcerLauncher-guidance-" + Guid.NewGuid().ToString("N"));
        try
        {
            state.Guidance = progress; var store = new StateStore(path); store.Save(state); var loaded = store.Load();
            check(loaded.Hidden.SetEquals(state.Hidden) && loaded.Guidance.Opens == progress.Opens && loaded.Guidance.Enabled, "Hiding and guidance preferences survive restart");
        }
        finally { if (Directory.Exists(path)) Directory.Delete(path, true); }
    }
}
