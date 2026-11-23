namespace NcerLauncher.Core;

public static class VisibilityService
{
    public static bool IsVisible(LauncherState state, string id, Func<string, bool> appExists)
    {
        if (state.Hidden.Contains(id)) return false;
        var folder = state.Folders.FirstOrDefault(f => f.Id == id);
        if (folder is not null) return (folder.KeepWhenEmpty && folder.Children.Count == 0) ||
                folder.Children.Any(child => !state.Hidden.Contains(child) && appExists(child));
        return appExists(id) && !state.Folders.Any(f => state.Hidden.Contains(f.Id) && f.Children.Contains(id));
    }
}
