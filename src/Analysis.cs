using System;
using System.Collections.Generic;

namespace DiskBill
{
    // Pure analysis of two snapshots. In particular, we never reopen a path to
    // guess an owner, or rely on a file from an old snapshot still existing.
    public static class Analysis
    {
        public static Report Compare(Snapshot before, Snapshot after, bool recentOnly, bool english)
        {
            if (after == null) throw new ArgumentNullException("after");
            var output = new Summary(english);
            if (before == null || recentOnly)
            {
                // Recent is an occupancy view as of the captured time, not a
                // claim that all these bytes were written during the last week.
                long end = recentOnly ? after.Utc.ToFileTimeUtc() : 0;
                long start = end - TimeSpan.FromDays(7).Ticks;
                foreach (Entry file in after.Files)
                {
                    if (recentOnly && (file.Modified <= 0 || file.Modified < start || file.Modified > end))
                        continue;
                    output.Add(file, 0, file.Size, "current");
                }
                return output.Finish();
            }
            if (!String.Equals(before.Root, after.Root, StringComparison.OrdinalIgnoreCase)
                || (before.Volume != 0 && after.Volume != 0 && before.Volume != after.Volume))
                throw new ArgumentException(english
                    ? "The two snapshots must cover the same folder on the same volume."
                    : "只能比较同一磁盘、同一路径的两次扫描。");

            var oldUsed = new bool[before.Files.Count];
            var newUsed = new bool[after.Files.Count];
            MatchIds(before.Files, after.Files, oldUsed, newUsed, output);
            MatchPaths(before.Files, after.Files, oldUsed, newUsed, output);
            // A path missing on one side is not evidence of a change when its
            // parent directory was inaccessible or a reparse point on that side.
            var oldGaps = new CoverageGaps(before.Skipped);
            var newGaps = new CoverageGaps(after.Skipped);
            for (int i = 0; i < after.Files.Count; i++)
            {
                if (newUsed[i]) continue;
                Entry f = after.Files[i];
                if (oldGaps.Covers(f)) output.Result.Ignored++;
                else output.Add(f, 0, f.Size, "new");
            }
            for (int i = 0; i < before.Files.Count; i++)
            {
                if (oldUsed[i]) continue;
                Entry f = before.Files[i];
                if (newGaps.Covers(f)) output.Result.Ignored++;
                else output.Add(f, f.Size, 0, "gone");
            }
            return output.Finish();
        }

        // Build one index at a time. Match IDs globally *before* any path
        // fallback, so a new file at a moved file's old name cannot steal it.
        private static void MatchIds(List<Entry> oldFiles, List<Entry> newFiles,
            bool[] oldUsed, bool[] newUsed, Summary output)
        {
            int count = 0;
            foreach (Entry file in oldFiles) if (file.Id != 0) count++;
            if (count == 0) return;
            var index = new Dictionary<long, int>(count);
            for (int i = 0; i < oldFiles.Count; i++)
            {
                long id = oldFiles[i].Id;
                if (id != 0) index[id] = i;
            }
            for (int i = 0; i < newFiles.Count; i++)
            {
                Entry current = newFiles[i];
                int prior;
                if (current.Id == 0 || !index.TryGetValue(current.Id, out prior) || oldUsed[prior]) continue;
                oldUsed[prior] = newUsed[i] = true;
                output.Match(oldFiles[prior], current);
            }
        }

        private static void MatchPaths(List<Entry> oldFiles, List<Entry> newFiles,
            bool[] oldUsed, bool[] newUsed, Summary output)
        {
            bool anyUnknown = false;
            foreach (Entry f in newFiles) if (f.Id == 0) { anyUnknown = true; break; }
            int count = 0;
            for (int i = 0; i < oldFiles.Count; i++)
                if (!oldUsed[i] && (anyUnknown || oldFiles[i].Id == 0)) count++;
            if (count == 0) return;
            var index = new Dictionary<PathKey, int>(count);
            for (int i = 0; i < oldFiles.Count; i++)
                if (!oldUsed[i] && (anyUnknown || oldFiles[i].Id == 0))
                    index[new PathKey(oldFiles[i])] = i;
            for (int i = 0; i < newFiles.Count; i++)
            {
                if (newUsed[i]) continue;
                Entry current = newFiles[i];
                int prior;
                if (!index.TryGetValue(new PathKey(current), out prior) || oldUsed[prior]) continue;
                // Two known but different IDs mean the file was replaced.
                if (current.Id != 0 && oldFiles[prior].Id != 0) continue;
                oldUsed[prior] = newUsed[i] = true;
                output.Match(oldFiles[prior], current);
            }
        }

        // Reuse directory strings from the scanner rather than allocating full
        // paths for every entry when a filesystem has no stable file IDs.
        private struct PathKey : IEquatable<PathKey>
        {
            private readonly string dir, name;
            public PathKey(Entry f) : this(f.Directory, f.Name) { }
            public PathKey(string dir, string name) { this.dir = dir; this.name = name; }
            public bool Equals(PathKey other)
            {
                return String.Equals(name, other.name, StringComparison.OrdinalIgnoreCase)
                    && String.Equals(dir, other.dir, StringComparison.OrdinalIgnoreCase);
            }
            public override bool Equals(object obj) { return obj is PathKey && Equals((PathKey)obj); }
            public override int GetHashCode()
            {
                return unchecked(StringComparer.OrdinalIgnoreCase.GetHashCode(dir) * 397
                    ^ StringComparer.OrdinalIgnoreCase.GetHashCode(name));
            }
        }

        private sealed class CoverageGaps
        {
            private readonly HashSet<string> paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            private readonly HashSet<PathKey> exact = new HashSet<PathKey>();
            private string previous;
            private bool covered;
            public CoverageGaps(List<string> skipped)
            {
                foreach (string path in skipped)
                {
                    string p = path.TrimEnd('\\');
                    paths.Add(p);
                    int slash = p.LastIndexOf('\\');
                    if (slash < 0) continue;
                    int length = slash > 0 && p[slash - 1] == ':' ? slash + 1 : slash;
                    exact.Add(new PathKey(p.Substring(0, length), p.Substring(slash + 1)));
                }
            }
            public bool Covers(Entry file)
            {
                if (paths.Count == 0) return false;
                if (previous != file.Directory)
                {
                    previous = file.Directory;
                    string p = previous.TrimEnd('\\');
                    while (!(covered = paths.Contains(p)))
                    {
                        int slash = p.LastIndexOf('\\');
                        if (slash < 0) break;
                        p = p.Substring(0, slash);
                    }
                }
                return covered || exact.Contains(new PathKey(file));
            }
        }

        private sealed class Summary
        {
            public readonly Report Result = new Report();
            private readonly bool english;
            private readonly Dictionary<Origin, Group> groups = new Dictionary<Origin, Group>();
            private string previous;
            private Origin directoryOrigin;
            public Summary(bool english) { this.english = english; }
            public void Match(Entry old, Entry current)
            {
                if (current.Directory != old.Directory || current.Name != old.Name) Result.Moved++;
                if (current.Size == old.Size) return;
                // A move plus a resize contributes only the size difference,
                // counted once under the current location.
                Add(current, old.Size, current.Size, current.Size > old.Size ? "up" : "down");
            }
            public void Add(Entry file, long before, long after, string status)
            {
                long delta = after - before;
                if (delta == 0) return;
                if (previous != file.Directory)
                {
                    previous = file.Directory;
                    directoryOrigin = IdentifyDirectory(previous);
                }
                Origin origin = directoryOrigin ?? IdentifyFile(file.Name);
                if (origin == Os && file.Name.Equals("memory.dmp", StringComparison.OrdinalIgnoreCase))
                    origin = Logs;
                Group group;
                if (!groups.TryGetValue(origin, out group))
                {
                    group = new Group();
                    group.Row.Title = english ? origin.En : origin.Zh;
                    group.Row.Kind = english ? origin.CategoryEn : origin.CategoryZh;
                    groups.Add(origin, group);
                }
                group.Row.Count++;
                if (delta > 0)
                {
                    group.Row.Growth += delta;
                    Result.Growth += delta;
                    group.Positive.Offer(file, before, after, status);
                }
                else
                {
                    group.Row.Shrink -= delta;
                    Result.Shrink -= delta;
                    group.Negative.Offer(file, before, after, status);
                }
            }
            public Report Finish()
            {
                foreach (Group group in groups.Values)
                {
                    Bucket row = group.Row;
                    row.Items.AddRange(group.Positive.Items);
                    row.Items.AddRange(group.Negative.Items);
                    row.Items.Sort(delegate(Change a, Change b)
                    {
                        int bySize = Math.Abs(b.Delta).CompareTo(Math.Abs(a.Delta));
                        return bySize != 0 ? bySize : String.CompareOrdinal(a.Path, b.Path);
                    });
                    Result.Groups.Add(row);
                }
                Result.Groups.Sort(delegate(Bucket a, Bucket b)
                {
                    int bySize = Math.Max(b.Growth, b.Shrink).CompareTo(Math.Max(a.Growth, a.Shrink));
                    return bySize != 0 ? bySize : String.CompareOrdinal(a.Title, b.Title);
                });
                return Result;
            }
        }

        private sealed class Group
        {
            public readonly Bucket Row = new Bucket();
            public readonly Largest Positive = new Largest(), Negative = new Largest();
        }

        // Keep a min-heap of the largest magnitudes. Even for a million files
        // in one group, only the top 150 references per direction survive.
        private sealed class Largest
        {
            private const int Limit = 150;
            public readonly List<Change> Items = new List<Change>();
            public void Offer(Entry file, long before, long after, string status)
            {
                long size = Math.Abs(after - before);
                int i = Items.Count;
                Change item;
                if (i < Limit)
                {
                    item = new Change();
                    Items.Add(item);
                    while (i > 0)
                    {
                        int parent = (i - 1) / 2;
                        if (Math.Abs(Items[parent].Delta) <= size) break;
                        Items[i] = Items[parent];
                        i = parent;
                    }
                }
                else
                {
                    item = Items[0];
                    if (size <= Math.Abs(item.Delta)) return;
                    i = 0;
                    while (2 * i + 1 < Limit)
                    {
                        int child = 2 * i + 1;
                        if (child + 1 < Limit && Math.Abs(Items[child + 1].Delta) < Math.Abs(Items[child].Delta))
                            child++;
                        if (size <= Math.Abs(Items[child].Delta)) break;
                        Items[i] = Items[child];
                        i = child;
                    }
                }
                item.Path = file.FullPath;
                item.Before = before;
                item.After = after;
                item.Status = status;
                Items[i] = item;
            }
        }

        // Localized, fixed labels only: a username, project or arbitrary
        // directory name must not slip into an exported summary. These are
        // clues from paths, never evidence that a process performed a write.
        private sealed class Origin
        {
            public readonly string Zh, En, CategoryZh, CategoryEn;
            public Origin(string zh, string en, string categoryZh, string categoryEn)
            {
                Zh = zh; En = en; CategoryZh = categoryZh; CategoryEn = categoryEn;
            }
        }
        private static readonly Origin
            WeChat = new Origin("微信", "WeChat", "聊天文件与应用数据", "Chat files and app data"),
            QQ = new Origin("QQ 与 TIM", "QQ & TIM", "聊天文件与应用数据", "Chat files and app data"),
            WeCom = new Origin("企业微信", "WeCom", "协作与聊天文件", "Work chat and files"),
            Tencent = new Origin("腾讯其他应用", "Other Tencent apps", "腾讯应用目录", "Tencent app folders"),
            Meeting = new Origin("腾讯会议", "Tencent Meeting", "会议与录制数据", "Meeting data and recordings"),
            Feishu = new Origin("飞书与 Lark", "Feishu & Lark", "协作与聊天文件", "Work chat and files"),
            Ding = new Origin("钉钉", "DingTalk", "协作与聊天文件", "Work chat and files"),
            Teams = new Origin("Microsoft Teams", "Microsoft Teams", "协作与聊天文件", "Work chat and files"),
            Telegram = new Origin("Telegram", "Telegram", "聊天文件与应用数据", "Chat files and app data"),
            Discord = new Origin("Discord", "Discord", "聊天文件与应用数据", "Chat files and app data"),
            Wps = new Origin("WPS Office", "WPS Office", "办公应用与文档数据", "Office apps and documents"),
            Office = new Origin("Microsoft Office", "Microsoft Office", "办公应用与文档数据", "Office apps and documents"),
            Baidu = new Origin("百度网盘", "Baidu Netdisk", "网盘与下载数据", "Cloud storage and downloads"),
            Cloud = new Origin("其他网盘", "Other cloud drives", "网盘与下载数据", "Cloud storage and downloads"),
            Xunlei = new Origin("迅雷", "Xunlei", "下载工具与下载数据", "Download manager and files"),
            Codex = new Origin("Codex", "Codex", "客户端、工具与会话数据", "App, tools and session data"),
            ChatGpt = new Origin("ChatGPT", "ChatGPT", "客户端与应用数据", "Client and app data"),
            Claude = new Origin("Claude", "Claude", "客户端、工具与会话数据", "App, tools and session data"),
            Models = new Origin("本地模型工具", "Local model tools", "模型与应用数据", "Models and app data"),
            Jianying = new Origin("剪映", "CapCut", "视频草稿、素材与缓存", "Drafts, media and cache"),
            Adobe = new Origin("Adobe", "Adobe", "创作工具与素材缓存", "Creative tools and media cache"),
            Resolve = new Origin("DaVinci Resolve", "DaVinci Resolve", "视频剪辑与渲染数据", "Video editing and render data"),
            Obs = new Origin("OBS Studio", "OBS Studio", "录屏与直播工具", "Recording and streaming"),
            Bili = new Origin("哔哩哔哩", "Bilibili", "视频应用与缓存", "Video app and cache"),
            Douyin = new Origin("抖音与 TikTok", "Douyin & TikTok", "视频应用与缓存", "Video apps and caches"),
            TencentVideo = new Origin("腾讯视频", "Tencent Video", "视频应用与缓存", "Video app and cache"),
            Streaming = new Origin("其他视频平台", "Other streaming apps", "视频应用与缓存", "Video apps and caches"),
            QQMusic = new Origin("QQ 音乐", "QQ Music", "音乐应用与缓存", "Music app and cache"),
            Netease = new Origin("网易云音乐", "NetEase Cloud Music", "音乐应用与缓存", "Music app and cache"),
            Chrome = new Origin("Google Chrome", "Google Chrome", "浏览器", "Browser"),
            Edge = new Origin("Microsoft Edge", "Microsoft Edge", "浏览器", "Browser"),
            Firefox = new Origin("Firefox", "Firefox", "浏览器", "Browser"),
            Browsers = new Origin("其他浏览器", "Other browsers", "浏览器", "Browser"),
            Steam = new Origin("Steam", "Steam", "游戏与平台数据", "Games and platform data"),
            Epic = new Origin("Epic Games", "Epic Games", "游戏与平台数据", "Games and platform data"),
            WeGame = new Origin("WeGame 与腾讯游戏", "WeGame & Tencent Games", "游戏与平台数据", "Games and platform data"),
            Hoyo = new Origin("米哈游", "HoYoverse", "游戏与平台数据", "Games and platform data"),
            Blizzard = new Origin("暴雪战网", "Battle.net", "游戏与平台数据", "Games and platform data"),
            Riot = new Origin("Riot Games", "Riot Games", "游戏与平台数据", "Games and platform data"),
            Xbox = new Origin("Xbox", "Xbox", "游戏与平台数据", "Games and platform data"),
            Graphics = new Origin("显卡工具与缓存", "GPU software and caches", "驱动与着色器数据", "Drivers and shader data"),
            Games = new Origin("其他游戏", "Other games", "游戏与平台数据", "Games and platform data"),
            Docker = new Origin("Docker", "Docker", "容器与开发环境", "Containers and development"),
            Linux = new Origin("Linux 子系统", "WSL", "虚拟磁盘与开发环境", "Virtual disks and development"),
            Node = new Origin("Node.js", "Node.js", "依赖包与工具缓存", "Dependencies and tool caches"),
            Python = new Origin("Python", "Python", "虚拟环境与包缓存", "Environments and package caches"),
            Uv = new Origin("uv", "uv", "Python 工具、环境与包缓存", "Python tools, environments and cache"),
            JetBrains = new Origin("JetBrains", "JetBrains", "开发工具与索引缓存", "IDE and index caches"),
            VsCode = new Origin("Visual Studio Code", "Visual Studio Code", "编辑器、扩展与缓存", "Editor, extensions and cache"),
            Cursor = new Origin("Cursor", "Cursor", "编辑器、扩展与缓存", "Editor, extensions and cache"),
            Antigravity = new Origin("Antigravity", "Antigravity", "开发工具与缓存", "Developer tools and cache"),
            Tools = new Origin("开发工具", "Developer tools", "编辑器、依赖与构建数据", "Editors, packages and builds"),
            Updates = new Origin("Windows 更新", "Windows Update", "更新下载与安装数据", "Updates and installation data"),
            Os = new Origin("Windows 系统", "Windows", "系统组件", "System components"),
            Logs = new Origin("系统日志与转储", "Logs and dumps", "Windows 诊断", "Windows diagnostics"),
            Memory = new Origin("休眠与虚拟内存", "Hibernation and paging", "Windows 系统", "Windows"),
            Restore = new Origin("系统卷信息", "System Volume Information", "还原点与卷数据", "Restore points and volume data"),
            Recycle = new Origin("回收站", "Recycle Bin", "已移入回收站的文件", "Recycled files"),
            Temp = new Origin("临时文件夹", "Temporary folders", "系统与程序临时文件", "System and app temporary files"),
            AppCache = new Origin("其他应用缓存", "Other app caches", "缓存目录", "Cache folders"),
            Local = new Origin("本地应用数据", "Local app data", "AppData · Local", "AppData · Local"),
            Roaming = new Origin("漫游应用数据", "Roaming app data", "AppData · Roaming", "AppData · Roaming"),
            Shared = new Origin("共享应用数据", "Shared app data", "ProgramData", "ProgramData"),
            Programs = new Origin("已安装的程序", "Installed programs", "程序目录", "Program folders"),
            Download = new Origin("下载", "Downloads", "个人文件夹", "Personal folder"),
            Desktop = new Origin("桌面", "Desktop", "个人文件夹", "Personal folder"),
            Documents = new Origin("文档", "Documents", "个人文件夹", "Personal folder"),
            Pictures = new Origin("图片", "Pictures", "个人文件夹", "Personal folder"),
            Videos = new Origin("视频", "Videos", "个人文件夹", "Personal folder"),
            Music = new Origin("音乐", "Music", "个人文件夹", "Personal folder"),
            OneDrive = new Origin("OneDrive", "OneDrive", "同步文件夹", "Synced folder"),
            Archive = new Origin("压缩包与安装包", "Archives and installers", "按扩展名归类", "By file extension"),
            Media = new Origin("音视频与图片", "Media files", "按扩展名归类", "By file extension"),
            Disk = new Origin("磁盘映像", "Disk images", "按扩展名归类", "By file extension"),
            Other = new Origin("其他文件", "Other files", "未识别来源", "Unrecognized origin");

        // Walk once from the outside in, so nested node_modules, caches and
        // bundled runtimes belong to the enclosing app. Generic names such as
        // "Code" only count in an app folder. Never turn an unknown component
        // into an output label, even for an unrecognized Store package.
        private static Origin IdentifyApp(string path)
        {
            string[] parts = path.Split('\\');
            Origin fallback = null;
            for (int i = 1; i < parts.Length - 1; ++i)
            {
                if (i == 2 && parts[1] == "users") continue; // user name
                string parent = parts[i - 1], part = parts[i];
                if (parent == "windowsapps" || parent == "packages")
                {
                    if (part.StartsWith("openai.codex", StringComparison.Ordinal)) return Codex;
                    if (part.StartsWith("openai.chatgpt", StringComparison.Ordinal)) return ChatGpt;
                    if (part.StartsWith("anthropic.claude", StringComparison.Ordinal)) return Claude;
                    if (part.StartsWith("tencent.wechat", StringComparison.Ordinal)) return WeChat;
                    if (part.StartsWith("tencent.qq_", StringComparison.Ordinal)) return QQ;
                    if (part.StartsWith("msteams_", StringComparison.Ordinal)) return Teams;
                    if (part.StartsWith("microsoft.gamingapp_", StringComparison.Ordinal)) return Xbox;
                    if (part.StartsWith("canonicalgrouplimited.ubuntu", StringComparison.Ordinal)
                        || part.StartsWith("thedebianproject.debian", StringComparison.Ordinal)) return Linux;
                }
                bool appFolder = parent == "local" || parent == "roaming" || parent == "programs"
                    || parent == "program files" || parent == "program files (x86)" || parent == "programdata";
                switch (part)
                {
                    case "temp": case "tmp": return Temp;
                    case ".codex": return Codex;
                    case "codex": if (appFolder || parent == "openai") return Codex; break;
                    case "chatgpt": if (appFolder || parent == "openai") return ChatGpt; break;
                    case ".claude": case "anthropicclaude": case "claude code": return Claude;
                    case "claude": if (appFolder || parent == "anthropic") return Claude; break;
                    case ".ollama": case ".lmstudio": case "lm studio": case "huggingface": return Models;
                    case "tencent": if (appFolder) fallback = Tencent; break;
                    case "wechat files": case "weixin files": case "xwechat_files": case "wechatappex": return WeChat;
                    case "wechat": case "weixin": case "xwechat":
                        if (appFolder || parent == "tencent") return WeChat; break;
                    case "tencent files": case "qqnt": case "qq files": return QQ;
                    case "qq": case "tim": if (appFolder || parent == "tencent") return QQ; break;
                    case "wxwork": case "wecom": case "wxwork files": return WeCom;
                    case "wemeet": case "wemeetapp": case "tencent meeting": case "腾讯会议": return Meeting;
                    case "feishu": case "larkshell": case "bytedance lark": return Feishu;
                    case "dingtalk": case "dingding": return Ding;
                    case "microsoft teams": case "msteams": return Teams;
                    case "teams": if (parent == "microsoft") return Teams; break;
                    case "telegram desktop": case "telegram files": return Telegram;
                    case "discord": if (appFolder) return Discord; break;
                    case "wps office": case "wps cloud files": case "wpsdrive": case "kdocs": return Wps;
                    case "office6": case "wps": case "wpsaddons": case "wpscloud":
                        if (parent == "kingsoft" || appFolder) return Wps; break;
                    case "microsoft office": return Office;
                    case "office": case "outlook": case "onenote": if (parent == "microsoft") return Office; break;
                    case "baidunetdisk": case "baidunetdiskdownload": case "baiduyundownload": return Baidu;
                    case "aliyundrive": case "alipan": case "quark cloud drive": case "quarkpan": return Cloud;
                    case "thunder network": case "thunderdownload": case "xunlei": case "迅雷下载": return Xunlei;
                    case "jianyingpro": case "jianying": case "capcut": case "com.lemon.lvpro":
                    case "剪映专业版": case "jianyingpro drafts": case "capcut drafts": return Jianying;
                    case "adobe": case "creative cloud files": case "adobe premiere pro": return Adobe;
                    case "davinci resolve": case "davinci resolve project library": return Resolve;
                    case "obs-studio": case "obs studio": return Obs;
                    case "bilibili": case "bilibilicache": case "bilibili desktop": case "哔哩哔哩": return Bili;
                    case "douyin": case "tiktok": return Douyin;
                    case "qqlive": case "tencent video": case "腾讯视频": return TencentVideo;
                    case "iqiyi": case "qiyi": case "youku": case "mgtv": return Streaming;
                    case "qqmusic": case "qq音乐": return QQMusic;
                    case "cloudmusic": case "neteasecloudmusic": case "网易云音乐": return Netease;
                    case "chrome": case "chrome sxs": if (parent == "google") return Chrome; break;
                    case "edge": case "edgewebview": if (parent == "microsoft") return Edge; break;
                    case "mozilla firefox": return Firefox;
                    case "firefox": if (parent == "mozilla") return Firefox; break;
                    case "bravesoftware": case "opera software": case "chromium":
                    case "vivaldi": case "qqbrowser": case "360chrome": return Browsers;
                    case "steamapps": case "steamlibrary": case "steam": return Steam;
                    case "epic games": case "epicgameslauncher": case "epiconlineservices": return Epic;
                    case "wegame": case "wegameapps": case "tencent games": case "腾讯游戏": return WeGame;
                    case "hoyoplay": case "mihoyo": case "hoyoverse": case "genshin impact": return Hoyo;
                    case "blizzard entertainment": case "battle.net": return Blizzard;
                    case "riot games": case "riot client": case "valorant": return Riot;
                    case "xboxgames": case "xbox": return Xbox;
                    case "games": case "saved games": fallback = Games; break;
                    case "nvidia corporation": case "nvidia": case "d3dscache": case "amd": return Graphics;
                    case "docker": case "dockerdesktop": case ".docker": return Docker;
                    case "wsl": return Linux;
                    case "jetbrains": case "jetbrains toolbox": return JetBrains;
                    case ".vscode": case "microsoft vs code": case "code - insiders": return VsCode;
                    case "code": if (parent == "roaming") return VsCode; break;
                    case ".cursor": return Cursor;
                    case "cursor": if (appFolder) return Cursor; break;
                    case ".antigravity": case "antigravity": return Antigravity;
                    case "uv": if (appFolder || parent == ".cache" || parent == "share" || parts[i + 1] == "cache")
                            return Uv; break;
                    case "node_modules": case "npm-cache": case ".npm": case ".pnpm-store": return Node;
                    case "pnpm": if (parts[i + 1] == "store") return Node; break;
                    case "yarn": if (parts[i + 1] == "cache") return Node; break;
                    case "pip": if (parent == ".cache" || parts[i + 1] == "cache") return Python; break;
                    case ".venv": case "site-packages": case "__pycache__": case "miniconda3": case "anaconda3": return Python;
                    case ".gradle": case ".nuget": case ".cargo": case ".m2": case ".git":
                    case "microsoft visual studio": case ".android": return Tools;
                    case "android": if (parts[i + 1] == "sdk") return Tools; break;
                }
            }
            return fallback;
        }

        private static Origin IdentifyDirectory(string directory)
        {
            string p = directory.TrimEnd('\\').ToLowerInvariant() + "\\";
            // Match complete path components, most specific first. In
            // particular, chat folders are often nested under Documents.
            if (p.Contains(@"\$recycle.bin\")) return Recycle;
            if (p.Contains(@"\system volume information\")) return Restore;
            if (p.Contains(@"\windows\softwaredistribution\") || p.Contains(@"\windows\deliveryoptimization\")
                || p.Contains(@"\$windows.~bt\") || p.Contains(@"\$windows.~ws\") || p.Contains(@"\windows.old\"))
                return Updates;
            if (p.Contains(@"\windows\logs\") || p.Contains(@"\windows\minidump\") || p.Contains(@"\crashdumps\")
                || p.Contains(@"\windows\wer\")) return Logs;
            Origin app = IdentifyApp(p);
            if (app != null) return app;
            if (p.Contains(@"\downloads\") || p.Contains(@"\下载\")) return Download;
            if (p.Contains(@"\desktop\") || p.Contains(@"\桌面\")) return Desktop;
            if (p.Contains(@"\documents\") || p.Contains(@"\文档\")) return Documents;
            if (p.Contains(@"\pictures\") || p.Contains(@"\图片\")) return Pictures;
            if (p.Contains(@"\videos\") || p.Contains(@"\视频\")) return Videos;
            if (p.Contains(@"\music\") || p.Contains(@"\音乐\")) return Music;
            if (p.Contains(@"\onedrive\") || p.Contains(@"\onedrive - ")) return OneDrive;
            if (p.Contains(@"\cache\") || p.Contains(@"\caches\") || p.Contains(@"\.cache\")
                || p.Contains(@"\code cache\") || p.Contains(@"\gpucache\") || p.Contains(@"\localcache\")) return AppCache;
            if (p.Contains(@"\appdata\local\") || p.Contains(@"\appdata\locallow\")) return Local;
            if (p.Contains(@"\appdata\roaming\")) return Roaming;
            if (p.Contains(@"\programdata\")) return Shared;
            if (p.Contains(@"\program files\") || p.Contains(@"\program files (x86)\")) return Programs;
            if (p.Contains(@"\windows\")) return Os;
            return null;
        }

        private static Origin IdentifyFile(string name)
        {
            if (name.Equals("hiberfil.sys", StringComparison.OrdinalIgnoreCase)
                || name.Equals("pagefile.sys", StringComparison.OrdinalIgnoreCase)
                || name.Equals("swapfile.sys", StringComparison.OrdinalIgnoreCase)) return Memory;
            int dot = name.LastIndexOf('.');
            if (dot < 0 || name.Length - dot > 6) return Other;
            switch (name.Substring(dot).ToLowerInvariant())
            {
                case ".iso": case ".vhd": case ".vhdx": case ".vmdk": case ".vdi": case ".img": return Disk;
                case ".7z": case ".rar": case ".zip": case ".gz": case ".msi": case ".apk": case ".cab": return Archive;
                case ".mp4": case ".mov": case ".avi": case ".mkv": case ".webm": case ".mp3": case ".wav":
                case ".flac": case ".jpg": case ".jpeg": case ".png": case ".heic": case ".webp": return Media;
                default: return Other;
            }
        }
    }
}
