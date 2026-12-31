using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;

namespace ChengDun {
    public enum DnsProtocolKind { Unknown, Doh, Dot, Plaintext, DnsCrypt }

    public sealed class DnsProtocolRecord {
        public string Raw="";
        public string Normalized="";
        public DnsProtocolKind Kind=DnsProtocolKind.Unknown;
        public string Name="未知";
        public string Transport="";
        public bool Encrypted;
    }

    public static class ProtocolReview {
        public static DnsProtocolRecord Parse(string value) {
            var record=new DnsProtocolRecord();
            string raw=value==null?"":value.Trim();
            record.Raw=raw;
            string normalized=raw.TrimEnd('.').Trim().ToLowerInvariant();
            record.Normalized=normalized;
            if(normalized=="doh") {
                record.Kind=DnsProtocolKind.Doh;
                record.Name="DoH";
                record.Transport="HTTPS";
                record.Encrypted=true;
            } else if(normalized=="dot") {
                record.Kind=DnsProtocolKind.Dot;
                record.Name="DoT";
                record.Transport="TLS";
                record.Encrypted=true;
            } else if(normalized=="do53-udp") {
                record.Kind=DnsProtocolKind.Plaintext;
                record.Name="明文 DNS";
                record.Transport="UDP 53";
                record.Encrypted=false;
            } else if(normalized=="do53-tcp") {
                record.Kind=DnsProtocolKind.Plaintext;
                record.Name="明文 DNS";
                record.Transport="TCP 53";
                record.Encrypted=false;
            } else if(normalized=="dnscrypt-udp") {
                record.Kind=DnsProtocolKind.DnsCrypt;
                record.Name="DNSCrypt";
                record.Transport="UDP";
                record.Encrypted=true;
            } else if(normalized=="dnscrypt-tcp") {
                record.Kind=DnsProtocolKind.DnsCrypt;
                record.Name="DNSCrypt";
                record.Transport="TCP";
                record.Encrypted=true;
            } else {
                record.Kind=DnsProtocolKind.Unknown;
                record.Name="未知";
                record.Transport="";
                record.Encrypted=false;
            }
            return record;
        }

        public static string Describe(string value) {
            var record=Parse(value);
            if(record.Kind==DnsProtocolKind.Unknown)return DescribeFailure(0,true);
            string protocol=record.Kind==DnsProtocolKind.Plaintext?
                "明文 DNS（"+record.Transport+"，未加密）":record.Name+"（"+record.Transport+"，加密 DNS）";
            return "本次系统查询到达 Quad9，记录显示使用 "+protocol+"。结果不代表所有应用，浏览器可能单独使用安全 DNS 或代理。";
        }

        public static string DescribeFailure(int rc) {
            return DescribeFailure(rc,false);
        }

        public static string DescribeFailure(int rc,bool sawRecord) {
            string message="未能验证系统查询经过 Quad9。请检查 VPN、其他网卡和 DNS 可达性。";
            if(sawRecord) message="协议未知，未能验证系统查询是否经过 Quad9，无法确认是否加密。";
            if(rc!=0) message+="（"+rc.ToString(CultureInfo.InvariantCulture)+"）";
            return message+"该结果仅代表本次系统解析路径，不代表浏览器的解析路径。";
        }
    }

    public enum RouteStatus { Unknown, Selected, OtherAdapter, Vpn, NoRoute, Unavailable }

    public sealed class RouteInterfaceInfo {
        public Guid Id;
        public string Name="";
        public string Description="";
        public NetworkInterfaceType Type;
        public bool IsUp;
        public bool IsVpn;
    }

    public sealed class RouteTargetState {
        public string Target="";
        public bool IsIPv6;
        public uint InterfaceIndex;
        public int Error;
        public Guid InterfaceId;
        public string InterfaceName="";
        public string InterfaceDescription="";
        public NetworkInterfaceType InterfaceType;
        public bool IsVpn;
        public bool Resolved;
    }

    public sealed class RouteReviewResult {
        public RouteTargetState[] Targets=new RouteTargetState[0];
        public bool IPv6Supported;
        public bool Available;
        public string TopologyKey="";
        public string Summary="";
    }

    public sealed class RouteAssessment {
        public RouteStatus IPv4Status=RouteStatus.Unknown;
        public RouteStatus IPv6Status=RouteStatus.Unknown;
        public string IPv4Interface="";
        public string IPv6Interface="";
        public bool IPv4Consistent;
        public bool IPv6Consistent;
        public bool IPv6Unavailable;
        public string NetworkNote="";
        public string Summary="";
    }

    public static class RouteReview {
        [DllImport("iphlpapi.dll",ExactSpelling=true)]
        static extern uint GetBestInterfaceEx(IntPtr destAddr,out uint bestIfIndex);

        static readonly string[] VpnKeywords={
            "vpn","wireguard","openvpn","tap-windows","wintun","anyconnect","globalprotect",
            "tailscale","zerotier","fortinet","nordlynx","tunnel","隧道","虚拟专用","clash",
            "mihomo","sing-box","proxy"
        };

        internal static IPAddress[] Quad9Addresses(bool six) {
            string list=six?Quad9.Secure6:Quad9.Secure4;
            string[] parts=list.Split(',');
            var addresses=new List<IPAddress>();
            foreach(string part in parts) {
                IPAddress ip;
                if(IPAddress.TryParse(part.Trim(),out ip)) addresses.Add(ip);
            }
            return addresses.ToArray();
        }

        public static bool LooksLikeVpn(NetworkInterfaceType type,string name,string description) {
            if(type==NetworkInterfaceType.Ppp || type==NetworkInterfaceType.Tunnel) return true;
            string text=((name??"")+" "+(description??"")).ToLowerInvariant();
            foreach(string keyword in VpnKeywords)
                if(text.IndexOf(keyword,StringComparison.Ordinal)>=0) return true;
            return false;
        }

        internal static bool TryBestInterface(IPAddress target,out uint index,out int error) {
            index=0; error=0;
            if(target==null) { error=-1; return false; }
            if(target.IsIPv4MappedToIPv6) target=target.MapToIPv4();
            try {
                byte[] bytes=target.GetAddressBytes();
                int size=bytes.Length==4?16:28;
                if(bytes.Length!=4 && bytes.Length!=16) { error=-1; return false; }
                IntPtr buffer=Marshal.AllocHGlobal(size);
                try {
                    for(int i=0;i<size;i++) Marshal.WriteByte(buffer,i,0);
                    if(bytes.Length==4) {
                        Marshal.WriteInt16(buffer,0,(short)AddressFamily.InterNetwork);
                        Marshal.Copy(bytes,0,IntPtr.Add(buffer,4),4);
                    } else {
                        Marshal.WriteInt16(buffer,0,(short)AddressFamily.InterNetworkV6);
                        Marshal.Copy(bytes,0,IntPtr.Add(buffer,8),16);
                    }
                    uint rc=GetBestInterfaceEx(buffer,out index);
                    if(rc!=0) { error=unchecked((int)rc); index=0; return false; }
                    if(index==0) { error=-1; return false; }
                    return true;
                } finally { Marshal.FreeHGlobal(buffer); }
            } catch(Exception) { error=-1; index=0; return false; }
        }

        internal static RouteTargetState ResolveTarget(string target,bool ipv6,uint ifIndex,int error,
            IDictionary<uint,RouteInterfaceInfo> byIndex) {
            var state=new RouteTargetState {
                Target=target??"",
                IsIPv6=ipv6,
                InterfaceIndex=ifIndex,
                Error=error
            };
            if(error!=0 || ifIndex==0) return state;
            RouteInterfaceInfo info;
            if(byIndex!=null && byIndex.TryGetValue(ifIndex,out info) && info!=null) {
                state.Resolved=true;
                state.InterfaceId=info.Id;
                state.InterfaceName=info.Name;
                state.InterfaceDescription=info.Description;
                state.InterfaceType=info.Type;
                state.IsVpn=info.IsVpn;
            }
            return state;
        }

        internal static string BuildTopologyKey(IEnumerable<RouteInterfaceInfo> interfaces,
            IEnumerable<RouteTargetState> targets,bool ipv6Supported) {
            var ids=new List<string>();
            if(interfaces!=null) foreach(var info in interfaces) {
                if(info==null || !info.IsUp || info.Type==NetworkInterfaceType.Loopback || info.Id==Guid.Empty) continue;
                string id=info.Id.ToString("D");
                if(!ids.Contains(id)) ids.Add(id);
            }
            ids.Sort(StringComparer.Ordinal);
            var text=new StringBuilder();
            text.Append("if=").Append(string.Join(",",ids.ToArray()));
            text.Append("|rt=");
            if(targets!=null) {
                var list=new List<RouteTargetState>();
                foreach(var target in targets) if(target!=null) list.Add(target);
                list.Sort(delegate(RouteTargetState a,RouteTargetState b) {
                    int family=(a.IsIPv6?1:0).CompareTo(b.IsIPv6?1:0);
                    if(family!=0) return family;
                    return string.CompareOrdinal(a.Target??"",b.Target??"");
                });
                foreach(var target in list) {
                    text.Append(target.IsIPv6?"6:":"4:").Append(target.Target??"");
                    text.Append('=');
                    if(target.Error!=0) text.Append('E').Append(target.Error.ToString(CultureInfo.InvariantCulture));
                    else text.Append(target.InterfaceIndex.ToString(CultureInfo.InvariantCulture));
                    if(target.Resolved) text.Append('@').Append(target.InterfaceId.ToString("D"));
                    text.Append(';');
                }
            }
            if(!ipv6Supported) text.Append("v6off;");
            return text.ToString();
        }

        internal static RouteReviewResult BuildResult(IEnumerable<RouteInterfaceInfo> interfaces,
            IEnumerable<RouteTargetState> targets,bool ipv6Supported) {
            var result=new RouteReviewResult();
            result.Available=true;
            result.IPv6Supported=ipv6Supported;
            result.Targets=targets==null?new RouteTargetState[0]:new List<RouteTargetState>(targets).ToArray();
            result.TopologyKey=BuildTopologyKey(interfaces,result.Targets,ipv6Supported);
            result.Summary=DescribeSystem(result);
            return result;
        }

        static RouteReviewResult Unavailable() {
            var result=new RouteReviewResult();
            result.Available=false;
            result.IPv6Supported=Socket.OSSupportsIPv6;
            result.Targets=new RouteTargetState[0];
            result.TopologyKey="route-unavailable";
            result.Summary="无法读取本机到 Quad9 的路由信息，实际出接口未知。";
            return result;
        }

        public static RouteReviewResult Observe() {
            try { return Observe(NetworkInterface.GetAllNetworkInterfaces()); }
            catch(Exception) { return Unavailable(); }
        }

        public static RouteReviewResult Observe(NetworkInterface[] interfaces) {
            if(interfaces==null) {
                try { interfaces=NetworkInterface.GetAllNetworkInterfaces(); }
                catch(Exception) { return Unavailable(); }
            }
            var infos=new List<RouteInterfaceInfo>();
            var byIndex=new Dictionary<uint,RouteInterfaceInfo>();
            foreach(var nic in interfaces) {
                if(nic==null) continue;
                Guid id=Guid.Empty;
                Guid.TryParse(nic.Id,out id);
                var info=new RouteInterfaceInfo {
                    Id=id,
                    Name=nic.Name??"",
                    Description=nic.Description??"",
                    Type=nic.NetworkInterfaceType,
                    IsUp=nic.OperationalStatus==OperationalStatus.Up
                };
                info.IsVpn=LooksLikeVpn(info.Type,info.Name,info.Description);
                if(info.Type==NetworkInterfaceType.Loopback) continue;
                infos.Add(info);
                try {
                    var properties=nic.GetIPProperties();
                    try {
                        var v4=properties.GetIPv4Properties();
                        if(v4!=null) byIndex[(uint)v4.Index]=info;
                    } catch(Exception) {}
                    try {
                        var v6=properties.GetIPv6Properties();
                        if(v6!=null) byIndex[(uint)v6.Index]=info;
                    } catch(Exception) {}
                } catch(Exception) {}
            }
            bool ipv6=Socket.OSSupportsIPv6;
            var targets=new List<RouteTargetState>();
            foreach(var ip in Quad9Addresses(false)) {
                uint index;
                int error;
                bool ok=TryBestInterface(ip,out index,out error);
                targets.Add(ResolveTarget(ip.ToString(),false,ok?index:0u,ok?0:error,byIndex));
            }
            foreach(var ip in Quad9Addresses(true)) {
                if(!ipv6) {
                    targets.Add(new RouteTargetState {Target=ip.ToString(),IsIPv6=true,Error=-2});
                    continue;
                }
                uint index;
                int error;
                bool ok=TryBestInterface(ip,out index,out error);
                targets.Add(ResolveTarget(ip.ToString(),true,ok?index:0u,ok?0:error,byIndex));
            }
            return BuildResult(infos,targets,ipv6);
        }

        public static RouteStatus Classify(RouteTargetState target,Guid selectedId) {
            if(target==null) return RouteStatus.Unknown;
            if(target.Error!=0) return RouteStatus.NoRoute;
            if(!target.Resolved || target.InterfaceId==Guid.Empty) return RouteStatus.Unknown;
            if(target.InterfaceId==selectedId) return target.IsVpn?RouteStatus.Vpn:RouteStatus.Selected;
            if(target.IsVpn) return RouteStatus.Vpn;
            return RouteStatus.OtherAdapter;
        }

        static RouteStatus ClassifyTargets(List<RouteTargetState> targets,Guid selectedId) {
            if(targets==null || targets.Count==0) return RouteStatus.Unknown;
            bool anyVpn=false,anyOther=false,anyUnknown=false,anyNoRoute=false;
            foreach(var target in targets) {
                RouteStatus status=Classify(target,selectedId);
                if(status==RouteStatus.Selected) continue;
                if(status==RouteStatus.Vpn) anyVpn=true;
                else if(status==RouteStatus.OtherAdapter) anyOther=true;
                else if(status==RouteStatus.NoRoute) anyNoRoute=true;
                else anyUnknown=true;
            }
            if(anyVpn) return RouteStatus.Vpn;
            if(anyOther) return RouteStatus.OtherAdapter;
            if(anyUnknown) return RouteStatus.Unknown;
            if(anyNoRoute) return RouteStatus.NoRoute;
            return RouteStatus.Selected;
        }

        static string Names(List<RouteTargetState> targets,Guid selectedId,bool vpnOnly) {
            var names=new List<string>();
            if(targets!=null) foreach(var target in targets) {
                if(target==null || !target.Resolved) continue;
                if(vpnOnly && !target.IsVpn) continue;
                string name=string.IsNullOrEmpty(target.InterfaceName)?target.InterfaceDescription:target.InterfaceName;
                if(string.IsNullOrEmpty(name)) name="未命名接口";
                if(!names.Contains(name)) names.Add(name);
            }
            names.Sort(StringComparer.Ordinal);
            return string.Join("、",names.ToArray());
        }

        static bool AllVpnOnSelected(List<RouteTargetState> targets,Guid selectedId) {
            bool any=false;
            if(targets==null) return false;
            foreach(var target in targets) {
                if(target==null || !target.Resolved) continue;
                any=true;
                if(target.InterfaceId!=selectedId || !target.IsVpn) return false;
            }
            return any;
        }

        static void AddNote(List<string> lines,RouteStatus status,List<RouteTargetState> targets,
            Guid selectedId,string selectedName,bool six,bool hasFamily,bool ipv6Supported) {
            string family=six?"IPv6":"IPv4";
            if(six && !ipv6Supported) {
                if(hasFamily) lines.Add("系统未启用 IPv6，未检查 IPv6 路径。");
                return;
            }
            if(status==RouteStatus.Selected) return;
            if(status==RouteStatus.OtherAdapter) {
                string names=Names(targets,selectedId,false);
                if(names.Length==0) names="其他接口";
                if(!hasFamily)
                    lines.Add("所选网卡未提供 "+family+"，系统到 Quad9 的 "+family+" 出口是「"+names+"」，"+family+" 查询可能经其他网卡。");
                else
                    lines.Add("系统到 Quad9 的 "+family+" 路由指向「"+names+"」，与所选网卡「"+selectedName+"」不一致。仅修改所选网卡可能不影响系统解析。");
                return;
            }
            if(status==RouteStatus.Vpn) {
                bool selectedVpn=AllVpnOnSelected(targets,selectedId);
                string names=Names(targets,selectedId,true);
                if(names.Length==0) names=Names(targets,selectedId,false);
                if(names.Length==0) names="VPN/隧道";
                if(selectedVpn)
                    lines.Add("所选网卡「"+selectedName+"」疑似 VPN/隧道，系统到 Quad9 的 "+family+" 出口经此网卡。VPN 可能在隧道内使用独立 DNS。");
                else
                    lines.Add("系统到 Quad9 的 "+family+" 出口经 VPN/隧道「"+names+"」，与所选网卡「"+selectedName+"」不一致。VPN 可能使用独立 DNS，所选网卡设置不一定影响系统解析。");
                return;
            }
            if(status==RouteStatus.NoRoute) {
                if(hasFamily)
                    lines.Add("系统当前没有到 Quad9 "+family+" 地址的可用路由，或路由不完整，"+family+" 解析可能失败。");
                return;
            }
            if(status==RouteStatus.Unknown) {
                if(hasFamily || six)
                    lines.Add("系统到 Quad9 "+family+" 地址的实际出接口未知，无法确认，请结合系统解析验证核对。");
            }
        }

        public static RouteAssessment Assess(RouteReviewResult result,Adapter adapter) {
            if(adapter==null) return Assess(result,Guid.Empty,"所选网卡",false,false,false);
            return Assess(result,adapter.Id,adapter.Name,adapter.Active,adapter.V4,adapter.V6);
        }

        public static RouteAssessment Check(Adapter adapter) {
            return Assess(Observe(),adapter);
        }

        public static RouteAssessment Assess(RouteReviewResult result,Guid selectedId,string selectedName,
            bool active,bool hasV4,bool hasV6) {
            var assessment=new RouteAssessment();
            string selected=string.IsNullOrEmpty(selectedName)?"所选网卡":selectedName;
            if(result==null || !result.Available) {
                assessment.IPv4Status=RouteStatus.Unknown;
                assessment.IPv6Status=RouteStatus.Unknown;
                assessment.Summary="无法读取系统到 Quad9 的路由信息，实际出接口未知。";
                if(active) assessment.NetworkNote="系统路由未知。无法读取本机路由表，不能确认系统到 Quad9 的出接口。";
                return assessment;
            }
            var v4=new List<RouteTargetState>();
            var v6=new List<RouteTargetState>();
            if(result.Targets!=null) foreach(var target in result.Targets) {
                if(target==null) continue;
                if(target.IsIPv6) v6.Add(target); else v4.Add(target);
            }
            assessment.IPv4Status=ClassifyTargets(v4,selectedId);
            assessment.IPv6Unavailable=!result.IPv6Supported;
            assessment.IPv6Status=result.IPv6Supported?ClassifyTargets(v6,selectedId):RouteStatus.Unavailable;
            assessment.IPv4Interface=Names(v4,selectedId,false);
            assessment.IPv6Interface=Names(v6,selectedId,false);
            assessment.IPv4Consistent=assessment.IPv4Status==RouteStatus.Selected;
            assessment.IPv6Consistent=assessment.IPv6Status==RouteStatus.Selected;
            assessment.Summary=DescribeSystem(result);
            if(!active) return assessment;
            var lines=new List<string>();
            AddNote(lines,assessment.IPv4Status,v4,selectedId,selected,false,hasV4,result.IPv6Supported);
            AddNote(lines,assessment.IPv6Status,v6,selectedId,selected,true,hasV6,result.IPv6Supported);
            assessment.NetworkNote=string.Join("\n",lines.ToArray());
            return assessment;
        }

        static string DescribeFamily(RouteReviewResult result,bool six) {
            string family=six?"IPv6":"IPv4";
            if(six && !result.IPv6Supported) return family+" 未启用";
            var targets=new List<RouteTargetState>();
            if(result.Targets!=null) foreach(var target in result.Targets)
                if(target!=null && target.IsIPv6==six) targets.Add(target);
            if(targets.Count==0) return family+" 未检查";
            var resolved=new List<RouteTargetState>();
            var failed=new List<RouteTargetState>();
            foreach(var target in targets) {
                if(target.Error!=0 || !target.Resolved) failed.Add(target); else resolved.Add(target);
            }
            if(resolved.Count==0) {
                bool anyError=false;
                foreach(var target in failed) if(target.Error!=0) anyError=true;
                return family+(anyError?" 无可用路由":" 出接口未知");
            }
            var names=new List<string>();
            bool vpn=false;
            foreach(var target in resolved) {
                if(target.IsVpn) vpn=true;
                string name=string.IsNullOrEmpty(target.InterfaceName)?target.InterfaceDescription:target.InterfaceName;
                if(string.IsNullOrEmpty(name)) name="未命名接口";
                if(!names.Contains(name)) names.Add(name);
            }
            names.Sort(StringComparer.Ordinal);
            string text=family+" 经「"+string.Join("、",names.ToArray())+"」";
            if(vpn) text+="（疑似 VPN/隧道）";
            if(names.Count>1) text+="（多个接口）";
            if(failed.Count>0) text+="，部分目标无路由或未知";
            return text;
        }

        public static string DescribeSystem(RouteReviewResult result) {
            if(result==null || !result.Available) return "本机到 Quad9 的路由　未知（无法读取路由表）。";
            return "本机到 Quad9 的路由　"+DescribeFamily(result,false)+"　·　"+DescribeFamily(result,true)+
                "。仅依据本机路由表，VPN 分流、代理或浏览器独立 DNS 可能改变实际路径。";
        }

        public static string SystemSummary() {
            return DescribeSystem(Observe());
        }
    }
}
