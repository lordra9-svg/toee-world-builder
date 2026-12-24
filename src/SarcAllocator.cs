using System;

namespace ToEE_World_Builder
{
    public static class SarcAllocator
    {
        public const uint WrapThreshold = 0x1BFF;
        public const uint WrapValue = 0x1661;

        public static string SelectAuthoritativePath(string installPath, string launchPath, bool installValid)
        {
            // The install copy is the single authoritative allocator for head,
            // regardless of how the executable was launched. A stale launch copy
            // must never be selected to issue duplicate allocation values.
            return installPath;
        }

        public static uint NextIndex(uint current, int increment)
        {
            uint next = current + (uint)increment;
            if (next > WrapThreshold)
                next = WrapValue;
            return next;
        }
    }
}
