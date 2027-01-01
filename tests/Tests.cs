using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.IO;
using Microsoft.Diagnostics.Tracing.Session;
namespace ChengDun {
    class Fake : IDnsStore {
        public string Original, Four="",Six="2001:db8::1";
        public bool Fail6,FailRollback;
        public int Writes;
        public Action AfterSave,AfterWrite;
        public void Save(Guid id,string state) {Original=state;if(AfterSave!=null)AfterSave();}
        public void Remove(Guid id) {Original=null;}
        public string Load(Guid id){return Original;}
        public string Read(Guid id,bool six){return six?Six:Four;}
        public void Set(Guid id,bool six,string value){
            Writes++;
            if(six && Fail6 || (!six && FailRollback && value=="")) throw new IOException("Injected failure");
            if(six) Six=value; else Four=value;
            if(AfterWrite!=null)AfterWrite();
        }
    }
    class Tests {
        static int pass;
        static void Ok(bool yes,string what){if(!yes) throw new Exception(what);pass++;Console.WriteLine("PASS "+what);}
        static bool Fails(Action action){try{action();return false;}catch{return true;}}
        static readonly DateTime when=DateTime.UtcNow;
        static Peer Mock(){return new Peer {Pid=123,Program="demo.exe",Instance="demo-1",Location=@"C:\Examples\demo.exe",
            Scope="公网",Address="8.8.8.8",Port=443,Site="—",Traffic="—",Transport="TCP",Established=true,Start=when.AddMinutes(-4)};}
        static Signal Read(int sec){return new Signal{Pid=123,At=when.AddSeconds(sec),Category="指定目录"};}
        static Signal Send(int sec,long size,string ip="8.8.8.8"){return new Signal{Pid=123,At=when.AddSeconds(sec),Address=ip,Transport="TCP",Port=443,Bytes=size};}
        static void Feed(Detector d,int sec,params Signal[] input){
            var p=Mock();
            d.Tick(when.AddSeconds(sec),new List<Peer>{p},input,new Dictionary<int,Peer>{{123,p}});
        }
        static void Rules() {
            foreach(var s in new[]{"127.0.0.1","::1","::ffff:192.168.0.1","10.2.3.4","172.16.0.1","169.254.8.8","100.64.1.1","fc00::1","fe80::5","203.0.113.5","2001:db8::3"})
                Ok(!TcpSnapshot.IsPublic(IPAddress.Parse(s)),"local/reserved "+s);
            Ok(TcpSnapshot.IsPublic(IPAddress.Parse("2620:fe::fe")) && TcpSnapshot.IsPublic(IPAddress.Parse("9.9.9.9")),"public v4/v6");
            Ok(Detector.Classify(@"D:\Private\file.dat",@"D:\Private")!=null && Detector.Classify(@"D:\PrivateX\f",@"D:\Private")==null,"directory boundary");
            Ok(Detector.Classify(@"C:\User\.ssh\config","")!=null,"built-in sensitive path");
            var d=new Detector();
            Feed(d,0,Read(0),Send(0,1));Ok(d.Notices.Length==0,"one byte not a leak");
            Feed(d,1,Send(1,65535));Ok(d.Notices.Length==1 && d.Notices[0].Level=="优先核实","new destination + read + threshold");
            Feed(d,5,Send(5,70000));Ok(d.Notices.Length==1,"dedup inside 5 minutes");
            d=new Detector();Feed(d,1,Send(0,70000),Read(1));Ok(d.Notices.Length==0,"do not attribute earlier traffic");
            Feed(d,62,Send(62,70000));Ok(d.Notices.Length==0,"expired reads");
            d=new Detector(); Feed(d,0,Read(0)); Feed(d,59,Read(59)); Feed(d,62,Send(62,65536));
            Ok(d.Notices.Length==1,"second read survives window expiry");
            d=new Detector();Feed(d,0,Read(0));Feed(d,60,Send(60,65536));Ok(d.Notices.Length==1,"inclusive 60 second window");
            d=new Detector();d.DnsHint=(pid,addr,start,t)=>"unit.example";
            Feed(d,0,Read(0),Send(0,65536));Ok(d.Notices[0].Evidence.Contains("unit.example"),"DNS clue in evidence");
            d=new Detector();Feed(d,0,Read(0),Send(0,40000),Send(0,40000,"1.1.1.1"));
            Ok(d.Notices.Length==0,"separate destination counters");
            d=new Detector();Feed(d,5,Read(0),Send(4,9999999,"192.168.0.7"));Ok(d.Notices.Length==0,"exclude LAN");
            d=new Detector();Feed(d,0,Send(0,1));Feed(d,61,Read(60),Send(61,65536));Ok(d.Notices.Single().Level=="关注","prior destination lower priority");
            d=new Detector();Feed(d,1,Send(0,Detector.Burst));Ok(d.Notices.Single().Title.Contains("大量"),"bulk upload signal");
            d=new Detector();var p=Mock();p.Start=when.AddSeconds(1);
            d.Tick(when.AddSeconds(3),new List<Peer>{p},new[]{Read(0),Send(2,65536)},new Dictionary<int,Peer>{{123,p}});
            Ok(d.Notices.Length==0,"PID reuse");
            p.Location=@"D:\Downloads\demo.exe";d.Tick(when.AddSeconds(4),new List<Peer>{p},new Signal[0],new Dictionary<int,Peer>());
            Ok(d.Notices.Length==1,"temporary program");
            d=new Detector();var group=Enumerable.Range(1,30).Select(i=>{var a=Mock();a.Address="8.8.8."+i;return a;}).ToList();
            d.Tick(when,group,new Signal[0],new Dictionary<int,Peer>());
            Ok(d.Notices.Length==1,"fan-out rule");
            Timing();
            Continuity();
        }
        static void Timing() {
            foreach(int poll in new[]{60,61}) {
                var d=new Detector();
                var send=Send(59,65536);send.At=when.AddSeconds(59.8);
                Feed(d,poll%2,Read(0));
                for(int i=poll%2+2;i<poll;i+=2) Feed(d,i);
                Feed(d,poll,send);
                Ok(d.Notices.Length==1 && d.Notices[0].When==send.At,"event time independent of poll at "+poll);
            }
            var test=new Detector();
            Feed(test,0,Read(0));Feed(test,61);Feed(test,63,Send(60,65536));
            Ok(test.Notices.Length==1,"late send after intervening empty sample");
            test=new Detector();Feed(test,0,Read(0));
            var outside=Send(60,65536);outside.At=outside.At.AddTicks(1);
            Feed(test,61,outside);
            Ok(test.Notices.Length==0,"just beyond 60s still excluded");
            test=new Detector();Feed(test,0,Read(0),Send(0,32768));Feed(test,61,Send(60,32768));
            Ok(test.Notices.Length==1,"oldest bytes at inclusive event boundary");
            test=new Detector();Feed(test,0,Read(0));Feed(test,58,Send(58,32768));Feed(test,59,Send(57,32768));
            Ok(test.Notices.Length==1 && test.Notices[0].When==when.AddSeconds(58),"out-of-order parts counted at actual threshold crossing");
            test=new Detector();Feed(test,58,Send(58,65536));Feed(test,59,Read(57));
            Ok(test.Notices.Length==1 && test.Notices[0].When==when.AddSeconds(58),"late read correctly linked across polls");
            test=new Detector();Feed(test,58,Send(58,65536));Feed(test,60,Read(59));
            Ok(test.Notices.Length==0,"later read cannot explain earlier send");
            test=new Detector();Feed(test,0,Read(0));Feed(test,30,Read(30));Feed(test,62,Send(61,65536));
            Ok(test.Notices.Length==1 && test.Notices[0].Evidence.Contains("31 秒"),"select first valid read in event window");
            test=new Detector();Feed(test,0);Feed(test,120,Read(119),Send(120,Detector.Burst));
            Ok(test.Notices.Length==1 && test.Notices[0].Level=="关注" && test.Notices[0].Evidence.Contains("近期已见"),
                "earlier TCP snapshot prevents new-address priority and burst");
            test=new Detector();Feed(test,0);Feed(test,86401,Send(86401,Detector.Burst));
            Ok(test.Notices.Length==1,"address expires after 24 hours without observations");
            test=new Detector();Feed(test,0);Feed(test,86398);Feed(test,86402,Send(86402,Detector.Burst));
            Ok(test.Notices.Length==0,"continuous destination does not become new at midnight");
            test=new Detector();var p=Mock();
            test.Tick(when,new List<Peer>{p},new[]{Send(0,Detector.Burst)},new Dictionary<int,Peer>{{123,p}});
            p.Location="replaced";p.Start=when;
            var retained=test.Notices.Single();
            Ok(retained.ProgramPath==Mock().Location && retained.Started==Mock().Start,"notice retains original identity");
            Ok(!Shell.Report(test.Notices,"").Contains(retained.ProgramPath),"export omits program path");
            p=Mock();
            test.Tick(when.AddSeconds(61),new List<Peer>{p},new Signal[0],new Dictionary<int,Peer>{{123,p}});
            Ok(p.Traffic=="—","retained history does not appear as live traffic");
        }
        static Peer Poll(Coverage coverage,Detector d,int second,CaptureSample sample,int wake=-1,string error="") {
            var p=Mock();
            coverage.Process(d,when.AddSeconds(second),new List<Peer>{p},new Dictionary<int,Peer>{{123,p}},
                sample,wake<0?default(DateTime):when.AddSeconds(wake),error);
            return p;
        }
        static void Continuity(){
            var c=new Coverage();var d=new Detector();
            var first=new CaptureSample{Session=1,Signals=new[]{Read(0),Send(0,1024)}};
            Poll(c,d,1,first);
            Ok(!c.HasGaps,"regular capture has no observed gaps");
            var row=Poll(c,d,4,new CaptureSample());
            Ok(row.Traffic=="—" && !c.HasGaps,"manual stop clears traffic without error");
            Poll(c,d,6,new CaptureSample{Session=2,Signals=new[]{Send(5,65536)}});
            Ok(d.Notices.Length==0,"no correlation across stop and restart");
            c=new Coverage();d=new Detector();Poll(c,d,1,first);
            Poll(c,d,9,new CaptureSample{Session=1,Signals=new[]{Read(4),Send(8,65536)}},7);
            Ok(c.HasGaps && c.Details.Contains("恢复") && d.Notices.Length==0,"resume drops pending pre-sleep reads");
            Poll(c,d,11,new CaptureSample{Session=1,Signals=new[]{Read(10),Send(11,65536)}});
            Ok(d.Notices.Length==1,"new evidence accepted after recovery");
            c=new Coverage();d=new Detector();Poll(c,d,1,first);
            Poll(c,d,10,new CaptureSample{Session=1,Lost=4,Skipped=2});
            Ok(c.Details.Contains("相隔 9 秒") && c.Details.Contains("丢失 4") && c.Details.Contains("丢弃 2"),"sampling, kernel and queue loss distinguished");
            string last=c.Details;
            Poll(c,d,12,new CaptureSample{Session=1,Lost=4,Skipped=2});
            Ok(c.Details==last,"loss counter is not counted twice");
            Poll(c,d,14,new CaptureSample{Session=1,Lost=5,Skipped=2});
            Ok(c.Details.Contains("丢失 1"),"kernel loss delta");
            Poll(c,d,16,new CaptureSample{Failures=1},-1,"IPv4");
            Ok(c.Details.Contains("TCP") && c.Details.Contains("中断"),"interruption retained when falling back to basic");
            Poll(c,d,18,new CaptureSample{Failures=1,Session=2,Lost=-1});
            Ok(c.Details.Contains("无法读取") && c.Details.Split('\n').Length==3 && !c.Details.Contains("相隔"),"bounded gap history");
            Poll(c,d,17,new CaptureSample{Failures=1,Session=2});
            Ok(c.Details.Contains("回退"),"clock reversal detected");
            c=new Coverage();d=new Detector();
            Poll(c,d,70,new CaptureSample{Session=1,Signals=new[]{Read(0)}});
            Ok(c.Details.Contains("延迟过久"),"expired pending metadata is reported");
            Ok(Shell.Report(d.Notices,c.Details).Contains(c.Details),"manual report includes observed gaps");
        }
        static void DNS(){
            var nic=new Adapter{Id=Guid.NewGuid(),Dns=new string[0],Active=true,V4=true,V6=true};
            var fake=new Fake();Quad9.Change(fake,nic,false);
            Ok(fake.Four==Quad9.Secure4 && fake.Six==Quad9.Secure6 && fake.Original!=null,"write both families with backup");
            Ok(Fails(()=>Quad9.Change(fake,nic,false)) && fake.Writes==2,"refuse backup overwrite");
            Quad9.Change(fake,nic,true);
            Ok(fake.Four=="" && fake.Six=="2001:db8::1" && fake.Original==null,"automatic + static restored");
            fake=new Fake{Fail6=true};
            Ok(Fails(()=>Quad9.Change(fake,nic,false)) && fake.Four=="" && fake.Original==null,"rollback on IPv6 error");
            fake=new Fake{Fail6=true,FailRollback=true};
            Ok(Fails(()=>Quad9.Change(fake,nic,false)) && fake.Original!=null,"keep recovery data on rollback error");
            fake=new Fake{Original="1|bad|-"};Ok(Fails(()=>Quad9.Change(fake,nic,true)) && fake.Writes==0,"malformed recovery rejected");
            fake=new Fake();nic.V6=false;Quad9.Change(fake,nic,false);
            Ok(fake.Writes==1 && fake.Six=="2001:db8::1","IPv4 only");
            Ok(Quad9.Describe(new[]{"9.9.9.9","1.1.1.1"}).Contains("混合"),"mixed resolver warning");
            Ok(Quad9.Describe(new[]{"9.9.9.9","2620:fe::9"}).Contains("已配置"),"secure resolvers");
            Ok(Quad9.Describe(new string[0]).Contains("未取得"),"missing resolvers not reported as secure");
            fake=new Fake();nic.Active=false;
            Ok(Fails(()=>Quad9.Change(fake,nic,false)) && fake.Writes==0,"offline adapter rejected");
            Plans();
            DnsRecoveryTests.Run(Ok);
        }
        static void Plans(){
            var nic=new Adapter{Id=Guid.NewGuid(),Name="demo",Network="gateway1",Active=true,V4=true,V6=true,Dns=new[]{"192.0.2.1"}};
            var f=new Fake();
            var preview=DnsPlan.Prepare(f,nic,false);
            Ok(preview.Details.Contains("自动获取") && preview.Details.Contains("2001:db8::1") &&
                f.Writes==0 && f.Original==null,"read-only preview of automatic and static settings");
            nic.Topology="extra-adapter";
            Ok(Fails(()=>Quad9.Change(f,nic,false,preview)) && f.Original==null && f.Writes==0,"added adapter during confirmation");
            nic.Topology="";
            nic.Network="gateway2";
            Ok(Fails(()=>Quad9.Change(f,nic,false,preview)) && f.Original==null && f.Writes==0,"gateway changed during confirmation");
            nic.Network="gateway1";nic.Dns=new[]{"192.0.2.2"};
            Ok(Fails(()=>Quad9.Change(f,nic,false,preview)) && f.Original==null && f.Writes==0,"resolver change during confirmation");
            nic.Dns=new[]{"192.0.2.1"};f.Four="192.0.2.1";
            Ok(Fails(()=>Quad9.Change(f,nic,false,preview)) && f.Original==null && f.Writes==0,"automatic changed to static with same effective server");
            f=new Fake();
            f.AfterSave=()=>f.Four="192.0.2.2";
            Ok(Fails(()=>Quad9.Change(f,nic,false)) && f.Original!=null && f.Writes==0 && f.Four=="192.0.2.2","change after save preserved");
            f=new Fake();
            f.AfterWrite=()=>f.Six="2001:db8::99";
            Ok(Fails(()=>Quad9.Change(f,nic,false)) && f.Four=="" && f.Six=="2001:db8::99" &&
                f.Original!=null && f.Writes==2,"rollback touches only attempted families");
            f=new Fake{Original="1||2001:db8::1",Four=Quad9.Secure4,Six=Quad9.Secure6};
            preview=DnsPlan.Prepare(f,nic,true);
            f.Original="1|192.0.2.8|2001:db8::1";
            Ok(Fails(()=>Quad9.Change(f,nic,true,preview)) && f.Writes==0 && f.Original!=null,"backup replaced during confirmation");
            f.AfterWrite=()=>{if(f.Writes==2) f.Four="192.0.2.9";};
            Ok(Fails(()=>Quad9.Change(f,nic,true)) && f.Four=="192.0.2.9" && f.Original!=null,"final verification before backup deletion");
            f=new Fake{Original="1||2001:db8::1"};
            preview=DnsPlan.Prepare(f,nic,true);f.Four=Quad9.Secure4;
            Ok(preview.CleanupOnly && Fails(()=>Quad9.Change(f,nic,true,preview)) && f.Writes==0 && f.Original!=null,"cleanup cannot turn into restore");
            f=new Fake{Four=Quad9.Secure4,Six=Quad9.Secure6};
            Quad9.Change(f,nic,false);
            Ok(f.Original==null && f.Writes==0,"already configured needs no new backup");
            f=new Fake{Four=Quad9.Secure4};
            Quad9.Change(f,nic,false);
            Ok(f.Original=="1|-|2001:db8::1" && f.Writes==1,"exclude preconfigured IPv4 from backup");
            f.Four="192.0.2.11";
            Quad9.Change(f,nic,true);
            Ok(f.Four=="192.0.2.11" && f.Six=="2001:db8::1" && f.Writes==2 && f.Original==null,"external IPv4 change does not block IPv6 restore");
            f=new Fake{Six=Quad9.Secure6};
            Quad9.Change(f,nic,false);
            Ok(f.Original=="1||-" && f.Writes==1,"exclude preconfigured IPv6 from backup");
            f.Six="2001:db8::22";
            Quad9.Change(f,nic,true);
            Ok(f.Six=="2001:db8::22" && f.Four=="" && f.Writes==2 && f.Original==null,"external IPv6 change does not block IPv4 restore");
            f=new Fake{Original="1|"+Quad9.Secure4+"|2001:db8::1",Four="192.0.2.77",Six=Quad9.Secure6};
            Quad9.Change(f,nic,true);
            Ok(f.Four=="192.0.2.77" && f.Six=="2001:db8::1" && f.Original==null && f.Writes==1,"legacy mixed backup restores only changed family");
            f=new Fake{Original="1||"+Quad9.Secure6,Four="",Six="2001:db8::2"};
            Ok(DnsPlan.Prepare(f,nic,true).CleanupOnly,"legacy matching family offers cleanup only");
            Quad9.Change(f,nic,true);
            Ok(f.Writes==0 && f.Original==null && f.Six=="2001:db8::2","legacy cleanup does not overwrite external change");
            foreach(string bad in new[]{"1|,|-","1| |-","1|127.1|-","1|-|-","1|::1|-","1||192.0.2.1","2||"})
                Ok(Fails(()=>DnsState.Parse(bad)),"invalid or ambiguous backup "+bad);
        }
        static void Live() {
            string err;
            var rows=TcpSnapshot.Read(out err);
            Ok(err=="" && rows.All(p=>p.Port>0 && p.Port<=65535 && p.Pid>=0),"live TCP table (addresses omitted)");
            var checks=Health.Scan();
            Ok(checks.Length>=4 && checks.All(x=>!string.IsNullOrEmpty(x.Level)),"read-only health providers, unknown permitted");
            Ok(new[]{"系统盘 BitLocker","安全启动","TPM","UAC"}.All(name=>checks.Count(x=>x.Item==name)==1),"four platform checks always present");
            Console.WriteLine("Health coverage "+checks.Count(c=>c.Level!="未知")+"/"+checks.Length);
            var nics=Quad9.Devices();
            Ok(nics.All(n=>n.Id!=Guid.Empty),"read-only adapters count "+nics.Count);
            using(var te=new TraceEventSession("ChengDun-Test-"+Guid.NewGuid().ToString("N"),TraceEventSessionOptions.NoRestartOnCreate))
                Ok(!te.IsActive,"TraceEvent loads; no real collection");
        }
        static void Screenshot(FrameworkElement body,string path) {
            body.Measure(new Size(1120,720));body.Arrange(new Rect(0,0,1120,720));body.UpdateLayout();
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(()=>{}));
            var image=new RenderTargetBitmap(1120,720,96,96,PixelFormats.Pbgra32);image.Render(body);
            var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(image));
            using(var f=File.Create(path)) enc.Save(f);
        }
        static void Render(){
            using(var shell=new Shell()){
                shell.ApplyChecks(new[]{new Check("系统防火墙","正常","专用已开启","示意数据，仅用于布局检查。"),
                     new Check("远程桌面","正常","系统已禁用远程桌面","核实远程访问。"),
                     new Check("更新后重启","关注","检测到待重启标记","请在 Windows 更新中查看。"),
                     new Check("实时防病毒","未知","未取得 Defender 状态","请核实防护提供程序。"),
                     PlatformHealth.ParseBitLocker("C:",1),PlatformHealth.ParseSecureBoot(1),
                     PlatformHealth.ParseTpm(true,true),PlatformHealth.ParseUac(1)});
                var body=(FrameworkElement)shell.Window.Content;
                var nav=(ListBox)shell.Window.FindName("Nav");
                var sample=new Detector();Feed(sample,5,Read(1),Send(5,70000));
                for(int j=0;j<31;j++)shell.Display(Enumerable.Repeat(Mock(),5+Math.Abs(6-j%12)).ToList(),sample.Notices);
                for(int i=0;i<12;i++){
                    nav.SelectedIndex=i;
                    if(i==2) {
                        string identity=((TextBlock)shell.Window.FindName("ProgramIdentity")).Text;
                        Ok(identity.Contains(Mock().Location) && identity.Contains("启动时间"),"UI program identity at time of alert");
                    }
                    if(i==4) ReviewTests.RenderStartup(shell,Ok);
                    if(i==5) ReviewTests.RenderSignature(shell,Ok);
                    if(i>=6 && i<=8) shell.RenderProtection(i,Ok);
                    if(i==10) {
                        var c=new Coverage();
                        c.Report(when.AddMinutes(-1),"系统从休眠或睡眠恢复，已重新统计");
                        c.Report(when,"ETW 丢失 4 条事件");
                        shell.ShowCoverage(c.Details,c.HasGaps);
                        Ok(((TextBlock)shell.Window.FindName("CoverageDetail")).Text.Contains("ETW"),"UI recent monitoring gaps");
                    }
                    if(i==3) {
                        var device=(ComboBox)shell.Window.FindName("Device");
                        var nic=new Adapter{Id=Guid.NewGuid(),Name="Wi-Fi (示例)",V4=true,Active=true,Dns=new[]{"192.168.1.1"}};
                        nic.Plan=DnsPlan.Prepare(new Fake(),nic,false);
                        var conflict=new Adapter{Id=Guid.NewGuid(),Name="以太网 (示例)",Connected=2,Backup=true,V4=true,V6=true,Active=true,Dns=new[]{"192.0.2.9","2620:fe::fe","2620:fe::9"}};
                        var store=new Fake{Original="1||2001:db8::1",Four="192.0.2.9",Six=Quad9.Secure6};
                        conflict.Plan=DnsPlan.Prepare(store,conflict,true);
                        var clean=new Adapter{Id=Guid.NewGuid(),Name="Wi-Fi 2 (示例)",Backup=true,Active=false,Dns=new string[0]};
                        clean.Plan=DnsPlan.Prepare(new Fake{Original="1||-"},clean,true);
                        device.ItemsSource=new[]{nic,conflict,clean};
                        var apply=(Button)shell.Window.FindName("Apply");
                        var undo=(Button)shell.Window.FindName("Undo");
                        device.SelectedIndex=1;
                        Ok(!apply.IsEnabled && !undo.IsEnabled && ((TextBlock)shell.Window.FindName("PlanNote")).Text.Contains("IPv4"),"UI blocks conflict on both actions");
                        Ok(((TextBlock)shell.Window.FindName("NetworkNote")).Visibility==Visibility.Visible,"multi-adapter hint");
                        Screenshot(body,"build/dns-conflict.png");
                        device.SelectedIndex=2;
                        Ok(!apply.IsEnabled && undo.IsEnabled && undo.Content.ToString().Contains("清理"),"UI cleanup only on disconnected adapter");
                        device.SelectedIndex=0;
                        Ok(apply.IsEnabled && !undo.IsEnabled,"UI enables reviewed apply");
                    }
                    if(i==0)((TextBlock)shell.Window.FindName("DnsBrief")).Text="未使用";
                    ((TextBlock)shell.Window.FindName("Status")).Text="界面测试   ·   模拟数据，非本机检测结果";
                    Screenshot(body,"build/layout"+i+".png");
                    Ok(body.ActualWidth>900 && nav.SelectedIndex==i,"offscreen UI "+i);
                }
            }
        }
        static void Loopback(){
            if(!TcpSnapshot.Admin) throw new Exception("An administrator session is required for the isolated probe.");
            string dir=Path.GetFullPath(@"build\checks\fixture");
            Directory.CreateDirectory(dir);
            int pid=System.Diagnostics.Process.GetCurrentProcess().Id;
            using(var c=new Capture{OnlyTestPid=pid, Folder=dir}){
                c.Start();
                for(int i=0;i<100 && !c.Ready && c.Running;i++) System.Threading.Thread.Sleep(100);
                Console.WriteLine(c.Status);
                Ok(c.Ready,"local ETW startup");
                using(var receiver=new System.Net.Sockets.UdpClient(new IPEndPoint(IPAddress.Loopback,0)))
                using(var sender=new System.Net.Sockets.UdpClient(new IPEndPoint(IPAddress.Loopback,0))){
                    var point=(IPEndPoint)receiver.Client.LocalEndPoint;
                    var name=Path.Combine(dir,"sample.bin");
                    File.WriteAllBytes(name,new byte[16384]);
                    var tcp=new System.Net.Sockets.TcpListener(IPAddress.Loopback,0);
                    tcp.Start();
                    int tcpPort=((IPEndPoint)tcp.LocalEndpoint).Port;
                    try {
                        using(var client=new System.Net.Sockets.TcpClient()){
                            client.Connect(IPAddress.Loopback,tcpPort);
                            using(var peer=tcp.AcceptTcpClient()){
                                client.GetStream().Write(new byte[2048],0,2048);
                                peer.ReceiveTimeout=2000;
                                if(peer.GetStream().Read(new byte[2048],0,2048)<=0)throw new IOException();
                            }
                        }
                    } finally{tcp.Stop();}
                    for(int j=0;j<4;j++){
                        var unused=File.ReadAllBytes(name);
                        if(unused.Length!=16384)throw new IOException();
                        sender.Send(new byte[512],512,point);
                        System.Threading.Thread.Sleep(300);
                    }
                    System.Threading.Thread.Sleep(2600);
                    c.Stop();
                    var events=c.Drain();
                    Console.WriteLine("Loopback send events: "+events.Count(x=>x.Bytes>0)+"; test directory read events: "+events.Count(x=>x.Category=="指定目录"));
                    Ok(!c.Running,"test session stopped");
                    Ok(events.All(x=>x.Pid==pid),"only own events retained");
                    Ok(events.Any(x=>x.Bytes>0 && x.Transport=="UDP" && x.Port==point.Port),"UDP loopback metadata");
                    Ok(events.Any(x=>x.Bytes>0 && x.Transport=="TCP" && x.Port==tcpPort),"TCP loopback metadata");
                    Ok(events.Any(x=>x.Category=="指定目录"),"test file read metadata");
                }
            }
        }
        [STAThread] public static int Main(string[] args){
            try {
                if(args.Length>0 && args[0]=="--capture")return CaptureBridge.Helper(args,true);
                if(args.Length==1 && args[0]=="--model-probe"){ModelLoopback.Run(Ok);return 0;}
                if(args.Length==2 && args[0]=="--soak")return Shell.Soak(int.Parse(args[1]));
                if(args.Length==1 && args[0]=="--loopback"){Loopback();return 0;}
                if(args.Length==1 && args[0]=="--evidence"){Flow080Tests.Run(Ok);Shell.EvidenceTests(Ok);Console.WriteLine("EVIDENCE PASS "+pass);return 0;}
                if(args.Length==1 && args[0]=="--privacy"){LocalMcpTests.Run(Ok);PrivateModelTests.Run(Ok);PrivacyCatalogTests.Run(Ok);Shell.IntelligenceTests(Ok);Shell.Patch071(Ok);Alert071Tests.Run(Ok);Flow080Tests.Run(Ok);Shell.EvidenceTests(Ok);return 0;}
                StageTests.Run(Ok);
                LocalMcpTests.Run(Ok);PrivateModelTests.Run(Ok);PrivacyCatalogTests.Run(Ok);Shell.IntelligenceTests(Ok);Shell.Patch071(Ok);Alert071Tests.Run(Ok);Flow080Tests.Run(Ok);Shell.EvidenceTests(Ok);
                Shell.Patch061(Ok);
                RecoveryLogTests.Run(Ok);
                RouteReviewTests.Run(Ok);
                ReviewTrustTests.Run(Ok);
                if(args.Length==1 && args[0]=="--stage")return 0;
                Rules();DNS();HealthTests.Run(Ok);PlatformHealthTests.Run(Ok);ReviewTests.Run(Ok);
                NetworkBaselineTests.Run(Ok);ProtectionTests.Run(Ok);ReviewFixTests.Run(Ok);
                Shell.CheckRevision(Ok);ProgramReviewTests.Run(Ok);
                Shell.CheckHistory(Ok);Shell.CheckProgramPage(Ok);Shell.CheckPatch051(Ok);Shell.CheckPatch052(Ok);Live();Render();
                Console.WriteLine("TOTAL PASS "+pass);return 0;
            }
            catch(Exception ex){Console.WriteLine(ex.ToString());return 1;}
        }
    }
}
