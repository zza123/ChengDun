using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace ChengDun {
    public sealed partial class Shell {
        // No Begin/Ready, no tray, no providers, no history load and no elevated helper.
        internal static int Soak(int seconds) {
            if(seconds<5 || seconds>86400)return 1;
            var dir=Path.Combine(Environment.CurrentDirectory,"build","soak-"+DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            Directory.CreateDirectory(dir);
            Console.WriteLine("Local output: "+dir);
            const int AddressCycleTicks=30;
            const int PageCycleTicks=10;
            const int ActiveCount=24;
            const int FillerPathCount=64;
            const double LongGapSeconds=120;
            var activePaths=new string[ActiveCount];
            for(int i=0;i<ActiveCount;i++)activePaths[i]=@"C:\Examples\App"+(i+1)+@"\sample.exe";
            var fillerPaths=new string[FillerPathCount];
            for(int i=0;i<FillerPathCount;i++)fillerPaths[i]=@"C:\Examples\Reserve\group"+(i+1)+@"\reserve.exe";
            using(var shell=new Shell())
            using(var process=Process.GetCurrentProcess())
            using(var log=new StreamWriter(Path.Combine(dir,"metrics.csv"),false)) {
                log.AutoFlush=true;
                log.WriteLine("elapsed_sec,samples,working_set_mib,private_mib,managed_mib,avg_cpu_percent,handles,timeline,baseline,interval_sec,max_interval_sec,long_gaps");
                var version=typeof(Shell).Assembly.GetName().Version;
                if(version!=null)File.WriteAllText(Path.Combine(dir,"version.txt"),version.ToString(3));
                // Seed a near-capacity baseline: 24 confirmed active endpoints and reserved rows.
                // The first replay round fills slot 4096 and exercises the full-capacity path;
                // later rounds clean up one program group to allow normal new-peer changes.
                var seedActive=new List<Peer>();
                for(int i=0;i<ActiveCount;i++)seedActive.Add(SamplePeer(activePaths[i],SoakPublicAddress(12,i+1),501+i));
                shell.baseline.Observe(seedActive,DateTime.Now);
                for(int i=0;i<ActiveCount;i++)shell.baseline.SetBaseline(activePaths[i]);
                var seedReserved=new List<Peer>();
                for(int i=1;i<=NetworkBaseline.Capacity-ActiveCount-1;i++)
                    seedReserved.Add(SamplePeer(fillerPaths[(i-1)%FillerPathCount],SoakPublicAddress(11,i),700));
                shell.baseline.Observe(seedReserved,DateTime.Now);
                shell.UpdateBaseBadge();
                var root=(FrameworkElement)shell.Window.Content;
                var clock=Stopwatch.StartNew();
                var initialCpu=process.TotalProcessorTime;
                int ticks=0,next=0,longGaps=0,fullStreak=0,fillerCursor=0,activeCursor=0;
                double lastSample=0,maxInterval=0;
                bool stopped=false;
                string rebaselinePath=null;
                while(true) {
                    if(File.Exists(Path.Combine(dir,"stop.txt"))){stopped=true;break;}
                    int generation=ticks/AddressCycleTicks+1;
                    var peers=new List<Peer>(ActiveCount);
                    for(int i=0;i<ActiveCount;i++) {
                        int addressIndex=generation*ActiveCount+(i+1);
                        peers.Add(SamplePeer(activePaths[i],SoakPublicAddress(12,addressIndex),501+i));
                    }
                    int page=(ticks/PageCycleTicks)%shell.views.Length;
                    if(page!=shell.Page) {
                        bool priorChanging=shell.changing;
                        if(page==3)shell.changing=true;
                        shell.Visit(page);
                        if(page==3){shell.changing=priorChanging;shell.ActionState();}
                    }
                    shell.CountActivity(peers,new Dictionary<string,int>());
                    if(page==11){
                        var tabs=shell.Get<TabControl>("PrivacyTabs");
                        tabs.SelectedIndex=(ticks/2)%tabs.Items.Count;
                        shell.RefreshIntelligence();
                    }
                    shell.Display(peers,new Notice[0]);
                    if(rebaselinePath!=null){shell.baseline.SetBaseline(rebaselinePath);rebaselinePath=null;shell.UpdateBaseBadge();}
                    if(ticks%AddressCycleTicks==0){shell.baseline.SetBaseline(activePaths[(ticks/AddressCycleTicks)%ActiveCount]);shell.UpdateBaseBadge();}
                    if(ticks%10==0)shell.Record("监测","合成活动","长期回放");
                    if(shell.baseline.Full && shell.baseline.Limited) {
                        fullStreak++;
                        if(fullStreak>=3) {
                            string removedPath;
                            if(fillerCursor<fillerPaths.Length)removedPath=fillerPaths[fillerCursor++];
                            else {removedPath=activePaths[activeCursor%ActiveCount];activeCursor++;rebaselinePath=removedPath;}
                            shell.baseline.RemoveProgram(removedPath);
                            shell.UpdateBaseBadge();
                            if(shell.Page==6)shell.FilterBaseline();
                            fullStreak=0;
                        }
                    } else fullStreak=0;
                    root.Measure(new Size(1120,720));root.Arrange(new Rect(0,0,1120,720));root.UpdateLayout();
                    SoakScroll(shell,ticks);
                    root.UpdateLayout();
                    Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(()=>{}));
                    ticks++;
                    double elapsed=clock.Elapsed.TotalSeconds;
                    bool finished=elapsed>=seconds;
                    if(elapsed>=next || finished) {
                        process.Refresh();
                        double cpu=(process.TotalProcessorTime-initialCpu).TotalSeconds*100/Math.Max(1,elapsed)/Environment.ProcessorCount;
                        double interval=elapsed-lastSample;
                        if(interval<0)interval=0;
                        if(interval>maxInterval)maxInterval=interval;
                        if(ticks>1 && interval>=LongGapSeconds)longGaps++;
                        lastSample=elapsed;
                        log.WriteLine(String.Format(CultureInfo.InvariantCulture,
                            "{0:F1},{1},{2:F2},{3:F2},{4:F2},{5:F3},{6},{7},{8},{9:F1},{10:F1},{11}",
                            elapsed,ticks,process.WorkingSet64/1048576.0,process.PrivateMemorySize64/1048576.0,GC.GetTotalMemory(false)/1048576.0,
                            cpu,process.HandleCount,shell.timeline.Count,shell.baseline.Count,interval,maxInterval,longGaps));
                        next=(int)elapsed+60;
                    }
                    if(finished)break;
                    Thread.Sleep((int)Math.Max(1,Math.Min(2000,(seconds-elapsed)*1000)));
                }
                string status=stopped?"STOPPED":ticks<seconds/2.2?"INCOMPLETE":"FINISHED";
                File.WriteAllText(Path.Combine(dir,"status.txt"),status+" seconds="+clock.Elapsed.TotalSeconds.ToString("F1",CultureInfo.InvariantCulture)+
                    " samples="+ticks+" max_interval_sec="+maxInterval.ToString("F1",CultureInfo.InvariantCulture)+" long_gaps="+longGaps+
                    " (synthetic replay only, inspect metrics.csv)");
                return status=="FINISHED"?0:2;
            }
        }
        static string SoakPublicAddress(int network,int index) {
            if(index<1)index=1;
            return network.ToString(CultureInfo.InvariantCulture)+"."+((index>>16)&255).ToString(CultureInfo.InvariantCulture)+
                "."+((index>>8)&255).ToString(CultureInfo.InvariantCulture)+"."+(index&255).ToString(CultureInfo.InvariantCulture);
        }
        static void SoakScroll(Shell shell,int tick) {
            ScrollViewer scroll=null;
            switch(shell.Page) {
                case 2:scroll=shell.Get<ScrollViewer>("EvidenceScroll");break;
                case 3:scroll=shell.Get<ScrollViewer>("Dns");break;
                case 4:scroll=shell.Get<ScrollViewer>("LaunchScroll");break;
                case 5:scroll=shell.Get<ScrollViewer>("SignaturePage");break;
                case 10:scroll=shell.Get<ScrollViewer>("Settings");break;
                case 11:if(shell.Get<TabItem>("EvidenceTab").IsSelected)scroll=shell.Get<ScrollViewer>("ProgramEvidenceScroll");break;
                default:return;
            }
            if(scroll==null)return;
            int phase=(tick/10)%3;
            if(phase==0)scroll.ScrollToTop();
            else if(phase==2)scroll.ScrollToEnd();
            else scroll.ScrollToVerticalOffset(160);
        }
    }
}
