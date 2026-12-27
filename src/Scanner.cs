using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace DiskBill
{
    /// <summary>
    /// Read directory metadata in batches. No file contents, elevation, USN
    /// journal, VSS snapshot or individual handle for every file is needed.
    /// </summary>
    public static class Scanner
    {
        private const int BufferSize = 64 * 1024;
        private const int FileIdBothDirectoryInfo = 10, FileFullDirectoryInfo = 14;
        private const int ErrorNoMoreFiles = 18;
        private const uint DirectoryAttribute = 0x10, ReparseAttribute = 0x400;
        private const uint ListDirectory = 1, ReadAttributes = 0x80, ShareAll = 7;
        private const uint OpenExisting = 3, BackupSemantics = 0x02000000, OpenReparsePoint = 0x00200000;
        private const string Extended = @"\\?\";

        // BY_HANDLE_FILE_INFORMATION has 4-byte aligned FILETIME fields. We
        // need only attributes, the volume serial and the directory's file ID.
        [StructLayout(LayoutKind.Explicit, Size = 52)]
        private struct HandleInfo
        {
            [FieldOffset(0)] public uint Attributes;
            [FieldOffset(28)] public uint Volume;
            [FieldOffset(44)] public uint IndexHigh;
            [FieldOffset(48)] public uint IndexLow;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern SafeFileHandle CreateFileW(string name, uint access, uint share,
            IntPtr security, uint disposition, uint flags, IntPtr template);

        [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
        private static extern bool GetFileInformationByHandle(SafeFileHandle file, out HandleInfo info);

        [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
        private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int infoClass,
            IntPtr buffer, int size);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern uint GetFileAttributesW(string path);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern uint GetDriveTypeW(string root);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern bool GetVolumeInformationW(string root, IntPtr label, int labelLength,
            out uint serial, out uint maxComponent, out uint flags, StringBuilder type, int typeLength);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern bool GetDiskFreeSpaceExW(string path, out long available, out long total, out long free);

        private struct Folder
        {
            public string Path;
            public long Id;
        }

        private static string Normalize(string value)
        {
            if (String.IsNullOrWhiteSpace(value)) throw new ArgumentException("请选择本地磁盘或文件夹。");
            value = value.Replace('/', '\\');
            if (value.StartsWith(Extended, StringComparison.Ordinal)) value = value.Substring(4);
            if (value.Length == 2 && value[1] == ':') value += "\\";
            if (value.Length < 3 || value[1] != ':' || value[2] != '\\' ||
                Char.ToUpperInvariant(value[0]) < 'A' || Char.ToUpperInvariant(value[0]) > 'Z')
                throw new ArgumentException("请选择本地磁盘或包含盘符的文件夹。");
            string drive = Char.ToUpperInvariant(value[0]) + @":\";
            uint type = GetDriveTypeW(drive);
            if (type != 2 && type != 3 && type != 6)
                throw new IOException("请选择可访问的本地磁盘。");

            // Avoid MAX_PATH-dependent .NET Framework normalization. Do not
            // silently expand a typo such as C:\dir\.. to a whole-drive scan.
            string[] parts = value.Substring(3).Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries);
            char[] invalid = Path.GetInvalidFileNameChars();
            foreach (string part in parts)
                if (part == "." || part == ".." || part.IndexOfAny(invalid) >= 0)
                    throw new ArgumentException("文件夹路径无效，请使用绝对路径。");
            string root = drive + String.Join("\\", parts);
            if (root.Length >= 32763) throw new PathTooLongException();

            // Check ancestors as OPEN_REPARSE_POINT protects the final name only.
            int end = 3;
            for (int i = 0; i < parts.Length; i++)
            {
                end += parts[i].Length + (i == 0 ? 0 : 1);
                uint attr = GetFileAttributesW(Extended + root.Substring(0, end));
                if (attr == UInt32.MaxValue) throw new Win32Exception(Marshal.GetLastWin32Error());
                if ((attr & ReparseAttribute) != 0)
                    throw new IOException("路径包含重解析点，请直接选择实际文件夹。");
                if ((attr & DirectoryAttribute) == 0) throw new DirectoryNotFoundException("请选择文件夹。");
            }
            return root;
        }

        public static Snapshot Scan(string root, Action<int, string> onProgress, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var result = new Snapshot { Root = Normalize(root), Utc = DateTime.UtcNow, Free = -1, Total = -1 };
            var type = new StringBuilder(64);
            uint serial, maxComponent, flags;
            bool ntfs = GetVolumeInformationW(result.Root.Substring(0, 3), IntPtr.Zero, 0,
                out serial, out maxComponent, out flags, type, type.Capacity) &&
                String.Equals(type.ToString(), "NTFS", StringComparison.OrdinalIgnoreCase);
            // ReFS uses 128-bit IDs; FAT IDs may change during defragmentation.
            // Do not merge unrelated files based on partial or unstable IDs.
            result.Approximate = !ntfs;
            var pending = new Stack<Folder>();
            pending.Push(new Folder { Path = result.Root });
            var ids = new HashSet<long>();
            var timer = Stopwatch.StartNew();
            if (onProgress != null) onProgress(0, result.Root);
            IntPtr buffer = Marshal.AllocHGlobal(BufferSize);
            try
            {
                while (pending.Count > 0)
                {
                    token.ThrowIfCancellationRequested();
                    Folder folder = pending.Pop();
                    bool atRoot = folder.Path == result.Root;
                    using (var handle = CreateFileW(Extended + folder.Path, ListDirectory | ReadAttributes,
                        ShareAll, IntPtr.Zero, OpenExisting, BackupSemantics | OpenReparsePoint, IntPtr.Zero))
                    {
                        HandleInfo info;
                        if (handle.IsInvalid || !GetFileInformationByHandle(handle, out info))
                        {
                            if (atRoot) throw new Win32Exception(Marshal.GetLastWin32Error());
                            result.Skipped.Add(folder.Path);
                            continue;
                        }
                        if (atRoot) result.Volume = info.Volume;
                        long actualId = ((long)info.IndexHigh << 32) | info.IndexLow;
                        if ((info.Attributes & (DirectoryAttribute | ReparseAttribute)) != DirectoryAttribute ||
                            info.Volume != result.Volume || (folder.Id != 0 && actualId != folder.Id))
                        {
                            // A directory may have been replaced while queued.
                            if (atRoot) throw new IOException("文件夹已变化，请重新选择。");
                            result.Skipped.Add(folder.Path);
                            continue;
                        }

                        int infoClass = FileIdBothDirectoryInfo;
                        bool first = true;
                        while (true)
                        {
                            if (onProgress != null && timer.ElapsedMilliseconds >= 220)
                            {
                                onProgress(result.Files.Count, folder.Path);
                                timer.Restart();
                            }
                            token.ThrowIfCancellationRequested();
                            if (!GetFileInformationByHandleEx(handle, infoClass, buffer, BufferSize))
                            {
                                int error = Marshal.GetLastWin32Error();
                                if (error == ErrorNoMoreFiles) break;
                                // Only retry an unsupported class before the first
                                // batch. Restarting mid-directory would double count.
                                if (first && infoClass == FileIdBothDirectoryInfo &&
                                    (error == 1 || error == 50 || error == 87))
                                {
                                    result.Approximate = true;
                                    infoClass = FileFullDirectoryInfo;
                                    continue;
                                }
                                if (atRoot) throw new Win32Exception(error);
                                result.Skipped.Add(folder.Path);
                                break;
                            }
                            first = false;
                            Consume(buffer, infoClass, ntfs, folder.Path, result, pending, ids);
                        }
                    }
                }
            }
            finally { Marshal.FreeHGlobal(buffer); }

            long available, total, free;
            if (GetDiskFreeSpaceExW(Extended + result.Root, out available, out total, out free))
            {
                result.Total = total;
                result.Free = free;
            }
            if (onProgress != null) onProgress(result.Files.Count, result.Root);
            token.ThrowIfCancellationRequested();
            return result;
        }

        private static void Consume(IntPtr buffer, int infoClass, bool ntfs, string dir, Snapshot result,
            Stack<Folder> pending, HashSet<long> ids)
        {
            // Win32 FILE_ID_BOTH_DIR_INFO (winbase.h) and FILE_FULL_DIR_INFO
            // have matching headers through EaSize. Names are counted UTF-16,
            // not NUL terminated. Each record starts on an 8-byte boundary.
            // https://learn.microsoft.com/windows/win32/api/winbase/ns-winbase-file_id_both_dir_info
            int nameOffset = infoClass == FileIdBothDirectoryInfo ? 104 : 68;
            int offset = 0;
            while (true)
            {
                IntPtr item = IntPtr.Add(buffer, offset);
                int next = Marshal.ReadInt32(item);
                int nameBytes = Marshal.ReadInt32(item, 60);
                int remaining = BufferSize - offset;
                if (nameBytes <= 0 || (nameBytes & 1) != 0 || nameBytes > remaining - nameOffset ||
                    (next != 0 && ((next & 7) != 0 || next < nameOffset + nameBytes || next > remaining - nameOffset)))
                    throw new InvalidDataException("目录元数据格式异常，已停止扫描。");

                string name = Marshal.PtrToStringUni(IntPtr.Add(item, nameOffset), nameBytes / 2);
                if (name != "." && name != "..")
                {
                    uint attr = unchecked((uint)Marshal.ReadInt32(item, 56));
                    long id = ntfs && infoClass == FileIdBothDirectoryInfo ? Marshal.ReadInt64(item, 96) : 0;
                    if ((attr & ReparseAttribute) != 0)
                    {
                        result.Reparse++;
                        // Preserve exclusions for both junctions and cloud placeholders.
                        result.Skipped.Add(dir.Length == 3 ? dir + name : dir + "\\" + name);
                    }
                    else if ((attr & DirectoryAttribute) != 0)
                    {
                        string path = dir.Length == 3 ? dir + name : dir + "\\" + name;
                        pending.Push(new Folder { Path = path, Id = id });
                    }
                    else if (id != 0 && !ids.Add(id)) result.Links++;
                    else
                    {
                        if (id == 0) result.Approximate = true;
                        long bytes = Marshal.ReadInt64(item, 48);
                        if (bytes < 0) throw new InvalidDataException("文件分配大小无效，已停止扫描。");
                        // Siblings share one directory string even on huge volumes.
                        // Zero allocation is valid for NTFS resident and sparse data.
                        result.Files.Add(new Entry {
                            Directory = dir, Name = name, Id = id, Size = bytes,
                            Created = Marshal.ReadInt64(item, 8), Modified = Marshal.ReadInt64(item, 24)
                        });
                    }
                }
                if (next == 0) return;
                offset += next;
            }
        }
    }
}
