using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ChengDun {
    internal sealed class BaselinePreview {
        internal readonly string Path,Summary;
        internal readonly string[] Details;
        readonly BaselineRow[] snapshot;
        internal BaselinePreview(BaselineRow selected,BaselineRow[] all,BaselineRow[] visible) {
            Path=selected.Path;
            snapshot=all.Where(SameProgram).ToArray();
            var shown=new System.Collections.Generic.HashSet<BaselineRow>(visible);
            var additions=snapshot.Where(r=>r.State!="基线内").ToArray();
            Summary="本次新增 "+additions.Length+" 个对端，其中 "+additions.Count(x=>!shown.Contains(x))+
                " 个被筛选隐藏。整组共 "+snapshot.Length+" 个对端。";
            Details=snapshot.OrderBy(r=>r.State=="基线内").ThenBy(r=>shown.Contains(r)).ThenBy(r=>r.Target)
                .Select(r=>(r.State=="基线内"?"已有":"新增")+(shown.Contains(r)?"　可见":"　隐藏")+"　"+r.Transport+"　"+r.Target).ToArray();
        }
        bool SameProgram(BaselineRow r) {return string.Equals(r.Path,Path,StringComparison.OrdinalIgnoreCase);}
        internal bool Current(BaselineRow[] all) {
            // Polling continues during a modal confirmation. Recheck the exact rows before commit.
            var current=new System.Collections.Generic.HashSet<BaselineRow>(all.Where(SameProgram));
            return current.SetEquals(snapshot);
        }
        internal Window Build(string action) {
            var panel=new StackPanel();
            var frame=new Border {Background=Brushes.White,Child=panel,Padding=new Thickness(22)};
            var dialog=new Window {Title="澄盾 · "+action,Width=600,SizeToContent=SizeToContent.Height,
                WindowStartupLocation=WindowStartupLocation.CenterOwner,ResizeMode=ResizeMode.NoResize,
                FontFamily=new FontFamily("Microsoft YaHei UI"),FontSize=14,Content=frame,ShowInTaskbar=false};
            panel.Children.Add(new TextBlock {Text=Summary,FontSize=16,Foreground=Brushes.DarkSlateGray,FontWeight=FontWeights.Bold,TextWrapping=TextWrapping.Wrap});
            panel.Children.Add(new TextBox {Text=Path,IsReadOnly=true,TextWrapping=TextWrapping.Wrap,MaxHeight=64,
                VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Margin=new Thickness(0,10,0,10),Padding=new Thickness(6)});
            var list=new ListBox {ItemsSource=Details,Height=180,Margin=new Thickness(0,6,0,0)};
            panel.Children.Add(new Expander {Header="核对全部对端（含隐藏项）",Content=list,IsExpanded=true});
            panel.Children.Add(new TextBlock {Text="纳入基线只改变对端比较结果，不会放行连接或关闭异常提醒。",
                TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,12,0,16)});
            var controls=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
            var commit=new Button {Content="确认"+action,Padding=new Thickness(15,7,15,7),Background=Brushes.Teal,Foreground=Brushes.White};
            var cancel=new Button {Content="取消",IsCancel=true,IsDefault=true,Padding=new Thickness(15,7,15,7),Margin=new Thickness(10,0,0,0)};
            commit.Click+=(s,e)=>dialog.DialogResult=true;
            cancel.Click+=(s,e)=>dialog.DialogResult=false;
            dialog.Loaded+=(s,e)=>cancel.Focus();
            controls.Children.Add(commit);controls.Children.Add(cancel);panel.Children.Add(controls);
            return dialog;
        }
    }

    public sealed partial class Shell {
        void FinishBaseline(BaselineRow p,string action,bool ok,string info) {
            if(ok) Record("基线",action+"　·　"+p.Program,p.Path+"\n"+info);
            else MessageBox.Show(Window,"记录已变化，请重新选择程序。");
            UpdateBaseBadge();FilterBaseline();
            if(ok)SaveHistory(true);
        }
        void AcceptSelected() {
            var p=SelectedPeer;
            if(p==null || p.State=="基线内") return;
            string info=p.Transport+"　"+p.Target;
            if(!Confirm("仅纳入所选对端",p.Path+"\n\n"+info+"\n\n仅将这一项加入基线。"+
                (p.State=="观察中"?"本程序的其他已观察对端将标为新对端。":"其余新对端仍需核对。")+
                "\n此操作不会放行或阻止连接。")) return;
            FinishBaseline(p,"纳入单个对端",baseline.AcceptEndpoint(p),info);
        }
        void EditBaseline(bool clear) {
            var p=SelectedPeer;if(p==null)return;
            if(clear) {
                if(Confirm("取消基线",p.Path+"\n\n保留观测历史，停止比较此程序。"))
                    FinishBaseline(p,"取消基线",baseline.ClearBaseline(p.Path),"保留观测历史");
                return;
            }
            var preview=new BaselinePreview(p,baseline.Rows,Get<DataGrid>("BaselineGrid").Items.Cast<BaselineRow>().ToArray());
            var action=p.State=="观察中"?"建立整组基线":"更新整组基线";
            var dialog=preview.Build(action);dialog.Owner=Window;
            if(dialog.ShowDialog()!=true)return;
            if(!preview.Current(baseline.Rows)) {
                MessageBox.Show(Window,"确认期间对端发生变化，请重新核对后再更新。");return;
            }
            FinishBaseline(p,action,baseline.SetBaseline(p.Path),preview.Summary);
        }
        void ForgetProgram() {
            var p=SelectedPeer;if(p==null)return;
            var snapshot=baseline.Rows.Where(x=>string.Equals(x.Path,p.Path,StringComparison.OrdinalIgnoreCase)).ToArray();
            if(!Confirm("清除此程序记录",p.Path+"\n\n清除该路径的基线和全部 "+snapshot.Length+
                " 条观测记录（包括隐藏项）。时间线、提醒和防火墙规则保留。程序仍在联网时，下一轮将重新观察。"))return;
            if(snapshot.Length!=baseline.Rows.Count(x=>string.Equals(x.Path,p.Path,StringComparison.OrdinalIgnoreCase))) {
                MessageBox.Show(Window,"对端发生变化，请重新核对。");return;
            }
            int removed=baseline.RemoveProgram(p.Path);
            FinishBaseline(p,"清除程序基线及观测",removed>0,"清除 "+removed+" 条记录");
        }
    }
}
