using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace ChengDun {
    internal static class ProtectionTests {
        const string AppPath=@"C:\Examples\demo.exe";
        internal static FirewallRow Rule(Guid id,string path) {
            return new FirewallRow {Name=FirewallRow.Prefix+id.ToString("N"),Application=path,
                Active=true,Block=true,Outbound=true,Unrestricted=true,Profiles=7,Protocol=256,
                Description=FirewallRow.Tag,Group="ChengDun"};
        }
        sealed class FakeStore : IFirewallStore {
            internal readonly List<FirewallRow> Rows=new List<FirewallRow>();
            internal readonly Dictionary<Guid,string> Ledger=new Dictionary<Guid,string>();
            internal bool FailAdd,FailAfterCommit,IgnoreRemove;
            internal int Deletes;
            public List<FirewallRow> Read() {
                foreach(var row in Rows) {
                    string token;
                    row.Owned=Ledger.TryGetValue(row.Id,out token) && row.Matches(token);
                }
                return Rows.ToList();
            }
            public void Remember(Guid id,string marker){Ledger.Add(id,marker);}
            public void Forget(Guid id){Ledger.Remove(id);}
            public void Add(string name,string path) {
                if(FailAdd) throw new InvalidOperationException();
                Rows.Add(Rule(Guid.ParseExact(name.Substring(FirewallRow.Prefix.Length),"N"),path));
                if(FailAfterCommit) throw new InvalidOperationException();
            }
            public void Remove(string name) {
                Deletes++;
                if(!IgnoreRemove) Rows.RemoveAll(x=>x.Name==name);
            }
        }
        static bool Refused(Action action) {
            try {action();return false;} catch(InvalidOperationException) {return true;}
        }
        internal static void Run(Action<bool,string> ok) {
            var id=Guid.NewGuid();var store=new FakeStore();
            Action undo=()=>Firewall.Change(store,id,AppPath,true);
            Action create=()=>Firewall.Change(store,id,AppPath,false);
            ok(Refused(undo),"firewall missing rule refused");
            create();
            var row=store.Read().Single();
            ok(row.Owned && row.Application==AppPath && row.Outbound && row.Block && row.Active,"firewall verified add");
            ok(Refused(create) && Refused(()=>Firewall.Change(store,Guid.NewGuid(),AppPath.ToLowerInvariant(),false)),
                "firewall duplicate id and equivalent application refused");
            ok(Refused(()=>Firewall.Change(store,id,@"C:\Examples\other.exe",true)),"firewall changed selection refused");
            store.Ledger.Clear();
            ok(Refused(undo),"firewall lookalike without receipt refused");
            store.Remember(id,FirewallRow.Mark(AppPath));
            store.Rows.Add(Rule(id,AppPath));
            ok(Refused(undo),"firewall ambiguous name refused");
            store.Rows.RemoveAt(1);
            foreach(var mutate in new Action<FirewallRow>[] {
                r=>r.Description="",r=>r.Group="",r=>r.Active=false,r=>r.Application=@"C:\Other\demo.exe",
                r=>r.Outbound=false,r=>r.Block=false,r=>r.Profiles=1,r=>r.Unrestricted=false,r=>r.Protocol=6
            }) {
                var changed=Rule(id,AppPath);mutate(changed);store.Rows[0]=changed;
                ok(Refused(undo) && store.Deletes==0,"firewall changed rule read only");
            }
            store.Rows[0]=row;store.IgnoreRemove=true;
            ok(Refused(undo) && store.Ledger.ContainsKey(id),"firewall no-op removal retains receipt");
            store.IgnoreRemove=false;undo();
            ok(store.Ledger.Count==0 && store.Rows.Count==0,"firewall verified removal without target executable");
            store.FailAdd=true;
            ok(Refused(create) && !store.Ledger.Any(),"firewall failure before add clears receipt");
            store.FailAdd=false;store.FailAfterCommit=true;
            ok(Refused(create) && store.Read().Single().Owned,"firewall ambiguous commit retains undo information");
            undo();
            foreach(var path in new[]{@"\\server\share\demo.exe",@"C:\demo.dll",@"C:\*.exe",@"C:\test:bad.exe",
                @"C:\Apps\..\demo.exe",Environment.SystemDirectory+@"\cmd.exe",typeof(Tests).Assembly.Location})
                ok(Refused(()=>Firewall.Validate(path)),"firewall rejects unsupported target");
            var draft=WindowsFirewall.Draft(FirewallRow.Prefix+id.ToString("N"),AppPath);
            try {
                var detached=WindowsFirewall.Snapshot(draft,null);
                ok(detached.Matches(FirewallRow.Mark(AppPath)) && !detached.Owned,
                    "Windows Firewall COM draft round trip without adding to policy");
            } finally {System.Runtime.InteropServices.Marshal.ReleaseComObject(draft);}
            using(var real=new WindowsFirewall()) {
                var snapshot=real.Read();
                ok(snapshot!=null,"Windows Firewall read only, rule count "+snapshot.Count);
            }
            DateTime at=DateTime.Now;
            var timeline=new Timeline();
            var peer=new Peer {Scope="公网",Program="demo.exe",Location=AppPath,Start=at,Address="8.8.8.8",Port=443,Transport="TCP"};
            ok(timeline.Connections(new[]{peer,peer},at) && !timeline.Connections(new[]{peer},at) && timeline.Count==1,
                "timeline first observation only");
            peer.Scope="内网";peer.Location=@"C:\Other\demo.exe";
            ok(!timeline.Connections(new[]{peer},at),"timeline skips local peer");
            timeline.Add(at.AddMinutes(-1),"基线","older","DETAIL");
            timeline.Add(at.AddMinutes(1),"基线","latest","other");
            ok(timeline.Filter(null,null)[0].Title=="latest" && timeline.Filter("基线"," detail ").Single().Title=="older",
                "timeline time order and detail filter");
            ok(timeline.Filter("全部类别","DEMO").Length==1 && timeline.Filter("基线","DEMO").Length==0,
                "timeline category and search combined");
            for(int i=0;i<505;i++) timeline.Add(at.AddMinutes(2+i),"监测",i.ToString(),"");
            ok(timeline.Count==500 && timeline.Filter(null,null).Last().Title=="5","timeline bounded latest 500");
            timeline.Clear();peer.Scope="公网";peer.Location=AppPath;
            ok(timeline.Count==0 && timeline.Connections(new[]{peer},at),"timeline reset forgets observed paths");
        }
    }
    public sealed partial class Shell {
        internal void RenderProtection(int page,Action<bool,string> ok) {
            if(page==6) {
                const string path=@"C:\Examples\demo.exe";
                ok(baseline.SetBaseline(path),"UI baseline accepts prior session samples");
                Record("基线","建立基线　·　demo.exe",path);
                var p=new Peer {Program="demo.exe",Location=path,Scope="公网",Start=DateTime.Now.AddMinutes(-3),
                    Address="9.9.9.9",Port=443,Transport="TCP",Established=true};
                var q=new Peer {Program="reader.exe",Location=@"C:\Examples\reader.exe",Scope="公网",Start=p.Start,
                    Address="1.1.1.1",Port=443,Transport="UDP"};
                var peers=new List<Peer>{p,q};TrackPeers(peers);
                var view=Get<DataGrid>("BaselineGrid").ItemsSource;
                TrackPeers(peers);
                ok(view==Get<DataGrid>("BaselineGrid").ItemsSource,"UI repeated sampling keeps current grid view");
                ok(Get<TextBlock>("BaseBadge").Text=="1" && timeline.Filter("基线","新对端").Length==1,
                    "UI baseline badge and timeline deduplication");
                Get<CheckBox>("Outliers").IsChecked=true;FilterBaseline();
                ok(Get<DataGrid>("BaselineGrid").Items.Count==1 && SelectedPeer.Samples==2,"UI new endpoints only");
                Get<CheckBox>("Outliers").IsChecked=false;
                Get<TextBox>("BaselineSearch").Text="Reader";
                ok(SelectedPeer.Program=="reader.exe" && !Get<Button>("DropBase").IsEnabled,"UI search observing program");
                Get<TextBox>("BaselineSearch").Clear();
                Get<DataGrid>("BaselineGrid").SelectedIndex=0;
            }
            if(page==7) {
                var mine=ProtectionTests.Rule(Guid.Parse("817b955131da455098a5df08c8f91c98"),@"C:\Examples\sample.exe");
                mine.Owned=true;
                ApplyRules(new List<FirewallRow>{mine,
                    new FirewallRow{Name="示例应用 · 局域网共享",Profiles=2,Active=true},
                    new FirewallRow{Name="示例应用 · 访问更新服务",Profiles=7,Active=true,Outbound=true},
                    new FirewallRow{Name="示例应用 · 远程协作",Profiles=1,Block=true}});
                ok(Get<Button>("UndoRule").IsEnabled && mine.DisplayName.Contains("sample.exe"),"UI identifies verified rule by program");
                changing=true;RuleSelection();
                ok(!Get<Button>("UndoRule").IsEnabled && !Get<Button>("RestrictFile").IsEnabled,"UI serializes DNS and firewall changes");
                changing=false;RuleSelection();
                Get<TextBox>("RuleSearch").Text="局域网";
                ok(!Get<Button>("UndoRule").IsEnabled,"UI foreign rule read only");
                Get<TextBox>("RuleSearch").Clear();
                Get<CheckBox>("OwnedRules").IsChecked=true;FilterRules();
                ok(Get<DataGrid>("FirewallGrid").Items.Count==1 && SelectedRule==mine,"UI own rules filter");
                Get<CheckBox>("OwnedRules").IsChecked=false;FilterRules();
            }
            if(page==8) {
                var kind=Get<ComboBox>("TimelineKind");kind.SelectedItem="基线";
                Get<TextBox>("TimelineSearch").Text="新对端";
                ok(Get<DataGrid>("TimelineGrid").Items.Count==1,"UI timeline combined filter");
                Get<Button>("ReviewEvent").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                ok(SelectedEntry.Reviewed && baseline.Rows.Length==3,"UI timeline review leaves baseline unchanged");
                kind.SelectedIndex=0;Get<TextBox>("TimelineSearch").Clear();
            }
        }
    }
}
