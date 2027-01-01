using System;
using System.Diagnostics;
using System.Linq;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Text;
using Microsoft.Win32;

[assembly:AssemblyTitle("澄盾 · 个人安全中心")]
[assembly:AssemblyVersion("0.8.0.0")]
[assembly:AssemblyFileVersion("0.8.0.0")]
namespace ChengDun {
    public static class Entry {
        [STAThread] public static int Main(string[] args) {
            try {
                if(args.Length>0 && args[0]=="--capture")return CaptureBridge.Helper(args);
                if(args.Length!=0) return args[0]=="--restrict-app" || args[0]=="--undo-restriction"?
                    Firewall.Command(args):DnsCommand(args);
                var app=new Application();
                using(var shell=new Shell()) {shell.Begin(); app.Run(shell.Window);}
                return 0;
            }catch(Exception ex){MessageBox.Show(ex.GetBaseException().Message,"澄盾 · 无法继续");return 1;}
        }
        static int DnsCommand(string[] args) {
            Guid id;
            if(args.Length!=2 || !TcpSnapshot.Admin || !Guid.TryParseExact(args[1],"D",out id) ||
              (args[0]!="--restore" && args[0]!="--quad9")) return 1;
            bool restore=args[0]=="--restore";
            using(var m=new Mutex(false,@"Global\ChengDun.DNS."+id.ToString("N"))) {
                try {if(!m.WaitOne(0)) throw new InvalidOperationException("该网卡正由另一窗口处理。");}catch(AbandonedMutexException){}
                var n=Quad9.Devices().SingleOrDefault(a=>a.Id==id);
                if(n==null || n.Backup!=restore) throw new InvalidOperationException("网卡或备份状态已变化，请刷新后重试。");
                if(n.Plan==null) throw new InvalidOperationException(n.Problem??"无法核对 DNS 设置。");
                if(n.Plan.Conflict!=null) throw new InvalidOperationException(n.Plan.Conflict);
                if(n.Plan.AlreadySet) throw new InvalidOperationException("当前配置已与目标一致，无需写入。");
                string text=restore?(n.Plan.CleanupOnly?"原始配置已经生效。仅清理这张网卡的备份，不写入 DNS。":"将按备份还原此网卡，核验成功后清理备份。"):
                    "系统 DNS 查询将交给 Quad9。内网服务或 VPN 可能无法解析，若发生异常请回到此页还原。";
                text+="\n\n网卡　"+n.Name+"\n当前　"+string.Join("、",n.Dns);
                text+="\n\n"+n.Plan.Details;
                if(n.NetworkNote!="") text+="\n\n"+n.NetworkNote;
                if(MessageBox.Show(text+"\n\n确认继续吗？","澄盾 · "+(restore?"还原 DNS":"启用 Quad9"),
                    MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes) return 2;
                var fresh=Quad9.Devices().SingleOrDefault(a=>a.Id==id);
                if(fresh==null || !n.Plan.Matches(fresh.Plan))
                    throw new InvalidOperationException("确认期间网络配置已变化，请刷新后重新核对。");
                Quad9.Change(new WindowsDnsStore(),fresh,restore,n.Plan);
                return 0;
            }
        }
    }
    public sealed partial class Shell : IDisposable {
        public readonly Window Window;
        readonly DispatcherTimer timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(2)};
        readonly Capture capture=new Capture();
        readonly Detector detector=new Detector();
        readonly Coverage coverage=new Coverage();
        long resumeTicks;
        bool listening;
        System.Windows.Forms.NotifyIcon tray;
        System.Drawing.Icon trayIcon;
        readonly CaptureBridge bridge=new CaptureBridge();
        DateTime lastDeviceRead;
        readonly Queue<int> history=new Queue<int>();
        readonly string[] headings={"安全概览","实时联网","异常提醒","Quad9 拦截","启动项监测","签名核验","联网基线","防火墙","安全时间线","程序核对","监测设置","隐私与 AI"};
        readonly string[] subtitles={"查看系统防护状态与当前会话的联网活动。","按程序、路径、PID、IP 或域名筛选。基础模式无法判断谁发起连接。","保留本次会话最近 200 条提醒。异常行为需要结合使用场景核实。","按网卡设置安全 DNS，检查实际解析路径。","每分钟只读复查，首次成功读取作为本次会话的基准。","按需核验本机文件，不启动程序，不上传文件或摘要。","按完整程序路径对比公网地址、端口和协议。","查看 Windows 规则，手动限制单个程序的出站连接。","核对最近 500 条事件。在监测设置中选择是否保留历史。","按路径归并本次提醒和联网基线，优先级仅用于安排核对顺序。","关闭主窗口即停止监测。AI 与 MCP 授权在隐私页管理。","选择本机目录生成隐私地图。远程分析与智能体共享分别授权。"};
        readonly string[] actions={"重新体检","冻结画面","导出提醒","刷新网卡","立即复查","选择程序","重置基线","刷新规则","清空时间线","刷新列表","打开安全中心","查看今日报告"};
        FrameworkElement[] views;
        bool busy,scanning,disposed,changing,checking;
        List<Peer> latest=new List<Peer>();
        List<Peer> frozenPeers;
        Notice[] alerts=new Notice[0];
        string readError="";
        string gapSummary="";
        int Page {get {return Get<ListBox>("Nav").SelectedIndex;}}
        Adapter Selected {get{return Get<ComboBox>("Device").SelectedItem as Adapter;}}
        T Get<T>(string name) where T:class {return (T)Window.FindName(name);}
        void Set(string name,string text){Get<TextBlock>(name).Text=text;}
        void Click(string name,Action run){Get<Button>(name).Click+=(s,e)=>run();}
        void Enable(string name,bool enabled){Get<Button>(name).IsEnabled=enabled;}
        public Shell() {
            detector.DnsHint=capture.Hint;
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Shell.xaml"))
                Window=(Window)XamlReader.Load(stream);
            views=new[]{"Home","Net","Alerts","Dns","Startup","SignaturePage","BaselinePage","FirewallPage","TimelinePage","ProgramPage","Settings","PrivacyView"}.Select(Get<FrameworkElement>).ToArray();
            InitProtection();
            InitAccess();BindDateEdits();InitUpdateReview();InitReviewTrust();InitReviewPages();InitHistory();InitProgramPage();InitIntelligence();
            var nav=Get<ListBox>("Nav");
            nav.SelectionChanged+=(s,e)=>Navigate();
            foreach(var pair in new[]{Tuple.Create("GoNet",1),Tuple.Create("GoAlerts",2),Tuple.Create("GoDns",3)})
                Get<Border>(pair.Item1).MouseLeftButtonUp+=(s,e)=>nav.SelectedIndex=pair.Item2;
            Get<TextBox>("Search").TextChanged+=(s,e)=>Filter();
            Get<CheckBox>("PublicOnly").Click+=(s,e)=>Filter();
            Get<DataGrid>("Peers").SelectionChanged+=(s,e)=>{if(!updatingPeers) PeerSelection();};
            PeerSelection();
            ((FrameworkElement)Window.Content).SizeChanged+=(s,e)=>FitPages(e.NewSize.Height);
            Get<DataGrid>("Checks").SelectionChanged+=(s,e)=>{
                var c=Get<DataGrid>("Checks").SelectedItem as Check;
                if(c!=null) Set("CheckTip",c.Text+"。"+c.Action);
            };
            Get<DataGrid>("Events").SelectionChanged+=(s,e)=>Detail();
            Get<ComboBox>("Device").SelectionChanged+=(s,e)=>ShowAdapter();
            Click("TopAction",Top);Click("Apply",()=>Modify(false));Click("Undo",()=>Modify(true));Click("Verify",Verify);
            Click("FilterProbe",TestFilter);
            Click("Start",StartCapture);Click("Choose",PickFolder);Click("Forget",()=>SetFolder(""));
            Set("Account",TcpSnapshot.Admin?"管理员会话":"普通用户会话");
            CaptureState();
            SetFolder("");Detail();ShowAdapter();
            Window.Closing+=(s,e)=>{
                if(changing || editingRules){e.Cancel=true;MessageBox.Show("网络配置操作尚未结束，请先完成确认。");return;}
                if(retain && dayLock!=null)try{PersistDays();}catch{
                    if(!Confirm("日报保存失败","本次采样可能丢失。仍要退出吗？")){e.Cancel=true;return;}
                }
                if(!SaveHistory(true) && !Confirm("保存失败","最新记录未能保存，仍要退出吗？"))e.Cancel=true;
            };
            timer.Tick+=(s,e)=>Update();
        }
        public void Begin(){
            Window.ContentRendered+=Ready;
            // Keep controls reachable on work areas smaller than the compact layout.
            Window.MinWidth=Math.Min(Window.MinWidth,SystemParameters.WorkArea.Width-14);
            Window.MinHeight=Math.Min(Window.MinHeight,SystemParameters.WorkArea.Height-14);
            Window.Width=Math.Min(Window.Width,SystemParameters.WorkArea.Width-14);
            Window.Height=Math.Min(Window.Height,SystemParameters.WorkArea.Height-14);
            Window.SizeChanged+=(s,e)=>{
                var root=(FrameworkElement)Window.Content;
                double scale=CompactScale(e.NewSize.Width,e.NewSize.Height);
                root.LayoutTransform=scale<1?new ScaleTransform(scale,scale):Transform.Identity;
            };
        }
        internal static double CompactScale(double w,double h){return Math.Max(0.1,Math.Min(1,Math.Min(w/930,h/600)));}
        void Ready(object sender,EventArgs args) {
            Window.ContentRendered-=Ready;
            started=true;StartIntelligence();ObserveSession();InitRecoveryLog();
            LoadHistory(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
            saveTimer.Start();
            Record("监测","开始本次会话","当前以只读方式采样。启动配置的比较基准仅在本次会话生效。");
            try {
                trayIcon=System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location);
                tray=new System.Windows.Forms.NotifyIcon {Icon=trayIcon,Text="澄盾 · 个人安全中心",Visible=true};
                tray.DoubleClick+=(s,e)=>{Window.WindowState=WindowState.Normal; Window.Activate();};
                tray.BalloonTipClicked+=(s,e)=>{
                    if(toastPage==4) {
                        Get<TextBox>("LaunchFilter").Clear();
                        Get<CheckBox>("ChangesOnly").IsChecked=true;
                    }
                    if(toastPage==6) {
                        Get<TextBox>("BaselineSearch").Clear();
                        Get<CheckBox>("Outliers").IsChecked=true;
                        FilterBaseline();
                    }
                    Get<ListBox>("Nav").SelectedIndex=toastPage;
                    if(toastPage==2)FocusAlert(toastTarget);
                    if(toastPage==11){
                        Get<TabControl>("PrivacyTabs").SelectedIndex=mapNotification?0:1;
                        if(!mapNotification)Get<ComboBox>("DayPick").SelectedIndex=0;
                    }
                    Window.WindowState=WindowState.Normal;Window.Activate();
                };
            } catch { /* In-window alerts still work without a notification area. */ }
            try {SystemEvents.PowerModeChanged+=PowerChanged;listening=true;}
            catch {coverage.Report(DateTime.UtcNow,"无法订阅休眠恢复通知，仅检查采样间隔");}
            capture.StartDns();Devices();Scan();Update();timer.Start();
            ScanStartup();startupTimer.Start();
        }
        void PowerChanged(object sender,PowerModeChangedEventArgs args) {
            if(args.Mode==PowerModes.Resume) Interlocked.Exchange(ref resumeTicks,DateTime.UtcNow.Ticks);
        }
        internal void ShowCoverage(string details,bool gaps) {
            if(gaps && details!=gapSummary)CountGap(details==coverage.Details?coverage.Latest:null);
            if(gaps && details!=gapSummary) Record("监测","监测存在缺口",details.Split('\n')[0]);
            gapSummary=gaps?details:"";
            Set("CoverageDetail",details);
            Set("CoverageTitle",gaps?"监测有缺口　·　最近 3 次记录":"监测连续性");
            Get<TextBlock>("CoverageTitle").Foreground=gaps?Brushes.SaddleBrown:Brushes.Teal;
        }
        void Navigate() {
            int index=Page;if(index<0) return;
            for(int i=0;i<views.Length;i++) views[i].Visibility=i==index?Visibility.Visible:Visibility.Collapsed;
            Set("Heading",headings[index]);Set("Subheading",subtitles[index]);ActionState();
            if(index==10) RefreshRecoveryDay();
            if(index==11) RefreshIntelligence();
            if(index==1) Filter();
            if(index==3 && !changing && !checking) Devices();
            if(index==6) FilterBaseline();
            if(index==7 && started && !editingRules) ReadRules();
            if(index==8) FilterTimeline();
            if(index==9) {RefreshPrograms();if(started && !haveRules)ReadRules();}
        }
        void ActionState() {
            int n=Page; if(n<0) return;
            Get<Button>("TopAction").Content=n==1 && frozenPeers!=null?"继续刷新":
                n==8 && timeline.Count>0?"清空全部 "+timeline.Count+" 条":actions[n];
            Enable("TopAction",!(n==0 && scanning || n==3 && (changing || checking) || n==2 && alerts.Length==0 ||
                n==4 && loadingStartup || n==5 && inspecting || n==7 && (loadingRules || editingRules) ||
                n==8 && (timeline.Count==0 || Get<DataGrid>("TimelineGrid").Items.Count==0)));
        }
        void Top() {
            switch(Page){
                case 0:if(!changing && !checking) Devices();Scan();break;
                case 1:
                    frozenPeers=frozenPeers==null?new List<Peer>(latest):null;
                    ActionState();Filter();break;
                case 2:Export();break;
                case 3:Devices();break;
                case 4:ScanStartup();break;
                case 5:ChooseProgram();break;
                case 6:ResetBaseline();break;
                case 7:ReadRules();break;
                case 8:ClearTimeline();break;
                case 9:RefreshPrograms();if(started)ReadRules();break;
                case 11:Get<TabControl>("PrivacyTabs").SelectedIndex=1;RefreshIntelligence();Get<ComboBox>("DayPick").SelectedIndex=0;break;
                case 10:
                    try { Process.Start(new ProcessStartInfo("windowsdefender:"){UseShellExecute=true}); }
                    catch {MessageBox.Show("无法打开 Windows 安全中心，请从开始菜单打开。");}
                    break;
            }
        }
        async void Scan() {
            if(scanning) return;
            scanning=true;ActionState();Set("LastScan","检查中…");
            try {
                var checks=await Task.Run(()=>Health.Scan());
                if(!disposed) ApplyChecks(checks);
            } catch(Exception e){Set("HealthTitle","体检未完成");Set("LastScan",e.GetType().Name);}
            finally{scanning=false;ActionState();}
        }
        public void ApplyChecks(Check[] checks) {
            var grid=Get<DataGrid>("Checks");grid.ItemsSource=checks;
            var focus=checks.FirstOrDefault(x=>x.Level=="关注")??checks.FirstOrDefault(x=>x.Level!="正常")??checks.FirstOrDefault();
            grid.SelectedItem=focus;
            if(focus!=null) grid.ScrollIntoView(focus);
            int issues=checks.Count(x=>x.Level=="关注"),unknown=checks.Count(x=>x.Level=="未知"||x.Level=="待核实");
            Set("HealthTitle",issues>0?issues+" 项建议检查":unknown>0?"有 "+unknown+" 项状态待核实":"已检查的项目未见异常");
            Set("HealthDetail",string.Format("已检查 {0} 项     正常 {1} 项     待核实或未知 {2} 项",checks.Length,checks.Length-issues-unknown,unknown));
            Set("LastScan","上次体检  "+DateTime.Now.ToString("HH:mm:ss"));
            insights.Health=checks.Length+" 项体检，关注 "+issues+"，未知或待核实 "+unknown;insights.LastScan=DateTime.Now.ToString("s");
            Record("体检","完成 "+checks.Length+" 项体检",issues+" 项关注，"+unknown+" 项待核实或未知。"+
                string.Join("、",checks.Where(x=>x.Level!="正常").Select(x=>x.Item+"（"+x.Level+"）")));
        }
        async void Update() {
            if(busy || disposed) return;
            busy=true;
            try {
                string error="";
                bool resumed=false;
                CaptureSample sample=null;
                var reads=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
                var current=await Task.Run(()=>{
                    var peers=TcpSnapshot.Read(out error);
                    var ids=new Dictionary<int,Peer>();
                    foreach(var p in peers) TcpSnapshot.Identify(p,ids);
                    var wake=new DateTime(Interlocked.Exchange(ref resumeTicks,0),DateTimeKind.Utc);
                    resumed=wake.Ticks>0;
                    sample=bridge.Sample(capture.Sample());
                    DateTime now=DateTime.UtcNow;
                    coverage.Process(detector,now,peers,ids,sample,wake,error,reads);
                    capture.Enrich(peers,now);
                    return peers;
                });
                if(disposed) return;
                readError=error;
                if(resumed) history.Clear();
                CountActivity(current,reads,sample);
                Display(current,detector.Notices);
                ShowCoverage(coverage.Details,coverage.HasGaps);
                if(Page==3 && !checking && !changing && !Get<ComboBox>("Device").IsDropDownOpen &&
                    (DateTime.UtcNow-lastDeviceRead).TotalSeconds>=10) Devices(true);
                else if(Page!=3 && !checking && !changing && (DateTime.UtcNow-lastDeviceRead).TotalSeconds>=60) Devices(true);
                Set("Status",DateTime.Now.ToString("HH:mm:ss")+"   ·   "+bridge.Status+"  ·  "+capture.DnsStatus+
                    (coverage.HasGaps?"   ·   曾有监测缺口，详见监测设置":"")+(error==""?"":"   ·   "+error));
            } catch(Exception e){
                insights.Enhanced=insights.DirectoryEnabled=false;insights.WatchedFolder=null;
                coverage.Report(DateTime.UtcNow,"本轮监测失败，稍后重试");
                ShowCoverage(coverage.Details,true);
                Set("Status","本轮监测失败，稍后重试  ·  "+e.GetType().Name);
            }
            finally{
                busy=false;
                if(!disposed){CaptureState();RefreshRecoveryDay();RefreshReviewTrust();FlushNotifications();TickIntelligence();}
            }
        }
        public void Display(List<Peer> current,Notice[] notes) {
            int count=current.Count(x=>x.Transport=="TCP" && x.Scope=="公网" && x.Established);
            Set("Count",readError==""?count.ToString():"—");
            if(readError=="") {
                history.Enqueue(count); if(history.Count>31) history.Dequeue();
                var graph=Get<System.Windows.Shapes.Polyline>("Plot");
                var points=new PointCollection(); int i=31-history.Count;
                int max=Math.Max(4,history.Max());
                foreach(int item in history) points.Add(new Point(i++*7,47-44.0*item/max));
                graph.Points=points;
            }
            latest=current;
            if(frozenPeers==null && Page==1)Filter();
            int revision=baseline.ReviewRevision;
            bool changed=alerts.FirstOrDefault()!=notes.FirstOrDefault();
            if(changed){
                foreach(var notice in notes.TakeWhile(x=>x!=alerts.FirstOrDefault()).Reverse()) {
                    CountAlert(notice);
                    timeline.AddNotice(notice);
                    batch.AddAlert(notice);
                }
                QueueTimelineRefresh();
                var grid=Get<DataGrid>("Events");
                var prior=grid.SelectedItem as Notice;
                alerts=notes;grid.ItemsSource=alerts;
                grid.SelectedItem=firstAlerts?alerts.FirstOrDefault():alerts.Contains(prior)?prior:null;
                firstAlerts=false;
                Set("Warnings",alerts.Length.ToString());
                Set("AlertSummary","本次会话  ·  "+alerts.Length+" 条提醒");
                Get<TextBlock>("Warnings").Foreground=Brushes.DarkOrange;
                if(notes.Length>0) Window.Title="澄盾  ·  "+notes.Length+" 条异常提醒";
                ActionState();Detail();
            }
            TrackPeers(current);
            if(Page==9 && (changed || revision!=baseline.ReviewRevision))RefreshPrograms();
        }
        void Filter() {
            var grid=Get<DataGrid>("Peers");var selected=grid.SelectedItem as Peer;
            string q=Get<TextBox>("Search").Text.Trim();bool only=Get<CheckBox>("PublicOnly").IsChecked==true;
            var visible=(frozenPeers??latest).Where(p=>(!only || p.Scope=="公网") && (p.Program+" "+p.Pid+" "+p.Target+" "+p.Site+" "+p.Location)
                   .IndexOf(q,StringComparison.OrdinalIgnoreCase)>=0).OrderBy(p=>p.Program).ThenBy(p=>p.Pid).ThenBy(p=>p.Address).ToList();
            updatingPeers=true;
            try {
                RefreshRows(grid,visible);
                grid.SelectedItem=selected==null?null:visible.FirstOrDefault(p=>p.Key==selected.Key);
            } finally {updatingPeers=false;}
            PeerSelection();
            Set("NetSummary",(frozenPeers!=null?"画面已冻结，监测仍在继续。  ":"")+visible.Count+" 条记录   ·   当前 TCP 连接和本轮观测到的公网发送   ·   已排除回环");
        }
        bool firstAlerts=true;
        void Detail(){
            var n=Get<DataGrid>("Events").SelectedItem as Notice;
            Enable("NoticeEvidence",n!=null && !string.IsNullOrWhiteSpace(n.ProgramPath));
            Enable("CheckNotice",!inspecting && n!=null && Signature.ProgramFile(n.ProgramPath));
            Set("ProgramIdentity",n==null?"":n.Identity);
            Get<TextBlock>("ProgramIdentity").Visibility=n==null?Visibility.Collapsed:Visibility.Visible;
            Get<ScrollViewer>("EvidenceScroll").ScrollToTop();
            Set("Evidence",n==null?(alerts.Length==0?"尚无命中规则的活动。":"原提醒已移出列表或未选中，请重新选择。"):n.Evidence);
            Set("Advice",n==null?"没有提醒不能证明设备安全。增强模式可关联敏感路径读取和外发量。":n.Advice);
        }
        internal static string Report(Notice[] entries,string gaps) {
            var buffer=new StringBuilder("澄盾 · 会话提醒（含程序名、域名与 IP，请谨慎分享）\r\n异常为行为线索，不能证明泄露。\r\n");
            if(gaps!="") buffer.AppendLine("监测缺口（最近 3 次）").AppendLine(gaps);
            foreach(var a in entries) buffer.AppendLine().AppendLine(a.When.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss")+"  "+a.Level+"  "+a.Title+"  "+a.Program).AppendLine(a.Evidence).AppendLine(a.Advice);
            return buffer.ToString();
        }
        void Export() {
            var dialog=new SaveFileDialog{Filter="文本报告|*.txt",FileName="澄盾-提醒-"+DateTime.Now.ToString("yyyyMMdd-HHmm")+".txt",
                Title="导出本地提醒 · 可能包含程序名、域名与 IP 地址"};
            if(dialog.ShowDialog(Window)!=true) return;
            try {
                File.WriteAllText(dialog.FileName,Report(alerts,gapSummary),new UTF8Encoding(true));
            } catch(Exception ex) {MessageBox.Show(ex.Message,"导出失败");}
        }
        void StartCapture() {
            if(bridge.Running){bridge.Stop();insights.Enhanced=insights.DirectoryEnabled=false;insights.WatchedFolder=null;nextPublish=DateTime.MinValue;}
            else {
                if(!Confirm("开启增强监测","将请求管理员授权，单独启动本机采集进程。它会统计系统范围的发送量和文件读取类别，可能增加负载。只在你信任此安装目录时继续。\n\n自选目录在停止后才能修改。关闭主窗口即停止采集。"))return;
                try {bridge.Start(capture.Folder);}
                catch(InvalidDataException){Set("CaptureState","目录路径过长。请清除或重新选择。");return;}
            }
            Record("监测","切换增强监测",bridge.Status);
            CaptureState();Set("Status",bridge.Status);
        }
        void PickFolder(){
            using(var dialog=new System.Windows.Forms.FolderBrowserDialog{Description="仅关注匹配路径的读取事件，不扫描文件内容。",ShowNewFolderButton=false})
                if(dialog.ShowDialog()==System.Windows.Forms.DialogResult.OK) SetFolder(dialog.SelectedPath);
        }
        void SetFolder(string path){capture.Folder=path;Set("Folder",path==""?"未指定额外目录":"已关注　"+path);}
        static bool SameDevice(Adapter a,Adapter b) {
            return a.Id==b.Id && a.Name==b.Name && a.Network==b.Network && a.Topology==b.Topology && a.Backup==b.Backup &&
                a.Active==b.Active && a.V4==b.V4 && a.V6==b.V6 && a.Dns.SequenceEqual(b.Dns) &&
                a.Problem==b.Problem && (a.Plan==null?b.Plan==null:a.Plan.Matches(b.Plan));
        }
        void Devices(bool periodic=false){
            lastDeviceRead=DateTime.UtcNow;
            var box=Get<ComboBox>("Device");var keep=Selected;
            try {
                var hosts=Quad9.Devices();
                var before=box.ItemsSource as List<Adapter>;
                if(before!=null) foreach(var item in hosts) {
                    var old=before.FirstOrDefault(d=>d.Id==item.Id);
                    if(old!=null && old.Active && item.Active && !old.Dns.SequenceEqual(item.Dns))
                        Record("DNS","网卡 DNS 地址发生变化",Timeline.DnsChangeDetail(item.Name,old.Dns,item.Dns));
                }
                if(periodic && before!=null && hosts.Count==before.Count && hosts.Zip(before,SameDevice).All(x=>x)) return;
                box.ItemsSource=hosts;
                box.SelectedItem=keep==null?hosts.FirstOrDefault():hosts.FirstOrDefault(d=>keep.Id==d.Id);
                var up=hosts.Where(h=>h.Active).ToList();
                Set("DnsBrief",up.Count==0?"无可用网卡":up.Count>1?"多网卡 · 请核对":Quad9.Describe(up[0].Dns).Replace("未使用 Quad9 安全地址","未使用").Replace("混合 DNS · 可能绕过","混合 DNS"));
                ShowAdapter();
                if(keep!=null && Selected==null) Set("DnsResult","先前的网卡已断开或移除，请重新选择网卡。");
                else if(periodic) Set("DnsResult","检测到网络配置变化，请重新核对并验证系统解析。");
            } catch(Exception ex){box.ItemsSource=null;Set("DnsBrief","读取失败");ShowAdapter();Set("DnsResult",ex.Message);}
        }
        void ShowAdapter(){
            var n=Selected;
            var plan=n==null?null:n.Plan;
            Set("DnsState",n==null?(Get<ComboBox>("Device").Items.Count==0?"未找到可用的以太网或 Wi-Fi 网卡":"请选择网卡"):Quad9.Describe(n.Dns));
            Set("Servers",n==null?"":"当前 DNS　"+(n.Dns.Length==0?"未知":string.Join("、",n.Dns)));
            Set("NetworkNote",n==null?"":n.NetworkNote);
            Get<TextBlock>("NetworkNote").Visibility=n!=null && n.NetworkNote!=""?Visibility.Visible:Visibility.Collapsed;
            Set("Destination",plan==null?"":plan.Details);
            string warning=n==null?null:n.Problem??(plan==null?"无法读取配置，请刷新网卡。":plan.Conflict);
            Set("PlanTitle",n==null?"":n.Backup?"还原预览":"启用预览");
            Set("PlanNote",warning??(plan==null?"":plan.CleanupOnly?"原始配置已生效。可清理备份，无需写入 DNS。":
                plan.AlreadySet?"配置已与目标一致，无需写入。可验证系统解析路径。":
                n.Backup?"还原成功后将清理这张网卡的备份。":"确认后先保存原始配置，再写入安全地址。"));
            Get<TextBlock>("PlanNote").Foreground=warning==null?Brushes.Teal:Brushes.DarkRed;
            Get<Button>("Undo").Content=plan!=null && plan.CleanupOnly?"清理已还原的备份":"还原原始 DNS";
            Set("DnsResult","未验证本次系统解析路径。");
            DnsButtons();
        }
        void DnsButtons(){
            var n=Selected;bool ok=!checking && !changing && !editingRules;
            bool ready=ok && n!=null && n.Problem==null && n.Plan!=null && n.Plan.Conflict==null;
            Enable("Apply",ready && !n.Backup && !n.Plan.AlreadySet);
            Enable("Undo",ready && n.Backup);Enable("Verify",ok);Enable("FilterProbe",ok);
            Get<ComboBox>("Device").IsEnabled=ok;ActionState();
        }
        async void Modify(bool restore){
            Adapter n=Selected;if(n==null || changing || checking || editingRules)return;
            changing=true;DnsButtons();RuleSelection();BaselineSelection();Set("DnsResult","等待管理员确认…");
            try {
                var info=new ProcessStartInfo(Assembly.GetExecutingAssembly().Location,(restore?"--restore ":"--quad9 ")+n.Id.ToString("D"))
                    {UseShellExecute=true,Verb="runas",WorkingDirectory=Environment.SystemDirectory};
                int code=await Task.Run(()=>{using(var proc=Process.Start(info)){proc.WaitForExit();return proc.ExitCode;}});
                Devices();
                Set("DnsResult",code==0?(restore?(n.Plan.CleanupOnly?"已清理备份。":"已还原原始配置。"):"已写入并核对网卡配置。建议点击“验证系统解析”。"):
                    code==2?"已取消。":"操作未完成。请检查网卡状态及备份后重试。");
            } catch(Exception e){Set("DnsResult","未完成操作。"+e.Message);}
            finally {changing=false;DnsButtons();RuleSelection();BaselineSelection();Record("DNS",restore?"还原 DNS":"启用 Quad9",n.Name+"　"+Get<TextBlock>("DnsResult").Text);}
        }
        async void Verify(){
            checking=true;DnsButtons();Set("DnsResult","正在查询 Quad9 协议测试记录…");
            try { Set("DnsResult",await Task.Run(()=>Quad9.TestSystem())); }
            catch(Exception e){Set("DnsResult","验证失败。"+e.Message);}
            finally{checking=false;DnsButtons();Record("DNS","验证系统解析",Get<TextBlock>("DnsResult").Text);}
        }
        public void Dispose(){
            if(sessionEvents) SystemEvents.SessionSwitch-=OnSwitch;
            if(listening) SystemEvents.PowerModeChanged-=PowerChanged;
            disposed=true;StopIntelligence();saveTimer.Stop();if(vault!=null)vault.Dispose();timer.Stop();startupTimer.Stop();bridge.Dispose();capture.Dispose();
            if(tray!=null){tray.Visible=false;tray.Dispose();}
            if(trayIcon!=null) trayIcon.Dispose();
        }
    }
}
