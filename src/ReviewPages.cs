using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace ChengDun {
    public sealed partial class Shell {
        readonly DispatcherTimer startupTimer=new DispatcherTimer{Interval=TimeSpan.FromMinutes(1)};
        readonly StartupHistory startup=new StartupHistory();
        bool inspecting,loadingStartup;
        int toastPage=2;
        FileReview reviewed;

        void InitReviewPages() {
            startupTimer.Tick+=(s,e)=>ScanStartup();
            Get<DataGrid>("LaunchList").SelectionChanged+=(s,e)=>LaunchSelection();
            Get<TextBox>("LaunchFilter").TextChanged+=(s,e)=>FilterStartup();
            Get<CheckBox>("ChangesOnly").Checked+=(s,e)=>FilterStartup();
            Get<CheckBox>("ChangesOnly").Unchecked+=(s,e)=>FilterStartup();
            Click("LaunchInspect",()=>InspectSelected("LaunchList"));
            Click("CheckPeer",()=>InspectSelected("Peers"));
            Click("CheckNotice",()=>InspectSelected("Events"));
            Click("Again",()=>InspectFile(reviewed==null?null:reviewed.File));
            Click("ForgetReview",()=>ShowFile(null));
            ShowFile(null);LaunchSelection();
        }
        async void ScanStartup() {
            if(disposed || loadingStartup) return;
            loadingStartup=true;ActionState();
            Set("LaunchSummary","正在检查登录项、启动目录、自动服务与已启用的计划任务…");
            try {
                var snapshot=await Task.Run(()=>StartupReader.Scan());
                if(!disposed) ApplyStartup(snapshot,DateTime.Now);
            } catch(Exception) {
                Set("LaunchSummary","本轮读取失败，保留上次结果。稍后自动重试。");
            } finally {loadingStartup=false;ActionState();}
        }
        internal void ApplyStartup(StartupSnapshot snapshot,DateTime now) {
            int changes=startup.Apply(snapshot,now);
            CountStartup(changes);
            foreach(var row in startup.Changes.Take(changes).Reverse())
                Record("启动项",row.Change+"　"+row.Name,row.Detail,row.At);
            Set("LaunchSummary",startup.Summary);
            Set("LaunchWarning",startup.Warning);
            Get<TextBlock>("LaunchWarning").Visibility=startup.Warning==""?Visibility.Collapsed:Visibility.Visible;
            Set("LaunchBadge",startup.Changes.Count==0?"":startup.Changes.Count.ToString());
            FilterStartup(true);
            if(Page==9) RefreshPrograms();
            batch.Add(4,changes);
        }
        bool startupLost;
        void FilterStartup(bool refresh=false) {
            bool history=Get<CheckBox>("ChangesOnly").IsChecked==true;
            string q=Get<TextBox>("LaunchFilter").Text.Trim();
            var list=Get<DataGrid>("LaunchList");
            var before=list.SelectedItem as StartupItem;
            IEnumerable<StartupItem> rows=history?startup.Changes.AsEnumerable():startup.Current;
            var visible=rows.Where(x=>(x.Name+" "+x.Source+" "+x.Target+" "+x.Change)
                .IndexOf(q,StringComparison.OrdinalIgnoreCase)>=0).ToList();
            list.Columns[0].Visibility=list.Columns[1].Visibility=history?Visibility.Visible:Visibility.Collapsed;
            list.ItemsSource=visible;
            list.SelectedItem=visible.FirstOrDefault(x=>x==before || (!history && before!=null &&
                x.Source==before.Source && x.Name==before.Name && x.Digest==before.Digest &&
                string.Equals(x.ProgramPath,before.ProgramPath,StringComparison.OrdinalIgnoreCase)));
            startupLost=refresh && list.SelectedItem==null && (before!=null || startupLost);
            if(!startupLost && list.SelectedItem==null)list.SelectedItem=visible.FirstOrDefault();
            LaunchSelection();
        }
        void LaunchSelection() {
            var row=Get<DataGrid>("LaunchList").SelectedItem as StartupItem;
            Set("LaunchDetail",row!=null?row.Detail:startupLost?"原启动项已变更或移除，请重新选择。":Get<TextBox>("LaunchFilter").Text.Trim()!=""?"没有符合筛选条件的项目。":
                Get<CheckBox>("ChangesOnly").IsChecked==true?"本次会话尚未记录到启动项变化。":"暂时没有可展示的启动项目。");
            Enable("LaunchInspect",!inspecting && row!=null && row.Change!="移除" && Signature.ProgramFile(row.ProgramPath));
        }
        void InspectSelected(string grid) {
            var row=Get<DataGrid>(grid).SelectedItem;
            if(row is Peer) InspectFile(((Peer)row).Location);
            if(row is Notice) InspectFile(((Notice)row).ProgramPath);
            if(row is StartupItem) InspectFile(((StartupItem)row).ProgramPath);
        }
        void ChooseProgram() {
            var dialog=new OpenFileDialog {Title="选择本机程序文件",CheckFileExists=true,DereferenceLinks=false,
                Filter="程序与库文件|*.exe;*.dll;*.sys"};
            if(dialog.ShowDialog(Window)==true) InspectFile(dialog.FileName);
        }
        async void InspectFile(string path) {
            if(inspecting || string.IsNullOrEmpty(path)) return;
            var prior=reviewed;
            inspecting=true;
            Get<ListBox>("Nav").SelectedIndex=5;
            Get<ScrollViewer>("SignaturePage").ScrollToTop();
            ShowFile(new FileReview{File=path,Status="正在读取签名和文件摘要…",Note="正在核对当前磁盘文件，请稍候。"});
            try {
                var result=await Task.Run(()=>Signature.Inspect(path));
                result.ComparePrevious(prior);
                if(!disposed) {
                    ShowFile(result);
                    Record("签名",result.Status+"　·　"+System.IO.Path.GetFileName(result.File),
                        (result.Publisher??"发布者未确认")+"　"+result.Note);
                }
            } catch(Exception) {
                if(!disposed) ShowFile(new FileReview{File=path,Status="核验中断",Note="请重新选择程序。"});
            } finally {inspecting=false;if(!disposed) ReviewButtons();}
        }
        void ReviewButtons() {
            var peer=Get<DataGrid>("Peers").SelectedItem as Peer;
            var notice=Get<DataGrid>("Events").SelectedItem as Notice;
            Enable("CheckPeer",!inspecting && peer!=null && Signature.ProgramFile(peer.Location));
            Enable("CheckNotice",!inspecting && notice!=null && Signature.ProgramFile(notice.ProgramPath));
            Enable("Again",!inspecting && reviewed!=null);
            Enable("ForgetReview",!inspecting && reviewed!=null);
            LaunchSelection();ActionState();
            if(Page==9) ProgramSelection();
        }
        internal void ShowFile(FileReview result) {
            reviewed=result;RefreshReviewTrust();
            if(result!=null && !string.IsNullOrWhiteSpace(result.File))insights.Review(result.File,result.Hash,result.Verified);
            Set("ReviewState",result==null?"选择一个程序开始核验":result.Status);
            Get<TextBlock>("ReviewState").Foreground=result==null || result.Verified || result.Checked==default(DateTime)?
                Brushes.Teal:Brushes.SaddleBrown;
            Set("ReviewNote",result==null?"可在此选择 EXE、DLL 或 SYS，也可从实时联网、异常提醒和启动项监测中选择程序。":result.Note);
            Set("ReviewFile",result==null?"—":result.File);
            Set("ReviewTime",result==null || result.Checked==default(DateTime)?"—":result.Checked.ToString("yyyy-MM-dd HH:mm:ss"));
            Set("ReviewPublisher",result==null?"—":result.Publisher??"未确认");
            Get<TextBox>("ReviewHash").Text=result==null?"—":result.Hash??"—";
            ReviewButtons();
        }
    }
}
