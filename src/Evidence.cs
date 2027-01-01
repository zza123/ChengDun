using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace ChengDun {
    internal static class EvidenceTime {
        internal static string Local(DateTime at) {
            return at.ToLocalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fffzzz",CultureInfo.InvariantCulture);
        }
        internal static string Clock(string stamp) {
            return stamp==null || stamp.Length<19 ? "—" : stamp.Substring(11,8);
        }
    }

    // These fields are shared by the archive and the read-only host. Never store a raw peer here.
    internal sealed class SendRecord {
        public string Id,ReadAt,SentAt,Scope,Folder,Target,Protocol;
        public int? DelayMs;
        public long Bytes;
        public bool? Fresh;
        public bool Priority;
    }
    internal sealed class GapRecord {
        public string Recorded,Reason;
        public int? IntervalSeconds;
    }

    internal sealed partial class Insights {
        static bool Matches(ProgramDay entry,string app) {
            return (entry.ExactName && string.Equals(entry.App,app,StringComparison.OrdinalIgnoreCase)) ||
                string.Equals(entry.Id,app,StringComparison.OrdinalIgnoreCase);
        }
        internal static string Recommendation(ProgramDay p) {
            if(p==null)return "当日未找到这个程序的记录。请核对日期、程序编号和监测范围。";
            if(p.Related>0)return "核对读取和发送时是否在同步、登录或备份。若不符合预期，请先暂停该程序的同步并核验其来源。";
            if(p.Urgent>0 || p.Alerts>0)return "请核对提醒时间、程序来源与当时的操作。";
            if(p.Changed)return "上次核验的版本发生变化，请核对是否有预期更新。";
            if(p.Reads>0)return "请核对该程序是否需要访问关注目录。读取记录不能说明发送了什么。";
            if(p.NewEndpoints>0 || p.Startup>0)return "请核对新增对端或启动项是否与安装、更新有关。";
            return "在已记录的时段内未见该程序触发提醒。请结合监测范围判断。";
        }
        object EvidenceFor(EvidenceDay[] days,string app,out bool truncated) {
            var newest=days.Reverse().ToArray();
            var matched=newest.SelectMany(d=>d.Apps.Where(p=>Matches(p,app)).Select(p=>new{d,p})).ToArray();
            var apps=Slice(matched,64,out truncated);
            var selected=apps.ToLookup(x=>x.d,x=>x.p.Id);
            bool clipped;
            var transfers=Slice(newest.SelectMany(d=>d.Transfers.AsEnumerable().Reverse()
                .Where(t=>selected[d].Contains(t.Id)).Select(t=>new{d.Date,transfer=t})),100,out clipped);
            truncated|=clipped;
            var events=Slice(newest.SelectMany(d=>d.Evidence.AsEnumerable().Reverse()
                .Where(e=>selected[d].Contains(e.Id)).Select(e=>new{d.Date,e.Clock,e.Id,e.Kind})),100,out clipped);
            truncated|=clipped;
            var gaps=Slice(newest.SelectMany(d=>d.GapRecords.AsEnumerable().Reverse()
                .Select(g=>new{d.Date,g.Recorded,g.Reason,g.IntervalSeconds})),100,out clipped);
            truncated|=clipped || newest.Any(d=>d.Limited || d.Gaps>d.GapRecords.Count);
            return new {
                note="按接收日和路径编号分别核对。同名程序请用 Id 重查。缺口属于整机。0.8.0 以前无结构化发送明细。匿名目标仅在同一编号组内可比较。Bytes 为触发时窗口内累计量，窗口可能重叠，不可相加。仅时间关联，内容未知，不能确认上传。",
                distinctPrograms=matched.Select(x=>x.p.Id).Distinct().Count(),
                programs=apps.Select(x=>new{x.d.Date,x.p.Id,x.p.App,x.p.ExactName,x.p.Reads,x.p.Related,x.p.Alerts,x.p.Urgent,
                    x.p.NetworkSamples,x.p.NewEndpoints,x.p.Startup,x.p.Changed,review=Recommendation(x.p)}),
                monitoring=newest.Select(d=>new{d.Date,d.Samples,d.Enhanced,d.DirectorySamples,d.Gaps,d.Unattributed,d.Limited,
                    d.MissingReads,d.MissingAlerts,d.DroppedTransfers}),
                transfers,events,systemGaps=gaps
            };
        }
    }
}
