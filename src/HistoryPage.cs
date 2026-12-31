using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace ChengDun {
    public sealed partial class Shell {
        readonly DispatcherTimer saveTimer=new DispatcherTimer {Interval=TimeSpan.FromMinutes(1)};
        static readonly int[] periods={0,7,30,90};
        HistoryVault vault;
        string historyRoot;
        int historyDays,savedRevision;
        bool keepBaseline,historyBlocked,retrySave;
        bool Saving {get{return historyDays>0 || keepBaseline;}}
        void InitHistory() {
            Get<ComboBox>("HistoryDays").ItemsSource=new[]{"不保存时间线","保留 7 天","保留 30 天","保留 90 天"};
            saveTimer.Tick+=(s,e)=>SaveHistory(false);
            Click("SaveOptions",ApplyHistoryOptions);
            Click("DeleteHistory",DeleteHistory);
            Click("RetryHistory",()=>{if(historyBlocked)LoadHistory(historyRoot);});
            Click("PrivacyPage",()=>{
                Get<ListBox>("Nav").SelectedIndex=10;
                Get<ScrollViewer>("Settings").ScrollToTop();
            });
            RefreshOptions();HistoryStatus("");
        }
        void RefreshOptions() {
            Get<ComboBox>("HistoryDays").SelectedIndex=Array.IndexOf(periods,historyDays);
            Get<CheckBox>("KeepBaseline").IsChecked=keepBaseline;
            Enable("DeleteHistory",vault!=null && vault.Locked);
            Enable("SaveOptions",!historyBlocked);
            Get<ComboBox>("HistoryDays").IsEnabled=!historyBlocked;
            Get<CheckBox>("KeepBaseline").IsEnabled=!historyBlocked;
            Get<Button>("RetryHistory").Visibility=historyBlocked?Visibility.Visible:Visibility.Collapsed;
        }
        void HistoryStatus(string message,bool failure=false) {
            string status=(historyDays==0?"时间线仅本次会话":"时间线保留 "+historyDays+" 天")+
                (keepBaseline?"　·　保存已确认的基线":"　·　基线仅本次会话");
            Set("HistoryState",status+(message==""?"":"\n"+message));
            Get<TextBlock>("HistoryState").Foreground=failure?System.Windows.Media.Brushes.SaddleBrown:System.Windows.Media.Brushes.Teal;
            Get<Button>("PrivacyPage").Content=failure?"保存异常":Saving?"保存设置":"仅本次";
            Get<Button>("StorageError").Visibility=failure?Visibility.Visible:Visibility.Collapsed;
        }
        void LoadHistory(string root) {
            bool retry=historyBlocked;
            historyRoot=root;
            if(vault!=null)vault.Dispose();
            try {
                vault=new HistoryVault(root);
                var state=vault.Open(DateTime.UtcNow);
                if(state==null) {
                    historyBlocked=false;
                    if(retry)HistoryStatus("未找到本地记录。本次会话保持在内存中。");
                } else {
                    int current=timeline.Count;
                    if(retry && !state.Baseline.MergeSession(baseline)) {
                        vault.Dispose();
                        HistoryStatus("合并已确认对端会超过 4096 个。原文件未改动，请先清理本次会话中不再需要的基线后重试。",true);
                        return;
                    }
                    timeline.Restore(state.Events);
                    baseline=state.Baseline;
                    historyDays=state.Days;keepBaseline=state.KeepBaseline;
                    historyBlocked=false;
                    savedRevision=retry?-1:timeline.Revision;
                    UpdateBaseBadge();
                    int restored=timeline.Count-current;
                    if((state.Pruned || retry) && !SaveHistory(true))return;
                    HistoryStatus("已恢复 "+restored+" 条历史"+(retry?"，本次记录已合并":"")+"。已确认对端 "+baseline.Accepted.Length+" 个。");
                }
            } catch(Exception ex) {
                historyBlocked=true;
                bool invalid=ex is InvalidDataException || ex is EndOfStreamException ||
                    ex is System.Security.Cryptography.CryptographicException ||
                    ex is FormatException || ex is ArgumentException;
                bool acquired=vault!=null && vault.Locked;
                if(!invalid && acquired)vault.Dispose();
                string reason=ex is UnauthorizedAccessException?"没有读取权限，请检查文件权限":
                    invalid?"无法验证记录格式或解密，请核对账户和备份":
                    ex is IOException?(acquired?"记录暂时无法读取，可能正被占用":"记录不可用，可能已由其他窗口打开"):
                    "读取未完成，请检查本地文件";
                HistoryStatus(reason+"。原文件已保留，重试成功后按原设置合并并保存本次记录。",true);
            } finally {RefreshOptions();}
        }
        void ApplyHistoryOptions() {
            int index=Get<ComboBox>("HistoryDays").SelectedIndex;
            if(index<0 || historyBlocked || vault==null)return;
            int days=periods[index];bool keep=Get<CheckBox>("KeepBaseline").IsChecked==true;
            if(days==0 && !keep) {
                if(Saving)DeleteHistory();
                else HistoryStatus("未启用本地保存。");
                return;
            }
            string description=(days>0?"时间线包含程序路径、地址、DNS 变化及核对标记。最多保存最近 "+days+" 天的 500 条记录。":"不保存时间线。")+
                (keep?"\n保存已确认的路径、协议、IP 和端口，直到取消、清理或关闭此选项。同路径程序更新后仍按原基线比较。":"\n不保存联网基线。")+
                "\n\n应用后会包含当前已有记录，缩短期限或关闭某项会移除对应的过期或停用数据。退出和卸载不会自动删除文件。确认应用吗？";
            if(!Confirm("本地保存",description)){RefreshOptions();return;}
            CommitOptions(days,keep);
        }
        internal bool CommitOptions(int days,bool keep) {
            if(historyBlocked || vault==null)return false;
            try {
                vault.Save(timeline,baseline,days,keep,DateTime.UtcNow);
                historyDays=days;keepBaseline=keep;
                if(days==0)timeline.DropPrior();else timeline.Expire(DateTime.UtcNow,days);
                savedRevision=timeline.Revision;retrySave=false;
                Get<CheckBox>("PriorOnly").IsChecked=false;
                HistoryStatus("设置和记录已保存。更改约每分钟及正常退出时写入。");
                return true;
            } catch(Exception) {
                HistoryStatus("未能保存设置。请核对磁盘空间、文件权限及其他窗口。原设置保持不变。",true);
                return false;
            } finally {RefreshOptions();}
        }
        bool SaveHistory(bool force) {
            if(!Saving || historyBlocked || vault==null)return true;
            int revision=timeline.Revision;
            timeline.Expire(DateTime.UtcNow,historyDays);
            if(revision!=timeline.Revision && Page==8)FilterTimeline();
            if(!force && !retrySave && (historyDays==0 || savedRevision==timeline.Revision))return true;
            try {
                vault.Save(timeline,baseline,historyDays,keepBaseline,DateTime.UtcNow);
                savedRevision=timeline.Revision;retrySave=false;
                HistoryStatus("最近保存　"+DateTime.Now.ToString("HH:mm:ss"));
                return true;
            } catch(Exception) {
                retrySave=true;
                HistoryStatus("本次保存失败，磁盘上可能仍有旧记录。将自动重试，请检查空间和权限。",true);
                return false;
            }
        }
        void DeleteHistory() {
            if(vault==null || !vault.Locked)return;
            if(!Confirm("关闭并删除本地记录","删除澄盾当前账户的历史文件、已保存的基线和保存设置。已载入的历史事件将移除，本次会话的观测、提醒和内存中的基线保留到退出。DNS 和防火墙不受影响。此操作无法撤销。")){RefreshOptions();return;}
            EraseHistory();
        }
        internal bool EraseHistory() {
            if(vault==null || !vault.Locked)return false;
            try {
                vault.Delete();
                historyDays=0;keepBaseline=false;historyBlocked=false;retrySave=false;
                timeline.DropPrior();Get<CheckBox>("PriorOnly").IsChecked=false;
                HistoryStatus("已删除本地记录。内存中的基线保留到退出，可在联网基线页重置。");
                return true;
            } catch(Exception) {
                HistoryStatus("删除失败，请核对文件权限后重试。",true);return false;
            } finally {
                RefreshOptions();
            }
        }
    }
}
