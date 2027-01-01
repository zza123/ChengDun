using System;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows.Controls;

namespace ChengDun {
    public sealed partial class Shell {
        // Session-only reference, deliberately outside every serialized object graph.
        readonly ConditionalWeakTable<SendRecord,Notice> localNotices=new ConditionalWeakTable<SendRecord,Notice>();
        sealed class EvidenceChoice {
            internal ProgramDay App;
            public string Label {get{return (App.ExactName?"":"旧记录 · ")+App.App+"  ·  "+App.Id;}}
        }
        sealed class TransferLine {
            internal SendRecord Record;
            public string Read {get{return EvidenceTime.Clock(Record.ReadAt);}}
            public string Sent {get{return EvidenceTime.Clock(Record.SentAt);}}
            public string Delay {get{return Record.DelayMs.HasValue?(Record.DelayMs.Value/1000.0).ToString("0.###")+" 秒":"—";}}
            public string Volume {get{return Peer.Format(Record.Bytes);}}
            public string Protocol {get{return Record.Protocol;}}
            public string Destination {get;set;}
        }
        void SaveTransfer(EvidenceDay d,ProgramDay program,Notice n){
            var fact=n.Transfer;
            bool read=fact.ReadUtc!=default(DateTime);
            bool watched=read && fact.Category=="指定目录";
            var t=new SendRecord{
                Id=program.Id,ReadAt=read?EvidenceTime.Local(fact.ReadUtc):null,
                SentAt=EvidenceTime.Local(fact.SentUtc),Bytes=fact.Bytes,Fresh=fact.Fresh,
                DelayMs=read?(int?)Math.Round((fact.SentUtc-fact.ReadUtc).TotalMilliseconds):null,
                Scope=read?(watched?"关注目录":"其他敏感路径"):null,Folder=watched?insights.WatchedFolder:null,
                Target=fact.Number>0?coverage.TargetGroup+"-"+fact.Number:null,
                Protocol=fact.Transport=="TCP"?"TCP":fact.Transport=="UDP"?"UDP":"未知",
                Priority=n.Level=="优先核实"
            };
            if(d.Transfers.Count>=120){d.Transfers.RemoveAt(0);d.DroppedTransfers++;d.Limited=true;}
            d.Transfers.Add(t);
            localNotices.Add(t,n);
        }
        TransferLine Line(SendRecord t){
            Notice local;
            string label=t.Target==null?"未记录编号":"编号 "+t.Target;
            if(localNotices.TryGetValue(t,out local)){
                var f=local.Transfer;
                if(!string.IsNullOrEmpty(f.Address))label=(f.Address.Contains(":")?"["+f.Address+"]":f.Address)+":"+f.Port;
            }
            return new TransferLine{Record=t,Destination=label};
        }
        bool syncingEvidence,selectionLost;
        ProgramDay renderedApp;
        string evidenceId;
        EvidenceDay SelectedEvidenceDay {
            get{return insights.Days.FirstOrDefault(d=>d.Date==(Get<ComboBox>("EvidenceDayPick").SelectedItem as string));}
        }
        ProgramDay SelectedEvidenceApp {
            get{var c=Get<ComboBox>("EvidenceAppPick").SelectedItem as EvidenceChoice;return c==null?null:c.App;}
        }
        void BindEvidence(){
            Click("ExplainApp",ExplainApp);
            Click("EvidenceNotice",()=>{
                var original=CurrentNotice();
                if(original==null){ShowTransfer();Job("原提醒已不在本次会话的列表中。");return;}
                Get<ListBox>("Nav").SelectedIndex=2;
                var events=Get<DataGrid>("Events");
                events.SelectedItem=original;events.ScrollIntoView(original);
            });
            Click("DayEvidence",()=>{
                var app=Get<DataGrid>("DayApps").SelectedItem as ProgramDay;
                if(app!=null)OpenEvidence(app.Id,Get<ComboBox>("DayPick").SelectedItem as string);
            });
            Click("ProgramEvidence",()=>{
                var program=SelectedProgram;if(program==null)return;
                string id=Insights.Tag(program.Path);
                var last=insights.Days.LastOrDefault(d=>VisibleDay(d) && d.Apps.Any(p=>p.Id==id));
                OpenEvidence(id,last==null?null:last.Date);
            });
            Click("NoticeEvidence",()=>{
                var n=Get<DataGrid>("Events").SelectedItem as Notice;
                if(n==null || string.IsNullOrWhiteSpace(n.ProgramPath))return;
                // The receiving day may differ from the event day around midnight.
                var linked=insights.Days.Where(VisibleDay).SelectMany(d=>d.Transfers.Select(t=>new{d,t}))
                    .FirstOrDefault(x=>{Notice source;return localNotices.TryGetValue(x.t,out source) && source==n;});
                OpenEvidence(Insights.Tag(n.ProgramPath),linked==null?Insights.DayKey(n.When.ToLocalTime()):linked.d.Date,
                    linked==null?null:linked.t);
                if(linked==null && n.Transfer!=null){
                    selectionLost=true;
                    Get<DataGrid>("EvidenceGrid").SelectedItem=null;
                    Job("原提醒已无对应的日报明细，请返回异常提醒核对原始记录。");
                }
            });
            Get<ComboBox>("EvidenceDayPick").SelectionChanged+=(s,e)=>{
                if(!syncingEvidence){RefreshEvidence();Get<ScrollViewer>("ProgramEvidenceScroll").ScrollToTop();}
            };
            Get<ComboBox>("EvidenceAppPick").SelectionChanged+=(s,e)=>{
                if(syncingEvidence)return;
                var current=SelectedEvidenceApp;
                evidenceId=current==null?null:current.Id;
                RenderEvidence();Get<ScrollViewer>("ProgramEvidenceScroll").ScrollToTop();
            };
            Get<DataGrid>("EvidenceGrid").SelectionChanged+=(s,e)=>{
                if(Get<DataGrid>("EvidenceGrid").SelectedItem!=null)selectionLost=false;
                ShowTransfer();
            };
            Get<TabControl>("PrivacyTabs").SelectionChanged+=(s,e)=>{
                if(s==e.OriginalSource && Get<TabItem>("EvidenceTab").IsSelected)RefreshEvidence();
            };
        }
        static bool VisibleDay(EvidenceDay day){return string.CompareOrdinal(day.Date,Insights.DayKey(DateTime.Today))<=0;}
        void OpenEvidence(string id,string day,SendRecord target=null){
            Get<ListBox>("Nav").SelectedIndex=11;
            Get<TabControl>("PrivacyTabs").SelectedItem=Get<TabItem>("EvidenceTab");
            evidenceId=id;
            renderedApp=null;selectionLost=false;
            RefreshEvidence(day??Insights.DayKey(DateTime.Today),target);
            Get<ScrollViewer>("ProgramEvidenceScroll").ScrollToTop();
        }
        void RefreshEvidence(string date=null,SendRecord target=null){
            if(syncingEvidence)return;
            var picker=Get<ComboBox>("EvidenceDayPick");
            var apps=Get<ComboBox>("EvidenceAppPick");
            if(date==null && (picker.IsDropDownOpen || apps.IsDropDownOpen))return;
            syncingEvidence=true;
            try{
                var dates=insights.Days.Where(VisibleDay).Select(d=>d.Date).Reverse().ToArray();
                string wanted=date??(picker.SelectedItem as string);
                if(!picker.Items.Cast<string>().SequenceEqual(dates))picker.ItemsSource=dates;
                picker.SelectedItem=dates.Contains(wanted)?wanted:dates.FirstOrDefault();
                var day=SelectedEvidenceDay;
                var list=day==null?new ProgramDay[0]:day.Apps.OrderByDescending(p=>p.Related).ThenByDescending(p=>p.Urgent)
                    .ThenByDescending(p=>p.Alerts).ThenByDescending(p=>p.Reads).ThenBy(p=>p.App).ToArray();
                if(!apps.Items.Cast<EvidenceChoice>().Select(c=>c.App).SequenceEqual(list))
                    apps.ItemsSource=list.Select(p=>new EvidenceChoice{App=p}).ToArray();
                var choice=apps.Items.Cast<EvidenceChoice>().FirstOrDefault(c=>evidenceId==null || c.App.Id==evidenceId);
                apps.SelectedItem=choice;
                if(choice!=null)evidenceId=choice.App.Id;
            }finally{syncingEvidence=false;}
            RenderEvidence(target);
        }
        void RenderEvidence(SendRecord target=null){
            var d=SelectedEvidenceDay;
            var p=SelectedEvidenceApp;
            bool present=p!=null && d!=null && d.Apps.Contains(p);
            Enable("ExplainApp",present && d.Samples>0 && currentJob==null);
            Set("EvidenceHeadline",!present?(evidenceId==null?"尚无程序记录":"该日期没有所选程序记录"):
                p.Related>0?"发现 "+p.Related+" 条读取后发送提醒":p.Alerts>0?"有 "+p.Alerts+" 条提醒待核对":
                d.Samples==0?"当日缺少采样":"已观测时段内未见程序提醒");
            Set("EvidenceMetrics",!present?(evidenceId==null?"运行监测后，可在此按程序核对。":"路径编号 "+evidenceId+"　·　请选择其他日期或程序。"):
                "公网 "+p.NetworkSamples+" 轮　·　关注目录读取 "+p.Reads+" 批　·　新对端 "+p.NewEndpoints+" 个　·　优先提醒 "+p.Urgent+" 条");
            Set("EvidenceReview",Insights.Recommendation(p));
            Get<TextBlock>("AppInterpretation").Visibility=present && p.Interpretation!=null?
                System.Windows.Visibility.Visible:System.Windows.Visibility.Collapsed;
            Set("AppInterpretation",!present || p.Interpretation==null?"":"AI 建议，未经核实（"+p.InterpretedSamples+" 轮采样）　"+p.Interpretation);
            var grid=Get<DataGrid>("EvidenceGrid");
            var prior=grid.SelectedItem as TransferLine;
            var rows=present?d.Transfers.Where(t=>t.Id==p.Id).Reverse().ToArray():new SendRecord[0];
            if(!grid.Items.Cast<TransferLine>().Select(r=>r.Record).SequenceEqual(rows))
                grid.ItemsSource=rows.Select(Line).ToArray();
            bool switched=renderedApp!=p;
            renderedApp=p;
            if(switched)selectionLost=false;
            var desired=target??(prior==null || switched?null:prior.Record);
            var selection=grid.Items.Cast<TransferLine>().FirstOrDefault(r=>r.Record==desired);
            if(desired!=null && selection==null)selectionLost=true;
            if(selection==null && !selectionLost)
                selection=grid.Items.Cast<TransferLine>().FirstOrDefault();
            grid.SelectedItem=selection;
            if(selection!=null && (prior!=selection || target!=null))grid.ScrollIntoView(selection);
            ShowTransfer();
            Set("EvidenceCoverage",d==null?"暂无采样":(d.Samples==0?"暂无采样":d.First+" — "+d.Last+"　·　"+d.Samples+" 轮")+
                "　·　增强 "+d.Enhanced+" 轮　·　指定目录 "+d.DirectorySamples+" 轮　·　缺口 "+d.Gaps+" 次　·　未归属 "+d.Unattributed+
                (d.Enhanced==0?"\n没有增强采样，无法评估读取后发送。":d.DirectorySamples==0?"\n未观测指定目录。":"")+
                (d.Limited?"\n记录不完整，可能缺少程序或事件明细。":"")+
                (d.DroppedTransfers>0?" 已淘汰 "+d.DroppedTransfers+" 条发送明细。":"")+
                (insights.ClockReversed?"\n系统时间早于已有日报，请核对时钟。":""));
            Set("EvidenceGaps",d==null?"":string.Join("\n",d.GapRecords.AsEnumerable().Reverse().Select(g=>EvidenceTime.Clock(g.Recorded)+"　"+g.Reason))+
                (d.Gaps>d.GapRecords.Count?"\n有 "+(d.Gaps-d.GapRecords.Count)+" 次缺口无详细原因。":""));
            var folders=present && p.Folders!=null?p.Folders.Select(f=>{
                string path=folderIds.FirstOrDefault(pair=>pair.Value==f.Folder).Key;
                return (path??"目录编号 "+f.Folder)+"　"+f.First+" — "+f.Last+"　共 "+f.Reads+" 批";
            }).ToArray():new string[0];
            Set("EvidenceFolders",folders.Length>0?string.Join("\n",folders):"没有可归属的关注目录读取批次。");
            var log=present?d.Evidence.Where(x=>x.Id==p.Id).Reverse().Select(x=>x.Clock+"　"+x.Kind).ToArray():new string[0];
            Set("EvidenceLog",log.Length==0?"暂无可归属的事件明细。":string.Join("\n",log));
        }
        Notice CurrentNotice(){
            var row=Get<DataGrid>("EvidenceGrid").SelectedItem as TransferLine;
            Notice n;
            return row!=null && localNotices.TryGetValue(row.Record,out n) && alerts.Contains(n)?n:null;
        }
        void ShowTransfer(){
            Enable("EvidenceNotice",CurrentNotice()!=null);
            var row=Get<DataGrid>("EvidenceGrid").SelectedItem as TransferLine;
            if(row==null){
                Set("TransferDetail",Get<DataGrid>("EvidenceGrid").Items.Count>0?"请从列表选择记录。":"暂无发送明细。旧版日报只保留事件摘要，请查看下方程序事件。");
                return;
            }
            var t=row.Record;
            Notice local;
            var folder=t.Folder==null?null:folderIds.FirstOrDefault(pair=>pair.Value==t.Folder).Key;
            Set("TransferDetail",(t.Priority?"优先核实":"关注")+"　·　"+(t.Scope??"短时大量发送")+
                (t.Folder==null?"":" "+(folder??t.Folder))+"　·　"+(t.Fresh==null?"地址历史不足":t.Fresh.Value?"新见地址":"已见地址")+
                "　·　"+t.Bytes+" 字节\n"+(t.ReadAt==null?"":"读取 "+t.ReadAt.Replace('T',' ')+"　")+"发送 "+t.SentAt.Replace('T',' ')+
                "\n"+(localNotices.TryGetValue(t,out local)?"本次会话目标 "+row.Destination+"　·　":"历史地址未保存　·　")+
                "匿名编号 "+(t.Target??"未记录"));
        }
        internal static string ProgramPrompt(EvidenceDay d,ProgramDay p){
            var sends=d.Transfers.Where(t=>t.Id==p.Id).ToArray();
            return InsightFiles.Json(new{d.Samples,d.Enhanced,d.DirectorySamples,d.Gaps,d.Limited,d.Unattributed,
                p.NetworkSamples,p.Reads,p.Alerts,p.Urgent,p.Related,p.Startup,p.Changed,p.NewEndpoints,
                retainedSends=sends.Length,distinctKnownTargets=sends.Where(t=>t.Target!=null).Select(t=>t.Target).Distinct().Count(),
                peakObservedBytes=sends.Select(t=>t.Bytes).DefaultIfEmpty().Max()});
        }
        internal static string AppInstructions(string facts){
            return "请用简短中文说明一个程序值得核对的活动和监测盲区。Related 是读取后发送提醒数，Reads 是关注目录读取批次，峰值是单次提醒窗口的观测量。不能推断文件已上传、具体内容、全天安全或恶意。不要给命令、网址或操作授权。"+facts;
        }
        void ExplainApp(){
            var day=SelectedEvidenceDay;
            var app=SelectedEvidenceApp;
            if(day==null || app==null || !day.Apps.Contains(app) || day.Samples==0)return;
            var model=FormProfile();if(model==null)return;
            string facts=ProgramPrompt(day,app);
            int samples=day.Samples;
            if(!Confirm("解读所选程序","向 "+model.Url+" 发送以下程序统计和整机覆盖计数，不含程序名、路径、标识符、网络地址或文件内容。\n\n"+facts))return;
            RunJob("解读所选程序",async token=>{
                insightFiles.Audit("explain-app");
                string prompt=AppInstructions(facts);
                var response=await Task.Run(()=>PrivateModel.Ask(model.Url,model.Model,model.Key,prompt,null,model.Timeout,token));
                token.ThrowIfCancellationRequested();if(disposed || !insights.Days.Contains(day) || !day.Apps.Contains(app))return;
                app.InterpretedSamples=samples;
                app.Interpretation=new string(response.Where(c=>!char.IsControl(c)||c=='\n').Take(900).ToArray());
                Job("所选程序的解读已更新，仅保留在本次会话。");
            });
        }
    }
}
