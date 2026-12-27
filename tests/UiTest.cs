using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Threading;
using System.Reflection;
using System.Threading;

namespace DiskBill
{
    internal class UiTest
    {
        static MainWindow view;
        static FrameworkElement surface;
        static string dest;
        const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
        static void Check(bool good,string label)
        { if (!good) throw new Exception("UI assertion failed: "+label); }
        static T Get<T>(string name) {return (T)typeof(MainWindow).GetField(name,Hidden).GetValue(view);}
        static void Call(string method,params object[] args)
        { typeof(MainWindow).GetMethod(method,Hidden).Invoke(view,args); }
        static IEnumerable<T> All<T>(DependencyObject obj) where T:DependencyObject
        {
            if (obj is T) yield return obj as T;
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(obj);i++)
                foreach(var v in All<T>(VisualTreeHelper.GetChild(obj,i))) yield return v;
        }
        static void Drain()
        {
            DateTime until=DateTime.UtcNow.AddSeconds(30);
            do {
                var frame=new DispatcherFrame();
                Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>frame.Continue=false));
                Dispatcher.PushFrame(frame);
                if (!Get<bool>("busy"))break;
                Thread.Sleep(10);
                if (DateTime.UtcNow>until)throw new TimeoutException();
            }while(true);
        }
        static void Layout(int w=1104,int h=780)
        {
            Drain();
            surface.Measure(new Size(w,h)); surface.Arrange(new Rect(0,0,w,h)); surface.UpdateLayout();
        }
        static void Capture(string name,int w=1104,int h=780)
        {
            Layout(w,h);
            MainWindow.SavePng(surface,Path.Combine(dest,name+".png"),1);
        }
        static void Click(string label)
        {
            Layout();
            var btn=All<Button>(surface).FirstOrDefault(x=>x.IsEnabled && AutomationProperties.GetName(x).StartsWith(label,StringComparison.Ordinal));
            if(btn==null)throw new Exception("Missing "+label+" in "+String.Join(",",All<Button>(surface).Select(x=>AutomationProperties.GetName(x))));
            btn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Layout();
        }
        static void Init(History store,bool en)
        {
            view=new MainWindow(store,en,true);
            surface=(FrameworkElement)view.Content;
            view.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            Layout();
        }
        [STAThread]
        static int Main()
        {
            var app=new App(); app.ShutdownMode=ShutdownMode.OnExplicitShutdown;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            try
            {
                dest=Path.GetFullPath(@".work\ui");
                Directory.CreateDirectory(dest);
                string run=Path.Combine(dest,Guid.NewGuid().ToString("N"));
                var store=new History(Path.Combine(run,"data"));
                Init(store,true);
                Check(Get<Report>("changes").Moved==1,"moves");
                Capture("dashboard");
                view.Export(Path.Combine(dest,"receipt-en.png"));
                Click("Docker"); Capture("docker");
                Click("Back to receipt"); Click("Shrank"); Capture("shrank");
                Click("Usage"); Capture("usage");
                Click("Recent 7d"); Capture("recent");
                Click("Grew"); Click("中文"); Capture("dashboard-zh");
                view.Export(Path.Combine(dest,"receipt-zh.png"));
                Click("Docker"); Capture("docker-zh");
                Capture("small",900,610);
                Click("返回小票"); Click("减少"); Capture("shrank-zh"); Click("增长");
                Click("查看扫描详情"); Capture("coverage");
                Click("关闭"); Click("关于与隐私"); Capture("about");
                Click("关闭");
                // True scan -> save -> modify -> rescan -> compare -> receipt.
                string folder=Path.Combine(run,"PrivateNameFixture");
                Directory.CreateDirectory(folder);
                string f=Path.Combine(folder,"PrivateExample.bin");
                File.WriteAllBytes(f,new byte[8192]);
                Call("DisplayRoot",folder); Layout();
                Click("记录第一份快照");
                Check(store.List(folder).Count==1,"baseline saved");
                Click("近 7 天改过");
                Check(Get<Report>("recent").Growth>0,"recent files");
                File.Move(f,f+"2");
                File.WriteAllBytes(f,new byte[65536]);
                Click("再次扫描");
                var r=Get<Report>("changes");
                Check(store.List(folder).Count==2 && r.Growth>0 && r.Moved==1 && r.Shrink==0,"real folder comparison");
                Layout();
                var ticket=view.Slip();
                var strings=String.Join(" ",All<TextBlock>(ticket).Select(x=>x.Text));
                Check(!strings.Contains("Private") && !strings.Contains(run) && !strings.Contains(folder),"redaction");
                view.Export(Path.Combine(dest,"fixture.png"));
                Click("历史快照"); Click("标星保留");
                Check(store.List(folder).Any(x=>x.Pinned),"pinning");
                Click("关闭");
                Click("EN"); Click("Usage"); Click("Recent 7d"); Click("Grew");
                Check(Get<Report>("changes").Growth==r.Growth,"language switch");
                // Trigger the very same timer callback against a disposable directory.
                view.ReadFree=x=>0;
                File.WriteAllBytes(f+"3",new byte[524288]);
                Call("StartWatching",1L); Layout();
                Check(Get<DispatcherTimer>("watcher")==null && store.List(folder).Count==3 &&
                    Get<Report>("changes").Growth>=524288, "one-shot threshold scan");
                Click("Dismiss");
                // Reopen simulated C: history, inject free-space readings, never scan C: here.
                var old=Demo.Make(false);
                var latest=Demo.Make(true);
                store.Save(old); store.Save(latest);
                Call("DisplayRoot",@"C:\"); Layout();
                Capture("restored");
                long reading=latest.Free-(512L<<20);
                view.ReadFree=x=>reading;
                Click("Watch space"); Capture("watch-options");
                Click("−1 GiB"); Capture("watch");
                Check(Get<DispatcherTimer>("watcher")!=null,"watch armed");
                Click("Stop watching");
                Check(Get<DispatcherTimer>("watcher")==null,"watch stopped");
                Check(MainWindow.Crossed(10,20,10) && !MainWindow.Crossed(11,20,10) &&
                    !MainWindow.Crossed(-1,20,10),"watch boundary");
                Click("Snapshots"); Capture("history");
                Click("Close"); Click("中文"); Capture("restored-zh");
                Click("自动复扫"); Capture("watch-options-zh");
                Click("−1 GiB"); Capture("watch-zh");
                Click("停止等待");
                old.Total=100; old.Free=20; latest.Total=200; latest.Free=120;
                Check(MainWindow.Net(old,latest,r)==0,"volume resize");
                // A file in place of the store directory simulates a non-writable location.
                Init(new History(f),true);
                Call("DisplayRoot",folder); Layout();
                Click("Take first snapshot"); Click("Close");
                Check(Get<bool>("unsaved") && Get<Snapshot>("current")!=null,"read-only storage");
                Click("Scan again"); Click("Close");
                Check(Get<Report>("changes")!=null,"compare without persistent store");
                Console.WriteLine("OK: demo, export, language, drill-down, scans, history, watch, volume resize, read-only storage");
                return 0;
            }
            catch(Exception e){Console.WriteLine(e);return 1;}
            finally {app.Shutdown();}
        }
    }
}
