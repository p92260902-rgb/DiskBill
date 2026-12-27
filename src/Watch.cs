using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace DiskBill
{
    internal partial class MainWindow
    {
        // A single free-space query every ten seconds while armed. No service or startup task.
        DispatcherTimer watcher;
        long drop;
        TextBlock meter;
        string watchNotice;
        internal static bool Crossed(long reading, long anchor, long limit)
        { return reading>=0 && anchor>=0 && limit>0 && anchor-reading>=limit; }

        void WatchOptions()
        {
            if (watcher!=null) { StopWatching(); Render(); return; }
            if (!Whole || current==null || current.Free<0 || demo) return;
            var p=Dialog(L("等空间变少时再扫一次","Scan when space drops"),505);
            Add(p,Para(L("以最新快照的剩余空间为起点。每 10 秒查看一次剩余容量，达到你选的降幅就自动复扫一次，然后停止。",
                "Checks free space every 10 seconds against the latest snapshot. Once the drop reaches your limit, DiskBill scans again and stops watching."),14),0,13);
            Add(p,Pair(L("起点","Starting point"),Time(current.Utc)+"    "+Size(current.Free)),4,15);
            var row=Columns(-1,-1,-1);
            long[] limits={256L<<20,1L<<30,5L<<30};
            for(int i=0;i<limits.Length;i++)
            {
                long target=limits[i];
                var btn=Btn("−"+Size(target),()=>{ Dismiss(); StartWatching(target); },i==1?Ink:CanvasColor,i==1?Paper:Ink);
                btn.Margin=Gap(0,0,6); btn.Height=42; btn.IsEnabled=target<=current.Free;
                Put(row,btn,i);
            }
            Add(p,row);
            Add(p,Para(L("可最小化。关闭窗口、切换位置、进入示例或手动扫描都会停止等待。若已经达到降幅，会立即复扫。",
                "You can minimize this window. Closing it, switching drives, entering the demo or scanning manually stops the watch. If already below the limit, the scan starts now."),12),14);
        }
        void StartWatching(long target)
        {
            StopWatching();
            drop=target;
            watcher=new DispatcherTimer { Interval=TimeSpan.FromSeconds(10) };
            watcher.Tick+=Tick;
            watcher.Start();
            Render(); Tick(null,EventArgs.Empty);
        }
        void StopWatching()
        {
            if(watcher!=null){watcher.Stop();watcher.Tick-=Tick;watcher=null;}
            meter=null; watchNotice=null;
        }
        internal Func<string,long> ReadFree = drive=>new DriveInfo(drive).TotalFreeSpace;
        void Tick(object sender, EventArgs e)
        {
            if(busy || watcher==null || shell.Children.Count>1) return;
            try
            {
                long free=ReadFree(root);
                meter.Text=String.Format(L("等待复扫   ·   已减少 {0} / {1}","Watching   ·   Drop {0} / {1}"),
                    Size(Math.Max(0,current.Free-free)),Size(drop));
                if(Crossed(free,current.Free,drop)) { StopWatching(); ScanNow(true); }
            }
            catch(Exception ex){ StopWatching(); Render(); Warn(ex); }
        }
        FrameworkElement Banner()
        {
            var row=Columns(-1,0);
            meter=T(watchNotice??"",12,Teal,true); meter.Margin=Gap(12); Put(row,meter);
            var cancelBtn=Btn(watcher!=null ? L("停止等待","Stop watching"):L("关闭","Dismiss"),
                ()=>{StopWatching();Render();},"Transparent",Teal,"\uE711");
            Put(row,cancelBtn,1);
            var box=Box(row,"#E6F5EE",8); box.Margin=Gap(0,0,0,14); return box;
        }
    }
}
