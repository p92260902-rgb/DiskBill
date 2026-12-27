using System;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace DiskBill
{
    public static class HistoryTest
    {
        const string Root = @"P:\资料";

        static void Require(bool ok, string message)
        {
            if (!ok) throw new Exception(message);
        }

        static void Reject(Action action)
        {
            try { action(); }
            catch (InvalidDataException) { return; }
            throw new Exception("Expected rejection of invalid input.");
        }

        static Snapshot Sample(int day)
        {
            return new Snapshot { Root = Root, Volume = 123, Free = 5000000000L,
                Total = 19000000000L, Utc = new DateTime(2025, 1, day, 10, 30, 0, DateTimeKind.Utc) };
        }

        static string PathFor(string dir, Stamp stamp)
        {
            return Path.Combine(dir, "diskbill-" + stamp.Key + (stamp.Pinned ? ".star" : "") + ".dbsnap");
        }

        static void RoundTrip(string dir)
        {
            var history = new History(dir);
            Require(history.List(Root).Count == 0 && !Directory.Exists(dir), "listing must not create files");
            var snap = Sample(1);
            snap.Links = 3;
            snap.Reparse = 5;
            snap.Approximate = true;
            string deep = Root + string.Concat(Enumerable.Repeat(@"\🪐夜空", 200));
            snap.Skipped.Add(deep + @"\未知");
            var row = new Entry { Directory = deep, Name = "笔记 📚.md", Size = 4294967296L,
                                  Id = -1, Created = 123456789012345L, Modified = 543210987654321L };
            snap.Files.Add(row);
            row.Name = "file\uD802.bin"; // NTFS can contain an unpaired surrogate.
            snap.Files.Add(row);
            Stamp stamp = history.Save(snap);
            history = new History(dir);
            Stamp visible = history.List(@"p:/资料/").Single();
            Require(visible.Key == stamp.Key && visible.Count == 2 && visible.Volume == 123, "metadata");
            Require(history.List(@"\\?\P:\\资料\").Single().Key == stamp.Key, "extended path normalization");
            Snapshot loaded = history.Load(visible);
            Require(loaded.Utc.Kind == DateTimeKind.Utc && loaded.Utc == snap.Utc &&
                    loaded.Free == snap.Free && loaded.Total == snap.Total, "time and sizes");
            Require(loaded.Links == 3 && loaded.Reparse == 5 && loaded.Approximate &&
                    loaded.Skipped.Single() == snap.Skipped.Single(), "scan details");
            Require(loaded.Files.SequenceEqual(snap.Files), "long Unicode paths and file data");
            Require(Object.ReferenceEquals(loaded.Files[0].Directory, loaded.Files[1].Directory),
                    "sibling directory sharing");
            history.Pin(stamp, true);
            history.Pin(stamp, true);
            Require(stamp.Pinned && history.List(Root).Single().Pinned &&
                    history.Load(stamp).Files.Count == 2, "star is persistent and idempotent");
            history.Pin(stamp, false);
            history.Delete(stamp);
            Require(history.List(Root).Count == 0, "delete one");

            var bad = Sample(2);
            bad.Files.Add(new Entry { Directory = Root, Name = "bad.txt", Size = -42 });
            Reject(delegate { history.Save(bad); });
            foreach (string outside in new[] { Root + "2", Root + @"\..\escape", @"\\server\share" })
            {
                bad.Files[0] = new Entry { Directory = outside, Name = "example" };
                Reject(delegate { history.Save(bad); });
            }
            Require(Directory.GetFiles(dir).Length == 0, "failed writes leave nothing behind");
            var drive = Sample(3);
            drive.Root = @"P:\";
            drive.Files.Add(new Entry { Directory = @"P:\", Name = "root.txt" });
            drive.Files.Add(new Entry { Directory = Root, Name = "child.txt" });
            history.Save(drive);
            Require(history.Load(history.List("p:").Single()).Files.SequenceEqual(drive.Files), "whole drive");
        }

        static void Retention(string dir)
        {
            var history = new History(dir);
            Stamp star = history.Save(Sample(1));
            history.Pin(star, true);
            Snapshot sibling = Sample(2);
            sibling.Root = Root + @"\项目";
            Stamp otherRoot = history.Save(sibling);
            Snapshot changedDisk = Sample(2);
            changedDisk.Volume = 999;
            Stamp otherDisk = history.Save(changedDisk);
            for (int day = 2; day <= 12; ++day) history.Save(Sample(day));
            var stamps = history.List(Root).Where(s => s.Volume == 123).ToArray();
            Require(stamps.Length == 9 && stamps[0].Utc.Day == 12 && stamps[7].Utc.Day == 5 &&
                    stamps[8].Key == star.Key, "8 recent + starred, newest first");
            Require(history.Load(otherRoot).Root == sibling.Root && history.Load(otherDisk).Volume == 999,
                    "other paths and volumes have separate retention");
            history.Pin(star, false);
            Require(history.Load(star).Files.Count == 0, "unstar alone never deletes");
            history.Save(Sample(13));
            Require(history.List(Root).All(s => s.Key != star.Key), "next successful save rotates");
        }

        static void Corruption(string dir)
        {
            var history = new History(dir);
            Stamp stamp = history.Save(Sample(1));
            string path = PathFor(dir, stamp);
            byte[] original = File.ReadAllBytes(path);
            var missing = new Stamp { Key = @"..\outside" };
            Reject(delegate { history.Delete(missing); });
            string foreign = Path.Combine(dir, "diskbill-" + Guid.NewGuid().ToString("N") + ".dbsnap");
            File.WriteAllBytes(foreign, original);
            string ordinary = Path.Combine(dir, "keep.txt");
            File.WriteAllText(ordinary, "unchanged");
            Require(history.List(Root).Count == 1, "ignore copied file with mismatched identity");
            stamp.Volume++;
            Reject(delegate { history.Delete(stamp); });
            stamp.Volume--;
            byte[] broken = (byte[])original.Clone();
            broken[20] ^= 1;
            File.WriteAllBytes(path, broken);
            Require(history.List(Root).Count == 0, "corrupt header ignored");
            broken = (byte[])original.Clone();
            broken[broken.Length - 1] ^= 1;
            File.WriteAllBytes(path, broken);
            Require(history.List(Root).Count == 1, "listing is metadata-only");
            Reject(delegate { history.Load(stamp); });
            Reject(delegate { history.Pin(stamp, true); });
            Reject(delegate { history.Delete(stamp); });
            for (int day = 2; day <= 12; ++day) history.Save(Sample(day));
            Require(File.ReadAllBytes(path).SequenceEqual(broken) &&
                    File.ReadAllBytes(foreign).SequenceEqual(original) &&
                    File.ReadAllText(ordinary) == "unchanged", "rotation leaves unrelated and damaged files alone");
        }

        static void Bulk(string dir)
        {
            var history = new History(dir);
            var sample = Sample(1);
            string folder = "";
            for (int i = 0; i < 100000; i++)
            {
                if (i % 100 == 0) folder = Root + @"\批次-" + i;
                sample.Files.Add(new Entry { Directory = folder, Name = "item-" + i + ".png",
                    Id = i, Size = 4096L * (i % 1024), Created = 116444736000000000L + i });
            }
            var clock = Stopwatch.StartNew();
            Stamp stamp = history.Save(sample);
            long saved = clock.ElapsedMilliseconds;
            var loaded = history.Load(stamp);
            long read = clock.ElapsedMilliseconds - saved;
            long size = new FileInfo(PathFor(dir, stamp)).Length;
            Require(loaded.Files.Count == 100000 && loaded.Files.Last().Name == "item-99999.png" &&
                    size < 3200000, "large snapshot round trip and compression");
            Console.WriteLine("100,000 synthetic rows: save {0} ms, load {1} ms, {2} bytes", saved, read, size);
        }

        public static void Main()
        {
            string dir = Path.GetFullPath(Path.Combine(".work", "history", Guid.NewGuid().ToString("N")));
            RoundTrip(Path.Combine(dir, "roundtrip"));
            Retention(Path.Combine(dir, "retention"));
            Corruption(Path.Combine(dir, "damaged"));
            Bulk(Path.Combine(dir, "bulk"));
            Console.WriteLine("History tests passed.");
        }
    }
}
