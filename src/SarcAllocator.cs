using System;
using System.IO;

namespace ToEE_World_Builder
{
    public delegate void SarcAllocatorReplaceOperation(string sourceFileName, string destinationFileName, string destinationBackupFileName);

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

        // Fixed sibling backup name so startup can recover a failed replacement
        // without guessing which temporary file belongs to the allocator.
        public static string GetBackupPath(string allocatorPath)
        {
            string directory = Path.GetDirectoryName(allocatorPath);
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
            int availableForName = 259 - (fullDirectory.Length + separatorLength);
            if (availableForName < 1)
                throw new IOException("Could not allocate a backup sibling path for '" + allocatorPath + "'.");
            string backupName = ".toee-wb-sar.bak";
            if (backupName.Length > availableForName)
                backupName = ".bak";
            if (backupName.Length > availableForName)
                throw new IOException("Could not allocate a backup sibling path for '" + allocatorPath + "'.");
            return Path.Combine(fullDirectory, backupName);
        }

        public static void WriteAllocatorFile(string allocatorPath, string content, string tempPath, string backupPath, SarcAllocatorReplaceOperation replace)
        {
            try
            {
                File.WriteAllText(tempPath, content);
                if (File.Exists(allocatorPath))
                {
                    try
                    {
                        if (replace != null)
                            replace(tempPath, allocatorPath, backupPath);
                        else
                            File.Replace(tempPath, allocatorPath, backupPath);
                    }
                    catch (Exception replaceError)
                    {
                        if (File.Exists(backupPath) && !File.Exists(allocatorPath))
                        {
                            try
                            {
                                File.Move(backupPath, allocatorPath);
                            }
                            catch (Exception restoreError)
                            {
                                throw new IOException("The SARC allocator replacement failed and the previous allocator backup at '" + backupPath + "' could not be restored to '" + allocatorPath + "'; startup will not create a default allocator while that backup exists. Replacement error: " + replaceError.Message + " Restore error: " + restoreError.Message, replaceError);
                            }
                            throw new IOException("The SARC allocator replacement failed; the previous allocator was restored from the backup at '" + backupPath + "'. " + replaceError.Message, replaceError);
                        }
                        if (File.Exists(backupPath))
                            throw new IOException("The SARC allocator replacement failed; the previous allocator backup remains at '" + backupPath + "'. " + replaceError.Message, replaceError);
                        throw new IOException("The SARC allocator replacement failed: " + replaceError.Message, replaceError);
                    }
                    try
                    {
                        if (File.Exists(backupPath))
                            File.Delete(backupPath);
                    }
                    catch (Exception)
                    {
                    }
                }
                else
                {
                    if (File.Exists(backupPath))
                        throw new IOException("A previous SARC allocator backup remains at '" + backupPath + "' and will not be overwritten.");
                    File.Move(tempPath, allocatorPath);
                }
            }
            finally
            {
                try
                {
                    if (File.Exists(tempPath))
                        File.Delete(tempPath);
                }
                catch (Exception)
                {
                }
            }
        }
    }
}
