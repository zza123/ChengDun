using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace ChengDun {
    public sealed partial class Shell {
        bool haveRules;
        ProgramReview SelectedProgram {get{return Get<DataGrid>("ProgramGrid").SelectedItem as ProgramReview;}}
        static bool SameProgram(string a,string b) {return string.Equals(a,b,StringComparison.OrdinalIgnoreCase);}
        void InitProgramPage() {
            Click("GoPrograms",()=>Get<ListBox>("Nav").SelectedIndex=9);
            Get<TextBox>("ProgramSearch").TextChanged+=(s,e)=>RefreshPrograms();
            Get<CheckBox>("FocusPrograms").Checked+=(s,e)=>RefreshPrograms();
            Get<CheckBox>("FocusPrograms").Unchecked+=(s,e)=>RefreshPrograms();
            Get<DataGrid>("ProgramGrid").SelectionChanged+=(s,e)=>ProgramSelection();
            Click("ProgramBaseline",()=>{
                var item=SelectedProgram;
                if(item==null || item.Endpoints==0)return;
                Get<CheckBox>("Outliers").IsChecked=false;
                Get<TextBox>("BaselineSearch").Text=item.Path;exactPath=item.Path;
                Get<ListBox>("Nav").SelectedIndex=6;
            });
            Click("ProgramInspect",()=>{
                var item=SelectedProgram;
                if(item!=null && Signature.ProgramFile(item.Path))InspectFile(item.Path);
            });
            Click("ProgramAlerts",()=>OpenProgramAlert(false));
            Click("ProgramUrgent",()=>OpenProgramAlert(true));
        }
        void OpenProgramAlert(bool urgent) {
            var item=SelectedProgram;if(item==null)return;
            var notice=LatestFor(item.Path,urgent);
            if(notice==null){RefreshPrograms();return;}
            Get<ListBox>("Nav").SelectedIndex=2;
            var grid=Get<DataGrid>("Events");
            grid.SelectedItem=notice;grid.ScrollIntoView(notice);
        }
        Notice LatestFor(string path,bool urgent=false) {
            return alerts.Where(n=>SameProgram(n.ProgramPath,path) && (!urgent || (n.Level??"").Trim()=="优先核实"))
                .OrderByDescending(n=>n.When).FirstOrDefault();
        }
        void RefreshPrograms() {
            var grid=Get<DataGrid>("ProgramGrid");var prior=SelectedProgram;
            var all=ProgramReview.Build(baseline.Rows,alerts,startup.Current.Select(x=>x.ProgramPath),
                rules.Where(x=>x.Owned).Select(x=>x.Application),baseline.IncompletePaths);
            string q=Get<TextBox>("ProgramSearch").Text.Trim();
            bool focus=Get<CheckBox>("FocusPrograms").IsChecked==true;
            var rows=all.Where(x=>(!focus || x.Priority!="观察中" && !x.HistoryOnly) &&
                (x.Program+" "+x.Path).IndexOf(q,StringComparison.OrdinalIgnoreCase)>=0).ToArray();
            grid.ItemsSource=rows;
            grid.SelectedItem=rows.FirstOrDefault(x=>prior!=null && SameProgram(x.Path,prior.Path))??rows.FirstOrDefault();
            Set("ProgramSummary","显示 "+rows.Length+" / "+all.Length+" 个程序　·　优先核实 "+all.Count(x=>x.Priority=="优先核实")+
                "　·　建议核对 "+all.Count(x=>x.Priority=="建议核对")+"　·　"+DateTime.Now.ToString("HH:mm:ss")+" 更新");
            ProgramSelection();
        }
        void ProgramSelection() {
            var item=SelectedProgram;
            Get<TextBox>("ProgramPath").Text=item==null?"暂无匹配的程序":item.Path;
            Enable("ProgramBaseline",item!=null && item.Endpoints>0);
            Enable("ProgramInspect",item!=null && !inspecting && Signature.ProgramFile(item.Path));
            Enable("ProgramAlerts",item!=null && item.Alerts>0);
            Get<Button>("ProgramUrgent").Visibility=item!=null && item.Urgent>0?Visibility.Visible:Visibility.Collapsed;
            if(item==null) {
                Set("ProgramDetail","只归并能确认路径的联网记录和本次提醒。未识别路径的提醒仍可在异常提醒页查看。");return;
            }
            var first=LatestFor(item.Path);
            var links=baseline.Rows.Where(x=>SameProgram(x.Path,item.Path)).ToArray();
            var seen=links.Count(x=>x.Samples>0);
            string context=(item.Startup?"已匹配启动项":startup.Current.Length==0 || startup.Warning!=""?"启动项信息不完整":"未匹配启动项")+
                "　·　"+(ruleError!=null?"规则读取失败":!haveRules?"尚未读取防火墙规则":item.Restricted?"有澄盾出站规则":"未匹配澄盾出站规则")+
                "　·　"+(reviewed!=null && SameProgram(reviewed.File,item.Path)?"最近核验　"+reviewed.Status:"暂无当前签名结果");
            var extra=links.Where(x=>x.State=="新对端").OrderByDescending(x=>x.Last).Take(3).Select(x=>x.Transport+" "+x.Target);
            Set("ProgramDetail",item.Reason+"。"+item.Advice+"\n"+context+
                "\n"+(item.Incomplete?"本次已记录 "+seen+" 个对端，另有观测未能比较":item.HistoryOnly?"已恢复基线，本次尚未观测":"本次观测 "+seen+" 个对端")+(first==null?"":"　·　最近提醒　"+first.Clock+" "+first.Title)+
                (item.NewCount==0?"":"\n新对端示例　"+string.Join("、",extra)));
        }
    }
}
