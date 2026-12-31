using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace ChengDun {
    public sealed partial class Shell {
        [DllImport("dnsapi.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern int DnsQuery_W(string name,ushort type,uint flags,IntPtr servers,out IntPtr records,IntPtr reserved);
        [DllImport("dnsapi.dll",ExactSpelling=true)] static extern void DnsFree(IntPtr list,int freeType);
        internal static string FilterResult(int status) {
            // NXDOMAIN alone does not identify which resolver sent it or why.
            if(status==9003)return "示例域名返回 NXDOMAIN，符合拦截预期。仅凭此结果不能确认拦截来源，请另行验证系统解析路径。";
            if(status==0)return "示例域名返回了解析结果，未观察到预期的拦截。请检查其他网卡、代理与 VPN。";
            return "示例查询未完成，无法判断过滤状态（"+status+"）。请检查系统解析路径。";
        }
        static string QueryExample() {
            IntPtr records=IntPtr.Zero;
            try {
                return FilterResult(DnsQuery_W("isitblocked.org.",1,0x8|0x40|0x800,IntPtr.Zero,out records,IntPtr.Zero));
            }finally{if(records!=IntPtr.Zero)DnsFree(records,1);}
        }
        async void TestFilter() {
            if(checking || changing || editingRules)return;
            if(!Confirm("测试过滤效果","将通过系统 DNS 查询 Quad9 的示例域名 isitblocked.org。只发出 DNS 查询，不访问网页，不修改配置。仅代表本次系统查询，浏览器可能使用其他解析器。"))return;
            checking=true;DnsButtons();Set("DnsResult","正在查询示例域名…");
            try { string result=await Task.Run(()=>QueryExample());if(!disposed)Set("DnsResult",result); }
            catch(Exception){if(!disposed)Set("DnsResult","未能完成示例查询，请稍后重试。");}
            finally {
                checking=false;
                if(!disposed){DnsButtons();Record("DNS","过滤示例测试",Get<System.Windows.Controls.TextBlock>("DnsResult").Text);}
            }
        }
    }
}
