using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Controls;

namespace ChengDun {
    public sealed partial class Shell {
        Insights insights=new Insights();
        InsightFiles insightFiles;
        FileStream dayLock;
        bool share,retain,wantExplanation;
        DateTime nextPublish,nextPersist,nextExplain,nextUi,nextScan;
        internal static string ClientConfig(string dir) {
            return InsightFiles.Json(new{mcpServers=new{chengdun=new{command=Path.Combine(dir,"ChengDun.Mcp.exe"),args=new string[0]}}});
        }
        void InitIntelligence(){
            Get<TextBox>("McpConfig").Text=ClientConfig(AppDomain.CurrentDomain.BaseDirectory);
            Click("ReviewPending",PendingAlerts);
            Click("ToggleMcp",ToggleShare);
            Click("KeepDays",()=>{
                if(!Confirm("保留最近七天","在本机加密保留最近七个本地日的程序名、路径编号、核验版本编号、统计、脱敏发送记录和监测缺口。与时间线分开管理。"))return;
                try {PersistDays();retain=true;RefreshIntelligence();}catch{Job("日报保存失败。请检查磁盘和权限。");}
            });
            Click("EraseDays",()=>{
                if(!Confirm("删除独立日报","删除已保留的日报和当前统计，停止共享。已保存的时间线不受影响。"))return;
                try{
                    share=false;retain=false;
                    insightFiles.Delete("mcp-live");insightFiles.Delete("days");
                    insights.Days.Clear();insights.SampleUtc=null;insights.ShareId=null;evidenceId=null;
                    Get<ComboBox>("EvidenceDayPick").IsDropDownOpen=false;
                    Get<ComboBox>("EvidenceAppPick").IsDropDownOpen=false;
                    wantExplanation=false;RefreshIntelligence();Job("独立日报已删除。隐私地图与体检摘要仍保留。");
                }catch{Job("删除失败。请检查文件占用或权限。");}
            });
            Click("ReadAudit",()=>{
                try{var logs=insightFiles.Read<List<string>>("operations");
                    Set("AuditLog",logs==null?"暂无操作记录":string.Join("\n",logs));}
                catch{Job("操作记录无法读取。");}
            });
            Click("ClearAudit",()=>{
                if(!Confirm("清除操作记录","删除本机 AI 请求与智能体调用的审计记录？"))return;
                try{insightFiles.ClearAudit();Set("AuditLog","已清空。");}catch{Job("清除失败。");}
            });
            Get<ComboBox>("DayPick").SelectionChanged+=(s,e)=>DisplayDay();
            Get<DataGrid>("DayApps").SelectionChanged+=(s,e)=>AppFacts();
            BindModel();BindCatalog();BindEvidence();
            RefreshIntelligence();
        }
        void StartIntelligence(){
            try{
                insightFiles=new InsightFiles(InsightFiles.Root);
                dayLock=insightFiles.Writer();
                insightFiles.Delete("mcp-live");
                LoadModel();
                var saved=insightFiles.Read<List<EvidenceDay>>("days");
                if(saved!=null){
                    var data=new Insights{Days=saved};data.Day(DateTime.Now);
                    insights=data;retain=true;
                    if(insights.Day(DateTime.Today).Samples>0)CountGap(new GapRecord{
                        Recorded=EvidenceTime.Local(DateTime.UtcNow),Reason="本日重新启动监测，期间未连续采样"});
                }
            }catch{Job("独立日报或模型配置未载入。请检查其他实例、权限或文件状态。");}
            RefreshIntelligence();
        }
        void CountStartup(int changes){
            if(changes<=0)return;
            var d=insights.Day(DateTime.Now);d.StartupChanges+=changes;
            d.Event("启动项变化 "+changes+" 项");
            foreach(var item in startup.Changes.Take(changes)){
                var p=insights.App(d,item.ProgramPath);
                if(p!=null){p.Startup++;d.AddEvidence(p,"启动项变化");}
            }
        }
        void CountChanges(IEnumerable<BaselineRow> rows){
            foreach(var row in rows){
                var d=insights.Day(DateTime.Now);var p=insights.App(d,row.Path);
                if(p!=null){p.NewEndpoints++;d.AddEvidence(p,"基线外新对端");}else d.MissingEndpoints++;
            }
        }
        readonly Dictionary<string,string> folderIds=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        string ScopeId(string path) {
            if(string.IsNullOrWhiteSpace(path))return null;
            string id;
            var key=path.TrimEnd('\\');
            if(!folderIds.TryGetValue(key,out id))folderIds[key]=id=Guid.NewGuid().ToString("N").Substring(0,12);
            return id;
        }
        void CountActivity(List<Peer> peers,Dictionary<string,int> reads,CaptureSample sample=null) {
            var now=DateTime.Now;var time=now.ToString("HH:mm:ss");
            var d=insights.Day(now);
            d.Samples++;if(d.First==null)d.First=time;d.Last=time;
            insights.SampleUtc=DateTime.UtcNow.ToString("o");
            insights.Enhanced=sample!=null && sample.Session!=0;
            var folder=ScopeId(sample==null?capture.Folder:sample.WatchedPath);
            insights.WatchedFolder=insights.Enhanced?folder:null;
            insights.DirectoryEnabled=insights.WatchedFolder!=null;
            if(sample!=null){
                d.Unattributed+=sample.UnattributedReads;d.MissingReads+=sample.UnattributedReads;
            }
            if(insights.Enhanced)d.Enhanced++;
            if(insights.DirectoryEnabled)d.DirectorySamples++;
            foreach(var path in peers.Where(p=>p.Scope=="公网").Select(p=>p.Location).Distinct(StringComparer.OrdinalIgnoreCase)){
                if(string.IsNullOrWhiteSpace(path)){d.Unattributed++;continue;}
                var a=insights.App(d,path);
                if(a!=null){a.NetworkSamples++;a.Last=time;}
            }
            foreach(var pair in reads){
                var p=insights.App(d,pair.Key,true);
                if(p==null){d.Unattributed+=pair.Value;d.MissingReads+=pair.Value;continue;}
                if(p.Folders==null)p.Folders=new List<FolderRead>();
                var scope=folder??"未标识";
                var record=p.Folders.FirstOrDefault(f=>f.Folder==scope);
                if(record==null){
                    if(p.Folders.Count>=32){p.Folders.RemoveAt(0);d.Limited=true;}
                    record=new FolderRead{Folder=scope,First=time};p.Folders.Add(record);
                    d.AddEvidence(p,"本日首次记录关注目录读取 · "+scope);
                    d.Event(p.App+"　首次记录关注目录 "+scope+" 读取，未确认上传");
                    if(Get<CheckBox>("ReadToast").IsChecked==true)batch.Add(11,1);
                }
                record.Reads+=pair.Value;record.Last=time;
                p.Reads+=pair.Value;p.Last=time;
            }
        }
        void CountAlert(Notice n) {
            var d=insights.Day(DateTime.Now);
            var p=insights.App(d,n.ProgramPath,true);
            if(n.Level=="优先核实")wantExplanation=true;
            if(p==null){
                d.Unattributed++;d.MissingAlerts++;
                if(n.Level=="优先核实")d.MissingUrgent++;
                if(n.Title=="敏感路径读取后外发")d.MissingRelated++;
            }
            else{
                p.Alerts++;if(n.Level=="优先核实")p.Urgent++;
                if(n.Title=="敏感路径读取后外发")p.Related++;
            }
            if(p!=null && n.Transfer!=null)SaveTransfer(d,p,n);
            var detail=n.TransferSummary??n.Title;
            d.AddEvidence(p,n.Level+" · "+detail);
            d.Event(n.Level+"　"+(p==null?"未归属":p.App)+"　"+detail);
        }
        void CountGap(GapRecord record=null) {
            var d=insights.Day(DateTime.Now);d.Gaps++;
            if(d.GapTimes.Count>=60){d.GapTimes.RemoveAt(0);d.Limited=true;}
            d.GapTimes.Add(DateTime.Now.ToString("HH:mm:ss"));
            if(d.GapRecords.Count>=60){d.GapRecords.RemoveAt(0);d.Limited=true;}
            d.GapRecords.Add(record??new GapRecord{Recorded=EvidenceTime.Local(DateTime.UtcNow),Reason="监测中断或采样不完整"});
            d.Event("监测存在缺口，请查看程序证据。");
        }
        void PersistDays(){insights.Day(DateTime.Today);insightFiles.Write("days",insights.Days);}
        void Publish(){
            using(var self=Process.GetCurrentProcess()){
                insights.ProcessId=self.Id;insights.Started=self.StartTime.ToUniversalTime().Ticks;
            }
            insights.Published=DateTime.UtcNow.Ticks;
            insightFiles.Write("mcp-live",insights);
        }
        void ToggleShare(){
            if(dayLock==null)return;
            try {
                if(share){share=false;insightFiles.Delete("mcp-live");insightFiles.Audit("MCP-off");}
                else {
                    if(!Confirm("本次会话允许智能体查询","允许同一 Windows 账户下的本地客户端读取程序名、区分路径的编号、版本变化、隐私分类统计、脱敏发送记录、监测缺口和安全日报。客户端可能把摘要交给外部模型。不能读取文件原文或控制系统。仅连接你信任的客户端。"))return;
                    insightFiles.Audit("MCP-on");insights.ShareId=Guid.NewGuid().ToString("N");Publish();share=true;
                }
            }catch{share=false;Job("共享状态写入失败。旧快照最多保留 45 秒的可查询时间。");}
            RefreshIntelligence();
        }
        void TickIntelligence(){
            if(!started || disposed)return;
            DateTime now=DateTime.UtcNow;
            insights.Incomplete=baseline.Limited;
            insights.Dns=Get<TextBlock>("DnsBrief").Text;
            insights.Firewall=haveRules?"已读取 "+rules.Count+" 条规则，其中本工具管理 "+rules.Count(r=>r.Owned)+" 条。规则数不代表实际生效。":"尚未取得防火墙规则";
            if(share && now>=nextPublish){
                insights.Day(DateTime.Now);
                nextPublish=now.AddSeconds(10);
                try{Publish();}catch{share=false;Job("共享写入中断，已停止刷新。");}
            }
            if(retain && now>=nextPersist){
                nextPersist=now.AddSeconds(60);
                try{PersistDays();}catch{Job("独立日报未保存，下轮重试。");}
            }
            if(now>=nextUi && Page==11){nextUi=now.AddSeconds(6);RefreshIntelligence();}
            if(currentJob!=null || locked)return;
            if(wantExplanation && Get<CheckBox>("AutoExplain").IsChecked==true && now>=nextExplain){
                wantExplanation=false;nextExplain=now.AddMinutes(10);Explain(true);return;
            }
            if(Get<CheckBox>("AutoRescan").IsChecked==true && mapRoot!=null && now>=nextScan){
                nextScan=now.AddMinutes(15);ScanCatalog(mapRoot);
            }
        }
        void StopIntelligence(){
            if(currentJob!=null)currentJob.Cancel();
            if(dayLock!=null){
                try{insightFiles.Delete("mcp-live");}catch{}
                if(retain)try{PersistDays();}catch{}
                dayLock.Dispose();dayLock=null;
            }
        }
        void RefreshIntelligence(){
            var picker=Get<ComboBox>("DayPick");
            var today=insights.Day(DateTime.Now);
            var dates=insights.Days.Select(d=>d.Date).Where(key=>string.CompareOrdinal(key,today.Date)<=0).Reverse().ToArray();
            if(!picker.Items.Cast<string>().SequenceEqual(dates)){
                picker.ItemsSource=dates;picker.SelectedIndex=0;
            }
            DisplayDay();
            if(Get<TabItem>("EvidenceTab").IsSelected || today.Samples==0)RefreshEvidence();
            Enable("ToggleMcp",dayLock!=null);
            Enable("SaveModel",dayLock!=null && currentJob==null);
            Enable("EraseModel",dayLock!=null && currentJob==null);
            Enable("KeepDays",dayLock!=null && !retain);Enable("EraseDays",dayLock!=null && currentJob==null);
            Get<Button>("ToggleMcp").Content=share?"关闭 MCP 共享":"开启本次共享";
            Set("ShareState",(share?"MCP 正在共享（只读）":"MCP 已关闭")+"　·　"+(retain?"保留 7 天":"仅本次会话")+"　·　退出后停止查询");
        }
        static string DayPromptFacts(EvidenceDay day){
            return InsightFiles.Json(new {day.Date,day.First,day.Last,day.Samples,day.Enhanced,day.DirectorySamples,
                day.Gaps,day.Limited,day.Unattributed,day.StartupChanges,alerts=day.AlertCount(),urgent=day.UrgentCount(),
                reads=day.ReadCount(),related=day.RelatedCount(),newEndpoints=day.EndpointCount()});
        }
        void SetDayAdvice(EvidenceDay day,string answer){
            if(!insights.Days.Contains(day))return;
            day.Advice=answer;DisplayDay();
        }
        void DisplayDay(){
            var key=Get<ComboBox>("DayPick").SelectedItem as string;
            var d=insights.Days.FirstOrDefault(x=>x.Date==key);if(d==null)return;
            Set("DayAdvice",d.Advice==null?"解读仅用所选日期的统计，不发送路径、应用名、地址或文件内容。":
                d.Date+" · AI 建议，未经核实（基于 "+d.AdviceSamples+" 轮采样）　"+d.Advice);
            Set("DayTitle",d.Samples==0?"暂无采样，无法评价安全状态":d.First+" — "+d.Last+"　·　"+d.Samples+" 轮采样（仅覆盖已观察时段）");
            Set("DayFacts","增强 "+d.Enhanced+" 轮　·　指定目录 "+d.DirectorySamples+" 轮　·　缺口 "+d.Gaps+" 次　·　未归属 "+d.Unattributed+
                "\n提醒 "+d.AlertCount()+" 条　·　优先 "+d.UrgentCount()+" 条　·　新对端 "+d.EndpointCount()+" 个　·　启动项变化 "+d.StartupChanges+(d.Limited?"　·　记录不完整":"")+
                (d.MissingAlerts>0?"\n另有 "+d.MissingAlerts+" 条提醒缺少程序明细，已计入总数":"")+
                (insights.ClockReversed?"\n本机日期早于已有记录，已暂停淘汰。请核对系统日期与时区。":""));
            var grid=Get<DataGrid>("DayApps");
            var old=grid.SelectedItem as ProgramDay;
            grid.ItemsSource=d.Apps.OrderByDescending(a=>a.Urgent).ThenByDescending(a=>a.Alerts).ThenByDescending(a=>a.NetworkSamples)
                .ToArray();
            if(old!=null)grid.SelectedItem=d.Apps.FirstOrDefault(x=>x.Id==old.Id);
            AppFacts();Set("DayEvents",string.Join("\n",d.Events.AsEnumerable().Reverse()));
        }
        void AppFacts(){
            var p=Get<DataGrid>("DayApps").SelectedItem as ProgramDay;
            Enable("DayEvidence",p!=null);
            Set("AppFacts",p==null?"选择程序查看路径编号与核验变化。":(p.ExactName?"":"旧版程序名可能简化　")+"路径编号 "+p.Id+"　启动项变化 "+p.Startup+" 次　"+
                (p.Version==null?"未核验版本":(p.Changed?"版本发生变化 "+p.Previous+" → ":"版本编号 ")+p.Version+(p.Verified==true?"　签名通过":"　签名未确认"))+(p.Folders==null?"":"\n"+string.Join("　",p.Folders.Select(f=>"目录 "+f.Folder+" "+f.First+"–"+f.Last+" 共 "+f.Reads+" 批"))));
        }
    }
}
