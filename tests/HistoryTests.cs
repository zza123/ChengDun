using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;

namespace ChengDun {
    public sealed partial class Shell {
        static bool HistoryRefused(Action action) {
            try{action();return false;} catch(IOException){return true;}
            catch(System.Security.Cryptography.CryptographicException){return true;}
            catch(UnauthorizedAccessException){return true;}
            catch(InvalidDataException){return true;}
        }
        internal static void CheckHistory(Action<bool,string> ok) {
            string root=Path.GetFullPath(Path.Combine("build","history-test-"+Guid.NewGuid().ToString("N")));
            string dir=Path.Combine(root,"ChengDun"),file=Path.Combine(dir,"history-v1.bin");
            var now=DateTime.UtcNow;
            using(var first=new Shell()) {
                first.LoadHistory(root);
                ok(!first.Saving && !Directory.Exists(root),"disabled history creates no files");
                var a=SamplePeer(Office,"8.8.8.8");var b=SamplePeer(Office,"9.9.9.9");
                var other=SamplePeer(Personal,"1.1.1.1",202);
                first.TrackPeers(new List<Peer>{a});
                first.baseline.SetBaseline(Office);
                first.TrackPeers(new List<Peer>{b,other});
                first.timeline.Add(now.AddDays(-10),"签名","expired-test-event","old");
                first.timeline.Add(now.AddMinutes(-5),"基线","已核对同步程序基线",Office);
                first.timeline.Toggle(first.timeline.Filter(null,"已核对同步程序基线").Single());
                first.SaveHistory(true);
                ok(!Directory.Exists(root),"no persistence before opt in");
                ok(first.CommitOptions(30,true) && File.Exists(file),"opt in creates encrypted history in test directory");
                var data=File.ReadAllBytes(file);
                ok(!Encoding.UTF8.GetString(data).Contains(Office) && !Encoding.UTF8.GetString(data).Contains("已核对同步程序基线") &&
                    !Encoding.Unicode.GetString(data).Contains(Office),"encrypted file has no plaintext path or event title");
                using(var conflict=new HistoryVault(root)) {
                    ok(HistoryRefused(()=>conflict.Open(now)) && !conflict.Locked,"second writer cannot acquire archive");
                }
                ok(File.ReadAllBytes(file).SequenceEqual(data),"concurrent open preserves encrypted data");
                var bad=new NetworkBaseline();
                var invalid=SamplePeer("relative.exe","9.9.9.9");
                bad.Observe(new[]{invalid},DateTime.Now);bad.SetBaseline(invalid.Location);
                ok(HistoryRefused(()=>first.vault.Save(first.timeline,bad,7,true,now)) && File.ReadAllBytes(file).SequenceEqual(data),
                    "invalid baseline cannot replace previous snapshot");
                ok(first.CommitOptions(7,true) && first.timeline.Filter(null,"expired-test-event").Length==0,
                    "shorter retention removes expired events");
                ok(!File.Exists(file+".tmp"),"atomic replacement leaves no temporary snapshot");
                first.Visit(10);first.Example("privacy",1120,720);
            }
            using(var second=new Shell()) {
                second.LoadHistory(root);
                ok(!second.historyBlocked && second.historyDays==7 && second.keepBaseline,"preferences reload with current account");
                ok(second.timeline.Filter(null,"已核对同步程序基线").Single().Reviewed &&
                   second.timeline.Filter(null,"expired-test-event").Length==0,"restored review marker and expiration");
                ok(second.alerts.Length==0 && second.timeline.Filter(null,null).All(x=>x.Prior && x.Original==null),
                    "historical data stays out of live alerts");
                ok(second.baseline.Count==1 && second.baseline.Rows[0].Samples==0 && second.baseline.Rows[0].Address=="8.8.8.8",
                    "only manually accepted endpoints restored without sample counts");
                second.Visit(6);
                ok(second.Get<TextBlock>("BaseDetail").Text.Contains("本次尚未观测"),"restored baseline explicitly marked before sampling");
                var a=SamplePeer(Office,"8.8.8.8");
                second.TrackPeers(new List<Peer>{a,SamplePeer(Office,"9.9.9.9")});
                var restored=second.baseline.Rows.Single(x=>x.Address==a.Address);
                ok(restored.Samples==1 && restored.First>=now.ToLocalTime() && restored.State=="基线内",
                    "first new sample sets current timestamps");
                ok(second.baseline.Rows.Single(x=>x.Address=="9.9.9.9").State=="新对端",
                    "unaccepted endpoint still raises deviation in next session");
                second.Visit(8);second.Get<CheckBox>("PriorOnly").IsChecked=true;
                ok(second.Get<DataGrid>("TimelineGrid").Items.Cast<TimelineEntry>().All(e=>e.Prior),"historical timeline filter");
                second.Get<CheckBox>("PriorOnly").IsChecked=false;
                second.Example("history",1120,720);
                ok(second.CommitOptions(0,true) && second.timeline.Filter(null,null,true,true).Length==0,"baseline-only option discards old timeline");
            }
            using(var third=new Shell()) {
                third.LoadHistory(root);
                ok(third.timeline.Count==0 && third.baseline.Count==1 && third.historyDays==0,"baseline-only reload");
                third.Record("体检","session-only-example","模拟检查");
                ok(third.CommitOptions(7,false),"switch to timeline-only storage");
            }
            using(var fourth=new Shell()) {
                fourth.LoadHistory(root);
                ok(fourth.timeline.Count==1 && fourth.baseline.Count==0 && !fourth.keepBaseline,"timeline-only reload");
                fourth.timeline.Clear();ok(fourth.SaveHistory(true),"explicit timeline clear saves immediately");
            }
            using(var vault=new HistoryVault(root)) {
                ok(vault.Open(now).Events.Length==0,"cleared history not resurrected");
                var longList=new Timeline();
                longList.Add(now.AddDays(-3),"体检","example","test");
                vault.Save(longList,new NetworkBaseline(),7,false,now);
            }
            using(var vault=new HistoryVault(root)) {
                var loaded=vault.Open(now.AddDays(8));
                ok(loaded.Pruned && loaded.Events.Length==0,"expired records removed when reopened after retention");
            }
            var corrupt=new byte[]{1,2,3,4,5};
            File.WriteAllBytes(file,corrupt);
            using(var broken=new Shell()) {
                broken.LoadHistory(root);
                ok(broken.historyBlocked && !broken.Saving && broken.Get<Button>("StorageError").Visibility==Visibility.Visible,
                    "damaged snapshot visible and not loaded");
                ok(!broken.CommitOptions(7,true) && File.ReadAllBytes(file).SequenceEqual(corrupt),"damaged original preserved");
                ok(broken.EraseHistory() && !File.Exists(file) && !broken.historyBlocked,"explicit cleanup clears broken snapshot");
                ok(broken.CommitOptions(7,true) && broken.EraseHistory() && !broken.Saving,"re-enable and disable clears saved data");
            }
            using(var final=new HistoryVault(root))ok(final.Open(now)==null,"deleted history stays disabled after restart");
            ok(HistoryRefused(()=>HistoryVault.Decode(new byte[]{0},now)),"unknown archive format refused");
            ok(HistoryRefused(()=>NetworkBaseline.Restore(new[]{SamplePeer(Office,"127.0.0.1")})),"non-public persisted endpoint rejected");
            ok(HistoryRefused(()=>NetworkBaseline.Restore(new[]{SamplePeer(Office,"8.8.8.8"),SamplePeer(Office,"8.8.8.8")})),
                "duplicate persisted endpoint rejected");
            ok(!Directory.EnumerateFileSystemEntries(dir).Any(),"no residual test data or lock");
            Directory.Delete(dir);Directory.Delete(root);
        }
        internal static void CheckProgramPage(Action<bool,string> ok) {
            using(var s=new Shell()) {
                var a=SamplePeer(Office,"8.8.8.8");var b=SamplePeer(Personal,"1.1.1.1",202);
                s.TrackPeers(new List<Peer>{a,b});s.baseline.SetBaseline(Office);
                var alert=new Notice {When=DateTime.UtcNow,ProgramPath=Office,Program="sync.exe",Started=a.Start,
                    Level="关注",Title="短时向新地址大量发送",Evidence="模拟数据",Advice="请核对程序活动"};
                s.Display(new List<Peer>{a,b,SamplePeer(Office,"9.9.9.9"),SamplePeer(@"C:\Examples\reader.exe","4.2.2.2",203)},new[]{alert});
                s.InvokeTestButton("GoPrograms");
                ok(s.SelectedProgram.Folder=="Office","parent folder visible for same-name programs");
                ok(s.Page==9 && s.SelectedProgram.Path==Office && s.SelectedProgram.Priority=="优先核实","priority queue opens from home with combined evidence");
                s.Example("programs",1120,720);s.Example("programs-compact");
                s.Get<CheckBox>("FocusPrograms").IsChecked=true;
                ok(s.Get<DataGrid>("ProgramGrid").Items.Count==1,"priority queue filters observation-only rows");
                s.InvokeTestButton("ProgramAlerts");
                ok(s.Page==2 && s.Get<DataGrid>("Events").SelectedItem==alert,"program jump opens original alert");
                s.Visit(9);s.Get<CheckBox>("FocusPrograms").IsChecked=false;
                s.Get<TextBox>("ProgramSearch").Text=Personal;
                ok(s.SelectedProgram.Path==Personal && !s.Get<Button>("ProgramAlerts").IsEnabled,"same-name program cannot inherit alert");
                s.InvokeTestButton("ProgramBaseline");
                ok(s.Page==6 && s.SelectedPeer.Path==Personal && s.Get<DataGrid>("BaselineGrid").Items.Count==1,
                    "program baseline jump keeps exact path");
            }
        }
    }
}
