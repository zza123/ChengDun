using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;

namespace ChengDun {
    internal sealed class StartupItem {
        public string Source {get;set;}
        public string Name {get;set;}
        public string ProgramPath {get;set;}
        public string Description {get;set;}
        internal string Digest;
        public string Change {get;set;}
        public string Previous {get;set;}
        public DateTime At {get;set;}
        public string Clock {get {return At==default(DateTime)?"—":At.ToString("HH:mm:ss");}}
        public string Target {get {return ProgramPath??Description;}}
        public string Detail {
            get {
                string text=Source+"　·　"+Name+"\n"+Target;
                if(Previous!=null) text+=Previous!=Target?"\n原目标　"+Previous:"\n目标显示相同，参数或其他配置发生变化。";
                if(Change=="移除") text+="\n已离开监测范围，程序文件可能仍然存在。";
                return text;
            }
        }
        internal StartupItem Event(string kind,DateTime when,StartupItem prior=null) {
            var copy=(StartupItem)MemberwiseClone();
            copy.At=when;copy.Change=kind;copy.Previous=prior==null?null:prior.Target;
            return copy;
        }
    }
    internal sealed class StartupSnapshot {
        internal readonly Dictionary<string,StartupItem[]> Sources=new Dictionary<string,StartupItem[]>();
        internal readonly List<string> Failed=new List<string>();
        internal void Read(string source,Func<IEnumerable<StartupItem>> reader) {
            try {
                var items=reader().Take(4097).ToArray();
                if(items.Length>4096 || items.Select(x=>x.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=items.Length)
                    throw new InvalidDataException();
                foreach(var row in items) row.Source=source;
                Sources.Add(source,items);
            } catch(Exception) {Failed.Add(source);}
        }
    }
    internal sealed class StartupHistory {
        readonly Dictionary<string,Dictionary<string,StartupItem>> baseline=new Dictionary<string,Dictionary<string,StartupItem>>();
        internal readonly List<StartupItem> Changes=new List<StartupItem>();
        internal StartupItem[] Current=new StartupItem[0];
        internal string Summary="正在读取本机启动配置…",Warning="";
        internal int Apply(StartupSnapshot snapshot,DateTime now) {
            int count=0;
            // A failed source contributes neither rows nor removals. Keep its last complete baseline.
            foreach(var pair in snapshot.Sources) {
                var current=pair.Value.ToDictionary(x=>x.Name,StringComparer.OrdinalIgnoreCase);
                Dictionary<string,StartupItem> prior;
                if(baseline.TryGetValue(pair.Key,out prior)) {
                    foreach(var entry in current) {
                        StartupItem old;
                        bool exists=prior.TryGetValue(entry.Key,out old);
                        if(exists && old.Digest==entry.Value.Digest) continue;
                        Changes.Insert(0,entry.Value.Event(exists?"修改":"新增",now,old));count++;
                    }
                    foreach(var old in prior) if(!current.ContainsKey(old.Key)) {
                        Changes.Insert(0,old.Value.Event("移除",now));count++;
                    }
                }
                baseline[pair.Key]=current;
            }
            if(Changes.Count>200) Changes.RemoveRange(200,Changes.Count-200);
            Current=snapshot.Sources.Values.SelectMany(rows=>rows).OrderBy(x=>x.Source).ThenBy(x=>x.Name).ToArray();
            Summary=now.ToString("HH:mm:ss")+" 已检查　·　"+snapshot.Sources.Count+"/"+(snapshot.Sources.Count+snapshot.Failed.Count)+
                " 个来源　·　当前 "+Current.Length+" 项　·　本次会话保留 "+Changes.Count+" 条变化";
            Warning=snapshot.Failed.Count==0?"":"未能完整读取，已跳过对比　"+string.Join("、",snapshot.Failed);
            return count;
        }
    }

    internal static class StartupReader {
        // Only a local executable path and a one-way digest survive the read.
        internal static StartupItem Item(string name,string configuration,string command,string description="未识别独立程序路径") {
            if(configuration==null) throw new InvalidDataException();
            var item=new StartupItem{Name=name,Description=description};
            using(var hash=SHA256.Create())
                item.Digest=Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(configuration)));
            if(string.IsNullOrWhiteSpace(command)) return item;
            string value=command.Trim();
            if(value.StartsWith("\"")) {
                int end=value.IndexOf('"',1);
                if(end<0) return item;
                value=value.Substring(1,end-1);
            } else {
                int end=value.IndexOfAny(new[]{' ','\t','\r','\n'});
                if(end>=0) value=value.Substring(0,end);
            }
            value=Environment.ExpandEnvironmentVariables(value);
            if(Signature.LocalPath(value) && value.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))
                item.ProgramPath=value;
            return item;
        }
        static IEnumerable<StartupItem> RegistryItems(RegistryHive hive,RegistryView view,string key) {
            using(var root=RegistryKey.OpenBaseKey(hive,view))
            using(var values=root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\"+key,false)) {
                if(values==null) yield break;
                foreach(var name in values.GetValueNames()) {
                    var value=values.GetValue(name,null,RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
                    if(value==null) throw new InvalidDataException();
                    yield return Item(name==""?"（默认值）":name,values.GetValueKind(name)+"|"+value,value);
                }
            }
        }
        static IEnumerable<StartupItem> Folder(Environment.SpecialFolder folder) {
            string path=Environment.GetFolderPath(folder,Environment.SpecialFolderOption.DoNotVerify);
            if(string.IsNullOrEmpty(path)) throw new DirectoryNotFoundException();
            Signature.CheckLocal(path);
            foreach(var file in new DirectoryInfo(path).EnumerateFiles()) {
                if(file.Name.Equals("desktop.ini",StringComparison.OrdinalIgnoreCase)) continue;
                bool link=(file.Attributes&FileAttributes.ReparsePoint)!=0;
                yield return Item(file.Name,file.Length+"|"+file.LastWriteTimeUtc.Ticks,link?null:"\""+file.FullName+"\"",
                    "启动文件　"+file.FullName+"（仅比较大小与修改时间，未解析链接）");
            }
        }
        static IEnumerable<StartupItem> Services() {
            var options=new EnumerationOptions {Timeout=TimeSpan.FromSeconds(8)};
            using(var search=new ManagementObjectSearcher(@"root\cimv2","SELECT Name,PathName FROM Win32_Service WHERE StartMode='Auto'",options))
            using(var results=search.Get()) foreach(ManagementObject row in results) using(row) {
                string command=(string)row["PathName"];
                yield return Item((string)row["Name"],command,command);
            }
        }
        static void Release(object obj) {
            if(obj!=null && Marshal.IsComObject(obj)) Marshal.ReleaseComObject(obj);
        }
        internal static StartupItem TaskItem(string name,string xml) {
            var doc=XDocument.Parse(xml);
            var actions=doc.Root.Elements().Where(e=>e.Name.LocalName=="Actions").SelectMany(e=>e.Elements()).ToArray();
            var command=actions.Length==1 && actions[0].Name.LocalName=="Exec"?
                actions[0].Elements().FirstOrDefault(e=>e.Name.LocalName=="Command"):null;
            return Item(name,xml,command==null?null:"\""+command.Value.Trim().Trim('"')+"\"","计划任务　·　未识别单一程序路径");
        }
        static void Walk(dynamic folder,List<StartupItem> rows,int depth) {
            if(depth>40) throw new InvalidDataException();
            dynamic tasks=null,folders=null;
            try {
                tasks=folder.GetTasks(1);
                int total=tasks.Count;
                for(int i=1;i<=total;i++) {
                    dynamic task=tasks[i];
                    try {
                        if(!(bool)task.Enabled) continue;
                        if(rows.Count>=4096) throw new InvalidDataException();
                        rows.Add(TaskItem((string)task.Path,(string)task.Xml));
                    } finally {Release(task);}
                }
                folders=folder.GetFolders(0);
                int n=folders.Count;
                for(int i=1;i<=n;i++) {
                    dynamic child=folders[i];
                    try {Walk(child,rows,depth+1);} finally {Release(child);}
                }
            } finally {Release(tasks);Release(folders);}
        }
        static IEnumerable<StartupItem> Tasks() {
            dynamic scheduler=null,root=null;
            var rows=new List<StartupItem>();
            try {
                scheduler=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
                scheduler.Connect();
                root=scheduler.GetFolder(@"\");
                Walk(root,rows,0);
                return rows;
            } finally {Release(root);Release(scheduler);}
        }
        internal static StartupSnapshot Scan() {
            var snapshot=new StartupSnapshot();
            foreach(string key in new[]{"Run","RunOnce"}) {
                snapshot.Read("用户 "+key,()=>RegistryItems(RegistryHive.CurrentUser,RegistryView.Registry64,key));
                snapshot.Read("系统 "+key+" · 64",()=>RegistryItems(RegistryHive.LocalMachine,RegistryView.Registry64,key));
                snapshot.Read("系统 "+key+" · 32",()=>RegistryItems(RegistryHive.LocalMachine,RegistryView.Registry32,key));
            }
            snapshot.Read("用户启动目录",()=>Folder(Environment.SpecialFolder.Startup));
            snapshot.Read("公共启动目录",()=>Folder(Environment.SpecialFolder.CommonStartup));
            snapshot.Read("自动服务",Services);
            snapshot.Read("已启用计划任务",Tasks);
            return snapshot;
        }
    }
}
