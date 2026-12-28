using System;
using System.Collections;
using System.IO;
using System.Threading;

namespace ToEE_World_Builder
{
    public delegate void SarcAllocatorReplaceOperation(string sourceFileName, string destinationFileName, string destinationBackupFileName);

    public delegate bool SarcAllocatorFileValidator(string path, out string validationError);

    public enum SarcMirrorSyncState
    {
        UpToDate,
        StaleValidated,
        Divergent
    }

    public static class SarcAllocator
    {
        public const uint WrapThreshold = 0x1BFF;
        public const uint WrapValue = 0x1661;
        public const string MutexName = "ToEE World Builder SARC Allocator";
        public static readonly string DefaultAllocatorContent = "// FOR THE SAKE OF YOUR OWN SANITY, DO **NOT** MODIFY THIS FILE!!!" + Environment.NewLine
            + "// MODIFYING THIS FILE CAN CAUSE FATAL ERRORS WHILE SAVING BACK MOBILE OBJECTS !" + Environment.NewLine
            + Environment.NewLine
            + "SARC=5729" + Environment.NewLine
            + "[END INTERNAL PATCH]" + Environment.NewLine;

        // Classifies the mirror against the authoritative allocator. A mirror
        // holding the last validated value is stale rather than divergent and
        // may be caught up by the next allocator write.
        public static SarcMirrorSyncState ClassifyMirrorValue(uint authoritativeValue, uint mirrorValue, bool hasValidatedSnapshot, uint validatedMirrorValue)
        {
            if (mirrorValue == authoritativeValue)
                return SarcMirrorSyncState.UpToDate;
            if (hasValidatedSnapshot && mirrorValue == validatedMirrorValue)
                return SarcMirrorSyncState.StaleValidated;
            return SarcMirrorSyncState.Divergent;
        }

        // Classifies a mirror using its own last validated value, keyed by the
        // normalized full mirror path. A mirror without a recorded value may
        // only be accepted when it already matches the authoritative value.
        public static SarcMirrorSyncState ClassifyMirrorState(Hashtable validatedValues, string mirrorPath, uint authoritativeValue, uint mirrorValue)
        {
            bool hasValidatedSnapshot = validatedValues != null && mirrorPath != null && validatedValues.ContainsKey(mirrorPath);
            uint validatedMirrorValue = 0;
            if (hasValidatedSnapshot)
                validatedMirrorValue = Convert.ToUInt32(validatedValues[mirrorPath]);
            return ClassifyMirrorValue(authoritativeValue, mirrorValue, hasValidatedSnapshot, validatedMirrorValue);
        }

        // Records an accepted mirror value under its normalized full path so a
        // later partial mirror write can be recognized as a validated stale
        // snapshot instead of an independent divergence.
        public static void RecordValidatedMirrorValue(Hashtable validatedValues, string mirrorPath, uint value)
        {
            if (validatedValues == null)
                return;
            string normalizedPath = NormalizeMirrorPath(mirrorPath);
            if (normalizedPath == null)
                return;
            validatedValues[normalizedPath] = value;
        }

        private static string NormalizeMirrorPath(string path)
        {
            if (string.IsNullOrEmpty(path))
                return null;
            string trimmed = path.Trim();
            if (trimmed.Length == 0)
                return null;
            try { return Path.GetFullPath(trimmed); }
            catch (Exception) { return trimmed; }
        }

        private static bool HasAllocatorMirrorFileName(string normalizedPath, string normalizedAllocatorPath)
        {
            if (normalizedPath == null || normalizedAllocatorPath == null)
                return false;
            string mirrorName = Path.GetFileName(normalizedPath);
            string allocatorName = Path.GetFileName(normalizedAllocatorPath);
            if (mirrorName.Length == 0 || allocatorName.Length == 0)
                return false;
            return string.Equals(mirrorName, allocatorName, StringComparison.OrdinalIgnoreCase);
        }

        private enum RegistryMirrorApproval
        {
            Rejected,
            Approved,
            InspectionFailed
        }

        // Classifies a registry-sourced mirror without discarding entries whose
        // inspection failed. Rejected covers malformed or disallowed destinations;
        // InspectionFailed means the destination could not be verified and must
        // fail closed instead of being silently dropped from the registry.
        private static RegistryMirrorApproval ClassifyRegistryMirrorPath(string mirrorPath, string allocatorPath, out string inspectionError)
        {
            inspectionError = null;
            string mirrorFullPath = NormalizeMirrorPath(mirrorPath);
            string allocatorFullPath = NormalizeMirrorPath(allocatorPath);
            if (mirrorFullPath == null || allocatorFullPath == null)
                return RegistryMirrorApproval.Rejected;
            if (string.Equals(mirrorFullPath, allocatorFullPath, StringComparison.OrdinalIgnoreCase))
                return RegistryMirrorApproval.Rejected;
            if (!HasAllocatorMirrorFileName(mirrorFullPath, allocatorFullPath))
                return RegistryMirrorApproval.Rejected;
            string directory = Path.GetDirectoryName(mirrorFullPath);
            if (string.IsNullOrEmpty(directory))
                return RegistryMirrorApproval.Rejected;
            string executableName = Path.GetFileNameWithoutExtension(Path.GetFileName(allocatorFullPath)) + ".exe";
            if (executableName.Length <= 4)
                return RegistryMirrorApproval.Rejected;
            string mirrorProbeError;
            bool mirrorExists = ProbeFileExists(mirrorFullPath, out mirrorProbeError);
            if (mirrorProbeError != null)
            {
                inspectionError = "Could not inspect the registered mirror: " + mirrorProbeError;
                return RegistryMirrorApproval.InspectionFailed;
            }
            string executableProbeError;
            bool executableExists = ProbeFileExists(Path.Combine(directory, executableName), out executableProbeError);
            if (executableProbeError != null)
            {
                inspectionError = "Could not inspect the expected World Builder executable: " + executableProbeError;
                return RegistryMirrorApproval.InspectionFailed;
            }
            if (!executableExists)
            {
                // An absent mirror in an arbitrary directory is permanently
                // rejected; an existing target is a previously registered
                // directory that cannot be verified while its executable is
                // missing, so startup must stop rather than drop the entry.
                if (!mirrorExists)
                    return RegistryMirrorApproval.Rejected;
                inspectionError = "The expected World Builder executable '" + executableName + "' is missing from the registered mirror directory.";
                return RegistryMirrorApproval.InspectionFailed;
            }
            if (!mirrorExists)
                return RegistryMirrorApproval.Approved;
            bool malformed = false;
            try
            {
                ReadAllocatorValue(mirrorFullPath, out malformed);
                return RegistryMirrorApproval.Approved;
            }
            catch (Exception ex)
            {
                if (malformed)
                    return RegistryMirrorApproval.Rejected;
                inspectionError = "Could not read the registered mirror: " + ex.Message;
                return RegistryMirrorApproval.InspectionFailed;
            }
        }

        // Restricts registry-sourced mirrors to the allocator filename inside
        // a World Builder install/launch directory (identified by its
        // executable). Existing targets must also parse as a valid allocator
        // file. This keeps a tampered registry from selecting arbitrary
        // filesystem locations or creating arbitrary absent destinations.
        public static bool IsApprovedRegistryMirrorPath(string mirrorPath, string allocatorPath)
        {
            string inspectionError;
            return ClassifyRegistryMirrorPath(mirrorPath, allocatorPath, out inspectionError) == RegistryMirrorApproval.Approved;
        }

        // Admits a distinct launch-directory mirror for startup registration
        // using the same destination checks as the registry. A launch directory
        // without the expected executable is skipped instead of being retained
        // as an active or registered mirror that would fail the next allocation;
        // inspection errors still fail closed.
        public static bool IsAdmissibleLaunchMirror(string launchMirrorPath, string allocatorPath, bool launchDiffers)
        {
            if (!launchDiffers)
                return false;
            string mirrorFullPath = NormalizeMirrorPath(launchMirrorPath);
            string allocatorFullPath = NormalizeMirrorPath(allocatorPath);
            if (mirrorFullPath == null || allocatorFullPath == null)
                return false;
            if (string.Equals(mirrorFullPath, allocatorFullPath, StringComparison.OrdinalIgnoreCase))
                return false;
            if (!HasAllocatorMirrorFileName(mirrorFullPath, allocatorFullPath))
                return false;
            string directory = Path.GetDirectoryName(mirrorFullPath);
            if (string.IsNullOrEmpty(directory))
                return false;
            string executableName = Path.GetFileNameWithoutExtension(Path.GetFileName(allocatorFullPath)) + ".exe";
            if (executableName.Length <= 4)
                return false;
            string executableProbeError;
            bool executableExists = ProbeFileExists(Path.Combine(directory, executableName), out executableProbeError);
            if (executableProbeError != null)
                throw new IOException("Could not inspect the expected World Builder executable: " + executableProbeError);
            if (!executableExists)
                return false;
            string inspectionError;
            RegistryMirrorApproval approval = ClassifyRegistryMirrorPath(mirrorFullPath, allocatorFullPath, out inspectionError);
            if (approval == RegistryMirrorApproval.InspectionFailed)
                throw new IOException("Could not verify the launch-directory SARC allocator mirror at '" + mirrorFullPath + "': " + (inspectionError ?? "inspection failed"));
            return approval == RegistryMirrorApproval.Approved;
        }

        public static ArrayList FilterRegistryMirrorPaths(ArrayList registeredPaths, string allocatorPath)
        {
            ArrayList approved = new ArrayList();
            Hashtable seen = new Hashtable(StringComparer.OrdinalIgnoreCase);
            if (registeredPaths == null)
                return approved;
            foreach (object entry in registeredPaths)
            {
                string normalizedPath = NormalizeMirrorPath(entry as string);
                if (normalizedPath == null || seen.ContainsKey(normalizedPath))
                    continue;
                string inspectionError;
                RegistryMirrorApproval approval = ClassifyRegistryMirrorPath(normalizedPath, allocatorPath, out inspectionError);
                if (approval == RegistryMirrorApproval.InspectionFailed)
                    throw new IOException("Could not verify the registered SARC allocator mirror at '" + normalizedPath + "': " + (inspectionError ?? "inspection failed"));
                if (approval != RegistryMirrorApproval.Approved)
                    continue;
                seen[normalizedPath] = true;
                approved.Add(normalizedPath);
            }
            return approved;
        }

        private static void AddMirrorPaths(ArrayList destination, Hashtable seen, ArrayList paths, string allocatorFullPath, bool restrictToApprovedRegistry)
        {
            if (paths == null)
                return;
            foreach (object entry in paths)
            {
                string normalizedPath = NormalizeMirrorPath(entry as string);
                if (normalizedPath == null)
                    continue;
                if (!HasAllocatorMirrorFileName(normalizedPath, allocatorFullPath))
                    continue;
                if (seen.ContainsKey(normalizedPath))
                    continue;
                if (restrictToApprovedRegistry)
                {
                    string inspectionError;
                    RegistryMirrorApproval approval = ClassifyRegistryMirrorPath(normalizedPath, allocatorFullPath, out inspectionError);
                    if (approval == RegistryMirrorApproval.InspectionFailed)
                        throw new IOException("Could not verify the registered SARC allocator mirror at '" + normalizedPath + "': " + (inspectionError ?? "inspection failed"));
                    if (approval != RegistryMirrorApproval.Approved)
                        continue;
                }
                seen[normalizedPath] = true;
                destination.Add(normalizedPath);
            }
        }

        // Merges the session's cached mirrors with the registered on-disk
        // mirrors, normalizing full paths, excluding the authoritative
        // allocator path and deduplicating case-insensitively in a
        // deterministic order (cached entries first, then registered).
        // Registered entries must also pass the registry destination check.
        public static ArrayList MergeMirrorPaths(ArrayList cachedPaths, ArrayList registeredPaths, string allocatorPath)
        {
            ArrayList merged = new ArrayList();
            Hashtable seen = new Hashtable(StringComparer.OrdinalIgnoreCase);
            string allocatorFullPath = NormalizeMirrorPath(allocatorPath);
            if (allocatorFullPath != null)
                seen[allocatorFullPath] = true;
            AddMirrorPaths(merged, seen, cachedPaths, allocatorFullPath, false);
            AddMirrorPaths(merged, seen, registeredPaths, allocatorFullPath, true);
            return merged;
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

        public static string GetMirrorRegistryPath(string allocatorPath)
        {
            return GetFixedSiblingPath(allocatorPath, ".toee-wb-sar.mirrors", ".mirrors", "mirror list");
        }

        // Fixed sibling backup for the mirror registry so an interrupted
        // replacement remains recoverable instead of reading as first-run.
        public static string GetMirrorRegistryBackupPath(string allocatorPath)
        {
            return GetFixedSiblingPath(allocatorPath, ".toee-wb-sar.mirrors.bak", ".mirrors.bak", "mirror list backup");
        }

        private static string GetMirrorRegistryBackupSiblingPath(string registryPath)
        {
            return GetFixedSiblingPath(registryPath, ".toee-wb-sar.mirrors.bak", ".mirrors.bak", "mirror list backup");
        }

        private static string GetMirrorRegistryTempPath(string registryPath)
        {
            return GetFixedSiblingPath(registryPath, ".toee-wb-sar-mirrors.tmp", ".mirrors.tmp", "mirror list temporary");
        }

        public static ArrayList ParseMirrorPaths(string text)
        {
            ArrayList paths = new ArrayList();
            if (string.IsNullOrEmpty(text))
                return paths;
            Hashtable seen = new Hashtable(StringComparer.OrdinalIgnoreCase);
            string[] lines = text.Split(new char[] { '\r', '\n' });
            for (int i = 0; i < lines.Length; i++)
            {
                string path = lines[i].Trim();
                if (path.Length == 0)
                    continue;
                if (seen.ContainsKey(path))
                    continue;
                seen[path] = true;
                paths.Add(path);
            }
            return paths;
        }

        public static string FormatMirrorPaths(ArrayList paths)
        {
            if (paths == null)
                return "";
            ArrayList unique = new ArrayList();
            Hashtable seen = new Hashtable(StringComparer.OrdinalIgnoreCase);
            foreach (object entry in paths)
            {
                string path = entry as string;
                if (path == null)
                    continue;
                path = path.Trim();
                if (path.Length == 0)
                    continue;
                if (seen.ContainsKey(path))
                    continue;
                seen[path] = true;
                unique.Add(path);
            }
            if (unique.Count == 0)
                return "";
            return string.Join(Environment.NewLine, (string[])unique.ToArray(typeof(string)));
        }

        public static ArrayList ReadMirrorRegistry(string registryPath)
        {
            string probeError;
            bool exists = ProbeFileExists(registryPath, out probeError);
            if (probeError != null)
                throw new IOException("Could not inspect the SARC allocator mirror list at '" + registryPath + "': " + probeError);
            if (!exists)
            {
                // A missing mirror list with a pending backup means a previous
                // replacement was interrupted; fail closed instead of treating
                // it as first-run initialization and dropping registrations.
                string backupPath = GetMirrorRegistryBackupSiblingPath(registryPath);
                string backupProbeError;
                bool backupExists = ProbeFileExists(backupPath, out backupProbeError);
                if (backupProbeError != null)
                    throw new IOException("Could not inspect the SARC allocator mirror list backup at '" + backupPath + "': " + backupProbeError);
                if (backupExists)
                    throw new IOException("The SARC allocator mirror list at '" + registryPath + "' is missing but a previous backup remains at '" + backupPath + "'; startup will not treat the registry as empty.");
                return new ArrayList();
            }
            try
            {
                return ParseMirrorPaths(File.ReadAllText(registryPath));
            }
            catch (Exception ex)
            {
                throw new IOException("Could not read the SARC allocator mirror list at '" + registryPath + "': " + ex.Message, ex);
            }
        }

        private static void WriteTextFileWithBackup(string targetPath, string content, string tempPath, string backupPath, string description, SarcAllocatorReplaceOperation replace)
        {
            string probeError;
            bool exists = ProbeFileExists(targetPath, out probeError);
            if (probeError != null)
                throw new IOException("Could not inspect the " + description + " at '" + targetPath + "': " + probeError);
            if (content.Length == 0)
            {
                // Clear a stale backup before removing the current file so a
                // failed backup removal never leaves the target missing beside
                // a backup that makes later reads fail closed.
                string backupProbeError;
                bool backupExists = ProbeFileExists(backupPath, out backupProbeError);
                if (backupProbeError != null)
                    throw new IOException("Could not inspect the " + description + " backup at '" + backupPath + "': " + backupProbeError);
                if (backupExists)
                {
                    try
                    {
                        File.Delete(backupPath);
                    }
                    catch (Exception ex)
                    {
                        throw new IOException("Could not remove the previous " + description + " backup at '" + backupPath + "': " + ex.Message, ex);
                    }
                    string verifyProbeError;
                    bool backupStillExists = ProbeFileExists(backupPath, out verifyProbeError);
                    if (verifyProbeError != null)
                        throw new IOException("Could not verify removal of the previous " + description + " backup at '" + backupPath + "': " + verifyProbeError);
                    if (backupStillExists)
                        throw new IOException("The previous " + description + " backup at '" + backupPath + "' could not be removed.");
                }
                if (!exists)
                    return;
                try
                {
                    File.Delete(targetPath);
                }
                catch (Exception ex)
                {
                    throw new IOException("Could not remove the " + description + " at '" + targetPath + "': " + ex.Message, ex);
                }
                return;
            }
            try
            {
                File.WriteAllText(tempPath, content);
                if (exists)
                {
                    try
                    {
                        if (replace != null)
                            replace(tempPath, targetPath, backupPath);
                        else
                            File.Replace(tempPath, targetPath, backupPath);
                    }
                    catch (Exception replaceError)
                    {
                        if (File.Exists(backupPath) && !File.Exists(targetPath))
                        {
                            try
                            {
                                File.Move(backupPath, targetPath);
                            }
                            catch (Exception restoreError)
                            {
                                throw new IOException("The " + description + " replacement failed and the previous backup at '" + backupPath + "' could not be restored to '" + targetPath + "'. Replacement error: " + replaceError.Message + " Restore error: " + restoreError.Message, replaceError);
                            }
                            throw new IOException("The " + description + " replacement failed; the previous file was restored from the backup at '" + backupPath + "'. " + replaceError.Message, replaceError);
                        }
                        if (File.Exists(backupPath))
                            throw new IOException("The " + description + " replacement failed; the previous backup remains at '" + backupPath + "'. " + replaceError.Message, replaceError);
                        throw new IOException("Could not update the " + description + " at '" + targetPath + "': " + replaceError.Message, replaceError);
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
                        throw new IOException("A previous " + description + " backup remains at '" + backupPath + "' and will not be overwritten.");
                    File.Move(tempPath, targetPath);
                }
            }
            catch (Exception ex)
            {
                try
                {
                    if (File.Exists(tempPath))
                        File.Delete(tempPath);
                }
                catch (Exception)
                {
                }
                if (ex is IOException)
                    throw;
                throw new IOException("Could not update the " + description + " at '" + targetPath + "': " + ex.Message, ex);
            }
        }

        public static void WriteMirrorRegistry(string registryPath, ArrayList paths)
        {
            WriteMirrorRegistry(registryPath, paths, null);
        }

        public static void WriteMirrorRegistry(string registryPath, ArrayList paths, SarcAllocatorReplaceOperation replace)
        {
            string content = FormatMirrorPaths(paths);
            string tempPath = GetMirrorRegistryTempPath(registryPath);
            string backupPath = GetMirrorRegistryBackupSiblingPath(registryPath);
            WriteTextFileWithBackup(registryPath, content, tempPath, backupPath, "SARC allocator mirror list", replace);
        }

        public static string GetMirrorValidatedValuesPath(string allocatorPath)
        {
            return GetFixedSiblingPath(allocatorPath, ".toee-wb-sar.mirror-values", ".mirror-values", "mirror value list");
        }

        public static Hashtable ParseMirrorValidatedValues(string text)
        {
            Hashtable values = new Hashtable(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(text))
                return values;
            string[] lines = text.Split(new char[] { '\r', '\n' });
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0)
                    continue;
                int tab = line.IndexOf((char)9);
                if (tab <= 0)
                    throw new FormatException("Malformed SARC mirror value entry: missing value/path separator.");
                string valueText = line.Substring(0, tab).Trim();
                string pathText = line.Substring(tab + 1).Trim();
                if (pathText.Length == 0)
                    throw new FormatException("Malformed SARC mirror value entry: missing mirror path.");
                uint value;
                if (!uint.TryParse(valueText, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out value))
                    throw new FormatException("Malformed SARC mirror value entry: invalid value '" + valueText + "'.");
                string normalizedPath = NormalizeMirrorPath(pathText);
                if (normalizedPath == null)
                    throw new FormatException("Malformed SARC mirror value entry: invalid mirror path.");
                values[normalizedPath] = value;
            }
            return values;
        }

        public static string FormatMirrorValidatedValues(Hashtable values)
        {
            if (values == null || values.Count == 0)
                return "";
            Hashtable normalized = new Hashtable(StringComparer.OrdinalIgnoreCase);
            foreach (DictionaryEntry entry in values)
            {
                string normalizedPath = NormalizeMirrorPath(entry.Key as string);
                if (normalizedPath == null)
                    continue;
                normalized[normalizedPath] = Convert.ToUInt32(entry.Value);
            }
            if (normalized.Count == 0)
                return "";
            string[] paths = new string[normalized.Count];
            normalized.Keys.CopyTo(paths, 0);
            Array.Sort(paths, StringComparer.OrdinalIgnoreCase);
            string[] lines = new string[paths.Length];
            for (int i = 0; i < paths.Length; i++)
                lines[i] = Convert.ToUInt32(normalized[paths[i]]).ToString(System.Globalization.CultureInfo.InvariantCulture) + ((char)9).ToString() + paths[i];
            return string.Join(Environment.NewLine, lines);
        }

        public static Hashtable ReadMirrorValidatedValues(string allocatorPath)
        {
            string sidecarPath = GetMirrorValidatedValuesPath(allocatorPath);
            string probeError;
            bool exists = ProbeFileExists(sidecarPath, out probeError);
            if (probeError != null)
                throw new IOException("Could not inspect the SARC mirror value list at '" + sidecarPath + "': " + probeError);
            if (!exists)
            {
                string backupPath = GetMirrorValidatedValuesBackupPath(allocatorPath);
                string backupProbeError;
                bool backupExists = ProbeFileExists(backupPath, out backupProbeError);
                if (backupProbeError != null)
                    throw new IOException("Could not inspect the SARC mirror value list backup at '" + backupPath + "': " + backupProbeError);
                if (backupExists)
                    throw new IOException("The SARC mirror value list at '" + sidecarPath + "' is missing but a previous backup remains at '" + backupPath + "'; startup will not treat it as empty.");
                return new Hashtable(StringComparer.OrdinalIgnoreCase);
            }
            try
            {
                return ParseMirrorValidatedValues(File.ReadAllText(sidecarPath));
            }
            catch (Exception ex)
            {
                throw new IOException("Could not read the SARC mirror value list at '" + sidecarPath + "': " + ex.Message, ex);
            }
        }

        public static void WriteMirrorValidatedValues(string allocatorPath, Hashtable values)
        {
            string sidecarPath = GetMirrorValidatedValuesPath(allocatorPath);
            string content = FormatMirrorValidatedValues(values);
            string tempPath = GetFixedSiblingPath(sidecarPath, ".toee-wb-sar-mirror-values.tmp", ".mirror-values.tmp", "mirror value list temporary");
            string backupPath = GetMirrorValidatedValuesBackupPath(allocatorPath);
            WriteTextFileWithBackup(sidecarPath, content, tempPath, backupPath, "SARC mirror value list", null);
        }

        public static string GetMirrorValidatedValuesBackupPath(string allocatorPath)
        {
            return GetFixedSiblingPath(allocatorPath, ".toee-wb-sar.mirror-values.bak", ".mirror-values.bak", "mirror value list backup");
        }

        public static Hashtable MergeMirrorValidatedValues(Hashtable localDefaults, Hashtable persisted)
        {
            Hashtable merged = new Hashtable(StringComparer.OrdinalIgnoreCase);
            AddMirrorValidatedValues(merged, localDefaults);
            AddMirrorValidatedValues(merged, persisted);
            return merged;
        }

        private static void AddMirrorValidatedValues(Hashtable destination, Hashtable source)
        {
            if (source == null)
                return;
            foreach (DictionaryEntry entry in source)
            {
                string normalizedPath = NormalizeMirrorPath(entry.Key as string);
                if (normalizedPath == null)
                    continue;
                destination[normalizedPath] = Convert.ToUInt32(entry.Value);
            }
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
            using (Mutex allocatorLock = new Mutex(false, MutexName))
            {
                bool lockTaken = false;
                try
                {
                    try { lockTaken = allocatorLock.WaitOne(); }
                    catch (AbandonedMutexException) { lockTaken = true; }
                    EnsureDefaultAllocatorLocked(allocatorPath, defaultContent, validator);
                }
                finally
                {
                    if (lockTaken)
                        allocatorLock.ReleaseMutex();
                }
            }
        }

        // Same as EnsureDefaultAllocator for callers that already hold the
        // shared allocator mutex; does not re-acquire it.
        public static void EnsureDefaultAllocatorLocked(string allocatorPath, string defaultContent, SarcAllocatorFileValidator validator)
        {
            if (string.IsNullOrEmpty(allocatorPath))
                throw new IOException("The SARC allocator path is empty.");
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
            bool malformed;
            return ReadAllocatorValue(path, out malformed);
        }

        // Overload that distinguishes malformed content (permanent rejection)
        // from an IO or sharing failure while opening or reading the file.
        private static uint ReadAllocatorValue(string path, out bool malformed)
        {
            malformed = false;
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
                    {
                        malformed = true;
                        throw new IOException("The SARC allocator file contains a malformed value.");
                    }
                    if (parts[0] == "SARC")
                        foundSarcValue = true;
                }
            }
            if (!foundEndMarker)
            {
                malformed = true;
                throw new IOException("The SARC allocator file is missing its end marker.");
            }
            if (!foundSarcValue)
            {
                malformed = true;
                throw new IOException("The SARC allocator file has no SARC allocation entry.");
            }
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

        // Opens a share-deny-write read handle on an existing mirror. Holding
        // it from validation through atomic replacement blocks an older editor
        // that does not use the allocator mutex from advancing the mirror after
        // validation. FileShare.Read | Delete blocks write opens while still
        // allowing our own File.Replace.
        public static FileStream OpenMirrorReadGuard(string mirrorPath)
        {
            if (string.IsNullOrEmpty(mirrorPath))
                throw new IOException("The SARC allocator mirror path is empty.");
            try
            {
                return new FileStream(mirrorPath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            }
            catch (Exception ex)
            {
                throw new IOException("Could not inspect the SARC allocator mirror at '" + mirrorPath + "': " + ex.Message, ex);
            }
        }

        // Updates the launch-directory mirror only when it still holds the
        // expected snapshot, so a concurrent change cannot be overwritten.
        public static void SynchronizeAllocatorMirror(string mirrorPath, string expectedContent, string content, string tempPath)
        {
            if (string.IsNullOrEmpty(mirrorPath))
                throw new IOException("The SARC allocator mirror path is empty.");
            FileStream mirrorLock = OpenMirrorReadGuard(mirrorPath);
            try
            {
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
            finally
            {
                mirrorLock.Close();
            }
        }
    }
}
