using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace ChengDun {
    public sealed partial class Shell {
        static Notice PatchNotice(string path,bool urgent,int minutes) {
            return new Notice {Program="sync.exe",ProgramPath=path,When=DateTime.UtcNow.AddMinutes(-minutes),
                Level=urgent?"优先核实":"关注",Title=urgent?"敏感路径读取后外发":"同时连接较多公网地址",
                Started=DateTime.UtcNow.AddHours(-1),Evidence="示例记录 · 请结合程序路径核对当时活动。",
                Advice="请核对是否正在进行备份。"};
        }
        internal static void CheckPatch051(Action<bool,string> ok) {
            string root=Path.GetFullPath(Path.Combine("build","patch051-"+Guid.NewGuid().ToString("N")));
            string dir=Path.Combine(root,"ChengDun"),file=Path.Combine(dir,"history-v1.bin");
            var now=DateTime.UtcNow;
            var depths=ProgramReview.Build(null,new[]{PatchNotice(@"C:\bin\sync.exe",false,0),
                PatchNotice(@"D:\Data\bin\sync.exe",false,0)},null,null);
            ok(depths[0].Folder==@"C:\bin" && depths[1].Folder==@"Data\bin","unequal path depths expand only through the first differing segment");
            var model=new NetworkBaseline();
            var peer=SamplePeer(Office,"8.8.8.8");
            model.Observe(new[]{peer},now);model.SetBaseline(Office);
            var t=new Timeline();
            for(int i=0;i<500;i++)t.Add(now.AddHours(2).AddSeconds(i),"联网","校时前记录 "+i,"示例数据");
            using(var v=new HistoryVault(root))v.Save(t,model,30,true,now.AddHours(3));
            using(var s=new Shell()) {
                s.LoadHistory(root);
                s.Record("监测","开始本次会话","模拟校时");
                s.Display(new List<Peer>(),new[]{PatchNotice(Office,true,0)});
                s.Visit(8);s.Get<ComboBox>("TimelineKind").SelectedItem="提醒";
                ok(s.timeline.Count==500 && s.timeline.Filter(null,null).Count(x=>!x.Prior)==2 &&
                    s.SelectedEntry.Original!=null && s.timeline.FutureDates,"clock rollback retains recent arrivals and marks future history");
                s.Example("clock051",1120,720);
                ok(s.SaveHistory(false),"clock rollback saves on periodic tick");
            }
            using(var s=new Shell()){
                s.LoadHistory(root);s.Visit(8);
                s.Get<ComboBox>("TimelineKind").SelectedItem="提醒";
                ok(s.SelectedEntry.Prior && s.SelectedEntry.Detail.Contains("备份") &&
                    s.alerts.Length==0 && s.Get<Button>("OpenNotice").Visibility==Visibility.Collapsed,
                    "historical advice retained as text without replay");
                s.Example("advice051",1120,720);
                s.Visit(9);
                ok(s.SelectedProgram.HistoryOnly && s.SelectedProgram.StatusLabel=="仅历史基线","restored only path labelled");
                s.Example("restored051");
                s.Display(new List<Peer>{peer},new Notice[0]);
                ok(!s.SelectedProgram.HistoryOnly && s.SelectedProgram.Priority=="观察中","first sample clears history-only status");
                s.Visit(10);s.Get<ComboBox>("HistoryDays").SelectedIndex=0;
                s.Get<CheckBox>("KeepBaseline").IsChecked=false;
                string question=null;s.testConfirm=title=>{question=title;return false;};
                s.InvokeTestButton("SaveOptions");
                ok(question=="关闭并删除本地记录" && s.Get<ComboBox>("HistoryDays").SelectedIndex==2 &&
                    s.Get<CheckBox>("KeepBaseline").IsChecked==true && s.historyDays==30 && s.keepBaseline,
                    "cancel disable restores both selectors and actual policy");
                s.Example("cancel051",1120,720);
                using(var held=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read)){
                    s.Get<ComboBox>("HistoryDays").SelectedIndex=0;
                    s.Get<CheckBox>("KeepBaseline").IsChecked=false;
                    s.testConfirm=title=>true;s.InvokeTestButton("SaveOptions");
                    ok(s.Saving && s.Get<ComboBox>("HistoryDays").SelectedIndex==2 &&
                        s.Get<CheckBox>("KeepBaseline").IsChecked==true,"failed deletion also restores effective policy");
                }
                s.Record("DNS","网卡 DNS 地址发生变化",Timeline.DnsChangeDetail("演示网卡",new[]{"1.1.1.1"},new[]{"9.9.9.9"}));
                ok(s.SaveHistory(false),"periodic save retries with prior settings");
            }
            using(var s=new Shell()){
                using(var held=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.None)){
                    s.LoadHistory(root);s.Visit(10);
                    ok(s.historyBlocked && !s.Get<Button>("DeleteHistory").IsEnabled &&
                        s.Get<Button>("RetryHistory").Visibility==Visibility.Visible &&
                        !s.Get<TextBlock>("HistoryState").Text.Contains("删除"),"transient file lock offers retry without deletion");
                    s.InvokeTestButton("RetryHistory");
                    ok(s.historyBlocked && !s.Saving,"retry while busy remains memory only");
                    s.Example("busy051",1120,720);
                }
                s.Record("监测","临时会话","保留本次记录");
                s.Display(new List<Peer>{peer,SamplePeer(Personal,"1.1.1.1"),SamplePeer(Office,"9.9.9.9")},new Notice[0]);
                s.baseline.SetBaseline(Personal);
                s.InvokeTestButton("RetryHistory");
                ok(!s.historyBlocked && s.historyDays==30 && s.keepBaseline && s.timeline.Count==500 &&
                    s.timeline.Filter("监测","临时会话").Length==1,"retry merges session into full history");
                ok(s.baseline.Accepted.Length==2 && s.baseline.Rows.All(x=>x.Samples==1) &&
                    s.baseline.Rows.Single(x=>x.Address=="9.9.9.9").State=="新对端","retry combines confirmations and compares observed peers");
                s.Example("retry051",1120,720);
                s.Visit(8);s.Get<ComboBox>("TimelineKind").SelectedItem="DNS";s.Get<CheckBox>("PriorOnly").IsChecked=true;
                ok(s.SelectedEntry.Detail.Contains("1.1.1.1") && s.SelectedEntry.Detail.Contains("9.9.9.9"),"DNS old and new addresses retained with history enabled");
                s.Example("dns051",1120,720);
            }
            using(var v=new HistoryVault(root)){
                var saved=v.Open(now);
                ok(saved.Events.Any(e=>e.Title=="临时会话") && saved.Baseline.Count==2 &&
                    saved.Events.Any(e=>e.Category=="提醒"),"retry and repeated saves preserve recent events");
                v.Delete();
            }
            var big=NetworkBaseline.Restore(Enumerable.Range(0,4096).Select(i=>SamplePeer(Office,"11.1."+(i/256)+"."+(i%256))));
            var more=new NetworkBaseline();
            more.Observe(new[]{SamplePeer(Personal,"1.1.1.1")},now);more.SetBaseline(Personal);
            ok(!big.MergeSession(more) && big.Accepted.Length==4096,"retry refuses oversized set of confirmations");
            using(var s=new Shell()){
                s.baseline=big;s.UpdateBaseBadge();s.Visit(9);
                s.Get<CheckBox>("FocusPrograms").IsChecked=true;
                ok(s.SelectedProgram==null,"history only excluded from focus");
                s.Display(new List<Peer>{SamplePeer(Office,"9.9.9.9")},new Notice[0]);
                var focus=s.Get<DataGrid>("ProgramGrid");
                ok(focus.Items.Count==1 && s.SelectedProgram==null,"returning capacity result remains unselected until chosen");
                focus.SelectedIndex=0;
                ok(s.SelectedProgram.Incomplete && s.SelectedProgram.NewLabel=="未比较" &&
                    s.SelectedProgram.Priority=="建议核对" && !s.SelectedProgram.Reason.Contains("暂无") &&
                    s.Get<TextBlock>("ProgramDetail").Text.Contains("比较不完整"),"capacity gap visible in focus without false zero");
                s.Example("full051",1120,720);
                s.Display(new List<Peer>{SamplePeer(Personal,"1.1.1.1")},new Notice[0]);
                ok(s.Get<DataGrid>("ProgramGrid").Items.Count==2 && big.Count==4096,"overflow-only path shown without evicting any baseline");
            }
            using(var s=new Shell()){
                string x=@"C:\Examples\Office\bin\sync.exe",y=@"C:\Examples\Personal\bin\sync.exe";
                var peers=new List<Peer>{SamplePeer(x,"8.8.8.8"),SamplePeer(y,"1.1.1.1",202)};
                s.Display(peers,new Notice[0]);s.baseline.SetBaseline(x);s.Visit(9);
                var rows=s.Get<DataGrid>("ProgramGrid").Items.Cast<ProgramReview>().ToArray();
                ok(rows[0].Folder==@"Office\bin" && rows[1].Folder==@"Personal\bin","program grid disambiguates equal file and folder names");
                s.Example("names051");
                var urgent=PatchNotice(x,true,8);var latest=PatchNotice(x,false,3);var other=PatchNotice(y,true,1);
                s.Get<TextBox>("ProgramSearch").Text="sync";
                peers.Add(SamplePeer(x,"9.9.9.9"));
                s.Display(peers,new[]{other,latest,urgent});
                ok(s.SelectedProgram.Path==x && s.SelectedProgram.NewCount==1 && s.SelectedProgram.Alerts==2 &&
                    s.Get<Button>("ProgramAlerts").IsEnabled && s.Get<TextBox>("ProgramSearch").Text=="sync" &&
                    s.SelectedProgram.Priority=="优先核实","new arrivals refresh selection, grade, links and counts without resetting query");
                var grid=s.Get<DataGrid>("ProgramGrid");
                grid.SelectedIndex=1;grid.SelectedIndex=0;
                ok(s.SelectedProgram.Path==x && s.Get<TextBlock>("ProgramDetail").Text.Contains(latest.Title) &&
                    !s.Get<TextBlock>("ProgramDetail").Text.Contains("暂无提醒"),"reselecting a program uses the refreshed snapshot");
                s.Example("program051");
                s.InvokeTestButton("ProgramUrgent");
                ok(s.Page==2 && s.Get<DataGrid>("Events").SelectedItem==urgent,"priority link matches exact path and skips newer ordinary alert");
                s.Example("urgent051",1120,720);
                s.Visit(9);s.InvokeTestButton("ProgramAlerts");
                ok(s.Get<DataGrid>("Events").SelectedItem==latest,"recent link still opens latest for exact path");
                s.Visit(9);s.Display(peers,new[]{latest});
                ok(s.SelectedProgram.Urgent==0 && s.Get<Button>("ProgramUrgent").Visibility==Visibility.Collapsed &&
                    s.Get<Button>("ProgramAlerts").IsEnabled,"expiry of priority alert removes priority action");
            }
            Directory.Delete(dir);Directory.Delete(root);
        }
    }
}
