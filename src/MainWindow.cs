using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace DiskBill
{
    internal partial class MainWindow
    {
        readonly History history;
        readonly Grid shell = new Grid();
        string root = @"C:\";
        bool demo, busy, unsaved;
        Snapshot baseline, current;
        List<Stamp> stamps = new List<Stamp>();
        Stamp original;
        Report changes, overall, recent;
        int mode; // 0 grew, 1 shrank, 2 all, 3 recently modified
        Border sidebar;
        CancellationTokenSource cancel;
        bool Delta { get { return mode < 2 && baseline != null; } }
        Report Result { get { return Delta ? changes : mode==3 ? recent : overall; } }
        bool Whole { get { return root.Length==3; } }

        public MainWindow(History storage, bool en, bool sample)
        {
            history=storage; english=en; demo=sample;
            Theme(); shell.Background=B(Paper); Content=shell;
            Loaded += (s,e)=> { if (demo) Example(); else DisplayRoot(root); };
            Closing += (s,e)=> { if (busy) { e.Cancel=true; if(cancel!=null) cancel.Cancel(); } else StopWatching(); };
            PreviewKeyDown += (s,e)=> {
                if (e.Key==Key.Escape && busy && cancel!=null) cancel.Cancel();
                else if (e.Key==Key.Escape && shell.Children.Count>1) Dismiss();
                else if (e.Key==Key.Escape && sidebar!=null && !busy) Right();
                else if (e.Key==Key.F5 && !busy && !demo && shell.Children.Count==1) ScanNow();
            };
        }
        void Example()
        {
            StopWatching();
            demo=true; unsaved=false; root=@"C:\"; baseline=Demo.Make(false); current=Demo.Make(true);
            original=null; mode=0;
            changes=Analysis.Compare(baseline,current,false,english);
            overall=Analysis.Compare(null,current,false,english);
            recent=Analysis.Compare(null,current,true,english);
            Render();
        }

        async void DisplayRoot(string path)
        {
            if (busy) return;
            StopWatching();
            demo=false; unsaved=false; root=path; current=baseline=null; changes=overall=recent=null;
            stamps.Clear(); original=null; mode=2;
            Render();
            await Work(L("正在读取历史快照","Reading snapshots"), async (a,b,c)=> {
                stamps=await Task.Run(()=>history.List(root));
                if(stamps.Count==0) return;
                var last=stamps[0];
                var previous=stamps.Skip(1).FirstOrDefault(s=>s.Volume==last.Volume);
                await Analyze(await Task.Run(()=>history.Load(last)),previous,null);
            },false);
        }
        async void ScanNow(bool automatic=false)
        {
            if (busy || demo) return;
            StopWatching();
            await Work(L("正在扫描 ","Scanning ")+root,async (title,detail,stop)=> {
                var token=cancel.Token;
                var progress=new Progress<Tuple<int,string>>(v=>{
                    title.Text=String.Format(L("已查看 {0} 个文件","Checked {0} files"),Num(v.Item1));
                    detail.Text=v.Item2;
                });
                var data=await Task.Run(()=>Scanner.Scan(root,(n,p)=>
                    ((IProgress<Tuple<int,string>>)progress).Report(Tuple.Create(n,p)), token));
                token.ThrowIfCancellationRequested();
                stop.Visibility=Visibility.Collapsed;
                title.Text=L("正在保存并核对变化","Saving and comparing snapshots");
                detail.Text=L("快照只保存在这台电脑上。","Snapshots stay on this device.");
                Stamp saved=null;
                Exception saveError=null;
                try {
                    saved=await Task.Run(()=>history.Save(data));
                    stamps=await Task.Run(()=>history.List(root));
                } catch(Exception ex) { saveError=ex; }
                var prev = stamps.FirstOrDefault(x=>x.Volume==data.Volume && x.Utc<=data.Utc &&
                    (saved==null || x.Key!=saved.Key));
                var prior=current!=null && prev!=null && current.Utc==prev.Utc && !unsaved ? current : null;
                if(unsaved && current!=null && current.Volume==data.Volume &&
                    (prev==null || current.Utc>prev.Utc)) { prior=current; prev=null; }
                unsaved=saved==null;
                await Analyze(data,prev,prior);
                if(saveError!=null) throw new IOException((unsaved?
                    L("本次结果仅在内存中，快照未保存。请检查程序目录的空间和权限。","Results are in memory only. Check space and permissions next to DiskBill.exe."):
                    L("快照已保存，历史列表刷新失败。","Snapshot saved, but history could not refresh."))+"\n"+saveError.Message);
                if(automatic) watchNotice=L("达到设定降幅，已复扫一次并停止等待。","Drop detected. Rescanned once, watch stopped.");
            },true);
        }

        async Task Analyze(Snapshot data, Stamp against, Snapshot loaded)
        {
            var prev=loaded;
            Report delta=null;
            Exception problem=null;
            if (against!=null || loaded!=null)
            {
                try {
                    if (prev==null) prev=await Task.Run(()=>history.Load(against));
                    delta=await Task.Run(()=>Analysis.Compare(prev,data,false,english));
                } catch(Exception ex) { prev=null; against=null; problem=ex; }
            }
            Report all=ReferenceEquals(current,data)?overall:null;
            if (all==null && delta==null) all=await Task.Run(()=>Analysis.Compare(null,data,false,english));
            if (!ReferenceEquals(current,data)) recent=null;
            current=data; baseline=prev; original=against; changes=delta; overall=all;
            mode=delta==null?2 : (delta.Growth==0 && delta.Shrink>0 ? 1:0);
            if (problem!=null) throw new InvalidDataException(L("无法打开对照快照。已显示本次占用。","Could not load the baseline. Showing current usage.")+"\n"+problem.Message);
        }

        async void SetMode(int value)
        {
            if(busy) return;
            if ((value==2 && overall==null) || (value==3 && recent==null))
            {
                await Work(L("正在汇总文件","Grouping files"),async (a,b,c)=>{
                    var r=await Task.Run(()=>Analysis.Compare(null,current,value==3,english));
                    if(value==2) overall=r; else recent=r;
                    mode=value;
                },false);
            } else { mode=value; Render(); }
        }
        async void ChangeLanguage()
        {
            if (busy) return;
            if (demo) { english=!english; Example(); return; }
            if (current==null) { english=!english; Render(); return; }
            await Work(L("Switching to English","正在切换至中文"),async (a,b,c)=>{
                bool en=!english;
                var delta=baseline==null ? null : await Task.Run(()=>Analysis.Compare(baseline,current,false,en));
                var view=mode<2 ? null : await Task.Run(()=>Analysis.Compare(null,current,mode==3,en));
                changes=delta; overall=mode==2 ? view : null; recent=mode==3 ? view : null;
                english=en;
            }, false);
        }
        async Task Work(string label, Func<TextBlock,TextBlock,Button,Task> job, bool cancellable)
        {
            if (busy) return;
            busy=true; cancel=new CancellationTokenSource();
            var holder=Stack(); var title=T(label,20,Ink,true); var detail=T(root,12,Muted);
            Add(holder,title,0,14);
            var bar=new ProgressBar{ Height=5,IsIndeterminate=true,Foreground=B(Orange),Background=B(Line),
                BorderThickness=new Thickness(0) };
            Add(holder,bar,2,12); Add(holder,detail);
            var stop=Btn(L("取消扫描","Cancel scan"),()=>{ cancel.Cancel(); },Paper,Ink,null,true);
            stop.HorizontalAlignment=HorizontalAlignment.Right;
            if(!cancellable) stop.Visibility=Visibility.Collapsed;
            Add(holder,stop,22);
            Modal(holder,490);
            Exception error=null;
            try { await job(title,detail,stop); }
            catch (OperationCanceledException) { }
            catch (Exception ex) { error=ex; }
            finally { busy=false; cancel.Dispose(); cancel=null; Dismiss(); Render(); }
            if (error!=null) Warn(error);
        }

        void Render()
        {
            sidebar=null;
            var frame=new DockPanel();
            DockAt(frame,Header(),Dock.Top); DockAt(frame,Rule(),Dock.Top);
            var body=Columns(-1,388);
            var main=new DockPanel{ Margin=Gap(34,24,30,18) };
            DockAt(main,Toolbar(),Dock.Top);
            if(watcher!=null || watchNotice!=null) DockAt(main,Banner(),Dock.Top);
            if(current==null || Result==null) main.Children.Add(Welcome());
            else Dashboard(main);
            Put(body,main);
            sidebar=Box(null,CanvasColor); sidebar.Padding=Gap(21,20,21,15);
            Put(body,sidebar,1);
            frame.Children.Add(body);
            shell.Children.Clear(); shell.Children.Add(frame);
            Right();
            if (watcher!=null) Dispatcher.BeginInvoke(new Action(()=>Tick(null,EventArgs.Empty)));
        }

        FrameworkElement Header()
        {
            var g=Columns(0,0,-1,0,0,0,0);
            g.Margin=Gap(32,0,25); g.Height=65;
            var logo=Logo(); logo.VerticalAlignment=VerticalAlignment.Center;
            Put(g,logo);
            var title=T("DiskBill",23,Ink,true); title.Margin=Gap(10,0,13); Put(g,title,1);
            if(demo)
            {
                var flag=Box(T(L("演示数据","DEMO DATA"),11,Orange,true),Warm,5);
                flag.VerticalAlignment=VerticalAlignment.Center; flag.HorizontalAlignment=HorizontalAlignment.Left;
                flag.Padding=Gap(9,4,9,4); Put(g,flag,2);
            }
            var sample=Btn(demo ? L("退出示例","Exit demo") : L("查看示例","Try demo"),
                ()=>{ if(demo) DisplayRoot(returnRoot); else { returnRoot=root; Example(); } },
                demo?Warm:"Transparent",demo?Orange:Muted,demo?"\uE711":"\uE768");
            Put(g,sample,3);
            var hist=Btn(L("历史快照","Snapshots"),HistoryDialog,"Transparent",Ink,"\uE81C");
            hist.IsEnabled=!demo; Put(g,hist,4);
            Put(g,Btn(L("EN","中文"),ChangeLanguage,"Transparent",Muted,"\uE774"),5);
            Put(g,IconButton("\uE946",L("关于与隐私","About and privacy"),About),6);
            return g;
        }
        string returnRoot=@"C:\";
        FrameworkElement Toolbar()
        {
            var g=Columns(0,-1,0,0); g.Margin=Gap(0,0,0,20);
            string shortName=Whole? root.Substring(0,2):System.IO.Path.GetFileName(root);
            if(shortName.Length>18) shortName=shortName.Substring(0,15)+"…";
            var drive=Btn(shortName+"   ▾",Choose,Paper,Ink,Whole?"\uEDA2":"\uE8B7",true);
            drive.ToolTip=root; drive.IsEnabled=!demo; drive.Height=39; Put(g,drive);
            var sub=T(unsaved?L("未保存 · 仅本次可用","Unsaved · in memory"):current==null ? L("本地扫描  ·  只读","Local  ·  read only") :
                Time(current.Utc)+L("  的快照","  snapshot"),12,Muted);
            sub.Margin=Gap(13,0,6); sub.ToolTip=current==null?root:current.Utc.ToLocalTime().ToString();
            Put(g,sub,1);
            if(current!=null)
            {
                if(!demo && Whole && current.Free>=0 && watcher==null)
                {
                    var watch=Btn(L("自动复扫","Watch space"),WatchOptions,Paper,Ink,"\uE823",true);
                    watch.Height=39; watch.Margin=Gap(0,0,9);
                    watch.ToolTip=L("剩余空间减少到设定值时自动复扫一次","Rescan once after a drop in free space");
                    Put(g,watch,2);
                }
                var btn=Btn(demo ? L("扫描我的磁盘","Use my drive") : L("再次扫描","Scan again"),
                    ()=>{if(demo)DisplayRoot(returnRoot);else ScanNow();},Ink,Paper,demo?"\uE72B":"\uE72C");
                btn.Height=39; btn.ToolTip=demo ? L("退出演示，选择要扫描的磁盘","Leave demo and select a drive"):"F5";
                Put(g,btn,3);
            }
            return g;
        }

        FrameworkElement Welcome()
        {
            var p=Stack(); p.VerticalAlignment=VerticalAlignment.Center; p.MaxWidth=610;
            var big=T(L("空间都去哪了？","Where did the space go?"),english?30:36,Ink,true);
            Add(p,big,4,14);
            Add(p,Para(L("先记下现在的占用。下次空间变少时，再扫一次就能看到哪些文件长大了，哪些软件可能和它们有关。",
                "Take a snapshot now. Scan again later to see which files grew and which apps they may belong to."),15),0,24);
            try
            {
                var d=new DriveInfo(root.Substring(0,3));
                var sizes=Columns(-1,0);
                Put(sizes,T(d.Name.Substring(0,2)+"   "+Size(d.TotalFreeSpace)+L(" 可用"," free"),15,Ink,true));
                Put(sizes,T(Size(d.TotalSize)+L(" 总容量"," total"),13,Muted),1); Add(p,sizes);
                Add(p,Track(1.0-(double)d.TotalFreeSpace/d.TotalSize, d.TotalFreeSpace<d.TotalSize/10 ? Orange:Teal,9),12,28);
            } catch(IOException) { }
            var start=Btn(L("记录第一份快照","Take first snapshot"),()=>ScanNow(),Ink,Paper,"\uE710");
            start.Height=46; start.HorizontalAlignment=HorizontalAlignment.Left; start.Padding=Gap(21,0,21);
            Add(p,start);
            Add(p,Para(L("只读文件信息，不打开正文。快照保存在程序旁的 DiskBill.data 文件夹，含本机路径，请勿分享。",
                "Reads file metadata only. Private paths are saved in DiskBill.data next to the app. Keep that folder private."),12),14,22);
            return Scroll(p);
        }
    }
}
