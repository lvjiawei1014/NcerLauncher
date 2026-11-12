namespace NcerLauncher.Core;

/// <summary>Owns the tree; Children/Order are ordered edges, ParentId is maintained for navigation.</summary>
public sealed class LayoutService(LauncherState state)
{
    public FolderEntry? Folder(string id) => state.Folders.FirstOrDefault(f => f.Id == id);
    public string? Parent(string id) => state.Folders.FirstOrDefault(f => f.Children.Contains(id))?.Id;
    public List<string> Children(string? parent) => parent is null ? state.Order : Folder(parent)?.Children ?? [];
    public IReadOnlyList<FolderEntry> Ancestors(string id)
    {
        var result = new List<FolderEntry>(); var seen = new HashSet<string>();
        for (var parent = Parent(id); parent is not null && seen.Add(parent); parent = Parent(parent))
            if (Folder(parent) is { } folder) result.Insert(0, folder); else break;
        return result;
    }
    public string DisplayPath(string id) => string.Join(" / ", Ancestors(id).Select(f => f.Name));
    public bool CanMove(string id, string? parent) => id != parent && (parent is null || Folder(parent) is not null && !Ancestors(parent).Any(f => f.Id == id));
    public bool MoveInto(string id, string? parent, string? before = null, bool manual = true)
    {
        if (!CanMove(id, parent) || id == before) return false;
        Detach(id);
        var destination = Children(parent); int index = before is null ? -1 : destination.IndexOf(before);
        destination.Insert(index < 0 ? destination.Count : index, id);
        if (Folder(id) is { } folder) folder.ParentId = parent;
        if (manual) state.PlacementOverrides[id] = parent;
        Cleanup(); return true;
    }
    public void Move(string id, string? before = null) => MoveInto(id, null, before);
    public void MoveToFolder(string id, string folderId) => MoveInto(id, folderId);
    private void Detach(string id) { state.Order.Remove(id); foreach (var f in state.Folders) f.Children.Remove(id); }
    private void Cleanup()
    {
        while (state.Folders.FirstOrDefault(f => f.Children.Count == 0) is { } empty)
        { Detach(empty.Id); state.Folders.Remove(empty); }
    }
    public void RenameFolder(string id, string name)
    {
        if (Folder(id) is not { } folder) return;
        folder.Name = name; state.Aliases[id] = name;
    }
    public string CreateFolder(string name, string child)
    {
        string? parent = Parent(child); var siblings = Children(parent); int index = siblings.IndexOf(child);
        var folder = new FolderEntry { Name = name, ParentId = parent, Children = [child] };
        Detach(child); state.Folders.Add(folder); siblings.Insert(Math.Clamp(index, 0, siblings.Count), folder.Id);
        if (Folder(child) is { } nested) nested.ParentId = folder.Id;
        state.PlacementOverrides[child] = folder.Id; state.PlacementOverrides[folder.Id] = parent;
        return folder.Id;
    }
    public string? Group(string source, string target)
    {
        if (source == target) return null;
        if (Folder(target) is not null) return MoveInto(source, target) ? target : null;
        if (Folder(source) is not null) return null;
        var id = CreateFolder("新建文件夹", target); MoveInto(source, id); return id;
    }
    public void Reconcile(IEnumerable<string> ids)
    {
        var available = ids.ToHashSet(); var folderIds = state.Folders.Select(f => f.Id).ToHashSet();
        var visited = new HashSet<string>();
        void Visit(List<string> entries, string? parent)
        {
            foreach (string id in entries.ToArray())
            {
                if ((!available.Contains(id) && !folderIds.Contains(id)) || !visited.Add(id)) { entries.Remove(id); continue; }
                if (Folder(id) is { } folder) { folder.ParentId = parent; Visit(folder.Children, id); }
            }
        }
        Visit(state.Order, null);
        // Recover orphaned folders from older or interrupted writes.
        foreach (var folder in state.Folders.ToArray()) if (!visited.Contains(folder.Id)) { state.Order.Add(folder.Id); visited.Add(folder.Id); folder.ParentId = null; Visit(folder.Children, folder.Id); }
        foreach (string id in available) if (!visited.Contains(id)) state.Order.Add(id);
        Cleanup();
    }
    public void ReconcileCatalog(IEnumerable<AppEntry> entries)
    {
        var apps = entries.ToDictionary(a => a.Id);
        if (!state.SourceLayoutInitialized)
        {
            foreach (var folder in state.Folders)
            {
                state.PlacementOverrides[folder.Id] = Parent(folder.Id);
                foreach (var child in folder.Children) state.PlacementOverrides[child] = folder.Id;
            }
        }
        Reconcile(apps.Keys);
        var ordered = new List<string>();
        void Flatten(IEnumerable<string> ids) { foreach (var id in ids) { if (Folder(id) is { } folder) Flatten(folder.Children); else ordered.Add(id); } }
        Flatten(state.Order);
        // Count unique applications in each source subtree, merging user/public directories.
        var sourceCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var app in apps.Values)
        {
            var path = app.PreferredSource?.DirectorySegments ?? [];
            for (int length = 1; length <= path.Length; length++)
            {
                var key = string.Join("/", path[..length]);
                sourceCounts[key] = sourceCounts.GetValueOrDefault(key) + 1;
            }
        }
        foreach (string id in ordered)
        {
            if (state.PlacementOverrides.TryGetValue(id, out var manualParent))
            {
                var destination = manualParent is not null && Folder(manualParent) is null ? null : manualParent;
                if (Parent(id) != destination) MoveInto(id, destination, manual: false);
                continue;
            }
            var segments = apps[id].PreferredSource?.DirectorySegments ?? [];
            if (segments.Length > 0 && sourceCounts.GetValueOrDefault(string.Join("/", segments)) == 1)
                segments = [];
            string? parent = segments.Length == 0 ? null : EnsureSourceFolder(segments);
            if (Parent(id) != parent) MoveInto(id, parent, manual: false);
        }
        state.Version = 2; state.SourceLayoutInitialized = true; Cleanup();
    }
    private string EnsureSourceFolder(string[] segments)
    {
        string path = string.Join("/", segments).ToUpperInvariant();
        string id = "source:" + AppIdentity.Hash(path);
        if (Folder(id) is not null) return id;
        string? parent;
        if (state.PlacementOverrides.TryGetValue(id, out var manualParent)) parent = manualParent is not null && Folder(manualParent) is null ? null : manualParent;
        else parent = segments.Length > 1 ? EnsureSourceFolder(segments[..^1]) : null;
        var folder = new FolderEntry { Id = id, SourcePath = path, Name = state.Aliases.GetValueOrDefault(id, segments[^1]), ParentId = parent };
        state.Folders.Add(folder); Children(parent).Add(id); return id;
    }
}
