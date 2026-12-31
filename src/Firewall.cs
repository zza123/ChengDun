using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows;

namespace ChengDun {
    internal sealed class FirewallRow {
        internal const string Prefix="ChengDun.Outbound.";
        internal const string Tag="ChengDun Personal | outbound restriction v1";
        public string Name {get;set;}
        public string Application {get;set;}
        public string DisplayName {get {return Owned?"限制出站　·　"+Path.GetFileName(Application):Name;}}
        public string Target {get {return string.IsNullOrEmpty(Application)?"未限定程序":Application;}}
        public string Status {get {return Active?"启用":"停用";}}
        public string Direction {get {return Outbound?"出站":"入站";}}
        public string Decision {get {return Block?"阻止":"允许";}}
        public string Owner {get {return Owned?"澄盾":"只读";}}
        public string Scope {get {return string.Join("、",new[]{(Profiles&1)!=0?"域":null,(Profiles&2)!=0?"专用":null,
            (Profiles&4)!=0?"公用":null}.Where(x=>x!=null));}}
        internal int Profiles,Protocol;
        internal bool Active,Outbound,Block,Unrestricted,Owned;
        internal string Description,Group;
        internal Guid Id {
            get {
                Guid id;
                return Name!=null && Name.StartsWith(Prefix,StringComparison.Ordinal) &&
                    Guid.TryParseExact(Name.Substring(Prefix.Length),"N",out id)?id:Guid.Empty;
            }
        }
        internal static string Mark(string path) {
            using(var sha=SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(path.ToUpperInvariant())));
        }
        internal bool Matches(string marker) {
            return Id!=Guid.Empty && Name==Prefix+Id.ToString("N") && Signature.LocalPath(Application) &&
                Description==Tag && Group=="ChengDun" && Active && Outbound && Block && Unrestricted &&
                Protocol==256 && (Profiles==7 || Profiles==int.MaxValue) && marker==Mark(Application);
        }
    }

    internal interface IFirewallStore {
        List<FirewallRow> Read();
        void Remember(Guid id,string marker);
        void Forget(Guid id);
        void Add(string name,string path);
        void Remove(string name);
    }

    internal sealed class WindowsFirewall : IFirewallStore,IDisposable {
        const string Root=@"SOFTWARE\ChengDun\Firewall";
        dynamic policy,rules;
        internal WindowsFirewall() {
            policy=Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2"));
            try {rules=policy.Rules;} catch {Dispose();throw;}
        }
        static void Release(object o) {if(o!=null && Marshal.IsComObject(o)) Marshal.ReleaseComObject(o);}
        public void Dispose(){Release((object)rules);Release((object)policy);}
        public void Remember(Guid id,string marker) {
            using(var key=Registry.LocalMachine.CreateSubKey(Root)) {
                if(key.GetValue(id.ToString("N"))!=null) throw new InvalidOperationException("规则标识已占用。");
                key.SetValue(id.ToString("N"),marker,RegistryValueKind.String);
                key.Flush();
            }
        }
        public void Forget(Guid id) {
            using(var key=Registry.LocalMachine.OpenSubKey(Root,true))
                if(key!=null) key.DeleteValue(id.ToString("N"),false);
        }
        internal static FirewallRow Snapshot(object raw,RegistryKey ledger) {
            dynamic rule=raw;
            var item=new FirewallRow {Name=rule.Name,Application=rule.ApplicationName,Active=rule.Enabled,
                Profiles=(int)rule.Profiles,Outbound=(int)rule.Direction==2,Block=(int)rule.Action==0,Protocol=(int)rule.Protocol};
            if(item.Id!=Guid.Empty) {
                item.Description=rule.Description;item.Group=rule.Grouping;
                item.Unrestricted=string.IsNullOrEmpty((string)rule.ServiceName) &&
                    (string)rule.LocalAddresses=="*" && (string)rule.RemoteAddresses=="*" &&
                    string.Equals((string)rule.InterfaceTypes,"All",StringComparison.OrdinalIgnoreCase) &&
                    rule.Interfaces==null && !(bool)rule.EdgeTraversal;
                if(ledger!=null)
                    item.Owned=item.Matches(ledger.GetValue(item.Id.ToString("N"),null,RegistryValueOptions.DoNotExpandEnvironmentNames) as string);
            }
            return item;
        }
        public List<FirewallRow> Read() {
            var result=new List<FirewallRow>();
            using(var ledger=Registry.LocalMachine.OpenSubKey(Root)) {
                foreach(object rule in rules) {
                    try {result.Add(Snapshot(rule,ledger));} finally {Release(rule);}
                }
            }
            foreach(var group in result.GroupBy(x=>x.Name,StringComparer.OrdinalIgnoreCase).Where(g=>g.Count()>1))
                foreach(var row in group) row.Owned=false;
            return result;
        }
        internal static object Draft(string name,string path) {
            dynamic r=Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FWRule"));
            try {
                r.Name=name;r.Description=FirewallRow.Tag;r.Grouping="ChengDun";
                r.ApplicationName=path;r.Direction=2;r.Protocol=256;r.Profiles=7;
                r.Action=0;r.Enabled=true;
                return r;
            } catch {Release((object)r);throw;}
        }
        public void Add(string name,string path) {
            if((int)policy.LocalPolicyModifyState!=0) throw new InvalidOperationException("本机策略限制修改，请联系管理员。");
            var draft=Draft(name,path);
            try {
                if(!Snapshot(draft,null).Matches(FirewallRow.Mark(path)))
                    throw new InvalidOperationException("未能确认规则属性，未提交限制。");
                rules.Add(draft);
            } finally {Release(draft);}
        }
        public void Remove(string name) {rules.Remove(name);}
    }

    internal static class Firewall {
        internal static bool SupportedPath(string path) {
            var windows=Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\')+"\\";
            return Signature.LocalPath(path) && path.EndsWith(".exe",StringComparison.OrdinalIgnoreCase) &&
                path.IndexOfAny(new[]{'*','?','%','"','/'})<0 && !path.StartsWith(windows,StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(path,typeof(Firewall).Assembly.Location,StringComparison.OrdinalIgnoreCase);
        }
        internal static string Validate(string path) {
            if(!SupportedPath(path) || path!=Path.GetFullPath(path))
                throw new InvalidOperationException("请选择本机 EXE 的完整路径，不支持 Windows 目录或澄盾自身。");
            Signature.CheckLocal(path);
            if(!File.Exists(path)) throw new InvalidOperationException("未找到程序文件。");
            return path;
        }
        static bool Equal(string a,string b) {return string.Equals(a,b,StringComparison.OrdinalIgnoreCase);}
        internal static FirewallRow Find(List<FirewallRow> rows,Guid id) {
            var found=rows.Where(x=>Equal(x.Name,FirewallRow.Prefix+id.ToString("N"))).ToArray();
            if(id==Guid.Empty || found.Length!=1 || !found[0].Owned)
                throw new InvalidOperationException("规则已变化或无法确认归属，请刷新后核对。");
            return found[0];
        }
        internal static void Change(IFirewallStore store,Guid id,string path,bool undo) {
            string name=FirewallRow.Prefix+id.ToString("N");
            var before=store.Read();
            if(undo) {
                var row=Find(before,id);
                if(!Equal(row.Application,path)) throw new InvalidOperationException("确认期间程序路径已变化。");
                store.Remove(row.Name);
                if(store.Read().Any(x=>Equal(x.Name,name))) throw new InvalidOperationException("未能确认撤销，已保留管理记录。");
                store.Forget(id);
                return;
            }
            if(id==Guid.Empty || before.Any(x=>Equal(x.Name,name) || x.Owned && Equal(x.Application,path)))
                throw new InvalidOperationException("规则已存在，请先刷新。");
            store.Remember(id,FirewallRow.Mark(path));
            try {
                store.Add(name,path);
                if(!Equal(Find(store.Read(),id).Application,path)) throw new InvalidOperationException("核验失败。");
            } catch(Exception ex) {
                // A failed COM call may still have committed. Never remove an ambiguous rule.
                bool absent=false;
                try {absent=!store.Read().Any(x=>Equal(x.Name,name));} catch {}
                if(absent) {store.Forget(id);throw;}
                throw new InvalidOperationException("新增后未能确认结果。请刷新列表，必要时在 Windows 防火墙核对 "+name+"。"+ex.Message);
            }
        }
        internal static int Command(string[] args) {
            if(args.Length!=2 || !TcpSnapshot.Admin) return 1;
            bool undo=args[0]=="--undo-restriction";
            Guid id=Guid.NewGuid();
            if(undo && !Guid.TryParseExact(args[1],"N",out id) || !undo && args[0]!="--restrict-app") return 1;
            using(var mutex=new Mutex(false,@"Global\ChengDun.Firewall"))
            using(var store=new WindowsFirewall()) {
                try {if(!mutex.WaitOne(0)) throw new InvalidOperationException("另一窗口正在处理防火墙操作。");}
                catch(AbandonedMutexException){}
                try {
                    string path=undo?Find(store.Read(),id).Application:Validate(args[1]);
                    string detail=undo?"仅撤销选中的澄盾出站阻止规则。其他规则仍然有效。":
                        "将为此路径创建出站阻止规则，适用于域、专用和公用网络，包含局域网。\n同路径的其他实例和后续版本也会受到影响。退出或卸载不会自动撤销。请勿选择安全、更新或远程管理软件。";
                    if(MessageBox.Show(detail+"\n\n"+path+"\n\n确认继续吗？",
                        undo?"澄盾 · 撤销限制":"澄盾 · 限制程序联网",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)
                        return 2;
                    if(!undo) Validate(path);
                    Change(store,id,path,undo);
                    return 0;
                } finally {mutex.ReleaseMutex();}
            }
        }
    }
}
