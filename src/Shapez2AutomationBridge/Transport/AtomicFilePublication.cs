#nullable enable
using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace Shapez2AutomationBridge;

internal static class AtomicFilePublication
{
    private const uint DeleteAccess = 0x00010000;
    private const uint ShareRead = 0x00000001;
    private const uint ShareWrite = 0x00000002;
    private const uint ShareDelete = 0x00000004;
    private const uint OpenExisting = 3;
    private const uint FileFlagOpenReparsePoint = 0x00200000;
    private const uint FileFlagBackupSemantics = 0x02000000;
    private const uint CreateFileFlags = FileFlagOpenReparsePoint | FileFlagBackupSemantics;
    private const int FileRenameInfoEx = 22;
    private const uint RenameReplaceIfExists = 0x00000001;
    private const uint RenamePosixSemantics = 0x00000002;
    private const int ErrorAccessDenied = 5;
    private const int ErrorSharingViolation = 32;
    private const int MaxWindowsRenameAttempts = 6;

    internal static int RenameInformationClass => FileRenameInfoEx;
    internal static uint RenameFlags => RenameReplaceIfExists | RenamePosixSemantics;
    internal static int RenameFileNameOffset => (IntPtr.Size == 8 ? 8 : 4) + IntPtr.Size + sizeof(uint);

    internal static void WriteTextAtomic(string path, string text)
    {
        if (path == null)
            throw new ArgumentNullException(nameof(path));
        if (text == null)
            throw new ArgumentNullException(nameof(text));

        string fullPath = Path.GetFullPath(path);
        string directory = Path.GetDirectoryName(fullPath)!;
        string temporaryPath = Path.Combine(
            directory,
            $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");

        try
        {
            using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream, Encoding.UTF8))
            {
                writer.Write(text);
            }

            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                ReplaceByWindowsRenameEx(temporaryPath, fullPath);
            }
            else
            {
#if NET5_0_OR_GREATER
                // POSIX rename(2) atomically replaces an existing target while preserving held open read descriptors.
                File.Move(temporaryPath, fullPath, overwrite: true);
#else
                if (File.Exists(fullPath))
                {
                    File.Replace(temporaryPath, fullPath, destinationBackupFileName: null, ignoreMetadataErrors: true);
                }
                else
                {
                    File.Move(temporaryPath, fullPath);
                }
#endif
            }
        }
        finally
        {
            if (File.Exists(temporaryPath))
                File.Delete(temporaryPath);
        }
    }

    internal static FileStream OpenReadShared(string path)
    {
        return new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);
    }

    private static void ReplaceByWindowsRenameEx(string sourcePath, string destinationPath)
    {
        using (SafeFileHandle source = CreateFileW(
                   sourcePath,
                   DeleteAccess,
                   ShareRead | ShareWrite | ShareDelete,
                   IntPtr.Zero,
                   OpenExisting,
                   CreateFileFlags,
                   IntPtr.Zero))
        {
            if (source.IsInvalid)
            {
                int error = Marshal.GetLastWin32Error();
                throw new IOException(
                    $"Could not open staged snapshot '{sourcePath}' for publication (Win32 {error}).",
                    new Win32Exception(error));
            }

            byte[] nulTerminatedDestination = Encoding.Unicode.GetBytes(destinationPath + "\0");
            int fileNameLength = nulTerminatedDestination.Length - sizeof(char);
            int rootDirectoryOffset = IntPtr.Size == 8 ? 8 : 4;
            int fileNameLengthOffset = rootDirectoryOffset + IntPtr.Size;
            int fileNameOffset = fileNameLengthOffset + sizeof(uint);
            int bufferSize = fileNameOffset + nulTerminatedDestination.Length;
            IntPtr information = Marshal.AllocHGlobal(bufferSize);
            try
            {
                for (int offset = 0; offset < bufferSize; offset++)
                    Marshal.WriteByte(information, offset, 0);

                Marshal.WriteInt32(
                    information,
                    0,
                    unchecked((int)RenameFlags));
                Marshal.WriteInt32(information, fileNameLengthOffset, fileNameLength);
                Marshal.Copy(nulTerminatedDestination, 0, IntPtr.Add(information, fileNameOffset), nulTerminatedDestination.Length);

                for (int attempt = 0; ; attempt++)
                {
                    if (SetFileInformationByHandle(source, FileRenameInfoEx, information, (uint)bufferSize))
                        break;

                    int error = Marshal.GetLastWin32Error();
                    if ((error == ErrorAccessDenied || error == ErrorSharingViolation) && attempt + 1 < MaxWindowsRenameAttempts)
                    {
                        Thread.Sleep((attempt + 1) * 5);
                        continue;
                    }

                    throw new IOException(
                        $"Atomic snapshot replacement failed for '{destinationPath}' (Win32 {error}).",
                        new Win32Exception(error));
                }
            }
            finally
            {
                Marshal.FreeHGlobal(information);
            }
        }
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(
        string fileName,
        uint desiredAccess,
        uint shareMode,
        IntPtr securityAttributes,
        uint creationDisposition,
        uint flagsAndAttributes,
        IntPtr templateFile);

    [DllImport("kernel32.dll", EntryPoint = "SetFileInformationByHandle", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileInformationByHandle(
        SafeFileHandle file,
        int fileInformationClass,
        IntPtr fileInformation,
        uint bufferSize);
}
#nullable restore
