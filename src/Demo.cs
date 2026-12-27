using System;
using System.Collections.Generic;

namespace DiskBill
{
    // No real paths or file sizes are used in the interactive demo or the README screenshots.
    internal static class Demo
    {
        internal static Snapshot Make(bool latest)
        {
            var s = new Snapshot {
                Root = @"C:\", Volume = 123, Total = 512L << 30,
                Utc = new DateTime(2026,5,18,latest ? 18 : 9,latest ? 42 : 15,0,DateTimeKind.Local).ToUniversalTime(),
                Skipped = new List<string> { @"C:\System Volume Information" }, Reparse = 23, Links = 1204
            };
            const string home = @"C:\Users\Demo\";
            long id = 0;
            Action<string,string,int,int> file = (folder,name,mb1,mb2) => {
                id++;
                int mb = latest ? mb2 : mb1;
                if (mb == 0) return;
                s.Files.Add(new Entry {
                    Id = id, Directory = folder, Name = name, Size = (long)mb << 20,
                    Created = s.Utc.Date.AddDays(-30).ToFileTimeUtc(),
                    Modified = (mb1 == mb2 ? s.Utc.AddDays(-15) : s.Utc.AddMinutes(-12)).ToFileTimeUtc()
                });
            };
            file(home + @"AppData\Local\Docker\wsl\data", "ext4.vhdx", 10562, 17400);
            file(home + @"AppData\Local\Docker\wsl\disk", "docker_data.vhdx", 640, 1200);
            file(home + @"Downloads", "studio-setup.exe", 0, 2280);
            file(home + @"Downloads", "footage.zip", 0, 1640);
            file(home + @"Downloads", "early-cut.mp4", 0, 368);
            file(home + @"AppData\Local\Google\Chrome\User Data\Default\Cache\Cache_Data", "data_3", 296, 1610);
            file(home + @"AppData\Local\Google\Chrome\User Data\Default\Cache\Cache_Data", "data_2", 810, 992);
            file(@"C:\Windows\SoftwareDistribution\Download", "feature-update.cab", 0, 987);
            file(home + @"AppData\Local\npm-cache\_cacache", "package-blob", 281, 613);
            file(home + @"AppData\Local\Temp", "session.tmp", 3088, 0);
            file(home + @"Videos", "take-01.mp4", 895, 0);
            file(home + @"Documents", "notes.pdf", 16, 16);
            file(@"C:\Windows\System32", "system.dat", 31000, 31000);
            file(@"C:\Program Files\Video Studio", "assets.dat", 12864, 12864);
            file(home + @"Pictures", latest ? "forest.jpg" : "IMG_4217.jpg", 26, 26);
            s.Free = (84342L - (latest ? 11168 : 0)) << 20;
            return s;
        }
    }
}
