using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Threading;
using DiskBill;

// Manually invoked read-only diagnostic. Shows aggregate categories only.
class Inspect
{
    static void Show(Report r)
    {
        Console.WriteLine("growth {0:n0}, shrink {1:n0}, excluded {2}, moves {3}",r.Growth,r.Shrink,r.Ignored,r.Moved);
        foreach(var x in r.Groups.Take(12)) Console.WriteLine("{0} {1} +{2:n1} / -{3:n1} MiB",x.Title,x.Count,x.Growth/1048576.0,x.Shrink/1048576.0);
    }
    static void Main(string[] args)
    {
        var timer = Stopwatch.StartNew();
        var history = new History(args[1]);
        var entries = history.List(args[0]);
        var data = args.Length>2 ? history.Load(entries[0]) : Scanner.Scan(args[0], null, CancellationToken.None);
        Console.WriteLine("{0:u} files {1} skip {2} hard links {3} reparse {4} approx {5} free {6} / {7} in {8}",
             data.Utc,data.Files.Count,data.Skipped.Count,data.Links,data.Reparse,data.Approximate,data.Free,data.Total,timer.Elapsed);
        if (args.Length==2) history.Save(data);
        Console.WriteLine("save/load at "+timer.Elapsed);
        var latest=history.Load(history.List(args[0])[0]);
        if (latest.Files.Count!=data.Files.Count) throw new Exception("count mismatch");
        Console.WriteLine("full at "+timer.Elapsed);
        Show(Analysis.Compare(null,latest,false,false));
        Console.WriteLine("recent at "+timer.Elapsed);
        Show(Analysis.Compare(null,latest,true,false));
        if(entries.Count>(args.Length>2 ? 1 : 0)) {
           Console.WriteLine("changes at "+timer.Elapsed);
           Show(Analysis.Compare(history.Load(entries[args.Length>2 ? 1 : 0]),latest,false,false));
        }
        Console.WriteLine("done at "+timer.Elapsed);
    }
}
