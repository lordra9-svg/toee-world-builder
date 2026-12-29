using System;
using System.Collections;
using System.IO;

namespace ToEE_World_Builder
{
    // Tracks the editor target bound to each physical Bridge publication.
    // The key must identify the publication instance, not its message text, so
    // two queued commands with identical text keep independent target bindings.
    public class BridgePublicationTracker
    {
        private Hashtable bindings = new Hashtable(StringComparer.Ordinal);

        public bool TryBind(string publicationKey, string targetKey, out string boundTarget)
        {
            boundTarget = null;
            if (string.IsNullOrEmpty(publicationKey) || string.IsNullOrEmpty(targetKey))
                return false;
            boundTarget = bindings[publicationKey] as string;
            if (boundTarget == null)
            {
                bindings[publicationKey] = targetKey;
                boundTarget = targetKey;
                return true;
            }
            return string.Equals(boundTarget, targetKey, StringComparison.Ordinal);
        }

        public void Remove(string publicationKey)
        {
            if (publicationKey != null)
                bindings.Remove(publicationKey);
        }

        public void Clear()
        {
            bindings.Clear();
        }

        public int Count
        {
            get { return bindings.Count; }
        }
    }

    // Maps the physical publication key of a verified copied presentation to
    // the logical identity of the original private Bridge claim. Resolving a
    // key follows the canonical logical identity so reclaim and re-copy chains
    // keep the same binding target. Thread-safe because editors and Main share
    // the in-process resolver.
    public static class BridgePublicationAliases
    {
        private static readonly object syncRoot = new object();
        private static readonly Hashtable aliases = new Hashtable(StringComparer.Ordinal);

        public static string Resolve(string physicalPublicationKey)
        {
            if (string.IsNullOrEmpty(physicalPublicationKey))
                return physicalPublicationKey;
            lock (syncRoot)
            {
                return ResolveUnlocked(physicalPublicationKey);
            }
        }

        private static string ResolveUnlocked(string physicalPublicationKey)
        {
            string current = physicalPublicationKey;
            int remaining = aliases.Count + 1;
            while (remaining-- > 0)
            {
                string next = aliases[current] as string;
                if (string.IsNullOrEmpty(next) || string.Equals(next, current, StringComparison.Ordinal))
                    return current;
                current = next;
            }
            return current;
        }

        public static bool RegisterCopy(string sourcePhysicalKey, string copyPhysicalKey)
        {
            if (string.IsNullOrEmpty(sourcePhysicalKey) || string.IsNullOrEmpty(copyPhysicalKey))
                return false;
            if (string.Equals(sourcePhysicalKey, copyPhysicalKey, StringComparison.Ordinal))
                return false;
            lock (syncRoot)
            {
                string logicalIdentity = ResolveUnlocked(sourcePhysicalKey);
                if (string.Equals(logicalIdentity, copyPhysicalKey, StringComparison.Ordinal))
                    return false;
                string existing = aliases[copyPhysicalKey] as string;
                if (existing != null)
                    return string.Equals(existing, logicalIdentity, StringComparison.Ordinal);
                aliases[copyPhysicalKey] = logicalIdentity;
                return true;
            }
        }
    }

    // Coordinates Main's restore queue with secondary editors. A fresh public
    // publication may only be consumed when no older restore is pending, or
    // when it is the exact physical publication Main just presented.
    public class BridgeMailboxCoordinator
    {
        private int pendingRestoreCount = 0;
        private bool awaitingConsumption = false;
        private string awaitingPublicationKey = null;
        private string awaitingRecipient = null;
        private long consumedVersion = 0;
        private Hashtable activeRecipients = new Hashtable(StringComparer.OrdinalIgnoreCase);

        public void SetRecipientActive(string recipient, bool active)
        {
            if (string.IsNullOrEmpty(recipient))
                return;
            if (active)
                activeRecipients[recipient] = true;
            else
                activeRecipients.Remove(recipient);
        }

        public bool IsRecipientActive(string recipient)
        {
            if (string.IsNullOrEmpty(recipient) || string.Equals(recipient, "MAIN", StringComparison.OrdinalIgnoreCase))
                return true;
            return activeRecipients.ContainsKey(recipient);
        }

        public int PendingRestoreCount
        {
            get { return pendingRestoreCount; }
            set { pendingRestoreCount = value; }
        }

        public long ConsumedVersion
        {
            get { return consumedVersion; }
        }

        public bool AwaitingConsumption
        {
            get { return awaitingConsumption; }
        }

        public string AwaitingPublicationKey
        {
            get { return awaitingPublicationKey; }
        }

        public string AwaitingRecipient
        {
            get { return awaitingRecipient; }
        }

        public void BeginRestorePresentation(string publicationKey)
        {
            BeginRestorePresentation(publicationKey, null);
        }

        public void BeginRestorePresentation(string publicationKey, string recipient)
        {
            awaitingConsumption = true;
            awaitingPublicationKey = publicationKey;
            awaitingRecipient = recipient;
        }

        public void ClearPresentation()
        {
            awaitingConsumption = false;
            awaitingPublicationKey = null;
            awaitingRecipient = null;
        }

        public void AcknowledgeConsumption()
        {
            consumedVersion++;
            awaitingConsumption = false;
            awaitingPublicationKey = null;
            awaitingRecipient = null;
        }

        public bool TryAcknowledgePresentedConsumption(string publicationKey)
        {
            if (!awaitingConsumption || string.IsNullOrEmpty(awaitingPublicationKey)
                || string.IsNullOrEmpty(publicationKey)
                || !string.Equals(awaitingPublicationKey, publicationKey, StringComparison.Ordinal))
                return false;
            AcknowledgeConsumption();
            return true;
        }

        public bool CanSecondaryEditorPoll(string currentPublicationKey)
        {
            if (awaitingConsumption && awaitingPublicationKey != null)
                return currentPublicationKey != null
                    && string.Equals(awaitingPublicationKey, currentPublicationKey, StringComparison.Ordinal);
            if (pendingRestoreCount == 0)
                return true;
            return false;
        }
    }

    public enum BridgeReclaimOwnership
    {
        NoMatch,
        Exact,
        IdentityUnavailable
    }

    public enum BridgePresentedOccupant
    {
        Absent,
        Matching,
        IdentityUnavailable,
        Different
    }

    public enum BridgeDeliveryClaim
    {
        PresentedMatch,
        Replacement,
        IdentityUnavailable
    }

    public enum BridgeUnverifiedClaimResolution
    {
        Missing,
        Unavailable,
        DuplicateOfBackup,
        PresentedOriginal,
        Replacement,
        TerminalRejected
    }

    public enum BridgeBypassCandidateAction
    {
        Continue,
        SelectMain,
        BlockOnUnread,
        // Only for a ReadFailed candidate the filesystem confirms is absent:
        // drop it from the queue and keep scanning instead of blocking.
        SkipMissing
    }

    // Carries claim-time waypoint bindings through Main's presented-restore
    // lifecycle, including the hard-link fallback path.
    public static class BridgeRestoreBinding
    {
        public static BridgeDeliveryClaim ClassifyDeliveryClaim(string expectedKey, string claimedKey, bool terminalRejected)
        {
            if (string.IsNullOrEmpty(expectedKey))
                return BridgeDeliveryClaim.Replacement;
            if (claimedKey == null)
                return terminalRejected ? BridgeDeliveryClaim.Replacement : BridgeDeliveryClaim.IdentityUnavailable;
            if (string.Equals(claimedKey, expectedKey, StringComparison.Ordinal))
                return BridgeDeliveryClaim.PresentedMatch;
            return BridgeDeliveryClaim.Replacement;
        }

        public static BridgeUnverifiedClaimResolution ClassifyUnverifiedDeliveryClaim(string expectedKey, bool backupExists, bool claimExists, string claimKey, bool terminalRejected)
        {
            if (!claimExists)
                return BridgeUnverifiedClaimResolution.Missing;
            if (claimKey == null)
                return terminalRejected ? BridgeUnverifiedClaimResolution.TerminalRejected : BridgeUnverifiedClaimResolution.Unavailable;
            if (!string.IsNullOrEmpty(expectedKey) && string.Equals(claimKey, expectedKey, StringComparison.Ordinal))
                return backupExists ? BridgeUnverifiedClaimResolution.DuplicateOfBackup : BridgeUnverifiedClaimResolution.PresentedOriginal;
            return BridgeUnverifiedClaimResolution.Replacement;
        }

        // Decides how Main's bypass scan treats a later queued claim when the
        // oldest claim targets an inactive secondary editor. A temporarily
        // unreadable claim is an ordering barrier; terminally invalid claims
        // (Invalid/TerminallyRejected) and Secondary claims may be skipped.
        public static BridgeBypassCandidateAction DecideBypassCandidate(bool isMain, bool isUnverifiableRead)
        {
            return DecideBypassCandidate(isMain, isUnverifiableRead, false);
        }

        // Same decision with the confirmed-absence probe result for a claim
        // whose read failed. Only a probe that confirmed absence (missing with
        // no probe error) lets the scan drop the entry; an unconfirmed read
        // failure (probe error or existing-but-unreadable) stays a barrier.
        public static BridgeBypassCandidateAction DecideBypassCandidate(bool isMain, bool isUnverifiableRead, bool confirmedAbsent)
        {
            if (isUnverifiableRead)
                return confirmedAbsent ? BridgeBypassCandidateAction.SkipMissing : BridgeBypassCandidateAction.BlockOnUnread;
            if (isMain)
                return BridgeBypassCandidateAction.SelectMain;
            return BridgeBypassCandidateAction.Continue;
        }

        public static BridgePresentedOccupant ClassifyPresentedOccupant(bool mailboxExists, string currentKey, bool terminalRejected, string expectedKey)
        {
            if (!mailboxExists)
                return BridgePresentedOccupant.Absent;
            if (currentKey == null)
                return terminalRejected ? BridgePresentedOccupant.Different : BridgePresentedOccupant.IdentityUnavailable;
            if (!string.IsNullOrEmpty(expectedKey) && string.Equals(currentKey, expectedKey, StringComparison.Ordinal))
                return BridgePresentedOccupant.Matching;
            return BridgePresentedOccupant.Different;
        }

        public const string UnestablishedWaypointObjectKey = "!unestablished";

        public static string ResolveReplacementObjectKey(string claimTimeObjectKey)
        {
            return string.IsNullOrEmpty(claimTimeObjectKey) ? UnestablishedWaypointObjectKey : claimTimeObjectKey;
        }

        public static string ResolvePresentationObjectKey(string pendingObjectKey, bool keptPrivateClaim)
        {
            return pendingObjectKey;
        }

        public static string ResolveDeferredObjectKey(string restoreObjectKey, string currentObjectKey)
        {
            return string.IsNullOrEmpty(restoreObjectKey) ? currentObjectKey : restoreObjectKey;
        }

        public static bool IsWaypointCommand(string command)
        {
            return command == "WAYLOC" || command == "WAYLOCR";
        }

        public static bool IsRestoredWaypointCompatible(string command, string restoreObjectKey, string currentObjectKey)
        {
            if (!IsWaypointCommand(command))
                return true;
            if (string.IsNullOrEmpty(restoreObjectKey))
                return true;
            return string.Equals(restoreObjectKey, currentObjectKey, StringComparison.Ordinal);
        }

        public static bool IsDeferredWaypointObjectCompatible(string command, string deferredObjectKey, string currentObjectKey)
        {
            if (!IsWaypointCommand(command))
                return true;
            return string.Equals(deferredObjectKey, currentObjectKey, StringComparison.Ordinal);
        }

        public delegate bool BridgeClaimLineReader(string claimPath, out string line);

        // Production claim-line reader. The overload with an injected reader
        // lets tests drive the same failure handling without relying on OS
        // file permissions.
        public static bool TryReadClaimLine(string claimPath, out string line)
        {
            return TryReadClaimLine(claimPath, null, out line);
        }

        public static bool TryReadClaimLine(string claimPath, BridgeClaimLineReader reader, out string line)
        {
            line = "";
            try
            {
                if (reader == null)
                {
                    using (StreamReader sr = new StreamReader(claimPath))
                        line = sr.ReadLine();
                    return true;
                }
                string injectedLine;
                if (!reader(claimPath, out injectedLine))
                {
                    line = "";
                    return false;
                }
                line = injectedLine;
                return true;
            }
            catch (Exception)
            {
                line = "";
                return false;
            }
        }

        public static bool ShouldAcknowledgeMainClaim(bool awaitingConsumption, string awaitingPublicationKey, string claimedPublicationKey)
        {
            return awaitingConsumption
                && !string.IsNullOrEmpty(awaitingPublicationKey)
                && !string.IsNullOrEmpty(claimedPublicationKey)
                && string.Equals(awaitingPublicationKey, claimedPublicationKey, StringComparison.Ordinal);
        }

        public static BridgeReclaimOwnership ClassifyPresentedReclaim(string presentedBackupKey, string reclaimedKey)
        {
            if (string.IsNullOrEmpty(presentedBackupKey) || string.IsNullOrEmpty(reclaimedKey))
                return BridgeReclaimOwnership.IdentityUnavailable;
            return string.Equals(presentedBackupKey, reclaimedKey, StringComparison.Ordinal)
                ? BridgeReclaimOwnership.Exact
                : BridgeReclaimOwnership.NoMatch;
        }

        // Returns the command text embedded in a publication key, or null when
        // the key does not have the expected structure.
        private static string GetPublicationKeyMessage(string publicationKey)
        {
            if (string.IsNullOrEmpty(publicationKey))
                return null;
            int colonCount = 0;
            for (int i = 0; i < publicationKey.Length; i++)
            {
                if (publicationKey[i] != ':')
                    continue;
                colonCount++;
                if (colonCount == 6)
                    return publicationKey.Substring(i + 1);
            }
            return null;
        }

        // A copied presentation has a different physical FileIndex than its
        // private recovery backup. Treat its key as the same publication only
        // when the command content matches.
        public static bool ArePublicationContentsEquivalent(string firstKey, string secondKey)
        {
            if (string.IsNullOrEmpty(firstKey) || string.IsNullOrEmpty(secondKey))
                return false;
            if (string.Equals(firstKey, secondKey, StringComparison.Ordinal))
                return true;
            string firstMessage = GetPublicationKeyMessage(firstKey);
            string secondMessage = GetPublicationKeyMessage(secondKey);
            return firstMessage != null && secondMessage != null
                && string.Equals(firstMessage, secondMessage, StringComparison.Ordinal);
        }

        public static BridgeReclaimOwnership ClassifyPresentedReclaim(
            string recordedPresentedKey,
            string recordedBackupKey,
            bool backupExists,
            string currentBackupKey,
            string reclaimedKey)
        {
            if (string.IsNullOrEmpty(reclaimedKey))
                return BridgeReclaimOwnership.IdentityUnavailable;
            string expectedPresentedKey = string.IsNullOrEmpty(recordedPresentedKey)
                ? recordedBackupKey
                : recordedPresentedKey;
            if (string.IsNullOrEmpty(expectedPresentedKey) || string.IsNullOrEmpty(recordedBackupKey))
                return BridgeReclaimOwnership.IdentityUnavailable;
            if (!backupExists)
                return BridgeReclaimOwnership.NoMatch;
            if (string.IsNullOrEmpty(currentBackupKey))
                return BridgeReclaimOwnership.IdentityUnavailable;
            if (!string.Equals(currentBackupKey, recordedBackupKey, StringComparison.Ordinal))
                return BridgeReclaimOwnership.NoMatch;
            if (!ArePublicationContentsEquivalent(recordedBackupKey, expectedPresentedKey))
                return BridgeReclaimOwnership.NoMatch;
            return string.Equals(expectedPresentedKey, reclaimedKey, StringComparison.Ordinal)
                ? BridgeReclaimOwnership.Exact
                : BridgeReclaimOwnership.NoMatch;
        }

        // The private recovery backup must survive presentation replacements and
        // reclaim attempts. It may be removed only once consumption is
        // acknowledged or ownership has moved to a verified reclaimed copy.
        public static bool ShouldDeletePresentedBackup(bool backupExists, bool consumptionAcknowledged, bool ownershipTransferredToReclaim, bool keepClaim)
        {
            if (!backupExists || keepClaim)
                return false;
            return consumptionAcknowledged || ownershipTransferredToReclaim;
        }
    }

    public enum BridgeDeferredWaypointDecision
    {
        Apply,
        RetryLater,
        Preserve
    }

    public delegate bool BridgeWaypointFieldsValidator(bool commandProvidesRotation);

    // Pure deferred-waypoint claim binding and retry policy shared by Main
    // and the regression tests.
    public sealed class BridgeDeferredWaypointClaim
    {
        public string ClaimPath;
        public string ObjectKey;
        public bool CommandProvidesRotation;
        public bool PublicBarrierHeld;

        public static BridgeDeferredWaypointClaim CreateForUnreadClaim(
            string claimPath,
            bool fromDeferredWaypoint,
            bool fromDeferredMain,
            string initialCommand,
            string restoreObjectKey,
            string currentObjectKey)
        {
            if (fromDeferredWaypoint || fromDeferredMain)
                return null;
            if (!BridgeRestoreBinding.IsWaypointCommand(initialCommand))
                return null;
            BridgeDeferredWaypointClaim deferred = new BridgeDeferredWaypointClaim();
            deferred.ClaimPath = claimPath;
            deferred.ObjectKey = BridgeRestoreBinding.ResolveDeferredObjectKey(restoreObjectKey, currentObjectKey);
            deferred.CommandProvidesRotation = true;
            deferred.PublicBarrierHeld = true;
            return deferred;
        }

        public static BridgeDeferredWaypointDecision DecideRetry(
            bool waypointEditorEnabled,
            string command,
            string deferredObjectKey,
            string currentObjectKey,
            bool commandProvidesRotation,
            BridgeWaypointFieldsValidator fieldsValidator)
        {
            if (!waypointEditorEnabled
                || !BridgeRestoreBinding.IsDeferredWaypointObjectCompatible(command, deferredObjectKey, currentObjectKey))
                return BridgeDeferredWaypointDecision.Preserve;
            if (fieldsValidator == null || !fieldsValidator(commandProvidesRotation))
                return BridgeDeferredWaypointDecision.RetryLater;
            return BridgeDeferredWaypointDecision.Apply;
        }

        public static bool RemoveFrom(ArrayList claims, string claimPath)
        {
            if (claims == null)
                return false;
            for (int i = 0; i < claims.Count; i++)
            {
                BridgeDeferredWaypointClaim deferred = claims[i] as BridgeDeferredWaypointClaim;
                if (deferred != null && string.Equals(deferred.ClaimPath, claimPath, StringComparison.Ordinal))
                {
                    claims.RemoveAt(i);
                    return true;
                }
            }
            return false;
        }
    }

    public delegate string BridgePublicationKeyReader(string path);

    public delegate string BridgePublicationReader(string path, out string message);

    // File operations for preserving a refused Bridge publication. Kept separate
    // from WinForms/Helper so restore-ordering behavior can be regression tested.
    public static class BridgeMailboxFileOps
    {
        // Production read+poll gate: reads message and identity from one
        // publication reader, fails closed on identity failure, and only allows
        // a secondary editor to proceed when the coordinator permits it.
        public static bool TryReadAcceptedPublication(string mailboxPath, BridgePublicationReader reader, BridgeMailboxCoordinator mailbox, out string message, out string publicationKey)
        {
            message = null;
            publicationKey = null;
            if (reader == null || !File.Exists(mailboxPath))
                return false;
            try
            {
                publicationKey = reader(mailboxPath, out message);
            }
            catch (Exception)
            {
                message = null;
                publicationKey = null;
                return false;
            }
            if (string.IsNullOrEmpty(message) || string.IsNullOrEmpty(publicationKey))
                return false;
            if (mailbox != null && !mailbox.CanSecondaryEditorPoll(publicationKey))
                return false;
            return true;
        }

        public static string PreserveInteropFile(string mailboxPath, string expectedMessage, string expectedKey, BridgePublicationKeyReader keyReader, BridgeMailboxCoordinator mailbox, out string error, out bool mailboxChanged)
        {
            error = null;
            mailboxChanged = false;
            if (expectedMessage != null)
            {
                string currentLine;
                try
                {
                    using (StreamReader sr = new StreamReader(mailboxPath))
                        currentLine = sr.ReadLine();
                }
                catch (FileNotFoundException) { mailboxChanged = true; return null; }
                catch (DirectoryNotFoundException) { mailboxChanged = true; return null; }
                catch (Exception ex) { error = ex.Message; return null; }
                if (!string.Equals(currentLine, expectedMessage, StringComparison.Ordinal))
                {
                    mailboxChanged = true;
                    return null;
                }
                if (expectedKey != null)
                {
                    string currentKey = keyReader == null ? null : keyReader(mailboxPath);
                    if (currentKey == null)
                    {
                        error = "Could not verify the Bridge publication identity before preserving it.";
                        return null;
                    }
                    if (!string.Equals(currentKey, expectedKey, StringComparison.Ordinal))
                    {
                        mailboxChanged = true;
                        return null;
                    }
                }
            }
            string preservedPath = null;
            try
            {
                preservedPath = HelperNextSiblingPath(mailboxPath);
                File.Move(mailboxPath, preservedPath);
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return null;
            }
            if (expectedMessage != null)
            {
                string movedLine = null;
                bool movedReadable = true;
                try
                {
                    using (StreamReader sr = new StreamReader(preservedPath))
                        movedLine = sr.ReadLine();
                }
                catch (Exception) { movedReadable = false; }
                if (!movedReadable)
                {
                    error = "The preserved Bridge command could not be read to verify that it is the refused message; it remains at '" + preservedPath + "'.";
                    return null;
                }
                bool matches = string.Equals(movedLine, expectedMessage, StringComparison.Ordinal);
                if (matches && expectedKey != null)
                {
                    string movedKey = keyReader == null ? null : keyReader(preservedPath);
                    if (movedKey == null)
                    {
                        error = "Could not verify the Bridge publication identity after preserving it; it remains at '" + preservedPath + "'.";
                        return null;
                    }
                    matches = string.Equals(movedKey, expectedKey, StringComparison.Ordinal);
                }
                if (!matches)
                {
                    try
                    {
                        if (!File.Exists(mailboxPath))
                        {
                            File.Move(preservedPath, mailboxPath);
                            mailboxChanged = true;
                            return null;
                        }
                    }
                    catch (Exception)
                    {
                    }
                    error = "The mailbox changed while preserving the Bridge command; the replacement was left at '" + preservedPath + "'.";
                    return null;
                }
            }
            if (mailbox != null)
                mailbox.AcknowledgeConsumption();
            return preservedPath;
        }

        private static string HelperNextSiblingPath(string mailboxPath)
        {
            return BridgeClaimRecovery.CreateClaimPath(mailboxPath);
        }
    }

    public enum BridgeClaimOwnerStatus
    {
        Dead,
        Live,
        Indeterminate
    }

    public delegate BridgeClaimOwnerStatus BridgeClaimOwnerProbe(int processId, out string error);

    public delegate bool BridgeClaimLegacyProcessProbe(out bool anotherSameNameProcessRunning, out string error);

    // Finds pre-existing private Bridge claim files in the mailbox directory
    // that are abandoned by their owning World Builder process. Returns full
    // paths in deterministic sorted order. A missing directory is treated as
    // having no claims; inspection errors are reported via error.
    public static class BridgeClaimRecovery
    {
        public const string ClaimExtension = ".claim";

        // Minimum random hex characters required in a PID-prefixed claim name.
        // Four hex characters provide 65,536 distinct names; tighter paths fall
        // back to the legacy token-only name so deferred claims cannot exhaust it.
        private const int MinRandomHexLength = 4;

        // Builds a claim filename encoding the owning World Builder process id
        // (pidHex-randomHex.claim) so orphan scans can distinguish live work.
        // If the path budget is too tight for the owner prefix it falls back to
        // the legacy token-only name, which scans treat conservatively.
        public static string CreateClaimPath(string mailboxPath)
        {
            string directory = Path.GetDirectoryName(mailboxPath);
            if (string.IsNullOrEmpty(directory))
                directory = ".";
            string fullDirectory = Path.GetFullPath(directory);
            string rootDirectory = Path.GetPathRoot(fullDirectory);
            if (string.IsNullOrEmpty(rootDirectory))
                rootDirectory = Path.DirectorySeparatorChar.ToString();
            if (fullDirectory.Length > rootDirectory.Length)
                fullDirectory = fullDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (fullDirectory.Length == 0)
                fullDirectory = Path.DirectorySeparatorChar.ToString();
            int maxPathLength = 259; // legacy .NET Framework limit leaves room for the terminating null
            int separatorLength = fullDirectory.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal) ? 0 : 1;
            int availableForName = maxPathLength - (fullDirectory.Length + separatorLength);
            int maxTokenLength = availableForName - ClaimExtension.Length;
            if (maxTokenLength < 1)
                throw new IOException("Could not allocate a temporary sibling path for '" + mailboxPath + "'.");
            string processIdHex = null;
            int processId = GetCurrentProcessId();
            if (processId > 0)
                processIdHex = processId.ToString("X");
            bool useProcessId = processIdHex != null && processIdHex.Length > 0
                && maxTokenLength - processIdHex.Length - 1 >= MinRandomHexLength;
            int randomLength = useProcessId
                ? Math.Min(8, maxTokenLength - processIdHex.Length - 1)
                : Math.Min(8, maxTokenLength);
            if (randomLength < 1)
                throw new IOException("Could not allocate a temporary sibling path for '" + mailboxPath + "'.");
            for (int attempt = 0; attempt < 1000; attempt++)
            {
                string randomToken = Guid.NewGuid().ToString("N").Substring(0, randomLength);
                string token = useProcessId ? processIdHex + "-" + randomToken : randomToken;
                string candidate = Path.Combine(fullDirectory, token + ClaimExtension);
                if (!File.Exists(candidate) && !Directory.Exists(candidate))
                    return candidate;
            }
            throw new IOException("Could not allocate a temporary sibling path for '" + mailboxPath + "'.");
        }

        private static int GetCurrentProcessId()
        {
            try { return System.Diagnostics.Process.GetCurrentProcess().Id; }
            catch (Exception) { return -1; }
        }

        private static bool IsHexToken(string value, int minLength, int maxLength)
        {
            if (string.IsNullOrEmpty(value) || value.Length < minLength || value.Length > maxLength)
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

        private static bool TryParseGeneratedClaimName(string path, out bool legacy, out int ownerProcessId)
        {
            legacy = false;
            ownerProcessId = 0;
            string fileName = Path.GetFileName(path);
            if (string.IsNullOrEmpty(fileName)
                || !string.Equals(Path.GetExtension(fileName), ClaimExtension, StringComparison.OrdinalIgnoreCase))
                return false;
            string token = fileName.Substring(0, fileName.Length - ClaimExtension.Length);
            if (token.Length == 0)
                return false;
            int dash = token.IndexOf('-');
            if (dash >= 0)
            {
                if (token.IndexOf('-', dash + 1) >= 0)
                    return false;
                string pidPart = token.Substring(0, dash);
                string randomPart = token.Substring(dash + 1);
                if (!IsHexToken(pidPart, 1, 8) || !IsHexToken(randomPart, 1, 8))
                    return false;
                int pid;
                if (!int.TryParse(pidPart, System.Globalization.NumberStyles.HexNumber,
                        System.Globalization.CultureInfo.InvariantCulture, out pid)
                    || pid <= 0)
                    return false;
                ownerProcessId = pid;
                return true;
            }
            if (!IsHexToken(token, 1, 8))
                return false;
            legacy = true;
            return true;
        }

        private static BridgeClaimOwnerStatus ProbeOwnerProcess(int processId, out string error)
        {
            error = null;
            try
            {
                System.Diagnostics.Process current = System.Diagnostics.Process.GetCurrentProcess();
                if (processId == current.Id)
                    return BridgeClaimOwnerStatus.Live;
                string currentName = current.ProcessName;
                System.Diagnostics.Process candidate;
                try
                {
                    candidate = System.Diagnostics.Process.GetProcessById(processId);
                }
                catch (ArgumentException)
                {
                    return BridgeClaimOwnerStatus.Dead;
                }
                catch (InvalidOperationException)
                {
                    return BridgeClaimOwnerStatus.Dead;
                }
                using (candidate)
                {
                    // A same-named live process is treated as the possible owner
                    // even if another executable copy uses the shared bridge
                    // directory; misclassifying live work as abandoned is worse
                    // than leaving a dead claim for manual inspection.
                    string candidateName = candidate.ProcessName;
                    if (!string.Equals(candidateName, currentName, StringComparison.OrdinalIgnoreCase))
                        return BridgeClaimOwnerStatus.Dead;
                    return BridgeClaimOwnerStatus.Live;
                }
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return BridgeClaimOwnerStatus.Indeterminate;
            }
        }

        private static bool ProbeLegacyOwnerProcess(out bool anotherSameNameProcessRunning, out string error)
        {
            anotherSameNameProcessRunning = false;
            error = null;
            try
            {
                System.Diagnostics.Process current = System.Diagnostics.Process.GetCurrentProcess();
                int currentId = current.Id;
                string currentName = current.ProcessName;
                System.Diagnostics.Process[] processes = System.Diagnostics.Process.GetProcessesByName(currentName);
                bool probeFailed = false;
                for (int i = 0; i < processes.Length; i++)
                {
                    System.Diagnostics.Process candidate = processes[i];
                    try
                    {
                        if (candidate != null && candidate.Id != currentId)
                            anotherSameNameProcessRunning = true;
                    }
                    catch (Exception ex)
                    {
                        error = ex.Message;
                        probeFailed = true;
                    }
                    finally
                    {
                        if (candidate != null)
                        {
                            try { candidate.Close(); }
                            catch (Exception) { }
                        }
                    }
                }
                if (probeFailed)
                {
                    anotherSameNameProcessRunning = false;
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                anotherSameNameProcessRunning = false;
                error = ex.Message;
                return false;
            }
        }

        public static ArrayList FindOrphanedClaimFiles(string mailboxPath, out string error)
        {
            return FindOrphanedClaimFiles(mailboxPath, ProbeOwnerProcess, ProbeLegacyOwnerProcess, out error);
        }

        public static ArrayList FindOrphanedClaimFiles(
            string mailboxPath,
            BridgeClaimOwnerProbe ownerProbe,
            BridgeClaimLegacyProcessProbe legacyProbe,
            out string error)
        {
            ArrayList results = new ArrayList();
            error = null;
            if (string.IsNullOrEmpty(mailboxPath))
            {
                error = "The Bridge mailbox path is not configured.";
                return results;
            }
            try
            {
                string directory = Path.GetDirectoryName(mailboxPath);
                if (string.IsNullOrEmpty(directory))
                    directory = ".";
                string[] files;
                try
                {
                    files = Directory.GetFiles(directory);
                }
                catch (DirectoryNotFoundException)
                {
                    return results;
                }
                int currentProcessId = GetCurrentProcessId();
                for (int i = 0; i < files.Length; i++)
                {
                    string path = files[i];
                    if (string.IsNullOrEmpty(path))
                        continue;
                    bool legacy;
                    int ownerProcessId;
                    if (!TryParseGeneratedClaimName(path, out legacy, out ownerProcessId))
                        continue;
                    if (legacy)
                    {
                        if (legacyProbe == null)
                            continue;
                        bool anotherRunning;
                        string probeError;
                        bool probed;
                        try { probed = legacyProbe(out anotherRunning, out probeError); }
                        catch (Exception)
                        {
                            probed = false;
                            anotherRunning = false;
                            probeError = null;
                        }
                        if (!probed || !string.IsNullOrEmpty(probeError) || anotherRunning)
                            continue;
                        results.Add(path);
                        continue;
                    }
                    if (currentProcessId > 0 && ownerProcessId == currentProcessId)
                        continue;
                    if (ownerProbe == null)
                        continue;
                    string ownerProbeError;
                    BridgeClaimOwnerStatus status;
                    try { status = ownerProbe(ownerProcessId, out ownerProbeError); }
                    catch (Exception)
                    {
                        status = BridgeClaimOwnerStatus.Indeterminate;
                        ownerProbeError = null;
                    }
                    if (status != BridgeClaimOwnerStatus.Dead || !string.IsNullOrEmpty(ownerProbeError))
                        continue;
                    results.Add(path);
                }
                results.Sort(StringComparer.OrdinalIgnoreCase);
            }
            catch (Exception ex)
            {
                results.Clear();
                error = ex.Message;
            }
            return results;
        }
    }

}
