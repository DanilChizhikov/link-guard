using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace DTech.LinkGuard.Editor
{
    internal static class BatchFilePermissions
    {
        public static byte[] ReadWritable(string path)
        {
            if ((File.GetAttributes(path) & FileAttributes.ReadOnly) != 0)
                throw new IOException("Target is read-only. Check file permissions before applying.");

            // Open without truncation to enforce the same access restriction as editing the live file.
            using var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite,
                FileShare.ReadWrite | FileShare.Delete);
#if UNITY_EDITOR_OSX || UNITY_EDITOR_LINUX
            uint mode = ReadUnixMode(path);
            if ((mode & 0x92) == 0 || (mode & 0xE00) != 0)
                throw new IOException("Target is read-only or has special permission bits.");
#endif
            return Capture(path);
        }

        public static string CreatePrivateStagingDirectory(string parent)
        {
#if UNITY_EDITOR_OSX || UNITY_EDITOR_LINUX
            string directory = Path.Combine(parent, $".linkguard-{Guid.NewGuid():N}.stage");
            if (MakePrivateDirectory(directory, 0x1C0) != 0) // 0700
                throw MetadataError("Create private staging directory");
            try
            {
                ClearInheritedDirectoryAccess(directory);
                if (Chmod(directory, 0x1C0) != 0)
                    throw MetadataError("Restrict staging directory");
                VerifyPrivateDirectory(directory);
                return directory;
            }
            catch
            {
                Directory.Delete(directory);
                throw;
            }
#else
            // On Windows the target security descriptor is applied atomically at file creation.
            return null;
#endif
        }

        public static void CreateEmptyStage(string path, byte[] security)
        {
#if UNITY_EDITOR_WIN
            if (security != null)
            {
                CreateWindowsStage(path, security);
                return;
            }
#endif
            using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        }

        public static void Prepare(string target, string temporary, byte[] expected)
        {
            Verify(target, expected);
#if UNITY_EDITOR_OSX
            if (CopyMacMetadata(target, temporary, IntPtr.Zero, MacCopySecurity | MacCopyNoFollow) != 0)
                throw MetadataError("Copy security metadata");
            if (CopyMacMetadata(target, temporary, IntPtr.Zero, MacCopyXattrs | MacCopyNoFollow) != 0)
                throw MetadataError("Copy extended attributes");
#elif UNITY_EDITOR_LINUX
            if (Chmod(temporary, ReadUnixMode(target) & 0xFFF) != 0)
                throw MetadataError("Set staging permissions");
#elif !UNITY_EDITOR_WIN
            throw new PlatformNotSupportedException("Safe file permissions are unavailable.");
#endif
            // Refuse a replacement if ownership, permissions, ACLs or other security attributes
            // cannot be reproduced. An existing target is staged in a private directory on Unix,
            // or with its security descriptor already applied at creation on Windows.
            Verify(temporary, expected);
        }

        public static void Verify(string path, byte[] expected)
        {
            if (!Capture(path).SequenceEqual(expected))
                throw new IOException("File security metadata changed or could not be preserved.");
        }

        private static byte[] Capture(string path)
        {
#if UNITY_EDITOR_WIN
            return ReadWindowsSecurity(path);
#elif UNITY_EDITOR_OSX || UNITY_EDITOR_LINUX
            using var result = new MemoryStream();
            using var writer = new BinaryWriter(result);
            byte[] security = ReadUnixSecurity(path);
            writer.Write(security.Length);
            writer.Write(security);
            foreach (string name in ReadAttributeNames(path))
            {
                writer.Write(name);
                byte[] value = ReadAttribute(path, name);
                writer.Write(value.Length);
                writer.Write(value);
            }

            writer.Flush();
            return result.ToArray();
#else
            throw new PlatformNotSupportedException("Safe file permissions are unavailable.");
#endif
        }

        private static IOException MetadataError(string operation)
        {
            return new IOException($"{operation} failed (OS error {Marshal.GetLastWin32Error()}). " +
                "File security metadata could not be preserved.");
        }

#if UNITY_EDITOR_OSX || UNITY_EDITOR_LINUX
        private static readonly Encoding _strictUtf8 = new UTF8Encoding(false, true);

        [DllImport("libc", EntryPoint = "mkdir", CharSet = CharSet.Ansi, SetLastError = true)]
        private static extern int MakePrivateDirectory(string path, uint mode);

        [DllImport("libc", EntryPoint = "chmod", CharSet = CharSet.Ansi, SetLastError = true)]
        private static extern int Chmod(string path, uint mode);

        [DllImport("libc", EntryPoint = "geteuid")]
        private static extern uint EffectiveUserId();

        private static void VerifyPrivateDirectory(string path)
        {
            byte[] security = ReadUnixSecurity(path);
#if UNITY_EDITOR_OSX
            uint owner = BitConverter.ToUInt32(security, 4);
            bool acl = HasMacAcl(path);
#else
            uint owner = BitConverter.ToUInt32(security, 0);
            bool acl = ReadAttributeNames(path).Any(name => name == "system.posix_acl_access" ||
                name == "system.posix_acl_default");
#endif
            // A previously opened directory descriptor cannot bypass the current search permission.
            // No file is created until the directory is owner-only and has no inherited ACL.
            if (owner != EffectiveUserId() || (ReadUnixMode(path) & 0xFFFF) != 0x41C0 || acl)
                throw new IOException("Could not establish a private staging directory.");
        }

        internal static uint ReadUnixMode(string path)
        {
#if UNITY_EDITOR_OSX
            return BitConverter.ToUInt32(ReadUnixSecurity(path), 12);
#else
            return BitConverter.ToUInt16(ReadUnixSecurity(path), 8);
#endif
        }

        private static string[] ReadAttributeNames(string path)
        {
            long count = ListAttributes(path, null, UIntPtr.Zero);
            if (count < 0)
                throw MetadataError("List extended attributes");
            if (count == 0)
                return Array.Empty<string>();
            byte[] buffer = new byte[checked((int)count)];
            if (ListAttributes(path, buffer, (UIntPtr)buffer.Length) != count)
                throw MetadataError("Read extended attributes");
            return _strictUtf8.GetString(buffer).Split(new[] { '\0' },
                StringSplitOptions.RemoveEmptyEntries).OrderBy(name => name, StringComparer.Ordinal).ToArray();
        }

        private static byte[] ReadAttribute(string path, string name)
        {
            long size = GetAttribute(path, name, null, UIntPtr.Zero);
            if (size < 0)
                throw MetadataError("Get extended attribute size");
            if (size == 0)
                return Array.Empty<byte>();
            byte[] value = new byte[checked((int)size)];
            if (GetAttribute(path, name, value, (UIntPtr)value.Length) != size)
                throw MetadataError("Read extended attribute");
            return value;
        }
#endif

#if UNITY_EDITOR_OSX
        // getattrlist returns uid, gid, mode, flags and the extended security descriptor.
        private const uint MacSecurityAttributes = 0x00478000;
        private const uint MacCopySecurity = 0x00000003; // ACL, stat
        private const uint MacCopyXattrs = 0x00000004;
        private const uint MacCopyNoFollow = 0x000C0000;
        private const int MacNoFollow = 1;

        [StructLayout(LayoutKind.Sequential)]
        private struct MacAttributes
        {
            public ushort count;
            public ushort reserved;
            public uint common;
            public uint volume;
            public uint directory;
            public uint file;
            public uint fork;
        }

        private static byte[] ReadUnixSecurity(string path)
        {
            var attributes = new MacAttributes { count = 5, common = MacSecurityAttributes };
            byte[] buffer = new byte[8192];
            if (GetMacAttributes(path, ref attributes, buffer, (UIntPtr)buffer.Length, MacNoFollow) != 0)
                throw MetadataError("Read file security");
            int size = BitConverter.ToInt32(buffer, 0);
            if (size < 28 || size > buffer.Length)
                throw new IOException("Unexpected file security metadata.");
            Array.Resize(ref buffer, size);
            return buffer;
        }

        private static void ClearInheritedDirectoryAccess(string directory)
        {
            if (!HasMacAcl(directory))
                return;
            IntPtr acl = CreateMacAcl(0);
            if (acl == IntPtr.Zero)
                throw MetadataError("Create empty staging ACL");
            try
            {
                if (SetMacAcl(directory, 0x100, acl) != 0) // ACL_TYPE_EXTENDED
                    throw MetadataError("Clear inherited staging ACL");
            }
            finally
            {
                FreeMacAcl(acl);
            }
        }

        private static bool HasMacAcl(string path)
        {
            // An explicitly empty ACL still has a filesec descriptor. Use the ACL API to
            // distinguish actual access entries from the empty descriptor left by acl_set_file.
            IntPtr acl = GetMacAcl(path, 0x100); // ACL_TYPE_EXTENDED
            if (acl != IntPtr.Zero)
            {
                FreeMacAcl(acl);
                return true;
            }

            if (Marshal.GetLastWin32Error() == 2) // ENOENT: no extended ACL
                return false;
            throw MetadataError("Read staging directory ACL");
        }

        [DllImport("libc", EntryPoint = "acl_get_link_np", CharSet = CharSet.Ansi, SetLastError = true)]
        private static extern IntPtr GetMacAcl(string path, int type);

        [DllImport("libc", EntryPoint = "acl_init", SetLastError = true)]
        private static extern IntPtr CreateMacAcl(int count);

        [DllImport("libc", EntryPoint = "acl_set_file", CharSet = CharSet.Ansi, SetLastError = true)]
        private static extern int SetMacAcl(string path, int type, IntPtr acl);

        [DllImport("libc", EntryPoint = "acl_free")]
        private static extern int FreeMacAcl(IntPtr acl);

        [DllImport("libc", EntryPoint = "getattrlist", CharSet = CharSet.Ansi, SetLastError = true)]
        private static extern int GetMacAttributes(string path, ref MacAttributes attributes,
            [Out] byte[] buffer, UIntPtr size, ulong options);

        [DllImport("libc", EntryPoint = "copyfile", CharSet = CharSet.Ansi, SetLastError = true)]
        private static extern int CopyMacMetadata(string source, string target, IntPtr state, uint flags);

        private static long ListAttributes(string path, byte[] buffer, UIntPtr size)
        {
            return ListMacAttributes(path, buffer, size, MacNoFollow);
        }

        private static long GetAttribute(string path, string name, byte[] buffer, UIntPtr size)
        {
            return GetMacAttribute(path, name, buffer, size, 0, MacNoFollow);
        }

        [DllImport("libc", EntryPoint = "listxattr", CharSet = CharSet.Ansi, SetLastError = true)]
        private static extern long ListMacAttributes(string path, [Out] byte[] buffer, UIntPtr size, int options);

        [DllImport("libc", EntryPoint = "getxattr", CharSet = CharSet.Ansi, SetLastError = true)]
        private static extern long GetMacAttribute(string path, string name, [Out] byte[] buffer, UIntPtr size,
            uint position, int options);
#elif UNITY_EDITOR_LINUX
        private static byte[] ReadUnixSecurity(string path)
        {
            // statx has an architecture-independent layout on supported Linux editors.
            var stat = new byte[256];
            if (StatLinux(-100, path, 0x100, 0x7FF, stat) != 0)
                throw MetadataError("Read file security");
            if ((BitConverter.ToUInt32(stat, 0) & 0x1A) != 0x1A)
                throw new IOException("Filesystem did not return file permissions or ownership.");

            using var result = new MemoryStream();
            using var writer = new BinaryWriter(result);
            writer.Write(BitConverter.ToUInt32(stat, 20)); // uid
            writer.Write(BitConverter.ToUInt32(stat, 24)); // gid
            writer.Write(BitConverter.ToUInt16(stat, 28)); // mode
            writer.Write(BitConverter.ToUInt64(stat, 8)); // file attributes
            writer.Flush();
            return result.ToArray();
        }

        [DllImport("libc", EntryPoint = "statx", CharSet = CharSet.Ansi, SetLastError = true)]
        private static extern int StatLinux(int directory, string path, int flags, uint mask, [Out] byte[] result);

        private static void ClearInheritedDirectoryAccess(string directory)
        {
            foreach (string name in ReadAttributeNames(directory))
            {
                if ((name == "system.posix_acl_access" || name == "system.posix_acl_default") &&
                    RemoveLinuxAttribute(directory, name) != 0)
                    throw MetadataError("Clear inherited staging ACL");
            }
        }

        [DllImport("libc", EntryPoint = "lremovexattr", CharSet = CharSet.Ansi, SetLastError = true)]
        private static extern int RemoveLinuxAttribute(string path, string name);

        [DllImport("libc", EntryPoint = "llistxattr", CharSet = CharSet.Ansi, SetLastError = true)]
        private static extern long ListAttributes(string path, [Out] byte[] buffer, UIntPtr size);

        [DllImport("libc", EntryPoint = "lgetxattr", CharSet = CharSet.Ansi, SetLastError = true)]
        private static extern long GetAttribute(string path, string name, [Out] byte[] buffer, UIntPtr size);
#elif UNITY_EDITOR_WIN
        private const uint WindowsFileObject = 1; // SE_FILE_OBJECT
        private const uint WindowsDaclInformation = 0x4;
        private const uint WindowsLabelInformation = 0x10;
        private const uint WindowsSecurityInformation = 0x3 | WindowsDaclInformation | WindowsLabelInformation;

        private static byte[] ReadWindowsSecurity(string path)
        {
            uint error = GetWindowsSecurity(path, WindowsFileObject, WindowsSecurityInformation,
                out _, out _, out _, out _, out IntPtr descriptor);
            if (error != 0)
                throw new IOException($"Read file security failed (OS error {error}).");
            try
            {
                if ((Marshal.ReadInt16(descriptor, 2) & 0x8000) == 0) // SE_SELF_RELATIVE
                    throw new IOException("Unexpected absolute file security descriptor.");
                int length = checked((int)GetWindowsSecurityLength(descriptor));
                if (length < 20)
                    throw new IOException("Unexpected file security descriptor.");
                byte[] result = new byte[length];
                Marshal.Copy(descriptor, result, 0, length);
                return result;
            }
            finally
            {
                FreeWindowsMemory(descriptor);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WindowsSecurityAttributes
        {
            public uint length;
            public IntPtr descriptor;
            [MarshalAs(UnmanagedType.Bool)] public bool inheritHandle;
        }

        private static void CreateWindowsStage(string path, byte[] descriptor)
        {
            GCHandle pinned = GCHandle.Alloc(descriptor, GCHandleType.Pinned);
            try
            {
                var attributes = new WindowsSecurityAttributes
                {
                    length = (uint)Marshal.SizeOf<WindowsSecurityAttributes>(),
                    descriptor = pinned.AddrOfPinnedObject(),
                };
                // CREATE_NEW and the supplied security descriptor are part of the same OS operation.
                using var handle = CreateWindowsFile(path, 0x40000000, 0, ref attributes, 1, 0x80, IntPtr.Zero);
                if (handle.IsInvalid)
                    throw MetadataError("Create secure staging file");
            }
            finally
            {
                pinned.Free();
            }
        }

        [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true,
            ExactSpelling = true)]
        private static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateWindowsFile(
            string path, uint access, uint sharing, ref WindowsSecurityAttributes attributes,
            uint disposition, uint flags, IntPtr template);

        [DllImport("advapi32.dll", EntryPoint = "GetNamedSecurityInfoW", CharSet = CharSet.Unicode,
            ExactSpelling = true)]
        private static extern uint GetWindowsSecurity(string path, uint objectType, uint information,
            out IntPtr owner, out IntPtr group, out IntPtr dacl, out IntPtr sacl, out IntPtr descriptor);

        [DllImport("advapi32.dll", EntryPoint = "GetSecurityDescriptorLength", ExactSpelling = true)]
        private static extern uint GetWindowsSecurityLength(IntPtr descriptor);

        [DllImport("kernel32.dll", EntryPoint = "LocalFree", ExactSpelling = true)]
        private static extern IntPtr FreeWindowsMemory(IntPtr memory);
#endif
    }
}
