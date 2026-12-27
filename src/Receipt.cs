using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Microsoft.Win32;

namespace DiskBill
{
    internal partial class MainWindow
    {
        void Right()
        {
            bool sample=current==null || Result==null;
            var dock=new DockPanel();
            var end=Stack();
            if(sample)
            {
                var go=Btn(L("用演示数据试一试","Try the interactive demo"),()=>{returnRoot=root;Example();},Paper,Ink,"\uE768",true);
                go.Height=41; Add(end,go,8);
            }
            else
            {
                var export=Btn(L("保存无路径小票","Save path-free receipt"),SaveReceipt,Paper,Ink,"\uE792",true);
                export.Height=40; Add(end,export,9);
                var hint=T(L("图片含应用分类和大小，不含文件名与路径","Includes app labels and sizes. No filenames or paths."),12,Muted);
                hint.HorizontalAlignment=HorizontalAlignment.Center; Add(end,hint,7,0);
            }
            DockAt(dock,end,Dock.Bottom);
            var receipt=Slip(sample);
            receipt.VerticalAlignment=VerticalAlignment.Center;
            var area=Scroll(receipt); area.VerticalContentAlignment=VerticalAlignment.Center;
            dock.Children.Add(area); sidebar.Child=dock;
        }

        // Only fixed category names and aggregate amounts may cross this boundary.
        // Never render the window, user-controlled root, filenames or paths to an export.
        internal FrameworkElement Slip(bool sample=false)
        {
            var prev=sample?Demo.Make(false):Delta?baseline:null;
            var now=sample?Demo.Make(true):current;
            var r=sample?Analysis.Compare(prev,now,false,english):Result;
            bool delta=prev!=null;
            var basePanel=Stack(); basePanel.Width=316; basePanel.HorizontalAlignment=HorizontalAlignment.Center;
            var paper=Stack();
            var mast=T("D I S K B I L L",19,Ink,true,true);
            mast.HorizontalAlignment=HorizontalAlignment.Center; Add(paper,mast,0,4);
            string title=delta?L("空间变化小票","SPACE CHANGE"):mode==3?L("近七天改过的文件","RECENTLY MODIFIED"):L("当前占用小票","FILE USAGE");
            if(demo||sample) title+=L("   /   示例","   /   DEMO");
            var subtitle=T(title,12,Muted,true); subtitle.HorizontalAlignment=HorizontalAlignment.Center;
            Add(paper,subtitle,0,15); Add(paper,Rule(true));
            Add(paper,Pair(L("范围","SCOPE"),now.Root.Length==3?now.Root.Substring(0,2):L("文件夹","Folder")),12);
            if(delta) Add(paper,Pair(L("上次","FROM"),Time(prev.Utc)),6);
            Add(paper,Pair(L("本次","TO"),Time(now.Utc)),6,12);
            Add(paper,Rule(true));
            if(delta)
            {
                Add(paper,Pair(L("文件增长","FILE GROWTH"),Signed(r.Growth),Orange,true),13);
                int lines=0;
                foreach(var group in r.Groups.Where(x=>x.Growth>0).OrderByDescending(x=>x.Growth).Take(3))
                {
                    Add(paper,Pair("  "+group.Title,Signed(group.Growth),Muted),7); lines++;
                }
                if(lines==0) Add(paper,T(L("  无增长记录","  No growth"),13,Muted),6);
                Add(paper,Pair(L("文件减少","FILE SHRINKAGE"),Signed(-r.Shrink),Teal,true),14);
                foreach(var group in r.Groups.Where(x=>x.Shrink>0).OrderByDescending(x=>x.Shrink).Take(2))
                    Add(paper,Pair("  "+group.Title,Signed(-group.Shrink),Muted),7);
                if(Measured(prev,now))
                {
                    long gap=Net(prev,now,r)-(r.Growth-r.Shrink);
                    Add(paper,Pair(L("未归因差额","UNATTRIBUTED"),Signed(gap),Muted),13);
                }
            }
            else
            {
                Add(paper,T(mode==3?L("按当前大小排名","RANKED BY CURRENT SIZE"):L("占用最多的来源","LARGEST GROUPS"),12,Muted,true),14,3);
                foreach(var group in r.Groups.OrderByDescending(x=>x.Growth).Take(7))
                    Add(paper,Pair(group.Title,Size(group.Growth)),9);
                if (r.Groups.Count==0) Add(paper,T(L("没有记录","No entries"),13,Muted),12);
            }
            Add(paper,Rule(true),15,13);
            long net=Net(prev,now,r);
            Add(paper,Pair(delta?(Measured(prev,now)?L("磁盘净变化","NET DISK"):L("文件净变化","NET FILES")):L("文件合计","TOTAL"),
                delta?Signed(net):Size(r.Growth),Ink,true,19));
            var note=T(delta ? L("来源按路径推测 · 仅列最大项","Path estimates · top items only"):
                mode==3 ? L("当前大小不等于新增占用","Current size, not new growth"):
                L("仅统计可见文件","Visible files only"),11,Muted);
            note.HorizontalAlignment=HorizontalAlignment.Center; Add(paper,note,11,13);
            var bars=Stack(true); bars.HorizontalAlignment=HorizontalAlignment.Center;
            // Decorative barcode. Fixed across all reports, encodes no data.
            foreach(char x in "213113111241112141131312112131142111311412131121133121111421131")
                bars.Children.Add(new Rectangle { Width=x-'0', Height=25, Fill=B(Ink), Margin=Gap(0,0,2) });
            Add(paper,bars,1,0);
            var block=Box(paper,Paper); block.Padding=Gap(24,22,24,17);
            basePanel.Children.Add(block);
            var teeth=new Polygon{ Fill=B(Paper), Width=316,Height=8 };
            teeth.Points.Add(new Point(0,0));
            for (int i=0;i<26;i++)
            {
                teeth.Points.Add(new Point((i+.5)*316/26,7));
                teeth.Points.Add(new Point((i+1)*316.0/26,0));
            }
            basePanel.Children.Add(teeth);
            return basePanel;
        }
        Grid Pair(string left,string right,string c=Ink,bool bold=false,int size=13)
        {
            var grid=Columns(-1,0);
            var label=T(left,size,c,bold,english && (bold||left.ToUpperInvariant()==left));
            label.Margin=Gap(0,0,5);
            Put(grid,label); Put(grid,T(right,size,c,bold,true),1); return grid;
        }
        void SaveReceipt()
        {
            var dialog=new SaveFileDialog{ Filter="PNG (*.png)|*.png",FileName="DiskBill-"+current.Utc.ToLocalTime().ToString("yyyyMMdd-HHmmss")+".png" };
            if(dialog.ShowDialog(this)!=true)return;
            try { Export(dialog.FileName); }
            catch(Exception error){ Warn(error); }
        }

        internal void Export(string filename)
        {
            var ticket=Box(Slip(),CanvasColor,0,24);
            ticket.UseLayoutRounding=true;
            ticket.Measure(new Size(364,double.PositiveInfinity));
            var size=ticket.DesiredSize;
            ticket.Arrange(new Rect(size)); ticket.UpdateLayout();
            SavePng(ticket,filename,3);
        }

        internal static void SavePng(FrameworkElement item,string filename,int scale)
        {
            var bitmap=new RenderTargetBitmap((int)Math.Ceiling(item.ActualWidth*scale),
                (int)Math.Ceiling(item.ActualHeight*scale),96*scale,96*scale,PixelFormats.Pbgra32);
            bitmap.Render(item);
            var encoder=new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using(var stream=File.Create(filename)) encoder.Save(stream);
        }
    }
}
