using System;
using System.Diagnostics;
using System.Linq;

namespace DiskBill
{
    // All fixtures are synthetic. None of these filenames are opened or created.
    public static class AnalysisTest
    {
        private static readonly DateTime Clock = new DateTime(2026, 6, 10, 13, 0, 0, DateTimeKind.Utc);

        private static Entry File(string directory, string name, long id, long bytes)
        {
            return new Entry { Directory = directory, Name = name, Id = id, Size = bytes, Modified = Clock.ToFileTimeUtc() };
        }
        private static Snapshot Scan(params Entry[] files)
        {
            var s = new Snapshot { Root = @"C:\", Volume = 10, Utc = Clock };
            s.Files.AddRange(files);
            return s;
        }
        private static void Check(bool ok, string message)
        {
            if (!ok) throw new Exception(message);
        }
        private static void MovesAndResizes()
        {
            var old = Scan(File(@"C:\Documents", "image", 1, 9000000000),
                           File(@"C:\Documents", "slides", 2, 40),
                           File(@"C:\Desktop", "draft", 3, 700),
                           File(@"C:\Desktop", "empty", 4, 0),
                           File(@"C:\Desktop", "old", 5, 300));
            var now = Scan(File(@"C:\Desktop", "renamed", 1, 9000000000),
                           File(@"C:\Downloads", "slides", 2, 100),
                           File(@"C:\Desktop", "draft", 3, 200),
                           File(@"C:\Desktop", "empty", 4, 0),
                           File(@"C:\Downloads", "new", 6, 1000));
            var report = Analysis.Compare(old, now, false, true);
            Check(report.Moved == 2 && report.Ignored == 0, "renames, including a move plus resize");
            Check(report.Growth == 1060 && report.Shrink == 800, "only count changed bytes");
            Check(report.Groups.Count == 2 && report.Groups[0].Title == "Downloads", "sort groups by largest direction");
            Check(report.Groups[0].Items[1].Path == @"C:\Downloads\slides", "attribute moved growth to new location");
            Check(report.Groups[0].Items[1].Before == 40 && report.Groups[0].Items[1].After == 100, "keep both sizes");
            Check(String.Join(",", report.Groups.SelectMany(g => g.Items).Select(c => c.Status)) == "new,up,down,gone",
                  "detail ordering and status");
            Check(Analysis.Compare(old, old, false, false).Groups.Count == 0, "unchanged input has no changes");
            Check(Analysis.Compare(null, old, false, false).Growth == 9000001040, "comparison does not mutate input");
        }
        private static void IdPriorityAndFallback()
        {
            var old = Scan(File(@"C:\", "a", 1, 11), File(@"C:\", "b", 0, 30), File(@"C:\", "c", 2, 20),
                           File(@"C:\", "d", 4, 20), File(@"C:\", "e", 0, 30));
            var now = Scan(File(@"C:\", "a", 0, 15), File(@"C:\", "b", 6, 10), File(@"C:\", "c", 3, 23),
                           File(@"C:\", "d", 0, 24), File(@"C:\", "e", 0, 40), File(@"C:\", "a2", 1, 11));
            var report = Analysis.Compare(old, now, false, false);
            Check(report.Moved == 1, "a path fallback cannot steal a moved file");
            Check(report.Growth == 52 && report.Shrink == 40, "zero-ID fallback and same-path file replacement");
            Check(report.Groups.Single().Items.Count(i => i.Status == "new") == 2, "two distinct new files");
            var fallback = Analysis.Compare(Scan(File(@"C:\Dir", "MixedCase", 0, 10)),
                                            Scan(File(@"C:\dir", "mixedcase", 0, 11)), false, false);
            Check(fallback.Growth == 1 && fallback.Shrink == 0, "Windows path fallback is case insensitive");
        }
        private static void Gaps()
        {
            var old = Scan(File(@"C:\Private\Data", "secret", 1, 90), File(@"C:\private2", "ok", 2, 100),
                           File(@"C:\", "secret.bin", 3, 300), File(@"C:\Hidden", "hidden", 4, 200));
            var now = Scan(File(@"C:\Reparse", "link", 5, 50), File(@"C:\ok", "skip", 6, 700),
                           File(@"C:\Reparse2", "ok", 7, 20), File(@"C:\ok\skip-other", "ok", 8, 10));
            old.Skipped.AddRange(new[] { @"C:\reparse", @"C:\ok\skip" });
            now.Skipped.AddRange(new[] { @"c:\PRIVATE\", @"C:\Secret.bin", @"C:\hidden" });
            var report = Analysis.Compare(old, now, false, false);
            Check(report.Ignored == 5, "skip exact files, directory itself, and descendants");
            Check(report.Growth == 30 && report.Shrink == 100, "skip at path boundaries only");
            now.Skipped.Clear();
            now.Skipped.Add(@"C:\");
            Check(Analysis.Compare(old, now, false, false).Shrink == 0, "skip a whole drive");
        }
        private static void RecentAndVolume()
        {
            var file = File(@"C:\Downloads", "a", 1, 10);
            file.Modified = Clock.AddDays(-7).ToFileTimeUtc();
            var old = File(@"C:\Downloads", "b", 2, 20);
            old.Modified = file.Modified - 1;
            var future = File(@"C:\Desktop", "c", 3, 30);
            future.Modified++;
            var now = Scan(file, old, future, File(@"C:\Downloads", "d", 4, 40));
            var full = Analysis.Compare(null, now, false, true);
            Check(full.Growth == 100 && full.Shrink == 0 && full.Groups.Count == 2, "occupancy view");
            var recent = Analysis.Compare(now, now, true, true);
            Check(recent.Growth == 50 && recent.Shrink == 0, "sliding seven days ending at snapshot, inclusive");
            Check(recent.Groups.Single().Items.All(c => c.Status == "current" && c.Before == 0), "recent is not a delta");
            var otherDrive = Scan();
            otherDrive.Volume = 11;
            var otherFolder = Scan();
            otherFolder.Root = @"C:\Elsewhere";
            foreach (var other in new[] { otherDrive, otherFolder })
            {
                bool rejected = false;
                try { Analysis.Compare(other, now, false, true); }
                catch (ArgumentException) { rejected = true; }
                Check(rejected, "refuse unrelated snapshots");
            }
        }
        private static void Classification()
        {
            var cases = new[] {
                new[] { @"C:\Users\Test\Documents\WeChat Files\User\FileStorage", "微信" },
                new[] { @"C:\Users\Test\Documents\xwechat_files\User\msg", "微信" },
                new[] { @"C:\Users\Test\Documents\Tencent Files\ID", "QQ 与 TIM" },
                new[] { @"C:\Users\Test\AppData\Local\JianyingPro\User Data\Cache", "剪映" },
                new[] { @"C:\Users\Test\AppData\Local\Google\Chrome\User Data\Default\Cache", "Google Chrome" },
                new[] { @"C:\Users\Test\AppData\Local\Microsoft\Edge\User Data", "Microsoft Edge" },
                new[] { @"C:\Users\Test\AppData\Local\uv\cache\archive", "uv" },
                new[] { @"C:\Users\Test\AppData\Local\pip\Cache", "Python" },
                new[] { @"C:\Users\Test\AppData\Local\Packages\OpenAI.Codex_Test\LocalCache", "Codex" },
                new[] { @"C:\Users\Test\.codex\plugins\test\node_modules", "Codex" },
                new[] { @"C:\Users\Test\AppData\Local\Packages\OpenAI.ChatGPT-Desktop_Test\LocalCache", "ChatGPT" },
                new[] { @"C:\Users\Test\AppData\Roaming\Claude\Cache", "Claude" },
                new[] { @"C:\Users\Test\AppData\Roaming\Tencent\xwechat", "微信" },
                new[] { @"C:\Users\Test\AppData\Roaming\Tencent\Unknown", "腾讯其他应用" },
                new[] { @"C:\Users\Test\AppData\Roaming\Tencent\QQNT", "QQ 与 TIM" },
                new[] { @"C:\Users\Test\AppData\Roaming\Tencent\QQLive", "腾讯视频" },
                new[] { @"C:\Users\Test\AppData\Roaming\kingsoft\office6\backup", "WPS Office" },
                new[] { @"C:\Users\Test\AppData\Local\JetBrains\PyCharm\caches", "JetBrains" },
                new[] { @"C:\Users\Test\AppData\Roaming\Code\Cache", "Visual Studio Code" },
                new[] { @"C:\Users\Test\Videos\Bilibili", "哔哩哔哩" },
                new[] { @"C:\Users\Test\AppData\Local\EpicGamesLauncher\Saved", "Epic Games" },
                new[] { @"C:\Users\Test\AppData\Local\Docker\wsl\disk", "Docker" },
                new[] { @"C:\Users\Steam\Documents\Code", "文档" },
                new[] { @"C:\Users\Test\Documents\Project\node_modules", "Node.js" },
                new[] { @"C:\Windows\SoftwareDistribution\Download", "Windows 更新" },
                new[] { @"C:\Program Files (x86)\Steam\steamapps\common\Game", "Steam" },
                new[] { @"C:\Users\Test\Downloads", "下载" },
                new[] { @"C:\Users\Test\AppData\Local\Unknown\Cache", "其他应用缓存" },
                new[] { @"C:\Private\Test", "其他文件" }
            };
            foreach (var pair in cases)
            {
                var now = Scan(File(pair[0], "private.dat", 1, 20));
                var group = Analysis.Compare(null, now, false, false).Groups.Single();
                Check(group.Title == pair[1], "classification: " + pair[1]);
                var translated = Analysis.Compare(null, now, false, true).Groups.Single();
                Check(!translated.Title.Contains("Test") && !translated.Kind.Contains("Test"), "no private path in group label");
            }
        }
        private static void BoundedDetails(int count)
        {
            var old = Scan();
            var now = Scan();
            old.Files.Capacity = now.Files.Capacity = count;
            var random = new Random(7);
            long plus = 0, minus = 0;
            for (int i = 0; i < count; i++)
            {
                Entry f = File(@"C:\Downloads", i.ToString(), i + 1, 1000000);
                old.Files.Add(f);
                long amount = random.Next(1, 1000000);
                if ((i & 1) == 0) { f.Size += amount; plus += amount; }
                else { f.Size -= amount; minus += amount; }
                now.Files.Add(f);
            }
            var watch = Stopwatch.StartNew();
            var report = Analysis.Compare(old, now, false, true);
            watch.Stop();
            var group = report.Groups.Single();
            Check(group.Count == count && report.Growth == plus && report.Shrink == minus, "totals across all files");
            Check(group.Items.Count == 300, "bounded details");
            foreach (int direction in new[] { 1, -1 })
            {
                var actual = group.Items.Where(c => Math.Sign(c.Delta) == direction).Select(c => Math.Abs(c.Delta));
                var expected = now.Files.Select(f => direction * (f.Size - 1000000)).OrderByDescending(x => x).Take(150);
                Check(actual.SequenceEqual(expected), "150 largest changes per direction");
            }
            Console.WriteLine("{0} synthetic files per snapshot compared in {1} ms", count, watch.ElapsedMilliseconds);
        }
        public static void Main(string[] args)
        {
            MovesAndResizes();
            IdPriorityAndFallback();
            Gaps();
            RecentAndVolume();
            Classification();
            BoundedDetails(args.Contains("--million") ? 1000000 : 2500);
            Console.WriteLine("Analysis tests passed.");
        }
    }
}
