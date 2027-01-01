using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace ChengDun {
    public static class PrivacyCatalogTests {
        static bool Fails(Action action) {
            try {action();return false;} catch {return true;}
        }
        static bool ScanFails(string root) {
            int skipped;
            try {PrivacyCatalog.Scan(root,10,CancellationToken.None,out skipped);return false;} catch {return true;}
        }
        static void Write(string path,string text) {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path,text);
        }
        static void WriteMany(string dir,string prefix,string ext,int count) {
            Directory.CreateDirectory(dir);
            for(int i=0;i<count;i++) File.WriteAllText(Path.Combine(dir,prefix+i.ToString("0000")+ext),"x");
        }
        static void MakeImage(string path,int w,int h) {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using(var bmp=new Bitmap(w,h))
            using(var g=Graphics.FromImage(bmp)) {
                g.Clear(Color.FromArgb(40,120,200));
                using(var pen=new Pen(Color.White,2)) g.DrawLine(pen,0,0,w,h);
                bmp.Save(path,path.EndsWith(".png",StringComparison.OrdinalIgnoreCase)?ImageFormat.Png:ImageFormat.Jpeg);
            }
        }
        static void DeleteTree(string dir) {
            if(!Directory.Exists(dir)) return;
            foreach(var f in Directory.GetFiles(dir,"*",SearchOption.AllDirectories)) File.SetAttributes(f,FileAttributes.Normal);
            foreach(var d in Directory.GetDirectories(dir,"*",SearchOption.AllDirectories)) File.SetAttributes(d,FileAttributes.Normal);
            Directory.Delete(dir,true);
        }
        public static void Run(Action<bool,string> ok) {
            if(ok==null) throw new ArgumentNullException("ok");
            string root=Path.GetFullPath(Path.Combine("build","privacy-"+Guid.NewGuid().ToString("N")));
            string cleanRoot=Path.GetFullPath(Path.Combine("build","privacy-clean-"+Guid.NewGuid().ToString("N")));
            string deepRoot=Path.GetFullPath(Path.Combine("build","privacy-deep-"+Guid.NewGuid().ToString("N")));
            string budgetRoot=Path.GetFullPath(Path.Combine("build","privacy-budget-"+Guid.NewGuid().ToString("N")));
            string priorityRoot=Path.GetFullPath(Path.Combine("build","privacy-priority-"+Guid.NewGuid().ToString("N")));
            string riskRoot=Path.GetFullPath(Path.Combine("build","privacy-risk-"+Guid.NewGuid().ToString("N")));
            try {
                Directory.CreateDirectory(root);
                Write(Path.Combine(root,"身份证.jpg"),"x");
                Write(Path.Combine(root,"发票2024.pdf"),"x");
                Write(Path.Combine(root,"演示视频.mp4"),"x");
                Write(Path.Combine(root,"项目","main.cs"),"x");
                Write(Path.Combine(root,"notes.txt"),"abc");
                Write(Path.Combine(root,"家庭照片.jpg"),"x");
                Write(Path.Combine(root,"合同.pdf"),"x");
                Write(Path.Combine(root,"病历.pdf"),"x");
                Write(Path.Combine(root,"周报.docx"),"x");
                Write(Path.Combine(root,"聊天记录.txt"),"x");
                Write(Path.Combine(root,"animation.gif"),"x");
                Write(Path.Combine(root,"program.exe"),"x");
                Write(Path.Combine(root,".ssh","config.txt"),"x");
                Write(Path.Combine(root,"passwords.txt"),"x");
                Write(Path.Combine(root,"id_rsa.txt"),"x");
                string hiddenFile=Path.Combine(root,".hidden.txt");
                Write(hiddenFile,"x");
                File.SetAttributes(hiddenFile,File.GetAttributes(hiddenFile)|FileAttributes.Hidden);
                string hiddenDir=Path.Combine(root,"hidden-dir");
                Write(Path.Combine(hiddenDir,"secret-plan.txt"),"x");
                File.SetAttributes(hiddenDir,File.GetAttributes(hiddenDir)|FileAttributes.Hidden);
                string cloud=Path.Combine(root,"cloud.txt");
                Write(cloud,"x");
                bool cloudSet=true;
                try {File.SetAttributes(cloud,File.GetAttributes(cloud)|FileAttributes.Offline);} catch {cloudSet=false;}
                string deep=root;
                for(int i=0;i<9;i++) deep=Path.Combine(deep,"d"+i);
                Write(Path.Combine(deep,"deep.txt"),"x");
                MakeImage(Path.Combine(root,"大图.jpg"),120,80);
                MakeImage(Path.Combine(root,"小图.png"),40,20);
                Write(Path.Combine(root,"broken.jpg"),"not an image");
                Write(Path.Combine(root,"taxi.jpg"),"x");
                Write(Path.Combine(root,"syntax.md"),"x");
                Write(Path.Combine(root,"report.pdf"),"x");
                Write(Path.Combine(root,"capital.txt"),"x");
                Write(Path.Combine(root,"tax_2024.pdf"),"x");
                Write(Path.Combine(root,"api_notes.txt"),"x");
                Write(Path.Combine(root,"my_project.md"),"x");
                Write(Path.Combine(root,"用户api说明.txt"),"x");
                Write(Path.Combine(root,"tax2024.txt"),"x");
                int skipped;
                bool scanLimited;
                var items=PrivacyCatalog.Scan(root,100,CancellationToken.None,out skipped,out scanLimited);
                var byName=items.ToDictionary(x=>Path.GetFileName(x.Path),StringComparer.OrdinalIgnoreCase);
                ok(byName.ContainsKey("身份证.jpg") && byName["身份证.jpg"].Image && byName["身份证.jpg"].Kind=="身份证件" && byName["身份证.jpg"].Reason.Contains("身份证"),"scan infers id document");
                ok(byName.ContainsKey("发票2024.pdf") && !byName["发票2024.pdf"].Image && byName["发票2024.pdf"].Kind=="财务资料" && byName["发票2024.pdf"].Reason.Contains("发票"),"scan infers invoice document");
                ok(byName.ContainsKey("家庭照片.jpg") && byName["家庭照片.jpg"].Kind=="私人照片" && byName["家庭照片.jpg"].Reason.Contains("家庭"),"scan infers family photo");
                ok(byName.ContainsKey("合同.pdf") && byName["合同.pdf"].Kind=="财务资料" && byName["合同.pdf"].Reason.Contains("合同"),"scan infers contract as finance");
                ok(byName.ContainsKey("病历.pdf") && byName["病历.pdf"].Kind=="医疗资料" && byName["病历.pdf"].Reason.Contains("病历"),"scan infers medical record");
                ok(byName.ContainsKey("周报.docx") && byName["周报.docx"].Kind=="工作资料" && byName["周报.docx"].Reason.Contains("周报"),"scan infers work report");
                ok(byName.ContainsKey("聊天记录.txt") && byName["聊天记录.txt"].Kind=="其他隐私" && byName["聊天记录.txt"].Reason.Contains("聊天"),"scan infers chat log");
                ok(byName.ContainsKey("演示视频.mp4") && byName["演示视频.mp4"].Kind=="其他隐私" && byName["演示视频.mp4"].Reason.Contains("视频"),"scan infers video");
                ok(byName.ContainsKey("main.cs") && byName["main.cs"].Kind=="项目资料" && byName["main.cs"].Reason.Contains("项目"),"scan infers project code");
                ok(byName.ContainsKey("notes.txt") && byName["notes.txt"].Kind=="普通文件" && byName["notes.txt"].Reason.Contains("文档") && byName["notes.txt"].Length==3 && byName["notes.txt"].ModifiedTicks==File.GetLastWriteTimeUtc(Path.Combine(root,"notes.txt")).Ticks,"scan records size and time only");
                ok(byName.ContainsKey("animation.gif") && byName["animation.gif"].Kind=="私人照片" && byName["animation.gif"].Reason.Contains("照片") && !byName["animation.gif"].Image,"only jpg/jpeg/png are images");
                ok(byName.ContainsKey("broken.jpg") && !byName.ContainsKey("program.exe") && !byName.ContainsKey("config.txt") && !byName.ContainsKey("passwords.txt") && !byName.ContainsKey("id_rsa.txt") && !byName.ContainsKey(".hidden.txt") && !byName.ContainsKey("secret-plan.txt") && !byName.ContainsKey("deep.txt"),"scan skips non-candidates, hidden, credential and deep entries");
                ok(cloudSet ? !byName.ContainsKey("cloud.txt") : true,"cloud placeholder skipped");
                ok(skipped>=6,"skipped entries counted");
                ok(byName.ContainsKey("taxi.jpg") && byName["taxi.jpg"].Kind=="私人照片" && !byName["taxi.jpg"].Reason.Contains("tax"),"short english clue does not match inside taxi");
                ok(byName.ContainsKey("syntax.md") && byName["syntax.md"].Kind=="普通文件" && !byName["syntax.md"].Reason.Contains("tax"),"short english clue does not match inside syntax");
                ok(byName.ContainsKey("report.pdf") && byName["report.pdf"].Kind=="普通文件" && !byName["report.pdf"].Reason.Contains("repo"),"short english clue does not match inside report");
                ok(byName.ContainsKey("capital.txt") && byName["capital.txt"].Kind=="普通文件" && !byName["capital.txt"].Reason.Contains("api"),"short english clue does not match inside capital");
                ok(byName.ContainsKey("tax_2024.pdf") && byName["tax_2024.pdf"].Kind=="财务资料" && byName["tax_2024.pdf"].Reason.Contains("tax"),"underscore and digits keep word match");
                ok(byName.ContainsKey("api_notes.txt") && byName["api_notes.txt"].Kind=="项目资料" && byName["api_notes.txt"].Reason.Contains("api"),"underscore word matches api");
                ok(byName.ContainsKey("my_project.md") && byName["my_project.md"].Kind=="项目资料" && byName["my_project.md"].Reason.Contains("project"),"underscore word matches project");
                ok(byName.ContainsKey("用户api说明.txt") && byName["用户api说明.txt"].Kind=="项目资料" && byName["用户api说明.txt"].Reason.Contains("api"),"english word next to chinese matches");
                ok(byName.ContainsKey("tax2024.txt") && byName["tax2024.txt"].Kind=="财务资料" && byName["tax2024.txt"].Reason.Contains("tax"),"digit boundary keeps word match");
                ok(scanLimited,"depth overflow marks limited");
                int ignored;
                var limited=PrivacyCatalog.Scan(root,2,CancellationToken.None,out ignored);
                ok(limited.Length==2,"scan respects limit");
                bool cutLimited;
                var cut=PrivacyCatalog.Scan(root,2,CancellationToken.None,out ignored,out cutLimited);
                ok(cut.Length==2 && cutLimited,"scan respects limit and marks count truncation");
                Directory.CreateDirectory(cleanRoot);
                Write(Path.Combine(cleanRoot,"a.txt"),"x");
                Write(Path.Combine(cleanRoot,"b.pdf"),"x");
                bool cleanLimited;
                var clean=PrivacyCatalog.Scan(cleanRoot,2,CancellationToken.None,out ignored,out cleanLimited);
                ok(clean.Length==2 && !cleanLimited,"scan without truncation is not limited");
                string deepPath=deepRoot;
                for(int i=0;i<10;i++) deepPath=Path.Combine(deepPath,"d"+i);
                Write(Path.Combine(deepPath,"deep.txt"),"x");
                bool deepLimited;
                var deepItems=PrivacyCatalog.Scan(deepRoot,10,CancellationToken.None,out ignored,out deepLimited);
                ok(deepItems.Length==0 && deepLimited,"depth overflow marks limited");
                WriteMany(budgetRoot,"skip",".exe",2050);
                bool budgetLimited;
                var budgetItems=PrivacyCatalog.Scan(budgetRoot,1,CancellationToken.None,out ignored,out budgetLimited);
                ok(budgetItems.Length==0 && budgetLimited,"budget overflow marks limited");
                WriteMany(priorityRoot,"plain",".txt",3000);
                Write(Path.Combine(priorityRoot,"small","护照.pdf"),"x");
                bool priorityLimited;
                var prioritized=PrivacyCatalog.Scan(priorityRoot,3000,CancellationToken.None,out ignored,out priorityLimited);
                ok(prioritized.Length==3000 && prioritized.Count(x=>x.Kind=="身份证件")==1 && prioritized.Count(x=>x.Kind=="普通文件")==2999 && priorityLimited,"risk sample kept over 3000 ordinary files");
                ok(prioritized.Any(x=>Path.GetFileName(x.Path)=="护照.pdf"),"passport from small directory survives limit");
                Write(Path.Combine(riskRoot,"plain.txt"),"x");
                Write(Path.Combine(riskRoot,"sub","护照.pdf"),"x");
                bool riskLimited;
                var risky=PrivacyCatalog.Scan(riskRoot,1,CancellationToken.None,out ignored,out riskLimited);
                ok(risky.Length==1 && risky[0].Kind=="身份证件" && riskLimited,"risk priority replaces ordinary sample");
                bool cancelled=false;
                using(var cts=new CancellationTokenSource()) {
                    cts.Cancel();
                    try {PrivacyCatalog.Scan(root,10,cts.Token,out ignored);} catch(OperationCanceledException) {cancelled=true;}
                }
                ok(cancelled,"cancelled scan rejected");
                bool badLimit=false;
                try {PrivacyCatalog.Scan(root,0,CancellationToken.None,out ignored);} catch(ArgumentOutOfRangeException) {badLimit=true;}
                ok(badLimit,"invalid limit rejected");
                ok(ScanFails(Path.GetPathRoot(root)),"drive root rejected");
                ok(ScanFails(@"\\server\share\dir"),"unc root rejected");
                ok(ScanFails("relative"),"relative root rejected");
                ok(ScanFails(Path.Combine(root,"身份证.jpg")),"file root rejected");
                ok(ScanFails(Path.Combine(root,"missing")),"missing root rejected");
                ok(ScanFails(hiddenDir),"hidden root rejected");
                string win=Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                if(!string.IsNullOrEmpty(win)) ok(ScanFails(win),"system directory rejected");
                string profile=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if(!string.IsNullOrEmpty(profile)) ok(ScanFails(profile),"user root rejected");
                var big=byName["大图.jpg"];
                var small=byName["小图.png"];
                ok(big.Image && big.Length==new FileInfo(big.Path).Length,"image candidate metadata");
                byte[] thumb=PrivacyCatalog.Thumbnail(big,40);
                ok(thumb!=null && thumb.Length>2 && thumb[0]==0xFF && thumb[1]==0xD8,"thumbnail is jpeg");
                using(var ms=new MemoryStream(thumb)) using(var img=Image.FromStream(ms)) {
                    ok(img.RawFormat.Guid==ImageFormat.Jpeg.Guid && img.Width==40 && img.Height==27,"thumbnail scaled to edge");
                    ok(Encoding.ASCII.GetString(thumb).IndexOf("Exif",StringComparison.OrdinalIgnoreCase)<0,"thumbnail has no exif");
                }
                using(var ms2=new MemoryStream(PrivacyCatalog.Thumbnail(small,100))) using(var img2=Image.FromStream(ms2)) {
                    ok(img2.Width==40 && img2.Height==20,"thumbnail does not upscale");
                }
                var gif=byName["animation.gif"];
                ok(Fails(()=>PrivacyCatalog.Thumbnail(gif,64)),"gif rejected for thumbnail");
                var broken=byName["broken.jpg"];
                ok(Fails(()=>PrivacyCatalog.Thumbnail(broken,64)),"invalid image rejected");
                ok(Fails(()=>PrivacyCatalog.Thumbnail(null,64)),"null item rejected");
                ok(Fails(()=>PrivacyCatalog.Thumbnail(big,0)) && Fails(()=>PrivacyCatalog.Thumbnail(big,-5)),"invalid edge rejected");
                var forged=new PrivacyItem{Path=big.Path,Kind=big.Kind,Reason=big.Reason,Length=big.Length,ModifiedTicks=big.ModifiedTicks,Image=true};
                ok(Fails(()=>PrivacyCatalog.Thumbnail(forged,64)),"unscanned item rejected");
                var moved=new PrivacyItem{Path=big.Path,Kind=big.Kind,Reason=big.Reason,Length=big.Length,ModifiedTicks=big.ModifiedTicks,Image=true,Scanned=true,Root=big.Root};
                moved.Path=@"\\server\share\photo.jpg";
                ok(Fails(()=>PrivacyCatalog.Thumbnail(moved,64)),"external unc path rejected");
                moved.Path="photo.jpg";
                ok(Fails(()=>PrivacyCatalog.Thumbnail(moved,64)),"relative thumbnail path rejected");
                moved.Path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"x.jpg");
                ok(Fails(()=>PrivacyCatalog.Thumbnail(moved,64)),"system thumbnail path rejected");
                var changed=new PrivacyItem{Path=big.Path,Kind=big.Kind,Reason=big.Reason,Length=big.Length+1,ModifiedTicks=big.ModifiedTicks,Image=true,Scanned=true,Root=big.Root};
                ok(Fails(()=>PrivacyCatalog.Thumbnail(changed,64)),"changed size rejected");
                changed.Length=big.Length;changed.ModifiedTicks=big.ModifiedTicks+1;
                ok(Fails(()=>PrivacyCatalog.Thumbnail(changed,64)),"changed time rejected");
                File.SetLastWriteTimeUtc(big.Path,DateTime.UtcNow.AddMinutes(5));
                ok(Fails(()=>PrivacyCatalog.Thumbnail(big,64)),"modified file rejected");
            } finally {
                try {DeleteTree(root);} catch {}
                try {DeleteTree(cleanRoot);} catch {}
                try {DeleteTree(deepRoot);} catch {}
                try {DeleteTree(budgetRoot);} catch {}
                try {DeleteTree(priorityRoot);} catch {}
                try {DeleteTree(riskRoot);} catch {}
            }
        }
    }
}
