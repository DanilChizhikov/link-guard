using System;
using System.IO;
using System.Runtime.InteropServices;

namespace DTech.LinkGuard.Editor
{
    internal static class BatchFileCommit
    {
        // Unity's Mono File.Move checks the destination before rename on Unix. Its File.Replace
        // with a backup also performs two renames. Neither closes the concurrent-creation window.
        // Use the editor OS's exclusive rename or atomic exchange instead.
        public static void MoveNew(string source, string target)
        {
#if UNITY_EDITOR_OSX
            if (RenameMac(source, target, RenameMacExclusive) != 0)
                throw CommitError("Exclusive rename");
#elif UNITY_EDITOR_LINUX
            if (RenameLinux(CurrentDirectory, source, CurrentDirectory, target, RenameLinuxNoReplace) != 0)
                throw CommitError("Exclusive rename");
#elif UNITY_EDITOR_WIN
            if (!MoveWindows(source, target))
                throw CommitError("Exclusive rename");
#else
            throw new PlatformNotSupportedException("Safe Link Guard file creation is unavailable.");
#endif
        }

        // Return the path containing the replaced file. It must be retained until the caller verifies
        // it is still the expected version; never discard a concurrent writer's contents.
        public static string Replace(string source, string target)
        {
#if UNITY_EDITOR_OSX
            if (RenameMac(source, target, RenameMacSwap) == 0)
                return source;

            int error = Marshal.GetLastWin32Error();
            // HFS+ supports the older atomic data exchange but not RENAME_SWAP.
            if (error != MacOperationNotSupported)
                throw CommitError("Atomic exchange", error);
            if (ExchangeMacData(source, target, MacNoFollow) != 0)
                throw CommitError("Atomic data exchange");
            return source;
#elif UNITY_EDITOR_LINUX
            if (RenameLinux(CurrentDirectory, source, CurrentDirectory, target, RenameLinuxExchange) != 0)
                throw CommitError("Atomic exchange");
            return source;
#elif UNITY_EDITOR_WIN
            return ReplaceWindows(source, target);
#else
            throw new PlatformNotSupportedException("Safe Link Guard file replacement is unavailable.");
#endif
        }

        private static IOException CommitError(string operation)
        {
            return CommitError(operation, Marshal.GetLastWin32Error());
        }

        private static IOException CommitError(string operation, int error)
        {
            return new IOException($"{operation} failed (OS error {error}). Original files were not overwritten.");
        }

#if UNITY_EDITOR_OSX
        private const uint RenameMacSwap = 0x00000002;
        private const uint RenameMacExclusive = 0x00000004;
        private const int MacOperationNotSupported = 45; // ENOTSUP
        private const ulong MacNoFollow = 0x00000001; // FSOPT_NOFOLLOW

        [DllImport("libc", EntryPoint = "renamex_np", CharSet = CharSet.Ansi, SetLastError = true)]
        private static extern int RenameMac(string source, string target, uint flags);

        [DllImport("libc", EntryPoint = "exchangedata", CharSet = CharSet.Ansi, SetLastError = true)]
        private static extern int ExchangeMacData(string source, string target, ulong options);
#elif UNITY_EDITOR_LINUX
        private const int CurrentDirectory = -100; // AT_FDCWD
        private const uint RenameLinuxNoReplace = 1;
        private const uint RenameLinuxExchange = 2;

        [DllImport("libc", EntryPoint = "renameat2", CharSet = CharSet.Ansi, SetLastError = true)]
        private static extern int RenameLinux(int sourceDirectory, string source,
            int targetDirectory, string target, uint flags);
#elif UNITY_EDITOR_WIN
        [DllImport("kernel32.dll", EntryPoint = "MoveFileW", CharSet = CharSet.Unicode, SetLastError = true,
            ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool MoveWindows(string source, string target);

        private static string ReplaceWindows(string source, string target)
        {
            string backup = source + ".recovery";
            try
            {
                // ReplaceFile may move the old file to backup before reporting a failure.
                File.Replace(source, target, backup);
                return backup;
            }
            catch (Exception exception)
            {
                if (File.Exists(backup) && !File.Exists(target))
                {
                    try
                    {
                        MoveNew(backup, target);
                    }
                    catch (Exception restoreError)
                    {
                        throw new IOException($"Replacement and restore failed. Check recovery file '{backup}'. " +
                            $"{exception.Message} {restoreError.Message}", exception);
                    }
                }

                if (File.Exists(backup))
                    throw new IOException($"Replacement failed. Check recovery file '{backup}'. {exception.Message}",
                        exception);
                throw;
            }
        }
#endif
    }
}
