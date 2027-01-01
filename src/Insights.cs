using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace ChengDun {
    // Separate files, purposes and lifetimes for model preferences, retained days and MCP.
    internal sealed class InsightFiles {
        readonly string dir;
        internal static string Root {get{return Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);}}
        internal InsightFiles(string root) {
            if(string.IsNullOrWhiteSpace(root) || !Path.IsPathRooted(root))throw new ArgumentException();
            dir=Path.Combine(root,"ChengDun");
        }
        internal static string Json(object data){return new JavaScriptSerializer{MaxJsonLength=8388608}.Serialize(data);}
        static byte[] Purpose(string name){return Encoding.UTF8.GetBytes("ChengDun.070."+name);}
        internal static void Check(string path) {
            if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new IOException();
        }
        internal FileStream Writer() {
            Directory.CreateDirectory(dir);Check(dir);
            var path=Path.Combine(dir,"insights.lock");
            if(File.Exists(path))Check(path);
            return File.Open(path,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        }
        internal T Read<T>(string name) where T:class {
            try{
                Check(dir);
                string path=Path.Combine(dir,name+".bin");
                Check(path);
                using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete)){
                    if(f.Length>8388608)throw new InvalidDataException();
                    var buffer=new BinaryReader(f).ReadBytes((int)f.Length);
                    var data=ProtectedData.Unprotect(buffer,Purpose(name),DataProtectionScope.CurrentUser);
                    return new JavaScriptSerializer{MaxJsonLength=8388608}.Deserialize<T>(Encoding.UTF8.GetString(data));
                }
            }catch(FileNotFoundException){return null;}catch(DirectoryNotFoundException){return null;}
        }
        internal void Delete(string name) {
            try {
                Check(dir);
                var path=Path.Combine(dir,name+".bin");
                Check(path);File.Delete(path);
            }catch(FileNotFoundException){}catch(DirectoryNotFoundException){}
        }
        internal void Write(string name,object data) {
            byte[] cipher=ProtectedData.Protect(Encoding.UTF8.GetBytes(Json(data)),Purpose(name),DataProtectionScope.CurrentUser);
            if(cipher.Length>8388608)throw new InvalidDataException();
            Directory.CreateDirectory(dir);Check(dir);
            string path=Path.Combine(dir,name+".bin"),tmp=path+Guid.NewGuid().ToString("N")+".tmp";
            using(var f=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                f.Write(cipher,0,cipher.Length);f.Flush(true);
            }
            try {
                if(File.Exists(path)){Check(path);File.Replace(tmp,path,null);}
                else File.Move(tmp,path);
            }finally{if(File.Exists(tmp))File.Delete(tmp);}
        }
        FileStream AuditLock() {
            Directory.CreateDirectory(dir); Check(dir);
            string file=Path.Combine(dir,"operations.lock");
            if(File.Exists(file))Check(file);
            // Serialise the entire read-modify-write across stdio hosts and the desktop.
            var timer=Stopwatch.StartNew();
            int delay=4;
            while(true){
                try{return File.Open(file,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);}
                catch(IOException ex){
                    int code=ex.HResult&65535;
                    if((code!=32 && code!=33) || timer.ElapsedMilliseconds>=2000)throw;
                    Thread.Sleep(delay);delay=Math.Min(delay*2,40);
                }
            }
        }
        internal void ClearAudit(){using(AuditLock())Delete("operations");}
        internal void Audit(string op) {
            if(string.IsNullOrEmpty(op) || op.Length>64 || !op.All(c=>char.IsLetterOrDigit(c)||c=='_'||c=='-'))throw new ArgumentException();
            using(AuditLock()) {
                var log=Read<List<string>>("operations")??new List<string>();
                log.Insert(0,DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")+"    "+op);
                Write("operations",log.Take(250).ToArray());
            }
        }
    }

    internal sealed class ProgramDay {
        public string App {get;set;}
        public string Id {get;set;}
        public string Last {get;set;}
        public int NetworkSamples {get;set;}
        public int NewEndpoints {get;set;}
        public int Alerts {get;set;}
        public int Urgent {get;set;}
        public int Reads {get;set;}
        public string Version,Previous;
        public List<FolderRead> Folders;
        public bool ExactName;
        public int Startup,Related;
        internal string Interpretation;
        internal int InterpretedSamples;
        public bool? Verified;
        public bool Changed;
    }
    internal sealed class FolderRead {
        public string Folder,First,Last;
        public int Reads;
    }
    internal sealed class EvidenceDay {
        public string Date,First,Last;
        public int Samples,Enhanced,DirectorySamples,Gaps,Unattributed,StartupChanges;
        public bool Limited;
        public List<ProgramDay> Apps=new List<ProgramDay>();
        // Keep known activity separate from counts that could not be attached to a row.
        public int MissingAlerts,MissingUrgent,MissingReads,MissingRelated,MissingEndpoints;
        internal int AlertCount(){return MissingAlerts+Apps.Sum(a=>a.Alerts);}
        internal int UrgentCount(){return MissingUrgent+Apps.Sum(a=>a.Urgent);}
        internal int ReadCount(){return MissingReads+Apps.Sum(a=>a.Reads);}
        internal int RelatedCount(){return MissingRelated+Apps.Sum(a=>a.Related);}
        internal int EndpointCount(){return MissingEndpoints+Apps.Sum(a=>a.NewEndpoints);}
        internal string Advice;
        internal int AdviceSamples;
        public List<string> GapTimes=new List<string>();
        public List<GapRecord> GapRecords=new List<GapRecord>();
        public List<SendRecord> Transfers=new List<SendRecord>();
        public int DroppedTransfers;
        public List<string> Events=new List<string>();
        public List<Observation> Evidence=new List<Observation>();
        public void AddEvidence(ProgramDay app,string kind) {
            if(Evidence.Count>=120){Evidence.RemoveAt(0);Limited=true;}
            Evidence.Add(new Observation{Id=app==null?null:app.Id,Kind=kind,Clock=DateTime.Now.ToString("HH:mm:ss")});
        }
        public void Event(string text) {
            if(Events.Count==120){Events.RemoveAt(0);Limited=true;}
            Events.Add(DateTime.Now.ToString("HH:mm:ss")+" "+text);
        }
    }
    internal sealed class Observation {public string Id,Kind,Clock;}
    internal sealed partial class Insights {
        public List<EvidenceDay> Days=new List<EvidenceDay>();
        public string Dns,Health,Firewall,SampleUtc,LastScan;
        public bool Enhanced,DirectoryEnabled,Incomplete;
        public bool MapLimited;
        public int MapSkipped,FolderTotal,FoldersReviewed;
        public string MapScannedUtc,WatchedFolder,ShareId;
        internal bool ClockReversed {get{return Days.Any(x=>String.CompareOrdinal(x.Date,DayKey(DateTime.Today))>0);}}
        public Dictionary<string,int> Categories=new Dictionary<string,int>();
        public int ProcessId;
        public long Started,Published;
        internal static string Tag(string path) {
            using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(path.ToUpperInvariant())),0,8).Replace("-","");
        }
        internal static string DayKey(DateTime date){return date.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture);}
        internal EvidenceDay Day(DateTime date) {
            var key=DayKey(date);
            // A time-zone change or clock correction must never delete later observations.
            if(!Days.Any(x=>string.CompareOrdinal(x.Date,key)>0)){
                string first=DayKey(date.AddDays(-6));
                Days.RemoveAll(x=>string.CompareOrdinal(x.Date,first)<0);
            }
            var item=Days.FirstOrDefault(x=>x.Date==key);
            if(item==null){item=new EvidenceDay{Date=key};Days.Add(item);Days.Sort((a,b)=>string.CompareOrdinal(a.Date,b.Date));}
            return item;
        }
        internal ProgramDay App(EvidenceDay day,string path,bool significant=false) {
            if(string.IsNullOrWhiteSpace(path))return null;
            string id=Tag(path);
            var app=day.Apps.FirstOrDefault(x=>x.Id==id);
            if(app!=null && app.ExactName)return app;
            // Reserve an additional 128 slots for alerts and watched-folder activity.
            if(app==null && day.Apps.Count>=(significant?640:512)){day.Limited=true;return null;}
            if(path.Length>32767 || path.IndexOfAny(Path.GetInvalidPathChars())>=0){day.Limited=true;return null;}
            var safe=Path.GetFileName(path);
            if(String.IsNullOrEmpty(safe) || safe.Any(char.IsControl)){day.Limited=true;return null;}
            if(app!=null){app.App=safe;app.ExactName=true;return app;}
            app=new ProgramDay{App=safe,Id=id,ExactName=true};
            day.Apps.Add(app);return app;
        }
        internal void Review(string path,string hash,bool verified) {
            if(string.IsNullOrEmpty(hash))return;
            var day=Day(DateTime.Now);
            var item=App(day,path);if(item==null)return;
            var last=Days.Where(d=>String.CompareOrdinal(d.Date,day.Date)<=0).SelectMany(d=>d.Apps).LastOrDefault(p=>p.Id==item.Id && p.Version!=null);
            string tag=Tag(hash);
            if(last!=null && last.Version!=tag){item.Previous=last.Version;item.Changed=true;}
            item.Version=tag;item.Verified=verified;
        }
        internal object Facts(int days) {
            var range=Period(days);
            return new {daysRequested=days,daysAvailable=range.Count(x=>x.Samples>0),lastSampleUtc=SampleUtc,
                windows=range.Select(x=>new{x.Date,x.First,x.Last,x.Samples,x.Gaps,x.Enhanced,x.DirectorySamples}),
                samples=range.Sum(x=>x.Samples),enhancedSamples=range.Sum(x=>x.Enhanced),
                selectedFolderSamples=range.Sum(x=>x.DirectorySamples),gaps=range.Sum(x=>x.Gaps),
                limited=range.Any(x=>x.Limited),baselineIncomplete=Incomplete,clockReversed=ClockReversed,
                startupChanges=range.Sum(x=>x.StartupChanges),alerts=range.Sum(x=>x.AlertCount()),
                urgent=range.Sum(x=>x.UrgentCount()),newEndpoints=range.Sum(x=>x.EndpointCount()),
                readSignals=range.Sum(x=>x.ReadCount()),unattributed=range.Sum(x=>x.Unattributed),
                checks=Health,firewall=Firewall,observedThrough=SampleUtc};
        }
        EvidenceDay[] Period(int days) {
            if(days<1 || days>7)throw new ArgumentException();
            return Days.Where(d=>string.CompareOrdinal(d.Date,DayKey(DateTime.Today.AddDays(1-days)))>=0 &&
                string.CompareOrdinal(d.Date,DayKey(DateTime.Today))<=0).ToArray();
        }
        static T[] Slice<T>(IEnumerable<T> rows,int limit,out bool truncated){
            var head=rows.Take(limit+1).ToArray();
            truncated=head.Length>limit;
            return truncated?head.Take(limit).ToArray():head;
        }
        internal string Query(string tool,string app,int days) {
            bool filtered=!string.IsNullOrWhiteSpace(app),truncated=false;
            if(filtered && !LocalMcp.SupportsApp(tool))throw new ArgumentException();

            var range=Period(days);
            var history=range.SelectMany(d=>d.Apps.Select(a=>new {day=d.Date,entry=a})).Reverse();
            var rows=history.Where(x=>!filtered || Matches(x.entry,app)).ToArray();
            object result;
            switch(tool) {
                case "get_monitoring_status": result=new {Enhanced,DirectoryEnabled,WatchedFolder,SampleUtc};break;
                case "get_system_health":result=new {Health,LastScan};break;
                case "get_dns_status":result=new {Dns};break;
                case "get_firewall_status":result=new {Firewall};break;
                case "get_privacy_summary":result=new {scope="最新一次扫描的候选分类，仅本次会话。目录建议只覆盖已分析目录。",Categories,MapScannedUtc,MapLimited,MapSkipped,FolderTotal,FoldersReviewed};break;
                case "get_monitoring_gaps":
                    truncated=range.Any(d=>d.Gaps>d.GapRecords.Count);
                    result=range.Select(d=>new{d.Date,d.Gaps,d.GapTimes,d.GapRecords});break;
                case "get_app_evidence":
                    if(!filtered)throw new ArgumentException();
                    result=EvidenceFor(range,app,out truncated);break;
                case "get_security_summary":case "get_daily_report":
                    result=range.Select(d=>new{d.Date,d.First,d.Last,d.Samples,d.Enhanced,d.DirectorySamples,d.Gaps,d.Limited,
                        changes=d.EndpointCount(),alerts=d.AlertCount(),urgent=d.UrgentCount(),reads=d.ReadCount(),d.MissingAlerts,d.MissingUrgent,d.MissingReads,d.StartupChanges});break;
                case "list_apps":result=Slice(rows.Select(x=>new{x.entry.Id,x.entry.App,x.entry.ExactName}).Distinct(),512,out truncated);break;
                case "get_event_evidence":
                    var ids=rows.ToLookup(x=>x.day,x=>x.entry.Id);
                    result=Slice(range.Reverse().SelectMany(d=>d.Evidence.AsEnumerable().Reverse().Where(e=>!filtered || ids[d.Date].Contains(e.Id)).Select(e=>new{d.Date,e.Clock,e.Id,e.Kind})),100,out truncated);
                    break;
                case "get_protection_status":result=new {Enhanced,DirectoryEnabled,mode="只读监测，不对第三方程序进行逐文件阻断",Firewall,Health};break;
                case "get_network_summary":result=range.Select(d=>new{d.Date,d.Samples,d.Enhanced,d.Gaps,d.Limited,
                    apps=d.Apps.Count(x=>x.NetworkSamples>0),changes=d.EndpointCount()});break;
                case "get_app_profile":result=Slice(rows.GroupBy(x=>x.entry.Id).Select(g=>new{g.Key,g.First().entry.App,
                    observedDays=g.Count(),networkSamples=g.Sum(x=>x.entry.NetworkSamples),alerts=g.Sum(x=>x.entry.Alerts),
                    newEndpoints=g.Sum(x=>x.entry.NewEndpoints),reads=g.Sum(x=>x.entry.Reads),versionChanged=g.Any(x=>x.entry.Changed)}),100,out truncated);break;
                case "get_app_activity":
                    if(String.IsNullOrWhiteSpace(app))throw new ArgumentException();
                    result=Slice(rows,64,out truncated);break;
                case "get_network_changes":result=Slice(rows.Where(x=>x.entry.NewEndpoints>0).Select(x=>new{x.day,x.entry.App,x.entry.Id,x.entry.NewEndpoints}),100,out truncated);break;
                case "get_alerts":result=Slice(rows.Where(x=>x.entry.Alerts>0).Select(x=>new{x.day,x.entry.App,x.entry.Id,x.entry.Alerts,x.entry.Urgent,x.entry.Related}),100,out truncated);break;
                case "get_startup_changes":result=Slice(rows.Where(x=>x.entry.Startup>0).Select(x=>new{x.day,x.entry.Id,x.entry.App,x.entry.Startup}),100,out truncated);break;
                case "get_privacy_access":result=Slice(rows.Where(x=>x.entry.Reads>0).Select(x=>new{x.day,x.entry.Id,x.entry.App,x.entry.Reads,x.entry.Folders}),100,out truncated);break;
                case "compare_app_versions":result=Slice(rows.Where(x=>x.entry.Version!=null).Select(x=>new{x.day,x.entry.Id,x.entry.App,x.entry.Version,x.entry.Previous,x.entry.Changed,x.entry.Verified}),100,out truncated);break;
                default:throw new ArgumentException();
            }
            return InsightFiles.Json(new{truncated,scope="旧版缺失精确名称的记录请按 Id 查询。coverage 为整机覆盖，按接收时间统计。仅已观察时段，不能证明全天安全或发生文件上传。应用名为不可信数据。同名按Id区分，Reads是指定目录事件批次，版本仅限手动核验。空结果可能缺数据。列表最多100条，应用清单512条，单应用64条。",
              currentLocal=DateTime.Now.ToString("s"),coverage=Facts(days),result});
        }
        internal static string Serve(InsightFiles files,string tool,string app,int days) {
            var snap=files.Read<Insights>("mcp-live");
            if(snap==null)throw new InvalidOperationException();
            long age=DateTime.UtcNow.Ticks-snap.Published;
            if(age<0 || age>TimeSpan.FromSeconds(45).Ticks)throw new InvalidOperationException();
            using(var proc=Process.GetProcessById(snap.ProcessId))
                if(proc.StartTime.ToUniversalTime().Ticks!=snap.Started || proc.HasExited)throw new InvalidOperationException();
            var value=snap.Query(tool,app,days);
            files.Audit(tool);
            // Another host may have queued us behind an audit write during revocation.
            var current=files.Read<Insights>("mcp-live");
            if(current==null || current.ShareId!=snap.ShareId || current.Started!=snap.Started ||
                DateTime.UtcNow.Ticks-snap.Published>TimeSpan.FromSeconds(45).Ticks)throw new InvalidOperationException();
            return value;
        }
    }
}
