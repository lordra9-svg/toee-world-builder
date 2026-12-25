using System;
using System.IO;
using ToEE_World_Builder;

public static class BridgePublicationTrackerTests
{
    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new Exception(message);
    }

    private static void TestIdenticalQueuedPublicationsKeepSeparateBindings()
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
    }

    private static void TestPreservedRestoredCommandHoldsFreshCommandBehindQueue()
    {
        BridgeMailboxCoordinator mailbox = new BridgeMailboxCoordinator();
        BridgePublicationTracker tracker = new BridgePublicationTracker();
        string bound;

        // Main restored A while B remains in its restore queue.
        mailbox.PendingRestoreCount = 1;
        mailbox.BeginRestorePresentation("pub-A");
        Assert(tracker.TryBind("pub-A", "document-old", out bound), "A initially binds to the original document");

        // The document changes, so the editor preserves A instead of applying it.
        Assert(!tracker.TryBind("pub-A", "document-new", out bound), "A must not bind to the successor document");
        tracker.Remove("pub-A");
        mailbox.AcknowledgeConsumption();

        // Fresh command C arrives before Main restores queued B: C must wait.
        Assert(!mailbox.CanSecondaryEditorPoll("pub-C"), "fresh command must wait behind older queued restore B");
        Assert(!mailbox.CanSecondaryEditorPoll("pub-B"), "B is not pollable until Main presents it");

        // Main presents B with the exact physical identity; now B may be consumed.
        mailbox.BeginRestorePresentation("pub-B");
        Assert(mailbox.CanSecondaryEditorPoll("pub-B"), "presented restored command B may be consumed");
        Assert(!mailbox.CanSecondaryEditorPoll("pub-C"), "a replacement publication must not consume B's permit");
        mailbox.AcknowledgeConsumption();
        mailbox.PendingRestoreCount = 0; // Main restored the last queued command
        Assert(mailbox.CanSecondaryEditorPoll("pub-C"), "fresh command may proceed once the restore queue drains");
    }

    private static void TestPermitRequiresPresentedPublicationIdentity()
    {
        BridgeMailboxCoordinator mailbox = new BridgeMailboxCoordinator();
        mailbox.PendingRestoreCount = 1;
        mailbox.BeginRestorePresentation("pub-A");
        Assert(!mailbox.CanSecondaryEditorPoll("pub-C"), "replacement C cannot use A's permit");
        Assert(mailbox.CanSecondaryEditorPoll("pub-A"), "exact presented A is allowed");
        mailbox.ClearPresentation();
        Assert(!mailbox.CanSecondaryEditorPoll("pub-A"), "cleared presentation blocks polling while queue remains");
    }


    private static string ReadKey(string path)
    {
        return File.ReadAllText(path).Trim();
    }

    private static void TestPreservationPathAcknowledgesAndHoldsFreshCommand()
    {
        string dir = Path.Combine(Path.GetTempPath(), "wb-bridge-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string mailboxPath = Path.Combine(dir, "wb200_il.lri");
            File.WriteAllText(mailboxPath, "DAYLOC 1 2 3");
            BridgeMailboxCoordinator mailbox = new BridgeMailboxCoordinator();
            mailbox.PendingRestoreCount = 1;
            string expectedKey = "pub-A";
            mailbox.BeginRestorePresentation(expectedKey);
            BridgePublicationKeyReader stableKey = delegate(string path) { return "pub-A"; };

            string error;
            bool mailboxChanged;
            string preserved = BridgeMailboxFileOps.PreserveInteropFile(mailboxPath, "DAYLOC 1 2 3", expectedKey, stableKey, mailbox, out error, out mailboxChanged);
            Assert(preserved != null, "preservation should succeed for matching publication:" + error);
            Assert(File.Exists(preserved), "preserved claim should exist");
            Assert(!File.Exists(mailboxPath), "mailbox should be empty after preservation");
            Assert(!mailbox.AwaitingConsumption, "preservation must acknowledge consumption");

            string freshKey = "DAYLOC 4 5 6";
            Assert(!mailbox.CanSecondaryEditorPoll(freshKey), "fresh command must wait behind the older queued restore after preservation");
            mailbox.BeginRestorePresentation("DAYLOC 7 8 9");
            Assert(mailbox.CanSecondaryEditorPoll("DAYLOC 7 8 9"), "presented restored command may proceed");
            Assert(!mailbox.CanSecondaryEditorPoll(freshKey), "fresh command still waits while restore is pending");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (Exception) { }
        }
    }

    private static void TestIdentityFailureDoesNotBindOrProcess()
    {
        string dir = Path.Combine(Path.GetTempPath(), "wb-bridge-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string mailboxPath = Path.Combine(dir, "wb200_il.lri");
            File.WriteAllText(mailboxPath, "PNDLOC 1 2");
            BridgeMailboxCoordinator mailbox = new BridgeMailboxCoordinator();
            BridgePublicationTracker tracker = new BridgePublicationTracker();
            mailbox.PendingRestoreCount = 1;
            mailbox.BeginRestorePresentation("pub-A");
            Assert(!mailbox.CanSecondaryEditorPoll(null), "null identity must not be pollable");
            string bound;
            Assert(!tracker.TryBind(null, "document-1", out bound), "null identity must not bind");
            Assert(tracker.Count == 0, "failed identity lookup must not create a binding");

            string error;
            bool mailboxChanged;
            string preserved = BridgeMailboxFileOps.PreserveInteropFile(mailboxPath, "PNDLOC 1 2", "pub-A", null, mailbox, out error, out mailboxChanged);
            Assert(preserved == null && !mailboxChanged, "identity failure must not preserve or report mailbox changed");
            Assert(!string.IsNullOrEmpty(error), "identity failure must report an error");
            Assert(File.Exists(mailboxPath), "mailbox file must remain untouched on identity failure");
            Assert(mailbox.AwaitingConsumption, "failed preservation must not acknowledge consumption");

            // Editor read+poll path: failing identity must skip before binding/processing.
            string readMessage;
            string readKey;
            BridgePublicationReader failingReader = delegate(string path, out string messageOut)
            {
                messageOut = "PNDLOC 1 2";
                return null;
            };
            Assert(!BridgeMailboxFileOps.TryReadAcceptedPublication(mailboxPath, failingReader, mailbox, out readMessage, out readKey),
                "failing identity reader must reject the publication before binding");

            BridgePublicationReader goodReader = delegate(string path, out string messageOut)
            {
                messageOut = File.ReadAllText(path).Trim();
                return messageOut;
            };
            Assert(!BridgeMailboxFileOps.TryReadAcceptedPublication(mailboxPath, goodReader, mailbox, out readMessage, out readKey),
                "non-presented publication must be blocked while restore is pending");
            mailbox.BeginRestorePresentation("PNDLOC 1 2");
            Assert(BridgeMailboxFileOps.TryReadAcceptedPublication(mailboxPath, goodReader, mailbox, out readMessage, out readKey),
                "exact presented publication should pass the editor gate");
            Assert(readKey == "PNDLOC 1 2", "presented key should be returned");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (Exception) { }
        }
    }


    private static void TestPreservationRejectsSameTextReplacement()
    {
        string dir = Path.Combine(Path.GetTempPath(), "wb-bridge-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string mailboxPath = Path.Combine(dir, "wb200_il.lri");
            File.WriteAllText(mailboxPath, "DAYLOC 1 2 3");
            BridgeMailboxCoordinator mailbox = new BridgeMailboxCoordinator();
            mailbox.PendingRestoreCount = 1;
            mailbox.BeginRestorePresentation("pub-A");
            long consumedBefore = mailbox.ConsumedVersion;
            string error;
            bool mailboxChanged;
            BridgePublicationKeyReader replacementKey = delegate(string path) { return "pub-B"; };
            string preserved = BridgeMailboxFileOps.PreserveInteropFile(mailboxPath, "DAYLOC 1 2 3", "pub-A", replacementKey, mailbox, out error, out mailboxChanged);
            Assert(preserved == null && mailboxChanged, "same-text replacement before preservation must not be preserved");
            Assert(File.Exists(mailboxPath), "replacement must remain in the mailbox");
            Assert(mailbox.ConsumedVersion == consumedBefore, "mismatch must not acknowledge consumption");

            int calls = 0;
            BridgePublicationKeyReader changingKey = delegate(string path)
            {
                calls++;
                return calls == 1 ? "pub-A" : "pub-B";
            };
            preserved = BridgeMailboxFileOps.PreserveInteropFile(mailboxPath, "DAYLOC 1 2 3", "pub-A", changingKey, mailbox, out error, out mailboxChanged);
            Assert(preserved == null && mailboxChanged, "replacement between check and move must be returned to the mailbox");
            Assert(File.Exists(mailboxPath), "replacement must be back in the mailbox after failed verification");
            Assert(mailbox.ConsumedVersion == consumedBefore, "post-move mismatch must not acknowledge consumption");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (Exception) { }
        }
    }


    private static void TestAllocatorAuthoritativePathAndWrap()
    {
        string installPath = "install/ToEE World Builder.sar";
        string staleLaunchPath = "launch/ToEE World Builder.sar";
        Assert(SarcAllocator.SelectAuthoritativePath(installPath, staleLaunchPath, true) == installPath,
            "install allocator must remain authoritative when a stale launch copy exists");
        Assert(SarcAllocator.NextIndex(6000, 5) == 6005, "normal increment should advance allocator");
        Assert(SarcAllocator.NextIndex(0x1BF0, 5) == 0x1BF5, "increment below threshold should not wrap");
        Assert(SarcAllocator.NextIndex(0x1BFD, 5) == 0x1661, "increment past threshold must wrap to 0x1661");
    }

    private static void TestWaypointRestoreKeepsClaimObjectKeyWithoutHardLink()
    {
        string claimObjectKey = "npc-A|GUID-1|route-1";
        string presentedKey = BridgeRestoreBinding.ResolvePresentationObjectKey(claimObjectKey, false);
        Assert(presentedKey == claimObjectKey, "hard-link fallback must retain the claim-time waypoint object key");
        Assert(BridgeRestoreBinding.IsRestoredWaypointCompatible("WAYLOC", presentedKey, "npc-A|GUID-1|route-1"),
            "restored WAYLOC should apply to the original NPC");
        Assert(!BridgeRestoreBinding.IsRestoredWaypointCompatible("WAYLOC", presentedKey, "npc-B|GUID-2|route-1"),
            "restored WAYLOC must be rejected after an NPC switch");
        Assert(!BridgeRestoreBinding.IsRestoredWaypointCompatible("WAYLOCR", presentedKey, "npc-B|GUID-2|route-1"),
            "restored WAYLOCR must be rejected after an NPC switch");
        Assert(BridgeRestoreBinding.IsRestoredWaypointCompatible("OBJLOC", presentedKey, "npc-B|GUID-2|route-1"),
            "non-waypoint commands do not use the waypoint object binding");
    }

    private static void TestAllocatorBackupRestoredAfterReplaceFailure()
    {
        string dir = Path.Combine(Path.GetTempPath(), "wb-allocator-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string allocatorPath = Path.Combine(dir, "ToEE World Builder.sar");
            string tempPath = Path.Combine(dir, "new.tmp");
            string backupPath = SarcAllocator.GetBackupPath(allocatorPath);
            File.WriteAllText(allocatorPath, "SARC=5729" + Environment.NewLine + "[END INTERNAL PATCH]" + Environment.NewLine);
            bool injected = false;
            try
            {
                SarcAllocator.WriteAllocatorFile(allocatorPath, "SARC=5730" + Environment.NewLine + "[END INTERNAL PATCH]" + Environment.NewLine, tempPath, backupPath, delegate(string source, string destination, string backup)
                {
                    // Simulate ReplaceFile ERROR_UNABLE_TO_MOVE_REPLACEMENT_2 (1177):
                    // the old allocator remains at the backup path and the target path is empty.
                    File.Move(destination, backup);
                    if (File.Exists(source))
                        File.Delete(source);
                    injected = true;
                    throw new IOException("simulated error 1177");
                });
                Assert(false, "simulated replacement failure should throw");
            }
            catch (IOException)
            {
            }
            Assert(injected, "replacement failure must be injected");
            Assert(File.Exists(allocatorPath), "previous allocator must be restored to its original path");
            Assert(File.ReadAllText(allocatorPath).IndexOf("SARC=5729", StringComparison.Ordinal) >= 0,
                "restored allocator must preserve the previous allocation value");
            Assert(!File.Exists(backupPath), "recovery should consume the backup file");
            Assert(!File.Exists(tempPath), "failed replacement temp file should be cleaned up");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (Exception) { }
        }
    }

    public static int Main()
    {
        TestAllocatorAuthoritativePathAndWrap();
        TestPreservationRejectsSameTextReplacement();
        TestIdenticalQueuedPublicationsKeepSeparateBindings();
        TestPreservedRestoredCommandHoldsFreshCommandBehindQueue();
        TestPermitRequiresPresentedPublicationIdentity();
        TestPreservationPathAcknowledgesAndHoldsFreshCommand();
        TestIdentityFailureDoesNotBindOrProcess();
        TestWaypointRestoreKeepsClaimObjectKeyWithoutHardLink();
        TestAllocatorBackupRestoredAfterReplaceFailure();
        Console.WriteLine("BridgePublicationTracker tests passed");
        return 0;
    }
}
