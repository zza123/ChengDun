using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ChengDun {
    public sealed partial class Shell {
        const string Office=@"C:\Examples\Office\sync.exe",Personal=@"C:\Examples\Personal\sync.exe";
        static Peer SamplePeer(string path,string ip,int pid=201) {
            return new Peer{Program=path==""?"未知进程":Path.GetFileName(path),Location=path,Pid=pid,Instance=pid+"|"+path,
                Transport="TCP",Scope="公网",Address=ip,Site="—",Traffic="—",Port=443,Established=true,
                Start=path==""?default(DateTime):DateTime.UtcNow.AddMinutes(-2)};
        }
        void Visit(int index) {Get<ListBox>("Nav").SelectedIndex=index;}
        void InvokeTestButton(string name) {
            Get<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        void Example(string id,int w=914,int h=561) {
            Set("Status","0.5.2 回放　·　虚构数据　·　"+w+" × "+h+" 逻辑像素");
            Set("Account","模拟会话");
            Picture((FrameworkElement)Window.Content,id,w,h);
        }
        static void Picture(FrameworkElement root,string id,int w,int h) {
            root.Measure(new Size(w,h));root.Arrange(new Rect(0,0,w,h));root.UpdateLayout();
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(()=>{}));
            root.UpdateLayout();
            var bmp=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
            bmp.Render(root);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bmp));
            using(var stream=File.Create("build/fix-"+id+".png"))encoder.Save(stream);
        }
        internal static void CheckRevision(Action<bool,string> ok) {
            using(var s=new Shell()) s.JumpChecks(ok);
            using(var s=new Shell()) s.CompactChecks(ok);
            using(var s=new Shell()) s.HistoryChecks(ok);
            using(var s=new Shell()) s.CapacityChecks(ok);
        }
        void JumpChecks(Action<bool,string> ok) {
            Visit(1);
            var grid=Get<DataGrid>("Peers");
            var jump=Get<Button>("SeeBaseline");
            var a=SamplePeer(Office,"8.8.8.8");
            var b=SamplePeer(Personal,"1.1.1.1",202);
            var unknown=SamplePeer("","9.9.9.9",203);
            var extra=SamplePeer(Office+".copy.exe","1.0.0.1",204);
            Display(new List<Peer>{a,b,unknown,extra},new Notice[0]);
            ok(!jump.IsEnabled,"no default baseline action without selection");
            grid.SelectedItem=unknown;
            Example("missing");
            ok(!jump.IsEnabled && jump.ToolTip!=null,"unknown location disables jump with reason");
            InvokeTestButton("SeeBaseline");
            ok(Page==1,"jump handler also rejects unknown peer");
            grid.SelectedItem=a;
            ok(jump.IsEnabled,"known peer can jump");
            InvokeTestButton("SeeBaseline");
            ok(Page==6 && SelectedPeer.Path==Office && Get<DataGrid>("BaselineGrid").Items.Count==1,
                "baseline jump matches full path only, ignoring same name and suffix");
            Visit(1);grid.SelectedItem=b;
            Display(new List<Peer>{a,extra},new Notice[0]);
            ok(grid.SelectedItem==null && !jump.IsEnabled,"disappeared peer disables jump");
            InvokeTestButton("SeeBaseline");
            ok(Page==1,"lost selection cannot trigger fallback");
            baseline.RemoveProgram(Office);
            grid.SelectedItem=a;
            InvokeTestButton("SeeBaseline");
            ok(Page==6 && SelectedPeer==null && !Get<Button>("RestrictPeer").IsEnabled,"missing exact path never falls back to another program");
            Get<TextBox>("BaselineSearch").Clear();
            var p=SamplePeer(Office,"9.9.9.9");
            var q=SamplePeer(Office,"4.2.2.2");
            TrackPeers(new List<Peer>{a});baseline.SetBaseline(Office);
            TrackPeers(new List<Peer>{p,q});
            Get<TextBox>("BaselineSearch").Text=p.Address;
            Example("filtered");
            var row=SelectedPeer;
            ok(row.Address==p.Address && Get<Button>("AcceptOne").IsEnabled,"single selected peer action available");
            var preview=new BaselinePreview(row,baseline.Rows,new[]{row});
            ok(preview.Summary.Contains("新增 2") && preview.Summary.Contains("1 个被筛选隐藏") && preview.Details.Count(x=>x.Contains("隐藏"))==2,
                "group preview includes hidden additions and current entries");
            var popup=preview.Build("更新整组基线");
            Picture((FrameworkElement)popup.Content,"preview",600,450);
            popup.Close();
            TrackPeers(new List<Peer>{p,q});
            ok(preview.Current(baseline.Rows),"polling existing peers preserves confirmation");
            TrackPeers(new List<Peer>{SamplePeer(Office,"8.8.4.4")});
            ok(!preview.Current(baseline.Rows),"new peer invalidates pending group confirmation");
            ok(baseline.AcceptEndpoint(row) && row.State=="基线内","selected endpoint accepted");
            ok(baseline.Rows.Count(x=>x.Path==Office && x.State=="新对端")==2,"other hidden changes kept pending");
            ok(baseline.Observe(new[]{p,q},DateTime.Now).Length==0 && row.State=="基线内","single acceptance persists through next round");
            ok(baseline.ClearBaseline(Office) && baseline.AcceptEndpoint(row) && baseline.Rows.Count(x=>x.Path==Office && x.State=="新对端")==3,
                "single endpoint can establish a baseline without accepting other rows");
            ok(baseline.RemoveProgram(Office)==4 && !baseline.AcceptEndpoint(row),"cleared row cannot be accepted");
        }
        void CompactChecks(Action<bool,string> ok) {
            Visit(1);
            string path=@"C:\Examples\企业文件同步服务\版本存档\办公室资料管理\报表整理工具\运行组件\网络同步模块\图形界面与后台任务\自动化服务\桌面客户端\Enterprise.Sync.Desktop.Worker.exe";
            var p=SamplePeer(path,"2606:4700:4700:1111:2222:3333:4444:5555");
            p.Site="cache.eu-west.dispatch.assets.software-update.example.org";
            Display(new List<Peer>{p},new Notice[0]);Get<DataGrid>("Peers").SelectedItem=p;
            Example("long");
            var tip=Get<TextBox>("NetTip");
            tip.SelectAll();
            ok(tip.IsReadOnly && tip.SelectedText.Contains(path) && tip.SelectedText.Contains(p.Target) &&
                tip.VerticalScrollBarVisibility==ScrollBarVisibility.Auto,"long network details scroll and select complete text");
            Display(new List<Peer>{p},new Notice[0]);
            ok(tip.SelectedText.Contains(path),"network refresh preserves detail selection");
            Visit(0);Set("DnsBrief","多网卡 · 请核对");
            ApplyChecks(new[]{new Check("实时防病毒","待核实","Defender 未处于主动实时防护状态","请在 Windows 安全中心核对当前防病毒提供程序和实时保护状态。"),
                PlatformHealth.ParseBitLocker("C:",1),PlatformHealth.ParseSecureBoot(1),PlatformHealth.ParseTpm(true,true),PlatformHealth.ParseUac(1)});
            Example("health");CheckHeight("Checks",ok);
            Example("health-wide",1120,720);
            ok(Get<TextBlock>("HealthLabel").Visibility==Visibility.Visible,"resize restores full health layout");
            Visit(4);
            var snapshot=new StartupSnapshot();
            snapshot.Read("用户 Run",()=>new[]{StartupReader.Item("模拟同步助手","demo","\""+path+"\"")});
            snapshot.Failed.AddRange(new[]{"系统 Run · 64","系统 Run · 32","系统 RunOnce · 64","系统 RunOnce · 32","自动服务","已启用计划任务"});
            ApplyStartup(snapshot,DateTime.Now);
            Example("startup");CheckHeight("LaunchList",ok);
            Example("startup-wide",1120,720);
            ok(Get<TextBlock>("LaunchHelp").Visibility==Visibility.Visible,"resize restores full startup help");
        }
        void CheckHeight(string key,Action<bool,string> ok) {
            var grid=Get<DataGrid>(key);
            ok(grid.ActualHeight>=grid.ColumnHeaderHeight+grid.RowHeight*2,"compact "+key+" fits two rows, height "+Math.Round(grid.ActualHeight));
        }
        void HistoryChecks(Action<bool,string> ok) {
            var notices=new[]{Office,Personal}.Select((path,i)=>new Notice{When=DateTime.UtcNow.AddSeconds(-10*i),Level="关注",
                Started=DateTime.UtcNow.AddMinutes(-i-1),Title="短时向新地址大量发送",Program="sync.exe  ·  PID "+(210+i),
                ProgramPath=path,Evidence="首次观察到此程序与该地址通信后 60 秒内，向 1.1.1.1:443 发送约 6.0 MiB。",
                Advice="检查是否正在上传文件、开会或同步云盘。"}).ToArray();
            Display(new List<Peer>(),notices);
            Record("DNS","网卡 DNS 地址发生变化",Timeline.DnsChangeDetail("模拟网卡",new[]{"192.0.2.10"},new[]{"192.0.2.11"}));
            Visit(8);var kind=Get<ComboBox>("TimelineKind");kind.SelectedItem="DNS";
            Example("dns");kind.SelectedItem="提醒";
            Get<TextBox>("TimelineSearch").Text=Personal;
            Example("timeline");
            ok(SelectedEntry.Original==notices[1] && Get<Button>("OpenNotice").Visibility==Visibility.Visible,
                "timeline search identifies exact original alert");
            InvokeTestButton("OpenNotice");
            ok(Page==2 && Get<DataGrid>("Events").SelectedItem==notices[1],"original alert jump selects matching row");
            Visit(8);Get<CheckBox>("PendingOnly").IsChecked=true;
            InvokeTestButton("ReviewEvent");
            ok(SelectedEntry==null && !Get<Button>("ReviewEvent").IsEnabled,"pending filter drops reviewed event");
            Get<CheckBox>("PendingOnly").IsChecked=false;
            ok(SelectedEntry.Reviewed,"reviewed item returns when filter removed");
            Visit(7);
            RuleReadFailed(new InvalidOperationException());
            Get<TextBox>("RuleSearch").Text="sync";
            Example("firewall-error");
            var rule=ProtectionTests.Rule(Guid.Parse("817b955131da455098a5df08c8f91c98"),Office);rule.Owned=true;
            ApplyRules(new List<FirewallRow>{rule});
            Get<TextBox>("RuleSearch").Text="限制出站";
            Example("firewall-search");
            ok(SelectedRule==rule,"visible rule label query finds intended result");
        }
        void CapacityChecks(Action<bool,string> ok) {
            var list=Enumerable.Range(0,4095).Select(i=>SamplePeer(Office,"11.0."+(i/256)+"."+(i%256))).ToList();
            list.Add(SamplePeer(Personal,"1.1.1.1",207));
            ApplyChecks(new[]{PlatformHealth.ParseUac(1),PlatformHealth.ParseTpm(true,true)});
            Set("DnsBrief","未使用");Display(list,new Notice[0]);
            ok(baseline.Full && !baseline.Limited && Get<Button>("CapacityWarning").Visibility==Visibility.Visible &&
                Get<TextBlock>("BaseBadge").Text=="已满","warn on last slot before first skipped endpoint");
            Example("capacity");CheckHeight("Checks",ok);
            var next=SamplePeer(Office,"9.9.9.9");
            TrackPeers(new List<Peer>{next});
            ok(timeline.Filter("监测","容量").Length==1,"full capacity logs once");
            InvokeTestButton("CapacityWarning");
            ok(Page==6 && Get<Button>("RemoveProgram").IsEnabled,"capacity banner leads to cleanup");
            baseline.SetBaseline(Office);
            int removed=baseline.RemoveProgram(Personal.ToUpperInvariant());
            UpdateBaseBadge();FilterBaseline();
            ok(removed==1 && !baseline.Limited && !baseline.Full && Get<Button>("CapacityWarning").Visibility==Visibility.Collapsed,
                "targeted cleanup frees a slot and dismisses banner");
            TrackPeers(new List<Peer>{next});
            ok(baseline.Full && baseline.Rows.Single(x=>x.Address==next.Address).State=="新对端",
                "unrelated program baseline preserved when sampling resumes");
        }
    }
}
