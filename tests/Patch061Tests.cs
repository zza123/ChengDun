using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Windows.Controls;

namespace ChengDun {
    public sealed partial class Shell {
        internal static void Patch061(Action<bool,string> ok) {
            using(var s=new Shell())s.Replay061(ok);
            string hash=new string('a',64),digest,name;
            ok(UpdateReview.ParseLine(hash+"  release.zip",out digest,out name) && name=="release.zip" && digest==hash,"parse named package digest");
            ok(!UpdateReview.ParseLine(hash+"  one\n"+hash+"  two",out digest,out name),"reject multi-line package digest");
            var root=Path.GetFullPath(Path.Combine("build","dates061-"+Guid.NewGuid().ToString("N")));
            var dir=Directory.CreateDirectory(Path.Combine(root,"ChengDun")).FullName;
            var path=Path.Combine(dir,"recovery-dates.txt");
            File.WriteAllText(path,"bad");
            var log=new RecoveryLog(root);
            var archive=log.ArchiveInvalid();
            ok(File.ReadAllText(archive)=="bad" && !File.Exists(path),"archive invalid dates without data loss");
            log.Load();log.Save(DateTime.Today,null,DateTime.Today);
            bool refused=false;
            try{log.ArchiveInvalid();}catch(IOException){refused=true;}
            ok(refused && File.Exists(path),"repair refuses valid replacement");
            using(var s=new Shell()) {
                s.recovery=log;s.LoadDates();
                s.Get<DatePicker>("DrillDate").SelectedDate=DateTime.Today.AddDays(-90);
                ok(s.Get<TextBlock>("RecoveryState").Text.Contains("未保存"),"editing dates distinguishes draft from persisted summary");
                s.displayedDay=DateTime.Today.AddDays(-1);
                s.Get<TextBlock>("RecoveryState").Text="old";
                s.Visit(10);
                ok(s.displayedDay==DateTime.Today && s.Get<TextBlock>("RecoveryState").Text.Contains("未保存") &&
                    s.Get<DatePicker>("DrillDate").SelectedDate==DateTime.Today.AddDays(-90),"return after day change updates status and keeps draft");
                log.Save(DateTime.Today,DateTime.Today.AddDays(-90),DateTime.Today);
                ok(log.Summary(DateTime.Today).Contains("安排恢复演练"),"90-day reminder even after recent backup");
            }
            log.Delete();File.Delete(archive);Directory.Delete(dir);Directory.Delete(root);
        }
        void Replay061(Action<bool,string> ok) {
            Visit(1);
            var desired=SamplePeer(Office,"8.8.8.8");
            var peers=new List<Peer>{SamplePeer(Office,"1.1.1.1"),desired};
            Display(peers,new Notice[0]);
            var grid=Get<DataGrid>("Peers");
            grid.SelectedItem=desired;
            grid.Items.SortDescriptions.Add(new SortDescription("Target",ListSortDirection.Descending));
            Display(peers,new Notice[0]);
            ok(grid.Items.SortDescriptions.Count==1 && grid.Items[0]==desired,"live sort retained");
            InvokeTestButton("SeeBaseline");
            ok(SelectedPeer!=null && SelectedPeer.Address==desired.Address,"follow exact endpoint for same path");
            Visit(2);
            var priority=new Notice{When=DateTime.UtcNow,ProgramPath=Office,Program="sync",Title="A",Level="优先核实"};
            var ordinary=new Notice{When=DateTime.UtcNow,ProgramPath=Personal,Program="sync",Title="B",Level="关注"};
            Display(peers,new[]{ordinary,priority});
            int page;bool urgent;
            batch.Take(DateTime.UtcNow,false,1,out page,out urgent);
            FocusAlert(batch.Delivered);
            ok(urgent && page==2 && Get<DataGrid>("Events").SelectedItem==priority,"prioritized alert opens exact event");
            var next=new Notice{When=DateTime.UtcNow,ProgramPath=Personal,Program="sync",Title="C",Level="关注"};
            Display(peers,new[]{next,ordinary});
            ok(Get<DataGrid>("Events").SelectedItem==null && !Get<Button>("CheckNotice").IsEnabled,"evicted alert disables inspection");
            InvokeTestButton("PendingAlerts");
            var prior=SelectedEntry;
            InvokeTestButton("NextPending");
            ok(Page==8 && prior!=null && SelectedEntry!=prior && !prior.Reviewed,"pending alerts navigate without marking read");
            InvokeTestButton("ReviewEvent");
            ok(SelectedEntry!=null && !SelectedEntry.Reviewed,"review advances pending list");
        }
    }
}
