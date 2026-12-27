using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;

namespace DiskBill
{
    // Each snapshot is independent. Listing checks only the small, uncompressed
    // header. Loading and removing additionally verify the compressed payload.
    public sealed class History
    {
        const string Prefix = "diskbill-", Suffix = ".dbsnap", Star = ".star.dbsnap";
        const ulong Magic = 0x50414E534C494244UL; // DBILSNAP (little endian)
        const int Version = 1, Keep = 8, MaxFiles = 20000000, MaxSkipped = 1000000;
        static readonly object Gate = new object();
        static readonly char[] InvalidName = { '\\', '/', ':', '\0' };
        readonly string folder;

        public History(string folder)
        {
            if (String.IsNullOrWhiteSpace(folder)) throw new ArgumentException("缺少快照目录。");
            this.folder = Path.GetFullPath(folder);
        }

        static string Normalize(string root)
        {
            if (String.IsNullOrEmpty(root)) throw new ArgumentException("缺少扫描路径。");
            root = root.Replace('/', '\\').TrimEnd('\\');
            if (root.StartsWith(@"\\?\", StringComparison.Ordinal)) root = root.Substring(4);
            if (root.Length >= 2 && root[1] == ':')
                while (root.Contains(@"\\")) root = root.Replace(@"\\", @"\");
            return root.Length == 2 && root[1] == ':' ? root + "\\" : root;
        }

        static bool SameRoot(string a, string b)
        {
            return String.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        static void Check(bool condition)
        {
            if (!condition) throw new InvalidDataException("快照已损坏或格式不兼容。");
        }

        // Do not let a record point outside the selected local scan, including
        // when the store is copied from a different machine.
        static void CheckDirectory(string root, string path)
        {
            Check(path != null && path.StartsWith(root, StringComparison.OrdinalIgnoreCase) &&
                  (root.Length == 3 || path.Length == root.Length || path[root.Length] == '\\'));
            Check(path.IndexOf('\0') < 0 && path.IndexOf('/') < 0 && path.IndexOf(':', 2) < 0 &&
                  !path.Contains(@"\..\") && !path.Contains(@"\.\") &&
                  !path.EndsWith(@"\..", StringComparison.Ordinal) &&
                  !path.EndsWith(@"\.", StringComparison.Ordinal));
        }

        static void CheckEntry(Entry e)
        {
            Check(!String.IsNullOrEmpty(e.Name) && e.Name.IndexOfAny(InvalidName) < 0 &&
                  e.Size >= 0 && e.Name != "." && e.Name != "..");
        }

        string FilePath(string key, bool pinned)
        {
            // Never interpret a caller-supplied key as a path, even for deletion.
            Guid id;
            Check(Guid.TryParseExact(key, "N", out id) && key == id.ToString("N"));
            return Path.Combine(folder, Prefix + key + (pinned ? Star : Suffix));
        }

        static byte[] Bytes(BinaryReader reader, int count)
        {
            byte[] data = reader.ReadBytes(count);
            Check(data.Length == count);
            return data;
        }

        static void Verify(byte[] expected, byte[] actual)
        {
            Check(expected.Length == actual.Length);
            for (int i = 0; i < expected.Length; i++) Check(expected[i] == actual[i]);
        }

        // Raw UTF-16 preserves even an unpaired surrogate in an NTFS filename.
        // Lengths are bounded before allocation. Reuse both buffers across rows.
        sealed class Strings
        {
            readonly char[] chars = new char[32767];
            readonly byte[] bytes = new byte[65534];

            public void Write(BinaryWriter writer, string value)
            {
                Check(value != null && value.Length <= chars.Length);
                writer.Write((ushort)value.Length);
                int length = value.Length * 2;
                value.CopyTo(0, chars, 0, value.Length);
                Buffer.BlockCopy(chars, 0, bytes, 0, length);
                writer.Write(bytes, 0, length);
            }

            public string Read(BinaryReader reader)
            {
                int length = reader.ReadUInt16();
                Check(length <= chars.Length);
                int offset = 0;
                while (offset < length * 2)
                {
                    int n = reader.Read(bytes, offset, length * 2 - offset);
                    Check(n > 0);
                    offset += n;
                }
                Buffer.BlockCopy(bytes, 0, chars, 0, offset);
                return new string(chars, 0, length);
            }
        }

        static void Validate(Stamp s)
        {
            Check(s.Count >= 0 && s.Count <= MaxFiles && s.Total >= -1 && s.Free >= -1);
            Check(s.Root.Length >= 3 && s.Root.Length <= 32767 && s.Root[1] == ':' &&
                  s.Root[2] == '\\' && Char.ToUpperInvariant(s.Root[0]) >= 'A' &&
                  Char.ToUpperInvariant(s.Root[0]) <= 'Z' && s.Root == Normalize(s.Root));
            CheckDirectory(s.Root, s.Root);
        }

        // Header: magic, version, metadata length, metadata, SHA-256(metadata).
        // Metadata binds the random filename ID to the snapshot and payload.
        static byte[] Header(Stamp s, long size, byte[] digest)
        {
            using (MemoryStream buffer = new MemoryStream())
            using (BinaryWriter w = new BinaryWriter(buffer))
            using (SHA256 hash = SHA256.Create())
            {
                w.Write(new Guid(s.Key).ToByteArray());
                w.Write(s.Root);
                w.Write(s.Volume);
                w.Write(s.Utc.Ticks);
                w.Write(s.Free);
                w.Write(s.Total);
                w.Write(s.Count);
                w.Write(size);
                w.Write(digest);
                byte[] metadata = buffer.ToArray();
                buffer.SetLength(0);
                w.Write(Magic);
                w.Write(Version);
                w.Write(metadata.Length);
                w.Write(metadata);
                w.Write(hash.ComputeHash(metadata));
                return buffer.ToArray();
            }
        }

        static Stamp ReadHeader(FileStream file, string key, bool pinned, bool full)
        {
            Stamp s = new Stamp { Key = key, Pinned = pinned };
            using (SHA256 hash = SHA256.Create())
            {
                var head = new BinaryReader(file);
                Check(head.ReadUInt64() == Magic && head.ReadInt32() == Version);
                int length = head.ReadInt32();
                Check(length > 0 && length <= 100000);
                byte[] metadata = Bytes(head, length);
                Verify(Bytes(head, 32), hash.ComputeHash(metadata));
                using (var r = new BinaryReader(new MemoryStream(metadata)))
                {
                    Check(new Guid(Bytes(r, 16)).ToString("N") == key);
                    s.Root = r.ReadString();
                    s.Volume = r.ReadUInt32();
                    s.Utc = new DateTime(r.ReadInt64(), DateTimeKind.Utc);
                    s.Free = r.ReadInt64();
                    s.Total = r.ReadInt64();
                    s.Count = r.ReadInt32();
                    Validate(s);
                    long size = r.ReadInt64();
                    Check(size > 0 && size == file.Length - file.Position);
                    byte[] digest = Bytes(r, 32);
                    Check(r.BaseStream.Position == length);
                    if (full)
                    {
                        long start = file.Position;
                        Verify(digest, hash.ComputeHash(file));
                        file.Position = start;
                    }
                }
            }
            return s;
        }

        static bool Unreadable(Exception error)
        {
            return error is IOException || error is UnauthorizedAccessException ||
                   error is InvalidDataException || error is ArgumentException ||
                   error is FormatException || error is System.Security.SecurityException;
        }

        static FileStream Open(string path)
        {
            Check((File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0);
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        }

        public List<Stamp> List(string root)
        {
            root = Normalize(root);
            var list = new List<Stamp>();
            lock (Gate)
            {
                if (!Directory.Exists(folder)) return list;
                foreach (string path in Directory.EnumerateFiles(folder, Prefix + "*" + Suffix))
                {
                    string name = Path.GetFileName(path);
                    bool pinned = name.EndsWith(Star, StringComparison.Ordinal);
                    if (name.Length != Prefix.Length + 32 + (pinned ? Star : Suffix).Length) continue;
                    string key = name.Substring(Prefix.Length, 32);
                    try
                    {
                        if (Path.GetFileName(FilePath(key, pinned)) != name) continue;
                        using (FileStream file = Open(path))
                        {
                            Stamp stamp = ReadHeader(file, key, pinned, false);
                            if (SameRoot(stamp.Root, root)) list.Add(stamp);
                        }
                    }
                    catch (Exception error)
                    {
                        // Leave unknown, unreadable and malformed files alone.
                        if (!Unreadable(error)) throw;
                    }
                }
            }
            list.Sort(delegate(Stamp a, Stamp b) {
                int byDate = b.Utc.CompareTo(a.Utc);
                return byDate != 0 ? byDate : String.CompareOrdinal(a.Key, b.Key);
            });
            return list;
        }

        static void WriteBody(FileStream file, Snapshot data, string root)
        {
            var text = new Strings();
            using (var zip = new DeflateStream(file, CompressionLevel.Fastest, true))
            using (var w = new BinaryWriter(new BufferedStream(zip, 65536)))
            {
                Check(data.Links >= 0 && data.Reparse >= 0 && data.Skipped.Count <= MaxSkipped);
                w.Write(data.Links);
                w.Write(data.Reparse);
                w.Write(data.Approximate);
                w.Write(data.Skipped.Count);
                foreach (string path in data.Skipped)
                {
                    CheckDirectory(root, path);
                    text.Write(w, path);
                }
                string last = null;
                foreach (Entry e in data.Files)
                {
                    CheckEntry(e);
                    if (last != null && e.Directory == last) w.Write((ushort)0);
                    else
                    {
                        CheckDirectory(root, e.Directory);
                        text.Write(w, e.Directory);
                    }
                    last = e.Directory;
                    text.Write(w, e.Name);
                    w.Write(e.Id);
                    w.Write(e.Size);
                    w.Write(e.Created);
                    w.Write(e.Modified);
                }
            }
        }

        static Snapshot ReadBody(FileStream file, Stamp s)
        {
            var text = new Strings();
            var data = new Snapshot { Root = s.Root, Volume = s.Volume, Utc = s.Utc,
                                      Free = s.Free, Total = s.Total };
            using (var zip = new DeflateStream(file, CompressionMode.Decompress, true))
            using (var r = new BinaryReader(new BufferedStream(zip, 65536)))
            {
                data.Links = r.ReadInt32();
                data.Reparse = r.ReadInt32();
                data.Approximate = r.ReadBoolean();
                int count = r.ReadInt32();
                Check(data.Links >= 0 && data.Reparse >= 0 && count >= 0 && count <= MaxSkipped);
                for (int i = 0; i < count; i++)
                {
                    string path = text.Read(r);
                    CheckDirectory(s.Root, path);
                    data.Skipped.Add(path);
                }

                string last = null;
                data.Files.Capacity = Math.Min(s.Count, 1000000);
                for (int i = 0; i < s.Count; i++)
                {
                    string directory = text.Read(r);
                    if (directory.Length != 0)
                    {
                        CheckDirectory(s.Root, directory);
                        last = directory;
                    }
                    Check(last != null);
                    var e = new Entry { Directory = last, Name = text.Read(r),
                        Id = r.ReadInt64(), Size = r.ReadInt64(), Created = r.ReadInt64(),
                        Modified = r.ReadInt64() };
                    CheckEntry(e);
                    data.Files.Add(e);
                }
                Check(r.BaseStream.ReadByte() == -1);
            }
            return data;
        }

        public Stamp Save(Snapshot data)
        {
            var s = new Stamp { Key = Guid.NewGuid().ToString("N"), Root = Normalize(data.Root),
                Volume = data.Volume, Utc = data.Utc.Kind == DateTimeKind.Local ?
                data.Utc.ToUniversalTime() : DateTime.SpecifyKind(data.Utc, DateTimeKind.Utc),
                Free = data.Free, Total = data.Total, Count = data.Files.Count };
            Validate(s);
            lock (Gate)
            {
                Directory.CreateDirectory(folder);
                string target = FilePath(s.Key, false);
                string temp = target + ".tmp";
                bool created = false;
                try
                {
                    using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite,
                                                     FileShare.None, 65536))
                    using (var hash = SHA256.Create())
                    {
                        created = true;
                        int start = Header(s, 0, new byte[32]).Length;
                        file.Position = start;
                        WriteBody(file, data, s.Root);
                        file.Position = start;
                        byte[] header = Header(s, file.Length - start, hash.ComputeHash(file));
                        Check(header.Length == start);
                        file.Position = 0;
                        file.Write(header, 0, header.Length);
                        file.Flush(true);
                    }
                    File.Move(temp, target);
                    created = false;
                }
                finally { if (created) File.Delete(temp); }

                // Only rotate after a successful commit. Unpinning alone never
                // discards an old snapshot, even when the quota is full.
                try
                {
                    int kept = 1;
                    foreach (Stamp other in List(s.Root))
                    {
                        if (other.Pinned || other.Volume != s.Volume || other.Key == s.Key) continue;
                        if (++kept <= Keep) continue;
                        try { Delete(other); }
                        catch (Exception error) { if (!Unreadable(error)) throw; }
                    }
                }
                catch (Exception error) { if (!Unreadable(error)) throw; }
            }
            return s;
        }

        static Stamp Verified(FileStream file, Stamp stamp)
        {
            Stamp s = ReadHeader(file, stamp.Key, stamp.Pinned, true);
            Check(s.Volume == stamp.Volume && SameRoot(s.Root, stamp.Root) && s.Utc == stamp.Utc &&
                  s.Free == stamp.Free && s.Total == stamp.Total && s.Count == stamp.Count);
            return s;
        }

        public Snapshot Load(Stamp stamp)
        {
            lock (Gate)
            using (var file = Open(FilePath(stamp.Key, stamp.Pinned)))
                return ReadBody(file, Verified(file, stamp));
        }

        public void Pin(Stamp stamp, bool value)
        {
            lock (Gate)
            {
                string path = FilePath(stamp.Key, stamp.Pinned);
                using (var file = Open(path)) Verified(file, stamp);
                if (stamp.Pinned == value) return;
                File.Move(path, FilePath(stamp.Key, value));
                stamp.Pinned = value;
            }
        }

        public void Delete(Stamp stamp)
        {
            lock (Gate)
            {
                string path = FilePath(stamp.Key, stamp.Pinned);
                using (var file = Open(path)) Verified(file, stamp);
                File.Delete(path);
            }
        }
    }
}
