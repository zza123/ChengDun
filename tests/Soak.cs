using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace ChengDun {
    public sealed partial class Shell {
        // No Begin/Ready, no tray, no providers, no history load and no elevated helper.
        internal static int Soak(int seconds) {
            if(seconds<5 || seconds>86400)return 1;
            var dir=Path.Combine(Environment.CurrentDirectory,"build","soak-"+DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            Directory.CreateDirectory(dir);
            Console.WriteLine("Local output: "+dir);
            using(var shell=new Shell())
            using(var process=Process.GetCurrentProcess())
            using(var log=new StreamWriter(Path.Combine(dir,"metrics.csv"),false)) {
                log.AutoFlush=true;
                log.WriteLine("elapsed_sec,samples,working_set_mib,private_mib,managed_mib,avg_cpu_percent,handles,timeline,baseline");
                var root=(FrameworkElement)shell.Window.Content;
                var clock=Stopwatch.StartNew();
                var initialCpu=process.TotalProcessorTime;
                int ticks=0,next=0;
                bool stopped=false;
                while(true) {
                    if(File.Exists(Path.Combine(dir,"stop.txt"))){stopped=true;break;}
                    var peers=Enumerable.Range(1,24).Select(i=>SamplePeer(@"C:\Examples\App"+i+@"\sample.exe",
                        "1.1.1."+(1+(i+ticks/30)%80),500+i)).ToList();
                    if(ticks%30==0)shell.Visit(new[]{0,1,9,8,6,10}[(ticks/30)%6]);
                    shell.Display(peers,new Notice[0]);
                    if(ticks%10==0)shell.Record("监测","合成活动","长期回放");
                    root.Measure(new Size(1120,720));root.Arrange(new Rect(0,0,1120,720));root.UpdateLayout();
                    Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(()=>{}));
                    ticks++;
                    double elapsed=clock.Elapsed.TotalSeconds;
                    bool finished=elapsed>=seconds;
                    if(elapsed>=next || finished) {
                        process.Refresh();
                        double cpu=(process.TotalProcessorTime-initialCpu).TotalSeconds*100/Math.Max(1,elapsed)/Environment.ProcessorCount;
                        log.WriteLine(String.Format(CultureInfo.InvariantCulture,"{0:F1},{1},{2:F2},{3:F2},{4:F2},{5:F3},{6},{7},{8}",
                            elapsed,ticks,process.WorkingSet64/1048576.0,process.PrivateMemorySize64/1048576.0,GC.GetTotalMemory(false)/1048576.0,
                            cpu,process.HandleCount,shell.timeline.Count,shell.baseline.Count));
                        next=(int)elapsed+60;
                    }
                    if(finished)break;
                    Thread.Sleep((int)Math.Max(1,Math.Min(2000,(seconds-elapsed)*1000)));
                }
                string status=stopped?"STOPPED":ticks<seconds/2.2?"INCOMPLETE": "FINISHED";
                File.WriteAllText(Path.Combine(dir,"status.txt"),status+" seconds="+clock.Elapsed.TotalSeconds.ToString("F1")+
                    " samples="+ticks+" (synthetic replay only, inspect metrics.csv)");
                return status=="FINISHED"?0:2;
            }
        }
    }
}
