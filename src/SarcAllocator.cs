using System;
using System.Globalization;
using System.IO;
using System.Threading;

namespace ToEE_World_Builder
{
    public delegate void SarcAllocatorReplaceOperation(string sourceFileName, string destinationFileName, string destinationBackupFileName);

    public delegate bool SarcAllocatorFileValidator(string path, out string validationError);

    public static class SarcAllocator
    {
        public const uint WrapThreshold = 0x1BFF;
        public const uint WrapValue = 0x1661;
        public const string MutexName = "ToEE World Builder SARC Allocator";

        public static string FormatConflictAcknowledgment(string installDirectory, string launchText, string installText)
        {
            string directory = installDirectory ?? "";
            string launch = launchText ?? "";
            string install = installText ?? "";
            return "v2\n"
                + directory.Length.ToString(CultureInfo.InvariantCulture) + ":" + directory + "\n"
                + launch.Length.ToString(CultureInfo.InvariantCulture) + ":" + launch + "\n"
                + install.Length.ToString(CultureInfo.InvariantCulture) + ":" + install;
        }

        private static bool TryReadAcknowledgmentField(string text, ref int offset, out string value)
        {
            value = null;
            int colon = text.IndexOf(':', offset);
            if (colon <= offset)
                return false;
            int length;
            if (!int.TryParse(text.Substring(offset, colon - offset), NumberStyles.None, CultureInfo.InvariantCulture, out length) || length < 0)
                return false;
            int start = colon + 1;
            if (length > text.Length - start)
                return false;
            value = text.Substring(start, length);
            offset = start + length;
            return true;
        }

        private static bool TryParseConflictAcknowledgment(string acknowledgmentText, out string installDirectory, out string launchText, out string installText)
        {
            installDirectory = null;
            launchText = null;
            installText = null;
            const string prefix = "v2\n";
            if (string.IsNullOrEmpty(acknowledgmentText) || !acknowledgmentText.StartsWith(prefix, StringComparison.Ordinal))
                return false;
            int offset = prefix.Length;
            if (!TryReadAcknowledgmentField(acknowledgmentText, ref offset, out installDirectory))
                return false;
            if (offset >= acknowledgmentText.Length || acknowledgmentText[offset] != '\n')
                return false;
            offset++;
            if (!TryReadAcknowledgmentField(acknowledgmentText, ref offset, out launchText))
                return false;
            if (offset >= acknowledgmentText.Length || acknowledgmentText[offset] != '\n')
                return false;
            offset++;
            if (!TryReadAcknowledgmentField(acknowledgmentText, ref offset, out installText))
                return false;
            return offset == acknowledgmentText.Length;
        }

        public static bool IsConflictAcknowledged(string acknowledgmentText, string installDirectory, string launchText, string installText)
        {
            string parsedDirectory;
            string parsedLaunch;
            string parsedInstall;
            if (!TryParseConflictAcknowledgment(acknowledgmentText, out parsedDirectory, out parsedLaunch, out parsedInstall))
                return false;
            return string.Equals(parsedDirectory, installDirectory ?? "", StringComparison.Ordinal)
                && string.Equals(parsedLaunch, launchText ?? "", StringComparison.Ordinal)
                && string.Equals(parsedInstall, installText ?? "", StringComparison.Ordinal);
        }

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

        private static string GetFixedSiblingPath(string allocatorPath, string preferredName, string fallbackName, string description)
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
                throw new IOException("Could not allocate a " + description + " sibling path for '" + allocatorPath + "'.");
            string name = preferredName;
            if (name.Length > availableForName)
                name = fallbackName;
            if (name.Length > availableForName)
                throw new IOException("Could not allocate a " + description + " sibling path for '" + allocatorPath + "'.");
            return Path.Combine(fullDirectory, name);
        }

        // Fixed sibling backup name so startup can recover a failed replacement
        // without guessing which temporary file belongs to the allocator.
        public static string GetBackupPath(string allocatorPath)
        {
            return GetFixedSiblingPath(allocatorPath, ".toee-wb-sar.bak", ".bak", "backup");
        }

        private static string GetDefaultTempPath(string allocatorPath)
        {
            return GetFixedSiblingPath(allocatorPath, ".toee-wb-sar.tmp", ".tmp", "temporary");
        }

        // Error-aware existence probe so startup can distinguish a genuinely
        // missing allocator or backup from one that could not be inspected.
        public static bool ProbeFileExists(string path, out string error)
        {
            error = null;
            try
            {
                File.GetAttributes(path);
                return true;
            }
            catch (FileNotFoundException) { return false; }
            catch (DirectoryNotFoundException) { return false; }
            catch (Exception ex) { error = ex.Message; return false; }
        }

        // Recheck target and backup under the shared allocator mutex before
        // creating a default allocator, so a concurrent replacement failure
        // cannot cause SARC=5729 to overwrite or bury the previous allocator.
        public static void EnsureDefaultAllocator(string allocatorPath, string defaultContent, SarcAllocatorFileValidator validator)
        {
            if (string.IsNullOrEmpty(allocatorPath))
                throw new IOException("The SARC allocator path is empty.");
            using (Mutex allocatorLock = new Mutex(false, MutexName))
            {
                bool lockTaken = false;
                try
                {
                    try { lockTaken = allocatorLock.WaitOne(); }
                    catch (AbandonedMutexException) { lockTaken = true; }
                    string allocatorProbeError;
                    if (ProbeFileExists(allocatorPath, out allocatorProbeError))
                    {
                        string existingValidationError = null;
                        if (validator != null && !validator(allocatorPath, out existingValidationError))
                            throw new IOException("The existing SARC allocator at '" + allocatorPath + "' is invalid; startup will not replace it. " + (existingValidationError ?? ""));
                        return;
                    }
                    if (allocatorProbeError != null)
                        throw new IOException("Could not inspect the SARC allocator at '" + allocatorPath + "': " + allocatorProbeError);
                    string backupPath = GetBackupPath(allocatorPath);
                    string backupProbeError;
                    if (ProbeFileExists(backupPath, out backupProbeError))
                    {
                        string validationError = null;
                        if (validator != null && !validator(backupPath, out validationError))
                            throw new IOException("The previous SARC allocator backup at '" + backupPath + "' is invalid; startup will not create a default allocator. " + (validationError ?? ""));
                        try
                        {
                            File.Move(backupPath, allocatorPath);
                        }
                        catch (Exception ex)
                        {
                            throw new IOException("The previous SARC allocator backup at '" + backupPath + "' could not be restored to '" + allocatorPath + "'; startup will not create a default allocator. " + ex.Message, ex);
                        }
                        return;
                    }
                    if (backupProbeError != null)
                        throw new IOException("Could not inspect the previous SARC allocator backup at '" + backupPath + "': " + backupProbeError);
                    string tempPath = GetDefaultTempPath(allocatorPath);
                    try
                    {
                        File.WriteAllText(tempPath, defaultContent);
                        if (File.Exists(allocatorPath))
                            return;
                        File.Move(tempPath, allocatorPath);
                        tempPath = null;
                    }
                    finally
                    {
                        if (tempPath != null)
                        {
                            try { File.Delete(tempPath); }
                            catch (Exception) { }
                        }
                    }
                }
                finally
                {
                    if (lockTaken)
                        allocatorLock.ReleaseMutex();
                }
            }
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

        // Reads the SARC allocation value using the same grammar and error
        // rules as the allocator read-modify-write path.
        public static uint ReadAllocatorValue(string path)
        {
            uint value = 0;
            bool foundSarcValue = false;
            bool foundEndMarker = false;
            using (StreamReader sr = new StreamReader(path))
            {
                string line;
                while ((line = sr.ReadLine()) != null)
                {
                    if (line == "[END INTERNAL PATCH]")
                    {
                        foundEndMarker = true;
                        break;
                    }
                    if (line.Trim() == "")
                        continue;
                    if (line.Length >= 2 && line.Substring(0, 2) == "//")
                        continue;
                    string[] parts = line.Split('=');
                    if (parts.Length < 2 || !UInt32.TryParse(parts[1], out value))
                        throw new IOException("The SARC allocator file contains a malformed value.");
                    if (parts[0] == "SARC")
                        foundSarcValue = true;
                }
            }
            if (!foundEndMarker)
                throw new IOException("The SARC allocator file is missing its end marker.");
            if (!foundSarcValue)
                throw new IOException("The SARC allocator file has no SARC allocation entry.");
            return value;
        }

        // Atomically writes a mirror allocator copy. Creates the mirror when
        // missing and replaces it when present, cleaning the temp file on any
        // failure.
        public static void WriteMirrorAllocatorFile(string mirrorPath, string content, string tempPath)
        {
            if (string.IsNullOrEmpty(mirrorPath))
                throw new IOException("The SARC allocator mirror path is empty.");
            bool wrote = false;
            string probeError;
            bool mirrorExists = ProbeFileExists(mirrorPath, out probeError);
            if (probeError != null)
                throw new IOException("Could not inspect the SARC allocator mirror at '" + mirrorPath + "': " + probeError);
            try
            {
                File.WriteAllText(tempPath, content);
                if (mirrorExists)
                    File.Replace(tempPath, mirrorPath, null);
                else
                    File.Move(tempPath, mirrorPath);
                wrote = true;
            }
            catch (Exception ex)
            {
                throw new IOException("Could not update the SARC allocator mirror at '" + mirrorPath + "': " + ex.Message, ex);
            }
            finally
            {
                if (!wrote)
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

        // Updates the launch-directory mirror only when it still holds the
        // expected snapshot, so a concurrent change cannot be overwritten.
        public static void SynchronizeAllocatorMirror(string mirrorPath, string expectedContent, string content, string tempPath)
        {
            if (string.IsNullOrEmpty(mirrorPath))
                throw new IOException("The SARC allocator mirror path is empty.");
            string current;
            try
            {
                current = File.ReadAllText(mirrorPath);
            }
            catch (Exception ex)
            {
                throw new IOException("Could not inspect the SARC allocator mirror at '" + mirrorPath + "': " + ex.Message, ex);
            }
            if (!string.Equals(current, expectedContent, StringComparison.Ordinal))
                throw new IOException("The SARC allocator mirror at '" + mirrorPath + "' changed while the conflict decision was pending; startup will stop to avoid mixing allocation histories.");
            WriteMirrorAllocatorFile(mirrorPath, content, tempPath);
        }
    }
}
