using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ChengDun {
    public sealed partial class Shell {
        internal static void CheckPatch052(Action<bool,string> ok) {
            using(var s=new Shell())s.CheckProgramRefresh(ok);
            using(var s=new Shell())s.CheckProgramSort(ok);
            using(var s=new Shell())s.CheckFreezeAndSearch(ok);
            using(var s=new Shell())s.CheckTimelineScope(ok);
        }
        void CheckProgramRefresh(Action<bool,string> ok) {
            var peers=new List<Peer>{SamplePeer(Office,"8.8.8.8"),SamplePeer(Personal,"1.1.1.1",202)};
            Display(peers,new[]{PatchNotice(Office,true,2),PatchNotice(Personal,false,3)});
            Visit(9);
            var grid=Get<DataGrid>("ProgramGrid");
            Get<CheckBox>("FocusPrograms").IsChecked=true;
            ok(SelectedProgram.Path==Office,"focus filter keeps a visible path");
            var notes=Enumerable.Range(0,200).Select(i=>PatchNotice(Personal,false,i)).ToArray();
            Display(peers,notes);
            Example("selection052");
            ok(grid.Items.Count==1 && SelectedProgram==null && grid.SelectedIndex==-1 &&
                Get<TextBlock>("ProgramDetail").Text.Contains("重新选择"),"expired alert cannot switch focus to same-name program");
            ok(!Get<Button>("ProgramAlerts").IsEnabled && !Get<Button>("ProgramBaseline").IsEnabled &&
                !Get<Button>("ProgramInspect").IsEnabled && Get<Button>("ProgramUrgent").Visibility==Visibility.Collapsed,
                "no program actions available after selection loss");
            InvokeTestButton("ProgramBaseline");InvokeTestButton("ProgramAlerts");InvokeTestButton("ProgramUrgent");
            ok(Page==9,"lost-selection handlers cannot jump to remaining row");
            InvokeTestButton("TopAction");Visit(8);Visit(9);
            Get<CheckBox>("FocusPrograms").IsChecked=false;
            ok(SelectedProgram==null,"refresh, page return and broadening filter do not silently retarget");
            grid.SelectedIndex=0;
            ok(SelectedProgram.Path==Personal && Get<Button>("ProgramAlerts").IsEnabled,"manual reselection enables only chosen path");
            Get<TextBox>("ProgramSearch").Text=Office;
            ok(SelectedProgram.Path==Office && !Get<Button>("ProgramAlerts").IsEnabled,"explicit full path search selects the exact program");
        }
        static ScrollViewer FindScroller(DependencyObject parent) {
            if(parent is ScrollViewer)return (ScrollViewer)parent;
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++) {
                var found=FindScroller(VisualTreeHelper.GetChild(parent,i));
                if(found!=null)return found;
            }
            return null;
        }
        void CheckProgramSort(Action<bool,string> ok) {
            var peers=Enumerable.Range(1,45).Select(i=>SamplePeer(@"C:\Examples\App"+i.ToString("00")+@"\reader.exe",
                "1.1.1.1",300+i)).ToList();
            Display(peers,new Notice[0]);Visit(9);
            var grid=Get<DataGrid>("ProgramGrid");
            grid.Items.SortDescriptions.Add(new SortDescription("Folder",ListSortDirection.Descending));
            grid.Columns[2].SortDirection=ListSortDirection.Descending;
            grid.SelectedIndex=0;
            Example("sort-before052");
            peers.Add(SamplePeer(Office,"8.8.8.8"));
            Display(peers,new Notice[0]);Example("sort052");
            ok(grid.Items.Count==46 && grid.Items.SortDescriptions.Count==1 && grid.Columns[2].SortDirection==ListSortDirection.Descending &&
                ((ProgramReview)grid.Items[0]).Folder=="Office","automatic refresh keeps manual sort direction and indicator");
            ok(SelectedProgram.Folder=="App45" && grid.SelectedIndex==1,"selection follows path in sorted view");
            var scroll=FindScroller(grid);
            scroll.ScrollToBottom();Example("browse-before052");
            ok(scroll.VerticalOffset>0 && scroll.VerticalOffset==scroll.ScrollableHeight,"browse to bottom of sorted program list");
            InvokeTestButton("TopAction");Example("browse052");
            ok(scroll.VerticalOffset>0 && scroll.VerticalOffset==scroll.ScrollableHeight &&
                SelectedProgram.Folder=="App45","refresh does not scroll back to an offscreen selection");
            grid.Items.SortDescriptions.Add(new SortDescription("Program",ListSortDirection.Ascending));
            var query=Get<TextBox>("ProgramSearch");
            query.Text="App45";query.Clear();InvokeTestButton("TopAction");
            ok(grid.Items.SortDescriptions.Count==2 && SelectedProgram.Folder=="App45","filter and manual refresh keep multi-column sort");
        }
        void CheckFreezeAndSearch(Action<bool,string> ok) {
            var a=SamplePeer(Office,"8.8.8.8");var b=SamplePeer(Personal,"1.1.1.1",202);
            var peers=new List<Peer>{a,b};var empty=new Notice[0];
            Visit(1);Display(peers,empty);
            var grid=Get<DataGrid>("Peers");var search=Get<TextBox>("Search");
            grid.SelectedItem=a;InvokeTestButton("TopAction");
            Display(new List<Peer>(),empty);
            Display(new List<Peer>{b},empty);
            ok(grid.Items.Count==2 && grid.SelectedItem==a && Get<TextBlock>("Count").Text=="1","freeze pins the displayed rows while monitoring continues");
            search.Text="  "+Office.ToUpperInvariant()+"  ";
            ok(grid.Items.Count==1 && grid.SelectedItem==a,"path filter works in frozen view");
            search.Clear();Visit(9);Visit(1);InvokeTestButton("TopAction");
            Example("resume052");
            ok(grid.Items.Count==1 && grid.Items[0]==b && grid.SelectedItem==null &&
                !Get<Button>("SeeBaseline").IsEnabled && !Get<Button>("CheckPeer").IsEnabled,"resume uses most recent sample immediately across navigation");
            grid.SelectedItem=b;InvokeTestButton("TopAction");
            var newer=SamplePeer(Personal,b.Address,b.Pid);
            Display(new List<Peer>{a,newer},empty);InvokeTestButton("TopAction");
            ok(grid.SelectedItem==newer,"resuming a matching connection selects its latest row");
            search.Text=Office;Example("path052");
            ok(grid.Items.Count==1 && grid.Items[0]==a,"live search matches a full path for same-name programs");
            search.Text="personal";ok(grid.Items.Count==1 && grid.Items[0]==newer,"case-insensitive directory filter");
            search.Text="sync.exe";ok(grid.Items.Count==2,"file name search preserved");
            search.Text="202";ok(grid.Items.Count==1 && grid.Items[0]==newer,"PID search preserved");
            search.Clear();InvokeTestButton("TopAction");Display(new List<Peer>(),empty);InvokeTestButton("TopAction");
            ok(grid.Items.Count==0,"empty latest sample removes every frozen row");
        }
        void CheckTimelineScope(Action<bool,string> ok) {
            Record("监测","开始本次会话","测试");
            Display(new List<Peer>{SamplePeer(Office,"8.8.8.8"),SamplePeer(Personal,"1.1.1.1",202)},new[]{PatchNotice(Office,true,2)});
            Visit(8);
            var top=Get<Button>("TopAction");
            var grid=Get<DataGrid>("TimelineGrid");
            var prior=Get<CheckBox>("PriorOnly");prior.IsChecked=true;
            Example("empty052");
            ok(grid.Items.Count==0 && timeline.Count==4 && !top.IsEnabled &&
                Get<TextBlock>("TimelineDetail").Text.Contains("取消“仅历史”"),"no saved history explains the empty view and disables clearing");
            bool asked=false;
            testConfirm=title=>{asked=true;return true;};
            InvokeTestButton("TopAction");
            ok(!asked && timeline.Count==4,"empty result guard prevents even a programmatic clear");
            prior.IsChecked=false;Get<ComboBox>("TimelineKind").SelectedItem="提醒";
            ok(!ClearTimelinePrompt(timeline.Count).Contains("被筛选隐藏"),"unfiltered clear does not suggest hidden events");
            Example("scope052");
            ok(grid.Items.Count==1 && top.IsEnabled && top.Content.ToString()=="清空全部 4 条" &&
                ClearTimelinePrompt(grid.Items.Count).Contains("3 条被筛选隐藏"),"filtered clear discloses total and hidden counts");
            testConfirm=title=>false;InvokeTestButton("TopAction");
            ok(timeline.Count==4,"cancel keeps visible and hidden events");
            testConfirm=title=>{Record("监测","确认期间的新事件","测试");return true;};
            InvokeTestButton("TopAction");
            ok(timeline.Count==5 && Get<TextBlock>("TimelineSummary").Text.Contains("未清空"),"updates during confirmation cancel the stale clear");
            testConfirm=title=>true;InvokeTestButton("TopAction");
            ok(timeline.Count==0 && !top.IsEnabled && alerts.Length==1 && baseline.Count==2,
                "confirmed clear resets timeline only");
        }
    }
}
