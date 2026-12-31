using System;
using System.Linq;
using System.Windows.Controls;

namespace ChengDun {
    public sealed partial class Shell {
        Notice toastTarget;
        void FocusAlert(Notice target) {
            var grid=Get<DataGrid>("Events");
            grid.SelectedItem=target!=null && alerts.Contains(target)?target:null;
            Detail();
            if(grid.SelectedItem!=null)grid.ScrollIntoView(target);
            else Set("Evidence","通知对应的提醒已移出列表，请查看时间线。");
        }
        static void RefreshRows(DataGrid grid,System.Collections.IEnumerable rows) {
            var order=grid.Items.SortDescriptions.ToArray();
            var directions=grid.Columns.Select(c=>c.SortDirection).ToArray();
            var scroll=grid.Template==null?null:grid.Template.FindName("DG_ScrollViewer",grid) as ScrollViewer;
            double offset=scroll==null?0:scroll.VerticalOffset;
            grid.ItemsSource=rows;
            if(order.Length>0) {
                using(grid.Items.DeferRefresh()) {
                    grid.Items.SortDescriptions.Clear();
                    foreach(var item in order) grid.Items.SortDescriptions.Add(item);
                }
                for(int i=0;i<directions.Length;i++)grid.Columns[i].SortDirection=directions[i];
            }
            if(scroll!=null && offset>0)scroll.ScrollToVerticalOffset(offset);
        }
        void PendingAlerts() {
            Get<ComboBox>("TimelineKind").SelectedItem="提醒";
            Get<TextBox>("TimelineSearch").Clear();
            Get<CheckBox>("PriorOnly").IsChecked=false;
            Get<CheckBox>("PendingOnly").IsChecked=true;
            Get<ListBox>("Nav").SelectedIndex=8;
            var grid=Get<DataGrid>("TimelineGrid");
            if(grid.Items.Count>0) {
                grid.SelectedIndex=0;
                grid.ScrollIntoView(grid.SelectedItem);
            }
        }
        void NextPending() {
            var grid=Get<DataGrid>("TimelineGrid");
            var pending=grid.Items.Cast<TimelineEntry>().Where(x=>!x.Reviewed).ToArray();
            if(pending.Length==0)return;
            grid.SelectedItem=pending[(Array.IndexOf(pending,SelectedEntry)+1)%pending.Length];
            grid.ScrollIntoView(grid.SelectedItem);
        }
    }
}
