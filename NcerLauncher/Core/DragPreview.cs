namespace NcerLauncher.Core;

// A drag is a projection, never an edit to LauncherState. The same projection is
// used for drawing and for the single command issued on pointer release.
internal sealed class DragPreview(string source, string? sourceParent, IReadOnlyList<string> original, bool pinned)
{
    public string Source { get; } = source;
    public string? SourceParent { get; } = sourceParent;
    public string? Parent { get; private set; } = sourceParent;
    public IReadOnlyList<string> Original { get; } = original.ToArray();
    public List<string> Order { get; private set; } = original.ToList();
    public bool Valid { get; private set; } = true;
    public bool Changed => Parent != SourceParent || !Order.SequenceEqual(Original);
    public string? HoverTarget { get; private set; }
    private long hoverSince;
    public const int GroupDwellMilliseconds = 350;
    public double GroupProgress(long now) => HoverTarget is null ? 0 : Math.Clamp((double)(now - hoverSince) / GroupDwellMilliseconds, 0, 1);
    public bool GroupReady(long now) => HoverTarget is not null && GroupProgress(now) >= 1;
    public void Hover(string? id, long now)
    {
        if (id == HoverTarget) return;
        HoverTarget = id; hoverSince = now;
    }
    public void Invalidate() { Valid = false; HoverTarget = null; }
    public void SetParent(string? parent, IReadOnlyList<string> children)
    {
        if (parent == Parent) return;
        Parent = parent; Order = children.Where(id => id != Source).ToList(); HoverTarget = null; Valid = false;
    }
    public bool Insert(int index, Func<string, bool> isPinned)
    {
        var next = Order.Where(id => id != Source).ToList();
        index = Math.Clamp(index, 0, next.Count);
        int boundary = next.Count(isPinned);
        Valid = pinned ? index <= boundary : index >= boundary;
        if (!Valid) return false;
        next.Insert(index, Source);
        bool changed = !Order.SequenceEqual(next);
        Order = next;
        return changed;
    }
    public string? Before(Func<string, bool> isPinned)
        => Order.Skip(Order.IndexOf(Source) + 1).FirstOrDefault(id => isPinned(id) == pinned);
}

internal enum DragAction { Reorder, Group }
internal sealed record DragCommit(string Source, string? SourceParent, string? Parent, string? Before, DragAction Action, string? Target);
