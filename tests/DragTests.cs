using NcerLauncher.Core;

internal static class DragTests
{
    public static void Run(Action<bool, string> check)
    {
        var order = new List<string> { "p", "a", "b", "c", "d" };
        bool Pinned(string id) => id == "p";
        var drag = new DragPreview("b", null, order, false);
        check(!drag.Changed && drag.Valid, "Drag starts with a detached unchanged projection");
        check(drag.Insert(4, Pinned) && drag.Order.SequenceEqual(["p", "a", "c", "d", "b"]), "Forward insertion reaches the last empty slot");
        check(order.SequenceEqual(["p", "a", "b", "c", "d"]), "Preview never edits the source order");
        check(drag.Insert(1, Pinned) && drag.Before(Pinned) == "a", "Backward insertion supplies an exact commit anchor");
        check(!drag.Insert(0, Pinned) && !drag.Valid, "Unpinned items cannot enter the pinned group");
        drag.Insert(2, Pinned);
        check(!drag.Changed, "Moving back to the original slot is a no-op");
        drag.Hover("a", 100);
        check(!drag.GroupReady(699) && drag.GroupReady(700), "Merge becomes ready at 600ms, including stationary hover");
        drag.Hover("c", 710);
        check(!drag.GroupReady(720), "Changing merge target resets the dwell");
        drag.Hover(null, 800);
        check(!drag.GroupReady(5000), "Leaving the center cancels merge intent");
        drag.SetParent("folder", ["x", "y"]);
        check(!drag.Valid && drag.Parent == "folder", "Changing directory requires a new valid drop position");
        drag.Insert(1, _ => false);
        check(drag.Changed && drag.Order.SequenceEqual(["x", "b", "y"]), "Cross-directory preview inserts only one source");
        drag.Invalidate();
        check(!drag.Valid && drag.HoverTarget is null, "Invalidation clears both drop and merge intent");
        var pinned = new DragPreview("p", null, order, true);
        check(!pinned.Insert(2, Pinned), "Pinned items cannot enter the ordinary group");
        pinned.Insert(0, Pinned);
        check(pinned.Before(Pinned) is null && !pinned.Changed, "End of pinned group uses a group-local anchor");
        var many = Enumerable.Range(0, 80).Select(i => $"a{i}").ToArray();
        var crossPage = new DragPreview("a0", null, many, false);
        crossPage.Insert(50, _ => false);
        check(crossPage.Order[50] == "a0" && crossPage.Before(_ => false) == "a51" && crossPage.Order.Distinct().Count() == 80, "Cross-page placement preserves every app exactly once");
    }
}
