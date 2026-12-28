// ToEE World Builder .NET2 version 2.0.0 Open-Source Edition
// Copyright (C) 2005-2006    Michael Kamensky, all rights reserved.
//
// This program is free software; you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation; either version 2 of the License, or
// (at your option) any later version.
//
// This program is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License
// along with this program; if not, write to the Free Software
// Foundation, Inc., 51 Franklin St, Fifth Floor, Boston, MA  02110-1301  USA

using System;
using System.Collections;
using System.IO;
using System.Security.Cryptography;

namespace ToEE_World_Builder
{
	public enum MobTypes
	{
		Portal,
		Container,
		Scenery,
		Projectile,
		Weapon,
		Ammo,
		Armor,
		Money,
		Food,
		Scroll,
		Key,
		Written,
		Generic,
		PC,
		NPC,
		Trap,
		Bag
	}

	public enum TriState
	{
		True,
		False,
		NotValid
	}

    public class Helper
    {
        public Helper() { }

        // Cryptographic RNG used to seed System.Random for identifier generation.
        // A default-seeded System.Random only uses the clock tick as seed, so two
        // instances created within the same tick yield identical sequences.
        private static readonly RNGCryptoServiceProvider CryptoRng = new RNGCryptoServiceProvider();

        // Returns a System.Random seeded from the OS cryptographic RNG.
        public static Random NewRandom()
        {
            byte[] seed = new byte[4];
            CryptoRng.GetBytes(seed);
            return new Random(BitConverter.ToInt32(seed, 0));
        }

        // Returns true when the value is a plain file name (no directory separators,
        // no invalid file name characters and not a relative path segment).
        public static bool IsSafeFileName(string name)
        {
            if (name == null || name.Length == 0)
                return false;

            if (name == "." || name == "..")
                return false;

            if (name.IndexOf('\\') >= 0 || name.IndexOf('/') >= 0)
                return false;

            if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                return false;

            return true;
        }

        // v1.7.5s1: For Cerulean the Blue: a string of last opened MOB file
        public static string LastOpenedMOB = "";

        public static string InteropPath = "C:\\wb200_il.lri"; // interoperability support for v2.0.0
        public static bool InteropPollingEnabled = true;
        public static bool InteropDeleteWarningShown = false;
        public static Hashtable InteropDeleteRetryAfterByPath = new Hashtable(StringComparer.OrdinalIgnoreCase);
        public static BridgeMailboxCoordinator BridgeMailbox = new BridgeMailboxCoordinator();
        public static string SarcAllocatorPath = "ToEE World Builder.sar";
        private static ArrayList SarcMirrorPaths = new ArrayList();
        private static Hashtable SarcMirrorValidatedValues = new Hashtable(StringComparer.OrdinalIgnoreCase);
        private static ArrayList ReclaimedBridgeClaims = new ArrayList();
        private static ArrayList ReplacementBridgeClaims = new ArrayList();
        private static ArrayList InvalidBridgeClaims = new ArrayList();
        private static Hashtable UnclassifiedBridgeClaims = new Hashtable(StringComparer.Ordinal);
        private static Hashtable UnclassifiedBridgeClaimObjectKeys = new Hashtable(StringComparer.Ordinal);
        private static Hashtable ReplacementBridgeClaimObjectKeys = new Hashtable(StringComparer.Ordinal);
        private static long BridgeDocumentGenerationCounter = 0;

        public delegate string WaypointBridgeObjectKeyProvider();
        public static WaypointBridgeObjectKeyProvider WaypointObjectKeyProvider;

        private static string GetClaimTimeWaypointObjectKey()
        {
            try
            {
                WaypointBridgeObjectKeyProvider provider = WaypointObjectKeyProvider;
                if (provider == null)
                    return null;
                return provider();
            }
            catch (Exception)
            {
                return null;
            }
        }

        public static void SetSarcMirrors(ArrayList mirrorPaths, uint validatedValue)
        {
            ArrayList normalized = new ArrayList();
            Hashtable validated = new Hashtable(StringComparer.OrdinalIgnoreCase);
            Hashtable seen = new Hashtable(StringComparer.OrdinalIgnoreCase);
            if (mirrorPaths != null)
            {
                foreach (object entry in mirrorPaths)
                {
                    string path = entry as string;
                    if (path == null)
                        continue;
                    path = path.Trim();
                    if (path.Length == 0)
                        continue;
                    string normalizedPath = path;
                    try { normalizedPath = Path.GetFullPath(path); }
                    catch (Exception) { }
                    if (seen.ContainsKey(normalizedPath))
                        continue;
                    seen[normalizedPath] = true;
                    normalized.Add(normalizedPath);
                    validated[normalizedPath] = validatedValue;
                }
            }
            SarcMirrorPaths = normalized;
            SarcMirrorValidatedValues = validated;
        }

        public static long NextBridgeDocumentGeneration()
        {
            BridgeDocumentGenerationCounter++;
            return BridgeDocumentGenerationCounter;
        }

        public static long GetInteropMailboxConsumedVersion()
        {
            return BridgeMailbox.ConsumedVersion;
        }

        private static void AcknowledgeInteropMailboxConsumption()
        {
            BridgeMailbox.AcknowledgeConsumption();
        }

        public static bool RecordPresentedInteropConsumption(string publicationKey)
        {
            return BridgeMailbox.TryAcknowledgePresentedConsumption(publicationKey);
        }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct BridgeFileTime
        {
            public uint Low;
            public uint High;
        }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct BridgeFileInformation
        {
            public uint Attributes;
            public BridgeFileTime CreationTime;
            public BridgeFileTime LastAccessTime;
            public BridgeFileTime LastWriteTime;
            public uint VolumeSerialNumber;
            public uint SizeHigh;
            public uint SizeLow;
            public uint NumberOfLinks;
            public uint FileIndexHigh;
            public uint FileIndexLow;
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern IntPtr CreateFile(string fileName, uint desiredAccess, uint shareMode, IntPtr securityAttributes, uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

        [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetFileInformationByHandle(IntPtr fileHandle, out BridgeFileInformation fileInformation);

        [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);

        [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool ReadFile(IntPtr fileHandle, byte[] buffer, uint bytesToRead, out uint bytesRead, IntPtr overlapped);

        [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern bool CreateHardLink(string fileName, string existingFileName, IntPtr securityAttributes);

        public static bool TryCreateHardLink(string existingPath, string newPath)
        {
            try { return CreateHardLink(newPath, existingPath, IntPtr.Zero); }
            catch (Exception) { return false; }
        }

        private static string BuildPublicationKey(BridgeFileInformation info, string message)
        {
            long writeTime = ((long)info.LastWriteTime.High << 32) | info.LastWriteTime.Low;
            long size = ((long)info.SizeHigh << 32) | info.SizeLow;
            return "fh:" + info.VolumeSerialNumber.ToString("X8") + ":" + info.FileIndexHigh.ToString("X8") + ":" + info.FileIndexLow.ToString("X8") + ":" + writeTime.ToString() + ":" + size.ToString() + ":" + (message ?? "");
        }

        public static string TryReadFileIdentityKey(string path)
        {
            if (string.IsNullOrEmpty(path))
                return null;
            IntPtr handle = IntPtr.Zero;
            try
            {
                handle = CreateFile(path, 0, 7, IntPtr.Zero, 3, 0, IntPtr.Zero);
                if (handle == IntPtr.Zero || handle == new IntPtr(-1))
                    return null;
                BridgeFileInformation info;
                if (!GetFileInformationByHandle(handle, out info))
                    return null;
                long writeTime = ((long)info.LastWriteTime.High << 32) | info.LastWriteTime.Low;
                long size = ((long)info.SizeHigh << 32) | info.SizeLow;
                return "id:" + info.VolumeSerialNumber.ToString("X8") + ":" + info.FileIndexHigh.ToString("X8") + ":" + info.FileIndexLow.ToString("X8") + ":" + writeTime.ToString() + ":" + size.ToString();
            }
            catch (Exception)
            {
                return null;
            }
            finally
            {
                if (handle != IntPtr.Zero && handle != new IntPtr(-1))
                {
                    try { CloseHandle(handle); }
                    catch (Exception) { }
                }
            }
        }

        // Reads the command line and its physical publication identity from one
        // open handle. Fails safely (returns false) when Win32 file identity is
        // unavailable instead of guessing from ambiguous metadata.
        private static bool TryReadInteropPublicationFromPath(string path, out string message, out string publicationKey)
        {
            bool terminalRejected;
            return TryReadInteropPublicationFromPath(path, out message, out publicationKey, out terminalRejected);
        }

        private static bool TryReadInteropPublicationFromPath(string path, out string message, out string publicationKey, out bool terminalRejected)
        {
            message = null;
            publicationKey = null;
            terminalRejected = false;
            try
            {
                // Share read+delete (not write): allows mailbox replacement/delete
                // while excluding an in-progress writer from exposing a partial command.
                IntPtr handle = CreateFile(path, 0x80000000, 5, IntPtr.Zero, 3, 0, IntPtr.Zero);
                if (handle == IntPtr.Zero || handle == new IntPtr(-1))
                    return false;
                try
                {
                    BridgeFileInformation info;
                    if (!GetFileInformationByHandle(handle, out info))
                        return false;
                    byte[] buffer = new byte[4096];
                    uint bytesRead;
                    if (!ReadFile(handle, buffer, (uint)buffer.Length, out bytesRead, IntPtr.Zero))
                        return false;
                    int lineLength = 0;
                    while (lineLength < bytesRead && buffer[lineLength] != 13 && buffer[lineLength] != 10)
                        lineLength++;
                    if (lineLength == bytesRead && bytesRead == (uint)buffer.Length)
                    {
                        terminalRejected = true;
                        return false; // reject an overlong/truncated first line terminally
                    }
                    message = System.Text.Encoding.UTF8.GetString(buffer, 0, lineLength);
                    if (message.Length > 0 && message[0] == '﻿')
                        message = message.Substring(1);
                    publicationKey = BuildPublicationKey(info, message);
                    return true;
                }
                finally
                {
                    CloseHandle(handle);
                }
            }
            catch (Exception)
            {
                message = null;
                publicationKey = null;
                return false;
            }
        }

        public static bool TryReadInteropPublicationText(string path, out string message, out bool terminalRejected)
        {
            string publicationKey;
            return TryReadInteropPublicationFromPath(path, out message, out publicationKey, out terminalRejected);
        }

        public static bool TryReadInteropPublication(out string message, out string publicationKey)
        {
            return TryReadInteropPublicationFromPath(InteropPath, out message, out publicationKey);
        }

        private static string ReadInteropPublication(string path, out string message)
        {
            string key;
            if (!TryReadInteropPublicationFromPath(path, out message, out key))
            {
                message = null;
                return null;
            }
            return key;
        }

        public static bool TryReadAcceptedInteropPublication(out string message, out string publicationKey)
        {
            return BridgeMailboxFileOps.TryReadAcceptedPublication(InteropPath, ReadInteropPublication, BridgeMailbox, out message, out publicationKey);
        }

        public static string GetInteropPublicationKey(string path)
        {
            bool terminalRejected;
            return GetInteropPublicationKey(path, out terminalRejected);
        }

        public static string GetInteropPublicationKey(string path, out bool terminalRejected)
        {
            string message;
            string key;
            terminalRejected = false;
            if (!TryReadInteropPublicationFromPath(path, out message, out key, out terminalRejected))
                return null;
            return key;
        }

        // Returns the logical Bridge publication identity for a physical key.
        // Physical mailbox ownership checks must keep using the physical key.
        public static string ResolveBridgePublicationIdentity(string publicationKey)
        {
            return BridgePublicationAliases.Resolve(publicationKey);
        }

        // Registers a verified copied presentation as an alias of the original
        // private claim's logical identity. Returns false if the alias conflicts.
        public static bool RegisterCopiedBridgePublication(string sourcePhysicalKey, string copyPhysicalKey)
        {
            return BridgePublicationAliases.RegisterCopy(sourcePhysicalKey, copyPhysicalKey);
        }

        // If an editor closes while Main has presented its restore, move that
        // exact publication back to a private claim so Main can re-queue it.
        public static void ReclaimPresentedInteropPublication(string closingRecipient)
        {
            if (!BridgeMailbox.AwaitingConsumption)
                return;
            string expectedRecipient = BridgeMailbox.AwaitingRecipient;
            if (string.IsNullOrEmpty(expectedRecipient)
                || !string.Equals(expectedRecipient, closingRecipient, StringComparison.OrdinalIgnoreCase))
                return;
            string expectedKey = BridgeMailbox.AwaitingPublicationKey;
            if (string.IsNullOrEmpty(expectedKey) || !File.Exists(InteropPath))
                return;
            string currentKey = GetInteropPublicationKey(InteropPath);
            if (!string.Equals(currentKey, expectedKey, StringComparison.Ordinal))
                return;
            string claimPath;
            try
            {
                claimPath = BridgeClaimRecovery.CreateClaimPath(InteropPath);
                File.Move(InteropPath, claimPath);
            }
            catch (Exception)
            {
                // Keep presentation state so Main retries while recipient is inactive.
                return;
            }
            string claimTimeObjectKey = GetClaimTimeWaypointObjectKey();
            string movedKey = GetInteropPublicationKey(claimPath);
            if (movedKey == null)
            {
                // Identity unavailable: retain unclassified until priority can be determined.
                UnclassifiedBridgeClaims[claimPath] = expectedKey;
                if (claimTimeObjectKey != null)
                    UnclassifiedBridgeClaimObjectKeys[claimPath] = claimTimeObjectKey;
                else
                    UnclassifiedBridgeClaimObjectKeys.Remove(claimPath);
                BridgeMailbox.PendingRestoreCount++;
                BridgeMailbox.ClearPresentation();
                return;
            }
            if (!string.Equals(movedKey, expectedKey, StringComparison.Ordinal))
            {
                BridgeMailbox.ClearPresentation();
                if (TryReturnClaimToMailbox(claimPath))
                    return;
                // Confirmed replacement: preserve behind existing restores, not as
                // the exact presented restore's front-priority recovery claim.
                ReplacementBridgeClaims.Add(claimPath);
                if (claimTimeObjectKey != null)
                    ReplacementBridgeClaimObjectKeys[claimPath] = claimTimeObjectKey;
                else
                    ReplacementBridgeClaimObjectKeys.Remove(claimPath);
                BridgeMailbox.PendingRestoreCount++;
                System.Windows.Forms.MessageBox.Show("A Bridge publication replaced the presented restore during editor close and could not be returned to the mailbox automatically. It was preserved and queued behind existing restores at:" + Environment.NewLine + Environment.NewLine + claimPath, "Bridge command preserved", System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Warning);
                return;
            }
            ReclaimedBridgeClaims.Add(claimPath);
            BridgeMailbox.PendingRestoreCount++;
            BridgeMailbox.ClearPresentation();
        }

        public static void ReclassifyUnclassifiedBridgeClaims()
        {
            if (UnclassifiedBridgeClaims.Count == 0)
                return;
            ArrayList paths = new ArrayList(UnclassifiedBridgeClaims.Keys);
            foreach (string path in paths)
            {
                string expectedKey = UnclassifiedBridgeClaims[path] as string;
                bool claimExists;
                string probeError;
                if (!TryProbeInteropFile(path, out claimExists, out probeError))
                    continue;
                if (!claimExists)
                {
                    UnclassifiedBridgeClaims.Remove(path);
                    UnclassifiedBridgeClaimObjectKeys.Remove(path);
                    if (BridgeMailbox.PendingRestoreCount > 0)
                        BridgeMailbox.PendingRestoreCount--;
                    continue;
                }
                string actualMessage;
                string actualKey;
                bool terminalRejected;
                if (!TryReadInteropPublicationFromPath(path, out actualMessage, out actualKey, out terminalRejected))
                {
                    if (!terminalRejected)
                        continue;
                    UnclassifiedBridgeClaims.Remove(path);
                    UnclassifiedBridgeClaimObjectKeys.Remove(path);
                    InvalidBridgeClaims.Add(path);
                    if (BridgeMailbox.PendingRestoreCount > 0)
                        BridgeMailbox.PendingRestoreCount--;
                    continue;
                }
                UnclassifiedBridgeClaims.Remove(path);
                string claimTimeObjectKey = UnclassifiedBridgeClaimObjectKeys[path] as string;
                UnclassifiedBridgeClaimObjectKeys.Remove(path);
                if (string.Equals(actualKey, expectedKey, StringComparison.Ordinal))
                    ReclaimedBridgeClaims.Add(path);
                else
                {
                    ReplacementBridgeClaims.Add(path);
                    if (claimTimeObjectKey != null)
                        ReplacementBridgeClaimObjectKeys[path] = claimTimeObjectKey;
                    else
                        ReplacementBridgeClaimObjectKeys.Remove(path);
                }
            }
        }

        public static int PendingReclaimedClaimCount()
        {
            return ReclaimedBridgeClaims.Count + ReplacementBridgeClaims.Count + UnclassifiedBridgeClaims.Count;
        }

        public static ArrayList TakeReclaimedBridgeClaims()
        {
            ArrayList result = ReclaimedBridgeClaims;
            ReclaimedBridgeClaims = new ArrayList();
            return result;
        }

        public static void RequeueReclaimedBridgeClaims(ArrayList claims)
        {
            if (claims == null || claims.Count == 0)
                return;
            ArrayList merged = new ArrayList();
            foreach (object claim in claims)
                merged.Add(claim);
            foreach (object existing in ReclaimedBridgeClaims)
                merged.Add(existing);
            ReclaimedBridgeClaims = merged;
        }

        public static ArrayList TakeReplacementBridgeClaims()
        {
            ArrayList result = ReplacementBridgeClaims;
            ReplacementBridgeClaims = new ArrayList();
            return result;
        }

        public static string TakeReplacementBridgeClaimObjectKey(string path)
        {
            string objectKey = ReplacementBridgeClaimObjectKeys[path] as string;
            ReplacementBridgeClaimObjectKeys.Remove(path);
            return objectKey;
        }

        public static ArrayList TakeInvalidReclaimedBridgeClaims()
        {
            ArrayList result = InvalidBridgeClaims;
            InvalidBridgeClaims = new ArrayList();
            return result;
        }

        public static bool TryProbeInteropFile(string path, out bool exists, out string error)
        {
            exists = false;
            error = null;
            try
            {
                File.GetAttributes(path);
                exists = true;
                return true;
            }
            catch (FileNotFoundException) { return true; }
            catch (DirectoryNotFoundException) { return true; }
            catch (Exception ex) { error = ex.Message; return false; }
        }

        public static bool TryDeleteInteropFile()
        {
            return TryDeleteInteropFile(InteropPath);
        }

        public static bool TryDeleteInteropFile(string path)
        {
            if (string.IsNullOrEmpty(path))
                return true;
            object retryObj = InteropDeleteRetryAfterByPath[path];
            if (retryObj is DateTime && DateTime.UtcNow < (DateTime)retryObj)
                return false;
            try
            {
                File.Delete(path);
                InteropDeleteRetryAfterByPath.Remove(path);
                if (string.Equals(path, InteropPath, StringComparison.OrdinalIgnoreCase))
                    AcknowledgeInteropMailboxConsumption();
                return true;
            }
            catch (Exception ex)
            {
                InteropDeleteRetryAfterByPath[path] = DateTime.UtcNow.AddSeconds(1);
                if (!InteropDeleteWarningShown)
                {
                    InteropDeleteWarningShown = true;
                    System.Windows.Forms.MessageBox.Show("The ToEE-to-WB Bridge file could not be cleared:\n\n" + path + "\n\n" + ex.Message + "\n\nThe pending message was left in place. Bridge polling remains enabled and will retry automatically once the file can be cleared.", "Bridge cleanup failed", System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Warning);
                }
                return false;
            }
        }

        // Atomically claim and verify the public mailbox publication before
        // deleting it, so a replacement that arrives after the editor's read is
        // never deleted as though it were the checked command.
        public static bool TryDeleteInteropPublication(string expectedPublicationKey)
        {
            if (string.IsNullOrEmpty(expectedPublicationKey))
                return false;
            object retryObj = InteropDeleteRetryAfterByPath[InteropPath];
            if (retryObj is DateTime && DateTime.UtcNow < (DateTime)retryObj)
                return false;
            string claimPath;
            try
            {
                claimPath = BridgeClaimRecovery.CreateClaimPath(InteropPath);
                File.Move(InteropPath, claimPath);
            }
            catch (FileNotFoundException)
            {
                return false;
            }
            catch (DirectoryNotFoundException)
            {
                return false;
            }
            catch (Exception ex)
            {
                InteropDeleteRetryAfterByPath[InteropPath] = DateTime.UtcNow.AddSeconds(1);
                if (!InteropDeleteWarningShown)
                {
                    InteropDeleteWarningShown = true;
                    System.Windows.Forms.MessageBox.Show("The ToEE-to-WB Bridge publication could not be claimed for processing." + Environment.NewLine + Environment.NewLine + InteropPath + Environment.NewLine + Environment.NewLine + ex.Message, "Bridge cleanup failed", System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Warning);
                }
                return false;
            }
            string movedKey = GetInteropPublicationKey(claimPath);
            bool matches = string.Equals(movedKey, expectedPublicationKey, StringComparison.Ordinal);
            if (!matches)
            {
                if (TryReturnClaimToMailbox(claimPath))
                    return false;
                ReportUnrecoverableInteropClaim(claimPath, "The moved publication did not match the checked command and the mailbox was occupied by another publication.");
                return false;
            }
            try
            {
                File.Delete(claimPath);
                InteropDeleteRetryAfterByPath.Remove(claimPath);
                InteropDeleteRetryAfterByPath.Remove(InteropPath);
                AcknowledgeInteropMailboxConsumption();
                return true;
            }
            catch (Exception ex)
            {
                if (TryReturnClaimToMailbox(claimPath))
                {
                    InteropDeleteRetryAfterByPath[InteropPath] = DateTime.UtcNow.AddSeconds(1);
                    if (!InteropDeleteWarningShown)
                    {
                        InteropDeleteWarningShown = true;
                        System.Windows.Forms.MessageBox.Show("The checked ToEE-to-WB Bridge publication could not be cleared." + Environment.NewLine + Environment.NewLine + InteropPath + Environment.NewLine + Environment.NewLine + ex.Message, "Bridge cleanup failed", System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Warning);
                    }
                    return false;
                }
                ReportUnrecoverableInteropClaim(claimPath, "The checked publication could not be deleted: " + ex.Message);
                return false;
            }
        }

        private static bool TryReturnClaimToMailbox(string claimPath)
        {
            try
            {
                if (!File.Exists(InteropPath))
                {
                    File.Move(claimPath, InteropPath);
                    return true;
                }
            }
            catch (Exception)
            {
            }
            return false;
        }

        private static void ReportUnrecoverableInteropClaim(string claimPath, string reason)
        {
            InteropPollingEnabled = false;
            System.Windows.Forms.MessageBox.Show("A ToEE-to-WB Bridge publication could not be returned to the mailbox automatically." + Environment.NewLine + Environment.NewLine + claimPath + Environment.NewLine + Environment.NewLine + reason + Environment.NewLine + Environment.NewLine + "Bridge polling has been disabled. Recover or remove that file manually before re-enabling polling.", "Bridge command recovery required", System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Warning);
        }

        // Build a short fixed-length sibling path so staging, backup, and claim
        // names stay within the legacy framework path budget, including the extension.
        public static string GetSiblingTempPath(string targetPath, string extension)
        {
            string directory = Path.GetDirectoryName(targetPath);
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
            int maxTokenLength = availableForName - extension.Length;
            if (maxTokenLength < 1)
                throw new IOException("Could not allocate a temporary sibling path for '" + targetPath + "'.");
            int tokenLength = Math.Min(8, maxTokenLength);
            for (int attempt = 0; attempt < 1000; attempt++)
            {
                string token = Guid.NewGuid().ToString("N").Substring(0, tokenLength);
                string candidate = Path.Combine(fullDirectory, token + extension);
                if (!File.Exists(candidate) && !Directory.Exists(candidate))
                    return candidate;
            }
            throw new IOException("Could not allocate a temporary sibling path for '" + targetPath + "'.");
        }

        // Move the mailbox file out of the polling path to preserve a command
        // that cannot be applied to the current editor target.
        public static string PreserveInteropFile(out string error)
        {
            bool mailboxChanged;
            return BridgeMailboxFileOps.PreserveInteropFile(InteropPath, null, null, GetInteropPublicationKey, BridgeMailbox, out error, out mailboxChanged);
        }

        // Preserve the mailbox file only when it still contains expectedMessage
        // and has expectedPublicationKey. Successful preservation acknowledges
        // mailbox consumption just like deletion.
        public static string PreserveInteropFile(string expectedMessage, string expectedPublicationKey, out string error, out bool mailboxChanged)
        {
            return BridgeMailboxFileOps.PreserveInteropFile(InteropPath, expectedMessage, expectedPublicationKey, GetInteropPublicationKey, BridgeMailbox, out error, out mailboxChanged);
        }

        public static Hashtable Proto_By_ID = new Hashtable();
        public static string SectorName = "NOT_DETECTED";
        public static bool EmbedMode = false;

        public static void MOB_GenerateGUID(out string s_GUID, out byte[] GUID)
        {
            byte[] generator = new byte[16];
            GUID = new byte[24];

            s_GUID = "G_";
            GUID[0] = 0x02;
            GUID[1] = 0x00;
            GUID[2] = 0x00;
            GUID[3] = 0x00;
            GUID[4] = 0x00;
            GUID[5] = 0x00;
            GUID[6] = 0x00;
            GUID[7] = 0x00;

            CryptoRng.GetBytes(generator);

            GUID[11] = generator[0];
            GUID[10] = generator[1];
            GUID[9] = generator[2];
            GUID[8] = generator[3];
            GUID[13] = generator[4];
            GUID[12] = generator[5];
            GUID[15] = generator[6];
            GUID[14] = generator[7];

            for (int j = 16; j < 24; j++)
                GUID[j] = generator[j - 8];

            for (int k = 0; k < 16; k++)
            {
                string s_Elem = generator[k].ToString("X");
                if (s_Elem.Length == 1)
                    s_Elem = "0" + s_Elem;

                if (k == 3 || k == 5 || k == 7 || k == 9)
                    s_GUID += s_Elem + "_";
                else
                    s_GUID += s_Elem;
            }

            return;
        }

        public static byte MOB_BitmapBlockToByte(string BitmapBlock)
        {
            string BitmapReal = "";

            for (int i = 7; i >= 0; i--)
                BitmapReal += BitmapBlock[i];

            return System.Convert.ToByte(BitmapReal, 2);
        }

        public static ArrayList MOB_BitmapToBytes(string Bitmap)
        {
            ArrayList bytes = new ArrayList();

            for (int i = 0; i < Bitmap.Length; i += 8)
            {
                string element = Bitmap.Substring(i, 8);
                bytes.Add(MOB_BitmapBlockToByte(element));
            }

            return bytes;
        }

        public static Int16 MOB_GetNumberOfProperties(string Bitmap)
        {
            Int16 no_props = 0;

            for (int i = 0; i < Bitmap.Length; i++)
            {
                if (Bitmap[i] == '1')
                    no_props++;
            }

            return no_props;
        }

        public static byte[] MOB_ReturnHeader(Int16 Proto_ID)
        {
            byte[] header = new byte[28];
            header[0x00] = 0x77;
            header[0x04] = 0x01;

            byte PROTO_HIGH = (byte)Proto_ID;
            byte PROTO_LOW = (byte)(Proto_ID >> 8);

            header[0x0C] = PROTO_HIGH;
            header[0x0D] = PROTO_LOW;

            return header;
        }

        public static byte[] MOB_ReturnHeader(Int16 Proto_ID, bool MarkAsCompatible)
        {
            // NOTE: This function might have become deprecated since v1.7.x

            byte[] header = new byte[28];
            header[0x00] = 0x77;
            header[0x04] = 0x01;

            byte PROTO_HIGH = (byte)Proto_ID;
            byte PROTO_LOW = (byte)(Proto_ID >> 8);

            header[0x0C] = PROTO_HIGH;
            header[0x0D] = PROTO_LOW;

            // This is used to mark MOB files as 100% compatible with the
            // ToEE World Builder. Files that are marked this way can be
            // safely loaded and saved by the World Builder. Files that
            // don't have this mark can only be inspected, but not loaded/saved.
            // This solution is temporary until all the properties are
            // figured out and saving/loading routines for them are written.
            // R1.3: Marking disabled until further investigation (set to 0x00),
            //       but the 32-bit 0x00 still serves as a compatibility system.
            if (MarkAsCompatible)
            {
                header[0x06] = 0x00;
                header[0x07] = 0x00;
                header[0x08] = 0x00;
                header[0x09] = 0x00;
            }

            return header;
        }

        public static byte[] MOB_ReturnHeader(Int16 Proto_ID, bool DONT_USE_DEPRECATED, bool GenerateObjID)
        {
            byte[] header = new byte[28];
            header[0x00] = 0x77;
            header[0x04] = 0x01;

            byte PROTO_HIGH = (byte)Proto_ID;
            byte PROTO_LOW = (byte)(Proto_ID >> 8);

            header[0x0C] = PROTO_HIGH;
            header[0x0D] = PROTO_LOW;

            if (GenerateObjID)
                header = MOB_GenerateObjID(header);

            return header;
        }

        public static int MOB_GetNumberofBitmapBlocks(MobTypes MobType)
        {
            int Num_Blocks = 4;

            switch (MobType)
            {
                case MobTypes.Portal:
                    Num_Blocks = 4;
                    break;
                case MobTypes.Container:
                    Num_Blocks = 4;
                    break;
                case MobTypes.Scenery:
                    Num_Blocks = 5;
                    break;
                case MobTypes.Projectile:
                    Num_Blocks = 5;
                    break;
                case MobTypes.Weapon:
                    Num_Blocks = 7;
                    break;
                case MobTypes.Ammo:
                    Num_Blocks = 7;
                    break;
                case MobTypes.Armor:
                    Num_Blocks = 8;
                    break;
                case MobTypes.Money:
                    Num_Blocks = 8;
                    break;
                case MobTypes.Food:
                    Num_Blocks = 8;
                    break;
                case MobTypes.Scroll:
                    Num_Blocks = 8;
                    break;
                case MobTypes.Key:
                    Num_Blocks = 9;
                    break;
                case MobTypes.Written:
                    Num_Blocks = 9;
                    break;
                case MobTypes.Generic:
                    Num_Blocks = 9;
                    break;
                case MobTypes.PC:
                    Num_Blocks = 11;
                    break;
                case MobTypes.NPC:
                    Num_Blocks = 13;
                    break;
                case MobTypes.Trap:
                    Num_Blocks = 13;
                    break;
                case MobTypes.Bag:
                    Num_Blocks = 9;
                    break;
                default:
                    throw new Exception("Unexpected Error 001: Undefined mobile type used to create a bitmap!");
            }

            return Num_Blocks;
        }

        public static string MOB_CreateBitmap(MobTypes MobType)
        {
            string Bitmap = "";
            int Num_Blocks = MOB_GetNumberofBitmapBlocks(MobType);

            for (int i = 0; i < Num_Blocks * 32; i++)
                Bitmap += "0";

            return Bitmap;
        }

        public static string MOB_CreateBitmap(int NumberOfBlocks)
        {
            string Bitmap = "";

            for (int i = 0; i < NumberOfBlocks * 32; i++)
                Bitmap += "0";

            return Bitmap;
        }

        public static string MOB_BytesToBitmap(ArrayList bytes)
        {
            string BMP = "";

            foreach (object b in bytes)
            {
                string _BMP = "";
                string _BMP2 = "";

                _BMP = System.Convert.ToString(Byte.Parse(b.ToString()), 2).PadLeft(8, '0');

                for (int i = 7; i >= 0; i--)
                    _BMP2 += _BMP[i];

                BMP += _BMP2;
            }

            return BMP;
        }

        public static string MOB_BytesToBitmap(byte[] bytes)
        {
            string BMP = "";
            foreach (byte b in bytes)
            {
                string _BMP = System.Convert.ToString(b, 2).PadLeft(8, '0');
                string _BMP2 = "";

                for (int i = 7; i >= 0; i--)
                    _BMP2 += _BMP[i];

                BMP += _BMP2;
            }

            return BMP;
        }

        public static TriState MOB_GetPropertyState(string Bitmap, int Property_ID)
        {
            if (Property_ID > Bitmap.Length - 1)
                return TriState.NotValid;

            if (Bitmap[Property_ID] == '1')
                return TriState.True;
            else
                return TriState.False;
        }

        // Keep in mind that the count starts from 1 in MOB_SetProperty, NOT from 0
        public static string MOB_SetProperty(string Bitmap, int Property_ID)
        {
            if (Property_ID > Bitmap.Length - 1)
                return "NOT_VALID";

            Bitmap = Bitmap.Substring(0, Property_ID) + "1" + Bitmap.Substring(Property_ID + 1);

            return Bitmap;
        }

        public static string MOB_ClearProperty(string Bitmap, int Property_ID)
        {
            if (Property_ID > Bitmap.Length - 1)
                return "NOT_VALID";

            Bitmap = Bitmap.Substring(0, Property_ID) + "0" + Bitmap.Substring(Property_ID + 1);

            return Bitmap;
        }

        public static string MOB_ModifyProperty(string Bitmap, int Property_ID, bool Value)
        {
            if (Value == true)
                return MOB_SetProperty(Bitmap, Property_ID);
            else
                return MOB_ClearProperty(Bitmap, Property_ID);
        }

        public static MobTypes GEN_GetMobileType(string MobileTypeString)
        {
            switch (MobileTypeString)
            {
                case "obj_t_portal":
                    return MobTypes.Portal;
                case "obj_t_container":
                    return MobTypes.Container;
                case "obj_t_scenery":
                    return MobTypes.Scenery;
                case "obj_t_projectile":
                    return MobTypes.Projectile;
                case "obj_t_weapon":
                    return MobTypes.Weapon;
                case "obj_t_ammo":
                    return MobTypes.Ammo;
                case "obj_t_armor":
                    return MobTypes.Armor;
                case "obj_t_money":
                    return MobTypes.Money;
                case "obj_t_food":
                    return MobTypes.Food;
                case "obj_t_scroll":
                    return MobTypes.Scroll;
                case "obj_t_key":
                    return MobTypes.Key;
                case "obj_t_written":
                    return MobTypes.Written;
                case "obj_t_generic":
                    return MobTypes.Generic;
                case "obj_t_pc":
                    return MobTypes.PC;
                case "obj_t_npc":
                    return MobTypes.NPC;
                case "obj_t_trap":
                    return MobTypes.Trap;
                case "obj_t_bag":
                    return MobTypes.Bag;
                default:
                    throw new Exception("Unexpected Error 002: Illegal mobile type string was passed to GEN_GetMobileType(string)!");
            }
        }

        // A random mobile object proto ObjID generator, based on random
        // number generation within known limits. This code will serve as a
        // means of making the object more unique in the game memory space.
        public static byte[] MOB_GenerateObjID(byte[] header)
        {
            byte[] header_with_objid = header;
            Random r = NewRandom();
            int objid_mod_1 = r.Next(0x00010101, 0x00FFFFFF);
            int objid_mod_2 = r.Next(0x00010101, 0x00FFFFFF);
            short objid_mod_pre = (short)r.Next(short.MinValue, short.MaxValue);
            byte objid_fpart = (byte)r.Next(0, 255);
            byte objid_fpart_ex = (byte)r.Next(0, 255);
            byte objid_set_prefix = (byte)r.Next(0, 255);

            // set up predefined stuff
            header_with_objid[16] = 0x02;

            // fill bytes 8..11 with objid_mod_1, and 20..23/24..27 with
            // objid_mod_2
            header_with_objid[8] = (byte)objid_mod_1;
            header_with_objid[9] = (byte)(objid_mod_1 >> 8);
            header_with_objid[10] = (byte)(objid_mod_1 >> 16);
            header_with_objid[11] = (byte)(objid_mod_1 >> 24);

            if (objid_fpart > 127)
            {
                // 20..23
                header_with_objid[20] = (byte)objid_mod_2;
                header_with_objid[21] = (byte)(objid_mod_2 >> 8);
                header_with_objid[22] = (byte)(objid_mod_2 >> 16);
                header_with_objid[23] = (byte)(objid_mod_2 >> 24);

                if (objid_fpart_ex > 127)
                {
                    header_with_objid[21] = header_with_objid[9];
                    header_with_objid[22] = header_with_objid[10];
                }
            }
            else
            {
                // 24..27
                header_with_objid[24] = (byte)objid_mod_2;
                header_with_objid[25] = (byte)(objid_mod_2 >> 8);
                header_with_objid[26] = (byte)(objid_mod_2 >> 16);
                header_with_objid[27] = (byte)(objid_mod_2 >> 24);
            }

            // should we set the objid prefix?
            if (objid_set_prefix > 127)
            {
                header_with_objid[6] = (byte)objid_mod_pre;
                header_with_objid[7] = (byte)(objid_mod_pre >> 8);
            }

            return header_with_objid;
        }

        // Sizeable array positioning function. Experimental.
        public static UInt32 MOB_GenerateSARC(bool s_mode)
        {
            if (s_mode)
            {
                using (System.Threading.Mutex allocatorLock = new System.Threading.Mutex(false, "ToEE World Builder SARC Allocator"))
                {
                    bool lockTaken = false;
                    ArrayList mirrorGuards = new ArrayList();
                    try
                    {
                        try { lockTaken = allocatorLock.WaitOne(10000, false); }
                        catch (System.Threading.AbandonedMutexException) { lockTaken = true; }
                        if (!lockTaken)
                            throw new IOException("Timed out waiting for another World Builder session to update the SARC allocator.");
                        // Read-modify-write on the single authoritative allocator
                        // path under the shared mutex so sessions cannot issue or
                        // roll back the same allocation history.
                        string allocatorPath = string.IsNullOrEmpty(SarcAllocatorPath) ? "ToEE World Builder.sar" : SarcAllocatorPath;
                        UInt32 sa_mem_index = SarcAllocator.ReadAllocatorValue(allocatorPath);
                        ArrayList registeredMirrors = SarcAllocator.FilterRegistryMirrorPaths(SarcAllocator.ReadMirrorRegistry(SarcAllocator.GetMirrorRegistryPath(allocatorPath)), allocatorPath);
                        ArrayList activeMirrors = SarcAllocator.MergeMirrorPaths(SarcMirrorPaths, registeredMirrors, allocatorPath);
                        SarcMirrorPaths = activeMirrors;
                        // Merge the session's cached snapshots with the shared on-disk
                        // mirror value list so a validated stale mirror written by another
                        // session is not mistaken for an independently changed one.
                        Hashtable validatedMirrorValues = SarcAllocator.MergeMirrorValidatedValues(SarcMirrorValidatedValues, SarcAllocator.ReadMirrorValidatedValues(allocatorPath));
                        // Open share-deny-write guards for every existing mirror
                        // before validation and hold them through replacement so an
                        // older editor cannot advance a mirror in between.
                        Hashtable guardedMirrors = new Hashtable(StringComparer.OrdinalIgnoreCase);
                        foreach (object entry in activeMirrors)
                        {
                            string mirrorPath = (string)entry;
                            string mirrorProbeError;
                            bool mirrorExists = SarcAllocator.ProbeFileExists(mirrorPath, out mirrorProbeError);
                            if (mirrorProbeError != null)
                                throw new IOException("Could not inspect the SARC allocator mirror at '" + mirrorPath + "': " + mirrorProbeError);
                            if (!mirrorExists)
                                continue;
                            FileStream mirrorGuard = SarcAllocator.OpenMirrorReadGuard(mirrorPath);
                            mirrorGuards.Add(mirrorGuard);
                            guardedMirrors[mirrorPath] = mirrorGuard;
                        }
                        foreach (object entry in activeMirrors)
                        {
                            string mirrorPath = (string)entry;
                            if (!guardedMirrors.ContainsKey(mirrorPath))
                                continue;
                            UInt32 mirrorValue = SarcAllocator.ReadAllocatorValue(mirrorPath);
                            SarcMirrorSyncState mirrorState = SarcAllocator.ClassifyMirrorState(validatedMirrorValues, mirrorPath, sa_mem_index, mirrorValue);
                            if (mirrorState == SarcMirrorSyncState.Divergent)
                                throw new IOException("The SARC allocator mirror at '" + mirrorPath + "' has SARC=" + mirrorValue.ToString() + " but the active allocator at '" + allocatorPath + "' has SARC=" + sa_mem_index.ToString() + "; the mirror changed independently of the active allocation history, refusing to allocate.");
                            // Record the accepted value before the allocator advances so a
                            // failed mirror write can be recovered as a validated stale
                            // snapshot on the next allocation instead of looking divergent.
                            SarcAllocator.RecordValidatedMirrorValue(validatedMirrorValues, mirrorPath, mirrorValue);
                        }
                        UInt32 sa_mem_indexA = SarcAllocator.NextIndex(sa_mem_index, NewRandom().Next(5, 8));
                        string sarcContent = "// FOR THE SAKE OF YOUR OWN SANITY, DO **NOT** MODIFY THIS FILE!!!" + Environment.NewLine +
                            "// MODIFYING THIS FILE CAN CAUSE FATAL ERRORS WHILE SAVING BACK MOBILE OBJECTS !" + Environment.NewLine +
                            Environment.NewLine + "SARC=" + sa_mem_indexA.ToString() + Environment.NewLine + "[END INTERNAL PATCH]" + Environment.NewLine;
                        string allocatorTemp = GetSiblingTempPath(allocatorPath, ".tmp");
                        string allocatorBackup = SarcAllocator.GetBackupPath(allocatorPath);
                        // Persist the accepted snapshots before the authoritative allocator
                        // advances so a later session can recognize a failed mirror write as
                        // a validated stale mirror rather than an independent divergence.
                        SarcAllocator.WriteMirrorValidatedValues(allocatorPath, validatedMirrorValues);
                        SarcAllocator.WriteAllocatorFile(allocatorPath, sarcContent, allocatorTemp, allocatorBackup, null);
                        foreach (object entry in activeMirrors)
                        {
                            string mirrorPath = (string)entry;
                            string mirrorTemp = GetSiblingTempPath(mirrorPath, ".tmp");
                            SarcAllocator.WriteMirrorAllocatorFile(mirrorPath, sarcContent, mirrorTemp);
                            SarcAllocator.RecordValidatedMirrorValue(validatedMirrorValues, mirrorPath, sa_mem_indexA);
                        }
                        SarcMirrorValidatedValues = validatedMirrorValues;
                        return sa_mem_index;
                    }
                    finally
                    {
                        foreach (object guardEntry in mirrorGuards)
                        {
                            try { ((FileStream)guardEntry).Close(); }
                            catch (Exception) { }
                        }
                        if (lockTaken)
                            allocatorLock.ReleaseMutex();
                    }
                }
            }
            else
            {
                // no need to generate SARC, return a 32-bit zero
                return (UInt32)0;
            }
        }

        public static uint GEN_Bitmap_To_UInt32(string Bitmap)
        {
            uint BIT_INT = 0;
            uint BIT_FLAG = 0;

            for (int i = Bitmap.Length - 1; i >= 0; i--)
            {
                BIT_FLAG++;

                if (Bitmap[i] == '1')
                    BIT_INT += (uint)Math.Pow(2, (double)i);
            }

            return BIT_INT;
        }

        public static string GEN_UInt32_To_Bitmap(uint Flags)
        {
            string BITMAP = "";

            for (int i = 0; i < 4; i++)
            {
                byte CURRENT_BYTE = (byte)(Flags >> (8 * i));
                string _BMP = System.Convert.ToString(CURRENT_BYTE, 2).PadLeft(8, '0');
                string _BMP2 = "";

                for (int j = 7; j >= 0; j--)
                    _BMP2 += _BMP[j];

                BITMAP += _BMP2;
            }

            return BITMAP;
        }

        // a 64-bit version of the function above
        public static string GEN_UInt64_To_Bitmap(UInt64 Flags)
        {
            string BITMAP = "";

            for (int i = 0; i < 8; i++)
            {
                byte CURRENT_BYTE = (byte)(Flags >> (8 * i));
                string _BMP = System.Convert.ToString(CURRENT_BYTE, 2).PadLeft(8, '0');
                string _BMP2 = "";

                for (int j = 7; j >= 0; j--)
                    _BMP2 += _BMP[j];

                BITMAP += _BMP2;
            }

            return BITMAP;
        }

        public static UInt64 GEN_GetComp2(int number)
        {
            return (UInt64)(Math.Pow(2, number) - 1);
        }

        // Write an extended complement to 2
        public static void GetComp2Ex(BinaryWriter w_mob, uint no_entries)
        {
            uint ex_fillers = no_entries / 32;
            uint c_highest = no_entries % 32;

            w_mob.Write(ex_fillers + 1);

            for (int i = 0; i < ex_fillers; i++)
                w_mob.Write((uint)0xFFFFFFFF);

            uint final_mod = (uint)Math.Pow(2, (double)c_highest) - 1;
            w_mob.Write(final_mod);
        }

        // Gen a size of an extended complement to 2
        public static uint GetSizeofComp2Ex(uint no_entries)
        {
            return (no_entries / 32) + 1;

        }

        public static string GEN_ConvertBytesToStringGUID(byte[] GUID_bytes)
        {
            string s_GUID = "G_";

            s_GUID += GUID_bytes[11].ToString("X").PadLeft(2, '0');
            s_GUID += GUID_bytes[10].ToString("X").PadLeft(2, '0');
            s_GUID += GUID_bytes[9].ToString("X").PadLeft(2, '0');
            s_GUID += GUID_bytes[8].ToString("X").PadLeft(2, '0');
            s_GUID += "_";
            s_GUID += GUID_bytes[13].ToString("X").PadLeft(2, '0');
            s_GUID += GUID_bytes[12].ToString("X").PadLeft(2, '0');
            s_GUID += "_";
            s_GUID += GUID_bytes[15].ToString("X").PadLeft(2, '0');
            s_GUID += GUID_bytes[14].ToString("X").PadLeft(2, '0');
            s_GUID += "_";
            s_GUID += GUID_bytes[16].ToString("X").PadLeft(2, '0');
            s_GUID += GUID_bytes[17].ToString("X").PadLeft(2, '0');
            s_GUID += "_";
            s_GUID += GUID_bytes[18].ToString("X").PadLeft(2, '0');
            s_GUID += GUID_bytes[19].ToString("X").PadLeft(2, '0');
            s_GUID += GUID_bytes[20].ToString("X").PadLeft(2, '0');
            s_GUID += GUID_bytes[21].ToString("X").PadLeft(2, '0');
            s_GUID += GUID_bytes[22].ToString("X").PadLeft(2, '0');
            s_GUID += GUID_bytes[23].ToString("X").PadLeft(2, '0');
            return s_GUID;
        }

        // Convert an UInt32 flag value into a set of bytes
        // (for sector wall flag setup routine)
        public static byte[] GEN_ConvertFlagsToByteArray(uint flags)
        {
            byte[] bytes = new byte[4];

            bytes[0] = (byte)flags;
            bytes[1] = (byte)(flags >> 8);
            bytes[2] = (byte)(flags >> 16);
            bytes[3] = (byte)(flags >> 24);

            return bytes;
        }

        // SECTOR HELPER ROUTINES
        public static UInt32 SEC_GetSecNameFromXY(int Sec_X, int Sec_Y)
        {
            int X = Sec_X * 4;
            int Y = Sec_Y;

            string S = X.ToString("X").PadLeft(2, '0') + "0000" + Y.ToString("X").PadLeft(2, '0');

            uint U = System.Convert.ToUInt32(S, 16);

            return U;
        }

        public static UInt32 SEC_GetSectorCorrespondence(int World_Y, int World_X)
        {
            uint u = 0;

            int Sec_X = World_X / 64;
            int Sec_Y = World_Y / 64;

            Sec_X *= 4;
            string S = Sec_X.ToString("X").PadLeft(2, '0') + "0000" + Sec_Y.ToString("X").PadLeft(2, '0');
            u = System.Convert.ToUInt32(S, 16);

            return u;
        }

        public static void SEC_CreateEmptySectorFile(BinaryWriter w_sec)
        {
            w_sec.Write((int)0); // No lights

            for (int i = 0; i < 4096; i++)
            {
                w_sec.Write((UInt64)2); // Sector tile data
                w_sec.Write((UInt64)0);
            }

            w_sec.Write((int)1);
            w_sec.Write((short)4);
            w_sec.Write((byte)0xAA);

            for (int j = 0; j < 45; j++)
                w_sec.Write((byte)0);
        }

        public static bool TryParseSectorId(string sectorName, out uint sectorId)
        {
            sectorId = 0;
            long parsed;
            if (string.IsNullOrEmpty(sectorName) || !long.TryParse(sectorName, out parsed))
                return false;
            if (parsed < int.MinValue || parsed > uint.MaxValue)
                return false;
            sectorId = unchecked((uint)parsed);
            return true;
        }

        private static string GetSectorHexId(string sectorName)
        {
            uint sectorId;
            if (!TryParseSectorId(sectorName, out sectorId))
                throw new FormatException("Invalid sector id: " + sectorName);
            return sectorId.ToString("X").PadLeft(8, '0');
        }

        public static void SEC_GetXY(string sectorName, ref int X, ref int Y)
        {
            string sectorNameX = GetSectorHexId(sectorName);
            string sectorX = sectorNameX.Substring(0, 2);
            string sectorY = sectorNameX.Substring(6, 2);

            X = System.Convert.ToInt32(sectorX, 16) / 4;
            Y = System.Convert.ToInt32(sectorY, 16);

            return;
        }

        // NOTE: in fact, minX and minY are reversed here... as well as
        // maxX and maxY... sorry
        public static void Sec_GetMinMax(string sectorName, ref int minX, ref int maxX, ref int minY, ref int maxY)
        {
            string sectorNameX = GetSectorHexId(sectorName);
            string sectorX = sectorNameX.Substring(0, 2);
            string sectorY = sectorNameX.Substring(6, 2);

            int X = System.Convert.ToInt32(sectorX, 16) / 4;
            int Y = System.Convert.ToInt32(sectorY, 16);

            minX = 64 * X;
            maxX = (64 * (X + 1)) - 1;
            minY = 64 * Y;
            maxY = (64 * (Y + 1)) - 1;

            return;
        }

        // Sector data
        public static ArrayList SectorTiles = new ArrayList();
        public static ArrayList SectorLights = new ArrayList();
        public static ArrayList SectorObjects = new ArrayList();
        public static ArrayList SectorLightsChunk = new ArrayList();

        public static void SEC_CreateNewData()
        {
            // Modifies sector data variables
            SectorLights = new ArrayList();
            SectorTiles = new ArrayList();
            SectorObjects = new ArrayList();
            SectorLightsChunk = new ArrayList();

            byte[] tiledata = new byte[16];
            tiledata[0] = 0x02;

            for (int j = 1; j < 16; j++)
                tiledata[j] = 0x00;

            for (int i = 0; i < 4096; i++)
            {
                SectorTiles.Add(tiledata);
            }

            for (int k = 0; k < 4; k++)
                SectorObjects.Add((byte)0x00);
        }

        public static void SEC_WriteUnknownEmptyAreas(BinaryWriter w_sec)
        {
            w_sec.Write((int)1);
            w_sec.Write((short)4);
            w_sec.Write((byte)0xAA);

            for (int j = 0; j < 41; j++)
                w_sec.Write((byte)0);
        }

        public static void SEC_SetTileData(int X, int Y, byte[] tiledata)
        {
            if (X < 0 || X > 63 || Y < 0 || Y > 63)
                return;

            // FIXME: Tile position in an array of tiles?
            int target = Y * 64 + X;

            Helper.SectorTiles[target] = tiledata;
        }

        public static byte[] SEC_MakeTileData(byte STEP_SOUND, byte b1, byte b2, byte b3, byte b4, byte b5, byte b6, byte b7, byte b8, byte b9, byte b10, byte b11, byte b12, byte b13, byte b14, byte b15)
        {
            byte[] tiledata = new byte[16];

            tiledata[0] = STEP_SOUND;
            tiledata[1] = b1;
            tiledata[2] = b2;
            tiledata[3] = b3;
            tiledata[4] = b4; /* +WALL FLAGS+ */
            tiledata[5] = b5;
            tiledata[6] = b6;
            tiledata[7] = b7; /* -WALL FLAGS- */
            tiledata[8] = b8;
            tiledata[9] = b9;
            tiledata[10] = b10;
            tiledata[11] = b11;
            tiledata[12] = b12;
            tiledata[13] = b13;
            tiledata[14] = b14;
            tiledata[15] = b15;

            return tiledata;
        }

        // VERIFY: Double-check how well this works!
        public static bool SEC_SetTileDataRange(int minX, int maxX, int minY, int maxY, byte[] tiledata)
        {
            bool IS_VALID_RECT = true;

            if (minX < 0 || minX > 63 || maxX < 0 || maxX > 63 || minY < 0 || minY > 63 || maxY < 0 || maxY > 63)
            {
                IS_VALID_RECT = false;
                return IS_VALID_RECT;
            }

            for (int y = minY; y <= maxY; y++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    SEC_SetTileData(x, y, tiledata);
                }
            }

            return IS_VALID_RECT;
        }

        // SVB UTILITY ROUTINES
        // SVB Format: each SVB file is 18432 bytes long
        //             the total bitmap size in SVB is, thus, 147456 bits long
        //             (internal: it's exactly 4608 blocks)
        //             Y*64+X load order, 9 semi-tiles per tile, 4-bit semi-tiles
        public static string SVB_NewBitmap()
        {
            string SVB_BMP = "";

            for (int i = 0; i < 1152; i++)
                SVB_BMP += "00000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000";

            return SVB_BMP;
        }

        // Return the location of the first bit belonging to the (X,Y) tile
        // in a sector visibility block bitmap
        public static int SVB_GetTileAddress(int X, int Y)
        {
            if (X < 0 || X > 63 || Y < 0 || Y > 63)
                return -1;

            /* Updated (v1.7.5q): totally rewrote the SVB tile_loc to match the correct value
             *                    Now tile_loc points to the upper left (UL) bit of the tile
             *                    UL = 576*4*Y + 3*4*X
             *                    UM = (576*4*Y + 3*4*X) + 4
             *                    UR = (576*4*Y + 3*4*X) + 8
             *                    ML = (576*4*Y + 3*4*X) + 192
             *                    MM = (576*4*Y + 3*4*X) + 192 + 4
             *                    MR = (576*4*Y + 3*4*X) + 192 + 8
             *                    LL = (576*4*Y + 3*4*X) + 384
             *                    LM = (576*4*Y + 3*4*X) + 384 + 4
             *                    LR = (576*4*Y + 3*4*X) + 384 + 8
             */
            int tile_loc = 2304 * Y + 12 * X;
            return tile_loc;
        }

        public static string SVB_SetPropertyLine(string Bitmap, string DestBitmap, int Property_ID)
        {
            if (Property_ID > Bitmap.Length - 36)
                return "NOT_VALID";

            Bitmap = Bitmap.Substring(0, Property_ID) + DestBitmap + Bitmap.Substring(Property_ID + 36);

            return Bitmap;
        }

        // HSD-SPECIFIC ROUTINES
        public static byte[] HSD_Tiles;

        public static byte[] HSD_NewArray()
        {
            byte[] HSD = new byte[36864];

            for (int i = 0; i < HSD.Length; i++)
                HSD[i] = 0x00; // initialize

            return HSD;
        }

        public static bool HSD_CheckIsSaveNecessary()
        {
            for (int i = 0; i < HSD_Tiles.Length; i++)
            {
                if (HSD_Tiles[i] != 0x00) // it's necessary to save
                    return true;
            }

            return false;
        }

        public static int HSD_GetTileAddress(int X, int Y)
        {
            if (X < 0 || X > 63 || Y < 0 || Y > 63)
                return -1;

            int tile_loc = ((Y * 64 + X) * 9) + 1;
            return tile_loc;
        }

        public static void HSD_ModifyProperty(int tile_ptr, bool source)
        {
            if (source == true)
                Helper.HSD_Tiles[tile_ptr] = 0x24;
            else
                Helper.HSD_Tiles[tile_ptr] = 0x00;
        }

        public static void HSD_ModifyProperty(int tile_ptr, bool source, byte neg_height)
        {
            if (source == true)
                Helper.HSD_Tiles[tile_ptr] = neg_height;
            else
                Helper.HSD_Tiles[tile_ptr] = 0x00;
        }

        // SECTOR LIGHTS CODE
        // Light info. Must be exactly 108 bytes long.
        // * THIS CODE IS OUTDATED AND IS LEFT ONLY FOR COMPATIBILITY WITH OTHER FACILITIES *
        // * OF THE TOEEWB SECTOR EDITOR *

        // + outdated code +
        public struct LightInfo
        {
            public uint unknown1; // 4
            public uint unknown2; // 8
            public uint unknown3_ltype; // 12
            public uint unknown4_flags; // 16
            public byte red; // 17
            public byte blue; // 18
            public byte green; // 19
            public byte unknown5; // 20
            public uint unknown6; // 24
            public uint loc_x; // 28
            public uint loc_y; // 32
            public float ofs_x; // 36
            public float ofs_y; // 40
            public float ofs_z; // 44
            public float unknown7; // 48
            public float unknown8; // 52
            public float unknown9; // 56
            public float radius; // 60
            public float unknown10; // 64
            public uint unknown11; // 68
            public uint unknown12; // 72
            public uint unknown13; // 76
            public float unknown14_start_angle; // 80
            public float unknown15_end_angle; // 84
            public float unknown16; // 88
            public float unknown17_facing_x; // 92
            public float unknown18_facing_y; // 96
            public float unknown19_facing_z; // 100
            public float unknown20_affects_color; // 104
            public uint unknown21; // 108
            /* ERROR LEVEL */
            public int struct_errorlevel;
        }

        public static void SaveLight(BinaryWriter buf, LightInfo light)
        {
            buf.Write(light.unknown1); // 4
            buf.Write(light.unknown2); // 8
            buf.Write(light.unknown3_ltype); // 12
            buf.Write(light.unknown4_flags); // 16
            buf.Write(light.red); // 17
            buf.Write(light.blue); // 18
            buf.Write(light.green); // 19
            buf.Write(light.unknown5); // 20
            buf.Write(light.unknown6); // 24
            buf.Write(light.loc_x); // 28
            buf.Write(light.loc_y); // 32
            buf.Write(light.ofs_x); // 36
            buf.Write(light.ofs_y); // 40
            buf.Write(light.ofs_z); // 44
            buf.Write(light.unknown7); // 48
            buf.Write(light.unknown8); // 52
            buf.Write(light.unknown9); // 56
            buf.Write(light.radius); // 60
            buf.Write(light.unknown10); // 64
            buf.Write(light.unknown11); // 68
            buf.Write(light.unknown12); // 72
            buf.Write(light.unknown13); // 76
            buf.Write(light.unknown14_start_angle); // 80
            buf.Write(light.unknown15_end_angle); // 84
            buf.Write(light.unknown16); // 88
            buf.Write(light.unknown17_facing_x); // 92
            buf.Write(light.unknown18_facing_y); // 96
            buf.Write(light.unknown19_facing_z); // 100
            buf.Write(light.unknown20_affects_color); // 104
            buf.Write(light.unknown21); // 108
        }

        public static void LoadLight(BinaryReader buf, ref LightInfo light)
        {
            light = new LightInfo();

            light.unknown1 = buf.ReadUInt32();
            light.unknown2 = buf.ReadUInt32();
            light.unknown3_ltype = buf.ReadUInt32();
            light.unknown4_flags = buf.ReadUInt32();
            light.red = buf.ReadByte();
            light.blue = buf.ReadByte();
            light.green = buf.ReadByte();
            light.unknown5 = buf.ReadByte();
            light.unknown6 = buf.ReadUInt32();
            light.loc_x = buf.ReadUInt32();
            light.loc_y = buf.ReadUInt32();
            light.ofs_x = buf.ReadSingle();
            light.ofs_y = buf.ReadSingle();
            light.ofs_z = buf.ReadSingle();
            light.unknown7 = buf.ReadSingle();
            light.unknown8 = buf.ReadSingle();
            light.unknown9 = buf.ReadSingle();
            light.radius = buf.ReadSingle();
            light.unknown10 = buf.ReadSingle();
            light.unknown11 = buf.ReadUInt32();
            light.unknown12 = buf.ReadUInt32();
            light.unknown13 = buf.ReadUInt32();
            light.unknown14_start_angle = buf.ReadSingle();
            light.unknown15_end_angle = buf.ReadSingle();
            light.unknown16 = buf.ReadSingle();
            light.unknown17_facing_x = buf.ReadSingle();
            light.unknown18_facing_y = buf.ReadSingle();
            light.unknown19_facing_z = buf.ReadSingle();
            light.unknown20_affects_color = buf.ReadSingle();
            light.unknown21 = buf.ReadUInt32();
        }
        // - outdated code -

        // WAYPOINT STRUCTURE.
        public struct WaypointInfo
        {
            public uint flags; // FLAGS
            public uint X; // 2
            public uint Y; // 3
            public float Xofs; // 4
            public float Yofs; // 5
            public float Rotation; // 6
            //public uint z5; // 7
            //public uint z6; // 8
            public byte anim1; // 8 animation indices per waypoint
            public byte anim2;
            public byte anim3;
            public byte anim4;
            public byte anim5;
            public byte anim6;
            public byte anim7;
            public byte anim8;
            public uint delay; // 9
            public uint z8; // 10
            public uint z9; // 11
            public uint z10; // 12
            public uint z11; // 13
            public uint z12; // 14
            public uint z13; // 15
            public uint z14; // 16
        }

        public static void SaveWaypoint(BinaryWriter buf, WaypointInfo way)
        {
            buf.Write(way.flags);
            buf.Write(way.X);
            buf.Write(way.Y);
            buf.Write(way.Xofs);
            buf.Write(way.Yofs);
            buf.Write(way.Rotation);
            buf.Write(way.anim1);
            buf.Write(way.anim2);
            buf.Write(way.anim3);
            buf.Write(way.anim4);
            buf.Write(way.anim5);
            buf.Write(way.anim6);
            buf.Write(way.anim7);
            buf.Write(way.anim8);
            buf.Write(way.delay);
            buf.Write(way.z8);
            buf.Write(way.z9);
            buf.Write(way.z10);
            buf.Write(way.z11);
            buf.Write(way.z12);
            buf.Write(way.z13);
            buf.Write(way.z14);
        }

        public static WaypointInfo LoadWaypoint(BinaryReader buf)
        {
            WaypointInfo way = new WaypointInfo();

            way.flags = buf.ReadUInt32();
            way.X = buf.ReadUInt32();
            way.Y = buf.ReadUInt32();
            way.Xofs = buf.ReadSingle();
            way.Yofs = buf.ReadSingle();
            way.Rotation = buf.ReadSingle();
            way.anim1 = buf.ReadByte();
            way.anim2 = buf.ReadByte();
            way.anim3 = buf.ReadByte();
            way.anim4 = buf.ReadByte();
            way.anim5 = buf.ReadByte();
            way.anim6 = buf.ReadByte();
            way.anim7 = buf.ReadByte();
            way.anim8 = buf.ReadByte();
            way.delay = buf.ReadUInt32();
            way.z8 = buf.ReadUInt32();
            way.z9 = buf.ReadUInt32();
            way.z10 = buf.ReadUInt32();
            way.z11 = buf.ReadUInt32();
            way.z12 = buf.ReadUInt32();
            way.z13 = buf.ReadUInt32();
            way.z14 = buf.ReadUInt32();

            return way;
        }

        public static WaypointInfo CreateWaypoint(uint X, uint Y, byte a1, byte a2, byte a3, byte a4, byte a5, byte a6, byte a7, byte a8, float ROT, uint DELAY, bool IsAnimated, bool IsRotated, bool IsDelayed)
        {
            WaypointInfo way = new WaypointInfo();
            way.X = X;
            way.Y = Y;

            // set the flags
            way.flags = 0;
            if (IsRotated)
                way.flags += 1;
            if (IsDelayed)
                way.flags += 2;
            if (IsAnimated)
                way.flags += 4;

            way.anim1 = a1;
            way.anim2 = a2;
            way.anim3 = a3;
            way.anim4 = a4;
            way.anim5 = a5;
            way.anim6 = a6;
            way.anim7 = a7;
            way.anim8 = a8;

            way.Rotation = ROT;
            way.delay = DELAY;

            return way;
        }

        // Light structures for the Extended Sector Light Editor

        // A structure defining three a 3-dimensional (x,y,z) vector
        public struct Vector3
        {
            public float x;
            public float y;
            public float z;
        }

        // Light flags
        public uint LGT_STATUS_1 = 0x00000001;
        public uint LGT_STATUS_2 = 0x00000002;
        public uint LGT_ANIMATED = 0x00000004;
        public uint LGT_VIEW_CONTROLS = 0x00000008;
        public uint LGT_EXTENDED_LIGHT = 0x00000010;
        public uint LGT_PARTICLE_SYSTEM = 0x00000020;

        // A basic 64-byte light. A structure that must be defined for all lights.
        public struct LightBasic
        {
            public UInt64 handle;  // must always be 0x0?
            public UInt32 flags;   // light flags
            public UInt32 type;    // light type
            public byte red;       // red
            public byte green;     // green
            public byte blue;      // blue
            public byte padding1;  // padding area (has no effect)
            public UInt32 padding2; // padding area (has no effect)
            public UInt32 x;         // coordinate X
            public UInt32 y;         // coordinate Y
            public float ofs_x;     // offset X
            public float ofs_y;     // offset Y
            public float height;    // offset Z (height)
            public Vector3 direction; // direction of the light
            public float range;       // light range
            public float angle;       // light angle
        }

        // Particle system substructure.
        public struct PartSys
        {
            public UInt32 hash_id;  // hash ID for the particle system name
            public UInt32 id;       // ID of the particle system
        }

        // Primary light structure. Used for all light types and wraps a basic light. 72 bytes long.
        public struct LightPrimary
        {
            public LightBasic light1; // primary light
            public PartSys partsys1; // primary light particle system
        }

        // Secondary light structure. Used only for certain light types.
        public struct LightSecondary
        {
            public UInt32 type;     // light type
            public byte red;        // red
            public byte green;      // green
            public byte blue;       // blue
            public byte padding1;   // padding area (has no effect)
            public Vector3 direction; // direction of the light
            public float range;       // light range
            public float angle;       // light angle
            public PartSys partsys2; // secondary light particle system
        }

        // Extended light structure. Incorporates both the primary and the secondary lights. 108 bytes long.
        // It is recommended to use this structure in any case, and write back necessary parts of the light
        // per the flags and type.
        public struct LightEx
        {
            public LightPrimary light_pri;
            public LightSecondary light_sec;
        }

        // Hash function - HashPJW. Returns a 32-bit uint value from a string.
        public static uint hashpjw(string ptr)
        {
            uint val = 0;

            for (int i = 0; i < ptr.Length; i++)
            {
                uint tmp;
                val = (val << 4) + ptr[i];

                tmp = (val & 0xf0000000);
                if (tmp != 0)
                {
                    val = val ^ (tmp >> 24);
                    val = val ^ tmp;
                }
            }
            return val;
        }

        // ElfHash - another hashing function. Used for lights.
        public static uint HashID_Generate(string str)
        {

            uint h = 0, g;
            for (int i = 0; i < str.Length; i++)
            {
                uint cur = (uint)str[i];
                if (cur >= 'a' && cur <= 'z') cur -= ('a' - 'A');
                h = (h << 4) + cur;
                g = h & 0xF0000000;
                if (g != 0)
                    h ^= g >> 24;
                h &= ~g;
            }
            return h;
        }

        // DC/rank functions
        public static int DC_BITS = 0x0000007F;
        public static int DC_POS = 0;
        public static int RANK_BITS = 0x00003F80;
        public static int RANK_POS = 7;

        public static int GET_DC(int target)
        {
            return (((target) & DC_BITS) >> DC_POS);
        }

        public static int GET_RANK(int target)
        {
            return (((target) & RANK_BITS) >> RANK_POS);
        }

        public static int MAKE_DC(int x, int dc)
        {
            return (((x) & ~DC_BITS) | (((dc) & (DC_BITS >> DC_POS))) << DC_POS);
        }

        public static int MAKE_RANK(int x, int r)
        {
            return (((x) & ~RANK_BITS) | (((r) & (RANK_BITS >> RANK_POS))) << RANK_POS);
        }

        // Generator functions
        public static int GENERATOR_BITS = 0x07F80000;
        public static int GENERATOR_POS = 19;
        public static int SPAWNMAX_BITS = 0x0007C000;
        public static int SPAWNMAX_POS = 14;
        public static int TOTAL_BITS = 0x00003F80;
        public static int TOTAL_POS = 7;
        public static int NPCGEN_BITS = 0x00E00000;
        public static int NPCGEN_POS = 21;

        public static int GET_GENID(int target)
        {
            return (((target) & GENERATOR_BITS) >> GENERATOR_POS);
        }

        public static int GET_SPAWNMAX(int target)
        {
            return (((target) & SPAWNMAX_BITS) >> SPAWNMAX_POS);
        }

        public static int GET_TOTAL(int target)
        {
            return (((target) & TOTAL_BITS) >> TOTAL_POS);
        }

        public static int GET_NPCGEN(int target)
        {
            return (((target) & NPCGEN_BITS) >> NPCGEN_POS);
        }

        public static int MAKE_GENID(int x, int gid)
        {
            return (((x) & ~GENERATOR_BITS) | (((gid) & (GENERATOR_BITS >> GENERATOR_POS))) << GENERATOR_POS);
        }

        public static int MAKE_SPAWNMAX(int x, int max)
        {
            return (((x) & ~SPAWNMAX_BITS) | (((max) & (SPAWNMAX_BITS >> SPAWNMAX_POS))) << SPAWNMAX_POS);
        }

        public static int MAKE_TOTAL(int x, int tot)
        {
            return (((x) & ~TOTAL_BITS) | (((tot) & (TOTAL_BITS >> TOTAL_POS))) << TOTAL_POS);
        }

        public static int MAKE_NPCGEN(int x, int ngen)
        {
            return (((x) & ~NPCGEN_BITS) | (((ngen) & (NPCGEN_BITS >> NPCGEN_POS))) << NPCGEN_POS);
        }
    }
}
