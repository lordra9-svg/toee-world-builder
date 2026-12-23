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
}
