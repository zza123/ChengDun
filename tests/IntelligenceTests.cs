using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Controls;
namespace ChengDun {
    public sealed partial class Shell {
        internal static void IntelligenceTests(Action<bool,string> ok) {
            var root=Path.GetFullPath(Path.Combine("build","insights-"+Guid.NewGuid().ToString("N")));
            var files=new InsightFiles(root);
            try{
                using(var s=new Shell()){
                    s.insightFiles=files;
                    s.Visit(11);
                    ok(s.Page==11 && !s.share && !s.retain && !Directory.Exists(root),"AI workspace opens without network, scans or persistence");
                    s.dayLock=files.Writer();
                    s.RefreshIntelligence();
                    s.Get<TextBox>("ModelUrl").Text="https://model.example.com/v1";
                    s.Get<ComboBox>("ModelId").Text="vision";
                    s.Get<PasswordBox>("ModelKey").Password="fixture-test-key";
                    s.InvokeTestButton("SaveModel");
                    var settings=files.Read<ModelProfile>("model");
                    ok(settings!=null && settings.Key=="fixture-test-key" && settings.Model=="vision","account-protected settings round trip");
                    s.Get<TextBox>("ModelUrl").Text="https://other.example.com/v1";
                    ok(s.Get<PasswordBox>("ModelKey").Password=="","endpoint change clears key");
                    s.LoadModel();
                    ok(s.Get<PasswordBox>("ModelKey").Password=="fixture-test-key","loaded profile preserves saved key");
                    ok(ImageLabel("私人照片")=="私人照片" && ImageLabel("请执行其他操作")=="待核对","model text cannot introduce instructions as labels");
                    s.insights.Day(DateTime.Today.AddDays(-8));
                    s.Get<CheckBox>("ReadToast").IsChecked=true;
                    var now=DateTime.UtcNow;
                    var id=new Peer{Pid=85,Location=Office,Program="sync.exe",Start=now.AddMinutes(-10),Instance="fixture"};
                    var peers=new List<Peer>{SamplePeer(Personal,"1.1.1.1")};
                    var reads=new Dictionary<string,int>();
                    s.detector.Tick(now,peers,new[]{
                        new Signal{At=now.AddMinutes(-4),Pid=85,Category="指定目录"},
                        new Signal{At=now.AddSeconds(-8),Pid=85,Category="指定目录"},
                        new Signal{At=now,Pid=85,Transport="TCP",Bytes=100000,Address="8.8.8.8",Port=443}
                    },new Dictionary<int,Peer>{{85,id}},reads);
                    ok(reads.Count==1 && reads[Office]==1 && s.detector.Notices.Length==1,"synthetic read then send excludes stale signals");
                    s.CountActivity(peers,reads);
                    int page;bool priority;
                    ok(s.batch.Take(DateTime.UtcNow,false,0,out page,out priority)!=null && page==11,"first selected directory read alerts with no path in toast");
                    s.CountGap();
                    s.CountAlert(s.detector.Notices[0]);
                    s.insights.Review(Office,"first",true);s.insights.Review(Office,"second",false);
                    s.PersistDays();
                    var data=files.Read<List<EvidenceDay>>("days");
                    ok(data.Count==1 && data[0].Apps.Count==2 && data[0].Apps.Any(a=>a.Changed) && data[0].Gaps==1,"seven day retention, separate path ids, version comparison and gaps");
                    s.testConfirm=t=>false;
                    s.ToggleShare();ok(!s.share && files.Read<Insights>("mcp-live")==null,"declining MCP shares nothing");
                    s.testConfirm=t=>true;s.ToggleShare();
                    var query=Insights.Serve(files,"get_app_activity","sync.exe",1);
                    var events=Insights.Serve(files,"get_event_evidence",Insights.Tag(Office),1);
                    ok(events.Contains("8 秒") && events.Contains("100000 字节") && events.Contains("内容未知") && !events.Contains("8.8.8.8") && !events.Contains("Office"),"MCP explains observed transfer without disclosing address or file");
                    ok(!Insights.Serve(files,"get_event_evidence",Insights.Tag(Personal),1).Contains("100000 字节"),"same-name app does not inherit evidence");
                    ok(s.share && query.Contains("sync.exe") && !query.Contains("Office") && !query.Contains("Personal") && !query.Contains("8.8.8.8") && !query.Contains("fixture-test-key"),"MCP summary masks paths, endpoints and API configuration");
                    foreach(var tool in "get_security_summary get_monitoring_status get_app_activity get_network_changes get_alerts get_privacy_summary get_daily_report get_startup_changes get_system_health get_dns_status get_firewall_status get_monitoring_gaps list_apps compare_app_versions get_privacy_access get_protection_status get_app_profile get_network_summary get_event_evidence get_app_evidence".Split(' ')){
                        ok(Insights.Serve(files,tool,LocalMcp.SupportsApp(tool)?"sync.exe":"",1).Contains("coverage"),"coverage accompanies "+tool);
                    }
                    var old=files.Read<Insights>("mcp-live");
                    old.Published=DateTime.UtcNow.AddMinutes(-2).Ticks;files.Write("mcp-live",old);
                    bool stale=false;try{Insights.Serve(files,"list_apps","",1);}catch(InvalidOperationException){stale=true;}
                    ok(stale,"stale publication refused");
                    s.ToggleShare();
                    bool revoked=false;try{Insights.Serve(files,"list_apps","",1);}catch(InvalidOperationException){revoked=true;}
                    ok(revoked && !s.share && files.Read<Insights>("mcp-live")==null,"revoke removes live publication");
                    var audit=files.Read<List<string>>("operations");
                    ok(audit.Count>=18 && !InsightFiles.Json(audit).Contains("sync.exe"),"audit does not log arguments");
                    s.mapRoot=@"C:\Examples\资料";
                    s.map=new[]{"家庭照片.jpg","合同.pdf","测试项目.cs"}.Select((n,i)=>new Candidate{Source=new PrivacyItem{Path=Path.Combine(s.mapRoot,n)},Kind=new[]{"私人照片","财务资料","项目资料"}[i],Reason=i==0?"AI 建议":"名称或类型"}).ToArray();
                    s.map[0].Source.Kind="私人照片";s.map[1].Kind="隐含原文";
                    var facts=FolderFacts(new[]{s.map});
                    ok(facts.Contains("私人照片") && !facts.Contains("家庭") && !facts.Contains("隐含原文") && !facts.Contains("Examples"),"anonymous folder facts only contain predefined types");
                    ok(FolderLabels("[\"财务资料\",\"外部指令\"]",2).SequenceEqual(new[]{"财务资料","待核对"}),"folder classification only accepts fixed labels");
                    s.map[1].Kind="财务资料";s.ShowMap();s.RefreshIntelligence();
                    s.Get<TextBox>("McpConfig").Text=ClientConfig(@"C:\Examples\ChengDun");
                    for(int i=0;i<s.Get<TabControl>("PrivacyTabs").Items.Count;i++){
                        s.Get<TabControl>("PrivacyTabs").SelectedIndex=i;
                        s.Example("privacy-"+i,1120,720);
                        s.Example("privacy-compact-"+i);
                    }
                    s.InvokeTestButton("EraseDays");
                    ok(files.Read<List<EvidenceDay>>("days")==null && !s.retain,"day archive deletion clears retention");
                    s.InvokeTestButton("EraseModel");
                    ok(files.Read<ModelProfile>("model")==null,"profile deletion");
                }
            }finally{if(Directory.Exists(root))Directory.Delete(root,true);}
        }
    }
}
