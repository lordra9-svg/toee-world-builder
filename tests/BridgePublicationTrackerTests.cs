using System;
using ToEE_World_Builder;

public static class BridgePublicationTrackerTests
{
    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new Exception(message);
    }

    public static int Main()
    {
        BridgePublicationTracker tracker = new BridgePublicationTracker();
        string bound;

        Assert(tracker.TryBind("pub-old", "document-1", out bound), "old publication should bind");
        Assert(tracker.TryBind("pub-new", "document-1", out bound), "new publication with identical message should bind independently");
        Assert(tracker.Count == 2, "identical-text publications must have separate bindings");

        tracker.Remove("pub-old");
        Assert(!tracker.TryBind("pub-new", "document-2", out bound), "newer publication must still be bound to document-1 after document change");
        Assert(bound == "document-1", "bound target should remain document-1");
        Assert(tracker.Count == 1, "removing old publication must not remove newer binding");

        tracker.Clear();
        Assert(tracker.TryBind("pub-new", "document-2", out bound), "cleared tracker should bind to the new document");
        Assert(bound == "document-2", "new binding should use document-2");

        Console.WriteLine("BridgePublicationTracker tests passed");
        return 0;
    }
}
