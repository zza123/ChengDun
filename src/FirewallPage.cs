using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Controls;
using Microsoft.Win32;

namespace ChengDun {
    public sealed partial class Shell {
        string ruleError;
        async void ReadRules() {
            if(loadingRules || editingRules || disposed) return;
            loadingRules=true;RuleSelection();ActionState();BaselineSelection();
            Set("RuleSummary","正在读取 Windows 防火墙规则…");
            try {
                var snapshot=await Task.Run(()=>{using(var store=new WindowsFirewall()) return store.Read();});
                if(!disposed) {loadingRules=false;ApplyRules(snapshot);}
            } catch(Exception ex) {
                if(!disposed) {loadingRules=false;RuleReadFailed(ex);}
            } finally {
                loadingRules=false;
                if(!disposed) {BaselineSelection();ActionState();}
            }
        }
        internal void RuleReadFailed(Exception ex) {
            haveRules=false;
            ruleError="未能读取规则，请检查系统服务与权限后点击“刷新规则”重试。"+ex.GetType().Name;
            rules=new List<FirewallRow>();
            FilterRules();
            if(Page==9) RefreshPrograms();
        }
        internal void ApplyRules(List<FirewallRow> snapshot) {
            haveRules=true;
            ruleError=null;
            rules=snapshot;FilterRules();
            if(Page==9) RefreshPrograms();
        }
        void FilterRules() {
            var grid=Get<DataGrid>("FirewallGrid");
            var selected=SelectedRule;
            bool owned=Get<CheckBox>("OwnedRules").IsChecked==true;
            string q=Get<TextBox>("RuleSearch").Text.Trim();
            var rows=rules.Where(r=>(!owned || r.Owned) && (r.DisplayName+" "+r.Name+" "+r.Application+" "+r.Decision+" "+r.Direction)
                .IndexOf(q,StringComparison.OrdinalIgnoreCase)>=0).OrderByDescending(r=>r.Owned).ThenBy(r=>r.Name).ToArray();
            grid.ItemsSource=rows;
            grid.SelectedItem=rows.FirstOrDefault(r=>selected!=null && r.Name==selected.Name && r.Application==selected.Application)
                ??rows.FirstOrDefault();
            Set("RuleSummary",loadingRules?"正在读取 Windows 防火墙规则…":ruleError??
                ("显示 "+rows.Length+" / "+rules.Count+" 条规则　·　澄盾可撤销 "+rules.Count(x=>x.Owned)+" 条"));
            Get<TextBlock>("RuleSummary").Foreground=ruleError==null || loadingRules?
                System.Windows.Media.Brushes.SlateGray:System.Windows.Media.Brushes.SaddleBrown;
            RuleSelection();
        }
        void RuleSelection() {
            var row=SelectedRule;
            bool ready=!loadingRules && !editingRules && !changing && ruleError==null;
            Enable("RestrictFile",ready);
            Enable("UndoRule",ready && row!=null && row.Owned);
            Set("RuleDetail",row==null?(loadingRules?"正在读取规则…":ruleError==null?"暂无匹配规则。":"无法确定当前规则数量。"):row.Name+"　·　"+row.Scope+"\n"+row.Target+
                (row.Owned?"":"\n此规则仅供查看。"));
        }
        void ChooseRestriction() {
            var dialog=new OpenFileDialog {Title="选择要限制出站连接的应用",Filter="本机应用|*.exe",CheckFileExists=true,DereferenceLinks=false};
            if(dialog.ShowDialog(Window)==true) EditRule(dialog.FileName,Guid.Empty);
        }
        async void EditRule(string path,Guid id) {
            if(editingRules || loadingRules || changing || disposed || ruleError!=null) return;
            bool undo=id!=Guid.Empty;
            editingRules=true;
            Get<ListBox>("Nav").SelectedIndex=7;
            RuleSelection();DnsButtons();BaselineSelection();
            string target=Path.GetFileName(path),title=undo?"撤销限制":"添加出站限制";
            Set("RuleResult","等待管理员确认…");
            string result;
            try {
                string arguments=undo?"--undo-restriction "+id.ToString("N"):"--restrict-app \""+Firewall.Validate(path)+"\"";
                var info=new ProcessStartInfo(Assembly.GetExecutingAssembly().Location,arguments)
                    {UseShellExecute=true,Verb="runas",WorkingDirectory=Environment.SystemDirectory};
                int code=await Task.Run(()=>{using(var proc=Process.Start(info)){proc.WaitForExit();return proc.ExitCode;}});
                result=code==0?(undo?"已撤销这条澄盾规则。":"已写入并核对出站规则。实际效果取决于系统策略。"):
                    code==2?"已取消，未修改规则。":"操作未完成，请检查刷新后的规则列表。";
                if(code==0) {
                    Get<TextBox>("RuleSearch").Clear();
                    Get<CheckBox>("OwnedRules").IsChecked=true;
                }
            } catch(Win32Exception ex) {
                result=ex.NativeErrorCode==1223?"已取消授权，未修改规则。":"授权未完成。"+ex.Message;
            } catch(Exception ex) {result="操作未完成。"+ex.Message;}
            finally {editingRules=false;DnsButtons();}
            if(disposed) return;
            Set("RuleResult",result);Record("防火墙",title+"　·　"+target,result);
            ReadRules();
        }
    }
}
