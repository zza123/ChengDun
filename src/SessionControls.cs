using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;

namespace ChengDun {
    // Counts only. No paths, addresses or individual event details in lock-screen notifications.
    internal sealed class ToastBatch {
        int alerts,urgent,changes,targets,readers;
        Notice pending;
        internal Notice Delivered {get;private set;}
        internal void AddAlert(Notice item) {
            bool priority=item.Level=="优先核实";
            if(priority || urgent==0) pending=item;
            Add(2,1,priority);
        }
        DateTime last;
        bool wasUrgent;
        internal void Add(int page,int count,bool priority=false) {
            if(count<=0)return;
            if(page==2){alerts+=count;if(priority)urgent+=count;}
            else if(page==4)changes+=count;
            else if(page==6)targets+=count;
            else if(page==11)readers+=count;
        }
        internal string Take(DateTime now,bool locked,int mode,out int page,out bool priority) {
            page=0;priority=urgent>0;
            if(mode==2){Clear();return null;}
            if(mode==1){alerts=urgent;targets=changes=readers=0;}
            if(locked || alerts+changes+targets+readers==0)return null;
            if(last<=now && (now-last).TotalSeconds<30 && (!priority || wasUrgent))return null;
            page=alerts>0?2:changes>0?4:targets>0?6:11;
            string text=string.Join("，",new[]{
                alerts==0?null:"提醒 "+alerts+" 条"+(urgent>0?"（优先核实 "+urgent+" 条）":""),
                changes==0?null:"启动项变化 "+changes+" 项",targets==0?null:"新对端 "+targets+" 个",
                readers==0?null:"关注目录首次读取程序 "+readers+" 个"}.Where(x=>x!=null));
            Delivered=page==2?pending:null;last=now;wasUrgent=priority;Clear();
            return text+"。请打开澄盾核对。";
        }
        internal void Clear(){pending=null;alerts=urgent=changes=targets=readers=0;}
    }
    public sealed partial class Shell {
        readonly ToastBatch batch=new ToastBatch();
        bool mapNotification;
        volatile bool locked;
        bool sessionEvents;
        void ObserveSession() {
            try {SystemEvents.SessionSwitch+=OnSwitch;sessionEvents=true;}
            catch {Set("ToastHint","未能接收锁屏通知，本次不显示托盘弹窗。应用内提醒仍在。");}
        }
        void OnSwitch(object sender,SessionSwitchEventArgs e) {
            switch(e.Reason) {
                case SessionSwitchReason.SessionLock:
                case SessionSwitchReason.ConsoleDisconnect:
                case SessionSwitchReason.RemoteDisconnect:locked=true;break;
                case SessionSwitchReason.SessionUnlock:
                case SessionSwitchReason.ConsoleConnect:
                case SessionSwitchReason.RemoteConnect:locked=false;break;
            }
        }
        void FlushNotifications() {
            if(tray==null || !sessionEvents)return;
            int page;bool priority;
            string msg=batch.Take(DateTime.UtcNow,locked,Get<ComboBox>("ToastMode").SelectedIndex,out page,out priority);
            if(msg==null)return;
            try {
                mapNotification=false;toastPage=page;toastTarget=batch.Delivered;
                tray.ShowBalloonTip(5000,priority?"澄盾 · 优先核实":"澄盾 · 活动摘要",msg,
                    priority?System.Windows.Forms.ToolTipIcon.Warning:System.Windows.Forms.ToolTipIcon.Info);
            } catch {Set("ToastHint","托盘通知不可用。请在应用内查看提醒和时间线。");}
        }
        void CaptureState() {
            var button=Get<Button>("Start");
            button.Content=bridge.Running?"停止增强监测":"开启增强监测";
            Enable("Choose",!bridge.Running);Enable("Forget",!bridge.Running);
            Set("CaptureState",bridge.Status);
        }
        void InitAccess() {
            Get<ComboBox>("ToastMode").SelectionChanged+=(s,e)=>batch.Clear();
            string[] names={"安全概览","实时联网","异常提醒","Quad9 拦截","启动项监测","签名核验","联网基线","防火墙","安全时间线","程序核对","监测设置","隐私与 AI"};
            var nav=Get<ListBox>("Nav");
            AutomationProperties.SetName(nav,"页面导航");
            for(int i=0;i<nav.Items.Count;i++)AutomationProperties.SetName((ListBoxItem)nav.Items[i],names[i]);
            foreach(var pair in new[]{"Search|实时联网搜索","ProgramSearch|程序或路径","LaunchFilter|启动项搜索",
                "BaselineSearch|基线搜索","RuleSearch|规则搜索","TimelineSearch|事件或详情","TimelineKind|事件类别",
                "Device|选择网卡","HistoryDays|时间线保存期限","ToastMode|托盘通知范围","ProgramPath|选中程序路径",
                "ReviewHash|文件 SHA256","NetTip|连接说明","Peers|实时连接","Checks|防护项目","ProgramGrid|程序核对列表",
                "Events|异常提醒列表","TimelineGrid|安全时间线列表","LaunchList|启动项列表",
                "BaselineGrid|联网基线列表","FirewallGrid|防火墙规则列表"}) {
                var fields=pair.Split('|');
                AutomationProperties.SetName(Get<FrameworkElement>(fields[0]),fields[1]);
            }
            foreach(string key in new[]{"GoNet","GoAlerts","GoDns"}) {
                var card=Get<Border>(key);
                int page=key=="GoNet"?1:key=="GoAlerts"?2:3;
                card.Focusable=true;
                AutomationProperties.SetName(card,"查看"+names[page]);
                card.KeyDown+=(s,e)=>{
                    if(e.Key==Key.Enter || e.Key==Key.Space) {nav.SelectedIndex=page;e.Handled=true;nav.Focus();}
                };
            }
            Window.PreviewKeyDown+=(s,e)=>{
                if(Keyboard.Modifiers!=ModifierKeys.Control)return;
                if(e.Key==Key.L){nav.Focus();((ListBoxItem)nav.SelectedItem).Focus();e.Handled=true;}
                if(e.Key==Key.F) {
                    string key=Page==1?"Search":Page==4?"LaunchFilter":Page==6?"BaselineSearch":
                        Page==7?"RuleSearch":Page==8?"TimelineSearch":Page==9?"ProgramSearch":null;
                    if(key!=null){var input=Get<TextBox>(key);input.Focus();input.SelectAll();e.Handled=true;}
                }
            };
        }
    }
}
