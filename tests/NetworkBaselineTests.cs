using System;
using System.Collections.Generic;
using System.IO;

namespace ChengDun {
    public static class NetworkBaselineTests {
        static Peer Make(string path,string address,int port,string transport,DateTime start) {
            return new Peer {
                Program=string.IsNullOrEmpty(path)?"":Path.GetFileName(path),
                Pid=100,
                Location=path,
                Address=address,
                Port=port,
                Transport=transport,
                Scope="公网",
                Established=true,
                Start=start
            };
        }
        static BaselineRow Find(BaselineRow[] rows,string path,string transport,string address,int port) {
            foreach(BaselineRow row in rows)
                if(string.Equals(row.Path,path,StringComparison.OrdinalIgnoreCase)
                    && string.Equals(row.Transport,transport,StringComparison.OrdinalIgnoreCase)
                    && string.Equals(row.Address,address,StringComparison.OrdinalIgnoreCase)
                    && row.Port==port) return row;
            return null;
        }
        static int CountRows(BaselineRow[] rows,string path) {
            int count=0;
            foreach(BaselineRow row in rows)
                if(string.Equals(row.Path,path,StringComparison.OrdinalIgnoreCase)) count++;
            return count;
        }

        public static void Run(Action<bool,string> ok) {
            if (ok == null) throw new ArgumentNullException("ok");
            var t0=new DateTime(2025,1,1,0,0,0,DateTimeKind.Utc);
            var started=t0.AddMinutes(-5);
            const string pathA=@"C:\Apps\Demo.exe";
            const string pathB=@"C:\Other\Demo.exe";

            var baseline=new NetworkBaseline();
            var p1=Make(pathA,"8.8.8.8",443,"TCP",started);
            var first=baseline.Observe(new[]{p1},t0);
            ok(first.Length==0 && baseline.Rows.Length==1, "first observation creates a row without deviation");
            var row=Find(baseline.Rows,pathA,"TCP","8.8.8.8",443);
            ok(row!=null && row.Program=="Demo.exe" && row.Path==pathA && row.Transport=="TCP"
                && row.Address=="8.8.8.8" && row.Port==443 && row.Target=="8.8.8.8:443"
                && row.State=="观察中" && row.First==t0 && row.Last==t0 && row.Samples==1,
                "row fields, state and sample count on first observation");
            var second=baseline.Observe(new[]{p1,Make(pathA,"8.8.8.8",443,"tcp",started)},t0.AddSeconds(10));
            ok(second.Length==0 && row!=null && row.Samples==2 && row.First==t0
                && row.Last==t0.AddSeconds(10) && row.State=="观察中",
                "same endpoint in one round is deduplicated and samples count rounds");

            var v6=Make(pathA,"2606:4700:4700::1111",53,"udp",started);
            baseline.Observe(new[]{v6},t0.AddSeconds(20));
            row=Find(baseline.Rows,pathA,"UDP","2606:4700:4700::1111",53);
            ok(row!=null && row.Target=="[2606:4700:4700::1111]:53" && row.State=="观察中",
                "IPv6 UDP target formatting and transport normalization");

            baseline=new NetworkBaseline();
            p1=Make(pathA,"8.8.8.8",443,"TCP",started);
            baseline.Observe(new[]{p1},t0);
            var p2=Make(pathA,"1.1.1.1",443,"TCP",started);
            ok(!baseline.SetBaseline(null) && !baseline.SetBaseline("")
                && !baseline.SetBaseline("   ") && !baseline.SetBaseline(@"C:\No\Such.exe"),
                "SetBaseline rejects empty or unobserved paths");
            ok(baseline.SetBaseline(@"c:\apps\demo.exe"), "SetBaseline matches path case-insensitively");
            row=Find(baseline.Rows,pathA,"TCP","8.8.8.8",443);
            ok(row!=null && row.State=="基线内", "existing observed endpoint becomes baseline member");
            ok(baseline.Observe(new[]{p1},t0.AddSeconds(10)).Length==0, "baseline member does not deviate");

            var deviations=baseline.Observe(new[]{p2},t0.AddSeconds(20));
            ok(deviations.Length==1 && deviations[0].Address=="1.1.1.1" && deviations[0].State=="新对端",
                "new endpoint after baseline is returned as deviation");
            row=Find(baseline.Rows,pathA,"TCP","1.1.1.1",443);
            ok(row!=null && row.State=="新对端" && row.Samples==1, "new peer visible row state");
            ok(baseline.Observe(new[]{p2},t0.AddSeconds(30)).Length==0, "deviation is not repeated next round");
            ok(row!=null && row.Samples==2, "repeated observation increments samples");
            var duplicateRound=baseline.Observe(new[]{p2,p2,Make(pathA,"1.1.1.1",443,"TCP",started)},t0.AddSeconds(40));
            ok(duplicateRound.Length==0 && row!=null && row.Samples==3,
                "single-round dedupe keeps deviation unrepeated");

            ok(baseline.SetBaseline(@"C:\Apps\DEMO.EXE"), "SetBaseline update accepts existing path");
            row=Find(baseline.Rows,pathA,"TCP","1.1.1.1",443);
            ok(row!=null && row.State=="基线内" && row.Samples==3, "SetBaseline update absorbs observed new peer");
            var p3=Make(pathA,"9.9.9.9",853,"TCP",started);
            deviations=baseline.Observe(new[]{p3,p3},t0.AddSeconds(50));
            ok(deviations.Length==1 && deviations[0].Address=="9.9.9.9" && deviations[0].Samples==1,
                "updated baseline reports a new endpoint once");
            ok(baseline.Observe(new[]{p3},t0.AddSeconds(60)).Length==0, "updated baseline deviation not repeated");

            ok(baseline.ClearBaseline(@"c:\apps\demo.exe"), "ClearBaseline removes existing baseline");
            ok(!baseline.ClearBaseline(@"c:\apps\demo.exe") && !baseline.ClearBaseline(null),
                "ClearBaseline returns false when absent or invalid");
            var p3row=Find(baseline.Rows,pathA,"TCP","9.9.9.9",853);
            ok(p3row!=null && p3row.State=="观察中", "ClearBaseline returns rows to observing state");
            ok(baseline.Observe(new[]{Make(pathA,"149.112.112.112",853,"TCP",started)},t0.AddSeconds(70)).Length==0,
                "no baseline means no deviation");

            baseline=new NetworkBaseline();
            var a=Make(pathA,"8.8.8.8",443,"TCP",started);
            var aCase=Make(@"c:\apps\demo.exe","8.8.8.8",443,"TCP",started);
            var c=Make(pathB,"8.8.8.8",443,"TCP",started);
            baseline.Observe(new[]{a,aCase,c},t0);
            ok(baseline.Rows.Length==2 && CountRows(baseline.Rows,pathA)==1 && CountRows(baseline.Rows,pathB)==1,
                "path case variants merge while same program name in another path stays separate");
            var rowA=Find(baseline.Rows,pathA,"TCP","8.8.8.8",443);
            var rowC=Find(baseline.Rows,pathB,"TCP","8.8.8.8",443);
            ok(rowA!=null && rowC!=null && rowA.Path==pathA && rowC.Path==pathB && rowA.Samples==1,
                "case-variant duplicate counted once and original path retained");
            ok(baseline.SetBaseline(pathA), "baseline can be set for one path");
            rowA=Find(baseline.Rows,pathA,"TCP","8.8.8.8",443);
            rowC=Find(baseline.Rows,pathB,"TCP","8.8.8.8",443);
            ok(rowA!=null && rowA.State=="基线内" && rowC!=null && rowC.State=="观察中",
                "baseline is isolated by path");
            ok(baseline.Observe(new[]{Make(pathB,"1.1.1.1",443,"TCP",started)},t0.AddSeconds(10)).Length==0,
                "new peer on non-baseline path is not a deviation");

            baseline=new NetworkBaseline();
            var localScope=Make(pathA,"8.8.8.8",443,"TCP",started);
            localScope.Scope="内网 / 保留";
            var invalidPeers=new[]{
                null,
                Make("", "8.8.8.8",443,"TCP",started),
                Make("   ","8.8.8.8",443,"TCP",started),
                Make(pathA,"8.8.8.8",443,"TCP",DateTime.MinValue),
                Make(pathA,"192.168.1.10",443,"TCP",started),
                localScope,
                Make(pathA,"8.8.8.8",443,"ICMP",started),
                Make(pathA,"8.8.8.8",443,null,started),
                Make(pathA,"8.8.8.8",0,"TCP",started),
                Make(pathA,"8.8.8.8",65536,"TCP",started),
                Make(pathA,"not-an-ip",443,"TCP",started)
            };
            var rejected=baseline.Observe(invalidPeers,t0);
            ok(rejected.Length==0 && baseline.Rows.Length==0 && baseline.Observe(null,t0).Length==0,
                "unattributable, non-public and malformed peers are rejected");

            var lowerUdp=Make(pathA,"8.8.8.8",1,"udp",started);
            lowerUdp.Program=null;
            baseline.Observe(new[]{lowerUdp,Make(pathA,"1.1.1.1",65535,"TCP",started)},t0);
            row=Find(baseline.Rows,pathA,"UDP","8.8.8.8",1);
            ok(row!=null && row.Transport=="UDP" && row.Program=="Demo.exe" && row.Port==1,
                "valid UDP boundary port accepted with program fallback");
            row=Find(baseline.Rows,pathA,"TCP","1.1.1.1",65535);
            ok(row!=null && row.Port==65535, "valid maximum TCP port accepted");

            baseline=new NetworkBaseline();
            var timed=Make(pathA,"8.8.8.8",443,"TCP",started);
            baseline.Observe(new[]{timed},t0);
            baseline.Observe(new[]{timed},t0.AddSeconds(-5));
            baseline.Observe(new[]{timed},t0.AddSeconds(5));
            row=Find(baseline.Rows,pathA,"TCP","8.8.8.8",443);
            ok(row!=null && row.First==t0.AddSeconds(-5) && row.Last==t0.AddSeconds(5) && row.Samples==3,
                "out-of-order timestamps keep earliest first and latest last");

            baseline=new NetworkBaseline();
            baseline.Observe(new[]{Make(pathA,"8.8.8.8",443,"TCP",started)},t0);
            baseline.SetBaseline(pathA);
            baseline.Observe(new[]{Make(pathA,"1.1.1.1",443,"TCP",started)},t0.AddSeconds(10));
            baseline.Reset();
            ok(baseline.Rows.Length==0 && !baseline.Limited, "Reset clears visible rows and limited flag");
            var afterReset=baseline.Observe(new[]{Make(pathA,"8.8.8.8",443,"TCP",started)},t0.AddSeconds(20));
            row=Find(baseline.Rows,pathA,"TCP","8.8.8.8",443);
            ok(afterReset.Length==0 && row!=null && row.State=="观察中" && row.Samples==1,
                "Reset clears baseline state and history");

            baseline=new NetworkBaseline();
            var many=new List<Peer>();
            for(int i=0;i<NetworkBaseline.Capacity;i++)
                many.Add(Make(@"C:\Many\app.exe","11."+(i/256)+"."+(i%256)+".1",443,"TCP",started));
            baseline.Observe(many,t0);
            ok(baseline.Rows.Length==NetworkBaseline.Capacity && !baseline.Limited,
                "capacity holds exactly without setting limited");
            ok(baseline.SetBaseline(@"C:\Many\app.exe"), "baseline can cover a capacity-sized observed set");
            var originalBaselineRow=Find(baseline.Rows,@"C:\Many\app.exe","TCP","11.0.0.1",443);
            ok(originalBaselineRow!=null && originalBaselineRow.State=="基线内",
                "original baseline row is present and marked after baseline set");
            var extra=Make(@"C:\Many\app.exe","12.0.0.1",443,"TCP",started);
            deviations=baseline.Observe(new[]{extra},t0.AddSeconds(10));
            row=Find(baseline.Rows,@"C:\Many\app.exe","TCP","12.0.0.1",443);
            ok(baseline.Rows.Length==NetworkBaseline.Capacity && baseline.Limited && row==null && deviations.Length==0,
                "full capacity stops new keys, sets limited and does not evict baseline rows");
            originalBaselineRow=Find(baseline.Rows,@"C:\Many\app.exe","TCP","11.0.0.1",443);
            ok(originalBaselineRow!=null && originalBaselineRow.State=="基线内"
                && baseline.Observe(new[]{Make(@"C:\Many\app.exe","11.0.0.1",443,"TCP",started)},t0.AddSeconds(20)).Length==0,
                "original baseline is preserved and still suppresses deviation after full");
            row=Find(baseline.Rows,@"C:\Many\app.exe","TCP","11.5.0.1",443);
            ok(row!=null && row.Samples==1 && row.State=="基线内",
                "existing row is present before update while full");
            var existingUpdate=baseline.Observe(new[]{Make(@"C:\Many\app.exe","11.5.0.1",443,"TCP",started)},t0.AddSeconds(30));
            row=Find(baseline.Rows,@"C:\Many\app.exe","TCP","11.5.0.1",443);
            ok(existingUpdate.Length==0 && row!=null && row.Samples==2 && row.Last==t0.AddSeconds(30)
                && row.State=="基线内" && baseline.Rows.Length==NetworkBaseline.Capacity && baseline.Limited,
                "existing rows continue updating while full and limited");
            baseline.Reset();
            ok(baseline.Rows.Length==0 && !baseline.Limited, "Reset recovers capacity and limited state");
            var afterResetCapacity=baseline.Observe(new[]{extra},t0.AddSeconds(40));
            row=Find(baseline.Rows,@"C:\Many\app.exe","TCP","12.0.0.1",443);
            ok(afterResetCapacity.Length==0 && baseline.Rows.Length==1 && !baseline.Limited
                && row!=null && row.State=="观察中" && row.Samples==1,
                "Reset restores accepting new keys and clears baselines");
            ok(baseline.SetBaseline(@"C:\Many\app.exe")
                && Find(baseline.Rows,@"C:\Many\app.exe","TCP","12.0.0.1",443).State=="基线内",
                "baseline can be established again after Reset");
        }
    }
}
