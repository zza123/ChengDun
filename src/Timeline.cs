using System;
using System.Collections.Generic;
using System.Linq;

namespace ChengDun {
    internal sealed class TimelineEntry {
        public DateTime At {get;set;}
        public string Clock {get {return At.ToString("MM-dd HH:mm:ss");}}
        public string Category {get;set;}
        public string Title {get;set;}
        public string Detail {get;set;}
        public bool Reviewed {get;set;}
        internal Notice Original {get;set;}
        internal bool Prior;
        public string Session {get {return Prior?"历史":"本次";}}
        public string Label {get {return Reviewed?"已核对":"—";}}
    }

    internal sealed class Timeline {
        readonly List<TimelineEntry> items=new List<TimelineEntry>();
        readonly HashSet<string> observed=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // Newest arrival first, including on disk. Wall-clock sorting is only for display.
        internal IEnumerable<TimelineEntry> Arrivals {get {return items;}}
        internal bool FutureDates {get {var limit=DateTime.UtcNow.AddMinutes(5);return items.Any(x=>x.At.ToUniversalTime()>limit);}}
        internal int Count {get {return items.Count;}}
        internal int Revision {get;private set;}
        internal void Restore(TimelineEntry[] saved) {
            if(items.Any(x=>x.Prior) || saved.Length>500) throw new InvalidOperationException();
            foreach(var entry in saved) {
                if(items.Count==500)break;
                entry.Prior=true;items.Add(entry);
            }
            Revision++;
        }
        internal void DropPrior() {
            if(items.RemoveAll(x=>x.Prior)>0) Revision++;
        }
        internal void Expire(DateTime now,int days) {
            if(days>0 && items.RemoveAll(x=>x.At.ToUniversalTime()<now.ToUniversalTime().AddDays(-days))>0) Revision++;
        }
        internal void Toggle(TimelineEntry entry) {
            entry.Reviewed=!entry.Reviewed;Revision++;
        }
        internal void AddNotice(Notice notice) {
            if(notice==null)return;
            Add(notice.When,"提醒",notice.Title+"　·　"+notice.Program,
                notice.Identity+"\n"+notice.Level+"　"+notice.Evidence+
                (string.IsNullOrWhiteSpace(notice.Advice)?"":"\n当时建议　"+notice.Advice),notice);
        }
        internal static string DnsChangeDetail(string name,string[] before,string[] after) {
            return (string.IsNullOrWhiteSpace(name)?"未知网卡":name)+"\n原地址　"+DnsList(before)+"\n新地址　"+DnsList(after)+"\n请核对网络切换或 VPN。";
        }
        static string DnsList(string[] addresses) {
            if(addresses==null || addresses.Length==0) return "未取得解析器，无法判断 Quad9 状态";
            return string.Join("、",addresses)+"（"+Quad9.Describe(addresses)+"）";
        }
        internal void Add(DateTime at,string category,string title,string detail,Notice original=null) {
            var entry=new TimelineEntry{At=at.ToLocalTime(),Category=category,Title=title,Detail=detail,Original=original};
            items.Insert(0,entry);
            Revision++;
            if(items.Count>500) items.RemoveAt(500);
        }
        internal bool Connections(IEnumerable<Peer> peers,DateTime now) {
            bool added=false;
            foreach(var p in peers) {
                if(observed.Count>=4096) break;
                if(p.Scope!="公网" || string.IsNullOrEmpty(p.Location) || p.Start==default(DateTime) ||
                    !observed.Add(p.Location)) continue;
                Add(now,"联网",p.Program+" 首次观测到公网活动",
                    p.Location+"　·　"+p.Transport+"　"+p.Target+"\n仅表示本次会话首次观测到该路径，不能确定连接发起方向。");
                added=true;
            }
            return added;
        }
        internal TimelineEntry[] Filter(string category,string query,bool pendingOnly=false,bool priorOnly=false) {
            var q=(query??"").Trim();
            return items.Where(e=>(!pendingOnly || !e.Reviewed) && (!priorOnly || e.Prior) &&
                (string.IsNullOrEmpty(category) || category=="全部类别" || e.Category==category) &&
                (e.Title+" "+e.Detail+" "+e.Category+" "+(e.Reviewed?"已核对":"未核对")).IndexOf(q,StringComparison.OrdinalIgnoreCase)>=0)
                .OrderByDescending(e=>e.At).ToArray();
        }
        internal void Clear() {items.Clear();observed.Clear();Revision++;}
    }
}
