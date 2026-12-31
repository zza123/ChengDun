using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace ChengDun {
    public sealed partial class Shell {
        NetworkBaseline baseline=new NetworkBaseline();
        readonly Timeline timeline=new Timeline();
        List<FirewallRow> rules=new List<FirewallRow>();
        bool started,loadingRules,editingRules,timelineDirty;
        BaselineRow SelectedPeer {get{return Get<DataGrid>("BaselineGrid").SelectedItem as BaselineRow;}}
        FirewallRow SelectedRule {get{return Get<DataGrid>("FirewallGrid").SelectedItem as FirewallRow;}}
        TimelineEntry SelectedEntry {get{return Get<DataGrid>("TimelineGrid").SelectedItem as TimelineEntry;}}
        string exactPath;
        bool updatingPeers;
        void InitProtection() {
            Get<TextBox>("BaselineSearch").TextChanged+=(s,e)=>{exactPath=null;missingPeer=false;FilterBaseline();};
            Get<CheckBox>("Outliers").Click+=(s,e)=>FilterBaseline();
            Get<DataGrid>("BaselineGrid").SelectionChanged+=(s,e)=>BaselineSelection();
            Click("SetBase",()=>EditBaseline(false));Click("DropBase",()=>EditBaseline(true));
            Click("AcceptOne",AcceptSelected);Click("RemoveProgram",ForgetProgram);
            Click("CapacityWarning",()=>{
                Get<TextBox>("BaselineSearch").Clear();
                Get<CheckBox>("Outliers").IsChecked=false;
                Get<ListBox>("Nav").SelectedIndex=6;
                FilterBaseline();
            });
            Click("SeeBaseline",()=>{
                var row=Get<DataGrid>("Peers").SelectedItem as Peer;
                if(!CanFollow(row)) return;
                Get<CheckBox>("Outliers").IsChecked=false;
                Get<TextBox>("BaselineSearch").Text=row.Location;
                exactPath=row.Location.Trim();
                followPeer=row;
                Get<ListBox>("Nav").SelectedIndex=6;
            });
            Get<TextBox>("RuleSearch").TextChanged+=(s,e)=>FilterRules();
            Get<CheckBox>("OwnedRules").Click+=(s,e)=>FilterRules();
            Get<DataGrid>("FirewallGrid").SelectionChanged+=(s,e)=>RuleSelection();
            Click("RestrictFile",ChooseRestriction);Click("UndoRule",()=>{
                var r=SelectedRule;
                if(r!=null && r.Owned) EditRule(r.Application,r.Id);
            });
            Click("RestrictPeer",()=>{
                var p=SelectedPeer;
                if(p==null || loadingRules || editingRules || changing || ruleError!=null) return;
                if(!Confirm("限制程序联网","准备为以下路径添加 Windows 防火墙出站阻止规则。\n\n"+p.Path+
                    "\n\n所有网络和该路径的所有程序实例都会受影响。确认后仍需管理员授权。")) return;
                EditRule(p.Path,Guid.Empty);
            });
            Get<TextBox>("TimelineSearch").TextChanged+=(s,e)=>FilterTimeline();
            Get<CheckBox>("PendingOnly").Checked+=(s,e)=>FilterTimeline();
            Get<CheckBox>("PendingOnly").Unchecked+=(s,e)=>FilterTimeline();
            Click("StorageError",()=>{Get<ListBox>("Nav").SelectedIndex=10;Get<ScrollViewer>("Settings").ScrollToTop();});
            Get<CheckBox>("PriorOnly").Checked+=(s,e)=>FilterTimeline();
            Get<CheckBox>("PriorOnly").Unchecked+=(s,e)=>FilterTimeline();
            Click("PendingAlerts",PendingAlerts);
            Click("NextPending",NextPending);
            Click("OpenNotice",OpenOriginal);
            var categories=Get<ComboBox>("TimelineKind");
            categories.ItemsSource=new[]{"全部类别","体检","联网","基线","提醒","启动项","签名","DNS","防火墙","监测"};
            categories.SelectedIndex=0;
            categories.SelectionChanged+=(s,e)=>FilterTimeline();
            Get<DataGrid>("TimelineGrid").SelectionChanged+=(s,e)=>TimelineSelection();
            Click("ReviewEvent",()=>{
                var row=SelectedEntry;if(row==null)return;
                timeline.Toggle(row);
                FilterTimeline();
            });
            BaselineSelection();RuleSelection();TimelineSelection();
        }
#if TEST
        Func<string,bool> testConfirm;
#endif
        bool Confirm(string title,string text) {
#if TEST
            if(testConfirm!=null)return testConfirm(title);
#endif
            return MessageBox.Show(Window,text,"澄盾 · "+title,MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)==MessageBoxResult.Yes;
        }
        void Record(string type,string title,string detail,DateTime? at=null) {
            timeline.Add(at??DateTime.Now,type,title,detail);
            QueueTimelineRefresh();
        }
        void QueueTimelineRefresh() {
            if(Page!=8 || timelineDirty) return;
            timelineDirty=true;
            Window.Dispatcher.BeginInvoke(new Action(()=>{timelineDirty=false;if(!disposed && Page==8) FilterTimeline();}));
        }
        void FilterTimeline() {
            var grid=Get<DataGrid>("TimelineGrid");var previous=SelectedEntry;
            var rows=timeline.Filter(Get<ComboBox>("TimelineKind").SelectedItem as string,Get<TextBox>("TimelineSearch").Text,
                Get<CheckBox>("PendingOnly").IsChecked==true,Get<CheckBox>("PriorOnly").IsChecked==true);
            RefreshRows(grid,rows);
            grid.SelectedItem=rows.Contains(previous)?previous:rows.FirstOrDefault();
            Enable("NextPending",rows.Any(x=>!x.Reviewed));
            Set("TimelineSummary","显示 "+rows.Length+" / "+timeline.Count+" 条　·　"+
                (historyDays>0?"本地保留 "+historyDays+" 天":"仅本次会话")+(timeline.FutureDates?"　·　有未来时间记录，请核对系统时钟":"　·　核对标记不影响系统规则。"));
            TimelineSelection();ActionState();
        }
        string EmptyTimelineHint() {
            if(Get<CheckBox>("PriorOnly").IsChecked==true && !timeline.Arrivals.Any(x=>x.Prior)) {
                if(historyBlocked)return "历史尚未读取。请在监测设置中重试，或取消“仅历史”查看本次记录。";
                return (historyDays==0?"未开启时间线保存。":"没有可查看的历史。")+"取消“仅历史”可查看本次记录。";
            }
            return timeline.Count==0?"暂无时间线记录。":"暂无符合条件的记录，请调整筛选条件。";
        }
        void TimelineSelection() {
            var row=SelectedEntry;
            Set("TimelineDetail",row==null?EmptyTimelineHint():row.At.ToString("yyyy-MM-dd HH:mm:ss")+"　"+row.Title+"\n"+row.Detail);
            Get<Button>("ReviewEvent").Content=row!=null && row.Reviewed?"取消核对":"标为已核对";
            Enable("ReviewEvent",row!=null);
            Get<Button>("OpenNotice").Visibility=row!=null && row.Original!=null?Visibility.Visible:Visibility.Collapsed;
        }
        string ClearTimelinePrompt(int shown) {
            int hidden=timeline.Count-shown;
            return "将清空全部 "+timeline.Count+" 条时间线记录及核对标记，包括本次和已载入的历史记录。"+
                (hidden>0?"\n当前显示 "+shown+" 条，另有 "+hidden+" 条被筛选隐藏，也会清除。":"")+
                "\n\n保留原始提醒、基线和防火墙规则，首次联网将重新统计。此操作无法撤销。";
        }
        void ClearTimeline() {
            FilterTimeline();
            int shown=Get<DataGrid>("TimelineGrid").Items.Count;
            if(shown==0)return;
            int revision=timeline.Revision;
            if(!Confirm("清空时间线",ClearTimelinePrompt(shown)))return;
            // Sampling can continue while the modal confirmation is open.
            if(timeline.Revision!=revision) {
                FilterTimeline();
                Set("TimelineSummary","确认期间记录发生变化，未清空。请核对后重试。");
                return;
            }
            timeline.Clear();FilterTimeline();SaveHistory(true);
        }
        void TrackPeers(List<Peer> peers) {
            var now=DateTime.Now;
            bool signal=timeline.Connections(peers,now);
            bool limited=baseline.Limited;
            int before=baseline.Count;
            var changes=baseline.Observe(peers,now);
            CountChanges(changes);
            if(before<NetworkBaseline.Capacity && baseline.Full) {
                Record("监测","基线容量已满","无法比较新对端，已有记录仍会更新。可清除单个程序记录以释放空间。");
                UpdateBaseBadge();
            }
            foreach(var group in changes.GroupBy(x=>x.Path,StringComparer.OrdinalIgnoreCase)) {
                var first=group.First();
                Record("基线",first.Program+" 出现 "+group.Count()+" 个新对端",
                    first.Path+"\n"+string.Join("、",group.Take(8).Select(r=>r.Transport+" "+r.Target))+
                    (group.Count()>8?" 等":"")+"。更新与同步也可能产生新的联网地址。");
            }
            if(changes.Length>0) {
                UpdateBaseBadge();
                batch.Add(6,changes.Length);
            }
            if(signal && Page==8) FilterTimeline();
            if(Page==6) {
                if(before!=baseline.Count || limited!=baseline.Limited) FilterBaseline();
                else BaselineSelection();
            }
        }
        void UpdateBaseBadge() {
            int n=baseline.Rows.Count(x=>x.State=="新对端");
            Get<Button>("CapacityWarning").Visibility=baseline.Full?Visibility.Visible:Visibility.Collapsed;
            Set("BaseBadge",baseline.Full?"已满":n==0?"":n>99?"99+":n.ToString());
        }
        Peer followPeer;
        bool missingPeer;
        void FilterBaseline() {
            string q=Get<TextBox>("BaselineSearch").Text.Trim();
            bool only=Get<CheckBox>("Outliers").IsChecked==true;
            var grid=Get<DataGrid>("BaselineGrid");var before=SelectedPeer;
            var all=baseline.Rows;
            var rows=all.Where(x=>(!only || x.State=="新对端") &&
                (exactPath!=null?string.Equals(x.Path,exactPath,StringComparison.OrdinalIgnoreCase):
                 (x.Program+" "+x.Path+" "+x.Transport+" "+x.Target).IndexOf(q,StringComparison.OrdinalIgnoreCase)>=0))
                .OrderByDescending(x=>x.State=="新对端").ThenBy(x=>x.Program).ThenBy(x=>x.Target).ToArray();
            grid.ItemsSource=rows;
            if(followPeer!=null) {
                grid.SelectedItem=rows.FirstOrDefault(x=>NetworkBaseline.Matches(x,followPeer));
                missingPeer=grid.SelectedItem==null;
                if(!missingPeer)grid.ScrollIntoView(grid.SelectedItem);
            } else grid.SelectedItem=rows.Contains(before)?before:missingPeer?null:rows.FirstOrDefault();
            Set("BaselineSummary","显示 "+rows.Length+" / "+all.Length+" 个对端　·　新对端 "+all.Count(x=>x.State=="新对端")+
                (baseline.Full?"　·　容量已满，可清除单个程序记录":""));
            BaselineSelection();
            followPeer=null;
        }
        void BaselineSelection() {
            var p=SelectedPeer;
            Set("BaseDetail",p==null?(missingPeer?"目标连接不在基线列表中，请重新选择。":"暂无匹配的公网记录。"):p.Path+"\n"+p.Transport+"　"+p.Target+
                (p.Samples==0?"　·　已恢复基线，本次尚未观测":"　·　首次 "+p.First.ToString("MM-dd HH:mm:ss")+"　最近 "+p.Last.ToString("MM-dd HH:mm:ss")));
            bool set=p!=null && p.State!="观察中";
            Get<Button>("SetBase").Content=set?"更新整组基线":"建立整组基线";
            Enable("AcceptOne",p!=null && p.State!="基线内");
            Enable("RemoveProgram",p!=null);
            Enable("SetBase",p!=null);Enable("DropBase",set);
            Enable("RestrictPeer",p!=null && !loadingRules && !editingRules && !changing && ruleError==null && Firewall.SupportedPath(p.Path));
            Get<Button>("RestrictPeer").ToolTip=ruleError==null?"限制整个程序路径的出站连接":"请先在防火墙页刷新规则";
        }
        void ResetBaseline() {
            if(!Confirm("重置基线","清除全部联网基线（含已载入的保存项）和对端观察记录，从下轮开始重新观察。时间线与防火墙规则不受影响。")) return;
            baseline.Reset();UpdateBaseBadge();FilterBaseline();Record("基线","已重置联网基线","从下一轮重新观察。");
            SaveHistory(true);
        }
    }
}
