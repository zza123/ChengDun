using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace ChengDun {
    internal static class StageTests {
        static bool Fails(Action run){try{run();return false;}catch(InvalidDataException){return true;}catch(EndOfStreamException){return true;}}
        internal static void Run(Action<bool,string> ok) {
            CheckStorage(ok);
            var now=DateTime.UtcNow;
            var events=new CaptureSample{Skipped=2,Lost=3,Signals=new[]{
                new Signal{Pid=101,At=now,Category="指定目录",Domain="not-on-wire"},
                new Signal{Pid=101,At=now,Transport="UDP",Address="1.1.1.1",Port=443,Bytes=1234},
                new Signal{Pid=101,At=now,Transport="TCP",Address="2620:fe::fe",Port=443,Bytes=80000}}};
            var bytes=CaptureWire.Encode(events);
            var read=CaptureWire.Decode(bytes);
            ok(read.Signals.Length==3 && read.Skipped==2 && read.Lost==3 && read.Signals[1].Bytes==1234 &&
                read.Signals[2].Address=="2620:fe::fe" && read.Signals[2].At==now,"bounded IPC metadata round trip");
            ok(read.Signals[0].Category=="指定目录" && read.Signals[0].Domain==null,"read category without file details");
            ok(Fails(()=>CaptureWire.Decode(bytes.Skip(1).ToArray())) && Fails(()=>CaptureWire.Decode(bytes.Take(bytes.Length-1).ToArray())),
                "bad version and truncated sample rejected");
            ok(Fails(()=>CaptureWire.Decode(bytes.Concat(new byte[]{1}).ToArray())),"trailing sample data rejected");
            ok(Fails(()=>CaptureWire.Receive(new MemoryStream(BitConverter.GetBytes(int.MaxValue)))),"oversize frame rejected before allocation");
            ok(Fails(()=>CaptureWire.Folder(new string('x',2049))) && Fails(()=>CaptureWire.Folder("a\0b")),"directory selector is bounded");
            events.Signals[0].Category="unknown";
            ok(Fails(()=>CaptureWire.Encode(events)),"arbitrary read strings cannot enter IPC");
            events.Signals=Enumerable.Repeat(events.Signals[2],8192).ToArray();
            ok(CaptureWire.Decode(CaptureWire.Encode(events)).Signals.Length==8192,"largest dual stack aggregation fits protocol");
            ok(CaptureBridge.Helper(new[]{"--capture","bad","0"},true)!=0,"invalid helper request rejected");
            using(var bridge=new CaptureBridge()) {
                bridge.Start(@"C:\Examples\模拟目录",true);
                CaptureSample data=null;
                for(int i=0;i<160 && bridge.Running;i++){
                    Thread.Sleep(50);data=bridge.Sample(new CaptureSample());
                    if(data.Signals.Length>0)break;
                }
                ok(data!=null && data.Session!=0 && data.Signals.Length>0 && data.Signals[0].Category=="指定目录",
                    "local same-user child process and real pipe exchange synthetic sample");
                bridge.Stop();
                for(int i=0;i<80 && bridge.Running;i++)Thread.Sleep(50);
                ok(!bridge.Running && bridge.Sample(new CaptureSample()).Session==0,"disconnect clears queue and stops receiver");
                bridge.Start("test-mismatch",true);
                for(int i=0;i<120 && bridge.Running;i++)Thread.Sleep(50);
                var failed=bridge.Sample(new CaptureSample());
                ok(!bridge.Running && failed.Session==0 && failed.Failures>0,"unexpected child exit returns to basic monitoring with gap");
            }
            var batch=new ToastBatch();
            int page;bool priority;
            batch.Add(4,3);batch.Add(6,2);
            ok(batch.Take(now,true,0,out page,out priority)==null,"defer tray messages while locked");
            string msg=batch.Take(now,false,0,out page,out priority);
            ok(page==4 && !priority && msg.Contains("3 项") && msg.Contains("2 个"),"unlock aggregates startup and baseline");
            batch.Add(2,2);
            ok(batch.Take(now.AddSeconds(1),false,0,out page,out priority)==null,"throttle routine notices");
            batch.Add(2,1,true);
            msg=batch.Take(now.AddSeconds(2),false,0,out page,out priority);
            ok(page==2 && priority && msg.Contains("3 条") && msg.Contains("核实 1 条"),"urgent notice advances batch");
            batch.Add(2,1,true);
            ok(batch.Take(now.AddSeconds(3),false,0,out page,out priority)==null,"repeated urgent notification throttled");
            batch.Add(4,7);
            msg=batch.Take(now.AddSeconds(32),false,1,out page,out priority);
            ok(priority && msg!=null && !msg.Contains("启动项"),"urgent only setting excludes other activity");
            batch.Add(2,2,true);
            ok(batch.Take(now.AddMinutes(2),false,2,out page,out priority)==null &&
                batch.Take(now.AddMinutes(3),false,0,out page,out priority)==null,"disabled notifications do not replay later");
            using(var s=new Shell())s.CheckAccess(ok);
        }
        static void CheckStorage(Action<bool,string> ok) {
            string root=Path.GetFullPath(Path.Combine("build","stage-"+Guid.NewGuid().ToString("N")));
            string dir=Path.Combine(root,"ChengDun"),file=Path.Combine(dir,"history-v1.bin");
            var now=DateTime.UtcNow;var timeline=new Timeline();
            timeline.Add(now,"监测","记录 1","合成样本");
            var baseline=new NetworkBaseline();
            using(var vault=new HistoryVault(root)) {
                vault.Save(timeline,baseline,7,false,now);
                var initial=File.ReadAllBytes(file);
                timeline.Add(now,"监测","记录 2","合成样本");
                foreach(var failure in new Exception[]{new IOException("simulated disk full"),new UnauthorizedAccessException()}) {
                    vault.BeforeCommit=()=>{throw failure;};
                    bool refused=false;
                    try{vault.Save(timeline,baseline,7,false,now);}catch(Exception e){refused=e==failure;}
                    ok(refused && initial.SequenceEqual(File.ReadAllBytes(file)) && !File.Exists(file+".tmp"),
                        "preserve committed encrypted history on "+failure.GetType().Name);
                }
            }
            File.WriteAllBytes(file+".lock",new byte[0]);
            File.WriteAllBytes(file+".tmp",new byte[]{0,1,2});
            using(var vault=new HistoryVault(root)){
                var state=vault.Open(now);
                ok(state.Events.Length==1 && state.Events[0].Title=="记录 1" && !File.Exists(file+".tmp"),
                    "stale lock and interrupted replacement restore last commit");
                vault.Save(timeline,baseline,7,false,now);
            }
            using(var vault=new HistoryVault(root)){
                ok(vault.Open(now.AddDays(7)).Events.Length==2,"history retention includes UTC boundary");
                vault.Delete();
            }
            const string empty="e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855";
            string path=Path.Combine(root,"empty.zip");
            File.WriteAllBytes(path,new byte[0]);
            ok(UpdateReview.Valid(empty) && UpdateReview.Matches(path,empty),"package hash matches known empty fixture");
            File.WriteAllBytes(path,new byte[]{1});
            ok(!UpdateReview.Matches(path,empty) && !UpdateReview.Valid(empty+"0") && !UpdateReview.Valid(empty.Replace("e","X")),
                "different package content and malformed hash rejected");
            ok(UpdateReview.Describe(2,1,2).Contains("安装成功") && UpdateReview.Describe(1,2,3).Contains("部分出错")
                && UpdateReview.Describe(-1,1,4).Contains("来源未知"),"update source and operation results distinguish unknowns");
            ok(Shell.FilterResult(9003).Contains("不能确认") && Shell.FilterResult(0).Contains("未观察")
                && Shell.FilterResult(1460).Contains("无法判断"),"DNS filtering test does not assert NXDOMAIN proves blocking");
            File.Delete(path);
            var dates=new RecoveryLog(root);
            dates.Load();dates.Save(now.Date,now.Date.AddDays(-10),now.Date);
            ok(dates.Summary(now.Date).Contains("晚于演练"),"recovery date order visible");
            dates.Delete();
            Directory.Delete(dir);Directory.Delete(root);
        }
    }
    public sealed partial class Shell {
        internal void CheckAccess(Action<bool,string> ok) {
            ok(CompactScale(930,600)==1 && CompactScale(1500,1000)==1 && CompactScale(800,480)==0.8,
                "small work area bounds compact layout without enlarging other windows");
            ok(new[]{"GoNet","GoAlerts","GoDns"}.All(x=>Get<Border>(x).Focusable),"overview cards accept keyboard focus");
            ok(new[]{"Search","ProgramSearch","TimelineSearch","HistoryDays","ToastMode","Device","Nav"}
                .All(x=>AutomationProperties.GetName(Get<FrameworkElement>(x)).Length>0),"search and preference controls have accessible names");
            testConfirm=title=>false;
            InvokeTestButton("Start");
            ok(!bridge.Running && Get<Button>("Choose").IsEnabled,"declining capture keeps UI in basic mode");
            InvokeTestButton("FilterProbe");
            ok(!checking,"cancelled DNS example sends no query");
            Visit(5);
            Get<TextBox>("ExpectedHash").Text=new string('a',64);
            ok(Get<Button>("ComparePackage").IsEnabled,"well-formed reference enables package review");
            Get<TextBox>("ExpectedHash").Clear();
            ok(!Get<Button>("ComparePackage").IsEnabled,"missing digest prevents comparison");
            const int w=914,h=561;
            var root=(FrameworkElement)Window.Content;
            foreach(int dpi in new[]{96,120,144,192}) {
                bool fits=true;
                foreach(int page in new[]{0,1,2,3,4,5,6,7,8,9,10,11}) {
                    Visit(page);root.Measure(new Size(w,h));root.Arrange(new Rect(0,0,w,h));root.UpdateLayout();
                    var image=new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(w*dpi/96.0),
                        (int)Math.Ceiling(h*dpi/96.0),dpi,dpi,System.Windows.Media.PixelFormats.Pbgra32);
                    image.Render(root);
                    fits &= views[page].ActualWidth>0 && views[page].ActualHeight>0 && views[page].ActualWidth<=w;
                    image.Clear();
                }
                ok(fits,"12 offscreen views rendered at "+dpi+" DPI");
                var tabs=Get<TabControl>("PrivacyTabs");tabs.SelectedItem=Get<TabItem>("EvidenceTab");
                root.UpdateLayout();
                var evidenceImage=new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(w*dpi/96.0),
                    (int)Math.Ceiling(h*dpi/96.0),dpi,dpi,System.Windows.Media.PixelFormats.Pbgra32);
                evidenceImage.Render(root);evidenceImage.Clear();
                ok(Get<ComboBox>("EvidenceAppPick").ActualWidth>120 && Get<Button>("ExplainApp").ActualWidth>80 &&
                    Get<ScrollViewer>("ProgramEvidenceScroll").ViewportHeight>160,"080 compact evidence selectors at "+dpi+" DPI");
                tabs.SelectedIndex=0;
            }
            Visit(10);var settings=Get<ScrollViewer>("Settings");
            settings.ScrollToVerticalOffset(417);Example("recovery060",1120,720);
            settings.ScrollToEnd();Example("settings060",1120,720);
            Visit(5);
            ShowFile(new FileReview{File=Office,Status="嵌入签名通过核验",Publisher="示例发布者",Verified=true,
                Checked=DateTime.Now,Hash=new string('B',64),Note="虚构签名，仅用于界面回放。"});
            testConfirm=title=>true;InvokeTestButton("ReviewTrustGrant");
            Get<ScrollViewer>("SignaturePage").ScrollToVerticalOffset(357);Example("trust060",1120,720);
            Get<ScrollViewer>("SignaturePage").ScrollToEnd();Example("updates060",1120,720);
        }
    }
}
