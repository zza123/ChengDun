using System;
using System.Collections.Generic;
using System.Linq;

namespace ChengDun {
    internal static class Flow080Tests {
        static readonly DateTime when=DateTime.UtcNow;
        static Peer Mock() {
            return new Peer {Pid=123,Program="demo.exe",Instance="demo-1",Location=@"C:\Examples\demo.exe",
                Scope="公网",Address="8.8.8.8",Port=443,Site="—",Traffic="—",Transport="TCP",
                Established=true,Start=when.AddMinutes(-4)};
        }
        static Signal Read(int sec,string category="指定目录",int pid=123) {
            return new Signal{Pid=pid,At=when.AddSeconds(sec),Category=category};
        }
        static Signal Send(int sec,long size,string ip="8.8.8.8",int port=443,string transport="TCP") {
            return new Signal{Pid=123,At=when.AddSeconds(sec),Address=ip,Transport=transport,Port=port,Bytes=size};
        }
        static void Feed(Detector d,int sec,params Signal[] input) {
            var p=Mock();
            d.Tick(when.AddSeconds(sec),new List<Peer>{p},input,new Dictionary<int,Peer>{{123,p}});
        }
        internal static void Run(Action<bool,string> ok) {
            var d=new Detector();
            Feed(d,0,Read(0));
            Feed(d,1,Send(1,Detector.Related-1));
            ok(d.Notices.Length==0,"080 read below related threshold records no transfer");
            Feed(d,2,Send(2,1));
            var linked=d.Notices.Single();
            var readFact=linked.Transfer;
            ok(linked.Title=="敏感路径读取后外发" && readFact!=null &&
                readFact.ReadUtc==when && readFact.SentUtc==when.AddSeconds(2) &&
                readFact.Bytes==Detector.Related && readFact.Number==1 &&
                readFact.Port==443 && readFact.Address=="8.8.8.8" && readFact.Transport=="TCP" &&
                readFact.Category=="指定目录" && readFact.Fresh==true,
                "080 read alert carries exact structured transfer at threshold");

            d=new Detector();
            Feed(d,0,Read(0,"指定目录"));
            Feed(d,3,Read(3,"密钥或凭据类路径"));
            Feed(d,5,Send(5,Detector.Related));
            var ordered=d.Notices.Single();
            ok(ordered.Transfer!=null && ordered.Transfer.ReadUtc==when &&
                ordered.Transfer.Category=="指定目录" &&
                ordered.Transfer.SentUtc==when.AddSeconds(5) &&
                ordered.Transfer.Bytes==Detector.Related,
                "080 earliest matching read supplies structured read evidence");

            d=new Detector();
            Feed(d,0,Read(0));
            Feed(d,58,Send(58,32768));
            Feed(d,59,Send(57,32768));
            var crossing=d.Notices.Single();
            ok(crossing.When==when.AddSeconds(58) && crossing.Transfer!=null &&
                crossing.Transfer.SentUtc==when.AddSeconds(58) &&
                crossing.Transfer.Bytes==Detector.Related &&
                crossing.Transfer.ReadUtc==when,
                "080 out-of-order send parts report actual crossing event");

            d=new Detector();
            Feed(d,2,Send(2,Detector.Related));
            Feed(d,3,Read(3));
            ok(d.Notices.Length==0,"080 read after send produces no linked transfer");

            d=new Detector();
            Feed(d,58,Send(58,Detector.Related));
            Feed(d,59,Read(57));
            var delayedRead=d.Notices.Single();
            ok(delayedRead.When==when.AddSeconds(58) && delayedRead.Transfer!=null &&
                delayedRead.Transfer.ReadUtc==when.AddSeconds(57) &&
                delayedRead.Transfer.SentUtc==when.AddSeconds(58) &&
                delayedRead.Transfer.Category=="指定目录" &&
                delayedRead.Transfer.Bytes==Detector.Related,
                "080 delayed read links to earlier send with structured evidence");

            d=new Detector();
            Feed(d,0,Read(0));
            Feed(d,40,Send(30,32768));
            Feed(d,45,Send(45,32768));
            var delayedSend=d.Notices.Single();
            ok(delayedSend.When==when.AddSeconds(45) && delayedSend.Transfer!=null &&
                delayedSend.Transfer.ReadUtc==when &&
                delayedSend.Transfer.SentUtc==when.AddSeconds(45) &&
                delayedSend.Transfer.Bytes==Detector.Related,
                "080 delayed send batch accumulates structured bytes across polls");

            d=new Detector();
            Feed(d,0,Read(0));
            Feed(d,2,Send(2,Detector.Related,"8.8.8.8",443,"TCP"));
            Feed(d,70,Read(70));
            Feed(d,71,Send(71,Detector.Related,"1.1.1.1",8443,"UDP"));
            var targets=d.Notices;
            ok(targets.Length==2 && targets.All(n=>n.Transfer!=null),
                "080 different targets each carry structured transfer");
            var firstTarget=targets.FirstOrDefault(n=>n.Transfer!=null && n.Transfer.Address=="8.8.8.8");
            var secondTarget=targets.FirstOrDefault(n=>n.Transfer!=null && n.Transfer.Address=="1.1.1.1");
            ok(firstTarget!=null && secondTarget!=null &&
                firstTarget.Transfer.Number==1 && firstTarget.Transfer.Port==443 &&
                firstTarget.Transfer.Transport=="TCP" && firstTarget.Transfer.ReadUtc==when &&
                firstTarget.Transfer.SentUtc==when.AddSeconds(2) &&
                secondTarget.Transfer.Number==2 && secondTarget.Transfer.Port==8443 &&
                secondTarget.Transfer.Transport=="UDP" && secondTarget.Transfer.ReadUtc==when.AddSeconds(70) &&
                secondTarget.Transfer.SentUtc==when.AddSeconds(71) &&
                firstTarget.Transfer.Number!=secondTarget.Transfer.Number,
                "080 different targets keep distinct structured destinations");

            d=new Detector();
            Feed(d,0,Send(0,1));
            Feed(d,61,Read(60));
            Feed(d,62,Send(62,Detector.Related));
            var prior=d.Notices.Single();
            ok(prior.Title=="敏感路径读取后外发" && prior.Level=="关注" && prior.Transfer!=null &&
                prior.Transfer.Fresh==false && prior.Transfer.Number==1 &&
                prior.Transfer.ReadUtc==when.AddSeconds(60) &&
                prior.Transfer.SentUtc==when.AddSeconds(62),
                "080 existing destination marks structured transfer as not fresh");

            d=new Detector();
            Feed(d,0,Send(0,Detector.Burst-1,"8.8.8.8"));
            ok(d.Notices.Length==0,"080 burst below threshold records no transfer");
            Feed(d,1,Send(1,1,"8.8.8.8"));
            var burst=d.Notices.Single();
            ok(burst.Title=="短时向新地址大量发送" && burst.Transfer!=null &&
                burst.Transfer.ReadUtc==default(DateTime) && burst.Transfer.Category==null &&
                burst.Transfer.SentUtc==when.AddSeconds(1) && burst.Transfer.Bytes==Detector.Burst &&
                burst.Transfer.Number==1 && burst.Transfer.Port==443 &&
                burst.Transfer.Address=="8.8.8.8" && burst.Transfer.Transport=="TCP" &&
                burst.Transfer.Fresh==true,
                "080 burst without read uses default read time and null category");
            ok(burst.TransferSummary!=null && burst.TransferSummary.Contains("目标编号 1") &&
                !burst.TransferSummary.Contains("8.8.8.8") && !burst.TransferSummary.Contains("demo.exe") &&
                !burst.TransferSummary.Contains(@"C:\Examples"),
                "080 structured target stays out of anonymous summary");

            d=new Detector();
            Feed(d,0,Read(0));
            Feed(d,61,Send(61,Detector.Burst,"1.1.1.1"));
            var stale=d.Notices.Single();
            ok(stale.Title=="短时向新地址大量发送" && stale.Transfer!=null &&
                stale.Transfer.ReadUtc==default(DateTime) && stale.Transfer.Category==null &&
                stale.Transfer.Number==2 && stale.Transfer.Address=="1.1.1.1" &&
                stale.Transfer.Bytes==Detector.Burst,
                "080 burst ignores read outside matching window");

            long beforeRead=Detector.Burst-2*1024*1024;
            long afterRead=2*1024*1024;
            d=new Detector();
            Feed(d,40,Send(0,beforeRead),Read(30),Send(40,afterRead));
            var both=d.Notices;
            var bothRead=both.FirstOrDefault(n=>n.Title=="敏感路径读取后外发");
            var bothBurst=both.FirstOrDefault(n=>n.Title=="短时向新地址大量发送");
            ok(both.Length==2 && bothRead!=null && bothBurst!=null &&
                bothRead.Transfer!=null && bothRead.Transfer.ReadUtc==when.AddSeconds(30) &&
                bothRead.Transfer.Category=="指定目录" && bothRead.Transfer.Bytes==afterRead &&
                bothRead.Transfer.SentUtc==when.AddSeconds(40) &&
                bothBurst.Transfer!=null && bothBurst.Transfer.ReadUtc==default(DateTime) &&
                bothBurst.Transfer.Category==null && bothBurst.Transfer.Bytes==Detector.Burst &&
                bothBurst.Transfer.SentUtc==when.AddSeconds(40) && bothBurst.Transfer.Number==1 &&
                bothBurst.Transfer.Fresh==true,
                "080 same batch burst keeps whole-window bytes without read evidence");

            d=new Detector();
            Feed(d,0,Send(0,Detector.Burst,"8.8.8.8"));
            Feed(d,1,Send(1,Detector.Burst,"1.1.1.1",8443,"UDP"));
            var bursts=d.Notices;
            var bulkFirst=bursts.FirstOrDefault(n=>n.Transfer!=null && n.Transfer.Address=="8.8.8.8");
            var bulkSecond=bursts.FirstOrDefault(n=>n.Transfer!=null && n.Transfer.Address=="1.1.1.1");
            ok(bursts.Length==2 && bulkFirst!=null && bulkSecond!=null &&
                bulkFirst.Transfer.Number==1 && bulkSecond.Transfer.Number==2 &&
                bulkFirst.Transfer.Port==443 && bulkSecond.Transfer.Port==8443 &&
                bulkFirst.Transfer.Transport=="TCP" && bulkSecond.Transfer.Transport=="UDP" &&
                bulkFirst.Transfer.ReadUtc==default(DateTime) && bulkSecond.Transfer.ReadUtc==default(DateTime) &&
                bulkFirst.Transfer.Category==null && bulkSecond.Transfer.Category==null,
                "080 burst alerts for different targets stay separate without read evidence");

            d=new Detector();
            var temp=Mock();
            temp.Location=@"D:\Downloads\demo.exe";
            d.Tick(when,new List<Peer>{temp},new Signal[0],new Dictionary<int,Peer>());
            ok(d.Notices.Length==1 && d.Notices[0].Title=="临时或下载目录程序联网" &&
                d.Notices[0].Transfer==null,
                "080 non-transfer notices keep transfer empty");
        }
    }
}
