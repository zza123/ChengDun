using System;
using System.Windows;
using System.Windows.Controls;

namespace ChengDun {
    public sealed partial class Shell {
        void FitPages(double height) {
            bool compact=height<685;
            Get<Border>("HealthPanel").Padding=compact?new Thickness(16,6,16,6):new Thickness(23,20,23,20);
            Get<TextBlock>("HealthLabel").Visibility=compact?Visibility.Collapsed:Visibility.Visible;
            Get<FrameworkElement>("SummaryCards").Margin=compact?new Thickness(0,6,0,6):new Thickness(0,14,0,16);
            foreach(var key in new[]{"GoNet","GoAlerts","GoDns","CheckPanel","LaunchPanel","LaunchDetailsPanel"})
                Get<Border>(key).Padding=compact?new Thickness(14,6,14,6):new Thickness(20,16,20,16);
            Get<TextBlock>("Count").FontSize=Get<TextBlock>("Warnings").FontSize=compact?21:31;
            Get<TextBlock>("DnsBrief").Margin=compact?new Thickness(0,3,0,0):new Thickness(0,10,0,5);
            Get<FrameworkElement>("LaunchTools").Margin=compact?new Thickness(0,5,0,5):new Thickness(0,13,0,12);
            Get<ScrollViewer>("LaunchScroll").MaxHeight=compact?46:95;
            Get<TextBlock>("LaunchHelp").Visibility=compact?Visibility.Collapsed:Visibility.Visible;
        }
        static bool CanFollow(Peer p) {
            return p!=null && p.Start!=default(DateTime) && !string.IsNullOrWhiteSpace(p.Location) && p.Scope=="公网";
        }
        void PeerSelection() {
            var p=Get<DataGrid>("Peers").SelectedItem as Peer;
            Enable("CheckPeer",!inspecting && p!=null && Signature.ProgramFile(p.Location));
            Enable("SeeBaseline",CanFollow(p));
            Get<Button>("SeeBaseline").ToolTip=CanFollow(p)?"按完整路径查看联网基线":
                p==null?"请先选中一条公网连接":p.Scope!="公网"?"基线仅记录公网对端":"缺少进程路径或启动时间，无法定位基线";
            var tip=Get<TextBox>("NetTip");
            string info=p==null?"选择连接查看进程路径。发送量一栏的横线表示没有可用统计。":
                p.Scope+"  ·  "+p.Target+"  ·  "+(p.Site=="—"?"无域名线索":"DNS 线索 "+p.Site)+"\n"+
                (string.IsNullOrWhiteSpace(p.Location)?"无法取得进程路径":p.Location);
            if(tip.Text!=info) {tip.Text=info;tip.ScrollToHome();}
        }
        void OpenOriginal() {
            var row=SelectedEntry;
            if(row==null || row.Original==null)return;
            var n=row.Original;
            var grid=Get<DataGrid>("Events");
            if(!grid.Items.Contains(n)) {
                MessageBox.Show(Window,n.Program+"\n"+n.Identity+"\n\n"+n.Evidence+"\n\n"+n.Advice,"澄盾 · 原提醒已移出最近列表");
                return;
            }
            Get<ListBox>("Nav").SelectedIndex=2;
            grid.SelectedItem=n;grid.ScrollIntoView(n);
        }
    }
}
