using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Forms=System.Windows.Forms;

namespace DiskBill
{
    internal partial class MainWindow
    {
        void Dismiss()
        {
            while (shell.Children.Count>1) shell.Children.RemoveAt(1);
            if (shell.Children.Count>0) shell.Children[0].IsEnabled=true;
        }
        void Modal(FrameworkElement content, double width)
        {
            Dismiss();
            var mask=Box(null,"#570D2220");
            var inner=Box(content,Paper,15,25);
            inner.VerticalAlignment=VerticalAlignment.Center;
            inner.HorizontalAlignment=HorizontalAlignment.Center; inner.Width=width;
            inner.MaxHeight=Math.Max(450,ActualHeight-65);
            mask.Child=inner;
            if(shell.Children.Count>0) shell.Children[0].IsEnabled=false;
            mask.MouseDown+=(s,e)=> {if(!busy&&e.OriginalSource==mask) Dismiss();};
            KeyboardNavigation.SetTabNavigation(mask,KeyboardNavigationMode.Cycle);
            shell.Children.Add(mask); mask.Focusable=true; mask.Focus();
        }

        StackPanel Dialog(string title, double width=530)
        {
            var holder=new DockPanel();
            var top=Columns(-1,0); Put(top,T(title,21,Ink,true)); Put(top,IconButton("\uE711",L("关闭","Close"),Dismiss),1);
            top.Margin=Gap(0,0,0,14); DockAt(holder,top,Dock.Top);
            var rows=Stack(); holder.Children.Add(Scroll(rows));
            Modal(holder,width);
            return rows;
        }

        void Warn(Exception ex)
        {
            var p=Dialog(L("这次操作没能完成","Could not complete the action"));
            string msg=ex.Message;
            if (english && msg.Any(c=>c>=0x4e00 && c<=0x9fff))
                msg=ex is InvalidDataException ? "Snapshot damaged or incompatible. Try another snapshot." :
                   "Check the local path, access permissions and free space next to DiskBill.exe.\n"+ex.Message;
            Add(p,Para(msg,14,Ink));
            Add(p,Btn(L("知道了","OK"),Dismiss,Ink,Paper),20);
        }
        void Choose()
        {
            var items=Dialog(L("选择扫描范围","Select a drive or folder"),480);
            foreach(var d in DriveInfo.GetDrives())
            {
                try
                {
                    if((d.DriveType!=DriveType.Fixed && d.DriveType!=DriveType.Removable) || !d.IsReady) continue;
                    string path=d.Name;
                    var row=Columns(40,-1,0);
                    Put(row,Glyph("\uEDA2",18));
                    Put(row,T(path.Substring(0,2),16,Ink,true),1);
                    Put(row,T(Size(d.TotalFreeSpace)+L(" 可用 / "," free / ")+Size(d.TotalSize),13,Muted),2);
                    var pick=Btn("",()=>{ Dismiss(); DisplayRoot(path); },path==root?CanvasColor:Paper);
                    pick.Content=row; pick.Padding=new Thickness(10,14,12,14); pick.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                    AutomationPropertiesFix(pick,path); Add(items,pick,2);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            Add(items,Rule(),14,14);
            Add(items,Btn(L("选择本地文件夹…","Browse local folders…"),()=>{
                using(var picker=new Forms.FolderBrowserDialog())
                {
                    picker.ShowNewFolderButton=false;
                    picker.Description=L("选择要跟踪的本地文件夹","Select a local folder to track");
                    if(picker.ShowDialog()!=Forms.DialogResult.OK) return;
                    string path=picker.SelectedPath;
                    if(path.Length<3 || path[1]!=':' || path[2]!='\\')
                    { Warn(new IOException(L("请选择本地路径。","Select a local path."))); return; }
                    Dismiss(); DisplayRoot(path);
                }
            },Ink,Paper,"\uE8B7"));
            Add(items,Para(L("每个磁盘或文件夹有独立的历史记录。选择后再点扫描。","Each location has its own history. Start a scan after selecting it."),12),12);
        }
        void About()
        {
            var p=Dialog("DiskBill    /    0.1.0");
            Add(p,T(L("先记一笔，再看变化","One snapshot now, another later"),16,Ink,true));
            Add(p,Para(L("例如，安装游戏前扫描一次，装完再扫。点开排行榜里的来源，就能查看变化最大的文件。系统目录和聊天文件可能很重要，请先核实用途。","For example, scan before and after installing a game. Click a group to inspect its biggest changes. Verify what files are for before taking any action."),14),8,15);
            Add(p,T(L("本机运行，不上传","Local by design"),16,Ink,true));
            Add(p,Para(L("只读取文件系统元数据，不读取文件内容。不会帮你删除扫描到的文件，也不会开机自启。来源根据路径推测，不能证明是哪个进程写入。","Reads filesystem metadata only. No uploads, startup tasks or automatic file cleanup. App labels are path-based guesses, not process traces."),14),8,15);
            Add(p,T(L("快照包含私人路径","Snapshots contain private paths"),16,Ink,true));
            Add(p,Para(L("快照压缩保存在程序旁的 DiskBill.data 文件夹，没有加密。分享时只发程序或导出的小票。小票仍会显示软件分类、时间和容量。","Snapshots are compressed, not encrypted, in DiskBill.data next to the app. Share only the executable or exported receipts. Receipts still reveal app labels, times and sizes."),14),8,15);
            Add(p,T("MIT License   ·   DiskBill contributors",12,Muted));
        }
        void Coverage()
        {
            var p=Dialog(L("这张小票怎么算的","How this bill adds up"),580);
            Add(p,Para(root,14,Ink),0,12);
            Add(p,Pair(L("已记录文件数","Recorded files"),Num(current.Files.Count)),0,9);
            Add(p,Pair(L("合并的硬链接","Extra hard links"),Num(current.Links)),0,9);
            Add(p,Pair(L("跳过的重解析点","Reparse points skipped"),Num(current.Reparse)),0,9);
            if(Delta)
            {
                Add(p,Pair(L("移动或改名","Moved or renamed"),Num(changes.Moved)),0,9);
                Add(p,Pair(L("因两次覆盖不同排除","Excluded due to coverage"),Num(changes.Ignored)),0,9);
                Add(p,Pair(L("可见文件净变化","Net visible change"),Signed(changes.Growth-changes.Shrink)),0,9);
                if(Measured(baseline,current))
                    Add(p,Pair(L("磁盘实测与文件统计之差","Unattributed difference"),
                        Signed(Net(baseline,current,changes)-changes.Growth+changes.Shrink)),0,9);
            }
            if(current.Approximate || (Delta && baseline.Approximate)) Add(p,Para(L("部分文件缺少稳定标识，按路径匹配。移动和硬链接可能产生误差。",
                "Some entries lack stable file IDs. Path matching may miscount moves and hard links."),13,Orange),5,5);
            Add(p,Para(L("整盘变化按两次已用容量之差计算。文件排行按磁盘分配大小计算。系统保留、无法读取的目录和扫描中的写入都可能形成差额。文件夹模式仅合计可见文件。","Whole-drive changes compare total minus free space. File rankings use allocated size. Reserved space, inaccessible folders and writes during a scan can leave a difference. Folder views count only visible files.")),6,13);
            Add(p,Para(L("本次跳过的路径（含目录联接和无权限目录，最多展示 30 条）","Skipped paths, including junctions and denied folders (first 30)"),13,Ink),4,8);
            foreach(var path in current.Skipped.Take(30)) Add(p,Para(path,12),1,3);
        }
        void HistoryDialog()
        {
            if(demo||busy)return;
            var p=Dialog(L("历史快照","Snapshot history"),620);
            Add(p,Para(root,14,Ink),0,6);
            Add(p,Para(L("选择一份旧快照和最新记录比较。每个位置保留最近 8 份，标星后额外保留。","Compare an earlier scan with the latest. Each location keeps eight recent snapshots plus starred ones.")),0,17);
            if(stamps.Count==0) Add(p,T(L("还没有快照。","No snapshots yet."),14,Muted));
            foreach(var stamp in stamps)
            {
                var s=stamp;
                var row=Columns(-1,0,0,0);
                var meta=Stack();
                Add(meta,T(s.Utc.ToLocalTime().ToString("yyyy-MM-dd  HH:mm:ss"),15,Ink,true,true));
                Add(meta,T(Num(s.Count)+L(" 个文件"," files")+(s.Free<0?"":"    "+Size(s.Free)+L(" 可用"," free")),12,Muted),4);
                Put(row,meta);
                if(s==stamps[0]) Put(row,T(L("最新  ","Latest  "),13,Teal,true),1);
                else if(current!=null && s.Volume==current.Volume)
                {
                    bool active=original!=null && s.Key==original.Key;
                    Put(row,Btn(active?L("已选中","Selected"):L("与最新比较","Compare"),async ()=>{
                        Dismiss();
                        await Work(L("正在比较","Comparing"),(a,b,c)=>Analyze(current,s,null),false);
                    }, active?CanvasColor:Ink,active?Teal:Paper),1);
                }
                else Put(row,T(L("卷不匹配","Other volume"),12,Muted),1);
                Put(row,IconButton(s.Pinned?"\uE735":"\uE734",s.Pinned?L("取消标星","Unstar"):L("标星保留","Keep this snapshot"),async ()=>{
                    Dismiss();
                    await Work(L("更新中","Updating"),(a,b,c)=>Task.Run(()=>history.Pin(s,!s.Pinned)),false);
                    if(shell.Children.Count==1)HistoryDialog();
                }),2);
                Put(row,IconButton("\uE74D",L("移除快照","Remove snapshot"),()=>{
                    string message=L("仅移除这份快照，不影响磁盘上的原文件。确定移除？","Remove this snapshot? Files on disk are unaffected.");
                    if(MessageBox.Show(this,message+"\n"+s.Utc.ToLocalTime(),"DiskBill",MessageBoxButton.YesNo,
                        MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
                    Dismiss(); RemoveStamp(s);
                }),3);
                Add(p,Rule()); Add(p,row,12,12);
            }
        }
        async void RemoveStamp(Stamp stamp)
        {
            await Work(L("移除快照","Removing snapshot"),(a,b,c)=>Task.Run(()=>history.Delete(stamp)),false);
            if(shell.Children.Count==1) DisplayRoot(root);
        }
    }
}
