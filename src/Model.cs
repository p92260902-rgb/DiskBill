using System;
using System.Collections.Generic;

namespace DiskBill
{
    // The directory string is shared between siblings. All times on entries are UTC FILETIME.
    public struct Entry
    {
        public string Directory, Name;
        public long Id, Size, Created, Modified; // file ID (0 if unavailable), allocated bytes
        public string FullPath { get { return System.IO.Path.Combine(Directory, Name); } }
    }

    public sealed class Snapshot
    {
        public string Root = ""; // normalized absolute path, only drive roots have a trailing slash
        public uint Volume;
        public DateTime Utc;
        public long Free, Total; // volume free/total bytes, -1 if unavailable
        public int Links, Reparse; // skipped redundant hard links, skipped reparse points
        public bool Approximate;
        public List<string> Skipped = new List<string>(); // inaccessible paths, full paths
        public List<Entry> Files = new List<Entry>(); // unique files
    }

    public sealed class Stamp
    {
        public string Root, Key; // Key is an opaque identifier owned by History
        public uint Volume;
        public DateTime Utc;
        public long Free, Total;
        public int Count;
        public bool Pinned;
    }

    public sealed class Report
    {
        public long Growth, Shrink; // positive amounts, total visible delta = Growth - Shrink
        public int Moved, Ignored; // moved/renamed files, excluded because of missing coverage
        public List<Bucket> Groups = new List<Bucket>();
    }

    public sealed class Bucket
    {
        public string Title, Kind; // localized name and brief category. Never raw private path
        public long Growth, Shrink;
        public int Count;
        // Largest positive/negative changes per group. Bound memory, max 150 per direction.
        public List<Change> Items = new List<Change>();
    }

    public sealed class Change
    {
        public string Path;
        public long Before, After; // allocated bytes, positive or zero
        public string Status; // invariant: "new", "gone", "up", "down", "current"
        public long Delta { get { return After - Before; } }
    }
}
