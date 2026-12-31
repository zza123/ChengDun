using System;
using System.Collections.Generic;
using System.Management;
using System.Linq;
using Microsoft.Win32;

namespace ChengDun {
    public class Check {
        public string Item {get;set;}
        public string Level {get;set;}
        public string Text {get;set;}
        public string Action {get;set;}
        public Check(string name,string level,string text,string action) {
            Item=name;Level=level;Text=text;Action=action;
        }
    }
    public static class Health {
        const string DefenderReview="在 Windows 安全中心核对当前防病毒提供程序。第三方产品接管时 Defender 可能未启用。";
        static bool TryBool(object value,out bool result) {
            result=false;
            if(!(value is bool)) return false;
            result=(bool)value;return true;
        }
        static bool TryDays(object value,out int days) {
            days=0;
            if(value is int) { int v=(int)value;if(v<0) return false;days=v;return true; }
            if(value is uint) { uint v=(uint)value;if(v>(uint)int.MaxValue) return false;days=(int)v;return true; }
            if(value is short) { short v=(short)value;if(v<0) return false;days=v;return true; }
            if(value is ushort) { days=(ushort)value;return true; }
            if(value is byte) { days=(byte)value;return true; }
            if(value is sbyte) { sbyte v=(sbyte)value;if(v<0) return false;days=v;return true; }
            if(value is long) { long v=(long)value;if(v<0 || v>int.MaxValue) return false;days=(int)v;return true; }
            if(value is ulong) { ulong v=(ulong)value;if(v>(ulong)int.MaxValue) return false;days=(int)v;return true; }
            return false;
        }
        static object ReadField(Func<string,object> field,string name) {
            try { return field(name); } catch { return null; }
        }
        public static Check[] ParseDefender(Func<string,object> field) {
            var list=new List<Check>();
            if(field==null) {
                list.Add(new Check("实时防病毒","未知","未取得 Defender 状态",DefenderReview));
                return list.ToArray();
            }
            bool active,realtime;
            if(!TryBool(ReadField(field,"AntivirusEnabled"),out active) ||
               !TryBool(ReadField(field,"RealTimeProtectionEnabled"),out realtime)) {
                list.Add(new Check("实时防病毒","未知","未取得 Defender 状态",DefenderReview));
                return list.ToArray();
            }
            if(!active || !realtime) {
                list.Add(new Check("实时防病毒","待核实","Defender 未处于主动实时防护状态",DefenderReview));
                return list.ToArray();
            }
            list.Add(new Check("实时防病毒","正常","Defender 实时防护已开启",DefenderReview));
            int days;
            if(TryDays(ReadField(field,"AntivirusSignatureAge"),out days))
                list.Add(new Check("病毒库更新",days>3?"关注":"正常","上次更新距今 "+days+" 天","若超过 3 天，请在安全中心检查保护更新。"));
            else
                list.Add(new Check("病毒库更新","未知","未取得病毒库更新状态","请在安全中心核对保护更新。"));
            bool tamper;
            if(TryBool(ReadField(field,"IsTamperProtected"),out tamper))
                list.Add(new Check("防篡改保护",tamper?"正常":"关注",tamper?"已开启":"未开启","建议在病毒和威胁防护设置中开启防篡改保护。"));
            else
                list.Add(new Check("防篡改保护","未知","未取得防篡改状态","请在病毒和威胁防护设置中核对防篡改保护。"));
            return list.ToArray();
        }
        static void Defender(List<Check> list) {
            bool added=false;
            try {
                var options=new EnumerationOptions {Timeout=TimeSpan.FromSeconds(6)};
                using(var s=new ManagementObjectSearcher(@"root\Microsoft\Windows\Defender","SELECT * FROM MSFT_MpComputerStatus",options))
                using(var result=s.Get()) foreach(ManagementObject o in result) using(o) {
                    var row=o;
                    list.AddRange(ParseDefender(delegate(string name) { return row[name]; }));
                    added=true;
                    return;
                }
            } catch(Exception) {}
            if(!added) list.Add(new Check("实时防病毒","未知","未取得 Defender 状态",DefenderReview));
        }
        static void Firewall(List<Check> list) {
            dynamic fw=null;
            try {
                fw=Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2"));
                int current=fw.CurrentProfileTypes;
                if((current&7)==0) throw new InvalidOperationException();
                List<string> profiles=new List<string>();bool off=false;
                foreach(int n in new[]{1,2,4}) if((current&n)!=0) {
                    bool on=fw.FirewallEnabled[n];
                    profiles.Add((n==1?"域":n==2?"专用":"公用")+(on?"已开启":"未开启"));
                    if(!on) off=true;
                }
                list.Add(new Check("系统防火墙",off?"关注":"正常",string.Join("，",profiles),"核对当前网络的防火墙及允许通过的应用，避免不必要的放行。"));
            } catch {list.Add(new Check("系统防火墙","未知","无法读取当前网络配置","请在 Windows 安全中心核对防火墙。"));}
            finally {if(fw!=null) System.Runtime.InteropServices.Marshal.ReleaseComObject(fw);}
        }
        public static Check[] Scan() {
            var items=new List<Check>();
            Firewall(items);
            try {
                object r=Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Terminal Server","fDenyTSConnections",null);
                if(r==null) throw new InvalidOperationException();
                bool on=Convert.ToInt32(r)==0;
                items.Add(new Check("远程桌面",on?"关注":"正常",on?"系统允许远程桌面连接":"系统已禁用远程桌面","允许连接不等于公网可达。不使用时建议关闭，需要时限制到可信私网。"));
            }catch{items.Add(new Check("远程桌面","未知","无法读取远程桌面配置","在系统设置中核实远程访问。"));}
            try {
                using(var u=Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired"))
                using(var c=Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending")) {
                    bool wait=u!=null || c!=null;
                    items.Add(new Check("更新后重启",wait?"关注":"正常",wait?"检测到待重启标记":"未发现常见的待重启标记","此项不能确认所有补丁已安装，请定期检查 Windows 更新。"));
                }
            }catch{items.Add(new Check("更新后重启","未知","无法读取重启标记","在 Windows 更新中手动核对。"));}
            Defender(items);
            items.AddRange(PlatformHealth.Scan());
            return items.ToArray();
        }
    }
}
