using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace DiskBill
{
    internal partial class MainWindow
    {
        static bool Measured(Snapshot a, Snapshot b)
        { return a!=null && b.Root.Length==3 && a.Free>=0 && b.Free>=0 && a.Total>=a.Free && b.Total>=b.Free; }
        internal static long Net(Snapshot a, Snapshot b, Report r)
        { return Measured(a,b)?(b.Total-b.Free)-(a.Total-a.Free):r.Growth-r.Shrink; }

        void Dashboard(DockPanel main)
        {
            var top=Stack(); var r=Result;
            long net=Delta ? Net(baseline,current,r) : r.Growth;
            var headline=Columns(-1,0);
            string label=Delta ? (Measured(baseline,current)?L("磁盘已用空间变化","Change in disk usage"):L("可见文件净变化","Net change in visible files")) :
                mode==3 ? L("最近 7 天改过的文件 · 当前大小","Modified in 7 days · current size") :
                L("扫描到的文件占用","Space used by scanned files");
            Put(headline,T(label,14,Muted,true));
            if(current.Free>=0) Put(headline,T(Size(current.Free)+L(" 剩余"," free on drive"),13,Muted),1);
            Add(top,headline,1);
            var amount=Columns(-1,0);
            Put(amount,T(Delta ? Signed(net):Size(net),39,Delta?(net>0?Orange:net<0?Teal:Ink):Ink,true));
            if (Delta)
            {
                var sum=Stack(); var up=T("↑  "+Size(r.Growth),14,Orange,true,true);
                var down=T("↓  "+Size(r.Shrink),14,Teal,true,true);
                Add(sum,up,0,3); Add(sum,down); sum.VerticalAlignment=VerticalAlignment.Center; Put(amount,sum,1);
                sum.ToolTip=L("可见文件分别增长、减少的合计","Total increases and decreases in visible files");
            }
            Add(top,amount,2,7);
            var note=Delta ? Time(baseline.Utc)+"   →   "+Time(current.Utc):
                mode==3 ? L("文件可能以前就存在。这里显示现在的大小，不代表新增。","Existing files are included. This is current size, not growth."):
                unsaved ? L("快照无法写入，关闭后本次结果将丢失。","Snapshot not saved. Results will be lost on close.") :
                baseline==null ? L("第一份快照已保存。下次再扫，就能看出哪些文件变大了。","Baseline saved. Scan again to see what grew.") :
                L("按本次快照中的文件占用排序。","Ranked by allocated size in the latest snapshot.");
            var tip=T(note,13,Muted, false,Delta); tip.ToolTip=note; Add(top,tip,0,19);
            Add(top,Rule());
            var nav=Stack(true);
            var captions=new[]{L("增长","Grew"),L("减少","Shrank"),L("当前占用","Usage"),L("近 7 天改过","Recent 7d")};
            for(int i=0;i<4;i++)
            {
                int index=i;
                if(index<2 && baseline==null) continue;
                var t=Btn(captions[i],()=>SetMode(index),mode==i ? Ink : "Transparent",mode==i?Paper:Muted);
                t.Padding=Gap(12,5,12,5); t.Margin=Gap(0,0,3); nav.Children.Add(t);
            }
            Add(top,nav,17,9);
            DockAt(main,top,Dock.Top);
            var footer=Btn("",Coverage);
            footer.Content=T((current.Approximate?L("估算 · ","Estimate · "):"")+
                Num(current.Files.Count)+L(" 个文件   ·   "," files   ·   ")+
                L("跳过 ","Skipped ")+Num(current.Skipped.Count)+L(" 处   ·   查看扫描详情  ›"," paths   ·   Scan details  ›"),12,Muted);
            footer.Padding=Gap(0,7); footer.HorizontalContentAlignment=HorizontalAlignment.Left;
            AutomationPropertiesFix(footer,L("查看扫描详情","Scan details"));
            DockAt(main,footer,Dock.Bottom);
            var list=Stack();
            Func<Bucket,long> weight=x=>mode==1?x.Shrink:x.Growth;
            long max=r.Groups.Count==0 ? 0:r.Groups.Max(weight);
            foreach (var b in r.Groups.Where(x=>weight(x)>0).OrderByDescending(weight))
            {
                var item=b; long value=weight(item);
                var row=Columns(48,-1,115,26);
                string tint=mode==1?Teal:Delta?Orange:Ink;
                var square=Box(Glyph(IconFor(item),17,mode==1?Teal:Ink),"#F0F3F1",9);
                square.Width=36; square.Height=36; square.HorizontalAlignment=HorizontalAlignment.Left;
                Put(row,square);
                var name=Stack();
                Add(name,T(item.Title,15,Ink,true));
                Add(name,Track(value/(double)max,mode==1?Teal:Delta?"#EE6941":"#558C82",4),8);
                Put(row,name,1);
                var bytes=T(Delta?Signed(mode==1?-value:value):Size(value),15,tint,true,true);
                bytes.HorizontalAlignment=HorizontalAlignment.Right;
                Put(row,bytes,2); Put(row,Glyph("\uE76C",11,Muted),3);
                var btn=Btn("",()=>InspectGroup(item));
                btn.Padding=Gap(4,11,4,11); btn.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                btn.Content=row; btn.ToolTip=item.Kind+L(" · 查看文件"," · View files");
                AutomationPropertiesFix(btn,item.Title+" "+bytes.Text);
                Add(list,btn); Add(list,Rule());
            }
            if(max==0) Add(list,Para(Delta?L("这个方向没有记录到变化。","No changes in this direction."):
                L("该范围内没有占用空间的文件。","No allocated files in this view."),14),28);
            main.Children.Add(Scroll(list));
        }
        static void AutomationPropertiesFix(Button b,string name)
        { System.Windows.Automation.AutomationProperties.SetName(b,name); }

        static string IconFor(Bucket b)
        {
            string s=b.Title+" "+b.Kind;
            if(s.Contains("Docker")||s.Contains("开发")||s.Contains("development")||s.Contains("Node"))return "\uE943";
            if(s.Contains("下载")||s.Contains("Download"))return "\uE896";
            if(s.Contains("浏览器")||s.Contains("Browser"))return "\uE774";
            if(s.Contains("更新")||s.Contains("Update"))return "\uE895";
            if(s.Contains("聊天")||s.Contains("Chat"))return "\uE8F2";
            if(s.Contains("剪映")||s.Contains("CapCut")||s.Contains("Video"))return "\uE8B2";
            if(s.Contains("Windows"))return "\uE770";
            return "\uE8B7";
        }

        void InspectGroup(Bucket bucket)
        {
            var wrap=new DockPanel();
            var back=Btn(L("返回小票","Back to receipt"),Right,"Transparent",Ink,"\uE72B");
            back.HorizontalAlignment=HorizontalAlignment.Left; back.Padding=Gap(0,4,10,4);
            DockAt(wrap,back,Dock.Top);
            var head=Stack();
            Add(head,T(bucket.Title,22,Ink,true),10,3);
            Add(head,T(bucket.Kind,13,Muted),0,10);
            var entries=bucket.Items.Where(x=>mode==1?x.Delta<0:x.Delta>0).ToArray();
            Add(head,Para(Delta?
               L("本组增长 ","Grew ")+Size(bucket.Growth)+L("，减少 ",", shrank ")+Size(bucket.Shrink)+
               L("，净变化 ",", net ")+Signed(bucket.Growth-bucket.Shrink):
               L("本组合计 ","Group total ")+Size(bucket.Growth)),0,8);
            Add(head,Para(String.Format(L("按路径推测来源。列出该方向最大的 {0} 项。","Inferred by path. Showing the top {0} in this view."),entries.Length),12),0,12);
            DockAt(wrap,head,Dock.Top);
            var files=Stack();
            foreach(var item in entries)
            {
                var file=item;
                var p=Stack();
                var top=Columns(-1,0);
                var name=T(file.Path.Substring(file.Path.LastIndexOf('\\')+1),14,Ink,true);
                name.ToolTip=file.Path; Put(top,name);
                Put(top,T(Delta?Signed(file.Delta):Size(file.After),14,Delta?(mode==1?Teal:Orange):Ink,true,true),1);
                Add(p,top);
                var info=Para(file.Path,12); info.MaxHeight=60; info.ToolTip=file.Path; Add(p,info,5,7);
                if(Delta)
                {
                    string label=file.Status=="new"?L("新出现","New"):file.Status=="gone"?L("已消失","Gone"):
                      Size(file.Before)+"  →  "+Size(file.After);
                    Add(p,T(label,12,Muted),0,6);
                }
                var actions=Stack(true);
                var copy=Btn(L("复制路径","Copy path"),()=>CopyPath(file.Path),"#F0F3F1",Ink,"\uE8C8");
                copy.Padding=Gap(8,3,8,3); actions.Children.Add(copy);
                if(file.Status!="gone" && !demo)
                {
                    var show=Btn(L("定位文件","Show file"),()=>Reveal(file.Path),"Transparent",Teal,"\uE838");
                    show.Padding=Gap(10,3,8,3); actions.Children.Add(show);
                }
                Add(p,actions);
                var card=Box(p,Paper,9,13); Add(files,card,0,9);
            }
            wrap.Children.Add(Scroll(files)); sidebar.Child=wrap;
        }
        void CopyPath(string value)
        {
            try { Clipboard.SetText(value); }
            catch(Exception error) { Warn(error); }
        }
        void Reveal(string path)
        {
            try
            {
                if (!path.StartsWith(root,StringComparison.OrdinalIgnoreCase) || path.IndexOf('"')>=0 || !File.Exists(path))
                    throw new IOException(L("文件已移动、不可访问或路径过长。可以复制路径自行查看。",
                        "File moved, inaccessible or path too long. Try Copy path."));
                Process.Start(new ProcessStartInfo {
                    FileName=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),
                    Arguments="/select,\""+path+"\"", UseShellExecute=false });
            } catch(Exception ex) { Warn(ex); }
        }
    }
}
