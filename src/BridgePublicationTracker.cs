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

        public static bool IsRestoredWaypointCompatible(string command, string restoreObjectKey, string currentObjectKey)
        {
            if (command != "WAYLOC" && command != "WAYLOCR")
                return true;
            if (string.IsNullOrEmpty(restoreObjectKey))
                return true;
            return string.Equals(restoreObjectKey, currentObjectKey, StringComparison.Ordinal);
        }

        public static bool IsDeferredWaypointObjectCompatible(string command, string deferredObjectKey, string currentObjectKey)
        {
            if (command != "WAYLOC" && command != "WAYLOCR")
                return true;
            return string.Equals(deferredObjectKey, currentObjectKey, StringComparison.Ordinal);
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
            int separatorLength = fullDirectory.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal) ? 0 : 1;
            int maxTokenLength = 259 - (fullDirectory.Length + separatorLength) - ".claim".Length;
            if (maxTokenLength < 1)
                throw new IOException("Could not allocate a temporary sibling path for '" + mailboxPath + "'.");
            int tokenLength = Math.Min(8, maxTokenLength);
            for (int attempt = 0; attempt < 1000; attempt++)
            {
                string token = Guid.NewGuid().ToString("N").Substring(0, tokenLength);
                string candidate = Path.Combine(fullDirectory, token + ".claim");
                if (!File.Exists(candidate) && !Directory.Exists(candidate))
                    return candidate;
            }
            throw new IOException("Could not allocate a temporary sibling path for '" + mailboxPath + "'.");
        }
    }

    // Finds pre-existing private Bridge claim files in the mailbox directory.
    // Returns full paths in deterministic sorted order. A missing directory is
    // treated as having no claims; inspection errors are reported via error.
    public static class BridgeClaimRecovery
    {
        public static ArrayList FindOrphanedClaimFiles(string mailboxPath, out string error)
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
                for (int i = 0; i < files.Length; i++)
                {
                    string path = files[i];
                    if (string.IsNullOrEmpty(path))
                        continue;
                    if (!string.Equals(Path.GetExtension(path), ".claim", StringComparison.OrdinalIgnoreCase))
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
