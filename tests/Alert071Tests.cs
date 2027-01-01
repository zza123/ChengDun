using System;
using System.Collections.Generic;
using System.Linq;

namespace ChengDun {
    internal static class Alert071Tests {
        static readonly DateTime when=DateTime.UtcNow;
        static Peer Mock() {
            return new Peer {Pid=123,Program="demo.exe",Instance="demo-1",Location=@"C:\Examples\demo.exe",
                Scope="公网",Address="8.8.8.8",Port=443,Site="—",Traffic="—",Transport="TCP",
                Established=true,Start=when.AddMinutes(-4)};
        }
        static Signal Read(int sec,int pid=123,string category="指定目录") {
            return new Signal{Pid=pid,At=when.AddSeconds(sec),Category=category};
        }
        static Signal Send(int sec,long size,string ip,int port=443,string transport="TCP") {
            return new Signal{Pid=123,At=when.AddSeconds(sec),Address=ip,Transport=transport,Port=port,Bytes=size};
        }
        static void Feed(Detector d,int sec,params Signal[] input) {
            var p=Mock();
            d.Tick(when.AddSeconds(sec),new List<Peer>{p},input,new Dictionary<int,Peer>{{123,p}});
        }
        static void TickRaw(Detector d,int sec,IEnumerable<Signal> input,Dictionary<int,Peer> ids,
            Dictionary<string,int> folderReads=null) {
            d.Tick(when.AddSeconds(sec),new List<Peer>(),input,ids,folderReads);
        }
        internal static void Run(Action<bool,string> ok) {
            var d=new Detector();
            Feed(d,0,Read(0));
            Feed(d,2,Send(2,65536,"8.8.8.8"));
            ok(d.Notices.Length==1 && d.Notices[0].Title=="敏感路径读取后外发","first destination linked to read");
            Feed(d,4,Read(4));
            Feed(d,5,Send(5,65536,"1.1.1.1"));
            ok(d.Notices.Length==2 && d.Notices[0].Title=="敏感路径读取后外发" &&
                d.Notices[0].Evidence.Contains("1.1.1.1"),"second destination inside five minutes is not suppressed");

            d=new Detector();
            Feed(d,0,Read(0));
            Feed(d,2,Send(2,65536,"8.8.8.8"));
            Feed(d,4,Read(4));
            Feed(d,5,Send(5,65536,"8.8.8.8"));
            ok(d.Notices.Length==1,"same peer remains deduplicated inside five minutes");

            d=new Detector();
            Feed(d,0,Read(0));
            Feed(d,2,Send(2,65536,"8.8.8.8",443,"TCP"));
            Feed(d,4,Read(4));
            Feed(d,5,Send(5,65536,"8.8.8.8",8443,"TCP"));
            Feed(d,8,Read(8));
            Feed(d,9,Send(9,65536,"8.8.8.8",443,"UDP"));
            ok(d.Notices.Length==3,"peer deduplication includes protocol and port");

            d=new Detector();
            Feed(d,0,Send(0,Detector.Burst,"8.8.8.8"));
            Feed(d,1,Send(1,Detector.Burst,"1.1.1.1"));
            ok(d.Notices.Length==2 && d.Notices.All(n=>n.Title=="短时向新地址大量发送"),
                "bulk alerts deduplicate by destination peer");
            var bulk=d.Notices;
            ok(bulk.All(n=>!string.IsNullOrEmpty(n.TransferSummary) && n.TransferSummary.Contains("目标编号")),
                "bulk transfer summary carries an anonymous target number");
            ok(bulk.All(n=>!n.TransferSummary.Contains("8.8.8.8") && !n.TransferSummary.Contains("1.1.1.1") &&
                !n.TransferSummary.Contains("demo.exe") && !n.TransferSummary.Contains(@"C:\Examples")),
                "bulk transfer summary omits address and path");
            ok(bulk[0].TransferSummary!=bulk[1].TransferSummary,"different targets have distinct anonymous numbers");

            d=new Detector();
            Feed(d,0,Read(0));
            Feed(d,2,Send(2,65536,"8.8.8.8"));
            string summary=d.Notices.Single().TransferSummary;
            ok(!string.IsNullOrEmpty(summary) && summary.Contains("目标编号") &&
                !summary.Contains("8.8.8.8") && !summary.Contains("demo.exe") && !summary.Contains(@"C:\Examples"),
                "read-linked transfer summary is anonymous");

            var first=new Detector();
            Feed(first,0,Send(0,Detector.Burst,"8.8.8.8"));
            var second=new Detector();
            Feed(second,0,Send(0,Detector.Burst,"8.8.8.8"));
            ok(first.Notices[0].TransferSummary==second.Notices[0].TransferSummary &&
                first.Notices[0].TransferSummary.Contains("目标编号 1"),
                "anonymous target numbers restart in a new session");

            var unknown=new Dictionary<int,Peer>{{900,new Peer{Pid=900,Instance="900|0|"}}};
            d=new Detector();
            TickRaw(d,0,new[]{Read(0,900)},unknown);
            ok(d.UnattributedReads==1,"watched-directory read with unknown PID is counted");
            TickRaw(d,1,new Signal[0],unknown);
            ok(d.UnattributedReads==0,"unattributed count resets on every tick");

            var noPath=new Dictionary<int,Peer>{{123,new Peer{Pid=123,Program="demo.exe",
                Start=when.AddMinutes(-1),Instance="123|1|",Location=""}}};
            d=new Detector();
            TickRaw(d,0,new[]{Read(0,123)},noPath);
            ok(d.UnattributedReads==1,"watched-directory read without a process path is counted");

            var reused=new Dictionary<int,Peer>{{123,new Peer{Pid=123,Program="demo.exe",
                Start=when.AddSeconds(1),Instance="123|2|exe",Location=@"C:\Examples\demo.exe"}}};
            d=new Detector();
            TickRaw(d,1,new[]{Read(0,123)},reused);
            ok(d.UnattributedReads==1,"watched-directory read for a reused PID is counted");

            var many=new Dictionary<int,Peer>{
                {900,new Peer{Pid=900,Instance="900|0|"}},
                {901,new Peer{Pid=901,Instance="901|0|"}}};
            d=new Detector();
            TickRaw(d,0,new[]{Read(0,900),Read(-1,901)},many);
            ok(d.UnattributedReads==2,"each unattributed read in the batch is counted");

            d=new Detector();
            TickRaw(d,0,new[]{Read(-61,900)},unknown);
            ok(d.UnattributedReads==0 && d.Discarded==1,"expired signal is ignored before attribution counting");
            d=new Detector();
            TickRaw(d,0,new[]{Read(2,900)},unknown);
            ok(d.UnattributedReads==0 && d.Discarded==1,"future signal is ignored before attribution counting");

            d=new Detector();
            TickRaw(d,0,new[]{Read(0,900,"密钥或凭据类路径")},unknown);
            ok(d.UnattributedReads==0,"other categories are not counted as watched-directory reads");

            var known=Mock();
            var ids=new Dictionary<int,Peer>{{123,known}};
            var folderReads=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
            d=new Detector();
            TickRaw(d,0,new[]{Read(0,123)},ids,folderReads);
            ok(d.UnattributedReads==0 && folderReads.ContainsKey(known.Location) &&
                folderReads[known.Location]==1,"attributed watched-directory read is recorded by path");
        }
    }
}
