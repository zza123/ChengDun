using Microsoft.Win32;
using System;
using System.Linq;
using System.ComponentModel;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;

namespace ChengDun {
    public class Adapter {
        public Guid Id;
        public string Name;
        public string[] Dns;
        public string Network="",Topology="";
        public string RouteNote="";
        public int Connected;
        public string NetworkNote {
            get {
                string note=Connected>1?"检测到 "+Connected+" 张有网关的联网网卡，仅操作所选网卡。系统查询也可能走其他网卡。":"";
                if(!string.IsNullOrEmpty(RouteNote)) note=(note.Length==0?"":note+"\n")+RouteNote;
                return note;
            }
        }
        public DnsPlan Plan;
        public string Problem;
        public bool Active,V4,V6,Backup;
        public override string ToString(){return Name+(Active?"":"  ·  未连接")+(Backup?"  ·  有备份":"");}
    }

    // The empty string means automatic. Null means this address family is untouched.
    public class DnsState {
        public string V4,V6;
        public string Serialize() { return "1|"+(V4??"-")+"|"+(V6??"-"); }
        public static DnsState Parse(string s) {
            if(string.IsNullOrEmpty(s) || s.Length>2048) throw new FormatException("备份缺失或过长。");
            var v=s.Split('|');
            if(v.Length!=3 || v[0]!="1" || (v[1]=="-" && v[2]=="-")) throw new FormatException("备份格式异常");
            var state=new DnsState {V4=v[1]=="-"?null:Normalize(v[1],false),V6=v[2]=="-"?null:Normalize(v[2],true)};
            if(state.Serialize()!=s) throw new FormatException("备份不是澄盾写入的标准格式。");
            return state;
        }
        public string Get(bool six){return six?V6:V4;}
        public static string Normalize(string list,bool v6) {
            var values=list.Split(new[]{',',' ','\t',';'},StringSplitOptions.RemoveEmptyEntries);
            if(values.Length>16) throw new FormatException("DNS 地址过多，请手动处理。");
            return string.Join(",",values.Select(x=>{
                IPAddress ip;
                if(!IPAddress.TryParse(x,out ip) || ip.AddressFamily!=(v6?AddressFamily.InterNetworkV6:AddressFamily.InterNetwork))
                    throw new FormatException("DNS 地址格式异常，未继续操作。");
                return ip.ToString();
            }));
        }
    }
    public interface IDnsStore {
        string Load(Guid id);
        void Save(Guid id,string state);
        void Remove(Guid id);
        string Read(Guid id,bool v6);
        void Set(Guid id,bool v6,string list);
    }
    public sealed class WindowsDnsStore : IDnsStore {
        const string Root=@"SOFTWARE\ChengDun\DnsRecovery";
        public string Load(Guid id) {
            using(var k=Registry.LocalMachine.OpenSubKey(Root)) {
                string key=id.ToString("D");
                if(k==null || !k.GetValueNames().Contains(key,StringComparer.OrdinalIgnoreCase)) return null;
                if(k.GetValueKind(key)!=RegistryValueKind.String) throw new FormatException("备份类型异常。");
                return (string)k.GetValue(key,null,RegistryValueOptions.DoNotExpandEnvironmentNames);
            }
        }
        public void Save(Guid id,string state) {
            using(var k=Registry.LocalMachine.CreateSubKey(Root)) {
                if(k.GetValue(id.ToString("D"))!=null) throw new InvalidOperationException("已有备份，请先还原。");
                k.SetValue(id.ToString("D"),state,RegistryValueKind.String); k.Flush();
            }
        }
        public void Remove(Guid id) {
            using(var k=Registry.LocalMachine.OpenSubKey(Root,true)) k.DeleteValue(id.ToString("D"));
        }
        public string Read(Guid id,bool v6) {
            string path=@"SYSTEM\CurrentControlSet\Services\"+(v6?"Tcpip6":"Tcpip")+@"\Parameters\Interfaces\"+id.ToString("B");
            using(var k=Registry.LocalMachine.OpenSubKey(path)) {
                if(k==null) throw new InvalidOperationException("无法确认网卡的 DNS 来源。");
                string value=(string)k.GetValue("NameServer","",RegistryValueOptions.DoNotExpandEnvironmentNames);
                string list=DnsState.Normalize(value,v6);
                if(value.Length>0 && list.Length==0) throw new FormatException("无法确认 DNS 配置格式。");
                return list;
            }
        }
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        struct DnsSettings {
            public uint Version;
            public ulong Flags;
            public IntPtr Domain;
            [MarshalAs(UnmanagedType.LPWStr)] public string NameServer;
            public IntPtr SearchList;
            public uint RegistrationEnabled,RegisterAdapterName,EnableLLMNR,QueryAdapterName;
            public IntPtr ProfileNameServer;
        }
        [DllImport("iphlpapi.dll",ExactSpelling=true)]
        static extern uint SetInterfaceDnsSettings(Guid id,ref DnsSettings settings);
        public void Set(Guid id,bool v6,string list) {
            var s=new DnsSettings {Version=1,Flags=v6?3UL:2UL,NameServer=DnsState.Normalize(list,v6)};
            uint err=SetInterfaceDnsSettings(id,ref s);
            if(err!=0) throw new Win32Exception((int)err);
            for(int i=0;i<12;i++) {
                if(Read(id,v6)==list) return;
                Thread.Sleep(150);
            }
            throw new InvalidOperationException("写入后读取的 DNS 与目标不符。");
        }
    }
    public static class Quad9 {
        public const string Secure4="9.9.9.9,149.112.112.112", Secure6="2620:fe::fe,2620:fe::9";
        public static string Describe(string[] dns) {
            if(dns==null || dns.Length==0) return "未取得解析器";
            var supported=(Secure4+","+Secure6).Split(',');
            int matches=dns.Count(s=>supported.Contains(s,StringComparer.OrdinalIgnoreCase));
            return matches==0?"未使用 Quad9 安全地址":matches==dns.Length?"已配置安全地址":"混合 DNS · 可能绕过";
        }
        public static List<Adapter> Devices() {
            var store=new WindowsDnsStore(); var result=new List<Adapter>();
            var interfaces=NetworkInterface.GetAllNetworkInterfaces();
            var route=RouteReview.Observe(interfaces);
            foreach(var n in interfaces) {
                Guid id;
                if(!Guid.TryParse(n.Id,out id) || n.NetworkInterfaceType==NetworkInterfaceType.Loopback) continue;
                bool backup;
                string problem=null;
                try {backup=store.Load(id)!=null;}
                catch(Exception) {backup=false;problem="无法核对本机 DNS 备份。请检查访问权限和备份格式。";}
                if(!backup && (n.OperationalStatus!=OperationalStatus.Up ||
                    (n.NetworkInterfaceType!=NetworkInterfaceType.Ethernet && n.NetworkInterfaceType!=NetworkInterfaceType.Wireless80211))) continue;
                try {
                    var p=n.GetIPProperties();
                    bool v4=p.UnicastAddresses.Any(a=>a.Address.AddressFamily==AddressFamily.InterNetwork &&
                        !(a.Address.GetAddressBytes()[0]==169 && a.Address.GetAddressBytes()[1]==254));
                    bool v6=p.UnicastAddresses.Any(a=>a.Address.AddressFamily==AddressFamily.InterNetworkV6 && !a.Address.IsIPv6LinkLocal && !a.Address.IsIPv6SiteLocal);
                    var dns=p.DnsAddresses.Where(a=>!a.IsIPv6SiteLocal).Select(a=>a.ToString()).Distinct().ToArray();
                    bool up=n.OperationalStatus==OperationalStatus.Up && p.GatewayAddresses.Count>0;
                    if(!up && !backup) continue;
                    var network=string.Join(",",p.GatewayAddresses.Select(g=>g.Address.ToString()).OrderBy(x=>x))+"|"+
                        string.Join(",",p.UnicastAddresses.Select(a=>a.Address.ToString()).OrderBy(x=>x));
                    result.Add(new Adapter{Id=id,Name=n.Name,Active=up,Dns=dns,V4=v4,V6=v6,Backup=backup,Network=network,Problem=problem});
                } catch(NetworkInformationException) {if(backup) result.Add(new Adapter{Id=id,Name=n.Name,Backup=true,Dns=new string[0]});}
            }
            int connected=result.Count(a=>a.Active);
            foreach(var n in result) {
                n.Connected=connected;
                n.Topology=route.TopologyKey;
                n.RouteNote=RouteReview.Assess(route,n).NetworkNote;
                if(n.Problem!=null) continue;
                try {n.Plan=DnsPlan.Prepare(store,n,n.Backup);}
                catch(Exception ex){n.Problem="暂停自动操作。"+ex.Message;}
            }
            return result.OrderByDescending(n=>n.Active).ThenByDescending(n=>n.Backup).ToList();
        }
        static void AssertBackup(IDnsStore store,Guid id,string expected) {
            if(store.Load(id)!=expected) throw new InvalidOperationException("备份已变化，已停止操作。");
        }
        static void Restore(IDnsStore store,Guid id,string copy,DnsState original,bool fourAllowed,bool sixAllowed) {
            var errors=new List<string>();
            foreach(bool six in new[]{false,true}) {
                string prior=original.Get(six);
                if(prior==null) continue;
                try {
                    AssertBackup(store,id,copy);
                    var current=store.Read(id,six);
                    if(current==prior) continue;
                    if(!(six?sixAllowed:fourAllowed) || current!=(six?Secure6:Secure4))
                        throw new InvalidOperationException("检测到其他配置，已跳过。");
                    store.Set(id,six,prior);
                    if(store.Read(id,six)!=prior) throw new InvalidOperationException("还原核验失败");
                } catch(Exception ex){errors.Add((six?"IPv6 ":"IPv4 ")+ex.Message);}
            }
            if(errors.Count!=0) throw new InvalidOperationException("未完全还原，请核对备份。"+string.Join(" / ",errors));
            if(DnsPlan.Read(store,id,original.V4!=null,original.V6!=null).Serialize()!=original.Serialize())
                throw new InvalidOperationException("配置再次变化，备份已保留。");
            AssertBackup(store,id,copy);
            store.Remove(id);
        }
        public static void Change(IDnsStore store,Adapter n,bool restore,DnsPlan confirmed=null) {
            var plan=DnsPlan.Prepare(store,n,restore);
            if(confirmed!=null && !confirmed.Matches(plan))
                throw new InvalidOperationException("确认期间网卡、DNS 或备份已变化。请刷新后重新核对。");
            if(plan.Conflict!=null) throw new InvalidOperationException(plan.Conflict);
            if(plan.AlreadySet) return;
            if(restore) {
                var saved=DnsState.Parse(plan.Recovery);
                var current=DnsState.Parse(plan.Current);
                Restore(store,n.Id,plan.Saved,saved,current.V4!=saved.V4,current.V6!=saved.V6);return;
            }
            string copy=plan.Recovery;
            var original=DnsState.Parse(copy);
            store.Save(n.Id,copy);
            AssertBackup(store,n.Id,copy);
            bool attempted4=false,attempted6=false;
            try {
                foreach(bool six in new[]{false,true}) {
                    var prior=original.Get(six);
                    var target=six?Secure6:Secure4;
                    if(prior==null || prior==target) continue;
                    AssertBackup(store,n.Id,copy);
                    if(store.Read(n.Id,six)!=prior) throw new InvalidOperationException("写入前 DNS 已变化。");
                    if(six) attempted6=true;else attempted4=true;
                    store.Set(n.Id,six,target);
                }
                AssertBackup(store,n.Id,copy);
                if((n.V4 && store.Read(n.Id,false)!=Secure4) || (n.V6 && store.Read(n.Id,true)!=Secure6))
                    throw new InvalidOperationException("DNS 设置核验失败");
            } catch(Exception ex) {
                Restore(store,n.Id,copy,original,attempted4,attempted6);
                throw new InvalidOperationException("应用失败，已回到原配置。"+ex.Message);
            }
        }

        // DNS_RECORDW with DNS_TXT_DATAW, one pointer per returned string.
        [StructLayout(LayoutKind.Sequential)]
        struct TxtRecord {
            public IntPtr Next,Name;
            public ushort Type,Length;
            public uint Flags,TTL,Reserved,Count;
            public IntPtr First;
        }
        [DllImport("dnsapi.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern int DnsQuery_W(string name,ushort type,uint flags,IntPtr servers,out IntPtr records,IntPtr reserved);
        [DllImport("dnsapi.dll",ExactSpelling=true)] static extern void DnsFree(IntPtr list,int freeType);
        public static string TestSystem() {
            IntPtr head=IntPtr.Zero;
            int rc=DnsQuery_W("proto.on.quad9.net.",16,0x8|0x40|0x800,IntPtr.Zero,out head,IntPtr.Zero);
            string raw=null;
            bool sawTxt=false;
            try {
                if(rc==0) {
                    for(IntPtr ptr=head;ptr!=IntPtr.Zero;) {
                        var r=(TxtRecord)Marshal.PtrToStructure(ptr,typeof(TxtRecord));
                        if(r.Type==16 && r.Count>0) {
                            string value=r.Count==1 && r.First!=IntPtr.Zero?Marshal.PtrToStringUni(r.First)??"":"";
                            sawTxt=true;
                            if(value.Length>0) {
                                raw=value;
                                if(ProtocolReview.Parse(value).Kind!=DnsProtocolKind.Unknown) break;
                            }
                        }
                        ptr=r.Next;
                    }
                }
                string message=raw!=null?ProtocolReview.Describe(raw):ProtocolReview.DescribeFailure(rc,sawTxt);
                return message+"\n"+RouteReview.SystemSummary();
            } finally {if(head!=IntPtr.Zero) DnsFree(head,1);}
        }
    }
}
