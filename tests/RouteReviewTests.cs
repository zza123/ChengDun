using System;
using System.Collections.Generic;
using System.Net.NetworkInformation;

namespace ChengDun {
    internal static class RouteReviewTests {
        sealed class MockStore : IDnsStore {
            public string Original,Four="",Six="";
            public int Writes;
            public string Load(Guid id) { return Original; }
            public void Save(Guid id,string state) { Original=state; }
            public void Remove(Guid id) { Original=null; }
            public string Read(Guid id,bool v6) { return v6?Six:Four; }
            public void Set(Guid id,bool v6,string list) {
                Writes++;
                if(v6) Six=list; else Four=list;
            }
        }

        static RouteInterfaceInfo Iface(Guid id,string name,NetworkInterfaceType type,bool up,bool vpn) {
            return new RouteInterfaceInfo {Id=id,Name=name,Type=type,IsUp=up,IsVpn=vpn};
        }

        static RouteTargetState Target(string address,bool v6,uint index,int error,
            IDictionary<uint,RouteInterfaceInfo> map) {
            return RouteReview.ResolveTarget(address,v6,index,error,map);
        }

        static RouteTargetState[] Targets(uint v4Index,uint v6Index,IDictionary<uint,RouteInterfaceInfo> map) {
            return new[]{
                Target("9.9.9.9",false,v4Index,0,map),
                Target("149.112.112.112",false,v4Index,0,map),
                Target("2620:fe::fe",true,v6Index,0,map),
                Target("2620:fe::9",true,v6Index,0,map)
            };
        }

        static bool Fails(Action action) {
            try { action(); return false; } catch { return true; }
        }

        public static void Run(Action<bool,string> ok) {
            if(ok==null) throw new ArgumentNullException("ok");

            // Official protocol records are classified explicitly and never overclaim the browser path.
            var doh=ProtocolReview.Parse(" DoH. ");
            ok(doh.Kind==DnsProtocolKind.Doh && doh.Encrypted && doh.Name=="DoH",
                "official DoH record is normalized and marked encrypted");
            string dohText=ProtocolReview.Describe("doh");
            ok(dohText.Contains("到达 Quad9") && dohText.Contains("DoH") && dohText.Contains("加密")
                && dohText.Contains("浏览器") && dohText.Contains("不代表所有应用")
                && !dohText.Contains("明文") && !dohText.Contains("DoT"),
                "DoH message states encrypted protocol and browser caveat");

            var dot=ProtocolReview.Parse("dot");
            string dotText=ProtocolReview.Describe("dot");
            ok(dot.Kind==DnsProtocolKind.Dot && dot.Encrypted && dotText.Contains("DoT")
                && dotText.Contains("加密") && dotText.Contains("浏览器")
                && !dotText.Contains("明文") && !dotText.Contains("DoH"),
                "DoT message is distinct from DoH and plaintext");

            var udp=ProtocolReview.Parse("do53-udp");
            var tcp=ProtocolReview.Parse("do53-tcp");
            string udpText=ProtocolReview.Describe("do53-udp");
            string tcpText=ProtocolReview.Describe("do53-tcp");
            ok(udp.Kind==DnsProtocolKind.Plaintext && !udp.Encrypted && udp.Transport=="UDP 53"
                && tcp.Kind==DnsProtocolKind.Plaintext && !tcp.Encrypted && tcp.Transport=="TCP 53"
                && udpText.Contains("明文") && udpText.Contains("未加密") && tcpText.Contains("TCP 53")
                && !udpText.Contains("DoH") && !udpText.Contains("DoT"),
                "plaintext UDP and TCP records are distinguished from encrypted protocols");

            var dnsCrypt=ProtocolReview.Parse("dnscrypt-udp");
            string dnsCryptText=ProtocolReview.Describe("dnscrypt-udp");
            ok(dnsCrypt.Kind==DnsProtocolKind.DnsCrypt && dnsCrypt.Encrypted
                && dnsCryptText.Contains("DNSCrypt") && dnsCryptText.Contains("加密")
                && !dnsCryptText.Contains("明文"),
                "DNSCrypt is reported as another encrypted protocol");

            var unknown=ProtocolReview.Parse("mystery-protocol");
            string unknownText=ProtocolReview.Describe("mystery-protocol");
            ok(unknown.Kind==DnsProtocolKind.Unknown && !unknown.Encrypted
                && !unknownText.Contains("到达 Quad9") && !unknownText.Contains("mystery-protocol") && unknownText.Contains("未知") && unknownText.Contains("无法确认是否加密")
                && unknownText.Contains("浏览器") && !unknownText.Contains("明文"),
                "unrecognized official record is explicitly unknown");
            ok(ProtocolReview.Parse(null).Kind==DnsProtocolKind.Unknown
                && ProtocolReview.Parse("").Kind==DnsProtocolKind.Unknown
                && ProtocolReview.Describe(null).Contains("未知"),
                "missing protocol record is unknown rather than assumed encrypted");
            string failure=ProtocolReview.DescribeFailure(9002);
            ok(failure.Contains("未能验证") && failure.Contains("VPN") && failure.Contains("9002")
                && ProtocolReview.DescribeFailure(0,false).Contains("未能验证"),
                "failed verification keeps cause and error code");

            // Synthetic interfaces and routes; no system calls are needed for these checks.
            Guid selected=Guid.Parse("11111111-1111-1111-1111-111111111111");
            Guid other=Guid.Parse("22222222-2222-2222-2222-222222222222");
            Guid vpn=Guid.Parse("33333333-3333-3333-3333-333333333333");
            Guid extra=Guid.Parse("44444444-4444-4444-4444-444444444444");
            var selectedInfo=Iface(selected,"以太网",NetworkInterfaceType.Ethernet,true,false);
            var otherInfo=Iface(other,"Wi-Fi",NetworkInterfaceType.Wireless80211,true,false);
            var vpnInfo=Iface(vpn,"公司 VPN",NetworkInterfaceType.Ppp,true,true);
            var extraInfo=Iface(extra,"新网卡",NetworkInterfaceType.Ethernet,true,false);
            var map=new Dictionary<uint,RouteInterfaceInfo>();
            map[12]=selectedInfo;map[24]=otherInfo;map[36]=vpnInfo;
            var interfaces=new[]{selectedInfo,otherInfo,vpnInfo};

            RouteReviewResult good=RouteReview.BuildResult(interfaces,Targets(12,12,map),true);
            ok(good.Available && good.Targets.Length==4 && good.TopologyKey.Contains("if=")
                && good.TopologyKey.Contains("rt=") && good.Summary.Contains("IPv4")
                && good.Summary.Contains("IPv6") && good.Summary.Contains("以太网"),
                "dual-stack observation records both families and topology");
            RouteAssessment goodCheck=RouteReview.Assess(good,selected,"以太网",true,true,true);
            ok(goodCheck.IPv4Status==RouteStatus.Selected && goodCheck.IPv6Status==RouteStatus.Selected
                && goodCheck.IPv4Consistent && goodCheck.IPv6Consistent
                && goodCheck.NetworkNote=="","matching dual-stack route keeps the selected adapter quiet");

            RouteReviewResult otherRoute=RouteReview.BuildResult(interfaces,Targets(24,12,map),true);
            RouteAssessment otherCheck=RouteReview.Assess(otherRoute,selected,"以太网",true,true,true);
            ok(otherCheck.IPv4Status==RouteStatus.OtherAdapter && !otherCheck.IPv4Consistent
                && otherCheck.IPv6Status==RouteStatus.Selected
                && otherCheck.NetworkNote.Contains("IPv4") && otherCheck.NetworkNote.Contains("Wi-Fi")
                && otherCheck.NetworkNote.Contains("以太网") && otherCheck.NetworkNote.Contains("不一致")
                && !otherCheck.NetworkNote.Contains("IPv6"),
                "route through another adapter warns that changing the selected adapter may not affect resolution");

            RouteReviewResult mixedRoute=RouteReview.BuildResult(interfaces,new[]{
                Target("9.9.9.9",false,12,0,map),
                Target("149.112.112.112",false,24,0,map),
                Target("2620:fe::fe",true,12,0,map),
                Target("2620:fe::9",true,12,0,map)
            },true);
            RouteAssessment mixedCheck=RouteReview.Assess(mixedRoute,selected,"以太网",true,true,true);
            ok(mixedCheck.IPv4Status==RouteStatus.OtherAdapter
                && mixedCheck.NetworkNote.Contains("Wi-Fi") && mixedCheck.NetworkNote.Contains("以太网")
                && mixedCheck.NetworkNote.Contains("不一致"),
                "multiple Quad9 targets leaving through different adapters are not reported as consistent");

            RouteReviewResult vpnRoute=RouteReview.BuildResult(interfaces,Targets(36,36,map),true);
            RouteAssessment vpnCheck=RouteReview.Assess(vpnRoute,selected,"以太网",true,true,true);
            ok(vpnCheck.IPv4Status==RouteStatus.Vpn && vpnCheck.IPv6Status==RouteStatus.Vpn
                && vpnCheck.NetworkNote.Contains("VPN/隧道") && vpnCheck.NetworkNote.Contains("公司 VPN")
                && vpnCheck.NetworkNote.Contains("不一致") && vpnCheck.NetworkNote.Contains("独立 DNS"),
                "VPN egress is reported separately from another physical adapter");

            RouteAssessment selectedVpn=RouteReview.Assess(vpnRoute,vpn,"公司 VPN",true,true,true);
            ok(selectedVpn.IPv4Status==RouteStatus.Vpn
                && selectedVpn.NetworkNote.Contains("所选网卡「公司 VPN」疑似 VPN/隧道")
                && selectedVpn.NetworkNote.Contains("独立 DNS"),
                "selected VPN adapter is identified as a tunnel with DNS caveat");

            ok(RouteReview.LooksLikeVpn(NetworkInterfaceType.Ppp,"宽带连接","") &&
                RouteReview.LooksLikeVpn(NetworkInterfaceType.Ethernet,"wg0","WireGuard Tunnel") &&
                RouteReview.LooksLikeVpn(NetworkInterfaceType.Tunnel,"tun0","") &&
                !RouteReview.LooksLikeVpn(NetworkInterfaceType.Ethernet,"以太网","Intel Ethernet"),
                "VPN detection covers PPP, tunnel type and tunnel adapter descriptions");

            RouteReviewResult noRoute=RouteReview.BuildResult(interfaces,new[]{
                Target("9.9.9.9",false,0,1168,map),
                Target("149.112.112.112",false,0,1168,map),
                Target("2620:fe::fe",true,12,0,map),
                Target("2620:fe::9",true,12,0,map)
            },true);
            RouteAssessment noRouteCheck=RouteReview.Assess(noRoute,selected,"以太网",true,true,true);
            ok(noRouteCheck.IPv4Status==RouteStatus.NoRoute && noRouteCheck.IPv6Status==RouteStatus.Selected
                && noRouteCheck.NetworkNote.Contains("没有到 Quad9 IPv4") && noRouteCheck.NetworkNote.Contains("路由"),
                "missing route is reported as unknown path instead of success");

            RouteReviewResult unmapped=RouteReview.BuildResult(interfaces,new[]{
                Target("9.9.9.9",false,999,0,map),
                Target("149.112.112.112",false,999,0,map),
                Target("2620:fe::fe",true,12,0,map),
                Target("2620:fe::9",true,12,0,map)
            },true);
            RouteAssessment unmappedCheck=RouteReview.Assess(unmapped,selected,"以太网",true,true,true);
            ok(unmappedCheck.IPv4Status==RouteStatus.Unknown
                && unmappedCheck.NetworkNote.Contains("无法确认") && unmappedCheck.NetworkNote.Contains("IPv4"),
                "unknown interface index is reported as unknown");

            RouteReviewResult v6Off=RouteReview.BuildResult(interfaces,new[]{
                Target("9.9.9.9",false,12,0,map),
                Target("149.112.112.112",false,12,0,map),
                Target("2620:fe::fe",true,0,-2,map),
                Target("2620:fe::9",true,0,-2,map)
            },false);
            RouteAssessment v6OffCheck=RouteReview.Assess(v6Off,selected,"以太网",true,true,true);
            ok(v6OffCheck.IPv6Status==RouteStatus.Unavailable && v6OffCheck.IPv6Unavailable
                && v6OffCheck.NetworkNote.Contains("未启用 IPv6")
                && v6Off.Summary.Contains("IPv6 未启用"),
                "disabled IPv6 is unavailable and does not claim a v6 route");

            RouteReviewResult v6NoRoute=RouteReview.BuildResult(interfaces,new[]{
                Target("9.9.9.9",false,12,0,map),
                Target("149.112.112.112",false,12,0,map),
                Target("2620:fe::fe",true,0,1168,map),
                Target("2620:fe::9",true,0,1168,map)
            },true);
            RouteAssessment v6NoRouteCheck=RouteReview.Assess(v6NoRoute,selected,"以太网",true,true,true);
            ok(v6NoRouteCheck.IPv6Status==RouteStatus.NoRoute
                && v6NoRouteCheck.NetworkNote.Contains("IPv6")
                && v6NoRouteCheck.NetworkNote.Contains("没有到 Quad9 IPv6"),
                "missing IPv6 route is warned when the selected adapter has IPv6");

            RouteReviewResult v6Other=RouteReview.BuildResult(interfaces,Targets(12,24,map),true);
            RouteAssessment v6OtherCheck=RouteReview.Assess(v6Other,selected,"以太网",true,true,false);
            ok(v6OtherCheck.IPv6Status==RouteStatus.OtherAdapter
                && v6OtherCheck.NetworkNote.Contains("未提供 IPv6")
                && v6OtherCheck.NetworkNote.Contains("Wi-Fi"),
                "IPv6 egress through another adapter is warned even for an IPv4-only selection");

            // Route and interface changes alter the topology key used by existing confirmations.
            RouteReviewResult same=RouteReview.BuildResult(interfaces,Targets(12,12,map),true);
            RouteReviewResult moved=RouteReview.BuildResult(interfaces,Targets(24,12,map),true);
            RouteReviewResult added=RouteReview.BuildResult(new[]{selectedInfo,otherInfo,vpnInfo,extraInfo},
                Targets(12,12,map),true);
            RouteReviewResult down=RouteReview.BuildResult(
                new[]{Iface(selected,"以太网",NetworkInterfaceType.Ethernet,false,false),otherInfo,vpnInfo},
                Targets(12,12,map),true);
            RouteReviewResult failed=RouteReview.BuildResult(interfaces,new[]{
                Target("9.9.9.9",false,0,1168,map),
                Target("149.112.112.112",false,12,0,map),
                Target("2620:fe::fe",true,12,0,map),
                Target("2620:fe::9",true,12,0,map)
            },true);
            ok(same.TopologyKey!=moved.TopologyKey && same.TopologyKey!=added.TopologyKey
                && same.TopologyKey!=down.TopologyKey && same.TopologyKey!=failed.TopologyKey,
                "route selection, adapter addition, adapter loss and route failure change topology");

            var nic=new Adapter {
                Id=selected,Name="以太网",Dns=new[]{"192.0.2.53"},
                Active=true,V4=true,V6=true,Topology=same.TopologyKey
            };
            var store=new MockStore {Four="192.0.2.53",Six="2001:db8::53"};
            var plan=DnsPlan.Prepare(store,nic,false);
            ok(plan!=null && plan.Conflict==null && plan.Matches(DnsPlan.Prepare(store,nic,false)),
                "unchanged route topology keeps an existing DNS confirmation valid");
            nic.Topology=moved.TopologyKey;
            ok(!plan.Matches(DnsPlan.Prepare(store,nic,false)),
                "route topology change invalidates the existing DNS confirmation");
            bool failedChange=Fails(delegate { Quad9.Change(store,nic,false,plan); });
            ok(failedChange && store.Writes==0 && store.Original==null,
                "changed route topology stops DNS write before backup or mutation");

            var adapter=new Adapter {
                Id=selected,Name="以太网",Active=true,V4=true,V6=true,Connected=2,
                RouteNote=otherCheck.NetworkNote
            };
            ok(adapter.NetworkNote.Contains("检测到 2 张有网关的联网网卡")
                && adapter.NetworkNote.Contains("仅操作所选网卡")
                && adapter.NetworkNote.Contains("IPv4") && adapter.NetworkNote.Contains("Wi-Fi"),
                "Adapter.NetworkNote combines multi-adapter hint with route warning");
            var single=new Adapter();
            ok(single.NetworkNote=="","Adapter without route warning keeps the old empty note");
            single.RouteNote="系统到 Quad9 的 IPv4 实际出口不一致。";
            ok(single.NetworkNote.Contains("IPv4"),"Adapter.NetworkNote exposes a route warning");

            RouteReviewResult unavailable=new RouteReviewResult();
            unavailable.Available=false;
            RouteAssessment unavailableCheck=RouteReview.Assess(unavailable,selected,"以太网",true,true,true);
            ok(unavailableCheck.IPv4Status==RouteStatus.Unknown
                && unavailableCheck.NetworkNote.Contains("无法读取")
                && unavailableCheck.Summary.Contains("无法读取"),
                "unavailable route observation is reported as unknown");

            RouteReviewResult live=RouteReview.Observe();
            ok(live!=null && live.TopologyKey.Length>0 && live.Summary.Contains("Quad9")
                && live.Summary.Contains("路由"),
                "read-only route observation returns a bounded summary without packets");
            if(live.Available)
                ok(live.Targets.Length==4,
                    "read-only route observation covers all four official Quad9 targets");
        }
    }
}
