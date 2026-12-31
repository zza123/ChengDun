using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;

namespace ChengDun {
    // Snapshot what the user reviewed. Never take restore addresses from the UI or command line.
    public sealed class DnsPlan {
        readonly Guid id;
        readonly string name,network,servers,topology;
        readonly bool active,v4,v6;
        internal readonly string Saved,Current,Recovery;
        public readonly string Details,Conflict;
        public bool CleanupOnly {get {return Saved!=null && Current==Recovery;}}
        public readonly bool AlreadySet;

        DnsPlan(Adapter n,string saved,DnsState current,DnsState target) {
            id=n.Id;name=n.Name;network=n.Network;servers=string.Join(",",n.Dns);
            active=n.Active;v4=n.V4;v6=n.V6;
            topology=n.Topology;
            Saved=saved;Current=current.Serialize();
            Recovery=saved==null?Managed(current).Serialize():target.Serialize();
            AlreadySet=saved==null && Current==target.Serialize();
            var lines=new List<string>();
            var conflicts=new List<string>();
            foreach(bool six in new[]{false,true}) {
                var before=current.Get(six);
                if(before==null) continue;
                var after=target.Get(six);
                string protocol=six?"IPv6":"IPv4";
                bool changed=saved!=null && before!=after && before!=(six?Quad9.Secure6:Quad9.Secure4);
                if(changed) conflicts.Add(protocol);
                lines.Add(protocol+"　"+Label(before)+(before==after?(saved==null?"（不纳入备份）":"（无需更改）"):
                    changed?"　与备份不符，原值为 "+Label(after):"　→　"+Label(after)));
            }
            Details=string.Join("\n",lines);
            if(conflicts.Count>0) Conflict=string.Join("、",conflicts)+" 配置已变化。已暂停整张网卡的还原并保留备份。请核对 VPN 或管理员设置，手动恢复原值后刷新。";
        }
        // An already configured family requires no change. Older records can include it.
        static DnsState Managed(DnsState original) {
            return new DnsState {
                V4=original.V4==Quad9.Secure4?null:original.V4,
                V6=original.V6==Quad9.Secure6?null:original.V6
            };
        }
        static string Label(string value){return value==""?"自动获取":value.Replace(",","、");}
        public bool Matches(DnsPlan p) {
            return p!=null && id==p.id && name==p.name && network==p.network && topology==p.topology && servers==p.servers &&
                active==p.active && v4==p.v4 && v6==p.v6 && Saved==p.Saved && Current==p.Current;
        }
        internal static DnsState Read(IDnsStore store,Guid id,bool four,bool six) {
            var state=new DnsState {V4=four?store.Read(id,false):null,V6=six?store.Read(id,true):null};
            if((four && state.V4==null) || (six && state.V6==null))
                throw new InvalidOperationException("无法确认当前 DNS 设置。");
            return DnsState.Parse(state.Serialize());
        }
        public static DnsPlan Prepare(IDnsStore store,Adapter n,bool restore) {
            if(n==null || n.Id==Guid.Empty || n.Dns==null) throw new InvalidOperationException("无法确认网卡。");
            var saved=store.Load(n.Id);
            DnsState target;
            if(restore) {
                if(saved==null) throw new InvalidOperationException("此网卡没有备份。");
                target=DnsState.Parse(saved);
                var managed=Managed(target);
                if(managed.V4!=null || managed.V6!=null) target=managed;
            } else {
                if(saved!=null) throw new InvalidOperationException("已有备份，请先还原。");
                if(!n.Active || (!n.V4 && !n.V6)) throw new InvalidOperationException("请选择有默认网关的联网网卡。");
                if(n.Dns.Any(d=>IPAddress.Parse(d).AddressFamily==AddressFamily.InterNetworkV6?!n.V6:!n.V4))
                    throw new InvalidOperationException("现用 DNS 的协议与可用网络不一致，请手动检查。");
                target=new DnsState {V4=n.V4?Quad9.Secure4:null,V6=n.V6?Quad9.Secure6:null};
            }
            var current=Read(store,n.Id,target.V4!=null,target.V6!=null);
            return new DnsPlan(n,saved,current,target);
        }
    }
}
