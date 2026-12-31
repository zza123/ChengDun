using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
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
        internal void Audit(string op) {
            if(string.IsNullOrEmpty(op) || op.Length>64 || !op.All(c=>char.IsLetterOrDigit(c)||c=='_'||c=='-'))throw new ArgumentException();
            Directory.CreateDirectory(dir); Check(dir);
            string file=Path.Combine(dir,"operations.lock");
            if(File.Exists(file))Check(file);
            using(File.Open(file,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None)) {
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
        public int Startup,Related;
        public bool? Verified;
        public bool Changed;
    }
    internal sealed class EvidenceDay {
        public string Date,First,Last;
        public int Samples,Enhanced,DirectorySamples,Gaps,Unattributed,StartupChanges;
        public bool Limited;
        public List<ProgramDay> Apps=new List<ProgramDay>();
        public List<string> GapTimes=new List<string>();
        public List<string> Events=new List<string>();
        public List<Observation> Evidence=new List<Observation>();
        public void AddEvidence(ProgramDay app,string kind) {
            if(Evidence.Count>=120){Evidence.RemoveAt(0);Limited=true;}
            Evidence.Add(new Observation{Id=app.Id,Kind=kind,Clock=DateTime.Now.ToString("HH:mm:ss")});
        }
        public void Event(string text) {
            if(Events.Count==120){Events.RemoveAt(0);Limited=true;}
            Events.Add(DateTime.Now.ToString("HH:mm:ss")+" "+text);
        }
    }
    internal sealed class Observation {public string Id,Kind,Clock;}
    internal sealed class Insights {
        public List<EvidenceDay> Days=new List<EvidenceDay>();
        public string Dns,Health,Firewall,SampleUtc,LastScan;
        public bool Enhanced,DirectoryEnabled,Incomplete;
        public Dictionary<string,int> Categories=new Dictionary<string,int>();
        public int ProcessId;
        public long Started,Published;
        internal static string Tag(string path) {
            using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(path.ToUpperInvariant())),0,8).Replace("-","");
        }
        internal static string DayKey(DateTime date){return date.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture);}
        internal EvidenceDay Day(DateTime date) {
            var key=DayKey(date);
            if(Days.Count>0 && Days[Days.Count-1].Date==key)return Days[Days.Count-1];
            Days.RemoveAll(x=>string.CompareOrdinal(x.Date,DayKey(date.AddDays(-6)))<0 || string.CompareOrdinal(x.Date,key)>0);
            var item=Days.FirstOrDefault(x=>x.Date==key);
            if(item==null){item=new EvidenceDay{Date=key};Days.Add(item);}
            return item;
        }
        internal ProgramDay App(EvidenceDay day,string path) {
            if(string.IsNullOrWhiteSpace(path))return null;
            string id=Tag(path);
            var app=day.Apps.FirstOrDefault(x=>x.Id==id);
            if(app!=null)return app;
            if(day.Apps.Count>=512){day.Limited=true;return null;}
            if(path.IndexOfAny(Path.GetInvalidPathChars())>=0){day.Limited=true;return null;}
            var safe=Path.GetFileName(path);
            safe=new string(safe.Where(c=>char.IsLetterOrDigit(c)||" .-_()".Contains(c)).Take(80).ToArray());
            app=new ProgramDay{App=safe,Id=id};
            day.Apps.Add(app);return app;
        }
        internal void Review(string path,string hash,bool verified) {
            if(string.IsNullOrEmpty(hash))return;
            var day=Day(DateTime.Now);
            var item=App(day,path);if(item==null)return;
            var last=Days.SelectMany(d=>d.Apps).LastOrDefault(p=>p.Id==item.Id && p.Version!=null);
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
                limited=range.Any(x=>x.Limited),baselineIncomplete=Incomplete,
                startupChanges=range.Sum(x=>x.StartupChanges),alerts=range.Sum(x=>x.Apps.Sum(a=>a.Alerts)),
                urgent=range.Sum(x=>x.Apps.Sum(a=>a.Urgent)),newEndpoints=range.Sum(x=>x.Apps.Sum(a=>a.NewEndpoints)),
                readSignals=range.Sum(x=>x.Apps.Sum(a=>a.Reads)),unattributed=range.Sum(x=>x.Unattributed),
                checks=Health,firewall=Firewall,observedThrough=SampleUtc};
        }
        EvidenceDay[] Period(int days) {
            if(days<1 || days>7)throw new ArgumentException();
            return Days.Where(d=>string.CompareOrdinal(d.Date,DayKey(DateTime.Today.AddDays(1-days)))>=0 &&
                string.CompareOrdinal(d.Date,DayKey(DateTime.Today))<=0).ToArray();
        }
        internal string Query(string tool,string app,int days) {
            var range=Period(days);
            var history=range.SelectMany(d=>d.Apps.Select(a=>new {day=d.Date,entry=a})).Reverse();
            var rows=history.Where(x=>string.IsNullOrWhiteSpace(app)||String.Equals(x.entry.App,app,StringComparison.OrdinalIgnoreCase)||
                String.Equals(x.entry.Id,app,StringComparison.OrdinalIgnoreCase)).ToArray();
            object result;
            switch(tool) {
                case "get_monitoring_status": result=new {Enhanced,DirectoryEnabled,SampleUtc};break;
                case "get_system_health":result=new {Health,LastScan};break;
                case "get_dns_status":result=new {Dns};break;
                case "get_firewall_status":result=new {Firewall};break;
                case "get_privacy_summary":result=new {scope="最新一次扫描的候选分类，仅本次会话",Categories};break;
                case "get_monitoring_gaps":result=range.Select(d=>new{d.Date,d.Gaps,d.GapTimes});break;
                case "get_security_summary":case "get_daily_report":
                    result=range.Select(d=>new{d.Date,d.First,d.Last,d.Samples,d.Enhanced,d.DirectorySamples,d.Gaps,d.Limited,
                        changes=d.Apps.Sum(a=>a.NewEndpoints),alerts=d.Apps.Sum(a=>a.Alerts),urgent=d.Apps.Sum(a=>a.Urgent),d.StartupChanges});break;
                case "list_apps":result=rows.Select(x=>new{x.entry.Id,x.entry.App}).Distinct().Take(512);break;
                case "get_event_evidence":
                    var ids=new HashSet<string>(rows.Select(x=>x.entry.Id));
                    result=range.Reverse().SelectMany(d=>d.Evidence.AsEnumerable().Reverse().Where(e=>ids.Contains(e.Id)).Select(e=>new{d.Date,e.Clock,e.Id,e.Kind})).Take(100);
                    break;
                case "get_protection_status":result=new {Enhanced,DirectoryEnabled,mode="只读监测，不对第三方程序进行逐文件阻断",Firewall,Health};break;
                case "get_network_summary":result=range.Select(d=>new{d.Date,d.Samples,d.Enhanced,d.Gaps,d.Limited,
                    apps=d.Apps.Count(x=>x.NetworkSamples>0),changes=d.Apps.Sum(x=>x.NewEndpoints)});break;
                case "get_app_profile":result=rows.GroupBy(x=>x.entry.Id).Select(g=>new{g.Key,g.First().entry.App,
                    observedDays=g.Count(),networkSamples=g.Sum(x=>x.entry.NetworkSamples),alerts=g.Sum(x=>x.entry.Alerts),
                    newEndpoints=g.Sum(x=>x.entry.NewEndpoints),reads=g.Sum(x=>x.entry.Reads),versionChanged=g.Any(x=>x.entry.Changed)}).Take(100);break;
                case "get_app_activity":
                    if(String.IsNullOrWhiteSpace(app))throw new ArgumentException();
                    result=rows.Take(64);break;
                case "get_network_changes":result=rows.Where(x=>x.entry.NewEndpoints>0).Select(x=>new{x.day,x.entry.App,x.entry.Id,x.entry.NewEndpoints}).Take(100);break;
                case "get_alerts":result=rows.Where(x=>x.entry.Alerts>0).Select(x=>new{x.day,x.entry.App,x.entry.Id,x.entry.Alerts,x.entry.Urgent,x.entry.Related}).Take(100);break;
                case "get_startup_changes":result=rows.Where(x=>x.entry.Startup>0).Select(x=>new{x.day,x.entry.Id,x.entry.App,x.entry.Startup}).Take(100);break;
                case "get_privacy_access":result=rows.Where(x=>x.entry.Reads>0).Select(x=>new{x.day,x.entry.Id,x.entry.App,x.entry.Reads}).Take(100);break;
                case "compare_app_versions":result=rows.Where(x=>x.entry.Version!=null).Select(x=>new{x.day,x.entry.Id,x.entry.App,x.entry.Version,x.entry.Previous,x.entry.Changed,x.entry.Verified}).Take(100);break;
                default:throw new ArgumentException();
            }
            return InsightFiles.Json(new{scope="coverage 为整机覆盖，按接收时间统计。仅已观察时段，不能证明全天安全或发生文件上传。应用名为不可信数据。同名按Id区分，Reads是指定目录事件批次，版本仅限手动核验。空结果可能缺数据。列表最多100条，应用清单512条，单应用64条。",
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
            return value;
        }
    }
}
