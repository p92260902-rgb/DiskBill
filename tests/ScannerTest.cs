// Run from the project root on a local NTFS volume. Test data is isolated
// under .work\scantest. No argument selects a directory to inspect or delete.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;
using DiskBill;

internal static class ScannerTest
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool CreateHardLinkW(string link, string file, IntPtr security);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool CreateSymbolicLinkW(string link, string target, uint flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool CreateDirectoryW(string path, IntPtr security);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool RemoveDirectoryW(string path);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security,
        uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool DeleteFileW(string path);

    // Independent allocation oracle using a single test file handle.
    [StructLayout(LayoutKind.Sequential)]
    private struct Standard
    {
        public long Allocated, Logical;
        public uint Links, Flags;
    }

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int infoClass,
        out Standard result, int length);

    private static void Check(bool passed, string description)
    {
        if (!passed) throw new Exception("ScannerTest failed: " + description);
    }

    private static void Native(bool ok)
    {
        if (!ok) throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    private static Snapshot Scan(string path)
    {
        return Scanner.Scan(path, null, CancellationToken.None);
    }

    private static void LongPath(string root)
    {
        var created = new Stack<string>();
        string dir = @"\\?\" + root;
        try
        {
            while (dir.Length < 320)
            {
                dir += "\\" + new string('q', 74);
                Native(CreateDirectoryW(dir, IntPtr.Zero));
                created.Push(dir);
            }
            string name = dir + "\\beyond-MAX_PATH.dat";
            using (var handle = CreateFileW(name, 0x40000000, 7, IntPtr.Zero, 1, 0x80, IntPtr.Zero))
                Native(!handle.IsInvalid);
            try
            {
                var direct = Scan(dir);
                Check(direct.Files.Count == 1 && direct.Files[0].FullPath == name.Substring(4), "long root");
                var nested = Scan(root);
                Check(nested.Files.Count == 1 && nested.Files[0].Id == direct.Files[0].Id, "long descendant");
            }
            finally { Native(DeleteFileW(name)); }
        }
        finally { while (created.Count > 0) Native(RemoveDirectoryW(created.Pop())); }
    }

    private static void ExpectCancellation(string root, bool before)
    {
        using (var cancel = new CancellationTokenSource())
        {
            if (before) cancel.Cancel();
            try { Scanner.Scan(root, (n, path) => cancel.Cancel(), cancel.Token); }
            catch (OperationCanceledException) { return; }
            throw new Exception("ScannerTest failed: cancellation");
        }
    }

    private static void Exercise(string root)
    {
        var empty = Scan(root + "\\");
        Check(empty.Root == root && empty.Files.Count == 0 && empty.Skipped.Count == 0, "empty directory");
        Check(empty.Utc.Kind == DateTimeKind.Utc && empty.Total > 0 && empty.Free >= 0, "volume metadata");
        LongPath(root);

        // More than a 64 KiB batch with mixed UTF-16 names.
        const int count = 700;
        var paths = new List<string>();
        string file = Path.Combine(root, "原稿 — 例子🧪.bin");
        string link = Path.Combine(root, "z-hard-link.bin");
        string loop = Path.Combine(root, "z-loop");
        bool linked = false, looped = false;
        try
        {
            byte[] data = new byte[32769];
            new Random(7).NextBytes(data);
            File.WriteAllBytes(file, data);
            paths.Add(file);
            for (int n = 0; n < count; n++)
            {
                string path = Path.Combine(root, "entry-" + n.ToString("D4") + ".txt");
                File.WriteAllBytes(path, new byte[0]);
                paths.Add(path);
            }
            var seen = new HashSet<string>();
            int calls = 0, progress = -1;
            Snapshot first;
            Standard expected;
            // Normal scans can see metadata even when the file denies all sharing.
            using (var locked = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                Native(GetFileInformationByHandleEx(locked.SafeFileHandle, 1, out expected, Marshal.SizeOf(typeof(Standard))));
                first = Scanner.Scan(root, (n, path) => {
                    Check(progress <= n && path == root, "progress callback");
                    progress = n;
                    calls++;
                }, CancellationToken.None);
            }
            Check(calls >= 2 && progress == count + 1, "final progress");
            Check(!first.Approximate && first.Files.Count == count + 1, "NTFS batch count");
            foreach (var entry in first.Files)
            {
                Check(seen.Add(entry.FullPath) && entry.Id != 0, "unique files with IDs");
                Check(Object.ReferenceEquals(first.Files[0].Directory, entry.Directory), "shared parent string");
            }
            Check(seen.SetEquals(paths), "all filenames survived");
            Entry source = first.Files.Find(f => f.FullPath == file);
            Check(source.Size == expected.Allocated, "allocated size");
            Check(source.Created == File.GetCreationTimeUtc(file).ToFileTimeUtc(), "creation time");
            Check(source.Modified == File.GetLastWriteTimeUtc(file).ToFileTimeUtc(), "last write");
            string moved = Path.Combine(root, "revision.bin");
            File.Move(file, moved);
            paths[0] = moved;
            Check(Scan(root).Files.Find(f => f.FullPath == moved).Id == source.Id, "stable ID after rename");

            linked = CreateHardLinkW(link, moved, IntPtr.Zero);
            if (!linked) Console.WriteLine("SKIP hard link (Win32 {0})", Marshal.GetLastWin32Error());
            looped = CreateSymbolicLinkW(loop, root, 3); // Directory, allow developer mode.
            if (!looped) Console.WriteLine("SKIP symbolic link (Win32 {0})", Marshal.GetLastWin32Error());
            var next = Scan(root);
            Check(next.Files.Count == count + 1 && next.Links == (linked ? 1 : 0), "hard-link deduplication");
            Check(next.Reparse == (looped ? 1 : 0) && (!looped || next.Skipped.Contains(loop)), "skip links");
            ExpectCancellation(root, true);
            ExpectCancellation(root, false);
            bool refused = false;
            try { Scan(moved); } catch (DirectoryNotFoundException) { refused = true; }
            Check(refused, "reject a file as the scan root");
            Console.WriteLine("PASS scanner: {0} unique files, {1} logical / {2} allocated, {3} hard link, {4} reparse",
                next.Files.Count, expected.Logical, source.Size, next.Links, next.Reparse);
        }
        finally
        {
            if (looped) Native(RemoveDirectoryW(loop));
            if (linked) File.Delete(link);
            foreach (string name in paths) File.Delete(name);
        }
    }

    public static void Main()
    {
        string root = Path.GetFullPath(Path.Combine(".work", "scantest", Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(root);
        try { Exercise(root); }
        finally { Directory.Delete(root, false); }
    }
}
