using Microsoft.Diagnostics.Tracing.Parsers;
using Microsoft.Diagnostics.Tracing.Session;
using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.Linq;
using System.Net;
using System.Threading;
using System.Xml.Linq;

namespace ChengDun {
    public sealed class Capture : IDisposable {
        readonly object gate=new object();
        readonly Dictionary<string,Signal> pending=new Dictionary<string,Signal>();
        readonly Dictionary<string,Signal> names=new Dictionary<string,Signal>();
        volatile string status="基础模式";
        volatile string dnsStatus="无 Sysmon DNS 线索";
        volatile bool stopping;
        volatile bool stopRequested;
        public volatile bool Ready;
#if TEST
        internal int OnlyTestPid;
#endif
        public volatile string Folder="";
        int skipped,sessionNumber,failures;
        EventLogWatcher watcher;
        TraceEventSession session;
        Thread worker;
        internal string DnsStatus {get{return dnsStatus+(skipped>0?" · 丢弃 "+skipped+" 条":"");}}
        public string Status { get {return status+"  ·  "+dnsStatus+(skipped>0?"  ·  丢弃 "+skipped+" 条":"");} }
        public bool Running {get {return worker!=null && worker.IsAlive;}}
        internal CaptureSample Sample() {
            TraceEventSession live;
            var sample=new CaptureSample();
            lock(gate) {
                live=Ready?session:null;
                sample.Session=live==null?0:sessionNumber;
                sample.Skipped=Volatile.Read(ref skipped);
                sample.Failures=Volatile.Read(ref failures);
                sample.Signals=live==null?new Signal[0]:pending.Values.ToArray();
                pending.Clear();
            }
            if(live!=null) {
                try { sample.Lost=live.EventsLost; }
                catch { sample.Lost=-1; }
            }
            return sample;
        }
        public void StartDns() {
            try {
                var q=new EventLogQuery("Microsoft-Windows-Sysmon/Operational",PathType.LogName,"*[System[EventID=22]]");
                watcher=new EventLogWatcher(q);
                watcher.EventRecordWritten+=DnsEvent;
                watcher.Enabled=true;
                dnsStatus="已订阅 Sysmon DNS";
            } catch {dnsStatus="Sysmon DNS 不可用";}
        }
        void DnsEvent(object sender,EventRecordWrittenEventArgs args) {
            if(args.EventException!=null) {dnsStatus="Sysmon 订阅中断";Interlocked.Increment(ref failures);return;}
            using(var item=args.EventRecord) {
                if(item==null || stopping) return;
                try {
                    DateTime at=(item.TimeCreated ?? DateTime.Now).ToUniversalTime();
                    var data=XDocument.Parse(item.ToXml()).Descendants().Where(x=>x.Name.LocalName=="Data")
                        .ToDictionary(x=>(string)x.Attribute("Name"),x=>x.Value);
                    int pid; if(!int.TryParse(data["ProcessId"],out pid) || data["QueryStatus"]!="0") return;
                    string host=data["QueryName"].TrimEnd('.');
                    if(host.Length>253 || Uri.CheckHostName(host)!=UriHostNameType.Dns) return;
                    foreach(var raw in data["QueryResults"].Split(';')) {
                        IPAddress ip;
                        if(!IPAddress.TryParse(raw.Trim(),out ip)) continue;
                        if(ip.IsIPv4MappedToIPv6) ip=ip.MapToIPv4();
                        lock(gate) {
                            if(names.Count>=4096) {Interlocked.Add(ref skipped,names.Count);names.Clear();}
                            names[pid+"|"+ip]=new Signal {At=at,Domain=host};
                        }
                    }
                } catch {Interlocked.Increment(ref skipped);}
            }
        }
        public string Hint(int pid,string ip,DateTime start,DateTime now) {
            lock(gate) {
                Signal s;
                return start!=DateTime.MinValue && names.TryGetValue(pid+"|"+ip,out s) && s.At>=start && s.At<=now &&
                    (now-s.At).TotalSeconds<=120 ? s.Domain : null;
            }
        }
        public void Enrich(IEnumerable<Peer> peers,DateTime now) {
            lock(gate) {
                foreach(var k in names.Where(t=>(now-t.Value.At).TotalSeconds>120).Select(t=>t.Key).ToList()) names.Remove(k);
                foreach(var p in peers) p.Site=Hint(p.Pid,p.Address,p.Start,now)??"—";
            }
        }
        public void Start() {
            if(!TcpSnapshot.Admin || Running || stopping) return;
            stopRequested=false;
            lock(gate) {pending.Clear();sessionNumber++;}
            worker=new Thread(Run){IsBackground=true,Name="ChengDun ETW"};
            status="正在启动增强模式"; worker.Start();
        }
        void Run() {
            try {
                using(var trace=new TraceEventSession("ChengDun-"+Guid.NewGuid().ToString("N"),TraceEventSessionOptions.NoRestartOnCreate)) {
                    trace.StopOnDispose=true;
                    trace.BufferSizeMB=32;
                    lock(gate) {if(stopping || stopRequested) return; session=trace;}
                    trace.EnableKernelProvider(KernelTraceEventParser.Keywords.NetworkTCPIP |
                        KernelTraceEventParser.Keywords.FileIOInit | KernelTraceEventParser.Keywords.FileIO |
                        KernelTraceEventParser.Keywords.DiskFileIO | KernelTraceEventParser.Keywords.Process |
                        KernelTraceEventParser.Keywords.Thread);
                    var k=trace.Source.Kernel;
                    k.TcpIpSend+=e=>Send(e.TimeStamp,e.ProcessID,"TCP",e.daddr,e.dport,e.size);
                    k.TcpIpSendIPV6+=e=>Send(e.TimeStamp,e.ProcessID,"TCP",e.daddr,e.dport,e.size);
                    k.UdpIpSend+=e=>Send(e.TimeStamp,e.ProcessID,"UDP",e.daddr,e.dport,e.size);
                    k.UdpIpSendIPV6+=e=>Send(e.TimeStamp,e.ProcessID,"UDP",e.daddr,e.dport,e.size);
                    k.FileIORead+=e=>{
#if TEST
                        if(OnlyTestPid!=0 && e.ProcessID!=OnlyTestPid) return;
#endif
                        if(e.ProcessID<=4 || e.IoSize<=0) return;
                        var tag=Detector.Classify(e.FileName,Folder);
                        if(tag==null) return;
                        RecordRead(e.ProcessID,tag,e.TimeStamp.ToUniversalTime());
                    };
                    if(stopping || stopRequested) return;
                    status="增强模式 · ETW 已启动";
                    Ready=true;
                    trace.Source.Process();
                    status=stopRequested?"基础模式":"增强采集中断 · 使用基础模式";
                    if(!stopRequested) Interlocked.Increment(ref failures);
                }
            } catch(Exception ex) {
                status=stopRequested?"基础模式":"增强采集不可用 · "+ex.GetType().Name+" · 使用基础模式";
                if(!stopRequested) Interlocked.Increment(ref failures);
            }
            finally {Ready=false;if(stopRequested) status="基础模式";lock(gate) session=null;}
        }
        internal void RecordRead(int pid,string tag,DateTime when) {
            // Independent categories must not obscure a watched-folder read in the same second.
            var key="R|"+pid+"|"+tag+"|"+when.Ticks/TimeSpan.TicksPerSecond;
            lock(gate) {
                Signal prior;
                if(pending.TryGetValue(key,out prior)){
                    if(when<prior.At)prior.At=when;
                    return;
                }
                if(pending.Count>=8192){Interlocked.Increment(ref skipped);return;}
                pending.Add(key,new Signal{At=when,Pid=pid,Category=tag});
            }
        }
        void Send(DateTime at,int pid,string transport,IPAddress ip,int port,int size) {
#if TEST
            if(OnlyTestPid!=0) {
                if(pid!=OnlyTestPid || ip==null || !IPAddress.IsLoopback(ip)) return;
            } else
#endif
            if(pid<=4 || ip==null || size<=0 || !TcpSnapshot.IsPublic(ip)) return;
            DateTime when=at.ToUniversalTime();
            string address=ip.ToString();
            string key=pid+"|"+transport+"|"+address+"|"+port+"|"+when.Ticks/TimeSpan.TicksPerSecond;
            lock(gate) {
                Signal s;
                if(!pending.TryGetValue(key,out s)) {
                    if(pending.Count>=8192){Interlocked.Increment(ref skipped);return;}
                    pending[key]=s=new Signal{At=when,Pid=pid,Address=address,Transport=transport,Port=port};
                }
                // Keep the first timestamp so bytes preceding a read are never counted as following it.
                if(when<s.At) s.At=when;
                s.Bytes+=size;
            }
        }
        public Signal[] Drain() {
            lock(gate) {var a=pending.Values.ToArray();pending.Clear();return a;}
        }
        public void Stop() {
            stopRequested=true;
            TraceEventSession live;lock(gate) live=session;
            if(live!=null) { try {live.Stop();} catch{} }
            if(worker!=null) worker.Join(2500);
        }
        public void Dispose() {
            stopping=true;
            if(watcher!=null) {try {watcher.Dispose();}catch{}}
            Stop();
        }
    }
}
