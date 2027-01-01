using System;
using System.Collections.Generic;
using System.Linq;

namespace ChengDun {
    internal sealed class CaptureSample {
        public Signal[] Signals=new Signal[0];
        public int Session,Skipped,Failures,Lost,UnattributedReads;
        public string WatchedPath;
    }

    // Owned by the sampler. Only short, non-identifying diagnostics survive a poll.
    internal sealed class Coverage {
        DateTime previous,cutoff;
        int session,skipped,failures,lost,discarded;
        bool limited;
        readonly Queue<string> gaps=new Queue<string>();
        internal GapRecord Latest {get;private set;}
        internal string TargetGroup=NewGroup();
        static string NewGroup(){return Guid.NewGuid().ToString("N").Substring(0,12);}
        public bool HasGaps {get {return gaps.Count!=0;}}
        public string Details {get {return !HasGaps?"本次会话尚未记录到中断。短连接和未能归属的事件仍可能遗漏。":
            string.Join("\n",gaps.Reverse());}}
        public void Report(DateTime now,string reason) {
            // Only fixed diagnostics and counts from this sampler can enter a shared report.
            AddGap(now,reason,"本轮监测未完成",null);
        }
        void AddGap(DateTime now,string reason,string safeReason,int? interval) {
            Latest=new GapRecord{Recorded=EvidenceTime.Local(now),Reason=safeReason,IntervalSeconds=interval};
            if(gaps.Count==3) gaps.Dequeue();
            gaps.Enqueue(now.ToLocalTime().ToString("HH:mm:ss")+"　"+reason);
        }
        public void Process(Detector detector,DateTime now,List<Peer> peers,Dictionary<int,Peer> ids,
            CaptureSample sample,DateTime resumed,string tcpError,Dictionary<string,int> reads=null) {
            var issues=new List<string>();
            bool backwards=previous!=default(DateTime) && now<previous;
            bool resumedNow=resumed!=default(DateTime);
            if(backwards)TargetGroup=NewGroup();
            int? interval=backwards || previous==default(DateTime) ? (int?)null :
                (int)Math.Min(int.MaxValue,Math.Round((now-previous).TotalSeconds));
            if(resumedNow) issues.Add("系统从休眠或睡眠恢复，已重新统计");
            if(backwards) issues.Add("系统时间回退，已重新统计");
            else if(!resumedNow && previous!=default(DateTime) && (now-previous).TotalSeconds>6)
                issues.Add("两次采样相隔 "+Math.Round((now-previous).TotalSeconds)+" 秒");
            if(tcpError!="") issues.Add("TCP 快照不完整");
            if(sample.Failures!=failures) issues.Add("事件采集失败或中断");
            if(sample.Skipped>skipped) issues.Add("程序丢弃 "+(sample.Skipped-skipped)+" 条记录");
            if(session!=sample.Session) lost=0;
            if(sample.Session!=0 && sample.Lost<0) issues.Add("无法读取 ETW 丢失计数");
            if(sample.Lost>lost) issues.Add("ETW 丢失 "+(sample.Lost-lost)+" 条事件");
            if(sample.Lost>=0) lost=sample.Lost;
            if(session!=sample.Session || resumedNow || backwards)
                detector.ResetWindow(backwards);
            if(backwards || resumedNow) cutoff=backwards?now:resumed;
            session=sample.Session;skipped=sample.Skipped;failures=sample.Failures;
            previous=now;
            detector.Tick(now,peers,sample.Signals.Where(s=>s.At>=cutoff),ids,reads);
            sample.UnattributedReads=detector.UnattributedReads;
            if(sample.UnattributedReads>0)issues.Add("有 "+sample.UnattributedReads+" 批关注目录读取无法归属");
            if(detector.Discarded>discarded) issues.Add("跳过时间异常或延迟过久的事件 "+(detector.Discarded-discarded)+" 条");
            discarded=detector.Discarded;
            if(detector.Limited && !limited) issues.Add("监测记录达到容量上限");
            limited=detector.Limited;
            if(issues.Count>0){
                string reason=string.Join("，",issues);
                AddGap(now,reason,reason,interval);
            }
        }
    }
}
