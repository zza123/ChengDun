using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;

namespace ChengDun {
    public sealed partial class Shell {
        internal static void EvidenceTests(Action<bool,string> ok){
            string root=Path.GetFullPath(Path.Combine("build","evidence-"+Guid.NewGuid().ToString("N")));
            var files=new InsightFiles(root);
            try{
                using(var s=new Shell()){
                    s.insightFiles=files;s.dayLock=files.Writer();
                    s.ReplayEvidence(ok);
                }
                CheckLegacyEvidence(ok);
                using(var capture=new Capture()){
                    var t=DateTime.UtcNow.Date;
                    capture.RecordRead(100,"浏览器数据路径",t);
                    capture.RecordRead(100,"指定目录",t.AddMilliseconds(900));
                    capture.RecordRead(100,"指定目录",t.AddMilliseconds(200));
                    capture.RecordRead(101,"指定目录",t.AddMilliseconds(300));
                    capture.RecordRead(100,"指定目录",t.AddSeconds(1));
                    var batch=capture.Drain();
                    ok(batch.Length==4 && batch.Count(a=>a.Category=="指定目录")==3 &&
                        batch.Any(a=>a.At==t.AddMilliseconds(200)) && !batch.Any(a=>a.At==t.AddMilliseconds(900)),
                        "080 independent read categories per PID and second keep earliest matching signal");
                }
            }finally{if(Directory.Exists(root))Directory.Delete(root,true);}
        }
        void ReplayEvidence(Action<bool,string> ok){
            const string folder=@"C:\Examples\PrivatePhotos";
            var now=DateTime.UtcNow.AddSeconds(-12);
            var src=SamplePeer(Office,"8.8.8.8");
            var ids=new Dictionary<int,Peer>{{src.Pid,src}};
            var peers=new List<Peer>{SamplePeer(Personal,"1.1.1.1",202)};
            src.Start=now.AddMinutes(-4);
            var reads=new Dictionary<string,int>();
            var sample=new CaptureSample{Session=2,WatchedPath=folder,Signals=new[]{
                new Signal{Pid=src.Pid,Category="指定目录",At=now.AddSeconds(-10)},
                new Signal{Pid=src.Pid,Transport="TCP",At=now.AddSeconds(-6),Address="8.8.8.8",Port=443,Bytes=100000},
                new Signal{Pid=src.Pid,Transport="UDP",At=now,Address="1.1.1.1",Port=8443,Bytes=2500000}}};
            coverage.Process(detector,now,peers,ids,sample,default(DateTime),"",reads);
            CountActivity(peers,reads,sample);
            Display(peers,detector.Notices);
            var day=insights.Day(DateTime.Today);
            day.First=now.ToLocalTime().ToString("HH:mm:ss");
            var app=day.Apps.Single(x=>x.Id==Insights.Tag(Office));
            var other=day.Apps.Single(x=>x.Id==Insights.Tag(Personal));
            ok(day.Transfers.Count==2 && app.Related==2 && other.Related==0,"080 only the reading program receives two transfer records");
            var first=day.Transfers.First();var last=day.Transfers.Last();
            ok(first.DelayMs==4000 && last.DelayMs==10000 && last.Bytes==2500000 && first.Bytes==100000 &&
                first.Target!=last.Target && last.Protocol=="UDP" && first.Folder==app.Folders.Single().Folder,
                "080 end-to-end detector preserves timings, exact window sizes, targets and watched scope");
            var next=new CaptureSample{Session=2,WatchedPath=folder,Lost=3};
            coverage.Process(detector,now.AddSeconds(12),new List<Peer>(),ids,next,default(DateTime),@"C:\private\raw_error");
            ShowCoverage(coverage.Details,true);ShowCoverage(coverage.Details,true);
            CountActivity(peers,new Dictionary<string,int>(),next);
            ok(day.Gaps==1 && day.GapRecords.Single().IntervalSeconds==12 && day.GapRecords[0].Reason.Contains("ETW 丢失 3"),
                "080 gap recorded once with interval and known cause");
            Visit(2);
            Get<DataGrid>("Events").SelectedItem=alerts.First(n=>n.Transfer.Address=="8.8.8.8");
            InvokeTestButton("NoticeEvidence");
            ok(Page==11 && Get<TabItem>("EvidenceTab").IsSelected && SelectedEvidenceApp==app &&
                Get<TextBlock>("TransferDetail").Text.Contains("8.8.8.8:443"),"080 notice navigates to its original transfer rather than newest");
            InvokeTestButton("EvidenceNotice");
            ok(Page==2 && (Get<DataGrid>("Events").SelectedItem as Notice).Transfer.Address=="8.8.8.8",
                "080 reverse navigation opens exact original notice and its local hints");
            InvokeTestButton("NoticeEvidence");
            RefreshIntelligence();
            ok(Get<TextBlock>("TransferDetail").Text.Contains("8.8.8.8:443") && Get<TextBlock>("EvidenceGaps").Text.Contains("12 秒"),
                "080 refresh keeps selected target and shows a sampling gap");
            Get<DataGrid>("EvidenceGrid").SelectedIndex=0;
            ok(Get<TextBlock>("TransferDetail").Text.Contains("1.1.1.1:8443"),"080 target switch shows exact port locally");
            ok(Get<TextBlock>("TransferDetail").Text.Contains(folder) && Get<TextBlock>("EvidenceFolders").Text.Contains(folder),
                "080 local evidence resolves the current session folder without writing its name to history");
            Example("080-evidence",1120,810);Example("080-compact");
            Get<ScrollViewer>("ProgramEvidenceScroll").ScrollToEnd();Example("080-gaps",1120,720);
            Visit(9);Get<TextBox>("ProgramSearch").Text=Personal;
            InvokeTestButton("ProgramEvidence");
            ok(SelectedEvidenceApp==other && Get<DataGrid>("EvidenceGrid").Items.Count==0 &&
                !Get<TextBlock>("TransferDetail").Text.Contains("8443"),"080 same-name program jump cannot borrow peer details");
            Get<TabControl>("PrivacyTabs").SelectedIndex=1;
            Get<DataGrid>("DayApps").SelectedItem=app;
            InvokeTestButton("DayEvidence");
            ok(SelectedEvidenceApp==app && Get<DataGrid>("EvidenceGrid").Items.Count==2,"080 day page jumps by Id");
            var yesterday=insights.Day(DateTime.Today.AddDays(-1));
            insights.App(yesterday,Personal);RefreshIntelligence();
            Get<ComboBox>("EvidenceDayPick").SelectedItem=yesterday.Date;
            ok(SelectedEvidenceApp==null && !Get<Button>("ExplainApp").IsEnabled &&
                Get<TextBlock>("EvidenceMetrics").Text.Contains(app.Id),"080 missing day does not fall through to identically named app");
            Get<ComboBox>("EvidenceDayPick").SelectedItem=day.Date;
            ok(SelectedEvidenceApp==app && Get<Button>("ExplainApp").IsEnabled,"080 selected Id restored on matching day");
            var request=ProgramPrompt(day,app);
            ok(request.Contains("2500000") && request.Contains("\"distinctKnownTargets\":2") &&
                !new[]{"sync",app.Id,first.Folder,first.Target,"8.8.8.8",day.Date,day.First,"Examples"}.Any(request.Contains),
                "080 app model input contains only aggregate statistics");
            Get<TextBox>("ModelUrl").Text="https://model.example.com/v1";
            Get<ComboBox>("ModelId").Text="sample-model";
            bool asked=false;testConfirm=title=>{asked=true;return false;};
            InvokeTestButton("ExplainApp");
            ok(asked && currentJob==null && insightFiles.Read<List<string>>("operations")==null,"080 cancelling app interpretation makes no request");
            app.Interpretation="Temporary answer";app.InterpretedSamples=day.Samples;
            RefreshEvidence();
            ok(Get<TextBlock>("AppInterpretation").Text.Contains("Temporary answer"),"080 interpretation is tied to selected app");
            OpenEvidence(other.Id,day.Date);
            ok(!Get<TextBlock>("AppInterpretation").Text.Contains("Temporary answer"),"080 model advice is not shared with a namesake");
            PersistDays();
            var saved=insightFiles.Read<List<EvidenceDay>>("days");
            var savedToday=saved.Single(d=>d.Date==day.Date);
            var archive=InsightFiles.Json(saved);
            ok(savedToday.Transfers.Count==2 && savedToday.GapRecords.Count==1 &&
                !new[]{"Examples","8.8.8.8","1.1.1.1","PrivatePhotos","raw_error","Temporary answer","\"Port\":"}.Any(archive.Contains),
                "080 encrypted report roundtrip excludes raw peer, paths, advice and error text");
            ok(Line(savedToday.Transfers.Last()).Destination.Contains(last.Target),"080 restored history cannot recover local addresses");
            testConfirm=title=>true;ToggleShare();
            var both=Insights.Serve(insightFiles,"get_app_evidence","sync.exe",1);
            ok(both.Contains("\"distinctPrograms\":2") && both.Contains(first.Target) && both.Contains("2500000") &&
                both.Contains("ETW 丢失") && !both.Contains("8.8.8.8") && !both.Contains("Examples") && !both.Contains("Temporary answer"),
                "080 shared evidence distinguishes same-name apps, anonymous destinations and system gaps");
            var single=Insights.Serve(insightFiles,"get_app_evidence",other.Id,1);
            ok(!single.Contains(first.Target) && !single.Contains(app.Id) && single.Contains("\"transfers\":[]") &&
                single.Contains("ETW 丢失"),"080 exact app filter isolates evidence while retaining machine gaps");
            using(var gate=new Barrier(6)){
                var clients=Enumerable.Range(0,6).Select(i=>Task.Factory.StartNew(()=>{
                    int passed=0;
                    for(int round=0;round<10;round++){
                        if(!gate.SignalAndWait(8000))return -1;
                        var call=InsightFiles.Json(new{jsonrpc="2.0",id=round,method="tools/call",
                            @params=new{name="get_app_evidence",arguments=new{app=i%2==0?app.Id:other.Id,days=1}}});
                        using(var output=new StringWriter()){
                            int code=LocalMcp.Run(new StringReader(call),output,(tool,name,days)=>Insights.Serve(insightFiles,tool,name,days));
                            string reply=output.ToString();
                            if(code==0 && reply.Contains("systemGaps") && reply.Contains(first.Target)==(i%2==0) &&
                                !reply.Contains("8.8.8.8") && !reply.Contains("Examples"))passed++;
                        }
                    }
                    return passed;
                },TaskCreationOptions.LongRunning)).ToArray();
                Task.WaitAll(clients);
                ok(clients.All(c=>c.Result==10) && insightFiles.Read<List<string>>("operations").Count(x=>x.EndsWith("get_app_evidence"))==62,
                    "080 six simultaneous MCP clients return 60/60 isolated results, every call audited");
            }
            ToggleShare();
            OpenEvidence(app.Id,day.Date);
            var kept=alerts;
            alerts=new Notice[0];ShowTransfer();
            ok(!Get<Button>("EvidenceNotice").IsEnabled && CurrentNotice()==null,"080 expired notification cannot redirect to a different alert");
            alerts=kept;
            var group=coverage.TargetGroup;
            coverage.Process(detector,now,new List<Peer>(),ids,new CaptureSample(),default(DateTime),"");
            ok(group!=coverage.TargetGroup && coverage.Latest.Reason.Contains("回退") && coverage.Latest.IntervalSeconds==null,
                "080 target group rotates on clock reversal without a negative interval");
            for(int i=0;i<121;i++)SaveTransfer(day,app,alerts.First());
            for(int i=0;i<61;i++)CountGap();
            ok(day.DroppedTransfers==3 && day.Transfers.Count==120 && day.GapRecords.Count==60 &&
                insights.Query("get_app_evidence",app.Id,1).Contains("\"truncated\":true"),
                "080 independently bounded transfers and gaps report eviction and clipping");
            RefreshEvidence();RefreshEvidence();
            ok(Get<DataGrid>("EvidenceGrid").SelectedItem==null && !Get<Button>("EvidenceNotice").IsEnabled,
                "080 evicted selection stays empty across consecutive refreshes");
            InvokeTestButton("EraseDays");
            ok(SelectedEvidenceApp==null && evidenceId==null && Get<DataGrid>("EvidenceGrid").Items.Count==0 &&
                Get<TextBlock>("EvidenceGaps").Text=="" && insightFiles.Read<List<EvidenceDay>>("days")==null,
                "080 clearing reports clears evidence controls and selection");
        }
        static void CheckLegacyEvidence(Action<bool,string> ok){
            var d=new JavaScriptSerializer().Deserialize<EvidenceDay>("{\"Gaps\":1,\"GapTimes\":[\"09:00:00\"],\"Samples\":2}");
            d.Date=Insights.DayKey(DateTime.Today);
            var data=new Insights();data.Days.Add(d);
            var app=data.App(d,Office);
            d.AddEvidence(app,"历史提醒");
            var result=data.Query("get_app_evidence",app.Id,1);
            ok(result.Contains("历史提醒") && result.Contains("\"transfers\":[]") && result.Contains("\"truncated\":true") &&
                data.Query("get_monitoring_gaps","",1).Contains("09:00:00"),"080 071 report readable without inventing missing transfer or gap causes");
            var prior=data.Day(DateTime.Today.AddDays(-1));
            var legacy=data.App(prior,Office);legacy.ExactName=false;prior.AddEvidence(legacy,"旧事件");
            ok(!data.Query("get_event_evidence","sync.exe",2).Contains("旧事件") && data.Query("get_app_evidence",app.Id,2).Contains("旧事件"),
                "080 name filters cannot import legacy rows via a different day");
            bool refused=false;
            try{data.Query("get_app_evidence","",1);}catch(ArgumentException){refused=true;}
            ok(refused,"080 evidence handler also enforces mandatory app");
        }
    }
}
