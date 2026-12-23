using System;
using System.Collections;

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
        private long consumedVersion = 0;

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

        public void BeginRestorePresentation(string publicationKey)
        {
            awaitingConsumption = true;
            awaitingPublicationKey = publicationKey;
        }

        public void ClearPresentation()
        {
            awaitingConsumption = false;
            awaitingPublicationKey = null;
        }

        public void AcknowledgeConsumption()
        {
            consumedVersion++;
            awaitingConsumption = false;
            awaitingPublicationKey = null;
        }

        public bool CanSecondaryEditorPoll(string currentPublicationKey)
        {
            if (pendingRestoreCount == 0)
                return true;
            if (!awaitingConsumption || awaitingPublicationKey == null || currentPublicationKey == null)
                return false;
            return string.Equals(awaitingPublicationKey, currentPublicationKey, StringComparison.Ordinal);
        }
    }
}
