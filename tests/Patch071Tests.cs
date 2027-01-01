using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;

namespace ChengDun {
    public sealed partial class Shell {
        internal static void Patch071(Action<bool,string> ok) {
            string root=Path.GetFullPath(Path.Combine("build","checks071-"+Guid.NewGuid().ToString("N")));
            var files=new InsightFiles(root);
            try{
                using(var s=new Shell()){
                    s.insightFiles=files;s.dayLock=files.Writer();s.testConfirm=t=>true;
                    s.Visit(11);s.RefreshIntelligence();
                    s.Get<TextBox>("McpConfig").Text=ClientConfig(@"C:\Examples\ChengDun");
                    s.CheckCoverage071(ok);
                    s.CheckDays071(ok);
                    s.CheckMap071(ok);
                    s.CheckQueries071(ok);
                }
            }finally{if(Directory.Exists(root))Directory.Delete(root,true);}
        }
        void CheckCoverage071(Action<bool,string> ok) {
            var peers=new List<Peer>();
            var reads=new Dictionary<string,int>();
            var now=DateTime.UtcNow;
            var sample=new CaptureSample{WatchedPath=@"C:\Examples\家庭"};
            CountActivity(peers,reads,sample);
            var d=insights.Day(DateTime.Today);
            ok(!insights.Enhanced && !insights.DirectoryEnabled && d.Enhanced==0 && d.DirectorySamples==0,
                "071 waiting for first active sample is not enhanced coverage");
            sample.Session=1;
            sample.Signals=new[]{new Signal{Pid=55,At=now,Category="指定目录"}};
            coverage.Process(detector,now,peers,new Dictionary<int,Peer>{{55,new Peer{Pid=55}}},sample,default(DateTime),"",reads);
            CountActivity(peers,reads,sample);
            ok(d.Enhanced==1 && d.DirectorySamples==1 && d.Unattributed==1 && d.ReadCount()==1 &&
               reads.Count==0 && coverage.HasGaps,"071 unknown read counted once without invented program");
            Get<CheckBox>("ReadToast").IsChecked=true;
            reads[Personal]=1;
            sample.UnattributedReads=0;
            int page;bool urgent;
            CountActivity(peers,reads,sample);
            ok(batch.Take(now,false,0,out page,out urgent)!=null && page==11,"071 first folder notification");
            sample.WatchedPath=@"C:\Examples\财务";
            CountActivity(peers,reads,sample);
            ok(batch.Take(now.AddMinutes(1),false,0,out page,out urgent)!=null && page==11,"071 changed folder notifies separately");
            sample.WatchedPath=@"c:\examples\家庭\";
            CountActivity(peers,reads,sample);
            string report=insights.Query("get_privacy_access","sync.exe",1);
            ok(batch.Take(now.AddMinutes(2),false,0,out page,out urgent)==null &&
                d.Apps.Single().Folders.Count==2 && d.Apps.Single().Folders[0].Reads==2 &&
                !report.Contains("家庭") && !report.Contains("财务") && report.Contains("Folders"),
                "071 repeat read grouped by folder id, paths redacted");
        }
        void CheckDays071(Action<bool,string> ok){
            ok(IsBlue(" 蓝色。") && IsBlue("Blue") && !IsBlue("不是蓝色，是红色。") && !IsBlue("not blue"),"071 false vision answer rejected");
            var model=Get<ComboBox>("ModelId");
            ApplyModelList(model,new[]{"embedding","vision-demo"},"vision-demo");
            ok(model.Text=="vision-demo","071 model list keeps selection");
            ApplyModelList(model,new[]{"embedding"},"custom");
            ok(model.Text=="custom","071 model list keeps custom input");
            ok(new[]{401,403,404,429}.Select(PrivateModel.ServiceError).Distinct().Count()==4,"071 distinct authentication, permission, path and quota errors");
            var today=DateTime.Today;
            var yesterday=today.AddDays(-1);
            var archive=new Insights();
            archive.Day(yesterday).Samples=33;
            archive.Day(today).Samples=67;
            archive.Day(yesterday);
            insightFiles.Write("days",archive.Days);
            var saved=insightFiles.Read<List<EvidenceDay>>("days");
            ok(saved.Count==2 && saved[1].Samples==67 && saved[0].Samples==33,"071 earlier clock preserves later archive after reopen");
            archive.Day(today.AddDays(6));
            ok(archive.Days.Count==2 && archive.Days[0].Date==Insights.DayKey(today),"071 normal calendar resumes seven day cleanup");
            insights=new Insights{Days=saved};
            RefreshIntelligence();
            var d=insights.Day(today);
            var pick=Get<ComboBox>("DayPick");
            pick.SelectedIndex=1;
            SetDayAdvice(d,"仅今日模拟解读");
            ok(!Get<TextBlock>("DayAdvice").Text.Contains("仅今日"),"071 delayed AI response cannot replace another day's advice");
            pick.SelectedIndex=0;
            ok(Get<TextBlock>("DayAdvice").Text.Contains("仅今日") && !InsightFiles.Json(insights).Contains("仅今日"),
                "071 day-specific AI text never enters archive or MCP");
            for(int i=0;i<512;i++)insights.App(d,@"C:\Examples\app"+i+".exe");
            CountAlert(new Notice{ProgramPath=Office,Level="优先核实",Title="敏感路径读取后外发"});
            ok(d.AlertCount()==1 && d.UrgentCount()==1 && insights.Query("get_alerts","sync.exe",1).Contains("sync.exe"),
                "071 program 513 retains urgent alert");
            for(int i=0;i<128;i++)insights.App(d,@"C:\Examples\extra"+i+".exe",true);
            CountAlert(new Notice{ProgramPath=Personal,Level="优先核实",Title="敏感路径读取后外发"});
            string facts=DayPromptFacts(d);
            ok(d.AlertCount()==2 && d.UrgentCount()==2 && d.MissingUrgent==1 && d.Limited &&
                facts.Contains("\"urgent\":2") && insights.Query("get_daily_report","",1).Contains("\"urgent\":2"),
                "071 summary, AI and MCP still count urgency when reserve is exhausted");
            ok(insights.Query("list_apps","",1).Contains("\"truncated\":true"),"071 truncated list has explicit flag");
            Get<TabControl>("PrivacyTabs").SelectedIndex=1;
            RefreshIntelligence();Example("071-capacity",1120,720);
        }
        void CheckMap071(Action<bool,string> ok){
            mapRoot=@"C:\Examples\资料";
            map=Enumerable.Range(0,31).Select(i=>new Candidate{
                Source=new PrivacyItem{Path=Path.Combine(mapRoot,i.ToString(),"demo.pdf"),Kind="普通文件"},
                Kind="普通文件",FolderLabel="普通文件"}).ToArray();
            map[30].Kind="身份证件";map[30].Reason="手动确认";
            var groups=ReviewGroups(map);
            ok(groups.Length==30 && groups[0][0]==map[30] && FolderFacts(groups).Contains("身份证件"),
                "071 corrected document reaches AI ahead of ordinary folders");
            var fence=new string((char)96,3);
            ok(FolderLabels(fence+"json\n[\"财务资料\"]\n"+fence,1)[0]=="财务资料","071 fenced JSON accepted");
            bool rejected=false;
            try{FolderLabels(fence+"json\n[\"财务资料\"]\n"+fence+"extra",1);}catch(InvalidDataException){rejected=true;}
            ok(rejected,"071 extra instructions outside JSON rejected");
            insights.MapLimited=true;insights.Health="合成体检";
            insights.MapScannedUtc=DateTime.UtcNow.ToString("o");
            ShowMap();
            ok(Get<TextBlock>("MapStats").Text.Contains("不完整") && insights.Query("get_privacy_summary","",1).Contains("\"MapLimited\":true"),
                "071 partial map warns locally and through MCP");
            InvokeTestButton("EraseDays");
            ok(insights.Health=="合成体检" && insights.Categories["身份证件"]==1 &&
                insights.Days.Single().Samples==0 && insightFiles.Read<List<EvidenceDay>>("days")==null,
                "071 clearing reports preserves health and map");
        }
        void CheckQueries071(Action<bool,string> ok){
            var d=insights.Day(DateTime.Today);
            insights.App(d,@"C:\Examples\C++.exe").Reads=5;
            insights.App(d,@"C:\Examples\C.exe");
            ok(insights.Query("get_privacy_access","C++.exe",1).Contains("\"Reads\":5") &&
                !insights.Query("get_privacy_access","C.exe",1).Contains("\"Reads\":5"),"071 punctuation preserved in executable names");
            d.Apps.Add(new ProgramDay{Id="OLD",App="C.exe",Reads=4});
            ok(insights.Query("get_privacy_access","OLD",1).Contains("\"Reads\":4") &&
                !insights.Query("get_privacy_access","C.exe",1).Contains("\"Reads\":4"),
                "071 ambiguous legacy label only matches by id");
            bool refused=false;
            try{insights.Query("get_security_summary","C.exe",1);}catch(ArgumentException){refused=true;}
            ok(refused,"071 global tool refuses misleading app filter");
            Publish();
            using(var gate=new Barrier(6)){
                var queries=Enumerable.Range(0,6).Select(n=>Task.Factory.StartNew(()=>{
                    if(!gate.SignalAndWait(5000))return false;
                    return Insights.Serve(insightFiles,"get_app_activity","C++.exe",1).Contains("C++.exe");
                },TaskCreationOptions.LongRunning)).ToArray();
                Task.WaitAll(queries);
                ok(queries.All(q=>q.Result) && insightFiles.Read<List<string>>("operations").Count(x=>x.EndsWith("get_app_activity"))==6,
                    "071 six concurrent clients return results and all are audited");
            }
        }
    }
}
