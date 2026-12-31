using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Windows.Controls;

namespace ChengDun {
    internal static class ReviewTests {
        static StartupItem Demo(string name,string path,string argument="") {
            var command="\""+path+"\" "+argument;
            return StartupReader.Item(name,command,command);
        }
        static StartupSnapshot Snapshot(params StartupItem[] rows) {
            var snapshot=new StartupSnapshot();
            snapshot.Read("用户 Run",()=>rows);
            return snapshot;
        }
        public static void Run(Action<bool,string> ok) {
            var now=DateTime.Now;
            const string file=@"C:\Program Files\Sample\client.exe";
            var history=new StartupHistory();
            var initial=Demo("Client",file,"--example");
            ok(initial.ProgramPath==file && !initial.Detail.Contains("--example"),"local executable only, no arguments in detail");
            ok(StartupReader.Item("x","a","client.exe /test").ProgramPath==null,"no PATH resolution");
            ok(StartupReader.Item("x","b",@"C:\Program Files\App.exe -q").ProgramPath==null,"ambiguous command left unresolved");
            ok(StartupReader.TaskItem("task",@"<Task xmlns='urn:demo'><Actions><Exec><Command>C:\Apps\demo.exe</Command><Arguments>private</Arguments></Exec></Actions></Task>").ProgramPath==@"C:\Apps\demo.exe","single executable task action");
            ok(StartupReader.TaskItem("task","<Task><Actions><Exec/><Exec/></Actions></Task>").ProgramPath==null,"multiple actions not guessed");
            var first=Snapshot(initial);
            first.Read("系统 Run",()=>new[]{Demo("Client",file)});
            ok(history.Apply(first,now)==0 && history.Current.Length==2,"baseline distinguishes same name across sources");
            var changed=Snapshot(Demo("client",file,"--different"));
            changed.Read("系统 Run",()=>{throw new UnauthorizedAccessException();});
            ok(history.Apply(changed,now)==1 && history.Changes.Single().Change=="修改","parameter-only change detected");
            ok(!history.Changes[0].Detail.Contains("--different") && history.Warning.Contains("系统"),"no command argument exposed and failed source identified");
            var recovered=Snapshot(Demo("client",file,"--different"));
            recovered.Read("系统 Run",()=>new[]{Demo("Client",file)});
            ok(history.Apply(recovered,now)==0 && history.Warning=="","failed source retained baseline across retry");
            var invalid=Snapshot(Demo("client",file),Demo("Client",file));
            ok(invalid.Failed.Count==1 && history.Apply(invalid,now)==0,"partial or ambiguous source cannot generate removals");
            var newer=Snapshot(Demo("Client",@"D:\Sample\client.exe"),Demo("Editor",@"D:\Sample\editor.exe"));
            ok(history.Apply(newer,now)==2 && history.Changes.Any(x=>x.Previous==file) &&
                history.Changes.Any(x=>x.Change=="新增"),"path change and new item");
            ok(history.Apply(newer,now)==0,"identical scan generates no duplicate notices");
            ok(history.Apply(Snapshot(),now)==2 && history.Changes[0].Change=="移除","missing records on successful scan");
            var many=Snapshot(Enumerable.Range(1,220).Select(i=>Demo("Demo"+i,file)).ToArray());
            ok(history.Apply(many,now)==220 && history.Changes.Count==200,"bounded session history");
            var delayed=new StartupHistory();
            delayed.Apply(invalid,now);
            ok(delayed.Apply(first,now)==0,"first complete snapshot after failure produces no alert");

            ok(!Signature.LocalPath(@"\\example.invalid\share\test.exe") && !Signature.LocalPath("demo.exe") &&
                !Signature.LocalPath(@"C:\Demo.exe:stream"),"reject non-local and alternate paths");
            var missing=Signature.Inspect(Path.Combine(Environment.SystemDirectory,Guid.NewGuid().ToString("N")+".exe"));
            ok(!missing.Verified && missing.Hash==null && missing.Status=="无法核验","missing file has no trust verdict");
            var sample=new FileReview();
            ok(!Signature.ProgramFile(@"C:\Demo.txt") && Signature.ProgramFile(@"C:\Demo.EXE"),"only program file extensions accepted");
            var comparison=new FileReview{File=file,Hash="AA",Note="demo"};
            comparison.ComparePrevious(new FileReview{File=@"D:\Other.exe",Hash="BB"});
            ok(comparison.Note=="demo","different path does not inherit previous comparison");
            comparison.ComparePrevious(new FileReview{File=file,Hash="BB"});
            ok(comparison.Note.Contains("已变化"),"changed digest when rechecking same path");
            comparison.ComparePrevious(new FileReview{File=file,Hash="AA"});
            ok(comparison.Note.StartsWith("与上次核验的文件摘要一致"),"unchanged digest when rechecking same path");
            Signature.Describe(sample,1);
            ok(!sample.Verified,"positive nonzero trust code is not success");
            Signature.Describe(sample,unchecked((int)0x80096010));
            ok(!sample.Verified && sample.Status.Contains("不匹配"),"mismatch distinguished from unsigned");
            string own=typeof(ReviewTests).Assembly.Location;
            var unsigned=Signature.Inspect(own);
            ok(!unsigned.Verified && unsigned.Status.Contains("未检测到"),"embedded trust provider on unsigned test executable");
            using(var sha=SHA256.Create())
                ok(unsigned.Hash==BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(own))).Replace("-",""),"digest matches test file");
            var signed=Signature.Inspect(Path.Combine(Path.GetDirectoryName(own),"Microsoft.Diagnostics.Tracing.TraceEvent.dll"));
            ok(signed.Hash!=null && signed.Status!="无法核验" && (!signed.Verified || !string.IsNullOrWhiteSpace(signed.Publisher)),
               "signed dependency inspected with offline policy");
            Console.WriteLine("Offline trust status: verified="+signed.Verified+", publisher present="+(!string.IsNullOrEmpty(signed.Publisher)));
            var live=StartupReader.Scan();
            ok(live.Sources.Count+live.Failed.Count==10 && live.Sources.Count>0,"read-only startup inventory with explicit coverage");
            Console.WriteLine("Startup coverage "+live.Sources.Count+"/10");
        }
        public static void RenderStartup(Shell shell,Action<bool,string> ok) {
            var time=DateTime.Today.AddHours(10);
            shell.ApplyStartup(Snapshot(Demo("示例日历",@"C:\Example\Calendar.exe"),Demo("旧版助手",@"C:\Example\Old.exe")),time);
            var after=Snapshot(Demo("示例日历",@"C:\Example\Calendar2.exe"),Demo("笔记同步",@"C:\Example\Notes.exe"));
            shell.ApplyStartup(after,time.AddMinutes(1));
            var grid=(DataGrid)shell.Window.FindName("LaunchList");
            ok(grid.Items.Count==2,"startup UI current records");
            ((CheckBox)shell.Window.FindName("ChangesOnly")).IsChecked=true;
            ok(grid.Items.Count==3 && ((TextBlock)shell.Window.FindName("LaunchBadge")).Text=="3","startup history view and badge");
            var filter=(TextBox)shell.Window.FindName("LaunchFilter");
            filter.Text="日历";
            ok(grid.Items.Count==1 && ((Button)shell.Window.FindName("LaunchInspect")).IsEnabled,"search and verify actions");
            filter.Text="";
            grid.SelectedItem=grid.Items.Cast<StartupItem>().First(x=>x.Change=="修改");
        }
        public static void RenderSignature(Shell shell,Action<bool,string> ok) {
            var sample=new FileReview{File=@"C:\Example\Calendar2.exe",Publisher="示例软件工作室（模拟）",
                Hash=new string('A',64),Checked=DateTime.Today.AddHours(10).AddMinutes(2)};
            Signature.Describe(sample,0);
            shell.ShowFile(sample);
            ((Button)shell.Window.FindName("ForgetReview")).RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
            ok(((TextBox)shell.Window.FindName("ReviewHash")).Text=="—" && !((Button)shell.Window.FindName("Again")).IsEnabled,"clear signature result");
            shell.ShowFile(sample);
            ok(((TextBlock)shell.Window.FindName("ReviewPublisher")).Text==sample.Publisher,"signature publisher displayed");
        }
    }
}
