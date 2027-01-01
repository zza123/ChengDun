using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace ChengDun {
    public class Peer {
        public string Program { get; set; }
        public int Pid { get; set; }
        public string Address { get; set; }
        public int Port { get; set; }
        public string Transport { get; set; }
        public string Scope { get; set; }
        public string Traffic { get; set; }
        public string Site { get; set; }
        public string Location, Instance;
        public bool Established;
        public DateTime Start;
        public string Key { get { return Instance+"|"+Transport+"|"+Address+"|"+Port; } }
        public string Target { get { return Address.Contains(":") ? "["+Address+"]:"+Port : Address+":"+Port; } }
        public static string Format(long n) {
            return n >= 1048576 ? (n / 1048576.0).ToString("0.0")+" MiB" :
                n >= 1024 ? (n / 1024.0).ToString("0.0")+" KiB" : n+" B";
        }
    }

    public static class TcpSnapshot {
        [DllImport("iphlpapi.dll")]
        static extern uint GetExtendedTcpTable(IntPtr table,ref int size,bool sort,int family,int tableClass,uint reserved);
        public static bool IsPublic(IPAddress ip) {
            if(ip.IsIPv4MappedToIPv6) ip=ip.MapToIPv4();
            var b=ip.GetAddressBytes();
            if(b.Length==16) return (b[0]&0xe0)==0x20 && !(b[0]==32 && b[1]==1 && b[2]==13 && b[3]==184);
            return !(b[0]==0 || b[0]==10 || b[0]==127 || b[0]>=224 ||
                (b[0]==100 && b[1]>=64 && b[1]<128) || (b[0]==169 && b[1]==254) ||
                (b[0]==172 && b[1]>=16 && b[1]<32) ||
                (b[0]==192 && (b[1]==168 || (b[1]==0 && (b[2]==0 || b[2]==2)))) ||
                (b[0]==198 && (b[1]==18 || b[1]==19 || (b[1]==51 && b[2]==100))) ||
                (b[0]==203 && b[1]==0 && b[2]==113));
        }
        public static List<Peer> Read(out string error) {
            var peers=new List<Peer>(); error="";
            foreach(int family in new[]{2,23}) {
                if(family==23 && !Socket.OSSupportsIPv6) continue;
                try { ReadFamily(family,peers); }
                catch(Exception e) { error+=(family==2?"IPv4":"IPv6")+" 读取失败 · "+e.Message+" "; }
            }
            return peers;
        }
        static void ReadFamily(int family,List<Peer> peers) {
            bool v6=family==23;
            // MIB_TCP[6]ROW_OWNER_PID is packed on DWORD boundaries. Ports are network byte order.
            int size=0, stride=v6?56:24;
            uint rc=GetExtendedTcpTable(IntPtr.Zero,ref size,false,family,5,0);
            for(int attempt=0;rc==122 && attempt<4;attempt++) {
                if(size<4 || size>32*1024*1024) throw new InvalidDataException();
                int capacity=size+4096;
                IntPtr buf=Marshal.AllocHGlobal(capacity);
                try {
                    size=capacity;
                    rc=GetExtendedTcpTable(buf,ref size,false,family,5,0);
                    if(rc!=0) continue;
                    int rows=Marshal.ReadInt32(buf);
                    if(rows<0 || rows>(capacity-4)/stride) throw new InvalidDataException();
                    for(int j=0;j<rows;j++) {
                        var row=IntPtr.Add(buf,4+stride*j);
                        if(Marshal.ReadInt32(row,v6?48:0)!=5) continue;
                        byte[] addr=new byte[v6?16:4];
                        Marshal.Copy(IntPtr.Add(row,v6?24:12),addr,0,addr.Length);
                        IPAddress ip=new IPAddress(addr);
                        if(IPAddress.IsLoopback(ip)) continue;
                        int p=v6?44:16;
                        int port=Marshal.ReadByte(row,p)*256+Marshal.ReadByte(row,p+1);
                        peers.Add(new Peer { Pid=Marshal.ReadInt32(row,stride-4),Address=ip.ToString(),
                            Port=port,Transport="TCP",Traffic="—",Site="—",Established=true,Scope=IsPublic(ip)?"公网":"内网 / 保留" });
                    }
                } finally { Marshal.FreeHGlobal(buf); }
            }
            if(rc!=0) throw new System.ComponentModel.Win32Exception((int)rc);
        }
        public static bool Admin {
            get { using(var id=WindowsIdentity.GetCurrent()) return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator); }
        }
        public static void Identify(Peer p,Dictionary<int,Peer> cache) {
            Peer other;
            if(cache.TryGetValue(p.Pid,out other)) {
                p.Program=other.Program;p.Instance=other.Instance;p.Start=other.Start;p.Location=other.Location;return;
            }
            p.Program="未知进程"; p.Location="";
            try {
                using(var process=Process.GetProcessById(p.Pid)) {
                    p.Program=process.ProcessName;
                    p.Start=process.StartTime.ToUniversalTime();
                    p.Location=process.MainModule.FileName;
                    p.Program=Path.GetFileName(p.Location);
                }
            } catch(Exception) { /* Protected or already exited. Do not guess a path. */ }
            p.Instance=p.Pid+"|"+p.Start.Ticks+"|"+p.Location;
            cache[p.Pid]=p;
        }
    }

    internal sealed class TransferFact {
        internal DateTime ReadUtc, SentUtc;
        internal long Bytes;
        internal int Number, Port;
        internal string Address, Transport, Category;
        internal bool? Fresh;
    }

    public class Notice {
        public DateTime When {get;set;}
        public string Level {get;set;}
        public string Title {get;set;}
        public string Program {get;set;}
        public string ProgramPath {get;set;}
        public DateTime Started {get;set;}
        public string Identity {
            get {return "启动时间　"+(Started==DateTime.MinValue?"未知":Started.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"))+
                "\n程序路径　"+(string.IsNullOrEmpty(ProgramPath)?"未取得":ProgramPath);}
        }
        internal string TransferSummary;
        internal TransferFact Transfer;
        public string Evidence {get;set;}
        public string Advice {get;set;}
        public string Clock { get { return When.ToLocalTime().ToString("HH:mm:ss"); } }
    }
    public class Signal {
        public int Pid;
        public string Category,Address,Transport,Domain;
        public int Port;
        public DateTime At;
        public long Bytes;
    }

    // Only the sampler thread mutates state. Incoming ETW signals carry no payload or file name.
    public class Detector {
        public const int Window=60;
        public const long Burst=5*1024*1024, Related=64*1024;
        class Destination {
            public int Number;
            public DateTime First,Last;
        }
        class Flow {
            public Peer Peer;
            public Destination Destination;
            public DateTime ChangedFrom=DateTime.MaxValue;
            public readonly List<Signal> Parts=new List<Signal>();
            public void Append(Signal s) {
                if(s.At<ChangedFrom) ChangedFrom=s.At;
                int i=Parts.Count;
                while(i>0 && Parts[i-1].At>s.At) i--;
                Parts.Insert(i,s);
            }
        }
        readonly Dictionary<string,Flow> flows=new Dictionary<string,Flow>();
        readonly Dictionary<string,List<Signal>> reads=new Dictionary<string,List<Signal>>();
        readonly Dictionary<string,DateTime> quiet=new Dictionary<string,DateTime>();
        readonly Dictionary<string,Destination> seen=new Dictionary<string,Destination>(StringComparer.OrdinalIgnoreCase);
        readonly List<Notice> notes=new List<Notice>();
        int nextDestination;
        public Notice[] Notices {get {return notes.ToArray();}}
        public bool Limited;
        public int Discarded {get;private set;}
        internal int UnattributedReads {get;private set;}
        public Func<int,string,DateTime,DateTime,string> DnsHint;
        public static string Classify(string path,string folder) {
            if(String.IsNullOrWhiteSpace(path)) return null;
            if(!String.IsNullOrWhiteSpace(folder) && path.StartsWith(folder.TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase))
                return "指定目录";
            string lower=path.ToLowerInvariant();
            if(lower.Contains(@"\.ssh\") || lower.Contains(@"\.aws\") || lower.EndsWith(".pfx") ||
                lower.EndsWith(".pem") || lower.EndsWith(".kdbx") || lower.EndsWith(@"\.env")) return "密钥或凭据类路径";
            if(lower.EndsWith(@"\login data") || lower.EndsWith(@"\network\cookies")) return "浏览器数据路径";
            return null;
        }
        static string App(Peer p) {return String.IsNullOrEmpty(p.Location)?p.Instance:p.Location;}
        Destination Observe(Peer p,DateTime at,out bool added) {
            var key=App(p)+"|"+p.Address;
            Destination d;
            added=false;
            if(!seen.TryGetValue(key,out d)) {
                if(seen.Count>=16384) {Limited=true;return null;}
                added=true;
                seen.Add(key,d=new Destination{Number=++nextDestination,First=at,Last=at});
            } else {
                if(at<d.First) d.First=at;
                if(at>d.Last) d.Last=at;
            }
            return d;
        }
        public void ResetWindow(bool resetClock) {
            reads.Clear();flows.Clear();
            UnattributedReads=0;
            if(resetClock) {seen.Clear();quiet.Clear();nextDestination=0;}
        }

        // Signals can arrive up to one window late. Keep enough history to evaluate
        // their own time range, independently from the live traffic column.
        void Trim(DateTime cutoff) {
            foreach(var entry in flows.ToArray()) {
                entry.Value.Parts.RemoveAll(s=>s.At<cutoff);
                if(entry.Value.Parts.Count==0) flows.Remove(entry.Key);
            }
            foreach(var entry in reads.ToArray()) {
                entry.Value.RemoveAll(s=>s.At<cutoff);
                if(entry.Value.Count==0) reads.Remove(entry.Key);
            }
        }
        static long Total(List<Signal> parts,DateTime from,DateTime through) {
            long total=0;
            foreach(var b in parts) if(b.At>=from && b.At<=through) total+=b.Bytes;
            return total;
        }
        static TransferFact BuildTransfer(Peer p,Signal s,Signal r,long bytes,Destination dest,bool fresh) {
            return new TransferFact {
                ReadUtc=r==null?default(DateTime):r.At,SentUtc=s.At,Bytes=bytes,
                Number=dest==null?0:dest.Number,Port=p.Port,Address=p.Address,Transport=p.Transport,
                Category=r==null?null:r.Category,Fresh=dest==null?(bool?)null:fresh
            };
        }
        void Add(Peer p,DateTime now,string level,string title,string text,string advice,int delay=300,string summary=null,bool perPeer=false,TransferFact transfer=null) {
            string key=perPeer?App(p)+"|"+title+"|"+p.Transport+"|"+p.Address+"|"+p.Port:App(p)+"|"+title+"|"+level;
            DateTime prior;
            if(quiet.TryGetValue(key,out prior) && (now-prior).TotalSeconds<delay) return;
            if(quiet.Count>=8192){Limited=true;return;}
            quiet[key]=now;
            if(DnsHint!=null && title!="同时连接较多公网地址") {
                string domain=DnsHint(p.Pid,p.Address,p.Start,now);
                if(domain!=null) text+=" 同进程 DNS 线索为 "+domain+"，共享地址不能确定实际网站。";
            }
            notes.Insert(0,new Notice {When=now,Level=level,Title=title,Program=p.Program+"  ·  PID "+p.Pid,
                ProgramPath=p.Location,Started=p.Start,Evidence=text,Advice=advice,TransferSummary=summary,Transfer=transfer});
            if(notes.Count>200) notes.RemoveAt(notes.Count-1);
        }
        public void Tick(DateTime now,List<Peer> peers,IEnumerable<Signal> input,Dictionary<int,Peer> identities,Dictionary<string,int> folderReads=null) {
            UnattributedReads=0;
            var cutoff=now.AddSeconds(-2*Window);
            Trim(cutoff);
            foreach(var k in quiet.Where(x=>(now-x.Value).TotalMinutes>10).Select(x=>x.Key).ToList()) quiet.Remove(k);
            foreach(var k in seen.Where(x=>(now-x.Value.Last).TotalHours>24).Select(x=>x.Key).ToList()) seen.Remove(k);

            var lookup=new Dictionary<string,Peer>();
            foreach(Peer p in peers) {
                lookup[p.Key]=p;
                if(p.Scope!="公网" || p.Start==DateTime.MinValue) continue;
                bool added;
                Observe(p,now,out added);
                if(added && !string.IsNullOrEmpty(p.Location)) {
                    var loc=p.Location.ToLowerInvariant();
                    if(loc.Contains(@"\appdata\local\temp\") || loc.Contains(@"\windows\temp\") || loc.Contains(@"\downloads\"))
                        Add(p,now,"关注","临时或下载目录程序联网","首次观察到该路径程序与 "+p.Target+" 建立 TCP 连接。未判断发起方向。",
                            "核对程序来源和签名，安装程序和更新程序也可能触发。");
                }
            }
            foreach(var g in peers.Where(p=>p.Scope=="公网" && p.Start!=DateTime.MinValue).GroupBy(p=>p.Instance)) {
                int n=g.Select(p=>p.Address).Distinct().Count();
                if(n>=30) Add(g.First(),now,"关注","同时连接较多公网地址","同一时刻存在 "+n+" 个不同的公网 TCP 对端。",
                    "浏览器、同步和分发软件常见。核对是否符合使用场景。");
            }
            var changedReads=new Dictionary<string,DateTime>();
            foreach(var s in input.OrderBy(x=>x.At)) {
                if((now-s.At).TotalSeconds>Window || s.At>now.AddSeconds(1)) {Discarded++;continue;}
                Peer id;
                if(!identities.TryGetValue(s.Pid,out id)) {
                    id=new Peer {Pid=s.Pid}; TcpSnapshot.Identify(id,identities);
                }
                // Never assign a delayed event to a newer process with a recycled PID.
                if(id.Start==DateTime.MinValue || id.Start>s.At || String.IsNullOrWhiteSpace(id.Location)) {
                    if(s.Category=="指定目录") UnattributedReads++;
                    continue;
                }
                if(s.Category!=null) {
                    if(s.Category=="指定目录" && folderReads!=null){
                        int count;folderReads.TryGetValue(id.Location,out count);folderReads[id.Location]=count+1;
                    }
                    List<Signal> requests;
                    if(!reads.TryGetValue(id.Instance,out requests)){
                        if(reads.Count>=4096){Limited=true;continue;}
                        reads[id.Instance]=requests=new List<Signal>();
                    }
                    requests.Add(s);
                    if(!changedReads.ContainsKey(id.Instance)) changedReads.Add(id.Instance,s.At);
                    continue;
                }
                IPAddress addr;
                if(s.Bytes<=0 || !IPAddress.TryParse(s.Address,out addr) || !TcpSnapshot.IsPublic(addr)) continue;
                var p=new Peer {Pid=id.Pid,Program=id.Program,Start=id.Start,Instance=id.Instance,Location=id.Location,
                    Address=s.Address,Port=s.Port,Transport=s.Transport,Scope="公网",Site="—"};
                bool added;
                var dest=Observe(p,s.At,out added);
                Flow flow;
                if(!flows.TryGetValue(p.Key,out flow)) {
                    if(flows.Count>=4096) { Limited=true;continue; }
                    flows[p.Key]=flow=new Flow{Peer=p};
                }
                flow.Destination=dest;
                flow.Append(s);
                if(!lookup.ContainsKey(p.Key)) {lookup[p.Key]=p;peers.Add(p);}
            }
            // A delayed read or a smaller earlier send can complete a sequence
            // whose final send arrived in a previous batch. Replay only affected tails.
            foreach(var flow in flows.Values) {
                DateTime readAt;
                var changed=flow.ChangedFrom;
                if(changedReads.TryGetValue(flow.Peer.Instance,out readAt) && readAt<changed) changed=readAt;
                if(changed>flow.Parts[flow.Parts.Count-1].At) continue;
                Evaluate(flow,changed);
                flow.ChangedFrom=DateTime.MaxValue;
            }
            foreach(var p in peers) {
                Flow flow;
                long bytes=flows.TryGetValue(p.Key,out flow)?Total(flow.Parts,now.AddSeconds(-Window),now):0;
                p.Traffic=bytes>0?Peer.Format(bytes):"—";
            }
        }
        void Evaluate(Flow flow,DateTime changed) {
            var p=flow.Peer;
            var f=flow.Parts;
            var dest=flow.Destination;
            List<Signal> events;
            reads.TryGetValue(p.Instance,out events);
            foreach(var s in f) {
                if(s.At<changed) continue;
                var from=s.At.AddSeconds(-Window);
                bool fresh=dest!=null && dest.First>=from;
                Signal r=null;
                if(events!=null)
                    foreach(var read in events)
                        if(read.At>=from && read.At<=s.At && (r==null || read.At<r.At)) r=read;
                if(r!=null) {
                    long after=Total(f,r.At,s.At);
                    if(after>=Related) Add(p,s.At,fresh?"优先核实":"关注","敏感路径读取后外发",
                        "观察到"+r.Category+"的读取请求，随后 "+(int)(s.At-r.At).TotalSeconds+" 秒内向 "+p.Target+
                        " 发送约 "+Peer.Format(after)+"（"+p.Transport+"，"+(dest==null?"地址历史不足":fresh?"本次观察中新见地址":"近期已见地址")+"）。",
                        "核对是否在登录、备份或同步。时间关联不能证明发出了该文件，未读取报文内容。",
                        summary:(r.Category=="指定目录"?"关注目录":"其他敏感路径")+"读取后 "+(int)(s.At-r.At).TotalSeconds+
                            " 秒内观测到发送 "+after+" 字节，"+(dest==null?"历史不足":fresh?"新见地址":"已见地址")+
                            "，目标编号 "+(dest==null?"未记录":dest.Number.ToString())+"，内容未知",perPeer:true,
                        transfer:BuildTransfer(p,s,r,after,dest,fresh));
                }
                long sum=fresh?Total(f,from,s.At):0;
                if(sum>=Burst) Add(p,s.At,"关注","短时向新地址大量发送",
                    "首次观察到此程序与该地址通信后 60 秒内，向 "+p.Target+" 发送约 "+Peer.Format(sum)+"。",
                    "检查是否正在上传文件、开会或同步云盘。新地址不代表恶意地址。",
                    summary:"目标编号 "+(dest==null?"未记录":dest.Number.ToString())+" 首次观察后 60 秒内观测到发送 "+sum+" 字节，内容未知",perPeer:true,
                    transfer:BuildTransfer(p,s,null,sum,dest,fresh));
            }
        }
    }
}
