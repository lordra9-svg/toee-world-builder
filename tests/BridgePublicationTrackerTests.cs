using System;
using System.Collections;
using System.IO;
using System.Threading;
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
            string preservedPidHex = System.Diagnostics.Process.GetCurrentProcess().Id.ToString("X");
            Assert(Path.GetFileName(preserved).StartsWith(preservedPidHex + "-", StringComparison.OrdinalIgnoreCase),
                "preserved claim should encode the owning World Builder process id");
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

    private static void TestReplacementRestoreRetainsClaimObjectKeyOrRejectsUnestablished()
    {
        string claimObjectKey = "npc-A|GUID-1|route-1";
        string unestablished = BridgeRestoreBinding.ResolveReplacementObjectKey(null);
        Assert(unestablished == BridgeRestoreBinding.UnestablishedWaypointObjectKey,
            "missing claim-time object key should resolve to the unestablished sentinel");
        Assert(!BridgeRestoreBinding.IsRestoredWaypointCompatible("WAYLOC", unestablished, claimObjectKey),
            "replacement WAYLOC without a claim-time target must be rejected");
        Assert(!BridgeRestoreBinding.IsRestoredWaypointCompatible("WAYLOCR", unestablished, claimObjectKey),
            "replacement WAYLOCR without a claim-time target must be rejected");
        Assert(BridgeRestoreBinding.IsRestoredWaypointCompatible("OBJLOC", unestablished, claimObjectKey),
            "non-waypoint replacement commands do not use the waypoint object binding");

        string resolved = BridgeRestoreBinding.ResolveReplacementObjectKey(claimObjectKey);
        Assert(resolved == claimObjectKey, "claim-time object key should be preserved for replacements");
        Assert(BridgeRestoreBinding.IsRestoredWaypointCompatible("WAYLOC", resolved, claimObjectKey),
            "replacement WAYLOC should apply to the claim-time NPC");
        Assert(BridgeRestoreBinding.IsRestoredWaypointCompatible("WAYLOCR", resolved, claimObjectKey),
            "replacement WAYLOCR should apply to the claim-time NPC");
        Assert(!BridgeRestoreBinding.IsRestoredWaypointCompatible("WAYLOC", resolved, "npc-B|GUID-2|route-1"),
            "replacement WAYLOC must be rejected after an NPC switch");
        Assert(!BridgeRestoreBinding.IsRestoredWaypointCompatible("WAYLOCR", resolved, "npc-B|GUID-2|route-1"),
            "replacement WAYLOCR must be rejected after an NPC switch");
        Assert(BridgeRestoreBinding.IsRestoredWaypointCompatible("OBJLOC", resolved, "npc-B|GUID-2|route-1"),
            "non-waypoint replacement commands remain accepted after a switch");
    }

    private static void TestUnreadDeferralRetainsRestoreObjectKey()
    {
        string currentKey = "npc-B|GUID-2|route-2";
        Assert(BridgeRestoreBinding.ResolveDeferredObjectKey(null, currentKey) == currentKey,
            "fresh unread waypoint command should bind to the current object");
        string restoredKey = "npc-A|GUID-1|route-1";
        string deferredKey = BridgeRestoreBinding.ResolveDeferredObjectKey(restoredKey, currentKey);
        Assert(deferredKey == restoredKey,
            "restored unread waypoint command must retain its claim-time object key after an NPC switch");
        Assert(!BridgeRestoreBinding.IsRestoredWaypointCompatible("WAYLOC", deferredKey, currentKey),
            "deferred restored WAYLOC must still be rejected for the new NPC");
        // Simulate claim-read failure deferral while NPC A is active, then retry
        // after the active NPC switches to B.
        string deferredWhileActive = BridgeRestoreBinding.ResolveDeferredObjectKey(restoredKey, restoredKey);
        Assert(BridgeRestoreBinding.IsDeferredWaypointObjectCompatible("WAYLOC", deferredWhileActive, restoredKey),
            "deferred WAYLOC may retry on the same NPC");
        Assert(!BridgeRestoreBinding.IsDeferredWaypointObjectCompatible("WAYLOC", deferredWhileActive, currentKey),
            "deferred WAYLOC retry after an NPC switch must be rejected");
        Assert(BridgeRestoreBinding.IsDeferredWaypointObjectCompatible("OBJLOC", deferredWhileActive, currentKey),
            "non-waypoint deferred commands do not use the waypoint object binding");
    }

    private static void TestUnreadWaypointClaimDeferredThenPreservedAfterNpcSwitch()
    {
        string dir = Path.Combine(Path.GetTempPath(), "wb-deferred-wayloc-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string claimPath = Path.Combine(dir, "waypoint.claim");
            string claimContent = "WAYLOC 12 34";
            File.WriteAllText(claimPath, claimContent);
            string keyA = "npc-A|GUID-1|route-1";
            string keyB = "npc-B|GUID-2|route-2";

            string readableLine;
            Assert(BridgeRestoreBinding.TryReadClaimLine(claimPath, out readableLine),
                "production claim reader should read the real temp claim");
            Assert(readableLine == claimContent, "production claim reader should return the claim line");

            // Inject a claim-read failure while NPC/object key A is active.
            string unreadLine;
            bool readSucceeded = BridgeRestoreBinding.TryReadClaimLine(
                claimPath,
                delegate(string path, out string line)
                {
                    line = null;
                    return false;
                },
                out unreadLine);
            Assert(!readSucceeded, "injected claim-read failure must be reported as unreadable");
            Assert(unreadLine == "", "failed claim read must not expose a claim line");

            BridgeDeferredWaypointClaim deferred = BridgeDeferredWaypointClaim.CreateForUnreadClaim(
                claimPath, false, false, "WAYLOC", null, keyA);
            Assert(deferred != null, "unread WAYLOC claim should be deferred as a waypoint claim");
            Assert(deferred.ObjectKey == keyA, "deferred WAYLOC claim must retain the active object key A");
            Assert(deferred.ObjectKey != keyB, "deferred WAYLOC claim must not bind to a later object key");
            Assert(deferred.PublicBarrierHeld, "unread preview deferral should hold the public barrier");
            Assert(deferred.CommandProvidesRotation, "unread deferral should preserve legacy rotation validation behavior");
            BridgeDeferredWaypointClaim restoredDeferred = BridgeDeferredWaypointClaim.CreateForUnreadClaim(
                claimPath, false, false, "WAYLOCR", keyA, keyB);
            Assert(restoredDeferred != null, "unread WAYLOCR claim should be deferred as a waypoint claim");
            Assert(restoredDeferred.ObjectKey == keyA,
                "restored unread waypoint claim must retain its claim-time object key A after an NPC switch to B");
            Assert(!BridgeRestoreBinding.IsDeferredWaypointObjectCompatible("WAYLOC", deferred.ObjectKey, keyB),
                "deferred WAYLOC claim must be rejected after an NPC switch");
            Assert(!BridgeRestoreBinding.IsDeferredWaypointObjectCompatible("WAYLOCR", deferred.ObjectKey, keyB),
                "deferred WAYLOCR claim must be rejected after an NPC switch");

            ArrayList deferredClaims = new ArrayList();
            deferredClaims.Add(deferred);

            BridgeWaypointFieldsValidator validFields = delegate(bool commandProvidesRotation) { return true; };
            BridgeWaypointFieldsValidator invalidFields = delegate(bool commandProvidesRotation) { return false; };

            Assert(BridgeDeferredWaypointClaim.DecideRetry(true, "WAYLOC", deferred.ObjectKey, keyA, false, validFields)
                    == BridgeDeferredWaypointDecision.Apply,
                "same-key deferred WAYLOC should apply when editor is enabled and fields are valid");
            Assert(BridgeDeferredWaypointClaim.DecideRetry(true, "WAYLOCR", deferred.ObjectKey, keyA, true, validFields)
                    == BridgeDeferredWaypointDecision.Apply,
                "same-key deferred WAYLOCR should apply when editor is enabled and fields are valid");
            Assert(BridgeDeferredWaypointClaim.DecideRetry(true, "WAYLOC", deferred.ObjectKey, keyA, false, invalidFields)
                    == BridgeDeferredWaypointDecision.RetryLater,
                "same-key deferred WAYLOC should retry later when editor fields are invalid");

            // Switch the active object/NPC key to B. The retry decision must
            // preserve instead of apply and must not validate the new fields.
            bool fieldsChecked = false;
            BridgeWaypointFieldsValidator trackingFields = delegate(bool commandProvidesRotation)
            {
                fieldsChecked = true;
                return true;
            };
            BridgeDeferredWaypointDecision switched = BridgeDeferredWaypointClaim.DecideRetry(
                true, "WAYLOC", deferred.ObjectKey, keyB, false, trackingFields);
            Assert(switched == BridgeDeferredWaypointDecision.Preserve,
                "deferred WAYLOC retry after an NPC switch must preserve the claim");
            Assert(!fieldsChecked, "preserved claim must not validate fields for the new NPC");
            Assert(BridgeDeferredWaypointClaim.DecideRetry(true, "WAYLOCR", deferred.ObjectKey, keyB, true, trackingFields)
                    == BridgeDeferredWaypointDecision.Preserve,
                "deferred WAYLOCR retry after an NPC switch must preserve the claim");
            Assert(BridgeDeferredWaypointClaim.DecideRetry(false, "WAYLOC", deferred.ObjectKey, keyA, false, trackingFields)
                    == BridgeDeferredWaypointDecision.Preserve,
                "deferred WAYLOC must be preserved when the waypoint editor is disabled");

            // Main's preserve path removes the deferred queue entry but leaves
            // the private claim file untouched outside the shared mailbox.
            Assert(BridgeDeferredWaypointClaim.RemoveFrom(deferredClaims, deferred.ClaimPath),
                "preserve path should remove the deferred queue entry");
            Assert(deferredClaims.Count == 0, "deferred queue must not retain a preserved claim");
            Assert(File.Exists(claimPath), "preserved claim file must remain on disk");
            Assert(File.ReadAllText(claimPath) == claimContent, "preserved claim file must remain unchanged");

            Assert(BridgeDeferredWaypointClaim.CreateForUnreadClaim(
                    claimPath, false, false, "OBJLOC", null, keyA) == null,
                "non-waypoint unread commands must not enter the waypoint queue");
            Assert(BridgeDeferredWaypointClaim.CreateForUnreadClaim(
                    claimPath, true, false, "WAYLOC", null, keyA) == null,
                "already-deferred waypoint retries must not be deferred again");
            Assert(BridgeDeferredWaypointClaim.CreateForUnreadClaim(
                    claimPath, false, true, "WAYLOC", null, keyA) == null,
                "deferred Main retries must not be deferred into the waypoint queue");
            Assert(BridgeRestoreBinding.IsDeferredWaypointObjectCompatible("OBJLOC", keyA, keyB),
                "non-waypoint compatibility must not depend on the waypoint object key");
            Assert(BridgeDeferredWaypointClaim.DecideRetry(true, "OBJLOC", keyA, keyB, false, validFields)
                    == BridgeDeferredWaypointDecision.Apply,
                "non-waypoint retry decisions must not be blocked by an NPC switch");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (Exception) { }
        }
    }

    private static void TestMainClaimAcknowledgesPresentedConsumption()
    {
        BridgeMailboxCoordinator mailbox = new BridgeMailboxCoordinator();
        mailbox.BeginRestorePresentation("pub-A");
        long before = mailbox.ConsumedVersion;
        Assert(BridgeRestoreBinding.ShouldAcknowledgeMainClaim(mailbox.AwaitingConsumption, mailbox.AwaitingPublicationKey, "pub-A"),
            "exact presented publication claimed by Main should be acknowledged");
        Assert(!BridgeRestoreBinding.ShouldAcknowledgeMainClaim(mailbox.AwaitingConsumption, mailbox.AwaitingPublicationKey, "pub-B"),
            "replacement publication must not acknowledge the presented consumption");
        Assert(mailbox.TryAcknowledgePresentedConsumption("pub-B") == false,
            "mismatched claim must not advance consumption version");
        Assert(mailbox.ConsumedVersion == before, "mismatch must keep consumed version unchanged");
        Assert(mailbox.TryAcknowledgePresentedConsumption("pub-A"),
            "exact presented claim by Main should complete presentation consumption");
        Assert(mailbox.ConsumedVersion == before + 1, "Main completion must advance consumed version");
        Assert(!mailbox.AwaitingConsumption, "Main completion must clear awaiting-consumption state");
    }

    private static void TestBypassScanStopsAtUnreadCandidate()
    {
        Assert(BridgeRestoreBinding.DecideBypassCandidate(true, false) == BridgeBypassCandidateAction.SelectMain,
            "readable Main candidate should be selected by the bypass scan");
        Assert(BridgeRestoreBinding.DecideBypassCandidate(false, true) == BridgeBypassCandidateAction.BlockOnUnread,
            "temporarily unread claim must block the bypass scan");
        Assert(BridgeRestoreBinding.DecideBypassCandidate(false, false) == BridgeBypassCandidateAction.Continue,
            "Secondary, Invalid and TerminallyRejected candidates must not block the bypass scan");
        Assert(BridgeRestoreBinding.DecideBypassCandidate(true, true) == BridgeBypassCandidateAction.BlockOnUnread,
            "an unreadable claim must block even before its kind is known");
        Assert(BridgeRestoreBinding.DecideBypassCandidate(true, true, false) == BridgeBypassCandidateAction.BlockOnUnread,
            "an unreadable claim without a confirmed-absence probe must still block");
        Assert(BridgeRestoreBinding.DecideBypassCandidate(false, true, false) == BridgeBypassCandidateAction.BlockOnUnread,
            "a probe error keeps an unreadable secondary candidate as a barrier");
        Assert(BridgeRestoreBinding.DecideBypassCandidate(false, true, true) == BridgeBypassCandidateAction.SkipMissing,
            "a ReadFailed candidate confirmed absent is skipped by the bypass scan");
        Assert(BridgeRestoreBinding.DecideBypassCandidate(true, true, true) == BridgeBypassCandidateAction.SkipMissing,
            "a confirmed-absent unread candidate is skipped instead of selected or blocked");
    }

    private static void TestPresentedReclaimIdentityFailureStaysPending()
    {
        Assert(BridgeRestoreBinding.ClassifyPresentedReclaim("backup-key", null) == BridgeReclaimOwnership.IdentityUnavailable,
            "reclaimed identity read failure must keep ownership comparison pending");
        Assert(BridgeRestoreBinding.ClassifyPresentedReclaim(null, "reclaim-key") == BridgeReclaimOwnership.IdentityUnavailable,
            "presented backup identity read failure must keep ownership comparison pending");
        Assert(BridgeRestoreBinding.ClassifyPresentedReclaim("backup-key", "backup-key") == BridgeReclaimOwnership.Exact,
            "matching identities should transfer presented ownership");
        Assert(BridgeRestoreBinding.ClassifyPresentedReclaim("backup-key", "other-key") == BridgeReclaimOwnership.NoMatch,
            "different identities should not transfer presented ownership");
    }

    private static void TestDefaultAllocatorCreationWaitsForMutexAndRecoversBackup()
    {
        string dir = Path.Combine(Path.GetTempPath(), "wb-allocator-overlap-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string allocatorPath = Path.Combine(dir, "ToEE World Builder.sar");
            string backupPath = SarcAllocator.GetBackupPath(allocatorPath);
            string defaultContent = "SARC=5729" + Environment.NewLine + "[END INTERNAL PATCH]" + Environment.NewLine;
            bool workerFinished = false;
            Exception threadError = null;
            using (Mutex held = new Mutex(false, SarcAllocator.MutexName))
            {
                bool lockTaken = false;
                try
                {
                    try { lockTaken = held.WaitOne(); }
                    catch (AbandonedMutexException) { lockTaken = true; }
                    Thread worker = new Thread(delegate()
                    {
                        try
                        {
                            SarcAllocator.EnsureDefaultAllocator(allocatorPath, defaultContent, null);
                            workerFinished = true;
                        }
                        catch (Exception ex)
                        {
                            threadError = ex;
                        }
                    });
                    worker.Start();
                    Thread.Sleep(200);
                    Assert(!workerFinished && !File.Exists(allocatorPath),
                        "startup default creation must wait for the allocator mutex");
                    // Simulate a concurrent ReplaceFile error 1177 while the worker
                    // is waiting: old allocator is at backup and target is missing.
                    File.WriteAllText(backupPath, "SARC=5731" + Environment.NewLine + "[END INTERNAL PATCH]" + Environment.NewLine);
                    if (lockTaken)
                    {
                        held.ReleaseMutex();
                        lockTaken = false;
                    }
                    worker.Join(5000);
                }
                finally
                {
                    if (lockTaken)
                        held.ReleaseMutex();
                }
            }
            Assert(threadError == null, "default allocator worker failed: " + (threadError == null ? "" : threadError.Message));
            Assert(workerFinished, "default allocator worker should finish after mutex release");
            Assert(File.Exists(allocatorPath), "allocator should exist after startup initialization");
            Assert(File.ReadAllText(allocatorPath).IndexOf("SARC=5731", StringComparison.Ordinal) >= 0,
                "startup must restore the pending allocator backup instead of creating SARC=5729");
            Assert(!File.Exists(backupPath), "restored backup should be consumed");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (Exception) { }
        }
    }

    private static void TestMergeMirrorPaths()
    {
        string dir = Path.Combine(Path.GetTempPath(), "wb-mirror-merge-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string installDir = Path.Combine(dir, "install");
            string dirA = Path.Combine(dir, "a");
            string dirB = Path.Combine(dir, "b");
            string dirC = Path.Combine(dir, "c");
            string dirEvil = Path.Combine(dir, "evil");
            Directory.CreateDirectory(installDir);
            Directory.CreateDirectory(dirA);
            Directory.CreateDirectory(dirB);
            Directory.CreateDirectory(dirC);
            Directory.CreateDirectory(dirEvil);
            File.WriteAllText(Path.Combine(dirB, "ToEE World Builder.exe"), "");
            File.WriteAllText(Path.Combine(dirC, "ToEE World Builder.exe"), "");
            string allocatorPath = Path.Combine(installDir, "ToEE World Builder.sar");
            string mirrorA = Path.Combine(dirA, "ToEE World Builder.sar");
            string mirrorB = Path.Combine(dirB, "ToEE World Builder.sar");
            string mirrorC = Path.Combine(dirC, "ToEE World Builder.sar");
            string evilMirror = Path.Combine(dirEvil, "ToEE World Builder.sar");
            string wrongNamedMirror = Path.Combine(dirC, "other.sar");
            string expectedA = Path.GetFullPath(mirrorA);
            string expectedB = Path.GetFullPath(mirrorB);
            string expectedC = Path.GetFullPath(mirrorC);

            ArrayList cached = new ArrayList();
            cached.Add("  " + mirrorA + "  ");
            cached.Add(allocatorPath);
            cached.Add(mirrorB);
            cached.Add(mirrorA.ToUpperInvariant());

            ArrayList registered = new ArrayList();
            registered.Add(Path.Combine(dirB, "TOEE WORLD BUILDER.SAR"));
            registered.Add(mirrorC);
            registered.Add(allocatorPath);
            registered.Add(evilMirror);
            registered.Add(wrongNamedMirror);
            registered.Add("");
            registered.Add(null);

            ArrayList merged = SarcAllocator.MergeMirrorPaths(cached, registered, allocatorPath);
            Assert(merged.Count == 3, "merge should exclude allocator, duplicates and unapproved registered mirrors, got " + merged.Count);
            Assert((string)merged[0] == expectedA, "merge should preserve cached order with normalized full paths");
            Assert((string)merged[1] == expectedB, "merge should dedupe case-insensitively");
            Assert((string)merged[2] == expectedC, "merge should append newly registered mirrors deterministically");
            Assert(SarcAllocator.MergeMirrorPaths(null, null, allocatorPath).Count == 0,
                "merging null lists should be empty");
            Assert(SarcAllocator.MergeMirrorPaths(registered, cached, allocatorPath).Count == 3,
                "merge should produce the same active set regardless of source order");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (Exception) { }
        }
    }

    private static void TestRegistryMirrorPathApproval()
    {
        string dir = Path.Combine(Path.GetTempPath(), "wb-mirror-approval-" + Guid.NewGuid().ToString("N"));
        string installDir = Path.Combine(dir, "install");
        string launchDir = Path.Combine(dir, "launch");
        string copyDir = Path.Combine(dir, "copy");
        string invalidDir = Path.Combine(dir, "invalid");
        string evilDir = Path.Combine(dir, "evil");
        string existingNoExeDir = Path.Combine(dir, "existing-no-exe");
        string unreadableDir = Path.Combine(dir, "unreadable");
        Directory.CreateDirectory(installDir);
        Directory.CreateDirectory(launchDir);
        Directory.CreateDirectory(copyDir);
        Directory.CreateDirectory(invalidDir);
        Directory.CreateDirectory(evilDir);
        Directory.CreateDirectory(existingNoExeDir);
        Directory.CreateDirectory(unreadableDir);
        try
        {
            string allocatorPath = Path.Combine(installDir, "ToEE World Builder.sar");
            File.WriteAllText(allocatorPath, "SARC=6000" + Environment.NewLine + "[END INTERNAL PATCH]" + Environment.NewLine);
            File.WriteAllText(Path.Combine(launchDir, "ToEE World Builder.exe"), "");
            File.WriteAllText(Path.Combine(copyDir, "ToEE World Builder.exe"), "");
            File.WriteAllText(Path.Combine(invalidDir, "ToEE World Builder.exe"), "");
            File.WriteAllText(Path.Combine(unreadableDir, "ToEE World Builder.exe"), "");
            string launchMirror = Path.Combine(launchDir, "ToEE World Builder.sar");
            string copyMirror = Path.Combine(copyDir, "ToEE World Builder.sar");
            File.WriteAllText(copyMirror, "SARC=6000" + Environment.NewLine + "[END INTERNAL PATCH]" + Environment.NewLine);
            string existingNoExeMirror = Path.Combine(existingNoExeDir, "ToEE World Builder.sar");
            File.WriteAllText(existingNoExeMirror, "SARC=6000" + Environment.NewLine + "[END INTERNAL PATCH]" + Environment.NewLine);
            string invalidMirror = Path.Combine(invalidDir, "ToEE World Builder.sar");
            File.WriteAllText(invalidMirror, "not a valid allocator");
            string unreadableMirror = Path.Combine(unreadableDir, "ToEE World Builder.sar");
            Directory.CreateDirectory(unreadableMirror);
            string wrongName = Path.Combine(launchDir, "other.sar");
            string evilMirror = Path.Combine(evilDir, "ToEE World Builder.sar");

            Assert(SarcAllocator.IsApprovedRegistryMirrorPath(launchMirror, allocatorPath),
                "absent mirror in a World Builder launch directory should be approved for recreation");
            Assert(SarcAllocator.IsApprovedRegistryMirrorPath(copyMirror, allocatorPath),
                "existing valid mirror copy in a World Builder directory should remain approved");
            Assert(!SarcAllocator.IsApprovedRegistryMirrorPath(evilMirror, allocatorPath),
                "absent mirror in an arbitrary directory must not be approved");
            Assert(!SarcAllocator.IsApprovedRegistryMirrorPath(existingNoExeMirror, allocatorPath),
                "existing valid allocator file outside a World Builder directory must be rejected");
            Assert(!SarcAllocator.IsApprovedRegistryMirrorPath(wrongName, allocatorPath),
                "registry mirror with a different filename must be rejected");
            Assert(!SarcAllocator.IsApprovedRegistryMirrorPath(invalidMirror, allocatorPath),
                "existing invalid registry target must be rejected even in an approved directory");
            Assert(!SarcAllocator.IsApprovedRegistryMirrorPath(allocatorPath, allocatorPath),
                "authoritative allocator path must not be a registry mirror");

            ArrayList registry = new ArrayList();
            registry.Add(evilMirror);
            registry.Add(launchMirror);
            registry.Add(copyMirror);
            registry.Add(wrongName);
            registry.Add(invalidMirror);
            registry.Add(allocatorPath);
            registry.Add(launchMirror.ToUpperInvariant());
            registry.Add("");
            registry.Add(null);
            ArrayList approved = SarcAllocator.FilterRegistryMirrorPaths(registry, allocatorPath);
            Assert(approved.Count == 2, "registry filter should retain only approved destinations, got " + approved.Count);
            Assert((string)approved[0] == Path.GetFullPath(launchMirror),
                "filter should accept the approved launch-directory mirror first");
            Assert((string)approved[1] == Path.GetFullPath(copyMirror),
                "filter should accept the existing mirror copy in a World Builder directory");
            Assert(SarcAllocator.FilterRegistryMirrorPaths(null, allocatorPath).Count == 0,
                "null registry should filter to an empty list");

            ArrayList missingExeRegistry = new ArrayList();
            missingExeRegistry.Add(existingNoExeMirror);
            bool missingExeThrew = false;
            try { SarcAllocator.FilterRegistryMirrorPaths(missingExeRegistry, allocatorPath); }
            catch (IOException) { missingExeThrew = true; }
            Assert(missingExeThrew,
                "previously registered mirror whose expected executable is missing must fail closed instead of being dropped");

            ArrayList unreadableRegistry = new ArrayList();
            unreadableRegistry.Add(unreadableMirror);
            bool unreadableThrew = false;
            try { SarcAllocator.FilterRegistryMirrorPaths(unreadableRegistry, allocatorPath); }
            catch (IOException) { unreadableThrew = true; }
            Assert(unreadableThrew,
                "registered mirror that cannot be read must fail closed instead of being dropped");

            // Merging registered mirrors must preserve InspectionFailed rather
            // than collapsing it to an unapproved entry that is silently skipped.
            bool mergeMissingExeThrew = false;
            try { SarcAllocator.MergeMirrorPaths(new ArrayList(), missingExeRegistry, allocatorPath); }
            catch (IOException) { mergeMissingExeThrew = true; }
            Assert(mergeMissingExeThrew,
                "merge must fail closed when a registered mirror's expected executable is missing");
            bool mergeUnreadableThrew = false;
            try { SarcAllocator.MergeMirrorPaths(new ArrayList(), unreadableRegistry, allocatorPath); }
            catch (IOException) { mergeUnreadableThrew = true; }
            Assert(mergeUnreadableThrew,
                "merge must fail closed when a registered mirror cannot be inspected");
            ArrayList rejectedRegistry = new ArrayList();
            rejectedRegistry.Add(evilMirror);
            rejectedRegistry.Add(wrongName);
            Assert(SarcAllocator.MergeMirrorPaths(new ArrayList(), rejectedRegistry, allocatorPath).Count == 0,
                "merge must still skip Rejected registered entries");
            ArrayList cachedUnverifiable = new ArrayList();
            cachedUnverifiable.Add(existingNoExeMirror);
            ArrayList cachedMerged = SarcAllocator.MergeMirrorPaths(cachedUnverifiable, new ArrayList(), allocatorPath);
            Assert(cachedMerged.Count == 1 && (string)cachedMerged[0] == Path.GetFullPath(existingNoExeMirror),
                "cached mirrors must keep existing behavior during merge");

            // Launch mirror admission must mirror registry admission at startup.
            Assert(SarcAllocator.IsAdmissibleLaunchMirror(launchMirror, allocatorPath, true),
                "launch mirror in a World Builder launch directory should be admissible");
            Assert(!SarcAllocator.IsAdmissibleLaunchMirror(launchMirror, allocatorPath, false),
                "launch mirror must not be admissible when launch and install directories match");
            Assert(!SarcAllocator.IsAdmissibleLaunchMirror(existingNoExeMirror, allocatorPath, true),
                "launch mirror in a directory without the executable must be skipped");
            Assert(!SarcAllocator.IsAdmissibleLaunchMirror(evilMirror, allocatorPath, true),
                "arbitrary-destination launch mirror must remain rejected");
            Assert(!SarcAllocator.IsAdmissibleLaunchMirror(wrongName, allocatorPath, true),
                "launch mirror with the wrong filename must remain rejected");
            Assert(!SarcAllocator.IsAdmissibleLaunchMirror(allocatorPath, allocatorPath, true),
                "authoritative allocator must never be admitted as a launch mirror");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (Exception) { }
        }
    }

    private static void TestNewlyRegisteredMirrorSnapshotSurvivesWriteFailure()
    {
        string dir = Path.Combine(Path.GetTempPath(), "wb-mirror-snapshot-" + Guid.NewGuid().ToString("N"));
        string installDir = Path.Combine(dir, "install");
        string launchDir = Path.Combine(dir, "launch");
        Directory.CreateDirectory(installDir);
        Directory.CreateDirectory(launchDir);
        try
        {
            string content6000 = "SARC=6000" + Environment.NewLine + "[END INTERNAL PATCH]" + Environment.NewLine;
            string content6005 = "SARC=6005" + Environment.NewLine + "[END INTERNAL PATCH]" + Environment.NewLine;
            string content6010 = "SARC=6010" + Environment.NewLine + "[END INTERNAL PATCH]" + Environment.NewLine;
            string allocatorPath = Path.Combine(installDir, "ToEE World Builder.sar");
            string newlyRegisteredMirror = Path.Combine(launchDir, "ToEE World Builder.sar");
            File.WriteAllText(allocatorPath, content6000);
            File.WriteAllText(newlyRegisteredMirror, content6000);
            Hashtable validated = new Hashtable(StringComparer.OrdinalIgnoreCase);

            // Both the authoritative allocator and the newly registered mirror
            // hold 6000 with no prior snapshot: the mirror is accepted.
            Assert(SarcAllocator.ClassifyMirrorState(validated, newlyRegisteredMirror, SarcAllocator.ReadAllocatorValue(allocatorPath), SarcAllocator.ReadAllocatorValue(newlyRegisteredMirror)) == SarcMirrorSyncState.UpToDate,
                "newly registered mirror matching authoritative value should be accepted");
            SarcAllocator.RecordValidatedMirrorValue(validated, newlyRegisteredMirror, 6000);

            // The allocator advances to 6005, then the mirror write fails before
            // replacement and the mirror still holds 6000.
            File.WriteAllText(allocatorPath, content6005);
            bool writeFailed = false;
            try
            {
                SarcAllocator.WriteMirrorAllocatorFile(newlyRegisteredMirror, content6005, Path.Combine(dir, "missing-temp-dir", "mirror.tmp"));
            }
            catch (IOException)
            {
                writeFailed = true;
            }
            Assert(writeFailed, "simulated missing temp directory should fail the mirror write");
            Assert(File.ReadAllText(newlyRegisteredMirror) == content6000,
                "failed mirror write must leave the mirror unchanged");
            Assert(SarcAllocator.ClassifyMirrorState(validated, newlyRegisteredMirror, SarcAllocator.ReadAllocatorValue(allocatorPath), SarcAllocator.ReadAllocatorValue(newlyRegisteredMirror)) == SarcMirrorSyncState.StaleValidated,
                "unchanged mirror after a failed write should be accepted as validated stale catch-up");
            Assert(SarcAllocator.ClassifyMirrorState(validated, newlyRegisteredMirror.ToUpperInvariant(), 6005, 6000) == SarcMirrorSyncState.StaleValidated,
                "recorded snapshot should be keyed by normalized path and looked up case-insensitively");

            // An independently changed mirror is still rejected.
            File.WriteAllText(newlyRegisteredMirror, content6010);
            Assert(SarcAllocator.ClassifyMirrorState(validated, newlyRegisteredMirror, 6005, SarcAllocator.ReadAllocatorValue(newlyRegisteredMirror)) == SarcMirrorSyncState.Divergent,
                "independently changed mirror must still be rejected as divergent");

            // After the next allocation catches up the mirror, the new value is
            // recorded and a later partial failure recovers the same way.
            File.WriteAllText(newlyRegisteredMirror, content6005);
            SarcAllocator.RecordValidatedMirrorValue(validated, newlyRegisteredMirror, 6005);
            Assert(SarcAllocator.ClassifyMirrorState(validated, newlyRegisteredMirror, SarcAllocator.ReadAllocatorValue(allocatorPath), SarcAllocator.ReadAllocatorValue(newlyRegisteredMirror)) == SarcMirrorSyncState.UpToDate,
                "caught-up mirror should match the authoritative allocator again");
            Assert(SarcAllocator.ClassifyMirrorState(validated, newlyRegisteredMirror, 6010, 6005) == SarcMirrorSyncState.StaleValidated,
                "catch-up write value should become the next stale snapshot");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (Exception) { }
        }
    }

    private static void TestPerMirrorPartialWriteRecoveryAndDivergence()
    {
        string dir = Path.Combine(Path.GetTempPath(), "wb-mirror-state-" + Guid.NewGuid().ToString("N"));
        string mirror1 = Path.Combine(dir, "one.sar");
        string mirror2 = Path.Combine(dir, "two.sar");
        string mirror3 = Path.Combine(dir, "three.sar");
        Hashtable validated = new Hashtable(StringComparer.OrdinalIgnoreCase);
        validated[mirror1] = (uint)5730;
        validated[mirror2] = (uint)5730;

        // Authoritative advances from 5730 to 5731; both mirrors hold their
        // validated stale value and may catch up.
        Assert(SarcAllocator.ClassifyMirrorState(validated, mirror1, 5731, 5730) == SarcMirrorSyncState.StaleValidated,
            "mirror 1 validated stale value should be catchable before the partial write");
        Assert(SarcAllocator.ClassifyMirrorState(validated, mirror2, 5731, 5730) == SarcMirrorSyncState.StaleValidated,
            "mirror 2 validated stale value should be catchable before the partial write");

        // Authoritative is written to 5731, mirror 1 write succeeds and is
        // recorded immediately, then mirror 2 write fails and stays at 5730.
        validated[mirror1] = (uint)5731;
        Assert(SarcAllocator.ClassifyMirrorState(validated, mirror1, 5732, 5731) == SarcMirrorSyncState.StaleValidated,
            "mirror 1 updated before the partial failure should catch up on the next attempt");
        Assert(SarcAllocator.ClassifyMirrorState(validated, mirror2, 5732, 5730) == SarcMirrorSyncState.StaleValidated,
            "mirror 2 untouched by the partial failure should still catch up on the next attempt");
        Assert(SarcAllocator.ClassifyMirrorState(validated, mirror2, 5732, 5735) == SarcMirrorSyncState.Divergent,
            "independently changed mirror must still be rejected");

        // A mirror with no recorded validated value may only match the
        // authoritative value.
        Assert(SarcAllocator.ClassifyMirrorState(validated, mirror3, 5732, 5732) == SarcMirrorSyncState.UpToDate,
            "unrecorded mirror matching authoritative value should be accepted");
        Assert(SarcAllocator.ClassifyMirrorState(validated, mirror3, 5732, 5733) == SarcMirrorSyncState.Divergent,
            "unrecorded mirror not matching authoritative value must be rejected");
        Assert(SarcAllocator.ClassifyMirrorState(validated, mirror1.ToUpperInvariant(), 5732, 5731) == SarcMirrorSyncState.StaleValidated,
            "validated values should be looked up case-insensitively by normalized path");
    }

    private static void TestClassifyMirrorValue()
    {
        Assert(SarcAllocator.ClassifyMirrorValue(5730, 5730, false, 0) == SarcMirrorSyncState.UpToDate,
            "matching mirror value should be up to date");
        Assert(SarcAllocator.ClassifyMirrorValue(5730, 5730, true, 5731) == SarcMirrorSyncState.UpToDate,
            "matching mirror value should be up to date regardless of snapshot");
        Assert(SarcAllocator.ClassifyMirrorValue(5731, 5730, true, 5730) == SarcMirrorSyncState.StaleValidated,
            "validated stale mirror should allow catch-up after the authoritative allocator advanced");
        Assert(SarcAllocator.ClassifyMirrorValue(5731, 5732, true, 5730) == SarcMirrorSyncState.Divergent,
            "mirror value differing from authoritative and snapshot must be divergent");
        Assert(SarcAllocator.ClassifyMirrorValue(5731, 5730, false, 5730) == SarcMirrorSyncState.Divergent,
            "mirror value without validated snapshot must be divergent");
    }

    private static void TestPresentedOccupantIdentityFailureStaysPresented()
    {
        Assert(BridgeRestoreBinding.ClassifyPresentedOccupant(true, null, false, "pub-A") == BridgePresentedOccupant.IdentityUnavailable,
            "unavailable presented identity must stay pending rather than look like a replacement");
        Assert(BridgeRestoreBinding.ClassifyPresentedOccupant(true, null, true, "pub-A") == BridgePresentedOccupant.Different,
            "terminally rejected presented occupant must be treated as a replaceable submission");
        Assert(BridgeRestoreBinding.ClassifyPresentedOccupant(true, "pub-A", false, "pub-A") == BridgePresentedOccupant.Matching,
            "matching presented identity should keep the presentation active");
        Assert(BridgeRestoreBinding.ClassifyPresentedOccupant(true, "pub-B", false, "pub-A") == BridgePresentedOccupant.Different,
            "a different publication identity is a replacement");
        Assert(BridgeRestoreBinding.ClassifyPresentedOccupant(false, null, false, "pub-A") == BridgePresentedOccupant.Absent,
            "a missing mailbox occupant is not a replacement");
    }

    private static void TestDeliveryClaimIdentityFailureIsRetryable()
    {
        Assert(BridgeRestoreBinding.ClassifyDeliveryClaim("pub-A", null, false) == BridgeDeliveryClaim.IdentityUnavailable,
            "unavailable post-move identity must not be treated as a replacement");
        Assert(BridgeRestoreBinding.ClassifyDeliveryClaim("pub-A", null, true) == BridgeDeliveryClaim.Replacement,
            "terminally rejected post-move identity must not be retried as a presentation match");
        Assert(BridgeRestoreBinding.ClassifyDeliveryClaim("pub-A", "pub-A", false) == BridgeDeliveryClaim.PresentedMatch,
            "matching post-move identity must acknowledge the presented claim");
        Assert(BridgeRestoreBinding.ClassifyDeliveryClaim("pub-A", "pub-B", false) == BridgeDeliveryClaim.Replacement,
            "a different post-move identity is a replacement");
        Assert(BridgeRestoreBinding.ClassifyDeliveryClaim(null, null, false) == BridgeDeliveryClaim.Replacement,
            "without an awaiting presentation key there is nothing to retry as presented");
    }

    private static void TestUnverifiedDeliveryClaimCorrelatesWithBackup()
    {
        Assert(BridgeRestoreBinding.ClassifyUnverifiedDeliveryClaim("pub-A", true, true, "pub-A", false) == BridgeUnverifiedClaimResolution.DuplicateOfBackup,
            "a readable alias of the retained backup must not be queued twice");
        Assert(BridgeRestoreBinding.ClassifyUnverifiedDeliveryClaim("pub-A", false, true, "pub-A", false) == BridgeUnverifiedClaimResolution.PresentedOriginal,
            "without a backup the readable presented publication should be restored");
        Assert(BridgeRestoreBinding.ClassifyUnverifiedDeliveryClaim("pub-A", true, true, "pub-B", false) == BridgeUnverifiedClaimResolution.Replacement,
            "a distinct replacement must be preserved separately from the retained backup");
        Assert(BridgeRestoreBinding.ClassifyUnverifiedDeliveryClaim("pub-A", true, true, null, false) == BridgeUnverifiedClaimResolution.Unavailable,
            "unreadable identity must stay tracked for retry");
        Assert(BridgeRestoreBinding.ClassifyUnverifiedDeliveryClaim("pub-A", true, true, null, true) == BridgeUnverifiedClaimResolution.TerminalRejected,
            "terminally rejected identity should flow to normal invalid-claim handling");
        Assert(BridgeRestoreBinding.ClassifyUnverifiedDeliveryClaim("pub-A", true, false, null, false) == BridgeUnverifiedClaimResolution.Missing,
            "a disappeared claim is resolved as missing");
    }

    private static void TestDefaultAllocatorValidationRejectsMalformedExistingTarget()
    {
        string dir = Path.Combine(Path.GetTempPath(), "toee-wb-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string allocatorPath = Path.Combine(dir, "ToEE World Builder.sar");
            string malformed = "SARC=not-a-number" + Environment.NewLine;
            File.WriteAllText(allocatorPath, malformed);
            string defaultContent = "SARC=5729" + Environment.NewLine + "[END INTERNAL PATCH]" + Environment.NewLine;
            bool threw = false;
            try
            {
                SarcAllocator.EnsureDefaultAllocator(allocatorPath, defaultContent, delegate(string path, out string validationError)
                {
                    validationError = null;
                    string text = File.ReadAllText(path);
                    if (text.IndexOf("SARC=5729", StringComparison.Ordinal) >= 0 || text.IndexOf("SARC=5731", StringComparison.Ordinal) >= 0)
                        return true;
                    validationError = "malformed allocator";
                    return false;
                });
            }
            catch (IOException)
            {
                threw = true;
            }
            Assert(threw, "existing malformed allocator must stop default allocator initialization");
            Assert(File.ReadAllText(allocatorPath) == malformed, "malformed existing allocator must be left unmodified");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (Exception) { }
        }
    }

    private static void TestProbeFileExists()
    {
        string dir = Path.Combine(Path.GetTempPath(), "wb-allocator-probe-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string existing = Path.Combine(dir, "ToEE World Builder.sar");
            File.WriteAllText(existing, "SARC=5729");
            string error;
            Assert(SarcAllocator.ProbeFileExists(existing, out error), "existing allocator file should be detected");
            Assert(error == null, "existing file probe should not report an error");
            string missing = Path.Combine(dir, "missing.sar");
            Assert(!SarcAllocator.ProbeFileExists(missing, out error), "missing allocator file should not be detected");
            Assert(error == null, "missing file probe should not report an error");
            Assert(!SarcAllocator.ProbeFileExists(null, out error), "null path probe should not report existence");
            Assert(error != null, "non-missing probe failure should report an error");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (Exception) { }
        }
    }

    private static void TestReadAllocatorValue()
    {
        string dir = Path.Combine(Path.GetTempPath(), "wb-allocator-read-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string path = Path.Combine(dir, "ToEE World Builder.sar");
            File.WriteAllText(path,
                "// comment" + Environment.NewLine +
                Environment.NewLine +
                "SARC=5730" + Environment.NewLine +
                "[END INTERNAL PATCH]" + Environment.NewLine);
            Assert(SarcAllocator.ReadAllocatorValue(path) == 5730, "reader should return the SARC value");

            File.WriteAllText(path, "SARC=5730" + Environment.NewLine);
            bool threw = false;
            try { SarcAllocator.ReadAllocatorValue(path); }
            catch (IOException) { threw = true; }
            Assert(threw, "missing end marker must throw");

            File.WriteAllText(path, "OTHER=1" + Environment.NewLine + "[END INTERNAL PATCH]" + Environment.NewLine);
            threw = false;
            try { SarcAllocator.ReadAllocatorValue(path); }
            catch (IOException) { threw = true; }
            Assert(threw, "missing SARC entry must throw");

            File.WriteAllText(path, "SARC=not-a-number" + Environment.NewLine + "[END INTERNAL PATCH]" + Environment.NewLine);
            threw = false;
            try { SarcAllocator.ReadAllocatorValue(path); }
            catch (IOException) { threw = true; }
            Assert(threw, "malformed allocator value must throw");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (Exception) { }
        }
    }

    private static void TestWriteMirrorAllocatorFile()
    {
        string dir = Path.Combine(Path.GetTempPath(), "wb-allocator-mirror-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string mirror = Path.Combine(dir, "ToEE World Builder.sar");
            string temp = Path.Combine(dir, "mirror.tmp");
            string first = "SARC=5730" + Environment.NewLine + "[END INTERNAL PATCH]" + Environment.NewLine;
            SarcAllocator.WriteMirrorAllocatorFile(mirror, first, temp);
            Assert(File.Exists(mirror), "mirror should be created when missing");
            Assert(File.ReadAllText(mirror) == first, "mirror should contain the first content");
            Assert(!File.Exists(temp), "mirror temp should be consumed after create");

            string second = "SARC=5731" + Environment.NewLine + "[END INTERNAL PATCH]" + Environment.NewLine;
            SarcAllocator.WriteMirrorAllocatorFile(mirror, second, temp);
            Assert(File.ReadAllText(mirror) == second, "mirror should be replaced when present");
            Assert(!File.Exists(temp), "mirror temp should be consumed after replace");

            string directoryTarget = Path.Combine(dir, "mirror-dir");
            Directory.CreateDirectory(directoryTarget);
            string failTemp = Path.Combine(dir, "mirror-fail.tmp");
            bool threw = false;
            try { SarcAllocator.WriteMirrorAllocatorFile(directoryTarget, first, failTemp); }
            catch (IOException) { threw = true; }
            Assert(threw, "mirror write failure should throw");
            Assert(!File.Exists(failTemp), "failed mirror write should clean temp");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (Exception) { }
        }
    }

    private static void TestSynchronizeAllocatorMirror()
    {
        string dir = Path.Combine(Path.GetTempPath(), "wb-allocator-sync-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string mirror = Path.Combine(dir, "ToEE World Builder.sar");
            string temp = Path.Combine(dir, "sync.tmp");
            string expected = "SARC=5730" + Environment.NewLine + "[END INTERNAL PATCH]" + Environment.NewLine;
            string replacement = "SARC=5731" + Environment.NewLine + "[END INTERNAL PATCH]" + Environment.NewLine;
            File.WriteAllText(mirror, expected);
            using (FileStream guard = SarcAllocator.OpenMirrorReadGuard(mirror))
            {
                Assert(guard != null, "mirror guard helper should open an existing mirror");
                Assert(File.ReadAllText(mirror) == expected, "guarded mirror should remain readable");
            }
            bool guardThrew = false;
            try { SarcAllocator.OpenMirrorReadGuard(Path.Combine(dir, "missing-guard.sar")); }
            catch (IOException) { guardThrew = true; }
            Assert(guardThrew, "mirror guard helper should fail closed when the mirror is missing");
            SarcAllocator.SynchronizeAllocatorMirror(mirror, expected, replacement, temp);
            Assert(File.ReadAllText(mirror) == replacement, "matching snapshot should update mirror");
            Assert(!File.Exists(temp), "sync temp should be consumed");

            string staleExpected = "SARC=5729" + Environment.NewLine + "[END INTERNAL PATCH]" + Environment.NewLine;
            bool threw = false;
            try { SarcAllocator.SynchronizeAllocatorMirror(mirror, staleExpected, expected, temp); }
            catch (IOException) { threw = true; }
            Assert(threw, "changed mirror snapshot should throw");
            Assert(File.ReadAllText(mirror) == replacement, "changed mirror must be left unchanged");
            Assert(!File.Exists(temp), "failed sync should not leave temp");

            string missing = Path.Combine(dir, "missing.sar");
            threw = false;
            try { SarcAllocator.SynchronizeAllocatorMirror(missing, expected, replacement, temp); }
            catch (IOException) { threw = true; }
            Assert(threw, "missing mirror snapshot should throw");
            Assert(!File.Exists(missing), "missing mirror must not be created on snapshot mismatch");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (Exception) { }
        }
    }

    private static void TestMirrorRegistry()
    {
        string dir = Path.Combine(Path.GetTempPath(), "wb-allocator-registry-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string allocatorPath = Path.Combine(dir, "ToEE World Builder.sar");
            string registryPath = SarcAllocator.GetMirrorRegistryPath(allocatorPath);
            Assert(Path.GetDirectoryName(registryPath) == dir, "registry path should be a sibling of the allocator");
            Assert(Path.GetFileName(registryPath) == ".toee-wb-sar.mirrors", "registry path should use the fixed sibling name");

            string firstMirror = Path.Combine(dir, "A.sar");
            string secondMirror = Path.Combine(dir, "b.sar");
            ArrayList parsed = SarcAllocator.ParseMirrorPaths("  " + firstMirror + "  " + Environment.NewLine + Environment.NewLine + "  " + secondMirror + Environment.NewLine + firstMirror.ToUpperInvariant() + Environment.NewLine);
            Assert(parsed.Count == 2, "parser should skip blanks and dedupe case-insensitively");
            Assert((string)parsed[0] == firstMirror, "parser should trim paths and preserve order");
            Assert((string)parsed[1] == secondMirror, "parser should preserve the first occurrence of duplicates");

            string formatted = SarcAllocator.FormatMirrorPaths(parsed);
            Assert(formatted == firstMirror + Environment.NewLine + secondMirror,
                "formatter should join normalized paths with the platform newline");
            ArrayList roundTrip = SarcAllocator.ParseMirrorPaths(formatted);
            Assert(roundTrip.Count == parsed.Count && (string)roundTrip[0] == firstMirror && (string)roundTrip[1] == secondMirror,
                "parse/format round-trip should preserve mirror paths");

            ArrayList messy = new ArrayList();
            messy.Add("  " + firstMirror + "  ");
            messy.Add("");
            messy.Add(firstMirror.ToUpperInvariant());
            messy.Add(secondMirror);
            Assert(SarcAllocator.FormatMirrorPaths(messy) == firstMirror + Environment.NewLine + secondMirror,
                "formatter should trim, skip blanks and dedupe case-insensitively");
            Assert(SarcAllocator.FormatMirrorPaths(null) == "", "null mirror list should format to an empty string");
            Assert(SarcAllocator.FormatMirrorPaths(new ArrayList()) == "", "empty mirror list should format to an empty string");

            string error;
            Assert(!SarcAllocator.ProbeFileExists(registryPath, out error) && error == null, "registry should start missing");
            Assert(SarcAllocator.ReadMirrorRegistry(registryPath).Count == 0, "missing registry should read as empty");

            SarcAllocator.WriteMirrorRegistry(registryPath, parsed);
            ArrayList loaded = SarcAllocator.ReadMirrorRegistry(registryPath);
            Assert(loaded.Count == 2 && (string)loaded[0] == firstMirror && (string)loaded[1] == secondMirror,
                "written registry should read back the mirror paths");

            ArrayList updated = new ArrayList();
            string thirdMirror = Path.Combine(dir, "c.sar");
            updated.Add(thirdMirror);
            SarcAllocator.WriteMirrorRegistry(registryPath, updated);
            loaded = SarcAllocator.ReadMirrorRegistry(registryPath);
            Assert(loaded.Count == 1 && (string)loaded[0] == thirdMirror, "registry update should replace prior entries");

            SarcAllocator.WriteMirrorRegistry(registryPath, new ArrayList());
            Assert(!File.Exists(registryPath), "writing an empty registry should delete the existing file");
            Assert(SarcAllocator.ReadMirrorRegistry(registryPath).Count == 0, "deleted registry should read as empty");

            string directoryPath = Path.Combine(dir, "registry-dir");
            Directory.CreateDirectory(directoryPath);
            bool threw = false;
            try { SarcAllocator.ReadMirrorRegistry(directoryPath); }
            catch (IOException) { threw = true; }
            Assert(threw, "unreadable registry path should throw IOException");
            threw = false;
            try { SarcAllocator.WriteMirrorRegistry(directoryPath, updated); }
            catch (IOException) { threw = true; }
            Assert(threw, "unwritable registry path should throw IOException");

            // Missing registry with a pending backup must fail closed instead of
            // returning an empty first-run registry that loses registrations.
            string backupPath = SarcAllocator.GetMirrorRegistryBackupPath(allocatorPath);
            Assert(Path.GetDirectoryName(backupPath) == dir, "registry backup should be a sibling of the allocator");
            Assert(backupPath != registryPath, "registry backup must not collide with the registry");
            Assert(!File.Exists(backupPath), "successful registry writes must not leave a backup");
            File.WriteAllText(backupPath, firstMirror + Environment.NewLine);
            threw = false;
            try { SarcAllocator.ReadMirrorRegistry(registryPath); }
            catch (IOException) { threw = true; }
            Assert(threw, "missing registry with a pending backup must throw IOException");
            File.Delete(backupPath);
            Assert(SarcAllocator.ReadMirrorRegistry(registryPath).Count == 0,
                "missing registry without a backup is first-run initialization");

            // A failed replacement that leaves the previous file at the backup
            // location must restore it to the registry path and clean the temp.
            SarcAllocator.WriteMirrorRegistry(registryPath, parsed);
            string backupAfterWrite = SarcAllocator.GetMirrorRegistryBackupPath(allocatorPath);
            bool injected = false;
            threw = false;
            try
            {
                SarcAllocator.WriteMirrorRegistry(registryPath, updated, delegate(string source, string destination, string backup)
                {
                    File.Move(destination, backup);
                    if (File.Exists(source))
                        File.Delete(source);
                    injected = true;
                    throw new IOException("simulated registry replace failure");
                });
            }
            catch (IOException) { threw = true; }
            Assert(injected, "registry replacement failure must be injected");
            Assert(threw, "registry replacement failure must throw IOException");
            Assert(File.Exists(registryPath), "registry backup must be restored to the registry path");
            ArrayList restored = SarcAllocator.ReadMirrorRegistry(registryPath);
            Assert(restored.Count == 2 && (string)restored[0] == firstMirror,
                "restored registry must preserve the previous registrations");
            Assert(!File.Exists(backupAfterWrite), "restored registry backup should be consumed");
            string tempPath = Path.Combine(dir, ".toee-wb-sar-mirrors.tmp");
            Assert(!File.Exists(tempPath), "failed registry replacement must clean the temp file");

            // A stale backup next to a missing registry blocks creation.
            File.Delete(registryPath);
            File.WriteAllText(backupAfterWrite, firstMirror + Environment.NewLine);
            threw = false;
            try { SarcAllocator.WriteMirrorRegistry(registryPath, updated); }
            catch (IOException) { threw = true; }
            Assert(threw, "creating a registry over a stale backup must throw IOException");
            File.Delete(backupAfterWrite);

            // Clearing the registry must remove a stale backup before deleting
            // the current file; if the backup cannot be removed the current
            // file must stay intact so reads do not fail closed.
            SarcAllocator.WriteMirrorRegistry(registryPath, parsed);
            Directory.CreateDirectory(backupAfterWrite);
            File.WriteAllText(Path.Combine(backupAfterWrite, "busy"), "busy");
            threw = false;
            try { SarcAllocator.WriteMirrorRegistry(registryPath, new ArrayList()); }
            catch (IOException) { threw = true; }
            Assert(threw, "clearing a registry with an unremovable stale backup must throw IOException");
            Assert(File.Exists(registryPath), "failed backup removal must leave the current registry intact");
            Assert(SarcAllocator.ReadMirrorRegistry(registryPath).Count == 2,
                "failed backup removal must keep the registry readable");
            Directory.Delete(backupAfterWrite, true);
            SarcAllocator.WriteMirrorRegistry(registryPath, new ArrayList());
            Assert(!File.Exists(registryPath), "clearing the registry should delete it once the backup is gone");
            Assert(!File.Exists(backupAfterWrite), "clearing the registry must not leave a backup");
            SarcAllocator.WriteMirrorRegistry(registryPath, parsed);
            File.WriteAllText(backupAfterWrite, "stale backup");
            SarcAllocator.WriteMirrorRegistry(registryPath, new ArrayList());
            Assert(!File.Exists(registryPath), "clearing the registry should remove the current file");
            Assert(!File.Exists(backupAfterWrite), "clearing the registry should remove the stale backup first");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (Exception) { }
        }
    }

    private static void TestFileIdentityHelper()
    {
        Assert(Helper.TryReadFileIdentityKey(null) == null, "null path should have no identity");
        Assert(Helper.TryReadFileIdentityKey("") == null, "empty path should have no identity");

        string dir = Path.Combine(Path.GetTempPath(), "toee-identity-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string missingPath = Path.Combine(dir, "missing.sec");
            Assert(Helper.TryReadFileIdentityKey(missingPath) == null, "missing file should have no identity");

            string firstPath = Path.Combine(dir, "first.sec");
            string secondPath = Path.Combine(dir, "second.sec");
            File.WriteAllText(firstPath, "alpha");
            File.WriteAllText(secondPath, "beta");

            if (Environment.OSVersion.Platform == PlatformID.Win32NT)
            {
                string first = Helper.TryReadFileIdentityKey(firstPath);
                Assert(first != null, "existing file should have an identity on Windows");
                Assert(first.Length > 0, "identity should not be empty");
                Assert(Helper.TryReadFileIdentityKey(firstPath) == first, "unchanged file should keep the same identity");
                string second = Helper.TryReadFileIdentityKey(secondPath);
                Assert(second != null && second != first, "different files should have different identities");
                File.AppendAllText(firstPath, "more");
                string changed = Helper.TryReadFileIdentityKey(firstPath);
                Assert(changed != null && changed != first, "appending bytes should change the identity");
            }
            // Positive identity assertions require the Win32 file handle metadata
            // and are intentionally skipped on non-Windows test hosts.
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (Exception) { }
        }
    }


    private static void TestClaimPathCreationEncodesOwnerProcessId()
    {
        string dir = Path.Combine(Path.GetTempPath(), "wb-claim-path-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string mailboxPath = Path.Combine(dir, "wb200_il.lri");
            string claimPath = BridgeClaimRecovery.CreateClaimPath(mailboxPath);
            string pidHex = System.Diagnostics.Process.GetCurrentProcess().Id.ToString("X");
            string claimName = Path.GetFileName(claimPath);
            Assert(Path.GetDirectoryName(claimPath) == Path.GetFullPath(dir),
                "new claim paths should be siblings of the mailbox");
            Assert(claimName.EndsWith(".claim", StringComparison.OrdinalIgnoreCase),
                "new claim paths should retain the .claim extension");
            Assert(claimName.StartsWith(pidHex + "-", StringComparison.OrdinalIgnoreCase),
                "new claim filenames should encode the owning World Builder process id");
            Assert(!File.Exists(claimPath), "claim path allocation should not create the file");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (Exception) { }
        }
    }

    private static string CreateExactLengthTempDirectory(string prefix, int length)
    {
        string candidate = Path.Combine(Path.GetFullPath(Path.GetTempPath()), prefix + Guid.NewGuid().ToString("N"));
        if (candidate.Length >= length)
            throw new InvalidOperationException("temporary path is too long for the requested length");
        candidate += new string('x', length - candidate.Length);
        Directory.CreateDirectory(candidate);
        return candidate;
    }

    private static bool IsHexString(string value)
    {
        if (string.IsNullOrEmpty(value))
            return false;
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            bool isHex = (c >= '0' && c <= '9')
                || (c >= 'a' && c <= 'f')
                || (c >= 'A' && c <= 'F');
            if (!isHex)
                return false;
        }
        return true;
    }

    private static void TestClaimPathFallsBackToLegacyWhenRandomBudgetIsTight()
    {
        const int maxPathLength = 259;
        string pidHex = System.Diagnostics.Process.GetCurrentProcess().Id.ToString("X");
        // Leave one random hex character short of the minimum budget for the PID prefix.
        int tightTokenBudget = pidHex.Length + 1 + 3;
        // Leave exactly the minimum budget (PID prefix plus four random hex characters).
        int fittingTokenBudget = pidHex.Length + 1 + 4;
        string tightDir = null;
        string fittingDir = null;
        try
        {
            tightDir = CreateExactLengthTempDirectory("wb-claim-tight-",
                maxPathLength - 1 - (tightTokenBudget + BridgeClaimRecovery.ClaimExtension.Length));
            string tightMailbox = Path.Combine(tightDir, "wb200_il.lri");
            string tightClaim = BridgeClaimRecovery.CreateClaimPath(tightMailbox);
            string tightName = Path.GetFileName(tightClaim);
            string tightToken = tightName.Substring(0, tightName.Length - BridgeClaimRecovery.ClaimExtension.Length);
            Assert(Path.GetDirectoryName(tightClaim) == Path.GetFullPath(tightDir),
                "fallback claim paths should be siblings of the mailbox");
            Assert(tightName.EndsWith(BridgeClaimRecovery.ClaimExtension, StringComparison.OrdinalIgnoreCase),
                "fallback claim paths should retain the .claim extension");
            Assert(tightToken.IndexOf('-') < 0,
                "tight path budgets should fall back to a legacy token-only claim filename");
            Assert(IsHexString(tightToken),
                "legacy fallback claim tokens should be hex");
            Assert(tightToken.Length >= 1 && tightToken.Length <= tightTokenBudget,
                "legacy fallback claim tokens should fit the remaining token budget");
            Assert(tightClaim.Length <= maxPathLength,
                "fallback claim paths should stay within the legacy path budget");
            Assert(!File.Exists(tightClaim), "claim path allocation should not create the file");

            fittingDir = CreateExactLengthTempDirectory("wb-claim-fit-",
                maxPathLength - 1 - (fittingTokenBudget + BridgeClaimRecovery.ClaimExtension.Length));
            string fittingMailbox = Path.Combine(fittingDir, "wb200_il.lri");
            string fittingClaim = BridgeClaimRecovery.CreateClaimPath(fittingMailbox);
            string fittingName = Path.GetFileName(fittingClaim);
            string fittingToken = fittingName.Substring(0, fittingName.Length - BridgeClaimRecovery.ClaimExtension.Length);
            Assert(fittingName.StartsWith(pidHex + "-", StringComparison.OrdinalIgnoreCase),
                "paths with the minimum random budget should still encode the owning process id");
            string randomPart = fittingToken.Substring(pidHex.Length + 1);
            Assert(IsHexString(randomPart) && randomPart.Length >= 4,
                "PID-prefixed claim names should retain at least four random hex characters");
            Assert(fittingToken.Length <= fittingTokenBudget,
                "PID-prefixed claim tokens should fit the remaining token budget");
            Assert(fittingClaim.Length <= maxPathLength,
                "PID-prefixed claim paths should stay within the legacy path budget");
        }
        finally
        {
            if (tightDir != null)
            {
                try { Directory.Delete(tightDir, true); } catch (Exception) { }
            }
            if (fittingDir != null)
            {
                try { Directory.Delete(fittingDir, true); } catch (Exception) { }
            }
        }
    }

    private static void TestFindOrphanedClaimFiles()
    {
        string dir = Path.Combine(Path.GetTempPath(), "wb-claim-scan-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string currentPidHex = System.Diagnostics.Process.GetCurrentProcess().Id.ToString("X");
            string currentClaim = Path.Combine(dir, currentPidHex + "-aaaa0001.claim");
            string liveClaim = Path.Combine(dir, "12345-bbbb0002.CLAIM");
            string deadClaim = Path.Combine(dir, "6FFFFFF0-cccc0003.claim");
            string probeErrorClaim = Path.Combine(dir, "22222-dddd0004.claim");
            string legacyClaim = Path.Combine(dir, "DEADBEEF.CLAIM");
            string unrelatedName = Path.Combine(dir, "notes.claim");
            string unrelatedDash = Path.Combine(dir, "notpid-zzzz.claim");
            File.WriteAllText(currentClaim, "DAYLOC 1 2 3");
            File.WriteAllText(liveClaim, "DAYLOC 4 5 6");
            File.WriteAllText(deadClaim, "PNDLOC 7 8 9");
            File.WriteAllText(probeErrorClaim, "PNDLOC 10 11");
            File.WriteAllText(legacyClaim, "DAYLOC 12 13 14");
            File.WriteAllText(unrelatedName, "ignore");
            File.WriteAllText(unrelatedDash, "ignore");
            File.WriteAllText(Path.Combine(dir, "mailbox.lri"), "DAYLOC 9 9 9");
            File.WriteAllText(Path.Combine(dir, "other.claim.tmp"), "ignore");
            string subDir = Path.Combine(dir, "sub");
            Directory.CreateDirectory(subDir);
            File.WriteAllText(Path.Combine(subDir, "nested.claim"), "ignore");
            Directory.CreateDirectory(Path.Combine(dir, "dir.claim"));

            int livePid = 0x12345;
            int probeErrorPid = 0x22222;
            BridgeClaimOwnerProbe ownerProbe = delegate(int processId, out string probeError)
            {
                probeError = null;
                if (processId == livePid)
                    return BridgeClaimOwnerStatus.Live;
                if (processId == probeErrorPid)
                {
                    probeError = "probe denied";
                    return BridgeClaimOwnerStatus.Indeterminate;
                }
                return BridgeClaimOwnerStatus.Dead;
            };
            bool legacySkipped = false;
            bool legacyProbeFailed = false;
            BridgeClaimLegacyProcessProbe legacyProbe = delegate(out bool anotherRunning, out string probeError)
            {
                probeError = null;
                if (legacyProbeFailed)
                {
                    anotherRunning = false;
                    probeError = "legacy probe failed";
                    return false;
                }
                anotherRunning = legacySkipped;
                return true;
            };

            string error;
            string mailboxPath = Path.Combine(dir, "mailbox.lri");
            ArrayList claims = BridgeClaimRecovery.FindOrphanedClaimFiles(mailboxPath, ownerProbe, legacyProbe, out error);
            Assert(error == null, "valid directory scan should not report an error:" + error);
            Assert(claims.Count == 2, "scan should find only abandoned generated claims, got " + claims.Count);
            Assert((string)claims[0] == deadClaim, "dead-owner claim should sort before the legacy token");
            Assert((string)claims[1] == legacyClaim, "legacy token-only claim should be flagged when no other World Builder process is running");

            ArrayList again = BridgeClaimRecovery.FindOrphanedClaimFiles(mailboxPath, ownerProbe, legacyProbe, out error);
            Assert(again.Count == claims.Count && (string)again[0] == (string)claims[0] && (string)again[1] == (string)claims[1],
                "repeated scans should return the same deterministic order");

            legacySkipped = true;
            ArrayList liveLegacy = BridgeClaimRecovery.FindOrphanedClaimFiles(mailboxPath, ownerProbe, legacyProbe, out error);
            Assert(error == null && liveLegacy.Count == 1 && (string)liveLegacy[0] == deadClaim,
                "legacy claims should be skipped when another same-name World Builder process is running");

            legacySkipped = false;
            legacyProbeFailed = true;
            ArrayList failedLegacy = BridgeClaimRecovery.FindOrphanedClaimFiles(mailboxPath, ownerProbe, legacyProbe, out error);
            Assert(error == null && failedLegacy.Count == 1 && (string)failedLegacy[0] == deadClaim,
                "legacy probe failure must fail safely without flagging the legacy claim");
            legacyProbeFailed = false;

            string missingDir = Path.Combine(dir, "missing");
            ArrayList missing = BridgeClaimRecovery.FindOrphanedClaimFiles(Path.Combine(missingDir, "mailbox.lri"), ownerProbe, legacyProbe, out error);
            Assert(error == null, "missing mailbox directory should not report an error");
            Assert(missing.Count == 0, "missing mailbox directory should have no orphaned claims");

            ArrayList invalid = BridgeClaimRecovery.FindOrphanedClaimFiles(null, ownerProbe, legacyProbe, out error);
            Assert(error != null, "missing mailbox path should report an inspection error");
            Assert(invalid.Count == 0, "failed scan should return an empty list");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (Exception) { }
        }
    }

    private static void TestCopyFallbackPresentationRetainsRecoveryUntilAck()
    {
        string dir = Path.Combine(Path.GetTempPath(), "wb-copy-fallback-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string backup = Path.Combine(dir, "recovery.claim");
            string mailbox = Path.Combine(dir, "wb200_il.lri");
            string original = "DAYLOC 1 2 3";
            File.WriteAllText(backup, original);
            File.Copy(backup, mailbox);
            string backupKey = "fh:00000001:00000001:00000001:100:12:" + original;
            string presentedKey = "fh:00000001:00000002:00000003:100:12:" + original;
            string otherKey = "fh:00000001:00000004:00000005:100:12:PNDLOC 9 9 9";

            Assert(BridgeRestoreBinding.ArePublicationContentsEquivalent(backupKey, presentedKey),
                "copied presentation should correlate with its recovery backup by content");
            Assert(!BridgeRestoreBinding.ArePublicationContentsEquivalent(backupKey, otherKey),
                "a different command must not correlate with the recovery backup");
            Assert(File.Exists(backup) && File.ReadAllText(backup) == original,
                "copy fallback presentation must retain the recovery backup");
            Assert(!BridgeRestoreBinding.ShouldDeletePresentedBackup(true, false, false, false),
                "unacknowledged copy presentation must not delete its recovery backup");
            Assert(!BridgeRestoreBinding.ShouldDeletePresentedBackup(true, true, false, true),
                "kept presented claim must not delete its recovery backup");
            Assert(BridgeRestoreBinding.ShouldDeletePresentedBackup(true, true, false, false),
                "acknowledged consumption should permit recovery backup cleanup");
            if (BridgeRestoreBinding.ShouldDeletePresentedBackup(true, true, false, false))
                File.Delete(backup);
            Assert(!File.Exists(backup), "ack cleanup should remove the recovery backup");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (Exception) { }
        }
    }

    private static void TestCopyFallbackReplacementRePresentsRecovery()
    {
        string dir = Path.Combine(Path.GetTempPath(), "wb-copy-replace-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string backup = Path.Combine(dir, "recovery.claim");
            string mailbox = Path.Combine(dir, "wb200_il.lri");
            string original = "DAYLOC 1 2 3";
            string replacement = "PNDLOC 9 9 9";
            File.WriteAllText(backup, original);
            File.Copy(backup, mailbox);
            string backupKey = "fh:00000001:00000001:00000001:100:12:" + original;
            string presentedKey = "fh:00000001:00000002:00000003:100:12:" + original;
            string replacementKey = "fh:00000001:00000006:00000007:100:12:" + replacement;

            Assert(BridgeRestoreBinding.ArePublicationContentsEquivalent(backupKey, presentedKey),
                "copy fallback backup and presented copy should correlate by content");
            Assert(BridgeRestoreBinding.ClassifyPresentedOccupant(true, replacementKey, false, presentedKey) == BridgePresentedOccupant.Different,
                "a replacement publication should be classified as different from the presented copy");
            Assert(File.Exists(backup) && File.ReadAllText(backup) == original,
                "replacement must not consume the recovery backup");
            File.WriteAllText(mailbox, replacement);
            Assert(File.ReadAllText(mailbox) == replacement, "replacement should occupy the mailbox");
            Assert(File.Exists(backup), "recovery backup should still be available to requeue the original");
            File.Copy(backup, mailbox, true);
            Assert(File.ReadAllText(mailbox) == original,
                "re-presenting from the recovery copy should restore the original command");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (Exception) { }
        }
    }

    private static void TestCopyFallbackReclaimMatchesPresentedCopyIdentity()
    {
        string backupKey = "fh:00000001:00000001:00000001:100:12:DAYLOC 1 2 3";
        string presentedKey = "fh:00000001:00000002:00000003:100:12:DAYLOC 1 2 3";
        string otherKey = "fh:00000001:00000004:00000005:100:12:DAYLOC 4 5 6";
        Assert(BridgeRestoreBinding.ClassifyPresentedReclaim(presentedKey, backupKey, true, backupKey, presentedKey) == BridgeReclaimOwnership.Exact,
            "reclaim of the presented copy should match despite a different physical backup key");
        Assert(BridgeRestoreBinding.ClassifyPresentedReclaim(presentedKey, backupKey, true, backupKey, backupKey) == BridgeReclaimOwnership.NoMatch,
            "the private backup key itself is not the presented reclaim");
        Assert(BridgeRestoreBinding.ClassifyPresentedReclaim(presentedKey, backupKey, true, otherKey, presentedKey) == BridgeReclaimOwnership.NoMatch,
            "a changed recovery backup must prevent exact reclaim transfer");
        Assert(BridgeRestoreBinding.ClassifyPresentedReclaim(presentedKey, backupKey, false, backupKey, presentedKey) == BridgeReclaimOwnership.NoMatch,
            "a missing recovery backup must not transfer presented ownership");
        Assert(BridgeRestoreBinding.ClassifyPresentedReclaim(presentedKey, backupKey, true, null, presentedKey) == BridgeReclaimOwnership.IdentityUnavailable,
            "unreadable recovery backup identity must keep ownership pending");
        Assert(BridgeRestoreBinding.ClassifyPresentedReclaim(presentedKey, backupKey, true, backupKey, otherKey) == BridgeReclaimOwnership.NoMatch,
            "a different reclaimed publication must not match the presented copy");
        Assert(BridgeRestoreBinding.ShouldDeletePresentedBackup(true, false, true, false),
            "verified reclaim ownership transfer should permit recovery backup cleanup");
    }

    private static void TestCopiedPresentationAliasKeepsLogicalTargetBinding()
    {
        BridgePublicationTracker tracker = new BridgePublicationTracker();
        string originalKey = "fh:00000001:00000010:00000010:100:12:PNDLOC 1 2";
        string copyKey = "fh:00000001:00000020:00000020:100:12:PNDLOC 1 2";
        string otherKey = "fh:00000001:00000030:00000030:100:12:PNDLOC 1 2";
        string bound;

        Assert(tracker.TryBind(originalKey, "document-A", out bound), "original publication should bind to document A");
        Assert(Helper.RegisterCopiedBridgePublication(originalKey, copyKey),
            "verified copied presentation should register an alias to the original claim");
        Assert(BridgePublicationAliases.Resolve(copyKey) == originalKey,
            "copied key should resolve to the original logical publication identity");
        Assert(Helper.ResolveBridgePublicationIdentity(copyKey) == originalKey,
            "Helper resolver should follow the registered alias");

        // Copy presentation resolves to the same logical binding and keeps target A.
        Assert(tracker.TryBind(BridgePublicationAliases.Resolve(copyKey), "document-A", out bound) && bound == "document-A",
            "copy presentation should resolve to the original binding for target A");
        Assert(!tracker.TryBind(BridgePublicationAliases.Resolve(copyKey), "document-B", out bound) && bound == "document-A",
            "copy presentation must refuse binding to target B");
        Assert(tracker.Count == 1, "copy alias must not create a second tracker binding");

        // A distinct publication with identical text is not aliased.
        Assert(BridgePublicationAliases.Resolve(otherKey) == otherKey,
            "distinct publication with identical text must not alias the copied presentation");
        Assert(tracker.TryBind(otherKey, "document-B", out bound) && bound == "document-B",
            "distinct publication with identical text must bind independently to target B");
        Assert(tracker.Count == 2, "distinct same-text publication should keep its own binding");

        // Reclaim/re-copy chain resolves to the original logical identity.
        string recopiedKey = "fh:00000001:00000040:00000040:100:12:PNDLOC 1 2";
        Assert(Helper.RegisterCopiedBridgePublication(copyKey, recopiedKey),
            "re-copy of a copied presentation should register its alias");
        Assert(BridgePublicationAliases.Resolve(recopiedKey) == originalKey,
            "re-copy chain must resolve to the original logical publication identity");

        // Conflicting registration must fail rather than overwrite.
        Assert(!BridgePublicationAliases.RegisterCopy(otherKey, copyKey),
            "conflicting alias registration must be refused");
        Assert(BridgePublicationAliases.Resolve(copyKey) == originalKey,
            "refused alias registration must not overwrite the existing mapping");
        Assert(!BridgePublicationAliases.RegisterCopy(originalKey, originalKey),
            "equal keys must be ignored by registration");
        Assert(!BridgePublicationAliases.RegisterCopy("", copyKey),
            "empty source key must be ignored by registration");
        Assert(!BridgePublicationAliases.RegisterCopy(originalKey, null),
            "null copy key must be ignored by registration");
    }

    private static void TestMirrorValidatedValuesSidecar()
    {
        string dir = Path.Combine(Path.GetTempPath(), "wb-mirror-values-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string allocatorPath = Path.Combine(dir, "ToEE World Builder.sar");
            string sidecarPath = SarcAllocator.GetMirrorValidatedValuesPath(allocatorPath);
            Assert(Path.GetDirectoryName(sidecarPath) == dir, "mirror value list should be a sibling of the allocator");
            Assert(Path.GetFileName(sidecarPath) == ".toee-wb-sar.mirror-values", "mirror value list should use the fixed sibling name");

            Hashtable missing = SarcAllocator.ReadMirrorValidatedValues(allocatorPath);
            Assert(missing != null && missing.Count == 0, "missing mirror value list should read as empty");

            string firstMirror = Path.Combine(dir, "A.sar");
            string secondMirror = Path.Combine(dir, "b.sar");
            string formatted = SarcAllocator.FormatMirrorValidatedValues(BuildMirrorValues(firstMirror, 6000, secondMirror, 5730));
            string tab = ((char)9).ToString();
            Assert(formatted == "6000" + tab + firstMirror + Environment.NewLine + "5730" + tab + secondMirror,
                "formatter should emit sorted value/path entries separated by newlines");
            Assert(SarcAllocator.FormatMirrorValidatedValues(null) == "", "null mirror values should format to empty");
            Assert(SarcAllocator.FormatMirrorValidatedValues(new Hashtable()) == "", "empty mirror values should format to empty");

            string nl = Environment.NewLine;
            string messy = nl + nl + " 6000 " + tab + " " + firstMirror + " " + nl + "5730" + tab + secondMirror + nl + "6001" + tab + firstMirror.ToUpperInvariant() + nl + nl;
            Hashtable parsed = SarcAllocator.ParseMirrorValidatedValues(messy);
            Assert(parsed.Count == 2, "parser should ignore blanks and dedupe paths case-insensitively");
            Assert(Convert.ToUInt32(parsed[firstMirror]) == 6001, "duplicate path should keep the last value");
            Assert(Convert.ToUInt32(parsed[secondMirror.ToUpperInvariant()]) == 5730, "parser keys should be normalized and case-insensitive");

            Hashtable values = BuildMirrorValues(firstMirror, 6000, secondMirror, 5730);
            values[""] = (uint)1;
            values["   "] = (uint)2;
            SarcAllocator.WriteMirrorValidatedValues(allocatorPath, values);
            Hashtable loaded = SarcAllocator.ReadMirrorValidatedValues(allocatorPath);
            Assert(loaded.Count == 2, "written mirror value list should round-trip only valid entries");
            Assert(Convert.ToUInt32(loaded[firstMirror]) == 6000 && Convert.ToUInt32(loaded[secondMirror]) == 5730,
                "round-tripped mirror value list should preserve values");

            Assert(Path.GetDirectoryName(SarcAllocator.GetMirrorValidatedValuesPath(Path.Combine(dir, "nested-name-that-is-fine.sar"))) == dir,
                "sidecar path should resolve next to the allocator");
            File.WriteAllText(sidecarPath, "not-a-number" + tab + firstMirror + Environment.NewLine);
            bool threw = false;
            try { SarcAllocator.ReadMirrorValidatedValues(allocatorPath); }
            catch (IOException) { threw = true; }
            Assert(threw, "malformed mirror value line should throw IOException");
            File.WriteAllText(sidecarPath, firstMirror + Environment.NewLine);
            threw = false;
            try { SarcAllocator.ReadMirrorValidatedValues(allocatorPath); }
            catch (IOException) { threw = true; }
            Assert(threw, "line without value/path separator should throw IOException");

            File.Delete(sidecarPath);
            Directory.CreateDirectory(sidecarPath);
            threw = false;
            try { SarcAllocator.ReadMirrorValidatedValues(allocatorPath); }
            catch (IOException) { threw = true; }
            Assert(threw, "directory mirror value list path should throw IOException on read");
            threw = false;
            try { SarcAllocator.WriteMirrorValidatedValues(allocatorPath, BuildMirrorValues(firstMirror, 6000)); }
            catch (IOException) { threw = true; }
            Assert(threw, "writing to a directory mirror value list path should throw IOException");
            Directory.Delete(sidecarPath, true);

            string sidecarBackupPath = SarcAllocator.GetMirrorValidatedValuesBackupPath(allocatorPath);
            SarcAllocator.WriteMirrorValidatedValues(allocatorPath, BuildMirrorValues(firstMirror, 6000));
            Assert(File.Exists(sidecarPath), "writing mirror values should create the sidecar");
            Assert(!File.Exists(sidecarBackupPath), "successful sidecar writes must not leave a backup");
            File.Delete(sidecarPath);
            File.WriteAllText(sidecarBackupPath, GetMirrorValueLine(firstMirror, 6000));
            threw = false;
            try { SarcAllocator.WriteMirrorValidatedValues(allocatorPath, BuildMirrorValues(firstMirror, 6001)); }
            catch (IOException) { threw = true; }
            Assert(threw, "creating a sidecar over a stale backup must fail closed");
            Assert(!File.Exists(sidecarPath), "stale backup failure must not create the sidecar");
            File.Delete(sidecarBackupPath);
            SarcAllocator.WriteMirrorValidatedValues(allocatorPath, BuildMirrorValues(firstMirror, 6000));
            SarcAllocator.WriteMirrorValidatedValues(allocatorPath, new Hashtable());
            Assert(!File.Exists(sidecarPath), "writing an empty mirror value list should delete the sidecar");
            SarcAllocator.WriteMirrorValidatedValues(allocatorPath, new Hashtable());
            Assert(!File.Exists(sidecarPath), "removing a missing mirror value list should be a no-op");

            // Sidecar uses the same recoverable backup pattern: a missing sidecar
            // with a pending backup must fail closed rather than read as empty.
            string sidecarBackup = SarcAllocator.GetMirrorValidatedValuesBackupPath(allocatorPath);
            Assert(Path.GetDirectoryName(sidecarBackup) == dir, "mirror value backup should be a sibling of the allocator");
            File.WriteAllText(sidecarBackup, GetMirrorValueLine(firstMirror, 6000));
            threw = false;
            try { SarcAllocator.ReadMirrorValidatedValues(allocatorPath); }
            catch (IOException) { threw = true; }
            Assert(threw, "missing mirror value list with a pending backup must throw IOException");
            File.Delete(sidecarBackup);
            Assert(SarcAllocator.ReadMirrorValidatedValues(allocatorPath).Count == 0,
                "missing mirror value list without a backup should read as empty");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (Exception) { }
        }
    }

    private static void TestMergeMirrorValidatedValuesPrecedence()
    {
        string dir = Path.Combine(Path.GetTempPath(), "wb-mirror-merge-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string firstMirror = Path.Combine(dir, "One.sar");
            string secondMirror = Path.Combine(dir, "Two.sar");
            string thirdMirror = Path.Combine(dir, "Three.sar");
            Hashtable local = new Hashtable(StringComparer.OrdinalIgnoreCase);
            local[firstMirror] = (uint)100;
            local[secondMirror] = (uint)200;
            Hashtable persisted = new Hashtable(StringComparer.OrdinalIgnoreCase);
            persisted[firstMirror.ToUpperInvariant()] = (uint)101;
            persisted[thirdMirror] = (uint)300;

            Hashtable merged = SarcAllocator.MergeMirrorValidatedValues(local, persisted);
            Assert(merged.Count == 3, "merge should contain local and persisted entries");
            Assert(Convert.ToUInt32(merged[firstMirror]) == 101, "persisted value should override the local default");
            Assert(Convert.ToUInt32(merged[secondMirror]) == 200, "local default should remain when persisted lacks the key");
            Assert(Convert.ToUInt32(merged[thirdMirror]) == 300, "persisted-only entry should be merged");
            Assert(Convert.ToUInt32(merged[firstMirror.ToUpperInvariant()]) == 101, "merged keys should be case-insensitive");
            Assert(Convert.ToUInt32(local[firstMirror]) == 100, "merge must not mutate local defaults");
            Assert(Convert.ToUInt32(persisted[firstMirror.ToUpperInvariant()]) == 101, "merge must not mutate persisted values");
            Assert(SarcAllocator.MergeMirrorValidatedValues(local, null).Count == 2, "null persisted map should keep local defaults");
            Assert(SarcAllocator.MergeMirrorValidatedValues(null, persisted).Count == 2, "null local map should keep persisted values");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (Exception) { }
        }
    }

    private static void TestPersistedMirrorSnapshotSurvivesAcrossSessions()
    {
        string dir = Path.Combine(Path.GetTempPath(), "wb-mirror-session-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string allocatorPath = Path.Combine(dir, "ToEE World Builder.sar");
            string mirrorPath = Path.Combine(dir, "mirror", "ToEE World Builder.sar");
            Directory.CreateDirectory(Path.GetDirectoryName(mirrorPath));
            File.WriteAllText(allocatorPath, "SARC=6000" + Environment.NewLine + "[END INTERNAL PATCH]" + Environment.NewLine);
            File.WriteAllText(mirrorPath, "SARC=6000" + Environment.NewLine + "[END INTERNAL PATCH]" + Environment.NewLine);

            // Session B: fresh local snapshot, accepts and records the mirror value,
            // persists the sidecar, then advances the allocator while the mirror write fails.
            Hashtable sessionBLocal = new Hashtable(StringComparer.OrdinalIgnoreCase);
            sessionBLocal[mirrorPath] = (uint)6000;
            Hashtable sessionBValidated = SarcAllocator.MergeMirrorValidatedValues(sessionBLocal, SarcAllocator.ReadMirrorValidatedValues(allocatorPath));
            uint mirrorValue = SarcAllocator.ReadAllocatorValue(mirrorPath);
            Assert(SarcAllocator.ClassifyMirrorState(sessionBValidated, mirrorPath, SarcAllocator.ReadAllocatorValue(allocatorPath), mirrorValue) == SarcMirrorSyncState.UpToDate,
                "session B should accept a mirror matching the authoritative value");
            SarcAllocator.RecordValidatedMirrorValue(sessionBValidated, mirrorPath, mirrorValue);
            SarcAllocator.WriteMirrorValidatedValues(allocatorPath, sessionBValidated);
            File.WriteAllText(allocatorPath, "SARC=6010" + Environment.NewLine + "[END INTERNAL PATCH]" + Environment.NewLine);
            bool writeFailed = false;
            try
            {
                SarcAllocator.WriteMirrorAllocatorFile(mirrorPath, "SARC=6010" + Environment.NewLine + "[END INTERNAL PATCH]" + Environment.NewLine, Path.Combine(dir, "missing-temp-dir", "mirror.tmp"));
            }
            catch (IOException) { writeFailed = true; }
            Assert(writeFailed, "simulated mirror write failure should throw");
            Assert(SarcAllocator.ReadAllocatorValue(mirrorPath) == 6000, "failed mirror write should leave the mirror unchanged");

            // Session A: fresh local snapshot at the advanced allocator value, reads
            // shared state and must recognize the stale mirror as validated.
            Hashtable sessionALocal = new Hashtable(StringComparer.OrdinalIgnoreCase);
            sessionALocal[mirrorPath] = (uint)6010;
            Hashtable sessionAValidated = SarcAllocator.MergeMirrorValidatedValues(sessionALocal, SarcAllocator.ReadMirrorValidatedValues(allocatorPath));
            Assert(SarcAllocator.ClassifyMirrorState(sessionAValidated, mirrorPath, 6010, 6000) == SarcMirrorSyncState.StaleValidated,
                "another session should classify the failed mirror write as validated stale");
            Assert(SarcAllocator.ClassifyMirrorState(sessionAValidated, mirrorPath, 6010, 6015) == SarcMirrorSyncState.Divergent,
                "an independently changed mirror must still be classified as divergent");
            Assert(SarcAllocator.ClassifyMirrorState(sessionAValidated, mirrorPath, 6010, 6010) == SarcMirrorSyncState.UpToDate,
                "a caught-up mirror should remain up to date");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (Exception) { }
        }
    }

    private static string GetMirrorValueLine(string mirrorPath, uint value)
    {
        return value.ToString() + ((char)9).ToString() + mirrorPath + Environment.NewLine;
    }

    private static Hashtable BuildMirrorValues(string firstPath, uint firstValue, params object[] rest)
    {
        Hashtable values = new Hashtable(StringComparer.OrdinalIgnoreCase);
        values[firstPath] = firstValue;
        for (int i = 0; i + 1 < rest.Length; i += 2)
            values[(string)rest[i]] = Convert.ToUInt32(rest[i + 1]);
        return values;
    }

    public static int Main()
    {
        TestClaimPathCreationEncodesOwnerProcessId();
        TestClaimPathFallsBackToLegacyWhenRandomBudgetIsTight();
        TestFindOrphanedClaimFiles();
        TestCopyFallbackPresentationRetainsRecoveryUntilAck();
        TestCopyFallbackReplacementRePresentsRecovery();
        TestCopyFallbackReclaimMatchesPresentedCopyIdentity();
        TestFileIdentityHelper();
        TestMirrorRegistry();
        TestMirrorValidatedValuesSidecar();
        TestMergeMirrorValidatedValuesPrecedence();
        TestPersistedMirrorSnapshotSurvivesAcrossSessions();
        TestAllocatorAuthoritativePathAndWrap();
        TestProbeFileExists();
        TestReadAllocatorValue();
        TestWriteMirrorAllocatorFile();
        TestSynchronizeAllocatorMirror();
        TestPreservationRejectsSameTextReplacement();
        TestIdenticalQueuedPublicationsKeepSeparateBindings();
        TestPreservedRestoredCommandHoldsFreshCommandBehindQueue();
        TestPermitRequiresPresentedPublicationIdentity();
        TestPreservationPathAcknowledgesAndHoldsFreshCommand();
        TestIdentityFailureDoesNotBindOrProcess();
        TestWaypointRestoreKeepsClaimObjectKeyWithoutHardLink();
        TestReplacementRestoreRetainsClaimObjectKeyOrRejectsUnestablished();
        TestUnreadDeferralRetainsRestoreObjectKey();
        TestUnreadWaypointClaimDeferredThenPreservedAfterNpcSwitch();
        TestMainClaimAcknowledgesPresentedConsumption();
        TestBypassScanStopsAtUnreadCandidate();
        TestPresentedReclaimIdentityFailureStaysPending();
        TestPresentedOccupantIdentityFailureStaysPresented();
        TestDeliveryClaimIdentityFailureIsRetryable();
        TestUnverifiedDeliveryClaimCorrelatesWithBackup();
        TestAllocatorBackupRestoredAfterReplaceFailure();
        TestDefaultAllocatorCreationWaitsForMutexAndRecoversBackup();
        TestMergeMirrorPaths();
        TestRegistryMirrorPathApproval();
        TestPerMirrorPartialWriteRecoveryAndDivergence();
        TestNewlyRegisteredMirrorSnapshotSurvivesWriteFailure();
        TestClassifyMirrorValue();
        TestCopiedPresentationAliasKeepsLogicalTargetBinding();
        TestDefaultAllocatorValidationRejectsMalformedExistingTarget();
        Console.WriteLine("BridgePublicationTracker tests passed");
        return 0;
    }
}
